# Windows and Android client development

The hosts now share an initial playable battlefield over the existing App controller. Press **Start** to load the prepared turn. Use **Energy** then a highlighted recipient, or drag an offered hand card onto its target. Click/tap a card for complete rules and explicit offered actions; choices require selection and validated OK. End Turn runs the deterministic Heuristic opponent. Both public future-Energy previews remain projected from the engine. EN/ES and Aa switch language/text scale. The **i** status drawer provides Restart prepared turn, Attack scenario and Choice scenario; the left drawer shows events.

Phase exits are defined in [the roadmap](../docs/client/roadmap/cross-platform-client-roadmap.md): A0–A4 are Done; A5 is Started. Real-engine gameplay, input edge cases, bounded artwork/text caches and functional lifecycle checks pass. Android process loss starts at an explicit Start screen. A5 measurements identify passing checks and open gates separately in [A5 evidence](a5-evidence.json).

Run from clients/ so its SDK pin selects .NET 10.0.404. Avalonia packages are pinned to 12.2.1. The root SDK/feed remains unchanged for the portable engine solution. The three normal-width faces are bundled under PocketEngine.Client.Avalonia/Assets/Fonts with exact hashes and owner-confirmed permission.

```powershell
dotnet restore PocketEngine.Client.Desktop/PocketEngine.Client.Desktop.csproj --configfile NuGet.Config
dotnet build PocketEngine.Client.Desktop/PocketEngine.Client.Desktop.csproj -c Release --no-restore
dotnet run --project PocketEngine.Client.Desktop/PocketEngine.Client.Desktop.csproj -c Release
dotnet workload install android --source https://api.nuget.org/v3/index.json
dotnet build PocketEngine.Client.Android/PocketEngine.Client.Android.csproj -t:InstallAndroidDependencies -p:AndroidSdkDirectory=C:/Android/sdk -p:JavaSdkDirectory=C:/Android/jdk -p:AcceptAndroidSDKLicenses=True
dotnet build PocketEngine.Client.Android/PocketEngine.Client.Android.csproj -c Release -p:AndroidSdkDirectory=C:/Android/sdk -p:JavaSdkDirectory=C:/Android/jdk
```

Use the same AndroidSdkDirectory/JavaSdkDirectory for dependency installation and builds; the example paths are configurable. Android ARM64 is the physical-phone target; x64 is for the emulator. APK build success is separate from device installation/launch evidence. No SDK license is accepted except through the explicitly invoked installation target.

Generate v4 fixtures from the repository root:

```powershell
dotnet run --project tools/PrepareClientFixtures -c Release
```

This creates ordinary .pocketmatch files under data/client-fixtures, plus a manifest of seeds/action positions/hashes. It verifies replay, production restore, both previews and intended actions/choice before emitting success. Files reconstruct both seats; internal fixture data is not a player-facing snapshot.

## Historical A4 checkpoint — 2026-12-05, before A5 measurements

Desktop and Android Release builds pass with zero warnings/errors. Headless Skia verifies exact Heavy/Book/Futura faces at weights 800/400/900, the real-art gallery, actual 2x rendering, long rows and neutral missing-template details. Real-engine checks cover a continuous targeted action/choice/End Turn/opponent turn, attack fixture, stale/duplicate rejection and guarded watchdog recovery. Mouse/touch injection covers two holds, park/cancel, a valid drop, Escape and background admission. Three pocket-v4 fixtures retain restore/preview verification. The focused portable suite passes 61/61 selected checks (2,723-test catalog). See [current scene evidence](scene-evidence.json) and [historical bootstrap evidence](bootstrap-evidence.json).

The Android APK remains untrimmed/non-AOT. The Moto G Power (2022), Android 12/ARM64 passes scene display, Home/resume, touch inspection and Back to the board. An opt-in build verifies activity destruction/recreation with saved state and a fresh view; ordinary packages omit that code. Native Windows launch at 360x640, inspection, Escape and close are observed. Exact host/artifact observations are recorded separately from gameplay acceptance.

The initial build crashed at `Application.OnCreate` with an unregistered native callback. Keep `AndroidEnableMarshalMethods=false`, the concrete application callback and explicit AppCompat theme until a separate device check proves an alternative safe. The original font-only ADB cold launch was 5,630 ms. Current scene resource/projection timing is logged independently and remains above the 4-second Android target; ADB activity launch is not board readiness. English/Spanish project one restored snapshot, avoiding a second catalog load/replay. No five-run startup or drag performance pass is claimed.

