param([switch]$ExpectRecreation, [switch]$ExistingInstallation)
$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
$adb=Join-Path $clientRoot '.toolchain/android-sdk/platform-tools/adb.exe'
$apk=Join-Path $clientRoot 'PocketEngine.Client.Android/bin/Release/net10.0-android/org.pocketengine.client-Signed.apk'
$devices=@(& $adb devices | Select-String '^([^\s]+)\s+device$' | ForEach-Object {$_.Matches[0].Groups[1].Value})
if($devices.Count -ne 1){throw 'Connect and authorize exactly one Android reference device.'}
$device=$devices[0]; $package='org.pocketengine.client'
if(-not $ExistingInstallation){
    & $adb -s $device install -r --no-streaming $apk
    if($LASTEXITCODE){throw 'APK installation failed.'}
}
$activity=(& $adb -s $device shell cmd package resolve-activity --brief $package | Select-Object -Last 1).Trim()
if($activity -notmatch '^org\.pocketengine\.client/[A-Za-z0-9_.]+$'){throw 'Unexpected activity.'}
if(-not $ExistingInstallation){& $adb -s $device shell am force-stop $package}
$launch=@(& $adb -s $device shell am start -W -n $activity)
$launch | Write-Output
$ready=$false
for($attempt=0; $attempt -lt 60; $attempt++){
    $appProcess=(& $adb -s $device shell pidof $package)
    if(-not $appProcess){throw 'App exited after launch.'}
    $logs=@(& $adb -s $device logcat -d "--pid=$appProcess" -v brief)
    if(($logs -join "`n") -match 'PocketEngine.Scene installed'){$ready=$true;break}
    Start-Sleep -Seconds 1
}
if(-not $ready){throw 'The battlefield was not installed within 60 seconds.'}
Start-Sleep -Seconds 2
$lifecycle=@($logs | Select-String 'PocketEngineHostCheck' | ForEach-Object { $_.ToString() })
$lifecycle | Write-Output
if($ExpectRecreation -and (($lifecycle -join "`n") -notmatch 'Created activity 2; saved state: True')){throw 'Recreation was not observed.'}
if(-not $ExpectRecreation -and $lifecycle.Count){throw 'Verification-only instrumentation unexpectedly present in ordinary build.'}
if($logs | Select-String 'FATAL EXCEPTION|UNHANDLED EXCEPTION|JNI DETECTED ERROR'){throw 'Fatal application log message.'}
& $adb -s $device shell input keyevent KEYCODE_HOME
Start-Sleep -Seconds 1
$resume=@(& $adb -s $device shell am start -W -n $activity)
Start-Sleep -Seconds 2
$resumedProcess=(& $adb -s $device shell pidof $package)
if(-not $resumedProcess -or $resumedProcess -ne $appProcess){throw 'Process did not survive background/resume.'}
$focus=(@(& $adb -s $device shell dumpsys window | Select-String 'mCurrentFocus') -join "`n")
if($focus -notmatch [regex]::Escape($package)){throw 'App is not focused. Unlock/return the phone before a screenshot.'}
$artifactDirectory=Join-Path $clientRoot 'artifacts'; [IO.Directory]::CreateDirectory($artifactDirectory) | Out-Null
$suffix=if($ExpectRecreation){'recreated'}else{'regular'}
$imagePath=Join-Path $artifactDirectory ('android-scene-'+$suffix+'.png')
$captureInfo=[Diagnostics.ProcessStartInfo]::new($adb)
$captureInfo.UseShellExecute=$false; $captureInfo.CreateNoWindow=$true
$captureInfo.RedirectStandardOutput=$true; $captureInfo.RedirectStandardError=$true
foreach($argument in @('-s',$device,'exec-out','screencap','-p')){$captureInfo.ArgumentList.Add($argument)}
$capture=[Diagnostics.Process]::Start($captureInfo)
$output=[IO.File]::Create($imagePath)
try{$capture.StandardOutput.BaseStream.CopyTo($output)}finally{$output.Dispose()}
$capture.WaitForExit(); if($capture.ExitCode){throw $capture.StandardError.ReadToEnd()}; $capture.Dispose()
$result=[ordered]@{
    Date='2026-12-05'; Scope='Host scene launch/resume only; gameplay and live-session recreation require separate walkthroughs';
    Model=(& $adb -s $device shell getprop ro.product.model).Trim(); Android=(& $adb -s $device shell getprop ro.build.version.release).Trim();
    ABI=(& $adb -s $device shell getprop ro.product.cpu.abi).Trim();
    ActivityRecreationVerified=[bool]$ExpectRecreation; Lifecycle=$lifecycle;
    BackgroundResumeSameProcess=$true; FatalProcessLogMessages=0;
    Launch=$launch; Resume=$resume; Screenshot='artifacts/android-scene-'+$suffix+'.png';
    SceneInstalledLog=@($logs | Select-String 'PocketEngine.Scene installed' | ForEach-Object {$_.ToString()});
    APKBytes=(Get-Item $apk).Length; SHA256=(Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant();
}
[IO.File]::WriteAllText((Join-Path $artifactDirectory ('android-scene-'+$suffix+'.json')),($result|ConvertTo-Json -Depth 7)+"`n",[Text.UTF8Encoding]::new($false))
Write-Output ('Verified Android scene launch/resume; screenshot: '+$imagePath)
