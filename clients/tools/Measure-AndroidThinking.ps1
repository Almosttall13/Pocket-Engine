# How long the computer opponent thinks on the phone (Milestone 10): three whole matches at a level, played inside the motion trial app
# (Build-AndroidClient.ps1 -Mode FullAot -MotionTrial -Tag <tag>), which is installed beside the game and leaves its saves alone.
param(
    [Parameter(Mandatory)][string]$ApkPath,
    [ValidatePattern('^[a-z]+$')][string]$Level='hard',
    [ValidatePattern('^[a-z0-9-]+$')][string]$Tag='thinking',
    [string]$Device='', [switch]$SkipInstall
)
$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'Invoke-ClientAdb.ps1')
$adb=Join-Path $clientRoot '.toolchain/android-sdk/platform-tools/adb.exe'
$apk=(Resolve-Path -LiteralPath $ApkPath).Path
$package='org.pocketengine.client.motiontrial'
$devices=@(& $adb devices | Select-String '^([^\s]+)\s+device$' | ForEach-Object {$_.Matches[0].Groups[1].Value})
if($Device){$devices=@($devices | Where-Object {$_ -eq $Device})}
if($devices.Count -ne 1){throw 'Connect and authorize exactly one device, or name one with -Device.'}
$device=$devices[0]
function Adb([string[]]$Arguments){return @(Invoke-ClientAdb -AdbPath $adb -Device $device -Arguments $Arguments)}
$policy=(Adb @('shell','dumpsys','window','policy')) -join "`n"
if($policy -match '(?m)^\s*(?:showing|mIsShowing|mShowingLockscreen)=true\b'){throw 'Unlock the phone first.'}
if(-not $SkipInstall){Adb @('install','-r','--no-streaming',$apk) | Out-Null}
$activity=((Adb @('shell','cmd','package','resolve-activity','--brief',$package)) | Select-Object -Last 1).Trim()
if($activity -notmatch '^org\.pocketengine\.client\.motiontrial/[A-Za-z0-9_.]+$'){throw 'Unexpected activity.'}
$temperature={(Adb @('shell','dumpsys','battery') | Select-String 'temperature:\s*(\d+)').Matches[0].Groups[1].Value/10}
$before=& $temperature
Adb @('shell','am','force-stop',$package) | Out-Null
Adb @('shell','am','start','-n',$activity) | Out-Null
$appProcess=''
for($i=0;$i -lt 40 -and -not $appProcess;$i++){Start-Sleep -Milliseconds 250;$appProcess=((& $adb -s $device shell pidof $package) -join '').Trim()}
if(-not $appProcess){throw 'The trial did not start.'}
function Lines(){@(& $adb -s $device logcat -d "--pid=$appProcess" -v raw | Where-Object {$_ -match 'PocketEngine\.Motion (\{.*\})'} | ForEach-Object {if($_ -match 'PocketEngine\.Motion (\{.*\})'){$Matches[1]|ConvertFrom-Json}})}
function WaitFor([string]$Name,[int]$Seconds){
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($clock.Elapsed.TotalSeconds -lt $Seconds){
        $lines=@(Lines); $failed=@($lines|Where-Object Event -in 'failed','not-ready')
        if($failed.Count){throw "The trial failed: $($failed[0].Event) $($failed[0].Failure)"}
        if(@($lines|Where-Object Event -eq $Name).Count){return}
        Start-Sleep -Seconds 2
    }
    throw "The trial did not report '$Name' within $Seconds seconds."
}
WaitFor 'ready' 60; Start-Sleep -Seconds 3
Adb @('shell','am','start','-f','0x20000000','-n',$activity,'--es','pocketengine.verify.motion',"measure-thinking-$Level") | Out-Null
WaitFor 'done' 1200
$parts=@(Lines | Where-Object Event -eq 'thinking'); $times=@($parts | ForEach-Object {$_.Ms} | Sort-Object)
if(-not $times.Count){throw 'No decision was timed.'}
function At([double]$Share){$times[[Math]::Min($times.Count-1,[Math]::Ceiling($times.Count*$Share)-1)]}
$result=[ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');Tag=$Tag;Level=$Level;APK=(Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant();
    Model=((Adb @('shell','getprop','ro.product.model')) -join '').Trim();Cores=$parts[0].Cores;Matches=@($parts|Select-Object -ExpandProperty Match -Unique).Count;
    Decisions=$times.Count;MedianMs=(At .5);P95Ms=(At .95);WorstMs=(At 1);TemperatureBefore=$before;TemperatureAfter=(& $temperature);Times=$parts}
$artifacts=Join-Path $clientRoot 'artifacts'; [IO.Directory]::CreateDirectory($artifacts)|Out-Null
[IO.File]::WriteAllText((Join-Path $artifacts "$Tag-$Level.json"),($result|ConvertTo-Json -Depth 8)+"`n",[Text.UTF8Encoding]::new($false))
Write-Output "${Level}: $($times.Count) decisions in $($result.Matches) matches. Median $($result.MedianMs) ms, 95% within $($result.P95Ms) ms, worst $($result.WorstMs) ms. Battery $before to $($result.TemperatureAfter) C."
