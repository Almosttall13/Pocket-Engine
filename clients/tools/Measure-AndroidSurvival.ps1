param(
    [Parameter(Mandatory)][string]$ApkPath, [string]$Device='',
    [ValidatePattern('^[a-z0-9-]+$')][string]$Tag='survival',
    [ValidateRange(300,900)][int]$DurationSeconds=300
)
$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'Invoke-ClientAdb.ps1')
$adb=Join-Path $clientRoot '.toolchain/android-sdk/platform-tools/adb.exe'
$apk=(Resolve-Path -LiteralPath $ApkPath).Path
$artifacts=Join-Path $clientRoot 'artifacts'; $package='org.pocketengine.client'
$devices=@(& $adb devices | Select-String '^(\S+)\s+device$' | ForEach-Object {$_.Matches[0].Groups[1].Value})
if($Device){$devices=@($devices | Where-Object {$_ -eq $Device})}
if($devices.Count -ne 1){throw 'Select exactly one authorized device.'}
$device=$devices[0]
function Adb([string[]]$Arguments){
    return @(Invoke-ClientAdb -AdbPath $adb -Device $device -Arguments $Arguments)
}
function ProcessId(){return ((Adb @('shell','pidof',$package)) -join '').Trim()}
function Focused(){return ((Adb @('shell','dumpsys','window') | Select-String mCurrentFocus) -join '') -match 'org\.pocketengine\.client/'}
if(-not(Focused)){throw 'Start the prepared turn and leave Pocket Engine focused.'}
$appProcess=ProcessId
$remote=((Adb @('shell','pm','path',$package)) -join '').Trim() -replace '^package:',''
if($remote -notmatch '^/data/app/[A-Za-z0-9_~+/=.-]+/base\.apk$'){throw 'Unexpected installed APK path.'}
$installed=Join-Path $artifacts "installed-$Tag.apk"
Adb @('pull',$remote,$installed) | Out-Null
if((Get-FileHash $installed).Hash -ne (Get-FileHash $apk).Hash){throw 'Installed APK identity mismatch.'}
$activity=((Adb @('shell','cmd','package','resolve-activity','--brief',$package)) | Select-Object -Last 1).Trim()
if($activity -notmatch '^org\.pocketengine\.client/[A-Za-z0-9_.]+$'){throw 'Unexpected activity.'}
$snapshots=[Collections.Generic.List[object]]::new()
$result=[ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');Status='Running';Failure=$null;
    APK=(Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant();
    Model=((Adb @('shell','getprop','ro.product.model')) -join '').Trim();OS=((Adb @('shell','getprop','ro.build.version.release')) -join '').Trim();
    VirtualDevice=(((Adb @('shell','getprop','ro.kernel.qemu')) -join '').Trim() -eq '1');
    GuestMemory=(Adb @('shell','cat','/proc/meminfo') | Select-Object -First 3);
    Workload='60 seconds idle, then at least five minutes of Full inspection/rules scrolling, locale/text-scale changes and hand scrolling. Resource sampling every 10 seconds; no force-stop, fixture reload, backgrounding or activity recreation during the measured workload.';
    DurationSeconds=$DurationSeconds;MeasuredSeconds=0;Cycles=0;SameProcess=$false;ResourceEvents=@();Snapshots=@();
    Pass=$false;Limitations=@('Synthetic inspection/resource churn; complete prepared-turn gameplay observed separately','PSS/RSS/graphics are process measurements and are not the artwork ledger','Does not certify physical-phone GPU/thermal behavior or hosted CI')}
function Save(){
    $result.Snapshots=$snapshots.ToArray()
    [IO.File]::WriteAllText((Join-Path $artifacts "$Tag.json"),($result|ConvertTo-Json -Depth 14)+"`n",[Text.UTF8Encoding]::new($false))
}
function Snapshot([string]$Name){
    if((ProcessId) -ne $appProcess){throw 'Application process changed during the survival workload.'}
    $memory=Adb @('shell','dumpsys','meminfo',$package)
    $rawName="$Tag-$Name-memory.txt"
    [IO.File]::WriteAllLines((Join-Path $artifacts $rawName),[string[]]$memory,[Text.UTF8Encoding]::new($false))
    $text=$memory -join "`n"
    $snap=[ordered]@{Name=$Name;Raw='artifacts/'+$rawName;PSSKiB=$null;RSSKiB=$null}
    if($text -match 'TOTAL PSS:\s+(\d+)'){$snap.PSSKiB=[long]$Matches[1]}
    if($text -match 'TOTAL RSS:\s+(\d+)'){$snap.RSSKiB=[long]$Matches[1]}
    $snapshots.Add($snap); Save
}
try {
    Adb @('shell','input','keyevent','KEYCODE_BACK') | Out-Null
    # One explicit request enables periodic sampling before idle. Later samples
    # read logcat only, so they cannot reset activity/surface ownership mid-run.
    Adb @('shell','am','start','-f','0x20000000','-n',$activity,'--ez','pocketengine.diagnostics.resources','true') | Out-Null
    Write-Output 'Waiting 60 seconds at idle before the memory sample.'
    for($i=0;$i -lt 60;$i++){Start-Sleep -Seconds 1;if($i%10 -eq 0 -and (ProcessId) -ne $appProcess){throw 'Process lost during idle.'}}
    Snapshot 'idle60'
    $before=Adb @('logcat','-d',"--pid=$appProcess",'-v','brief')
    if(($before -join "`n") -notmatch 'PocketEngine.Resources '){throw 'This APK does not support resource sampling.'}
    $clock=[Diagnostics.Stopwatch]::StartNew(); $nextSample=60
    while($clock.Elapsed.TotalSeconds -lt $DurationSeconds){
        if((ProcessId) -ne $appProcess){throw 'Application process changed during the survival workload.'}
        if(-not(Focused)){throw 'App lost focus; survival workload interrupted.'}
        Adb @('shell','input','tap','360','800') | Out-Null
        Start-Sleep -Milliseconds 600
        Adb @('shell','input','swipe','500','1200','500','600','350') | Out-Null
        Adb @('shell','input','keyevent','KEYCODE_BACK') | Out-Null
        Adb @('shell','input','tap','470','90') | Out-Null
        Start-Sleep -Milliseconds 600
        Adb @('shell','input','tap','565','90') | Out-Null
        Start-Sleep -Milliseconds 600
        Adb @('shell','input','swipe','650','1350','80','1350','350') | Out-Null
        Adb @('shell','input','swipe','80','1350','650','1350','350') | Out-Null
        $result.Cycles++
        if($clock.Elapsed.TotalSeconds -ge $nextSample){
            Snapshot "second$nextSample"
            & (Join-Path $PSScriptRoot 'Capture-AndroidScene.ps1') -Device $device -Name "$Tag-second$nextSample"
            Write-Output ("Survival: {0:N0} seconds; {1} inspection/locale/text/scroll cycles; same process" -f $clock.Elapsed.TotalSeconds,$result.Cycles)
            $nextSample+=60
        }
    }
    $result.MeasuredSeconds=$clock.Elapsed.TotalSeconds
    Snapshot 'after'
    $logs=Adb @('logcat','-d',"--pid=$appProcess",'-v','brief')
    $events=@($logs | ForEach-Object {if($_ -match 'PocketEngine.Resources (\{.+\})'){$Matches[1]|ConvertFrom-Json}})
    $result.ResourceEvents=$events
    [IO.File]::WriteAllLines((Join-Path $artifacts "$Tag-process.log"),[string[]]$logs,[Text.UTF8Encoding]::new($false))
    if(($logs -join "`n") -match 'FATAL EXCEPTION|UNHANDLED EXCEPTION|PocketEngine display watchdog activated|Client operation failed:'){throw 'Application fault or watchdog activation during survival workload.'}
    if($events.Count -lt 20){throw 'Insufficient periodic resource samples.'}
    foreach($event in $events){
        if($event.Artwork.PeakBytes -gt $event.ArtworkBudgetBytes -or $event.Artwork.OwnedBytes+$event.Artwork.ReservedBytes -gt $event.ArtworkBudgetBytes){throw 'Artwork budget exceeded.'}
        if($event.Text.Entries -gt 256 -or $event.Text.EstimatedBytes -gt 2*1024*1024){throw 'Text cache budget exceeded.'}
    }
    if(-not @($events|Where-Object InputAdmitted -eq $true).Count){throw 'No admitted live publication was sampled.'}
    $result.SameProcess=((ProcessId) -eq $appProcess); $result.Pass=$result.SameProcess -and $result.MeasuredSeconds -ge 300
    $result.Status='Completed'; Save
    Write-Output ("Completed {0:N1} seconds, {1} cycles and {2} resource samples without process loss." -f $result.MeasuredSeconds,$result.Cycles,$events.Count)
} catch { $result.Status='Failed'; $result.Failure=$_.Exception.Message; throw }
finally {
    Save
    if(((& $adb -s $device shell pidof $package)-join '').Trim() -eq $appProcess -and (Focused)){
        & $adb -s $device shell am start -f 0x20000000 -n $activity --ez pocketengine.diagnostics.resources false | Out-Null
    }
}
