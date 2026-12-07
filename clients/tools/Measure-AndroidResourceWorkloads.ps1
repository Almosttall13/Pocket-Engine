param(
    [Parameter(Mandatory)][string]$Device,
    [Parameter(Mandatory)][string]$ApkPath,
    [ValidatePattern('^[a-z0-9-]+$')][string]$Tag='resource-workloads',
    [ValidateSet(620,650)][int]$StartY=650
)
$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'Invoke-ClientAdb.ps1')
$adb=Join-Path $clientRoot '.toolchain/android-sdk/platform-tools/adb.exe'
$apk=(Resolve-Path -LiteralPath $ApkPath).Path
$metadataPath=[IO.Path]::ChangeExtension($apk,'.json')
$build=Get-Content -LiteralPath $metadataPath -Raw|ConvertFrom-Json
if(-not $build.ResourceWorkloadVerification -or -not $build.ResourceProbeAssemblyInAPK){throw 'Use an identified FullAot resource-verification APK.'}
if((Get-FileHash $apk).Hash.ToLowerInvariant() -ne $build.SHA256){throw 'APK/build metadata mismatch.'}
$artifacts=Join-Path $clientRoot 'artifacts'; $package='org.pocketengine.client'
if(Test-Path -LiteralPath (Join-Path $artifacts "$Tag.json")){throw 'This resource-workload tag already exists. Use a new tag to preserve the earlier observation.'}
$records=[Collections.Generic.List[object]]::new();$resources=[Collections.Generic.List[object]]::new()
$seen=[Collections.Generic.HashSet[string]]::new();$seenResources=[Collections.Generic.HashSet[string]]::new()
$fragments=@{}
$memories=[Collections.Generic.List[object]]::new();$raw=@();$appProcess='';$latest=$null
$report=[ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');Tag=$Tag;Status='Started';Pass=$false;Build=$build;HarnessSHA256=(Get-FileHash -LiteralPath $PSCommandPath).Hash.ToLowerInvariant();
    Scope='Native production controls/codec/compositor in a separate verification APK. Normal 16 MiB gallery, explicit 1 KiB denial, and 16 MiB pinned-raster pressure are separate. Pinned artwork pressure is not an OS-wide low-memory/LMK simulation.';
    Method='Same process throughout. No host builds/tests during observation. Five-minute pressure churn, followed by internal timer release of pins at 330 seconds of admitted-session time. No activity intent during that window or renewal observation. Passive read-only gallery header taps keep the screen awake; no device settings changed.';
    Environment=$null;Gallery=$null;DeniedArt=$null;Pressure=$null;Teardowns=@();Captures=@();Failure=$null}
