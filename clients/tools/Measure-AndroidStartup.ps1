param(
    [ValidateRange(1,10)][int]$Samples=5,
    [ValidatePattern('^[a-z0-9-]+$')][string]$Tag='baseline',
    # The empty table's Start, then the New match sheet's Start pinned at the sheet's foot. Both defaults were observed on the
    # 720 x 1600 reference phone (2026-12-10): supply observed coordinates for another display.
    [int]$StartX=565, [int]$StartY=721,
    [int]$NewMatchStartX=360, [int]$NewMatchStartY=1440,
    [string]$ApkPath='',
    [string]$BuildConfiguration='Untrimmed, non-AOT, dynamic JNI',
    [string]$Device='',
    [switch]$SkipInstall
)
$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'Invoke-ClientAdb.ps1')
$adb=Join-Path $clientRoot '.toolchain/android-sdk/platform-tools/adb.exe'
$apk=Join-Path $clientRoot 'PocketEngine.Client.Android/bin/Release/net10.0-android/org.pocketengine.client-Signed.apk'
if($ApkPath){$apk=(Resolve-Path -LiteralPath $ApkPath).Path}
$package='org.pocketengine.client'
$devices=@(& $adb devices | Select-String '^([^\s]+)\s+device$' | ForEach-Object {$_.Matches[0].Groups[1].Value})
if($Device){$devices=@($devices | Where-Object {$_ -eq $Device})}
if($devices.Count -ne 1){throw 'Connect and authorize exactly one reference device.'}
$device=$devices[0]
function Adb([string[]]$Arguments){
    return @(Invoke-ClientAdb -AdbPath $adb -Device $device -Arguments $Arguments)
}
function RequireUnlocked(){
    $policy=(Adb @('shell','dumpsys','window','policy')) -join "`n"
    if($policy -match '(?m)^\s*(?:showing|mIsShowing|mShowingLockscreen)=true\b'){
        throw 'Unlock the device before measuring startup; a locked screen is not a usable-board timing sample.'
    }
}
function Property([string]$Name){return ((Adb @('shell','getprop',$Name)) -join '').Trim()}
$activity=((Adb @('shell','cmd','package','resolve-activity','--brief',$package)) | Select-Object -Last 1).Trim()
if($activity -notmatch '^org\.pocketengine\.client/[A-Za-z0-9_.]+$'){throw 'Unexpected activity.'}
$display=Adb @('shell','wm','size')
if($StartX -eq 565 -and $StartY -eq 721 -and ($display -join '') -notmatch '720x1600'){
    throw 'Default Start coordinates are for the visually verified 720x1600 reference phone. Supply observed coordinates for another display.'
}
if(-not $SkipInstall){Adb @('install','-r','--no-streaming',$apk) | Out-Null}
$environment=[ordered]@{
    Model=Property 'ro.product.model'; OS=Property 'ro.build.version.release'; Build=Property 'ro.build.display.id'; ABI=Property 'ro.product.cpu.abi';
    Display=$display; Density=(Adb @('shell','wm','density')); OSFontScale=(Adb @('shell','settings','get','system','font_scale'));
    AirplaneMode=(Adb @('shell','settings','get','global','airplane_mode_on'));
    Battery=(Adb @('shell','dumpsys','battery') | Select-String 'powered:|status:|level:|temperature:' | ForEach-Object {$_.ToString().Trim()});
}
$artifactRoot=Join-Path $clientRoot 'artifacts'; [IO.Directory]::CreateDirectory($artifactRoot) | Out-Null
$runs=[Collections.Generic.List[object]]::new()
for($sample=1;$sample -le $Samples;$sample++){
    RequireUnlocked
    Adb @('shell','am','force-stop',$package) | Out-Null
    $hostClock=[Diagnostics.Stopwatch]::StartNew()
    Adb @('shell','am','start','-n',$activity) | Out-Null
    $appProcess=''; $tapped=$false; $dealt=$false; $events=@(); $logs=@(); $ready=$null
    while($hostClock.Elapsed.TotalSeconds -lt 60){
        # pidof legitimately exits 1 before the new process exists.
        if(-not $appProcess){$appProcess=((& $adb -s $device shell pidof $package) -join '').Trim()}
        if($appProcess){
            $logs=Adb @('logcat','-d',"--pid=$appProcess",'-v','brief')
            if(($logs -join "`n") -match 'FATAL EXCEPTION|UNHANDLED EXCEPTION|PocketEngine display watchdog activated|Client operation failed:'){throw 'Application failure during startup.'}
            $events=@($logs | ForEach-Object {if($_ -match 'PocketEngine.Startup (\{.+\})'){$Matches[1]|ConvertFrom-Json}})
            if(-not $tapped -and @($events | Where-Object Milestone -eq 'preview-layout-ready').Count){
                # LayoutUpdated precedes native input/render dispatch. Include the
                # settling delay in the reported total rather than subtracting it.
                Start-Sleep -Milliseconds 700
                $focus=(Adb @('shell','dumpsys','window') | Select-String 'mCurrentFocus') -join ''
                if($focus -notmatch 'org\.pocketengine\.client/'){throw 'Unlock the phone and return to Pocket Engine before measuring.'}
                Adb @('shell','input','tap',"$StartX","$StartY") | Out-Null
                $tapped=$true
            }
            # Start opens New match; its own Start (the remembered or first decks) deals the match at your opening placement.
            if($tapped -and -not $dealt -and @($events | Where-Object Milestone -eq 'new-match-ready').Count){
                Start-Sleep -Milliseconds 700
                Adb @('shell','input','tap',"$NewMatchStartX","$NewMatchStartY") | Out-Null
                $dealt=$true
            }
            $ready=$events | Where-Object Milestone -eq 'live-input-ready' | Select-Object -First 1
            if($ready){break}
        }
        Start-Sleep -Milliseconds 100
    }
    $rawName="android-startup-$Tag-$sample.log"
    [IO.File]::WriteAllLines((Join-Path $artifactRoot $rawName),[string[]]$logs,[Text.UTF8Encoding]::new($false))
    if(-not $ready){
        $failure=[ordered]@{Sample=$sample;Failure='No authorized live-input-ready milestone within 60 seconds';Log='artifacts/'+$rawName;Events=$events}
        $runs.Add($failure)
        [IO.File]::WriteAllText((Join-Path $artifactRoot "android-startup-$Tag-incomplete.json"),(@{Tag=$Tag;Complete=$false;Samples=$runs.ToArray()}|ConvertTo-Json -Depth 15)+"`n",[Text.UTF8Encoding]::new($false))
        throw 'No authorized live-input-ready milestone within 60 seconds; retained raw log and partial samples.'
    }
    $start=$events | Where-Object Milestone -eq 'start-requested' | Select-Object -First 1
    $preview=$events | Where-Object Milestone -eq 'preview-layout-ready' | Select-Object -First 1
    $run=[ordered]@{Sample=$sample;ProcessToLiveInputMs=$ready.ProcessMilliseconds;ProcessToPreviewLayoutMs=$preview.ProcessMilliseconds;
        StartToLiveInputMs=($ready.ProcessMilliseconds-$start.ProcessMilliseconds);HostObservedMs=$hostClock.Elapsed.TotalMilliseconds;
        Events=$events;Log='artifacts/'+$rawName;
        Battery=(Adb @('shell','dumpsys','battery') | Select-String 'powered:|status:|level:|temperature:' | ForEach-Object {$_.ToString().Trim()})}
    $runs.Add($run)
    [IO.File]::WriteAllText((Join-Path $artifactRoot "android-startup-$Tag-incomplete.json"),(@{Tag=$Tag;Complete=$false;Samples=$runs.ToArray()}|ConvertTo-Json -Depth 15)+"`n",[Text.UTF8Encoding]::new($false))
    Write-Output ("Sample {0}/{1}: process to live input {2:N0} ms; preview {3:N0} ms; Start to input {4:N0} ms" -f $sample,$Samples,$run.ProcessToLiveInputMs,$run.ProcessToPreviewLayoutMs,$run.StartToLiveInputMs)
}
function Median([double[]]$values){
    $sorted=@($values | Sort-Object); $middle=[int][Math]::Floor($sorted.Count/2)
    if($sorted.Count%2){return $sorted[$middle]} return ($sorted[$middle-1]+$sorted[$middle])/2
}
$median=Median @($runs | ForEach-Object {$_.ProcessToLiveInputMs})
# The owner's A5 endpoints (2026-12-12): launch to the usable start screen, and the New match sheet's Start to a playable deal.
$startScreenMedian=Median @($runs | ForEach-Object {$_.ProcessToPreviewLayoutMs})
$dealMedian=Median @($runs | ForEach-Object {$_.StartToLiveInputMs})
$result=[ordered]@{Date=[DateTimeOffset]::Now.ToString('yyyy-MM-dd');Tag=$Tag;Environment=$environment;
    APK=[ordered]@{SHA256=(Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant();Bytes=(Get-Item $apk).Length;InstalledByHarness=(-not $SkipInstall);Configuration=$BuildConfiguration};
    Endpoint='Android process-start monotonic clock to authorized live publication laid out and input admitted (a new match at your opening placement); includes automated explicit Start and the New match sheet''s Start. Physical presentation/readability and normal-art completion verified separately.';
    Conditions='Force-stopped new process each run; app/OS filesystem caches retained, no reboot/data clear; English 1x; two 700 ms native-input settling delays included; USB charging/network state recorded; no device settings changed';
    Samples=$runs.ToArray();MedianMs=$median;
    StartScreen=[ordered]@{Endpoint='Process start to the start screen laid out with input admitted (preview-layout-ready)';TargetMs=4000;MedianMs=$startScreenMedian;MeetsTimingTarget=($Samples -eq 5 -and $startScreenMedian -le 4000)};
    Deal=[ordered]@{Endpoint='New match sheet Start (start-requested) to the opening placement laid out with input admitted (live-input-ready)';TargetMs=2000;MedianMs=$dealMedian;MeetsTimingTarget=($Samples -eq 5 -and $dealMedian -le 2000)};
    Limitations=@('Layout/admission milestone is not a GPU-present timestamp','Start injection includes ADB polling latency','No reference drag/memory/emulator or owner acceptance implied')}
$path=Join-Path $artifactRoot "android-startup-$Tag.json"
[IO.File]::WriteAllText($path,($result|ConvertTo-Json -Depth 15)+"`n",[Text.UTF8Encoding]::new($false))
Write-Output ("Recorded {0}; medians: start screen {1:N0} ms (target 4,000), Start to deal {2:N0} ms (target 2,000), process to live input {3:N0} ms" -f $path,$startScreenMedian,$dealMedian,$median)
