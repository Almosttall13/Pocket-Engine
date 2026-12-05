param([string]$Name='android-scene-current', [string]$Device='')
$ErrorActionPreference='Stop'
if($Name -notmatch '^[a-z0-9-]+$'){throw 'Invalid artifact name.'}
$clientRoot=Split-Path $PSScriptRoot
$adb=Join-Path $clientRoot '.toolchain/android-sdk/platform-tools/adb.exe'
$devices=@(& $adb devices | Select-String '^([^\s]+)\s+device$' | ForEach-Object {$_.Matches[0].Groups[1].Value})
if($Device){$devices=@($devices | Where-Object {$_ -eq $Device})}
if($devices.Count -ne 1){throw 'Exactly one authorized device is required.'}
$device=$devices[0]
$focus=(@(& $adb -s $device shell dumpsys window | Select-String 'mCurrentFocus') -join "`n")
if($focus -notmatch 'org\.pocketengine\.client/'){throw 'Pocket Engine must be focused before capture.'}
$captureInfo=[Diagnostics.ProcessStartInfo]::new($adb)
$captureInfo.UseShellExecute=$false; $captureInfo.CreateNoWindow=$true; $captureInfo.RedirectStandardOutput=$true
foreach($argument in @('-s',$device,'exec-out','screencap','-p')){$captureInfo.ArgumentList.Add($argument)}
$capture=[Diagnostics.Process]::Start($captureInfo)
$path=Join-Path $clientRoot ('artifacts/'+$Name+'.png')
$output=[IO.File]::Create($path)
try{$capture.StandardOutput.BaseStream.CopyTo($output)}finally{$output.Dispose()}
$capture.WaitForExit(); if($capture.ExitCode){throw 'Capture failed.'}; $capture.Dispose()
Write-Output $path
