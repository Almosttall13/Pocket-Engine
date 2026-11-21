[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$PackageRoot, [switch]$Full, [switch]$Diagnostics)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = Split-Path -Parent $PSScriptRoot
$packagePath = (Resolve-Path -LiteralPath $PackageRoot).Path
$testRoot = [IO.Path]::GetFullPath((Join-Path $repo 'TestResults'))
if (-not $packagePath.StartsWith($testRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Validate a disposable extracted package under this checkout TestResults directory.'
}
$shell = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
$runner = Join-Path $packagePath 'Run-Phase0.ps1'
$results = New-Object 'System.Collections.Generic.List[object]'
function Probe([string]$Label, [string[]]$Options, [bool]$ShouldPass, [string[]]$InputLines = @()) {
    if ($InputLines.Count -gt 0) {
        ($InputLines -join "`n") | & $shell -NoProfile -ExecutionPolicy Bypass -File $runner -MachineLabel $Label @Options | Out-Host
    }
    else { & $shell -NoProfile -ExecutionPolicy Bypass -File $runner -MachineLabel $Label @Options | Out-Host }
    $code = $LASTEXITCODE
    $runFile = @(Get-ChildItem -LiteralPath (Join-Path $packagePath 'Results') -Directory |
        Where-Object { $_.Name -like ('*-' + $Label + '-*') } | Sort-Object LastWriteTime -Descending | Select-Object -First 1)
    if ($runFile.Count -ne 1) { throw "No run artifact for $Label" }
    $summary = Get-Content -LiteralPath (Join-Path $runFile[0].FullName 'run.json') -Raw | ConvertFrom-Json
    if (($code -eq 0) -ne $ShouldPass -or ($summary.Status -eq 'Passed') -ne $ShouldPass -or
        -not $summary.Completed -or $summary.ManualChecks -ne 'Not performed' -or
        -not (Test-Path -LiteralPath ($runFile[0].FullName + '.zip'))) { throw "Outcome/archive mismatch: $Label ($code)" }
    $results.Add([ordered]@{ Test=$Label; ExpectedPass=$ShouldPass; ExitCode=$code; Status=$summary.Status; Error=$summary.Error })
    return $runFile[0].FullName
}
$oldCount = [Environment]::GetEnvironmentVariable('DOTNET_PROCESSOR_COUNT')
$oldTier = [Environment]::GetEnvironmentVariable('POCKET_PROFILE_TWO_CPU')
try {
    $env:DOTNET_PROCESSOR_COUNT = '1'; $env:POCKET_PROFILE_TWO_CPU = '1'
    $inventory = Probe 'verification-inventory' @('-Mode','Info') $true
    $machine = Get-Content -LiteralPath (Join-Path $inventory 'machine.json') -Raw | ConvertFrom-Json
    if (-not $machine.AppLocalRuntime -or $machine.ProcessArchitecture -ne 'X64') { throw 'App-local x64 runtime was not used.' }
    if ($machine.LogicalProcessors -le 1) { throw 'The injected one-CPU development override was not removed on this multi-CPU host.' }
}
finally {
    [Environment]::SetEnvironmentVariable('DOTNET_PROCESSOR_COUNT', $oldCount)
    [Environment]::SetEnvironmentVariable('POCKET_PROFILE_TWO_CPU', $oldTier)
}
$null = Probe 'verification-percent-input' @('-Mode','Info','-Interactive') $true @('', ([string]$machine.ObservedScalePercent + '%'))
$null = Probe 'verification-observed-input' @('-Mode','Info','-Interactive') $true @('', 'observed')
$badInputRun = Probe 'verification-invalid-input' @('-Mode','Info','-Interactive') $false @('', 'invalid-scale')
$badInput = Get-Content -LiteralPath (Join-Path $badInputRun 'run.json') -Raw | ConvertFrom-Json
if ($badInput.Error -notlike 'Enter a scale from*') { throw 'Expected an explicit invalid-scale input failure.' }
$wrongScale = if ($machine.ObservedScalePercent -lt 200) { 200 } else { 100 }
$mismatchRun = Probe 'verification-wrong-scale' @('-Mode','Info','-ExpectedScale',[string]$wrongScale) $false
$mismatchData = Get-Content -LiteralPath (Join-Path $mismatchRun 'run.json') -Raw | ConvertFrom-Json
if ($mismatchData.Error -notlike 'Scale mismatch:*') { throw 'Expected a scale-specific failure.' }
$readme = Join-Path $packagePath 'README.md'
$original = [IO.File]::ReadAllBytes($readme)
try {
    [IO.File]::AppendAllText($readme, "`nIntentional verification mutation.`n")
    $integrityRun = Probe 'verification-integrity' @('-Mode','Info') $false
    $integrityData = Get-Content -LiteralPath (Join-Path $integrityRun 'run.json') -Raw | ConvertFrom-Json
    if ($integrityData.Error -notlike 'Package file changed or missing: README.md*') { throw 'Expected an integrity-specific failure.' }
}
finally { [IO.File]::WriteAllBytes($readme, $original) }
$timeoutRun = Probe 'verification-timeout' @('-Mode','Checks','-TimeoutSeconds','1') $false
$timeoutData = Get-Content -LiteralPath (Join-Path $timeoutRun 'run.json') -Raw | ConvertFrom-Json
if (@($timeoutData.Steps | Where-Object { $_.TimedOut }).Count -eq 0) { throw 'Expected an actual timed-out process.' }
if ($Full) {
    $fullRun = Probe 'verification-all' @('-Mode','All') $true
    $fullData = Get-Content -LiteralPath (Join-Path $fullRun 'run.json') -Raw | ConvertFrom-Json
    if (@($fullData.Steps).Count -ne 3) { throw 'All must execute inventory, checks and profile.' }
}
if ($Diagnostics) {
    $diagnosticRun = Probe 'verification-diagnostics' @('-Mode','Diagnostics') $true
    $diagnosticData = Get-Content -LiteralPath (Join-Path $diagnosticRun 'run.json') -Raw | ConvertFrom-Json
    if (-not $diagnosticData.DiagnosticOnly -or @($diagnosticData.Steps).Count -ne 3 -or
        -not (Test-Path -LiteralPath (Join-Path $diagnosticRun 'gdi-inspection.json')) -or
        -not (Test-Path -LiteralPath (Join-Path $diagnosticRun 'mcts-workflow.json'))) { throw 'Diagnostics mode must retain its scope and both reports.' }
}
[IO.File]::WriteAllText((Join-Path $repo 'TestResults/phase0-package-verification.json'), ($results | ConvertTo-Json -Depth 5))
Write-Host 'Package verification passed; deliberate failures remained failures and preserved their artifacts.'
