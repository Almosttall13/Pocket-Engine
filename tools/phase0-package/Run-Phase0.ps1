[CmdletBinding()]
param(
    [ValidateSet('All','Checks','Profile','Info','Diagnostics','BoundedClose','ShutdownAcceptance')][string]$Mode = 'All',
    [ValidatePattern('^[A-Za-z0-9_-]{1,64}$')][string]$MachineLabel = 'reference',
    [ValidateRange(0,400)][int]$ExpectedScale = 0,
    [ValidateRange(1,7200)][int]$TimeoutSeconds = 1200,
    [switch]$Interactive
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = [IO.Path]::GetFullPath($PSScriptRoot)
$stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,6)
$run = Join-Path $root ('Results/' + $stamp + '-' + $MachineLabel + '-' + $Mode)
[void][IO.Directory]::CreateDirectory($run)
$utf8 = New-Object Text.UTF8Encoding $false
$steps = New-Object 'System.Collections.Generic.List[object]'
$summary = [ordered]@{ SchemaVersion=1; Mode=$Mode; MachineLabel=$MachineLabel; ExpectedScale=$ExpectedScale;
    StartedUtc=[DateTimeOffset]::UtcNow.ToString('o'); FinishedUtc=$null; PackageId=$null; PackageName=$null;
    Status='Running'; Completed=$false; ArchiveStatus='Pending'; ManualChecks='Not performed'; Error=$null; Steps=$steps;
    DiagnosticOnly=($Mode -in @('Diagnostics','BoundedClose','ShutdownAcceptance')); DiagnosticFindings=@() }