The Android walkthrough completes touch Bench placement, Energy attachment, inspection, Serena's choice, End Turn and the Heuristic response. The current verification build preserves a selected choice through activity recreation in the same session; Back cannot abandon it. Screen lock cancels an unsubmitted Energy draft and preserves the match. The current ordinary APK separately passes an Energy action and force-stop/relaunch with explicit Start, without recreation instrumentation. This simulates process loss, not a low-memory kill. Both APK hashes are recorded separately. English/Spanish rules/credit at 1.5x were physically reviewed in the prior A3 checkpoint; current headless captures retain that coverage.

Phone testing found and fixed the empty-Bench touch hit area and low-contrast choice labels. The ordinary APK is installed. Current Windows native checks complete the continuous turn, drag and choice peek/Escape. Resource checks cover priority/cancellation, pinned pressure, capacity renewal, injected worker/allocation faults, delayed draw/codec release and scope replacement, with zero final ownership. The 40-Board-plus-one-Full gallery peaks at 6,420,992 artwork bytes with no normal-art denials. The text cache peaks at 256 entries/471,552 estimated payload bytes; active layouts survive eviction and oversized runs remain uncached. These are functional bounds, not whole-process or performance acceptance. Hosted CI, reference VM/emulator measurements and owner acceptance remain pending. Latest ordinary resource/projection time is 9,534 ms; its activity-start command timed out before the scene rendered successfully. The original Windows checkout remains untouched.

## Scene checks and assets

From `clients/`, run `dotnet run --project PocketEngine.Client.Smoke/PocketEngine.Client.Smoke.csproj -c Release`. It runs the presentation gallery, real-controller turn/choice/attack, mouse/touch, interaction, resource and text-cache checks. Append `-- --playable-only`, `-- --gestures-only`, `-- --interactions-only`, `-- --resources-only` or `-- --text-cache-only` for a focused run after shared content/font bootstrap. Local captures and the six corresponding JSON evidence files are under ignored `clients/artifacts/`; CI is configured to upload them. The tracked checkpoint identifies sources/APKs and distinguishes native observations from headless checks.

Run `./tools/Prepare-ArtworkResources.ps1` after changing the artwork manifest; CI uses `-Check` to reject a stale resource list. The generated props packages all 158 selected manifest entries, preferring WebP and preserving six PNG-only entries. Credits are retained. Authorized target-size requests use one worker and at most 32 queued unique items, prioritized Full/Board/Hand before speculative work. CPU raster reservations include source/decode staging and padded buffers; compositor draws retain leases. Offscreen controls release leases and renew after capacity changes. Production views share one process ledger across activity recreation. Application shaped runs are bounded to 256 entries/2 MiB estimated payload; framework line layouts/glyph atlases and process overhead are separate measurements.

For explicit device recreation verification, build Android with `-p:VerifyActivityRecreation=true` and the usual SDK/JDK/untrimmed options, then run `./tools/Verify-AndroidScene.ps1 -ExpectRecreation`. That build recreates its first activity once and logs the lifecycle. Rebuild with `-p:VerifyActivityRecreation=false` and rerun the script without the switch before delivering an ordinary APK. Device scripts require exactly one authorized phone and only capture while Pocket Engine is focused. They retain activity-start and scene-installed observations separately.

## A5 measurements — updated 2026-12-06

[A5 evidence](a5-evidence.json) retains the five-run non-AOT phone baseline (18,416 ms median) and the initial full-AOT series (12,270 ms). Both exceed the 4-second target. Startup records process-start, preview-layout and live-input milestones separately; explicit Start remains required. The total includes a 700 ms input-settling delay and ADB polling latency and is not a GPU-present timestamp. All samples, including the earlier missed-Start failure, remain recorded.

Android-only `ClientAndroidMode` selects Baseline, ProfiledAot or FullAot. Baseline remains the default. AOT uses partial trimming with reflection enabled and dynamic JNI; experimental build options must remain local to the Android host so portable net8 projects do not acquire Android runtime packs. The initial full-AOT phone candidate completed the prepared turn. Native drag measurements also found a missing parked Mini after release; the new regression reproduced it, and the fix now rebuilds the parked presentation on release. Unchanged availability cues no longer allocate brushes on each layout update.

The shared content task now starts in `App.Initialize`, overlapping platform/window setup. Five-launch trials measured 11,689 ms on the phone versus a same-sitting unchanged control at 12,348 ms, and 14,514 ms on the 2 GiB emulator versus 16,356 ms. Both still fail the 4-second target. Full-catalog parsing, replay/compatibility checks, public previews and explicit Start remain required. Tagged build/source identities and all samples are in `StartupOverlap` within A5 evidence. Native Energy attachment, same-process Home/resume and backgrounding during cold initialization pass on the tagged emulator build; cold resume remains a read-only preview until explicit Start. These startup builds do not inherit older APKs' drag/memory observations.

Use `Build-AndroidClient.ps1 -Tag <experiment>` to preserve the ordinary measurement baseline while testing a separate APK. The startup harness rejects locked screens before each launch; the earlier lock-induced timeout remains retained as an invalid attempt.

