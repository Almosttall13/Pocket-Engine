$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
$path=Join-Path $clientRoot 'a5-evidence.json'
$prior=Get-Content $path -Raw|ConvertFrom-Json
$profiledAot=if($prior.ExperimentalAOT){$prior.ExperimentalAOT}else{$prior.EarlierStudies.ProfiledAotBuild}
function ReadArtifact([string]$Name){
    $file=Join-Path $clientRoot "artifacts/$Name.json"
    if(Test-Path -LiteralPath $file){return Get-Content $file -Raw|ConvertFrom-Json}
    return [pscustomobject]@{Status='Pending';Artifact="artifacts/$Name.json"}
}
$phone=ReadArtifact 'android-fullaot-android-arm64'
$emulator=ReadArtifact 'android-fullaot-android-x64'
$phoneStartup=ReadArtifact 'android-startup-phone-current-startup'
$phoneFrames=ReadArtifact 'phone-current-drag'
$phoneSurvival=ReadArtifact 'phone-a5-survival'
$emulatorStartup=ReadArtifact 'android-startup-emulator-current-startup'
$emulatorFrames=ReadArtifact 'emulator-current-drag'
$emulatorSurvival=ReadArtifact 'emulator-a5-survival'
$nativeResources=ReadArtifact 'native-resource-workloads'
foreach($pair in @(@($phone,$phoneStartup.APK.SHA256),@($phone,$phoneFrames.APK),@($phone,$phoneSurvival.APK),
    @($emulator,$emulatorStartup.APK.SHA256),@($emulator,$emulatorFrames.APK),@($emulator,$emulatorSurvival.APK))){
    if($pair[1] -and $pair[0].SHA256 -ne $pair[1]){throw 'Current candidate and measured APK identities disagree.'}
}
$result=[ordered]@{
    Date='2026-12-06';UTC=[DateTimeOffset]::UtcNow.ToString('o');Phase='A5';Status='Started';
    WorkState=if($nativeResources.Pass){'Native gallery, denied-art and pinned-raster survival/renewal accepted on separately identified verification APKs; ordinary isolation checked. Startup, Windows reference, exact-revision CI and owner gates remain separate.'}else{'Startup experiments remain separate from established native measurements; native resource workloads and other acceptance gates require their own evidence.'};
    Base='8dc56f5';Branch='codex/avalonia-first-playable';
    Phases=[ordered]@{A0='Done';A1='Done';A2='Done';A3='Done';A4='Done';A5='Started'};
    CurrentCandidates=[ordered]@{Phone=$phone;Emulator=$emulator;
        Role='Established measurement baseline. The newer startup-overlap, serialization and catalog/layout builds below do not inherit its native frame/memory observations.';
        SourceScope='Runtime sources were frozen across the two current builds; source-guard metadata was added to the build tool before the phone build';
        BuildPolicy='FullAot is an explicit candidate mode. Baseline remains the default. Portable Engine/App/Presentation stay net8 and UI-free'};
    PhoneStartupBaseline=$prior.PhoneStartupBaseline;
    Phone=[ordered]@{Startup=$phoneStartup;Frames=$phoneFrames;SurvivalAndMemory=$phoneSurvival;
        Functional=(ReadArtifact 'phone-current-functional');WalkthroughRestart=(ReadArtifact 'android-startup-phone-current-functional')};
    Emulator=[ordered]@{API=31;OS='Android 12';RAMMiB=2048;VirtualCPUs=2;Display='720x1600 at 320 dpi';
        Hypervisor='AEHD 2.2; valid Google/Microsoft signatures, installed and verified usable';GPU='Host mode; NVIDIA GeForce GTX 1070';
        Startup=$emulatorStartup;Frames=$emulatorFrames;SurvivalAndMemory=$emulatorSurvival};
    Windows=[ordered]@{ReferenceVM='Unavailable; owner expects Windows 10 / 4 GB / 2 vCPUs later';
        CurrentHost='Windows 10 Pro 19045, approximately 24 GB RAM and 4 logical processors; diagnostic only';
        ReferencePackage=(ReadArtifact 'windows-reference-package');ReferenceAcceptance='Pending'};
    LocalChecks=[ordered]@{Scope='Historical build/selected-check summaries retained; headless resource/text-cache artifacts can be refreshed independently and imply no native APK acceptance. Later experiment checks are scoped within their own records';DesktopRelease='Passed, zero warnings/errors';AndroidFullAotArm64='Passed, zero warnings/errors';
        AndroidFullAotX64='Passed, zero warnings/errors';Headless='Exact fonts, gallery, playable, gestures, interaction, resources and text cache passed';
        Portable='61/61 selected checks from 2723; not a full-suite run';ArtworkResources=158;NewParkedCardRegression='Failed before repair; passes after repair';
        ResourceSmoke=(ReadArtifact 'resource-evidence');TextCacheSmoke=(ReadArtifact 'text-cache-evidence');
        StartupHostDiagnostic=(ReadArtifact 'startup-host-profile')};
    StartupOverlap=(ReadArtifact 'early-load-experiment');
    StartupSerialization=(ReadArtifact 'save-writer-experiment');
    StartupCatalogLayout=(ReadArtifact 'catalog-layout-experiment');
    NativeResourceWorkloads=$nativeResources;
    EarlierStudies=[ordered]@{ProfiledAotBuild=$profiledAot;InitialFullAotStartup=(ReadArtifact 'android-startup-fullaot-initial');
        InitialPhoneFrames=(ReadArtifact 'phone-fullaot-drag-five');EmulatorSoftwareProbe=(ReadArtifact 'emulator-fullaot-drag-probe');
        EmulatorHardwareWithBuildLoad=(ReadArtifact 'emulator-hardware-drag-five');
        InitialPhoneFunctional='Earlier full-AOT APK 8f4670de0de0a905f05020389b896e79943ccfa7afac484dae4c4325e755b7a4 completed Bench placement, Energy attachment, inspection/list choice and End Turn/Heuristic response, turn 3 to 5';
        InitialPhoneScreenshot='artifacts/android-a5-fullaot-continuous-turn.png'};
    FailuresAndLimitations=@((@($prior.FailuresAndLimitations|Where-Object {$_ -ne 'Memory survival uses normal-art inspection/locale/scale/scroll churn. Deliberate denied-art workload is separately verified headlessly'})+@(
        'Profiled AOT retained most catalog/replay startup cost. Full AOT improved timing but does not meet 4 seconds',
        'Generated JSON-reader experiment failed extension-data/default-value compatibility checks and was removed; established readers remain in use',
        'Native drag exposed a missing parked Mini; regression reproduced it and the release path now rebuilds the visible parked draft',
        'Repeated layout updates recreated unchanged cue brushes; availability/target updates are now idempotent',
        'A short ten-second swipe triggered the correct hold behavior; it was rejected as drag timing. The recorded path crosses the threshold before 300 ms',
        'SwiftShader emulator probe and hardware runs overlapping compilation are retained separately; current measurements use host GPU after builds',
        'Driver SDK package was unavailable; official signed Google release installed successfully after an explicit elevated working directory fixed the INF path',
        'Phone disconnected during candidate installation; hung ADB command was stopped and the phone was reconnected. New ADB wrappers bound waits to 60 seconds',
        'Established baseline survival uses normal-art churn. NativeResourceWorkloads records separate verification-APK gallery, explicit denial and pinned artwork-budget pressure; this is not OS-wide low-memory/LMK simulation or ordinary startup/frame acceptance',
        'Startup is a layout/admission marker, not a GPU-present timestamp, and includes explicit Start plus polling/settling latency',
        'The first early-loading phone attempt ran behind a locked screen and produced no live-input milestone. Its raw/partial evidence is retained and excluded; the harness now rejects locked screens before each sample'))|Select-Object -Unique);
    HostedCI=[ordered]@{Policy='Exact-commit clean builds/checks required; see branch workflow runs for current status';
        Workflow='.github/workflows/client-bootstrap.yml';Matrix='Desktop/font/gallery/fixture/portable/resource-harness checks; ordinary Android Baseline arm64 and FullAot arm64/x64, plus opt-in FullAot resource-verification arm64/x64 with package-role checks';
        Runs='https://github.com/Almosttall13/Pocket-Engine/actions/workflows/client-bootstrap.yml';
        RecordedResult=(ReadArtifact 'hosted-ci-evidence')};
    OpenGates=@('Android cold startup remains above 4 seconds; continue catalog/replay/framework initialization profiling',
        'Final ordinary candidate requires its own five-launch timing, drag/frame and reference observations; prior APK results do not transfer',
        'Windows reference VM timing, memory, text and lifecycle observations',
        'Owner task acceptance and retirement decision; WinForms remains available',
        'Complete remaining reference-specific workloads; exact-revision CI results are recorded separately, without inferring native acceptance');
    ArtifactPolicy='Raw logs, captures, APKs and reference ZIPs are under ignored clients/artifacts; structured samples and identities are retained here';
    A4Checkpoint='scene-evidence.json remains historical A4 source/APK evidence and is not regenerated for later A5 binaries';
}
[IO.File]::WriteAllText($path,($result|ConvertTo-Json -Depth 22)+"`n",[Text.UTF8Encoding]::new($false))
Write-Output 'Recorded current A5 measurements with per-APK identities, retained failures and open gates.'
