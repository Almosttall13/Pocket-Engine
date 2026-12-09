param([string]$Runtime='win-x64',[switch]$IncludeArtwork)
$ErrorActionPreference='Stop'
if($Runtime -ne 'win-x64'){throw 'The current reference package is Windows x64 only.'}
$clientRoot=Split-Path $PSScriptRoot
$name='windows-reference-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)
$package=Join-Path $clientRoot "artifacts/$name"
Push-Location $clientRoot
try {
    & dotnet publish PocketEngine.Client.Desktop/PocketEngine.Client.Desktop.csproj -c Release -r $Runtime --self-contained true `
        --configfile NuGet.Config -o $package
    if($LASTEXITCODE){throw 'Desktop reference publish failed.'}
} finally {Pop-Location}
# Card art stays out of the package unless asked for; then it is staged WebP only (artwork.json + webp/), never the PNG masters.
if($IncludeArtwork){
    & (Join-Path $PSScriptRoot 'Export-Artwork.ps1') -Destination (Join-Path $package 'artwork') | Out-Host
    if(Get-ChildItem (Join-Path $package 'artwork') -Recurse -File -Filter *.png){throw 'Packaged artwork holds a PNG.'}
}
foreach($required in @('PocketEngine.Client.Desktop.exe','PocketEngine.Client.Avalonia.dll','hostfxr.dll','coreclr.dll')){
    if(-not(Test-Path -LiteralPath (Join-Path $package $required))){throw "Reference package is missing $required"}
}
$payload=@(Get-ChildItem $package -Recurse -File | Sort-Object FullName | ForEach-Object {
    [ordered]@{Path=[IO.Path]::GetRelativePath($package,$_.FullName).Replace('\','/');Bytes=$_.Length;SHA256=(Get-FileHash $_.FullName).Hash.ToLowerInvariant()}
})
$manifest=[ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');Runtime=$Runtime;SelfContained=$true;IncludesArtwork=[bool]$IncludeArtwork;
    Scope='Prepared-turn reference package; publishing does not establish VM performance or owner acceptance';
    Steps=@('Extract to a new directory on the Windows 10 VM with 4 GB RAM and 2 vCPUs','Record actual OS/build, memory, processors, display and scaling','Run PocketEngine.Client.Desktop.exe, press Start, inspect, target an offered action, resolve the list choice and End Turn','Capture English/Spanish at 1x/1.5x; complete roadmap timing, memory and lifecycle checks');
    Payload=$payload}
[IO.File]::WriteAllText((Join-Path $package 'reference-package.json'),($manifest|ConvertTo-Json -Depth 6)+"`n",[Text.UTF8Encoding]::new($false))
$zip=$package+'.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($package,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
$evidence=[ordered]@{UTC=$manifest.UTC;Runtime=$Runtime;SelfContained=$true;IncludesArtwork=[bool]$IncludeArtwork;PayloadFiles=$payload.Count;PayloadBytes=($payload.Bytes|Measure-Object -Sum).Sum;
    ZipBytes=(Get-Item $zip).Length;SHA256=(Get-FileHash $zip).Hash.ToLowerInvariant();ZIP='artifacts/'+$name+'.zip';NativeReferenceRun='Pending'}
[IO.File]::WriteAllText((Join-Path $clientRoot 'artifacts/windows-reference-package.json'),($evidence|ConvertTo-Json)+"`n",[Text.UTF8Encoding]::new($false))
Write-Output $zip
