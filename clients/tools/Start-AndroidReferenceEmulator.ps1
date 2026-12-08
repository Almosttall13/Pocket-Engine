param([ValidateSet('host','swiftshader')][string]$Gpu='host')
$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
$env:ANDROID_HOME=Join-Path $clientRoot '.toolchain/android-sdk'
$env:ANDROID_USER_HOME=Join-Path $clientRoot '.toolchain/android-user'
$env:ANDROID_AVD_HOME=Join-Path $env:ANDROID_USER_HOME 'avd'
$config=Join-Path $env:ANDROID_AVD_HOME 'pocket-a5-2gb.avd/config.ini'
if(-not(Test-Path -LiteralPath $config)){throw 'Create pocket-a5-2gb using the Android 12 default x86_64 image first.'}
$settings=Get-Content $config
$settings=$settings -replace '^hw.ramSize=.*','hw.ramSize=2048' -replace '^hw.cpu.ncore=.*','hw.cpu.ncore=2' `
    -replace '^hw.lcd.width=.*','hw.lcd.width=720' -replace '^hw.lcd.height=.*','hw.lcd.height=1600' `
    -replace '^hw.lcd.density=.*','hw.lcd.density=320' -replace '^hw.gpu.enabled=.*','hw.gpu.enabled=yes' `
    -replace '^hw.gpu.mode=.*',"hw.gpu.mode=$Gpu" -replace '^hw.camera.back=.*','hw.camera.back=none'
[IO.File]::WriteAllLines($config,$settings,[Text.UTF8Encoding]::new($false))
$emulator=Join-Path $env:ANDROID_HOME 'emulator/emulator.exe'
& $emulator -accel-check
if($LASTEXITCODE){throw 'Emulator acceleration is unavailable in this execution context.'}
$artifacts=Join-Path $clientRoot 'artifacts'
$arguments="-avd pocket-a5-2gb -memory 2048 -cores 2 -no-window -no-audio -no-boot-anim -no-snapshot -no-metrics -gpu $Gpu -port 5554"
$run=Start-Process -FilePath $emulator -ArgumentList $arguments -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput (Join-Path $artifacts "emulator-a5-$Gpu-stdout.log") `
    -RedirectStandardError (Join-Path $artifacts "emulator-a5-$Gpu-stderr.log")
$evidence=[ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');AVD='pocket-a5-2gb';API=31;RAMMiB=2048;VirtualCPUs=2;
    Display='720x1600 at 320 dpi';GPU=$Gpu;Headless=$true;Snapshots=$false;ConfigSHA256=(Get-FileHash $config).Hash;
    HostOS=[Environment]::OSVersion.VersionString;HostLogicalProcessors=[Environment]::ProcessorCount;Arguments=$arguments}
[IO.File]::WriteAllText((Join-Path $artifacts "emulator-a5-$Gpu-launch.json"),($evidence|ConvertTo-Json)+"`n",[Text.UTF8Encoding]::new($false))
Write-Output "Started emulator process $($run.Id); wait for sys.boot_completed=1 before tests."
