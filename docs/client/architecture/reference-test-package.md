# Phase 0 Windows reference-test package

> **Retired 2026-12-09.** This package bundled the WinForms client and its workflow suite, both retired. The builder (`tools/Build-Phase0Package.ps1`), validator and launchers were removed with them and remain in git history. This page is kept as a record of the Phase 0 runs.

Initial package prepared 2026-11-18; focused diagnostic follow-up prepared 2026-11-20. Owner: Codex (builder/runner); User operates the reference machines. Returned Windows 11/low-memory Windows 10 results are reviewed in the baseline report. Packages do not themselves complete Phase 0 or grant manual acceptance.

## Contents and use

The internal x64 Windows 10/11 ZIP contains published Release tests, a manual client, an app-local .NET 8 core/Windows Desktop runtime with notices, required JSON content and referenced artwork. No SDK/runtime installation, administrator access or network connection is required on a test machine. Editor media, the source checkout, Git metadata, SDK and unrelated installed runtimes are excluded. Existing artwork attribution and the internal-only D5 policy remain in force.

Extract the full ZIP to a writable folder. Run **Run-All.cmd** once per machine at its normal display setting, starting with the 4 GiB machine after its Windows 10 upgrade. Use the same ZIP for the Windows 10 and Windows 11 comparison machines. Use **Run-Profile.cmd** for additional available 100/125/150/200% scale settings. The included README (`tools/phase0-package/README.md`, now in git history) contained the complete steps, prioritization for the small display and manual reduced-motion check. The package does not change display or animation settings itself.

The runner uses Windows PowerShell 5.1. Its launchers allow their script for that process only; they do not change machine-wide execution policy. Target architecture is x64; a 32-bit Windows installation needs a separately prepared package.

## Focused follow-up — 2026-11-20

The fresh package adds **Run-Diagnostics.cmd** for GDI inspection and the exact four-turn MCTS workflow. Run it on Win11 with the usual second display connected, then disconnected; record each display scale in notes. On the low-memory machine, run at the normal scale with heavy background work idle. No need to repeat the broad DPI matrix or system-motion check for this follow-up. Return each small result ZIP, including failures.

The GDI report records owner/dialog DPI and bounds, three inspection batches per available display/offscreen location, counts before/after diagnostic-only collection and weak dialog ownership. Missing monitor configurations are not simulated or credited. The MCTS report uses unchanged default search settings and the existing profiling 60-second wait for the four-turn fixture; waits beyond the unchanged normal ten-second suite watchdog are flagged. Diagnostics completion is not a normal-suite pass or a no-leak verdict. Interactive scale entry also accepts a percent suffix or observed.

Validated follow-up ZIP: `TestResults/phase0-closeout/package/PocketEngine-Phase0-Windows-x64-20261120-151758-853373.zip`. SHA256: `49A8FC5AE286FB5CF7AB20242E6633A7549A454F22CE9E2180B795CE67FCE58A`. Its clean extraction passed All and the focused Diagnostics mode, with PowerShell 5.1 input/integrity/timeout checks. A disk-full inventory failure before the diagnostic retry is preserved in the [follow-up report](performance-baselines.md#local-verification-and-fresh-package). Do not overwrite or mix the original package's returned results with this new identity.

## Evidence and false-pass prevention

- File hashes verify the runtime, binaries, scripts and content before execution. The package manifest records runtime version, source commit, dirty-worktree status and a source-tree snapshot hash. A commit alone is not presented as the identity of an uncommitted build. The manifest hash is the package ID recorded in every result.
- Inventory captures edition/build, CPU model, available logical processors and affinity, physical/available RAM, runtime/process architecture, primary-display DPI and monitor bounds, without hostname or serial numbers. Development two-CPU environment overrides are removed from child processes; actual resources are reported.
- Every process has a configurable outer watchdog and captured exit code, stdout and stderr. Wrong scale, changed payload, timeout and nonzero exit are failures, not a completed benchmark.
- Profiles require a native zero exit code, a `Completed` marker, no observer failures and all three complete workflow ownership endpoints at zero. The JSON writer can still preserve an incomplete report on exception; JSON presence alone is never success.
- Each run writes its mode and outcome into `run.json` and creates a small results ZIP, including on failure. Info/Checks/Profile/Diagnostics modes remain distinguishable from All. Manual notes start as NOT PERFORMED; automatic success cannot complete LIF-7 or another manual template. Nothing is sent automatically.

The actual DPI must match an explicitly supplied expected scale and remain consistent between inventory and profile. Missing/unavailable scales and clipped layouts are recorded, not silently counted as passes. Results are reports, not new wall-clock performance gates.

## Rebuild and local verification

Local cleanup, 2026-11-21: duplicate extracted runtime/app/data payloads and their launchers were removed after manifest verification. Existing extraction directories retain manifests and captured results only; they are not runnable packages. All three original package ZIPs and their checksum sidecars remain unchanged. Extract a retained ZIP into a fresh folder for another run, or rebuild using the command below. Returned reference evidence and its original archives now live under ignored `TestResults/reference-evidence/`; see the baseline report for run identities and measurements.

From the checkout on Windows with the SDK and matching installed .NET 8 core/Desktop runtimes:

```powershell
.\tools\Build-Phase0Package.ps1
```

The builder creates a uniquely named ZIP and SHA-256 sidecar under `TestResults/phase0-package/`. It bundles only the selected .NET 8 runtime, not the build SDK. Keep one finished ZIP unchanged for cross-machine comparisons; rebuilding produces a new package identity.

Validate a fresh extraction under this checkout's `TestResults` directory, including a path with spaces:

```powershell
.\tools\Test-Phase0Package.ps1 -PackageRoot 'TestResults\your extraction\PocketEngine-Phase0-Windows-x64-...' -Full
```

The verification helper runs the real runner through Windows PowerShell 5.1. It verifies bundled-runtime inventory, removal of an injected one-CPU override, rejection of a wrong expected scale and a deliberately modified README, timeout handling, preserved result archives and a full native-test/profile run. The temporary README mutation is restored byte-for-byte. This validates packaging on the development host; it is not evidence for the user's other machines or DPI settings.

## Initial package validation — 2026-11-18

The built ZIP contains 1,321 payload files (about 199 MiB expanded; about 106 MiB compressed) with .NET 8.0.30 core/Desktop runtimes. A clean ZIP extraction into a path containing spaces passed the real PowerShell 5.1 All run: inventory, normal Windows workflows and the complete profile all returned exit code zero. The profile reported Completed with zero observer failures and zero released-ownership endpoints. The small result archive was about 19 KB.

Inventory proved app-local x64 runtime use and recorded all four available logical processors/affinity `F` after an injected one-CPU development override was removed. Separate wrong-scale, README-integrity and forced-timeout runs each returned failure, preserved the expected cause and produced a result ZIP. The original README was restored after the deliberate modification. An initial PowerShell 5.1 parsing incompatibility was caught in the first extraction and corrected before this validated build.

Local build/verification logs and results are under `TestResults/phase0-package*` and the extracted verification folder. This unrestricted development-machine run is package verification, not a second hardware tier or evidence for additional display scales. Manual motion checks remain not performed.