The next startup pass isolates compatibility identity, replay, save writing and SHA-256 timing. Writer-only generated JSON metadata preserves the established reflection reader and exact save bytes. Five-launch candidate/control medians are 11,206/11,664 ms on the phone (about 4% lower) and 12,265/14,095 ms on the emulator (about 13% lower). Save-writing stage medians fall from 1,078 to 574 ms and from 1,765 to 672 ms respectively; SHA-256 itself is under 1 ms on the phone. These fixed-order comparisons retain every sample and do not claim statistical significance. Both still fail 4 seconds. `StartupSerialization` in A5 evidence records corrected build/source identities, stages, comparisons and separately scoped checks; prototype measurements remain historical. Catalog parsing remains a substantial measured cost. Nested stage timings overlap enclosing totals and must not be added together.

The Android 12 x64 emulator is installed at 2 GiB/2 vCPUs, 720x1600/320 dpi. Google's signed AEHD 2.2 driver is installed and usable. Host GPU mode uses the NVIDIA GeForce GTX 1070; the earlier SwiftShader probe and runs overlapping compilation remain separate diagnostic evidence. The Windows 10 reference VM is still unavailable. The current Windows host is diagnostic only.

The established baseline five-run medians to admitted live input are 12,746 ms on the phone and 15,952 ms on the emulator; both fail the unchanged startup target. Drag present-interval median/p95 is 16.54/16.68 ms on the phone and 16.69/21.38 ms on the emulator, passing the 33/50 ms target. Both complete five-minute normal-art inspection/locale/text/scroll workloads in one process with artwork below 16 MiB and bounded text caches. This does not substitute for deliberate denied-art pressure or the native 40-Board-plus-one-Full gallery. Whole-process memory samples and exact APK identities are retained in A5 evidence. A self-contained Windows reference ZIP and payload manifest are prepared by `Package-DesktopReference.ps1`; the VM run remains pending.

From `clients/`, the repeatable tools are:

```powershell
./tools/Build-AndroidClient.ps1 -Mode FullAot -Abi android-arm64
./tools/Build-AndroidClient.ps1 -Mode FullAot -Abi android-x64
./tools/Start-AndroidReferenceEmulator.ps1 -Gpu host
./tools/Measure-AndroidStartup.ps1 -Device <adb-device> -ApkPath artifacts/android-fullaot-android-arm64.apk -Tag phone-startup
./tools/Measure-AndroidFrames.ps1 -Device <adb-device> -ApkPath artifacts/android-fullaot-android-arm64.apk -Tag phone-drag
./tools/Measure-AndroidSurvival.ps1 -Device emulator-5554 -ApkPath artifacts/android-fullaot-android-x64.apk -Tag emulator-survival
```

Use observed Start/hand coordinates for each display. The current emulator needs `-StartY 620 -SourceX 640 -SourceY 1350 -ScrollHand` for the frame script. The ten-second path crosses the movement threshold before the hold delay; a shorter slow path had correctly triggered a hold and was rejected as a drag measurement. Frame evidence uses SurfaceFlinger actual-present intervals from the app's SurfaceView, with the first of five runs excluded as warm-up. The survival tool starts opt-in 10-second resource sampling once before idle, then reads logs without activity/lifecycle resets during its five-minute workload. It records native/process memory separately from the artwork/text ledgers.

Tools validate the installed APK identity and keep raw logs/captures under ignored `artifacts/`. Build metadata records source/fixture/art/font identities and preserves superseded APKs. New toolchain/SDK files remain local. [A4 scene evidence](scene-evidence.json) remains the historical A4 checkpoint; it does not certify later A5 binaries. The client CI matrix covers Desktop checks and Baseline/FullAot Android builds, with actual hosted execution reported separately.

From the repository root, run `dotnet run --project tools/ProfileClientStartup -c Release -- --output clients/artifacts/startup-host-profile.json` for a new-process host diagnostic. It separates catalog reading/validation, recording parsing, first/cached card identity, rules identity, replay setup, actions/final-state verification and a warmed production restore. Replay and both public previews must verify. Identity/recording stages deliberately warm the later replay, so their sum is not a cold-restore measurement. Whole-process allocation deltas are separate from retained memory and cache accounting. CI retains this report; Android startup, layout/input and Windows reference acceptance remain native measurements.

Clean client and general Windows/Ubuntu CI pass at `116f068`, recorded with run links in A5 evidence. The retained Windows loader now accepts safe set subfolders and rejects traversal/Win32 path escapes. A pre-existing shutdown test's dispatcher-order assertion was replaced by awaiting both shared failures; joined cleanup and closed-session assertions remain. Later revisions require their own CI runs.