function Adb([string[]]$a){@(Invoke-ClientAdb -AdbPath $adb -Device $Device -Arguments $a)}
function ProcessId(){((& $adb -s $Device shell pidof $package) -join '').Trim()}
function Focused(){((Adb @('shell','dumpsys','window')|Select-String 'mCurrentFocus') -join '') -match 'org\.pocketengine\.client/'}
function Save(){
    $report.Events=$records.ToArray();$report.OtherProcessArtworkEvents=$resources.ToArray();$report.Memory=$memories.ToArray()
    [IO.File]::WriteAllText((Join-Path $artifacts "$Tag.json"),($report|ConvertTo-Json -Depth 20)+"`n",[Text.UTF8Encoding]::new($false))
    if($raw.Count){[IO.File]::WriteAllLines((Join-Path $artifacts "$Tag-process.log"),[string[]]$raw,[Text.UTF8Encoding]::new($false))}
}
function Poll(){
    if((ProcessId) -ne $appProcess){throw 'Application process changed during native resource observation.'}
    if(-not(Focused)){throw 'Reference app lost focus; unlock/return before starting another run.'}
    $script:raw=Adb @('logcat','-d',"--pid=$appProcess",'-v','brief')
    if(($raw -join "`n") -match 'FATAL EXCEPTION|UNHANDLED EXCEPTION|PocketEngine display watchdog activated|Client operation failed:|Artwork capacity observer failed'){throw 'Application fault/watchdog/observer failure.'}
    foreach($line in $raw){
        if($line -match 'PocketEngine.WorkloadPart (\d+):(\d+):(\d+):([A-Za-z0-9+/=]+)$'){
            $sequence=$Matches[1];$index=[int]$Matches[2];$count=[int]$Matches[3];$part=$Matches[4]
            if($count -lt 1 -or $count -gt 32 -or $index -ge $count){throw 'Invalid workload fragment header.'}
            if(-not $fragments.ContainsKey($sequence)){$fragments[$sequence]=@{Count=$count;Parts=@{}}}
            $entry=$fragments[$sequence]
            if($entry.Count -ne $count){throw 'Workload fragment count changed.'}
            $entry.Parts[$index]=$part
            if($entry.Parts.Count -ne $count){continue}
            $encoded=(0..($count-1)|ForEach-Object {$entry.Parts[$_]}) -join ''
            $json=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded))
            if($seen.Add($json)){
                $event=$json|ConvertFrom-Json; $records.Add($event); $script:latest=$event.State
                if($event.State.Failure){throw ('Verification surface failed: '+$event.State.Failure)}
                $a=$event.State.Artwork; $budget=$event.State.ArtworkBudgetBytes
                if($a.OwnedBytes+$a.ReservedBytes -gt $budget -or $a.PeakBytes -gt $budget -or $a.PeakQueued -gt 32 -or $a.Running -gt 1){throw 'Artwork ledger/queue bound exceeded.'}
                if($event.State.Text.Entries -gt 256 -or $event.State.Text.EstimatedBytes -gt 2*1024*1024){throw 'Text cache bound exceeded.'}
                if($a.WorkerFailures -gt 0){throw 'Unexpected artwork worker failure.'}
            }
        } elseif($line -match 'PocketEngine.Resources (\{.+\})'){
            $json=$Matches[1]
            if($seenResources.Add($json)){
                $other=$json|ConvertFrom-Json;$resources.Add($other)
                if($other.Artwork.OwnedBytes+$other.Artwork.ReservedBytes -ne 0){throw 'A second process artwork ledger allocated pixels during verification.'}
            }
        }
    }
}
function WaitState([scriptblock]$Condition,[int]$Seconds=60,[switch]$GalleryWake){
    $clock=[Diagnostics.Stopwatch]::StartNew();$nextWake=0
    while($clock.Elapsed.TotalSeconds -lt $Seconds){
        Poll
        if($latest -and (& $Condition $latest)){return $latest}
        if($GalleryWake -and $clock.Elapsed.TotalSeconds -ge $nextWake){Adb @('shell','input','tap','10','90')|Out-Null;$nextWake+=5}
        Start-Sleep -Milliseconds 500
    }
    throw "No expected workload state within $Seconds seconds."
}
function Command([string]$Mode){
    $before=if($latest){[long]$latest.Run}else{-1}
    Adb @('shell','am','start','-f','0x20000000','-n',$activity,'--es','pocketengine.verify.resources',$Mode)|Out-Null
    if($Mode -eq 'gallery'){WaitState {param($s) $s.Run -gt $before -and $s.Mode -eq 'gallery' -and $s.Phase -eq 'complete'} 180 -GalleryWake}
    elseif($Mode -eq 'stop'){WaitState {param($s) $s.Run -gt $before -and $s.Phase -eq 'stopped'} 60}
    else{WaitState {param($s) $s.Run -gt $before -and $s.Mode -eq $Mode -and $s.Phase -eq 'ready'} 90}
}
function Capture([string]$Name){
    & (Join-Path $PSScriptRoot 'Capture-AndroidScene.ps1') -Device $Device -Name "$Tag-$Name"|Out-Null
    $report.Captures+=@("artifacts/$Tag-$Name.png")
}
function Memory([string]$Name){
    $lines=Adb @('shell','dumpsys','meminfo',$package)
    $file="$Tag-memory-$Name.log";[IO.File]::WriteAllLines((Join-Path $artifacts $file),[string[]]$lines,[Text.UTF8Encoding]::new($false))
    $memories.Add([ordered]@{Stage=$Name;UTC=[DateTimeOffset]::UtcNow.ToString('o');Raw="artifacts/$file";
        Summary=@($lines|Select-String 'TOTAL PSS:|TOTAL RSS:|TOTAL SWAP|Java Heap:|Native Heap:|Graphics:|Code:|Stack:|Private Other:'|ForEach-Object {$_.ToString().Trim()})})
}
function StartMatch(){
    Start-Sleep -Milliseconds 700
    Adb @('shell','input','tap','595',"$StartY")|Out-Null
    WaitState {param($s) $s.InputAdmitted -and $s.BothEnergyPreviews}
}
function PlayTurn(){
    Adb @('shell','input','tap','120',"$StartY")|Out-Null
    $null=WaitState {param($s) $s.Targeting -and $s.InputAdmitted}
    $activeY=if($StartY -eq 650){845}else{820}
    Adb @('shell','input','tap','360',"$activeY")|Out-Null
    $attached=WaitState {param($s) $s.ActiveEnergyCount -eq 1 -and $s.InputAdmitted -and -not $s.Targeting}
    Adb @('shell','input','tap','595',"$StartY")|Out-Null
    $turn=WaitState {param($s) $s.Turn -eq 5 -and $s.ActiveEnergyCount -eq 1 -and $s.InputAdmitted -and $s.BothEnergyPreviews}
    return [ordered]@{AfterEnergy=$attached;AfterHeuristic=$turn}
}
function StopMode(){
    $stopped=Command 'stop'
    if($stopped.Artwork.OwnedBytes -ne 0 -or $stopped.Artwork.ReservedBytes -ne 0 -or $stopped.Artwork.LiveLeases -ne 0){throw 'Artwork teardown did not reach zero.'}
    $report.Teardowns+=@($stopped);Save
}
try{
    $policy=(Adb @('shell','dumpsys','window','policy')) -join "`n"
    if($policy -match '(?m)^\s*(?:showing|mIsShowing|mShowingLockscreen)=true\b'){throw 'Unlock the reference device before starting.'}
    $display=(Adb @('shell','wm','size')) -join ''
    if($display -notmatch '720x1600'){throw 'Use the observed 720x1600 reference layout for this script.'}
    Adb @('install','-r','--no-streaming',$apk)|Out-Null
    $installedPath=((Adb @('shell','pm','path',$package))|Select-Object -First 1) -replace '^package:',''
    $installedHash=((Adb @('shell','sha256sum',$installedPath)) -join '').Split(' ')[0]
    if($installedHash -ne $build.SHA256){throw 'Installed APK identity does not match the verification build.'}
    $report.InstalledSHA256=$installedHash
    $activity=((Adb @('shell','cmd','package','resolve-activity','--brief',$package))|Select-Object -Last 1).Trim()
    if($activity -notmatch '^org\.pocketengine\.client/[A-Za-z0-9_.]+$'){throw 'Unexpected activity.'}
    Adb @('shell','am','force-stop',$package)|Out-Null
    Adb @('shell','am','start','-n',$activity)|Out-Null
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while(-not $appProcess){$appProcess=ProcessId;if($clock.Elapsed.TotalSeconds -gt 30){throw 'No app process.'};Start-Sleep -Milliseconds 250}
    while(-not(Focused)){if($clock.Elapsed.TotalSeconds -gt 60){throw 'Reference activity did not become focused.'};Start-Sleep -Milliseconds 250}
    $null=WaitState {param($s) $s.Phase -eq 'idle'}
    $report.Environment=[ordered]@{Model=((Adb @('shell','getprop','ro.product.model')) -join '');OS=((Adb @('shell','getprop','ro.build.version.release')) -join '');
        API=((Adb @('shell','getprop','ro.build.version.sdk')) -join '');MemoryTotal=(Adb @('shell','cat','/proc/meminfo')|Select-String '^MemTotal:'|ForEach-Object {$_.ToString().Trim()});
        ABI=((Adb @('shell','getprop','ro.product.cpu.abi')) -join '');Display=$display;Density=(Adb @('shell','wm','density'));OSFontScale=(Adb @('shell','settings','get','system','font_scale'));
        Battery=@(Adb @('shell','dumpsys','battery')|Select-String 'powered:|status:|level:|temperature:'|ForEach-Object {$_.ToString().Trim()})}
    Adb @('shell','am','start','-f','0x20000000','-n',$activity,'--ez','pocketengine.diagnostics.resources','true')|Out-Null
    Memory 'before';Save

    $gallery=Command 'gallery'
    if($gallery.GalleryCases -ne 4 -or $gallery.GallerySeen -ne 40 -or $gallery.ReadyArt -ne $gallery.VisibleArt -or $gallery.Artwork.Denials -ne 0){throw 'Native normal-art gallery did not pass all cases.'}
    $report.Gallery=$gallery;Capture 'gallery';Memory 'gallery';StopMode
    Write-Output 'Native gallery: forty Board samples and one Full passed all four locale/text-scale cases.'

    $null=Command 'deny';$null=StartMatch
    $denied=WaitState {param($s) $s.InputAdmitted -and $s.DeniedArt -gt 0 -and $s.ReadyArt -eq 0}
    $play=PlayTurn
    $report.DeniedArt=[ordered]@{Ready=$denied;Play=$play}
    Capture 'denied-playable';StopMode
    Write-Output 'Native 1 KiB denial: real Energy attachment and turn 3 to 5 passed.'

    $null=Command 'pressure';$started=StartMatch
    if($started.PinnedLeases -eq 0 -or $started.ReleaseAfterSeconds -ne 330){throw 'Wrong native pinned-pressure configuration.'}
    $work=[Diagnostics.Stopwatch]::StartNew();$play=PlayTurn;$cycles=0;$nextMemory=60
    $activeY=if($StartY -eq 650){845}else{820}
    $lastBeat=$latest.Heartbeat;$lastAdvance=[Diagnostics.Stopwatch]::StartNew()
    while($work.Elapsed.TotalSeconds -lt 300){
        Poll
        if($latest.Heartbeat -gt $lastBeat){$lastBeat=$latest.Heartbeat;$lastAdvance.Restart()}
        elseif($lastAdvance.Elapsed.TotalSeconds -gt 20){throw 'UI heartbeat stopped advancing.'}
        if($latest.Phase -ne 'ready' -or $latest.Mode -ne 'pressure'){throw 'Pinned pressure ended before the five-minute workload.'}
        $priorInspection=$latest.InspectionEpoch
        Adb @('shell','input','tap','360',"$activeY")|Out-Null;Start-Sleep -Milliseconds 600
        $null=WaitState {param($s) $s.InspectionOpen -and $s.InspectionEpoch -gt $priorInspection -and $s.InputAdmitted} 15
        Adb @('shell','input','swipe','500','1200','500','600','350')|Out-Null
        Adb @('shell','input','keyevent','KEYCODE_BACK')|Out-Null
        Adb @('shell','input','tap','470','90')|Out-Null;Start-Sleep -Milliseconds 400
        Adb @('shell','input','tap','565','90')|Out-Null;Start-Sleep -Milliseconds 400
        Adb @('shell','input','swipe','650','1350','80','1350','350')|Out-Null
        Adb @('shell','input','swipe','80','1350','650','1350','350')|Out-Null
        $cycles++
        if($work.Elapsed.TotalSeconds -ge $nextMemory){Memory "pressure$nextMemory";Capture "pressure$nextMemory";Save;Write-Output "Pinned pressure: $nextMemory seconds, $cycles responsive cycles";$nextMemory+=60}
    }
    $measured=$work.Elapsed.TotalSeconds
    $priorInspection=$latest.InspectionEpoch
    Adb @('shell','input','tap','360',"$activeY")|Out-Null
    $held=WaitState {param($s) $s.Phase -eq 'ready' -and $s.InspectionOpen -and $s.InspectionEpoch -gt $priorInspection -and $s.InspectionDeniedArt -gt 0 -and $s.InputAdmitted} 20
    Capture 'held-full-denied'
    $report.Pressure=[ordered]@{MeasuredSeconds=$measured;Cycles=$cycles;Play=$play;HeldFull=$held;RenewedFull=$null;SameProcess=$true;NoIntentOrRebuildDuringRenewal=$true;RenewalAccepted=$false};Save
    # No new intent, redraw command, locale change or touch between this denied
    # Full and the timer release: observe genuine capacity-triggered renewal.
    $renewed=WaitState {param($s) $s.Phase -eq 'released' -and $s.ReleaseOrigin -eq 'timer' -and $s.InspectionOpen -and $s.InspectionArtReady -and $s.InspectionDeniedArt -eq 0 -and $s.InputAdmitted} 60
    if($held.InspectionEpoch -ne $renewed.InspectionEpoch -or $held.SurfaceChanges -ne $renewed.SurfaceChanges -or $renewed.PinnedLeases -ne 0){throw 'Renewal replaced the inspection or transitioned the surface.'}
    Capture 'same-full-renewed';Memory 'released'
    $report.Pressure.RenewedFull=$renewed;$report.Pressure.RenewalAccepted=$true
    StopMode
    if($resources.Count -lt 20){throw 'Insufficient separate process-ledger samples.'}
    $report.Status='Completed';$report.Pass=$true;Save
    Write-Output "Completed native resource workloads: $([Math]::Round($measured,1)) seconds of pinned pressure, $cycles cycles, all ledgers retired."
} catch{
    $report.Status='Failed';$report.Failure=$_.Exception.Message;Save;throw
} finally{
    if($appProcess -and (ProcessId) -eq $appProcess -and (Focused)){
        Adb @('shell','am','start','-f','0x20000000','-n',$activity,'--ez','pocketengine.diagnostics.resources','false')|Out-Null
    }
}
