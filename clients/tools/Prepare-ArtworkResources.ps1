param([switch]$Check)
$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
$repoRoot=Split-Path $clientRoot
$manifest=Get-Content (Join-Path $repoRoot 'data/images/artwork.json') -Raw | ConvertFrom-Json -AsHashtable
$paths=@($manifest.Values | ForEach-Object { if($_.images.webp){$_.images.webp}elseif($_.images.png){$_.images.png} } | Sort-Object -Unique)
$lines=@('<Project>', '  <!-- Generated from artwork.json; run clients/tools/Prepare-ArtworkResources.ps1 after asset changes. -->', '  <ItemGroup>')
foreach($path in $paths){
    if($path -notmatch '^(webp|png)/[a-zA-Z0-9_/-]+\.(webp|png)$'){throw ('Unexpected art path: '+$path)}
    if(-not (Test-Path -LiteralPath (Join-Path $repoRoot ('data/images/'+$path)))){throw ('Missing registered art: '+$path)}
    $lines+='    <AvaloniaResource Include="../../data/images/'+$path+'" Link="Assets/Art/'+$path+'" />'
}
$lines+=@('  </ItemGroup>','</Project>')
$output=($lines -join "`n")+"`n"
$destination=Join-Path $clientRoot 'PocketEngine.Client.Avalonia/ArtworkResources.props'
if($Check){
    if(-not (Test-Path -LiteralPath $destination) -or [IO.File]::ReadAllText($destination).Replace("`r`n","`n") -ne $output){throw 'Artwork resource list is stale; regenerate it.'}
}else{[IO.File]::WriteAllText($destination,$output,[Text.UTF8Encoding]::new($false))}
Write-Output ('Verified '+$paths.Count+' registered artwork resources, including PNG-only entries.')
