<#
.SYNOPSIS
Stages the card art the client reads: artwork.json plus every WebP it names that is present, in the data/images layout.
PNG masters are never copied, so a staged folder is WebP only.

.DESCRIPTION
Runs Test-Artwork.ps1 first and stops if it fails. Point POCKET_ENGINE_ARTWORK at the result, or place it as "artwork"
beside the app (see ArtworkFolder.cs). The destination must be empty or absent; -Force clears it first.

.EXAMPLE
./tools/Export-Artwork.ps1 -Destination artifacts/artwork
#>
param(
    [Parameter(Mandatory)][string]$Destination,
    [string]$ArtworkRoot = (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'data/images'),
    [switch]$Force
)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Test-Artwork.ps1') -ArtworkRoot $ArtworkRoot | Out-Host
if ($LASTEXITCODE) { throw 'Artwork check failed; nothing staged.' }
$ArtworkRoot = [IO.Path]::GetFullPath($ArtworkRoot)
$Destination = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $Destination) {
    if (Get-ChildItem -LiteralPath $Destination -Force | Select-Object -First 1) {
        if (-not $Force) { throw "$Destination is not empty; pass -Force to replace it." }
        Remove-Item -LiteralPath $Destination -Recurse -Force
    }
}
[IO.Directory]::CreateDirectory($Destination) | Out-Null
Copy-Item -LiteralPath (Join-Path $ArtworkRoot 'artwork.json') -Destination $Destination
$manifest = Get-Content -LiteralPath (Join-Path $ArtworkRoot 'artwork.json') -Raw -Encoding UTF8 | ConvertFrom-Json -AsHashtable
$copied = 0; $bytes = 0L
foreach ($entry in $manifest.Values) {
    $relative = $entry['images']['webp']   # Test-Artwork.ps1 has checked it is a safe path under webp/
    $source = Join-Path $ArtworkRoot $relative
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { continue }
    $target = Join-Path $Destination $relative
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    Copy-Item -LiteralPath $source -Destination $target
    $copied++; $bytes += (Get-Item -LiteralPath $target).Length
}
if (Get-ChildItem -LiteralPath $Destination -Recurse -File | Where-Object { $_.Extension -notin '.json', '.webp' }) { throw 'Staged art holds a file that is not WebP.' }
Write-Output ("Staged artwork.json and {0} WebP files ({1:N0} KB) in {2}." -f $copied, ($bytes / 1KB), $Destination)