function Save-Summary { [IO.File]::WriteAllText((Join-Path $run 'run.json'), ($summary | ConvertTo-Json -Depth 12), $utf8) }
function Contained-Path([string]$Relative) {
    if ([IO.Path]::IsPathRooted($Relative)) { throw "Rooted manifest path: $Relative" }
    $path = [IO.Path]::GetFullPath((Join-Path $root $Relative))
    if (-not $path.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw "Manifest path escaped package: $Relative" }
    return $path
}
function Invoke-TestProcess([string]$Name, [string[]]$TestArguments, [string]$ProfilePath = '', [string]$GdiPath = '') {
    Write-Host "Running $Name ..."
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = Join-Path $root 'runtime/dotnet.exe'
    $start.WorkingDirectory = $root
    $arguments = @((Join-Path $root 'apps/PocketEngine.Client.Tests/PocketEngine.Client.Tests.dll')) + $TestArguments
    foreach ($argument in $arguments) { if ($argument.Contains('"') -or $argument.Contains("`n")) { throw 'Invalid process argument.' } }
    $start.Arguments = ($arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $start.UseShellExecute = $false; $start.CreateNoWindow = $true; $start.WindowStyle = 'Hidden'
    $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = $utf8; $start.StandardErrorEncoding = $utf8
    foreach ($variable in @('DOTNET_PROCESSOR_COUNT','POCKET_PROFILE_TWO_CPU','POCKET_PROFILE_OUTPUT','POCKET_PROFILE_TIER','POCKET_GDI_OUTPUT')) { $start.EnvironmentVariables.Remove($variable) }
    $start.EnvironmentVariables['DOTNET_ROOT'] = Join-Path $root 'runtime'
    $start.EnvironmentVariables['DOTNET_MULTILEVEL_LOOKUP'] = '0'
    $start.EnvironmentVariables['POCKET_PROFILE_TIER'] = $MachineLabel
    if ($Mode -eq 'BoundedClose') { $start.EnvironmentVariables['POCKET_CLOSE_OUTPUT'] = Join-Path $run 'bounded-close' }
    if ($Mode -eq 'ShutdownAcceptance') { $start.EnvironmentVariables['POCKET_SHUTDOWN_OUTPUT'] = Join-Path $run 'shutdown' }
    if ($ProfilePath) { $start.EnvironmentVariables['POCKET_PROFILE_OUTPUT'] = $ProfilePath }
    if ($GdiPath) { $start.EnvironmentVariables['POCKET_GDI_OUTPUT'] = $GdiPath }
    $process = New-Object Diagnostics.Process
    $process.StartInfo = $start
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $timedOut = $false
    try {
        if (-not $process.Start()) { throw "Could not start $Name." }
        $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
        while (-not $process.WaitForExit(1000)) {
            if ($clock.Elapsed.TotalSeconds -ge $TimeoutSeconds) { $timedOut = $true; $process.Kill(); $process.WaitForExit(); break }
        }
        [IO.File]::WriteAllText((Join-Path $run ($Name + '.stdout.log')), $stdout.GetAwaiter().GetResult(), $utf8)
        [IO.File]::WriteAllText((Join-Path $run ($Name + '.stderr.log')), $stderr.GetAwaiter().GetResult(), $utf8)
        $step = [ordered]@{ Name=$Name; ExitCode=$process.ExitCode; TimedOut=$timedOut; ElapsedSeconds=$clock.Elapsed.TotalSeconds }
        $steps.Add($step); Save-Summary
        if ($timedOut -or $process.ExitCode -ne 0) { throw "$Name failed (exit $($process.ExitCode), timed out: $timedOut). See its logs." }
    }
    finally {
        try { if (-not $process.HasExited) { $process.Kill(); $process.WaitForExit() } } catch { }
        $process.Dispose()
    }
}

Save-Summary
$exitCode = 1
try {
    if (-not [Environment]::Is64BitOperatingSystem) { throw 'This package requires 64-bit Windows 10/11.' }
    $manifestPath = Join-Path $root 'package-manifest.json'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    if ($manifest.SchemaVersion -ne 1 -or $manifest.Architecture -ne 'x64') { throw 'Unsupported package manifest.' }
    $summary.PackageId = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash
    $summary.PackageName = $manifest.Name
    Write-Host 'Verifying package files ...'
    foreach ($file in $manifest.Files) {
        $path = Contained-Path $file.Path
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -ne $file.Bytes -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $file.SHA256) { throw "Package file changed or missing: $($file.Path). Extract a fresh copy." }
    }
    Invoke-TestProcess -Name 'inventory' -TestArguments @('--machine-info', (Join-Path $run 'machine.json'))
    $machine = Get-Content -LiteralPath (Join-Path $run 'machine.json') -Raw | ConvertFrom-Json
    if (-not $machine.AppLocalRuntime -or $machine.ProcessArchitecture -ne 'X64') { throw 'The test did not use the bundled x64 runtime.' }
    if ($Interactive) {
        $label = Read-Host 'Machine label (low-memory-win10, win10-16gb, win11-16gb; Enter keeps reference)'
        if ($label) {
            if ($label -notmatch '^[A-Za-z0-9_-]{1,64}$') { throw 'Use 1-64 letters, numbers, underscores or hyphens for the label.' }
            $MachineLabel = $label; $summary.MachineLabel = $label
        }
        $scale = Read-Host "Observed scale is $($machine.ObservedScalePercent)%. Windows Settings scale (Enter accepts observed)"
        $scale = $scale.Trim()
        if ($scale -and $scale -ine 'observed') {
            $parsedScale = 0
            if (-not [int]::TryParse($scale.TrimEnd('%').Trim(), [ref]$parsedScale) -or $parsedScale -lt 0 -or $parsedScale -gt 400) {
                throw 'Enter a scale from 0 to 400 (for example 150 or 150%), observed, or Enter.'
            }
            $ExpectedScale = $parsedScale; $summary.ExpectedScale = $ExpectedScale
        }
    }
    if ($ExpectedScale -ne 0 -and [Math]::Abs($machine.ObservedScalePercent - $ExpectedScale) -gt 1) {
        throw "Scale mismatch: requested $ExpectedScale%, measured $($machine.ObservedScalePercent)%. Check primary-display scaling and rerun."
    }
    if ($Mode -eq 'All' -or $Mode -eq 'Checks') { Invoke-TestProcess -Name 'windows-checks' -TestArguments @() }
    if ($Mode -eq 'ShutdownAcceptance') {
        Invoke-TestProcess -Name 'shutdown' -TestArguments @('--shutdown-acceptance','--native-cpu')
        $shutdown = Get-Content -LiteralPath (Join-Path $run 'shutdown/measurements.json') -Raw | ConvertFrom-Json
        if ($shutdown.SchemaVersion -ne 1 -or -not $shutdown.NativeCpu -or @($shutdown.Results).Count -ne 20) { throw 'Incomplete shutdown matrix.' }
        $groups = @($shutdown.Results | Group-Object { $_.Data.Case })
        if ($groups.Count -ne 10 -or @($groups | Where-Object { $_.Count -ne 2 }).Count -ne 0) { throw 'Missing shutdown case samples.' }
        foreach ($sample in $shutdown.Results) {
            $d = $sample.Data
            if (-not $d.CleanupAtExit -or @($d.Escaped).Count -ne 0 -or $d.ServiceDisposals -ne 1 -or $d.SettingsSaves -ne 1 -or
                $d.Artwork.TotalBytes -ne 0 -or $d.Artwork.ActiveRequests -ne 0 -or $d.Artwork.ActiveDecodes -ne 0 -or $d.Artwork.QueuedRequests -ne 0) { throw 'Shutdown ownership or fault assertions incomplete.' }
        }
        $summary.DiagnosticFindings += 'Twenty fresh-process shutdown cases complete; OS caches uncontrolled. Native-machine timing needs engineering review. Deferred cases are ownership fallbacks, not healthy shutdown passes.'
    }
    if ($Mode -eq 'BoundedClose') {
        Invoke-TestProcess -Name 'bounded-close' -TestArguments @('--bounded-close-checks','--native-cpu')
        $closeReport = Get-Content -LiteralPath (Join-Path $run 'bounded-close/measurements.json') -Raw | ConvertFrom-Json
        if ($closeReport.SchemaVersion -ne 2 -or -not $closeReport.NativeCpu -or @($closeReport.Results).Count -ne 3) { throw 'Incomplete bounded-close report.' }
        foreach ($sample in $closeReport.Results) {
            if ($sample.Data.JoinResult -ne 'Joined' -or -not $sample.Data.CleanupAtWindowClose -or $null -eq $sample.Data.ReadDuringSearchMs) { throw 'Search did not join before window close, or its read was not measured.' }
        }
        $summary.DiagnosticFindings += 'Fresh-process bounded-close samples complete. Named-machine timing acceptance requires engineering review; this does not complete all Phase 2b gates.'
    }
    if ($Mode -eq 'Diagnostics') {
        $gdiPath = Join-Path $run 'gdi-inspection.json'
        Invoke-TestProcess -Name 'gdi-inspection' -TestArguments @('--gdi-inspection-checks') -GdiPath $gdiPath
        $gdi = Get-Content -LiteralPath $gdiPath -Raw | ConvertFrom-Json
        if (-not $gdi.Completed -or $gdi.SchemaVersion -ne 1 -or @($gdi.Samples).Count -eq 0) { throw 'GDI diagnostic is incomplete.' }
        $mctsPath = Join-Path $run 'mcts-workflow.json'
        Invoke-TestProcess -Name 'mcts-workflow' -TestArguments @('--mcts-workflow-report') -ProfilePath $mctsPath
        $mcts = Get-Content -LiteralPath $mctsPath -Raw | ConvertFrom-Json
        if (-not $mcts.Completed -or $mcts.SchemaVersion -lt 2 -or $mcts.ObserverFailures -ne 0 -or
            $mcts.Metadata.Fixture -ne 'normal workflow: MaxTurns=4, MCTS only') { throw 'MCTS diagnostic is incomplete or used the wrong fixture.' }
        $endpoint = @($mcts.ArtworkMemory | Where-Object { $_.Label -eq 'Mcts full workflow after provider disposal' })
        if ($endpoint.Count -ne 1 -or $endpoint[0].Usage.TotalBytes -ne 0 -or $endpoint[0].Usage.ActiveRequests -ne 0) {
            throw 'Missing or unreleased MCTS diagnostic ownership endpoint.'
        }
        $slow = @($mcts.Stages | Where-Object { $_.Stage -eq 'client.command' -and $_.Max -gt 10000 })
        if ($slow.Count -gt 0) { $summary.DiagnosticFindings += 'MCTS command exceeded normal 10-second workflow watchdog; diagnostic completion is not a normal-suite pass.' }
        $summary.DiagnosticFindings += 'GDI counts require review across batches and monitor DPI; diagnostic completion is not a native-leak verdict.'
        Write-Host 'Diagnostic reports only: the normal 10-second suite watchdog and production AI settings are unchanged.'
    }
    if ($Mode -eq 'All' -or $Mode -eq 'Profile') {
        $profilePath = Join-Path $run 'profile.json'
        Invoke-TestProcess -Name 'profile' -TestArguments @('--battlefield-profile') -ProfilePath $profilePath
        $profileData = Get-Content -LiteralPath $profilePath -Raw | ConvertFrom-Json
        if ($profileData.SchemaVersion -lt 2 -or -not $profileData.Completed -or $profileData.ObserverFailures -ne 0) { throw 'Profile is incomplete or its observers failed.' }
        if ($profileData.Metadata.ControlDpi -ne $machine.ControlDpi) { throw 'DPI changed between inventory and profiling; rerun at one display setting.' }
        foreach ($label in @('Human','Heuristic','Mcts')) {
            $endpoint = @($profileData.ArtworkMemory | Where-Object { $_.Label -eq ($label + ' full workflow after provider disposal') })
            if ($endpoint.Count -ne 1 -or $endpoint[0].Usage.TotalBytes -ne 0 -or $endpoint[0].Usage.ActiveRequests -ne 0 -or
                $endpoint[0].Usage.QueuedRequests -ne 0 -or $endpoint[0].Usage.OutstandingImages -ne 0) { throw "Missing or unreleased $label ownership endpoint." }
        }
    }
    $summary.Status = 'Passed'; $exitCode = 0
}
catch { $summary.Status = 'Failed'; $summary.Error = $_.Exception.Message; Write-Host ('FAILED: ' + $summary.Error) -ForegroundColor Red }
finally {
    $summary.FinishedUtc = [DateTimeOffset]::UtcNow.ToString('o'); $summary.Completed = $true; Save-Summary
    $manual = @"
# Manual evidence - NOT PERFORMED

Package: $($summary.PackageName)
Package ID: $($summary.PackageId)
Machine label: $($summary.MachineLabel)
Environment: machine.json (automatic; includes actual DPI)

Owner: NOT RECORDED
Date: NOT RECORDED
Windows animation effects OFF - observed app state: NOT PERFORMED
Windows animation effects ON - observed app state: NOT PERFORMED
Explicit app override, then Use system motion - observed state: NOT PERFORMED
Evidence/notes: NOT RECORDED

Use Open-Client.cmd and the README steps. Automated success does not complete these checks.
Also note unavailable display scales, clipping, extra monitors/remote desktop, heavy background work, or interruptions.
"@
    [IO.File]::WriteAllText((Join-Path $run 'manual-notes.md'), $manual, $utf8)
    try {
        $summary.ArchiveStatus = 'Created'; Save-Summary
        Compress-Archive -LiteralPath $run -DestinationPath ($run + '.zip') -CompressionLevel Optimal
    }
    catch {
        $summary.ArchiveStatus = 'Failed'; $summary.Status = 'Failed'; $summary.Error = 'Could not zip results: ' + $_.Exception.Message
        Save-Summary; Write-Host "Could not zip results; the run folder is intact: $run"; $exitCode = 1
    }
    Write-Host "Outcome: $($summary.Status) ($Mode only). Manual checks: not performed."
    Write-Host "Results: $run.zip"
}
exit $exitCode
