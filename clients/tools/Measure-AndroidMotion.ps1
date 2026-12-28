# Milestone 7 A0: how smoothly the phone moves one, two and ten cards with each drawing method, or plays each described move. Installs the motion trial beside the game
# (Build-AndroidClient.ps1 -MotionTrial), asks it to measure, and sets the times it logs against the frames SurfaceFlinger presented.
# Runs in PowerShell 7 and Windows PowerShell 5.1.
param(
    [Parameter(Mandatory)][string]$ApkPath,
    [string]$Device='',
    [ValidatePattern('^[a-z0-9-]+$')][string]$Tag='motion',
    [string]$AdbPath='',
    # cards: one, two and ten cards with each drawing method (A0). moves: each of the owner's described moves, played four times.
    # match: the moves of a real match on the real table (A2). opening: the start of a real match, from the deal to the first draw (A4).
    # finish: the moves of a real match, each finished on its way as a tap does; how long the published board takes from there (A5).
    # scroll: every released card that has art in one list, scrolled slowly and fast (Milestone 8 B3).
    # menus: cards that are read, menus, the card browser, the deck editor and the result, each opened and closed (Milestone 9 E4).
    # moments: prepared moves with coins, Special Conditions, an Ability and an Evolve; each coin flip and condition is also measured by itself (Milestone 9 E5).
    # setup: Basics placed for the opening and taken back, a card let go where it can't go, and the hand opened and closed (E5).
    # memory: cards of the hand opened and closed at once, over and over, and what is still held after that (E5).
    [ValidateSet('cards','moves','match','opening','finish','scroll','menus','moments','setup','memory')][string]$Workload='cards',
    [switch]$SkipInstall,
    [ValidateRange(30,600)][int]$InstallSeconds=180
)
$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
$adb=$AdbPath; if(-not $adb){$adb=Join-Path $clientRoot '.toolchain/android-sdk/platform-tools/adb.exe'}
$apk=(Resolve-Path -LiteralPath $ApkPath).Path
$package='org.pocketengine.client.motiontrial'
$devices=@(& $adb devices | Select-String '^(\S+)\s+device$' | ForEach-Object {$_.Matches[0].Groups[1].Value})
if($Device){$devices=@($devices | Where-Object {$_ -eq $Device})}
if($devices.Count -ne 1){throw 'Connect, unlock and authorize exactly one phone.'}
$device=$devices[0]
$artifacts=Join-Path $clientRoot 'artifacts'; [IO.Directory]::CreateDirectory($artifacts)|Out-Null
function Property([string]$Name){return ((& $adb -s $device shell getprop $Name) -join '').Trim()}
function Percentile([double[]]$Values,[double]$Fraction){
    $sorted=@($Values|Sort-Object)
    return [Math]::Round($sorted[[Math]::Max(0,[int][Math]::Ceiling($sorted.Count*$Fraction)-1)],2)
}
if(-not $SkipInstall){
    # Play Protect can hold an install until someone answers it on the phone, and adb then waits without a word.
    $log=Join-Path $artifacts "$Tag-install.txt"
    $install=Start-Process -FilePath $adb -ArgumentList @('-s',$device,'install','-r','--no-streaming',"`"$apk`"") -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.err"
    $null=$install.Handle # keeps the exit code readable in Windows PowerShell
    $clock=[Diagnostics.Stopwatch]::StartNew(); $told=$false
    while(-not $install.WaitForExit(1000)){
        if(-not $told -and $clock.Elapsed.TotalSeconds -gt 45){$told=$true;Write-Output 'INSTALL WAITING: look at the phone; Play Protect may be asking about the app.'}
        if($clock.Elapsed.TotalSeconds -gt $InstallSeconds){$install.Kill();throw "The install did not finish in $InstallSeconds seconds. Answer any question on the phone, then run this again."}
    }
    if($install.ExitCode){throw ('Install failed: '+((Get-Content $log,"$log.err") -join ' '))}
}
$remote=((& $adb -s $device shell pm path $package) -join '').Trim() -replace '^package:',''
$installed=((& $adb -s $device shell sha256sum $remote) -join '').Split(' ')[0]
if($installed -ne (Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant()){throw 'The installed app is not the selected APK.'}
$activity=((& $adb -s $device shell cmd package resolve-activity --brief $package) | Select-Object -Last 1).Trim()
if($activity -notmatch '^org\.pocketengine\.client\.motiontrial/[A-Za-z0-9_.]+$'){throw 'Unexpected activity.'}
& $adb -s $device shell am force-stop $package | Out-Null
& $adb -s $device shell am start -n $activity | Out-Null
$appProcess=''
function MotionLines(){
    return @(& $adb -s $device logcat -d "--pid=$appProcess" -v brief | ForEach-Object {if($_ -match 'PocketEngine\.Motion (\{.+\})'){$Matches[1]|ConvertFrom-Json}})
}
function WaitFor([string]$Name,[int]$Seconds,[scriptblock]$Meanwhile){
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($clock.Elapsed.TotalSeconds -lt $Seconds){
        if($Meanwhile){& $Meanwhile}
        $lines=@(MotionLines)
        if(@($lines|Where-Object Event -eq 'failed').Count){throw ('The trial failed: '+(@($lines|Where-Object Event -eq 'failed')[0].Failure))}
        if(@($lines|Where-Object Event -eq $Name).Count){return}
        Start-Sleep -Milliseconds 300
    }
    throw "The trial did not report '$Name' within $Seconds seconds."
}
for($i=0;$i -lt 40 -and -not $appProcess;$i++){Start-Sleep -Milliseconds 250;$appProcess=((& $adb -s $device shell pidof $package) -join '').Trim()}
if(-not $appProcess){throw 'The trial did not start.'}
WaitFor 'ready' 60
Start-Sleep -Seconds 3 # cards still being prepared in the background are not part of the measurement
if(((& $adb -s $device shell dumpsys window | Select-String mCurrentFocus) -join '') -notmatch 'org\.pocketengine\.client\.motiontrial/'){throw 'The trial is not on screen. Unlock the phone and run this again.'}
$layers=@(& $adb -s $device shell dumpsys SurfaceFlinger --list | Where-Object {$_ -match '^SurfaceView\[org\.pocketengine\.client\.motiontrial/' -and $_ -match '\(BLAST\)#\d+$'})
if($layers.Count -ne 1){throw 'Expected one app SurfaceView BLAST layer.'}
$surface=$layers[0].Trim()
if($surface -match '[\x00-\x1f"''`$;\\]'){throw 'Unexpected surface name.'}
$latency="dumpsys SurfaceFlinger --latency '$surface'"
& $adb -s $device shell "dumpsys SurfaceFlinger --latency-clear '$surface'" | Out-Null
$frames=New-Object 'Collections.Generic.SortedSet[long]'
& $adb -s $device shell am start -f 0x20000000 -n $activity --es pocketengine.verify.motion $(switch($Workload){'moves'{'measure-moves'}'match'{'measure-match'}'opening'{'measure-opening'}'finish'{'measure-finish'}'scroll'{'measure-scroll'}'menus'{'measure-menus'}'moments'{'measure-moments'}'setup'{'measure-setup'}'memory'{'measure-memory'}default{'measure'}}) | Out-Null
# SurfaceFlinger keeps the last 128 frames, about two seconds at 60 Hz: read them faster than that.
WaitFor 'done' $(if($Workload -in 'match','finish','scroll','menus','moments','setup'){600}else{240}) {
    foreach($line in @(& $adb -s $device shell $latency)){
        if($line -match '^\s*(\d+)\s+(\d+)\s+(\d+)\s*$'){
            $present=[long]$Matches[2]
            if($present -gt 0 -and $present -lt [long]::MaxValue){[void]$frames.Add($present)}
        }
    }
}
if($Workload -eq 'memory'){
    $memory=@(MotionLines | Where-Object Event -eq 'memory')[-1].Memory
    [IO.File]::WriteAllText((Join-Path $artifacts "$Tag.json"),([ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');Tag=$Tag;Workload=$Workload;APK=(Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant();Model=(Property 'ro.product.model');Memory=$memory}|ConvertTo-Json -Depth 6)+"`n",(New-Object Text.UTF8Encoding $false))
    $memory | Format-List | Out-String -Width 200 | Write-Output
    Write-Output "$($memory.Closed) cards opened and closed. Pictures in use: $($memory.InUseBefore) before, $($memory.InUseAfter) after. Art held: $($memory.ArtBefore) bytes before, $($memory.ArtAfter) after. Target: the same."
    Write-Output "Results: artifacts/$Tag.json."
    return
}
if($Workload -eq 'finish'){
    # From the tap to the first frame the phone presented with every card where it ends (ShownMs), once the app had drawn the board under them, and once the board had all its pictures.
    # ToldMs, DrawnMs and FreeMs are parts of that: the table knows what to show, the app has drawn it, and the UI thread is free after it. Bakes: printed cards made by then.
    # How long the phone takes to tell the app of a touch is not part of it.
    function Presented([long]$From,$Drawn){
        if($null -eq $Drawn){return $null}
        $frame=$frames.GetViewBetween([long]$Drawn,[long]::MaxValue).Min
        if(-not $frame){return $null}
        return [Math]::Round(($frame-$From)/1000000.0,1)
    }
    $finishes=@(MotionLines | Where-Object Event -eq 'finished' | ForEach-Object {
        $f=$_.Finish; [pscustomobject]@{Round=$f.Round;Method=$f.Method;ShownMs=(Presented $f.StartNs $f.EndNs);BoardMs=(Presented $f.StartNs $f.BoardNs);PicturesMs=(Presented $f.StartNs $f.PicturesNs);
            ToldMs=[Math]::Round(($f.ToldNs-$f.StartNs)/1000000.0,1);DrawnMs=[Math]::Round(($f.BoardNs-$f.StartNs)/1000000.0,1);FreeMs=[Math]::Round(($f.FreeNs-$f.StartNs)/1000000.0,1);Bakes=$f.Bakes}
    })
    [IO.File]::WriteAllText((Join-Path $artifacts "$Tag.json"),([ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');Tag=$Tag;Workload=$Workload;APK=(Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant();Model=(Property 'ro.product.model');Finishes=$finishes}|ConvertTo-Json -Depth 6)+"`n",(New-Object Text.UTF8Encoding $false))
    $finishes | Format-Table -AutoSize | Out-String -Width 200 | Write-Output
    $kept=@($finishes | Where-Object {$_.Round -gt 1})
    foreach($part in 'ShownMs','BoardMs','PicturesMs'){
        $values=@($kept | ForEach-Object {$_.$part} | Where-Object {$null -ne $_})
        if($values.Count){Write-Output "$part of $($values.Count) moves, round 1 left out: median $(Percentile $values .5), 95% within $(Percentile $values .95), worst $(Percentile $values 1).$(if($part -eq 'ShownMs'){' Target: under 100.'})"}
    }
    Write-Output "Results: artifacts/$Tag.json."
    return
}
$runs=@(MotionLines | Where-Object Event -eq 'run' | ForEach-Object {
    $scroll=$_.Scroll; $run=$_.Run; $from=[long]$run.StartNs; $to=[long]$run.EndNs
    # These runs are only a few frames long: from the frame before to the one after, so that a pause at either end counts too.
    $first=$(if($frames.Count -and $frames.Min -le $from){$frames.GetViewBetween($frames.Min,$from).Max}else{$null})
    $next=$(if($frames.Count -and $frames.Max -gt $from){$frames.GetViewBetween($from+1,$frames.Max).Min}else{$null})
    $lead=$(if($first -and $next){[Math]::Round(($next-$first)/1000000.0,1)}else{$null})
    if($Workload -in 'menus','setup' -or $run.Method -match '^(Coins|Status|Cure), '){$last=$frames.GetViewBetween($to,[long]::MaxValue).Min;if($first){$from=$first};if($last){$to=$last}}
    $times=@($frames.GetViewBetween($from,$to))
    $intervals=@(for($i=1;$i -lt $times.Count;$i++){($times[$i]-$times[$i-1])/1000000.0})
    [pscustomobject]@{Round=$run.Round;Method=$run.Method;Cards=$run.Cards;PrepareMs=$run.PrepareMs;Frames=$times.Count
        # How long the last frame before the start stayed on screen. Nothing moves in it yet, so a long one is a late start and not a card that stops.
        LeadMs=$lead;Prepared=$run.Prepared
        FirstFrameMs=$(if($times.Count){[Math]::Round(($times[0]-$run.StartNs)/1000000.0,2)}else{$null})
        Covered=$(if($times.Count){[Math]::Round(($times[-1]-$times[0])/($run.EndNs-$run.StartNs),3)}else{0})
        Work=($run.Work -join '/')
        Scroll=$scroll
        # How far into the run each pause ended, and how long it was: a card is seen to stop.
        Pauses=@(for($i=1;$i -lt $times.Count;$i++){if($times[$i]-$times[$i-1] -gt 60000000){'{0:0}:{1:0}' -f (($times[$i]-$run.StartNs)/1000000.0),(($times[$i]-$times[$i-1])/1000000.0)}})
        IntervalsMs=$intervals}
})
# The first round warms up shaders and caches; every other round counts.
$kept=@($runs | Where-Object {$_.Round -gt 1})
$summary=@($kept | Group-Object Method,Cards | ForEach-Object {
    $all=@($_.Group | ForEach-Object {$_.IntervalsMs}); $first=$_.Group[0]
    $covered=($_.Group | Measure-Object Covered -Minimum).Minimum
    if($all.Count -lt 10){Write-Warning "Only $($all.Count) frame intervals for $($_.Name)."}
    $median=Percentile $all .5; $p95=Percentile $all .95
    [pscustomobject]@{Method=$first.Method;Cards=$first.Cards;Frames=$all.Count;MedianMs=$median;P95Ms=$p95;WorstMs=(Percentile $all 1);Over33=@($all|Where-Object {$_ -gt 33.5}).Count
        FirstFrameMs=(Percentile @($_.Group|ForEach-Object {$_.FirstFrameMs}) .5);WorstFirstFrameMs=(Percentile @($_.Group|ForEach-Object {$_.FirstFrameMs}) 1)
        PrepareMs=(Percentile @($_.Group|ForEach-Object {$_.PrepareMs}) .5);LeadMs=(Percentile @($_.Group|ForEach-Object {[double]$_.LeadMs}) .5);LeastCovered=$covered
        MeetsTarget=($median -le 20 -and $p95 -le 33.5 -and $covered -ge .9)}
})
$result=[ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');Tag=$Tag;Workload=$Workload;APK=(Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant();Model=(Property 'ro.product.model');OS=(Property 'ro.build.version.release')
    Display=((& $adb -s $device shell dumpsys display | Select-String -Pattern 'mActiveModeId|refreshRate|fps=' | Select-Object -First 3 | ForEach-Object {$_.ToString().Trim()}) -join ' | ')
    Battery=@(& $adb -s $device shell dumpsys battery | Select-String 'level:|temperature:|powered: true' | ForEach-Object {$_.ToString().Trim()})
    Method='SurfaceFlinger actual-present intervals of the app surface between the start and end each run logged; round 1 left out as warm-up. Target: median 20 ms or less, 95% within 33 ms (two 60 Hz frames, 33.5 allowed for clock rounding), presents covering at least 90% of each run.'
    Summary=$summary;Runs=$runs}
[IO.File]::WriteAllText((Join-Path $artifacts "$Tag.json"),($result|ConvertTo-Json -Depth 6)+"`n",(New-Object Text.UTF8Encoding $false))
$summary | Format-Table Method,Cards,Frames,MedianMs,P95Ms,WorstMs,Over33,FirstFrameMs,PrepareMs,LeadMs,LeastCovered,MeetsTarget -AutoSize | Out-String -Width 200 | Write-Output
if($Workload -in 'match','opening','menus','moments','setup'){
    # Work is garbage collections of generation 0, 1 and 2, and cards drawn, during the run.
    $kept | ForEach-Object {[pscustomobject]@{Round=$_.Round;Method=$_.Method;Work=$_.Work;Pauses=($_.Pauses -join ' ')}} | Format-Table -AutoSize | Out-String -Width 200 | Write-Output
    $paused=@($kept|Where-Object {$_.Pauses.Count}).Count; Write-Output "Moves with a pause over 60 ms: $paused of $($kept.Count)."
    # A move whose pictures or first frame came too late goes straight to the board. Round 1 counts here too.
    $skipped=@(MotionLines | Where-Object Event -eq 'skipped'); Write-Output "Moves that were skipped: $($skipped.Count)."; $skipped | ForEach-Object {Write-Output "  round $($_.Round) $($_.Method): $($_.Why)"}
    $parts=@($runs|Where-Object {$_.Prepared})
    if($parts.Count){
        # What the wait before a move is made of: its controls (Built), their pictures, and all of it drawn once (Rehearsed). Bakes: printed cards made in that time. Round 1 counts here too.
        $parts | Sort-Object PrepareMs -Descending | Select-Object -First 25 | ForEach-Object {[pscustomobject]@{Round=$_.Round;Method=$_.Method;WaitMs=[Math]::Round($_.Prepared[0]+$_.PrepareMs,1);Built=$_.Prepared[0];Pictures=$_.Prepared[1];Rehearsed=$_.Prepared[2];Bakes=$_.Prepared[3]}} | Format-Table -AutoSize | Out-String -Width 200 | Write-Output
    }
    Write-Output "Longest preparation: $(($runs|Measure-Object PrepareMs -Maximum).Maximum) ms."
}
if($Workload -eq 'scroll'){
    # Unfinished: the share of the cards on screen without their art or printed card while the list moved. FinishedMs: how long after it stopped the last one had it. Work is garbage collections of generation 0, 1 and 2, and cards printed.
    $kept | ForEach-Object {[pscustomobject]@{Round=$_.Round;Method=$_.Method;Passed=$_.Scroll.Passed;Unfinished=$_.Scroll.Unfinished;FinishedMs=$_.Scroll.FinishedMs;PeakMiB=[Math]::Round($_.Scroll.PeakBytes/1MB,1);Decoded=$_.Scroll.Decoded;NewRasters=$_.Scroll.NewRasters;Work=$_.Work;Pauses=($_.Pauses -join ' ')}} | Format-Table -AutoSize | Out-String -Width 200 | Write-Output
}
Write-Output "Results: artifacts/$Tag.json. The trial stays open for trying the moves by hand."
