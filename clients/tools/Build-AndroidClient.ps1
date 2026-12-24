param(
    [ValidateSet('Baseline','ProfiledAot','FullAot')][string]$Mode='Baseline',
    [ValidateSet('android-arm64','android-x64')][string]$Abi='android-arm64',
    [string]$AndroidSdkDirectory='', [string]$JavaSdkDirectory='',
    [ValidatePattern('^[a-z0-9-]*$')][string]$Tag='',
    [switch]$ResourceWorkload,
    # Milestone 7 A0: the motion trial, installed beside the game as an app of its own (Measure-AndroidMotion.ps1).
    [switch]$MotionTrial
)
$ErrorActionPreference='Stop'
if($ResourceWorkload -and -not $Tag){throw 'Resource verification requires a tag; never replace an ordinary measurement baseline.'}
if($MotionTrial -and (-not $Tag -or $ResourceWorkload)){throw 'The motion trial requires a tag and excludes -ResourceWorkload.'}
$clientRoot=Split-Path $PSScriptRoot
if(-not $AndroidSdkDirectory){$AndroidSdkDirectory=Join-Path $clientRoot '.toolchain/android-sdk'}
if(-not $JavaSdkDirectory){$JavaSdkDirectory=Join-Path $clientRoot '.toolchain/jdk'}
$project=Join-Path $clientRoot 'PocketEngine.Client.Android/PocketEngine.Client.Android.csproj'
$repoRoot=Split-Path $clientRoot
function SourceHash(){
    $roots=@('clients/PocketEngine.Client.Avalonia','clients/PocketEngine.Client.Android','clients/PocketEngine.Client.Desktop','clients/PocketEngine.Client.ResourceProbe',
        'src/PocketEngine','src/PocketEngine.App','src/PocketEngine.Presentation') | ForEach-Object {Join-Path $repoRoot $_}
    $files=Get-ChildItem $roots -Recurse -File | Where-Object {$_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Extension -in '.cs','.csproj','.props'}
    $fingerprint=($files|Sort-Object FullName|ForEach-Object {[IO.Path]::GetRelativePath($repoRoot,$_.FullName).Replace('\','/')+':'+(Get-FileHash $_.FullName).Hash.ToLowerInvariant()}) -join "`n"
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($fingerprint))).ToLowerInvariant()
}
$sourceBefore=SourceHash
Push-Location $clientRoot
try {
    # The custom mode/ABI properties are interpreted only by the Android host.
    # Avoid global PublishTrimmed/RuntimeIdentifier on portable dependencies.
    & dotnet build $project -c Release --configfile (Join-Path $clientRoot 'NuGet.Config') `
        "-p:ClientAndroidMode=$Mode" "-p:ClientAndroidAbi=$Abi" `
        "-p:AndroidSdkDirectory=$AndroidSdkDirectory" "-p:JavaSdkDirectory=$JavaSdkDirectory" `
        -p:VerifyActivityRecreation=false "-p:VerifyResourceWorkload=$($ResourceWorkload.IsPresent.ToString().ToLowerInvariant())" `
        "-p:VerifyMotionTrial=$($MotionTrial.IsPresent.ToString().ToLowerInvariant())"
    if($LASTEXITCODE){throw "Android $Mode/$Abi build failed."}
} finally { Pop-Location }
if((SourceHash) -ne $sourceBefore){throw 'Runtime sources changed during the build; candidate identity is ambiguous.'}
$apk=Join-Path $clientRoot "PocketEngine.Client.Android/bin/Release/net10.0-android/$Abi/org.pocketengine.client$(if($MotionTrial){'.motiontrial'})-Signed.apk"
if(-not(Test-Path -LiteralPath $apk)){throw 'Expected signed APK was not produced.'}
$probeAssembly=$null
if($Mode -eq 'FullAot'){
    $archive=[IO.Compression.ZipFile]::OpenRead($apk)
    try{$probeAssembly=@($archive.Entries|Where-Object FullName -like '*libaot-PocketEngine.Client.ResourceProbe.dll.so').Count -gt 0}
    finally{$archive.Dispose()}
    if($probeAssembly -ne ($ResourceWorkload.IsPresent -or $MotionTrial.IsPresent)){throw 'Resource-verification payload and requested build role disagree.'}
}
$artifactRoot=Join-Path $clientRoot 'artifacts'; [IO.Directory]::CreateDirectory($artifactRoot)|Out-Null
$name="android-$($Mode.ToLowerInvariant())-$Abi"
if($Tag){$name+='-'+$Tag}
$copy=Join-Path $artifactRoot "$name.apk"
if(Test-Path -LiteralPath $copy){
    $oldHash=(Get-FileHash $copy).Hash.ToLowerInvariant()
    Copy-Item -LiteralPath $copy -Destination (Join-Path $artifactRoot "archive-$oldHash.apk")
}
Copy-Item -LiteralPath $apk -Destination $copy
$result=[ordered]@{UTC=[DateTimeOffset]::UtcNow.ToString('o');Mode=$Mode;ABI=$Abi;
    RuntimeSourceSHA256=$sourceBefore;RuntimeSourceScope='Engine, App, Presentation, all three UI hosts and ResourceProbe; cs/csproj/props excluding bin/obj';
    ResourceWorkloadVerification=$ResourceWorkload.IsPresent;
    MotionTrial=$MotionTrial.IsPresent;
    ResourceProbeAssemblyInAPK=$probeAssembly;
    FixtureManifestSHA256=(Get-FileHash (Join-Path $repoRoot 'data/client-fixtures/manifest.json')).Hash.ToLowerInvariant();
    ArtworkManifestSHA256=(Get-FileHash (Join-Path $repoRoot 'data/images/artwork.json')).Hash.ToLowerInvariant();
    FontManifestSHA256=(Get-FileHash (Join-Path $clientRoot 'PocketEngine.Client.Avalonia/Assets/Fonts/manifest.json')).Hash.ToLowerInvariant();
    PublishTrimmed=($Mode -ne 'Baseline');TrimMode=if($Mode -eq 'Baseline'){'None'}else{'partial'};
    RunAOTCompilation=($Mode -ne 'Baseline');AndroidEnableProfiledAot=($Mode -eq 'ProfiledAot');
    AndroidEnableMarshalMethods=$false;SHA256=(Get-FileHash $copy -Algorithm SHA256).Hash.ToLowerInvariant();
    Bytes=(Get-Item $copy).Length;APK="artifacts/$name.apk"}
[IO.File]::WriteAllText((Join-Path $artifactRoot "$name.json"),($result|ConvertTo-Json)+"`n",[Text.UTF8Encoding]::new($false))
Write-Output $copy
