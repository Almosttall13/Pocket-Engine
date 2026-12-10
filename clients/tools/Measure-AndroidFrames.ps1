param(
    [Parameter(Mandatory)][string]$ApkPath,
    [string]$Device='',
    [ValidatePattern('^[a-z0-9-]+$')][string]$Tag='drag',
    [ValidateRange(0,8000)][int]$SourceX=700, [ValidateRange(0,8000)][int]$SourceY=1380,
    [ValidateRange(0,8000)][int]$TargetX=600, [ValidateRange(0,8000)][int]$TargetY=200,
    [int]$StartX=565, [int]$StartY=721,
    [switch]$ScrollHand,
    [ValidateRange(1,5)][int]$Samples=5
)
$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
$adb=Join-Path $clientRoot '.toolchain/android-sdk/platform-tools/adb.exe'
$apk=(Resolve-Path -LiteralPath $ApkPath).Path
$devices=@(& $adb devices | Select-String '^(\S+)\s+device$' | ForEach-Object {$_.Matches[0].Groups[1].Value})
if($Device){$devices=@($devices | Where-Object {$_ -eq $Device})}
if($devices.Count -ne 1){throw 'Select exactly one authorized device.'}
$device=$devices[0]; $package='org.pocketengine.client'
$artifacts=Join-Path $clientRoot 'artifacts'
# Verify the actual installed payload instead of trusting a local filename.
$remote=((& $adb -s $device shell pm path $package) -join '').Trim() -replace '^package:',''
if($remote -notmatch '^/data/app/[A-Za-z0-9_~+/=.-]+/base\.apk$'){throw 'Unexpected installed APK path.'}
$installed=Join-Path $artifacts "installed-$Tag.apk"
& $adb -s $device pull $remote $installed | Out-Null
if($LASTEXITCODE -or (Get-FileHash $installed).Hash -ne (Get-FileHash $apk).Hash){throw 'Installed APK does not match the selected candidate.'}
$runs=[Collections.Generic.List[object]]::new()
function Percentile([double[]]$Values,[double]$Fraction){
    $sorted=@($Values|Sort-Object)
    if(-not $sorted.Count){throw 'No frame intervals.'}
    return $sorted[[Math]::Max(0,[int][Math]::Ceiling($sorted.Count*$Fraction)-1)]
}
for($sample=1;$sample -le $Samples;$sample++){
    & (Join-Path $PSScriptRoot 'Measure-AndroidStartup.ps1') -Device $device -Samples 1 -Tag "$Tag-start-$sample" `
        -ApkPath $apk -SkipInstall -StartX $StartX -StartY $StartY -BuildConfiguration 'Selected installed candidate; identity verified by outer frame harness'
    Start-Sleep -Seconds 2
    if($ScrollHand){
        & $adb -s $device shell input swipe 650 $SourceY 80 $SourceY 350
        Start-Sleep -Seconds 1
    }
    $focus=(& $adb -s $device shell dumpsys window | Select-String mCurrentFocus) -join ''
    if($focus -notmatch 'org\.pocketengine\.client/'){throw 'Pocket Engine must be focused.'}
    $layers=@(& $adb -s $device shell dumpsys SurfaceFlinger --list)
    $candidates=@($layers | Where-Object {$_ -match '^SurfaceView\[org\.pocketengine\.client/' -and $_ -match '\(BLAST\)#\d+$'})
    if($candidates.Count -ne 1){throw 'Expected one app SurfaceView BLAST layer; do not substitute HWUI timing for Skia surface timing.'}
    $surface=$candidates[0].Trim()
    if($surface -match '[\x00-\x1f"''`$;\\]'){throw 'Unexpected surface name.'}
    $command='dumpsys SurfaceFlinger --latency "'+$surface+'"'
    & $adb -s $device shell ('dumpsys SurfaceFlinger --latency-clear "'+$surface+'"') | Out-Null
    $frames=[Collections.Generic.SortedSet[long]]::new()
    $raw=[Collections.Generic.List[string]]::new()
    $info=[Diagnostics.ProcessStartInfo]::new($adb)
    $info.UseShellExecute=$false; $info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$true; $info.RedirectStandardError=$true
    foreach($arg in @('-s',$device,'shell',"input swipe $SourceX $SourceY $TargetX $TargetY 10000")){$info.ArgumentList.Add($arg)}
    $gestureProcess=[Diagnostics.Process]::Start($info)
    $clock=[Diagnostics.Stopwatch]::StartNew()
    try {
        do {
            $lines=@(& $adb -s $device shell $command)
            if($LASTEXITCODE){throw 'SurfaceFlinger measurement failed.'}
            foreach($line in $lines){
                $raw.Add($line)
                if($line -match '^\s*(\d+)\s+(\d+)\s+(\d+)\s*$'){
                    $present=[long]$Matches[2]
                    if($present -gt 0 -and $present -lt [long]::MaxValue){[void]$frames.Add($present)}
                }
            }
            if($clock.Elapsed.TotalSeconds -gt 20){throw 'Ten-second input command did not finish within 20 seconds.'}
            Start-Sleep -Milliseconds 350
        } while(-not $gestureProcess.HasExited)
        if($gestureProcess.ExitCode){throw $gestureProcess.StandardError.ReadToEnd()}
    } finally {if(-not $gestureProcess.HasExited){$gestureProcess.Kill()};$gestureProcess.Dispose()}
    $rawFile="$Tag-$sample-surface.txt"
    [IO.File]::WriteAllLines((Join-Path $artifacts $rawFile),$raw,[Text.UTF8Encoding]::new($false))
    if($frames.Count -lt 10){throw "Too few SurfaceView present timestamps after $($clock.Elapsed.TotalMilliseconds) ms; retained raw output. No frame pass can be claimed."}
    $times=@($frames)
    $intervals=@(for($i=1;$i -lt $times.Count;$i++){($times[$i]-$times[$i-1])/1000000.0})
    $run=[ordered]@{Sample=$sample;Warmup=($sample -eq 1);ScriptMilliseconds=10000;
        ObservedHostMilliseconds=$clock.Elapsed.TotalMilliseconds;PresentCount=$frames.Count;
        CoverageMilliseconds=($times[-1]-$times[0])/1000000.0;MedianMs=Percentile $intervals .5;P95Ms=Percentile $intervals .95;
        PresentNanoseconds=$times;IntervalsMs=$intervals;Surface=$surface;Raw='artifacts/'+$rawFile}
    $runs.Add($run)
    & (Join-Path $PSScriptRoot 'Capture-AndroidScene.ps1') -Device $device -Name "$Tag-$sample-after"
    Write-Output ("Drag {0}/{1}: {2} presents; median {3:N2} ms; p95 {4:N2} ms" -f $sample,$Samples,$frames.Count,$run.MedianMs,$run.P95Ms)
    [IO.File]::WriteAllText((Join-Path $artifacts "$Tag-incomplete.json"),(@{Complete=$false;Samples=$runs.ToArray()}|ConvertTo-Json -Depth 10)+"`n",[Text.UTF8Encoding]::new($false))
}
$kept=@($runs | Where-Object {-not $_.Warmup} | ForEach-Object {$_.IntervalsMs})
$result=[ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');Tag=$Tag;APK=(Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant();
    Model=((& $adb -s $device shell getprop ro.product.model)-join '').Trim();OS=((& $adb -s $device shell getprop ro.build.version.release)-join '').Trim();
    Method='SurfaceFlinger actual-present intervals for the app SurfaceView BLAST buffer; polled during one 10-second touch swipe per run. Deduplicated ring-buffer samples; first run excluded as warm-up.';
    Path=@($SourceX,$SourceY,$TargetX,$TargetY);ScrollHandBeforeDrag=[bool]$ScrollHand;Samples=$runs.ToArray();
    MedianMs=if($kept.Count){Percentile $kept .5}else{$null};P95Ms=if($kept.Count){Percentile $kept .95}else{$null};
    MeetsTimingTarget=($Samples -eq 5 -and $kept.Count -gt 0 -and @($runs|Where-Object {$_.CoverageMilliseconds -lt 8000}).Count -eq 0 -and (Percentile $kept .5) -le 33 -and (Percentile $kept .95) -le 50);
    Limitations=@('Buffer-present gaps include input dispatch/compositor scheduling; not GPU execution duration','Native screenshot review must confirm source selection and a real drag','New prepared process each run; filesystem/font/driver caches retained','Hosted CI and Windows VM acceptance separate')}
[IO.File]::WriteAllText((Join-Path $artifacts "$Tag.json"),($result|ConvertTo-Json -Depth 12)+"`n",[Text.UTF8Encoding]::new($false))
