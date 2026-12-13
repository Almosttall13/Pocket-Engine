param(
    [Parameter(Mandatory)][string]$ApkPath,
    [string]$Device='',
    [ValidatePattern('^[a-z0-9-]+$')][string]$Tag='drag',
    [ValidateRange(0,8000)][int]$SourceX=700, [ValidateRange(0,8000)][int]$SourceY=1380,
    [ValidateRange(0,8000)][int]$TargetX=600, [ValidateRange(0,8000)][int]$TargetY=200,
    [int]$StartX=565, [int]$StartY=721,
    [switch]$ScrollHand,
    [ValidateRange(1,5)][int]$Samples=5,
    # Milestone 4 B0. drag: one 10-second touch swipe (the A5 workload). publication-burst: place the opening Active, then let the
    # opponent's paced turn (or End Turn, then the opponent's turn) publish move after move while the screen is not touched.
    [ValidateSet('drag','publication-burst')][string]$Workload='drag',
    # publication-burst only. The app reports where its opening candidates, Ready and End Turn are when frame sampling is turned on
    # (a PocketEngine.Perf "targets" line), so no coordinates are needed for a random deal.
    [ValidateRange(5,60)][int]$BurstSeconds=15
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
function PerfLines([string[]]$Log){
    # Android keeps about 1,000 characters of a log line, so the app writes each burst's lists on lines of their own; join them back.
    $records=@($Log | ForEach-Object {if($_ -match 'PocketEngine\.Perf (\{.+\})'){$Matches[1]|ConvertFrom-Json}})
    $lists=@($records | Where-Object Kind -eq 'list')
    foreach($frame in @($records | Where-Object Kind -eq 'frames')){
        foreach($name in 'BuildMs','IntervalsMs'){
            $parts=@($lists | Where-Object {$_.Seq -eq $frame.Seq -and $_.Name -eq $name} | Sort-Object Part)
            $values=@($parts | ForEach-Object {$_.Values})
            $frame | Add-Member -NotePropertyName $name -NotePropertyValue $values -Force
            $frame | Add-Member -NotePropertyName ($name+'Complete') -NotePropertyValue ($parts.Count -gt 0 -and $parts.Count -eq $parts[0].Of) -Force
        }
    }
    return @($records | Where-Object Kind -ne 'list')
}
function LastJson([string[]]$Log,[string]$Prefix){
    $line=@($Log | Where-Object {$_ -match ([regex]::Escape($Prefix)+' (\{.+\})$')} | Select-Object -Last 1)
    if(-not $line.Count){return $null}
    [void]($line[0] -match ([regex]::Escape($Prefix)+' (\{.+\})$')); return ($Matches[1]|ConvertFrom-Json)
}
$activity=((& $adb -s $device shell cmd package resolve-activity --brief $package) | Select-Object -Last 1).Trim()
if($activity -notmatch '^org\.pocketengine\.client/[A-Za-z0-9_.]+$'){throw 'Unexpected activity.'}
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
    function PollSurface(){
        $lines=@(& $adb -s $device shell $command)
        if($LASTEXITCODE){throw 'SurfaceFlinger measurement failed.'}
        foreach($line in $lines){
            $raw.Add($line)
            if($line -match '^\s*(\d+)\s+(\d+)\s+(\d+)\s*$'){
                $present=[long]$Matches[2]
                if($present -gt 0 -and $present -lt [long]::MaxValue){[void]$frames.Add($present)}
            }
        }
    }
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $scriptMs=10000; $perf=@(); $resources=@(); $memory=$null
    if($Workload -eq 'drag'){
        $info=[Diagnostics.ProcessStartInfo]::new($adb)
        $info.UseShellExecute=$false; $info.CreateNoWindow=$true
        $info.RedirectStandardOutput=$true; $info.RedirectStandardError=$true
        foreach($arg in @('-s',$device,'shell',"input swipe $SourceX $SourceY $TargetX $TargetY 10000")){$info.ArgumentList.Add($arg)}
        $gestureProcess=[Diagnostics.Process]::Start($info)
        try {
            do {
                PollSurface
                if($clock.Elapsed.TotalSeconds -gt 20){throw 'Ten-second input command did not finish within 20 seconds.'}
                Start-Sleep -Milliseconds 350
            } while(-not $gestureProcess.HasExited)
            if($gestureProcess.ExitCode){throw $gestureProcess.StandardError.ReadToEnd()}
        } finally {if(-not $gestureProcess.HasExited){$gestureProcess.Kill()};$gestureProcess.Dispose()}
    } else {
        # In-app frame intervals and the resource report go to logcat as PocketEngine.Perf and PocketEngine.Resources lines.
        & $adb -s $device shell am start -f 0x20000000 -n $activity --ez pocketengine.diagnostics.frames true --ez pocketengine.diagnostics.resources true | Out-Null
        Start-Sleep -Milliseconds 500
        $appProcess=((& $adb -s $device shell pidof $package) -join '').Trim()
        $targets=$null
        for($wait=0;$wait -lt 20 -and -not $targets;$wait++){
            $targets=PerfLines @(& $adb -s $device logcat -d --pid=$appProcess -v brief) | Where-Object Kind -eq 'targets' | Select-Object -Last 1
            if(-not $targets){Start-Sleep -Milliseconds 250}
        }
        if(-not $targets){throw 'The app reported no tap targets after frame sampling was turned on.'}
        $width=[int](((& $adb -s $device shell wm size) -join '') -replace '^.*?(\d+)x\d+.*$','$1')
        $card=@($targets.OpeningCandidates | Where-Object {$_[0] -ge 0 -and $_[0] -lt $width}) | Select-Object -First 1
        if(-not $card -or -not $targets.Ready){throw 'No visible opening candidate or Ready in the reported tap targets.'}
        & $adb -s $device shell ('dumpsys SurfaceFlinger --latency-clear "'+$surface+'"') | Out-Null
        $clock.Restart()
        & $adb -s $device shell input tap $card[0] $card[1] | Out-Null
        Start-Sleep -Milliseconds 700
        & $adb -s $device shell input tap $targets.Ready[0] $targets.Ready[1] | Out-Null
        if($targets.EndTurn){$StartX=$targets.EndTurn[0];$StartY=$targets.EndTurn[1]}
        $endTapped=$false; $scriptMs=$BurstSeconds*1000
        while($clock.Elapsed.TotalSeconds -lt $BurstSeconds){
            PollSurface
            # Going first, your turn comes before the opponent's: End Turn hands it over once.
            if(-not $endTapped -and $clock.Elapsed.TotalSeconds -gt 3){
                # End Turn moves down once the opening tray closes; the app reports the targets again when play is laid out (Ready is then null).
                $played=PerfLines @(& $adb -s $device logcat -d --pid=$appProcess -v brief) | Where-Object {$_.Kind -eq 'targets' -and $null -eq $_.Ready -and $_.EndTurn} | Select-Object -Last 1
                if($played){$StartX=$played.EndTurn[0];$StartY=$played.EndTurn[1]}
                & $adb -s $device shell input tap $StartX $StartY | Out-Null; $endTapped=$true
            }
            Start-Sleep -Milliseconds 350
        }
        PollSurface
        $appProcess=((& $adb -s $device shell pidof $package) -join '').Trim()
        $log=@(& $adb -s $device logcat -d --pid=$appProcess -v brief)
        $perf=PerfLines $log
        $resources=@([ordered]@{Resources=(LastJson $log 'PocketEngine.Resources');Images=(LastJson $log 'PocketEngine.Images');Scene=(LastJson $log 'PocketEngine.Scene')})
        $meminfo=@(& $adb -s $device shell dumpsys meminfo $package)
        $memory=[ordered]@{TotalPssKb=(($meminfo | Select-String '^\s*TOTAL PSS:\s+(\d+)' | ForEach-Object {[long]$_.Matches[0].Groups[1].Value}) | Select-Object -First 1)
            Lines=@($meminfo | Select-String 'TOTAL PSS|Native Heap|Dalvik Heap|Graphics|EGL mtrack|GL mtrack|Private Other|TOTAL RSS' | ForEach-Object {$_.ToString().Trim()})}
        [IO.File]::WriteAllLines((Join-Path $artifacts "$Tag-$sample-process.log"),[string[]]$log,[Text.UTF8Encoding]::new($false))
        & $adb -s $device shell am start -f 0x20000000 -n $activity --ez pocketengine.diagnostics.frames false --ez pocketengine.diagnostics.resources false | Out-Null
    }
    $rawFile="$Tag-$sample-surface.txt"
    [IO.File]::WriteAllLines((Join-Path $artifacts $rawFile),$raw,[Text.UTF8Encoding]::new($false))
    if($frames.Count -lt 10){throw "Too few SurfaceView present timestamps after $($clock.Elapsed.TotalMilliseconds) ms; retained raw output. No frame pass can be claimed."}
    $times=@($frames)
    $intervals=@(for($i=1;$i -lt $times.Count;$i++){($times[$i]-$times[$i-1])/1000000.0})
    $run=[ordered]@{Sample=$sample;Warmup=($sample -eq 1);Workload=$Workload;ScriptMilliseconds=$scriptMs;
        ObservedHostMilliseconds=$clock.Elapsed.TotalMilliseconds;PresentCount=$frames.Count;
        CoverageMilliseconds=($times[-1]-$times[0])/1000000.0;MedianMs=Percentile $intervals .5;P95Ms=Percentile $intervals .95;
        Over33=@($intervals|Where-Object {$_ -gt 33}).Count;Over50=@($intervals|Where-Object {$_ -gt 50}).Count;MaxMs=($intervals|Measure-Object -Maximum).Maximum;
        PresentNanoseconds=$times;IntervalsMs=$intervals;Surface=$surface;Raw='artifacts/'+$rawFile;
        InAppFrames=@($perf|Where-Object Kind -eq 'frames');Resources=@($resources|Select-Object -Last 1);Memory=$memory}
    $runs.Add($run)
    & (Join-Path $PSScriptRoot 'Capture-AndroidScene.ps1') -Device $device -Name "$Tag-$sample-after"
    Write-Output ("{5} {0}/{1}: {2} presents; median {3:N2} ms; p95 {4:N2} ms" -f $sample,$Samples,$frames.Count,$run.MedianMs,$run.P95Ms,$Workload)
    [IO.File]::WriteAllText((Join-Path $artifacts "$Tag-incomplete.json"),(@{Complete=$false;Samples=$runs.ToArray()}|ConvertTo-Json -Depth 10)+"`n",[Text.UTF8Encoding]::new($false))
}
$kept=@($runs | Where-Object {-not $_.Warmup} | ForEach-Object {$_.IntervalsMs})
$method='SurfaceFlinger actual-present intervals for the app SurfaceView BLAST buffer; polled during one 10-second touch swipe per run. Deduplicated ring-buffer samples; first run excluded as warm-up.'
$limitation='Drag workload'
if($Workload -eq 'publication-burst'){
    $method="SurfaceFlinger actual-present intervals for the app SurfaceView BLAST buffer; polled for $BurstSeconds s from the opening placement's OK while the opponent's paced moves publish (End Turn tapped once after 3 s). In-app RequestAnimationFrame intervals and scene work per burst from PocketEngine.Perf lines; PSS from dumpsys meminfo after the burst. Deduplicated ring-buffer samples; first run excluded as warm-up."
    $limitation='SurfaceFlinger presents only when the scene changes, so its intervals include idle gaps between paced opponent moves; read the in-app RequestAnimationFrame intervals (InAppFrames) for UI-thread stalls. Information only, not an A5 acceptance measure.'
}
$result=[ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');Tag=$Tag;APK=(Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant();
    Model=((& $adb -s $device shell getprop ro.product.model)-join '').Trim();OS=((& $adb -s $device shell getprop ro.build.version.release)-join '').Trim();
    Workload=$Workload;
    Method=$method;
    Path=@($SourceX,$SourceY,$TargetX,$TargetY);ScrollHandBeforeDrag=[bool]$ScrollHand;Samples=$runs.ToArray();
    MedianMs=if($kept.Count){Percentile $kept .5}else{$null};P95Ms=if($kept.Count){Percentile $kept .95}else{$null};
    MeetsTimingTarget=($Workload -eq 'drag' -and $Samples -eq 5 -and $kept.Count -gt 0 -and @($runs|Where-Object {$_.CoverageMilliseconds -lt 8000}).Count -eq 0 -and (Percentile $kept .5) -le 33 -and (Percentile $kept .95) -le 50);
    Limitations=@($limitation,
        'Buffer-present gaps include input dispatch/compositor scheduling; not GPU execution duration','Native screenshot review must confirm source selection and a real drag','New prepared process each run; filesystem/font/driver caches retained','Hosted CI and Windows VM acceptance separate')}
[IO.File]::WriteAllText((Join-Path $artifacts "$Tag.json"),($result|ConvertTo-Json -Depth 12)+"`n",[Text.UTF8Encoding]::new($false))
