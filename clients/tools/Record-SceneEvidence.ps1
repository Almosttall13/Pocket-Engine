$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
$repoRoot=Split-Path $clientRoot
$smoke=Get-Content (Join-Path $clientRoot 'artifacts/scene-evidence.json') -Raw | ConvertFrom-Json
$playable=Get-Content (Join-Path $clientRoot 'artifacts/playable-evidence.json') -Raw | ConvertFrom-Json
$gestures=Get-Content (Join-Path $clientRoot 'artifacts/gesture-evidence.json') -Raw | ConvertFrom-Json
$interactions=Get-Content (Join-Path $clientRoot 'artifacts/interaction-evidence.json') -Raw | ConvertFrom-Json
$resources=Get-Content (Join-Path $clientRoot 'artifacts/resource-evidence.json') -Raw | ConvertFrom-Json
$textCache=Get-Content (Join-Path $clientRoot 'artifacts/text-cache-evidence.json') -Raw | ConvertFrom-Json
$androidGame=Get-Content (Join-Path $clientRoot 'artifacts/android-playable-evidence.json') -Raw | ConvertFrom-Json
$regular=Get-Content (Join-Path $clientRoot 'artifacts/android-scene-regular.json') -Raw | ConvertFrom-Json
$recreated=Get-Content (Join-Path $clientRoot 'artifacts/android-scene-recreated.json') -Raw | ConvertFrom-Json
$sources=@(Get-ChildItem (Join-Path $clientRoot 'PocketEngine.Client.Avalonia'),(Join-Path $clientRoot 'PocketEngine.Client.Android'),(Join-Path $clientRoot 'PocketEngine.Client.Desktop') -Recurse -File |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and $_.Extension -in '.cs','.csproj','.props' })
$sources+=@(Get-ChildItem (Join-Path $repoRoot 'src/PocketEngine.App'),(Join-Path $repoRoot 'src/PocketEngine.Presentation') -Recurse -File |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and $_.Extension -in '.cs','.csproj' })
$apk=Join-Path $clientRoot 'PocketEngine.Client.Android/bin/Release/net10.0-android/org.pocketengine.client-Signed.apk'
$apkHash=(Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant()
if($apkHash -ne $regular.SHA256 -or $apkHash -ne $androidGame.OrdinaryAPK){throw 'Current ordinary APK does not match the observed host/gameplay evidence.'}
$fingerprint=($sources | Sort-Object FullName | ForEach-Object { [IO.Path]::GetRelativePath($repoRoot,$_.FullName).Replace('\','/')+':'+(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }) -join "`n"
$sourceHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($fingerprint))).ToLowerInvariant()
$result=[ordered]@{
    Date='2026-12-05'; Base='8dc56f5'; Branch='codex/avalonia-first-playable'; RuntimeSourceSHA256=$sourceHash;
    Scope='A4 functional input/resource/lifecycle exit; A5 reference performance, hosted CI and owner acceptance pending';
    Phases=[ordered]@{A0='Done';A1='Done';A2='Done';A3='Done';A4='Done';A5='Not started'};
    Builds=[ordered]@{DesktopRelease='Passed, zero warnings/errors';AndroidRelease='Passed, zero warnings/errors';AndroidEnableMarshalMethods=$false;PublishTrimmed=$false;RunAOTCompilation=$false;OrdinaryPackageHasRecreationInstrumentation=$false};
    Windows=[ordered]@{NativeLaunch=$true;ClientViewport='360x640 logical';Inspection=$true;EscapeReturnsToBoard=$true;CleanClose=$true;
        EnergyAttachment=$true;ListChoiceValidatedAndSubmitted=$true;EndTurnAndHeuristicResponse=$true;DisclosedChoiceInspection=$true;
        ContinuousTargetChoiceTurn='Observed in native Windows host, including hand drag and choice peek/Escape';ReferenceVMPerformance='Not run'};
    Android=[ordered]@{Status='Physical gameplay, live-session recreation, background/resume and explicit process-loss restart observed';
        CurrentOrdinaryAPK=[ordered]@{Bytes=(Get-Item $apk).Length;SHA256=$apkHash;InstalledOrLaunched=$true};
        Gameplay=$androidGame;
        HostSceneObservations=[ordered]@{Scope='Current ordinary host scene; verification APK separately identified';
        Model=$regular.Model;OS=$regular.Android;ABI=$regular.ABI;SceneInstalledLog=$regular.SceneInstalledLog;ActivityStartObservation=$regular.Launch;
        ActivityRecreation=[ordered]@{Verified=$recreated.ActivityRecreationVerified;Lifecycle=$recreated.Lifecycle;VerificationAPK=$recreated.SHA256};
        BackgroundResumeSameProcess=$regular.BackgroundResumeSameProcess;FatalProcessLogMessages=$regular.FatalProcessLogMessages;
        OrdinaryAPK=[ordered]@{Bytes=$regular.APKBytes;SHA256=$regular.SHA256};Screenshot=$regular.Screenshot;
        PriorA3Readability='2026-12-04 physical English/Spanish inspection and Back at app text scale 1.5; OS font scale unchanged. Current headless gallery retains coverage';
        PriorSpanishScreenshot='artifacts/android-scene-es-150.png';
        TimingScope='Single untrimmed observations only. Activity launch is not usable-board readiness; scene loading remains above target.'}};
    PortableTests=[ordered]@{Passed=61;Failed=0;CatalogSize=2723;FullSuiteRun=$false;Filters=@('Battlefield presentation:','presentation-boundary','APP-','Energy Preview:','Docs:','client-contract-coverage')};
    FinalDocumentationChecks=[ordered]@{Passed=24;Failed=0;Filters=@('Docs:','client-contract-coverage');ArtworkResourceManifest='158 entries verified';WhitespaceCheck='git diff --check passed'};
    SceneSmoke=$smoke;PlayableSmoke=$playable;GestureSmoke=$gestures;InteractionSmoke=$interactions;ResourceSmoke=$resources;TextCacheSmoke=$textCache;
    SharedProcessArtworkLedger=$true;SelectedRegisteredArtwork=158;PNGOnlyArtwork=0;
    HostedCI='Workflow extended, not executed here'; LocalArtifacts='clients/artifacts is ignored; CI uploads gallery captures when run';
    Pending=@('A5: reference VM/emulator, repeatable timing/memory, five-minute emulator pressure survival, hosted CI and owner acceptance',
        'Android startup remains above target; latest ordinary activity-start timed out before scene readiness, then rendered successfully');
}
[IO.File]::WriteAllText((Join-Path $clientRoot 'scene-evidence.json'),($result|ConvertTo-Json -Depth 15)+"`n",[Text.UTF8Encoding]::new($false))
Write-Output 'Recorded current scene checkpoint with source/APK identity, executed checks and remaining gates.'
