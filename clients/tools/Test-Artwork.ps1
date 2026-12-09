<#
.SYNOPSIS
Checks the shipped card art: every artwork.json entry names a WebP under webp/, and every WebP that is present is a
real WebP within the size cap. PNG masters (the "png" keys and png/) are not part of the shipped set and are not checked.

.DESCRIPTION
Fails (exit 1) when an entry has no "webp" key or names a path outside webp/, when a present file is not WebP, or when
a present file is over -MaxBytes. Entries whose WebP file is absent draw the placeholder face; they are listed but only
fail with -RequireAll. Files under webp/ that no entry names are listed as unreferenced and never staged.

.EXAMPLE
./tools/Test-Artwork.ps1
./tools/Test-Artwork.ps1 -Output artifacts/artwork-check.json
#>
param(
    [string]$ArtworkRoot = (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'data/images'),
    [int]$MaxBytes = 128KB,
    [switch]$RequireAll,
    [string]$Output
)
$ErrorActionPreference = 'Stop'
$ArtworkRoot = [IO.Path]::GetFullPath($ArtworkRoot)
$manifestPath = Join-Path $ArtworkRoot 'artwork.json'
if (-not (Test-Path -LiteralPath $manifestPath)) { throw "No artwork.json in $ArtworkRoot" }
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json -AsHashtable

# Width and height from the RIFF header (lossy VP8, lossless VP8L or extended VP8X), or $null when it is not WebP.
function Get-WebPSize([string]$path) {
    $stream = [IO.File]::OpenRead($path)
    try { $raw = [byte[]]::new(30); if ($stream.Read($raw, 0, 30) -lt 30) { return $null } } finally { $stream.Dispose() }
    $ascii = [Text.Encoding]::ASCII
    if ($ascii.GetString($raw, 0, 4) -ne 'RIFF' -or $ascii.GetString($raw, 8, 4) -ne 'WEBP') { return $null }
    [int[]]$h = $raw   # as int, so shifts do not wrap at a byte
    switch ($ascii.GetString($raw, 12, 4)) {
        'VP8X' { return @((1 + $h[24] + ($h[25] -shl 8) + ($h[26] -shl 16)), (1 + $h[27] + ($h[28] -shl 8) + ($h[29] -shl 16))) }
        'VP8 ' { return @((($h[26] -bor ($h[27] -shl 8)) -band 0x3fff), (($h[28] -bor ($h[29] -shl 8)) -band 0x3fff)) }
        'VP8L' { if ($h[20] -ne 0x2f) { return $null }
                 return @((1 + $h[21] + (($h[22] -band 0x3f) -shl 8)), (1 + ($h[22] -shr 6) + ($h[23] -shl 2) + (($h[24] -band 0xf) -shl 10))) }
        default { return $null }
    }
}

$failures = [Collections.Generic.List[string]]::new()
$missing = [Collections.Generic.List[string]]::new()
$present = [Collections.Generic.List[object]]::new()
$referenced = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($key in ($manifest.Keys | Sort-Object)) {
    $images = $manifest[$key]['images']
    $relative = if ($images -is [Collections.IDictionary]) { $images['webp'] } else { $null }
    if (-not $relative) { $failures.Add("$key has no webp entry"); continue }
    if (-not $relative.StartsWith('webp/', [StringComparison]::Ordinal) -or -not $relative.EndsWith('.webp', [StringComparison]::OrdinalIgnoreCase) `
        -or $relative.Contains('..') -or $relative.Contains('\') -or $relative.Contains(':')) { $failures.Add("$key names '$relative', not a file under webp/"); continue }
    [void]$referenced.Add($relative)
    $path = Join-Path $ArtworkRoot $relative
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { $missing.Add("$key ($relative)"); continue }
    $bytes = (Get-Item -LiteralPath $path).Length
    $size = Get-WebPSize $path
    if ($null -eq $size) { $failures.Add("$key ($relative) is not a WebP file"); continue }
    if ($bytes -gt $MaxBytes) { $failures.Add("$key ($relative) is $bytes bytes, over the $MaxBytes-byte cap") }
    $present.Add([ordered]@{ Key = $key; Path = $relative; Bytes = $bytes; Width = $size[0]; Height = $size[1] })
}
if ($RequireAll) { foreach ($m in $missing) { $failures.Add("$m has no WebP file") } }
$webpRoot = Join-Path $ArtworkRoot 'webp'
$unreferenced = @(if (Test-Path -LiteralPath $webpRoot) {
    Get-ChildItem -LiteralPath $webpRoot -Recurse -File | ForEach-Object { 'webp/' + [IO.Path]::GetRelativePath($webpRoot, $_.FullName).Replace('\', '/') } |
        Where-Object { -not $referenced.Contains($_) } | Sort-Object })

$sizes = @($present | ForEach-Object { $_.Bytes } | Sort-Object)
$largest = $present | Sort-Object { $_.Bytes } -Descending | Select-Object -First 1
$report = [ordered]@{
    UTC = [DateTimeOffset]::UtcNow.ToString('o'); Entries = $manifest.Count; WebPPresent = $present.Count; MaxBytes = $MaxBytes
    TotalBytes = [long]($sizes | Measure-Object -Sum).Sum
    MedianBytes = if ($sizes.Count) { $sizes[[int][Math]::Floor(($sizes.Count - 1) / 2)] } else { 0 }
    Largest = if ($largest) { [ordered]@{ Key = $largest.Key; Bytes = $largest.Bytes } } else { $null }
    OtherDimensions = @($present | Where-Object { $_.Width -ne 616 -or $_.Height -ne 384 } | ForEach-Object { "$($_.Key) $($_.Width)x$($_.Height)" })
    MissingDrawPlaceholder = @($missing); Unreferenced = $unreferenced; Failures = @($failures)
}
if ($Output) {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Output))) | Out-Null
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($Output), ($report | ConvertTo-Json -Depth 5) + "`n", [Text.UTF8Encoding]::new($false))
}
Write-Output ("Artwork: {0} entries, {1} WebP present ({2:N0} KB total, median {3:N0} KB, largest {4} at {5:N0} KB, cap {6:N0} KB)." -f `
    $report.Entries, $report.WebPPresent, ($report.TotalBytes / 1KB), ($report.MedianBytes / 1KB), $report.Largest.Key, ($report.Largest.Bytes / 1KB), ($MaxBytes / 1KB))
if ($report.OtherDimensions.Count) { Write-Output ("Not 616x384: " + ($report.OtherDimensions -join ', ')) }
if ($missing.Count) { Write-Output ("No WebP file, placeholder face ($($missing.Count)): " + ($missing -join ', ')) }
if ($unreferenced.Count) { Write-Output ("Unreferenced WebP files, not staged ($($unreferenced.Count)): " + ($unreferenced -join ', ')) }
if ($failures.Count) { $failures | ForEach-Object { Write-Error $_ -ErrorAction Continue }; exit 1 }
Write-Output 'Artwork check passed.'
