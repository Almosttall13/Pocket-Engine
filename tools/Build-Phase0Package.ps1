[CmdletBinding()]
param([string]$OutputRoot = '', [string]$DotnetRoot = '', [ValidateSet('Phase0','Phase2b')][string]$Purpose = 'Phase0')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = Split-Path -Parent $PSScriptRoot
if (-not $OutputRoot) { $OutputRoot = Join-Path $repo 'TestResults/phase0-package' }
if (-not $DotnetRoot) { $DotnetRoot = Split-Path -Parent (Get-Command dotnet -ErrorAction Stop).Source }
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
$DotnetRoot = [IO.Path]::GetFullPath($DotnetRoot)
$version = @(Get-ChildItem -LiteralPath (Join-Path $DotnetRoot 'shared/Microsoft.WindowsDesktop.App') -Directory |
    Where-Object { $_.Name -match '^8\.0\.\d+$' -and (Test-Path -LiteralPath (Join-Path $DotnetRoot ('shared/Microsoft.NETCore.App/' + $_.Name))) } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1)
if ($version.Count -ne 1) { throw 'Install matching .NET 8 core and Windows Desktop runtimes on the build machine first.' }
$runtimeVersion = $version[0].Name
$fxr = Join-Path $DotnetRoot ('host/fxr/' + $runtimeVersion)
if (-not (Test-Path -LiteralPath $fxr)) { throw "Missing host/fxr/$runtimeVersion on the build machine." }
$name = 'PocketEngine-' + $Purpose + '-Windows-x64-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,6)
$package = Join-Path $OutputRoot $name
[void][IO.Directory]::CreateDirectory($package)

function Copy-Payload([string]$Source, [string]$Relative) {
    $destination = Join-Path $package $Relative
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $destination))
    Copy-Item -LiteralPath $Source -Destination $destination -Force
}
function Relative-Path([string]$Base, [string]$Path) { $Path.Substring($Base.TrimEnd('\','/').Length + 1).Replace('\','/') }
function Tree-Copy([string]$Source, [string]$Relative, [string]$Filter = '*') {
    foreach ($file in Get-ChildItem -LiteralPath $Source -File -Recurse -Filter $Filter) {
        Copy-Payload $file.FullName ($Relative + '/' + (Relative-Path $Source $file.FullName))
    }
}
Push-Location $repo
try {
    foreach ($project in @('PocketEngine.Client.Tests','PocketEngine.Client')) {
        $destination = Join-Path $package ('apps/' + $project)
        & (Join-Path $DotnetRoot 'dotnet.exe') publish ('src/' + $project) -c Release --self-contained false `
            -p:UseAppHost=false -p:DebugType=None -p:DebugSymbols=false -o $destination --nologo
        if ($LASTEXITCODE -ne 0) { throw "Publish failed: $project ($LASTEXITCODE)" }
    }
    Copy-Payload (Join-Path $DotnetRoot 'dotnet.exe') 'runtime/dotnet.exe'
    Tree-Copy $fxr ('runtime/host/fxr/' + $runtimeVersion)
    foreach ($framework in @('Microsoft.NETCore.App','Microsoft.WindowsDesktop.App')) {
        Tree-Copy (Join-Path $DotnetRoot ('shared/' + $framework + '/' + $runtimeVersion)) ('runtime/shared/' + $framework + '/' + $runtimeVersion)
    }
    foreach ($notice in @('LICENSE.txt','ThirdPartyNotices.txt')) { Copy-Payload (Join-Path $DotnetRoot $notice) ('runtime/' + $notice) }
    foreach ($directory in @('cards','decks','rulesets','vocabulary','ai')) {
        Tree-Copy (Join-Path $repo ('data/' + $directory)) ('data/' + $directory) '*.json'
    }
    $images = [IO.Path]::GetFullPath((Join-Path $repo 'data/images'))
    Copy-Payload (Join-Path $images 'artwork.json') 'data/images/artwork.json'
    $manifest = Get-Content -LiteralPath (Join-Path $images 'artwork.json') -Raw | ConvertFrom-Json
    $paths = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($card in $manifest.PSObject.Properties) {
        foreach ($image in $card.Value.images.PSObject.Properties) { [void]$paths.Add([string]$image.Value) }
    }
    foreach ($relative in $paths) {
        $source = [IO.Path]::GetFullPath((Join-Path $images $relative))
        if (-not $source.StartsWith($images + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw "Image escaped content root: $relative" }
        Copy-Payload $source ('data/images/' + $relative)
    }
    Tree-Copy (Join-Path $images 'assets') 'data/images/assets' '*.png'
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'phase0-package') -File) { Copy-Payload $file.FullName $file.Name }
    $sourceLines = @(Get-ChildItem -LiteralPath (Join-Path $repo 'src') -Recurse -File |
        Where-Object { $_.Extension -in @('.cs','.csproj') -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
        ForEach-Object { (Relative-Path $repo $_.FullName) + ':' + (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash })
    foreach ($file in @('Directory.Build.props','global.json','NuGet.Config')) {
        $sourceLines += $file + ':' + (Get-FileHash -LiteralPath (Join-Path $repo $file) -Algorithm SHA256).Hash
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $sourceHash = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes((($sourceLines | Sort-Object) -join "`n")))).Replace('-','') }
    finally { $sha.Dispose() }
    $commit = (& git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Could not record the source commit.' }
    $dirty = @(& git status --porcelain).Count -gt 0
    $files = @(Get-ChildItem -LiteralPath $package -Recurse -File | Sort-Object FullName | ForEach-Object {
        [ordered]@{ Path = Relative-Path $package $_.FullName; Bytes = $_.Length; SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
    })
    $description = [ordered]@{
        SchemaVersion = 1; Name = $name; CreatedUtc = [DateTimeOffset]::UtcNow.ToString('o'); Architecture = 'x64'
        RuntimeVersion = $runtimeVersion; SourceCommit = $commit; WorktreeDirty = $dirty; SourceSnapshotSHA256 = $sourceHash
        Scope = "Internal $Purpose Windows checks/profile and manual client; no SDK required; no network upload"
        Files = $files
    }
    [IO.File]::WriteAllText((Join-Path $package 'package-manifest.json'), ($description | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding $false))
    $zip = $package + '.zip'
    Compress-Archive -LiteralPath $package -DestinationPath $zip -CompressionLevel Optimal
    $zipHash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    [IO.File]::WriteAllText(($zip + '.sha256'), ($zipHash + '  ' + [IO.Path]::GetFileName($zip) + "`n"))
    Write-Host "Package: $zip"
    Write-Host "SHA256:  $zipHash"
}
finally { Pop-Location }
