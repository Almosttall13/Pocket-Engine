# Phase 0 performance baselines

## Reference follow-up disposition and P0 exit — 2026-11-21

Codex reviewed the unmodified reports under `TestResults/reference-evidence/Results-followup-win11-16gb/Results/` and `TestResults/reference-evidence/Results-followup-low-mem/Results/` (relocated unchanged from the root during the 2026-11-21 cleanup). All four unique runs report the issued follow-up package ID `9C66FF833ADC55E76EBFFDD2952E18C5553E2F2ED04C845B09A798657E81821D`, successful native exit codes, completed reports, zero diagnostic observer failures and zero tracked ownership/request/decode endpoints. The former root `Results/20261120-215919-bea086-reference-All` was a duplicate and was removed during cleanup after full file-by-file hash comparison: run, inventory, profile and Windows stdout hashes match the corresponding Win11 folder; it is counted once. Evidence-file SHA256 values and validation summary are retained in `TestResults/reference-followup-review/summary.json`. Raw folders and unfilled manual templates are preserved.

| Run ID (UTC prefix) | Recorded environment | MCTS End turn wait | Peak individual agent decision |
|---|---|---|---|
| 20261121-143111-b14687-reference-Diagnostics | Win11 i7-1265U; one 2256×1504 display, observed 144 DPI/150% | 7,503.80 ms | 1,877.87 ms |
| 20261121-143329-5b2194-reference-Diagnostics | Same Win11 host; two displays, observed 144/96 DPI (150%/100%) | 8,387.72 ms | 2,385.36 ms |
| 20261121-144039-869403-reference-Diagnostics | Low-memory Win10 AMD A8-6410; 1366×768, 96 DPI/100% | **18,864.21 ms** | **6,850.75 ms** |
| 20261120-215919-bea086-reference-All | Win11 host with both displays, primary 150% | Normal ten-second Windows suite passed; full profile also completed | See full stage report |

The three diagnostics use the same four-turn fixture, content hash `59B2CAA6BE1E252B1C1860F2C6DC5E4C1CF708C4D48228AEAA8F1477439496C0`, seed, decks and default MCTS settings. Each has ten agent samples, insufficient for p95/p99; absent percentiles are not zero. The low-memory diagnostic records a ten-second exceedance explicitly and returns to a human decision on turn 3, then completes save/resume/replay and cleanup. This reproduces an overlong wait at the earlier failure's End turn transition: fixed-work search and the controller's multiple-decision advance can exceed the functional suite's watchdog on the low-end reference. It is an observed responsiveness limitation, not a newly demonstrated deadlock or engine fault. A successful report under the existing 60-second profiling wait does **not** turn that reference into a normal-suite timing pass; both original failed All attempts remain failures.

**MCTS disposition:** P0's investigation is complete. Codex carries the exact fixture and 18.86-second low-end wait into **P2b** agent/lock-scope integration, with bounded reads, cancellation and thinking/input responsiveness verified on this reference. Distinguish functional-test watchdog policy from named-hardware performance acceptance during that work; do not silently relax the current ten-second suite wait or claim an improved AI budget. Search defaults, normal watchdog and production code remain unchanged. This is measurement for the already approved P2b scope, not acceptance of an 18.86-second player-facing target.

### GDI disposition

The dual-display Win11 diagnostic reproduces the resource increase specifically with an offscreen owner at **144 DPI** and enlarged dialog at **96 DPI**. After warm-up the GDI count is 48; successive batches of ten dialogs produce **122 → 52**, **120 → 50**, **120 → 50** before/after diagnostic collection. All dialog weak references are dead after collection. With the owner on the primary display (144/144 DPI), collected endpoints are **59/57/57**; on the secondary (96/96 DPI), they are **120/118/118**, falling to **49** after that parent closes. The single-display Win11 run is stable at **42/42/40** offscreen and **47/47/45** on screen. Low-memory Win10 is likewise stable at **42/40/40** and **61/61/61** after collection. Across the three diagnostics, all **210 measured dialog instances** are collectible and tracked image ownership drains to zero.

The extra dual-display All run independently repeats the original **55 → 131** inspector increase without forced collection, then drops from 126 to 56 during subsequent Human play. Its full profile has five zero ownership endpoints, zero observer failures, peak sampled private memory **57.69 MiB**, peak GDI **142**, and the same **38.80 MiB** accounted artwork peak. The normal Windows suite and full profile both passed.

**GDI disposition:** close the P0 investigation as reproducible, collection-sensitive native-resource growth under the measured mixed-DPI conditions, with no persistent closed-dialog retention demonstrated in these batches. Counts plateau after collection; this is not an allocation-type attribution, an unlimited-run no-leak guarantee or proof of cleanup without collection. Codex retains mixed-DPI repeated inspection, natural cleanup and process/native-memory pressure coverage in **P4**. No production `GC.Collect`, global font disposal or speculative artwork ownership change is introduced. Native GDI/runtime resources remain outside D6's accounted-pixel target, which stays provisionally **64 MiB**.

### Exit review

P0's quick fixes, docs repair/bootstrap, stage/ownership instrumentation, defined Tier A/Tier B measurements, D16/D18/interim-close spikes, approved or explicitly deferred decisions, confirmed ownership and one-time adoption baseline are complete. The two remaining investigations now have evidence and assigned follow-up phases; no P0 implementation exception remains. **P0 is Done on 2026-11-21**; P1a and later phases remain Not started. This is engineering exit, not public-release acceptance, full accessibility acceptance or completion of the production P2b/P4 contracts.

The current source/config snapshot SHA256 is `929A2878367D4390F61F4D028CF88898091D29753907D36F2EA600B519B7F0B8`, exactly matching the tested package manifest. Reuse the 2026-11-20 zero-warning Release builds, **2,241 passing portable tests**, local Windows All/profile and validated package checks; the additional returned Win11 All passes on the same payload. Only evidence/docs change in this review. The focused documentation/architecture/coverage checks passed **22/22 after recording Done**, including the check rejecting remaining P0 implementation exceptions: 131 requirements, zero uncovered active requirements. The **45 adoption exceptions** keep their **2026-12-01 or earlier P2b deadline**; no manual template, later-phase requirement or missing third-machine run receives completion credit.

## Follow-up investigation — 2026-11-20

Codex added opt-in `--gdi-inspection-checks` and `--mcts-workflow-report` diagnostics, exposed by **Run-Diagnostics.cmd** in the fresh [reference package](reference-test-package.md). No production artwork lifecycle, search defaults or normal ten-second workflow watchdog changed.

The initial local GDI run on Windows 10 build 19045/.NET 8.0.30, one 1920×1080 display at 96 DPI, opened a warm-up and three batches of ten enlarged windows at each of two locations. With the profile's offscreen owner, batch endpoints were 42/42/40 GDI objects; with the owner on screen they were 61/61/59 before collection and 61/59/59 after collection. All 60 measured dialogs were collectible, no enlarged windows remained open between inspections, and tracked image ownership drained to zero. This does not reproduce the original Win11 growth or prove a different topology clean. GDI counts can include framework/native caches outside the artwork ledger; collection is diagnostic evidence, never a production fix.

User clarified that the Win11 machine often has a second monitor connected, but does not recall its connection/scaling during those tests. The original inventory establishes two displays in the first run versus one in later profiles; mixed scaling remains a hypothesis. The follow-up records owner/dialog DPI and bounds for offscreen and each available screen, resource counts before/after collection, and weak dialog ownership. Win11 connected/disconnected runs are requested before closing this finding; unavailable configurations receive no credit.

The returned low-memory successful full profile contains 48 `agent.decision` samples during MCTS play: p50 **4,002.56 ms**, p95 **5,743.67 ms**, max **5,964.34 ms**. Its 55 `client.command` samples have p95 **30,610.27 ms**, max **41,107.11 ms**. Controller code advances through multiple AI decisions before returning to a human boundary. These reports explain why a command wait can exceed a single agent decision, but the normal test shortens its rules to four turns, so these full-profile figures alone do not establish the exact cause of its earlier failures.

The new MCTS diagnostic therefore retains the **same four-turn fixture, seed, decks and default 200 iterations/8 determinizations/depth 40/single search thread** as the normal workflow, using the existing profiling 60-second wait solely to collect evidence. It records each fixture wait, state and whether ten seconds was exceeded, alongside stage timings and cleanup endpoints. Completion is explicitly a diagnostic report, not a normal-suite timing pass. Production cancellation/bounded work remains P2b; no longer watchdog was silently applied to normal checks.

Codex owns investigation and final disposition; User operates the reference runs. Both findings are reviewed **before P0 is Done**. The 45 adoption exceptions retain their existing deadlines; no baseline is regenerated or extended by this work.

### Local verification and fresh package

Release solution and Windows-test builds passed without warnings/errors; the complete portable suite passed **2,241/2,241**. A fresh extraction into a path containing spaces passed the normal Windows suite (38.97 s) and complete profile (91.33 s), with `Completed=true`, zero observer failures, 38.80 MiB accounted peak and unchanged content hash. Full All run: `20261120-152037-162e8f-verification-all-All`.

The packaged diagnostic run `20261120-152628-bb8d6e-verification-diagnostics-Diagnostics` completed both reports. Offscreen inspection endpoints were **42/42/42** GDI objects before and after collection; on-screen endpoints were **61/61/59**, with zero surviving dialog weak references after collection and zero tracked image ownership after disposal. Both owner/dialog DPIs were 96; only one display was available. The exact four-turn MCTS fixture's longest recorded wait was **4,480.40 ms**, accepting EndTurnAction and returning to turn 3. Individual agent decisions peaked at **1,257.32 ms** (ten samples); no recorded fixture wait exceeded ten seconds, and final ownership/observer counters were zero. Its DPI context remains the normal suite's DpiUnaware context, deliberately distinct from the PerMonitorV2 artwork diagnostic. Neither original reference-machine finding was reproduced locally; both remain open for targeted reference evidence.

PowerShell 5.1 package verification passed percent/observed interactive input, invalid-input rejection, wrong-scale rejection, payload-integrity failure, forced process timeout, result archives and diagnostic scope/report checks. The first diagnostic attempt `20261120-152254-174929-verification-diagnostics-Diagnostics` failed during inventory because the development disk filled while writing `machine.json`; its logs/archive remain. Only this task's redundant generated staging copy was removed, retaining the verified ZIP, manifest, clean extraction and all results. The later successful diagnostic run is separate evidence, not a relabeling of that failure.

Fresh artifact: `PocketEngine-Phase0-Windows-x64-20261120-151758-853373.zip` under `TestResults/phase0-closeout/package/`; ZIP SHA256 `49A8FC5AE286FB5CF7AB20242E6633A7549A454F22CE9E2180B795CE67FCE58A`, package/manifest ID `9C66FF833ADC55E76EBFFDD2952E18C5553E2F2ED04C845B09A798657E81821D`. Runtime remains .NET 8.0.30; the original issued package/results remain separate. Local logs and verification summaries are under `TestResults/phase0-closeout/`.

## Returned reference results — reviewed 2026-11-19

User supplied `win11-16gb.zip` (SHA256 `C3AF668C7D9CB8F2136A04D4AB1E91138323DEE58F450A8B7A7F398525D31E40`) and `low-memory-win10.zip` (SHA256 `DD59439D3EE4A3F823F9237E6ECDB6FEA0124532EA1E6103E870C618EEB582B7`). Codex reviewed the outer `Results/` inventory, run status, logs and schema 2 profiles; nested result ZIPs are duplicate evidence. Every successful run reports package ID `EF7C33DFAC28651C43DBF614FFDF81F0093162551C1BF6826ACB7429DB958454`, matching the issued package manifest. These results supersede the hardware-pending statements in the historical configuration/reproduction sections below. The third, 16 GiB Windows 10 comparison remains untested and is optional for this initial baseline.

| Machine | Recorded configuration | Successful coverage |
|---|---|---|
| Windows 11 comparison | Intel i7-1265U, 12 logical processors, 15.83 GiB OS-reported RAM, build 26200, primary 2256×1504 | All at 150%; Profile at 100/125/150/175/200% |
| Low-memory Tier B | AMD A8-6410, 4 logical processors, 3.44 GiB OS-reported RAM (4 GiB class), Windows 10 build 19045, primary 1366×768 | All at 100%; Profile at 100/125/150% |

The recorded configurations take precedence over the original estimates. The initial Win11 All run reports two screens; its later profiles and the low-memory runs report one. No 175/200% low-memory result or monitor-transition test is claimed. Windows 11's OS description reports kernel version 10.0.26200; the machine label comes from User.

| Successful run ID (UTC timestamp prefix) | Scale | Peak sampled private MiB | Peak GDI | Profile seconds |
|---|---|---|---|---|
| 20261118-163743-ccb998-reference-All (Win11) | 150% | 60.17 | 142 | 202.8 |
| 20261119-020217-dd4194-reference-Profile (Win11) | 100% | 64.89 | 74 | 147.4 |
| 20261119-020618-93b306-reference-Profile (Win11) | 125% | 71.47 | 75 | 133.8 |
| 20261119-021007-f1ce19-reference-Profile (Win11) | 150% | 68.74 | 74 | 130.8 |
| 20261119-021304-9cfbd0-reference-Profile (Win11) | 175% | 68.28 | 74 | 133.6 |
| 20261119-021732-fb51b8-reference-Profile (Win11) | 200% | 65.93 | 73 | 125.8 |
| 20261119-203308-6e0449-reference-All (low memory) | 100% | 49.54 | 74 | 272.2 |
| 20261119-205508-b2cb9d-reference-Profile (low memory) | 100% | 50.07 | 74 | 292.5 |
| 20261119-210236-e4f3be-reference-Profile (low memory) | 125% | 50.95 | 75 | 275.4 |
| 20261119-211611-27dd14-reference-Profile (low memory) | 150% | 49.16 | 74 | 269.3 |

All ten successful profiles have `Completed=true`, zero observer failures, a **38.80 MiB simultaneous accounted-pixel/reservation peak**, and five post-disposal endpoints with zero total/outstanding/in-flight bytes and active requests. Content hash is `59B2CAA6BE1E252B1C1860F2C6DC5E4C1CF708C4D48228AEAA8F1477439496C0`; artwork-manifest hash is `870AF913DBA8201A2717B113688EEED011120540A989E9BF7E4D936B10BE5EBB`. Profile duration includes the complete scripted workload, not a single input latency. Sampled private memory is not whole-system RAM usage or an exact native allocation bound. Current fixed artwork request sizes explain the identical pixel peak across scale settings; these runs do not validate future device-pixel buckets.

### Failed attempts and follow-up

- Win11 `20261118-163446-494894-reference-All` and `20261118-163705-8c1207-reference-All` failed at scale input conversion (`150%` and `observed`). Neither reached workflow/profile execution. The issued runner expects a numeric scale such as `150`; accepting clearer input is a runner usability follow-up.
- Low-memory `20261119-063410-509f19-reference-All` and `20261119-172657-8ff360-reference-All` failed the existing Windows workflow watchdog: **Timed out waiting for MCTS AI to accept EndTurnAction**, turn 2/player 2. These are two real failed attempts, not outer package timeouts. The later All passed, but does not erase intermittent timing failures. Investigate slow-machine MCTS responsiveness/watchdog suitability during final P0 review and carry production cancellation/bounded-work implementation into P2b. Do not silently increase the watchdog to manufacture a pass.
- The first Win11 profile's ten further enlarged inspectors increased GDI handles **55 → 131**, despite zero image-ledger endpoints. Later Win11 runs were stable **42 → 42**, **42 → 42**, **42 → 42**, **41 → 41**, **40 → 40**; all low-memory runs were stable. The initial two-screen result needs targeted reproduction before declaring the GDI-growth check clean. Screen count is context, not an established cause; zero tracked image bytes alone does not disprove a native-resource leak.

Initial hardware evidence supports **retaining D6's provisional 64 MiB target**, including its 16 MiB cache. No budget revision is proposed from these workloads. Atomic enforcement, pressure behavior and future DPI buckets remain P4 work. Hardware measurements are now recorded for LIF-14; final P0 verification/disposition remains open, including the two findings above.

### Reduced-motion manual evidence (LIF-7)

On 2026-11-19 User reported performing the package's manual test on both machines: the in-app settings changed, with no perceived change in app behavior. This credits actual system-preference propagation on those machines. The returned `manual-notes.md` templates remain unfilled and are preserved as such; this chat report supplies the scoped manual evidence, not fabricated completed templates.

Successful All runs on both machines also execute the automated native-default/notification/override/reset checks and responsive-presentation cue checks. Together these cover the P0 preference integration. They do not complete broad high-contrast/accessibility acceptance (MC-5), or establish a user-perceived animation difference.

The present motion effect is a brief text/colored cue and status icon, cleared after about 1.2 seconds; there is no moving-card animation. `MatchForm` enables it only when reduced motion is off and that form is active. Switching Windows settings while the match is inactive therefore provides little visual comparison. To observe the effect, refocus the match and trigger a turn/gameplay cue with motion enabled, then repeat with reduced motion enabled. The preference changing without an obvious behavioral difference is consistent with this implementation.

## Configurations defined before profiling

| Configuration | Definition | Status |
|---|---|---|
| Tier A development reference | Existing Windows 10 build 19045 development host, restricted to two logical CPUs for the historical test configuration. CPU, installed RAM, affinity, .NET version, observed control DPI and logical display bounds are captured before the sampler starts | Initial stage-level run complete; results below |
| Low-memory reference / Tier B hardware goal | User's four-core/four-thread machine, 4 GiB RAM, 1366×768; Windows 10 upgrade planned by the user; actual build and DPI to be recorded | Measured after upgrade to Windows 10 build 19045; see returned results above. No Windows 8 port is planned |
| Windows 10 comparison machine | User's four-core/eight-thread machine, 16 GiB RAM, 1920×1080; actual OS build, CPU model and DPI to be recorded | Available to user; not measured from this checkout |
| Windows 11 comparison machine | Originally estimated at four cores/eight threads, 16 GiB RAM, 1920×1080; actual i7-1265U/build 26200/2256×1504 recorded above | Returned results reviewed 2026-11-19 |

Do not label an unrestricted run of the same machine as a second hardware tier. Current measurements are reports; no new timing gates or numeric D6 image budget are established by this work.

The user explicitly prioritizes running on low-end devices; 4 GiB RAM and 1366×768 are therefore the important reference constraints, rather than assuming a 16 GiB system is the minimum. On 2026-11-17 the user chose to upgrade the Windows 8 machine to Windows 10 for testing. No Windows 8 compatibility work or framework downgrade is planned. The returned inventory now verifies Windows 10 build 19045 and the observed DPI settings on that machine.

## Reproducing a local Tier A run

For other computers, use the [Windows reference-test package](reference-test-package.md): it includes a runtime, validates identical payloads, records actual hardware/DPI and creates small per-run result ZIPs. Its All run is the recommended first run per machine; Profile supports additional display-scale runs. Package verification on this development host does not count as another hardware tier.

Run from the repository root on Windows after building the client tests in Release:

```powershell
$env:POCKET_PROFILE_TIER = 'Tier A development reference'
$env:POCKET_PROFILE_TWO_CPU = '1'
$env:DOTNET_PROCESSOR_COUNT = '2'
$env:POCKET_PROFILE_OUTPUT = 'TestResults/phase0-instrumentation/tier-a.json'
try {
    dotnet run --no-build -c Release --project src/PocketEngine.Client.Tests -- --battlefield-profile
} finally {
    Remove-Item Env:POCKET_PROFILE_TIER, Env:POCKET_PROFILE_TWO_CPU, Env:DOTNET_PROCESSOR_COUNT, Env:POCKET_PROFILE_OUTPUT
}
```

Set these variables only in the profiling shell; clear them afterwards. The profile changes only its own process affinity and restores it when finished. JSON output is explicit and local; the production app does not enable timing collection or write a profile by default.

For the user's Windows 10/11 comparison machines, use the same checkout/data and Release build, choose a distinct `POCKET_PROFILE_TIER` and output filename, and leave `POCKET_PROFILE_TWO_CPU` and `DOTNET_PROCESSOR_COUNT` unset so actual available processors are reported. Record actual scaling rather than assuming 125%. The profile captures the machine details automatically; copy its JSON/log back for comparison. Returned low-memory Windows 10 and Windows 11 results are recorded above; the separate 16 GiB Windows 10 comparison remains unmeasured.

The profile covers empty/warm decoded artwork caches, cache eviction, a crowded hand, repeated inspection, an explicit offscreen paint workload, and complete Human, Heuristic and MCTS workflows with save/resume/replay. Profiles use the existing `pocket-v2` fixture, Human seed 1122 and AI seed 4085175208534514763; they do not describe a v3-only acceptance run. MCTS uses its current fixed iteration defaults, not a time budget. Metadata includes the ruleset and artwork-manifest hashes.

## Measurement interpretation

- Timed stages: session command-lock wait, snapshot read, event projection, AI decision, engine apply, presentation projection, history projection, command-to-update, UI layout/render and card painting, artwork queue/lookup/decode, shutdown; the UI probe samples dispatch and message-loop gaps.
- Stage samples are grouped by scenario. First 8192 values per series are retained; count and maximum include all observations. Percentiles use nearest rank: p50 always, p95 with at least 20 retained samples, p99 with at least 100. Missing percentiles are null, not zero.
- Timers include ordinary scheduling/runtime effects; parent timings also include child diagnostic-observer overhead. `client.command` starts at the controller boundary, not at OS input arrival. Offscreen painting is a synthetic workload, not a physical display presentation-latency measurement.
- The initial schema 1 report includes sampled process private bytes, cache bytes and estimated 32-bit source-plus-destination pixel payload per decode. It did not count outstanding caller images. The [schema 2 accounting follow-up](image-memory-accounting.md) adds owned-handle release tracking and simultaneous cache/caller/in-flight peaks, using a conservative eight-byte source-pixel reservation. Native codec overhead and exact physical image memory remain outside the ledger; the initial figures below remain historical, not aggregate-budget evidence.
- Disabled timing scopes neither allocate nor read the clock. Enabled scopes capture their observer at entry; an in-flight scope may finish after collection is switched off. Observer failures are counted and do not escape into game execution. Portable tests pin recording parity for disabled, enabled and throwing observers.

## Initial Tier A result — 2026-11-17 local time

Captured 2026-11-18 02:46 UTC on the existing Intel Core i5-6600K host, Windows 10 build 19045, .NET 8.0.30, 23.95 GiB reported physical RAM. Only two logical CPUs were available to the profile (`DOTNET_PROCESSOR_COUNT=2`, process affinity `0x3`). Observed DPI was 96 (100%), logical display 1920×1080, PerMonitorV2. This is the development reference, not a substitute for the user's separate low-memory machine.

Raw local reports: `TestResults/phase0-instrumentation/tier-a.json` and `tier-a.log`. The JSON contains content hashes, sample counts and p50/p95/p99 where supported by the retained sample count. All three complete play/save/resume/replay workflows finished; diagnostic observer failures: zero.

| Scenario | Sampled peak private MiB | Live-play UI timer gap max (ms) | UI dispatch p95 (ms) | Projection p95 (ms) | Render/layout p95 (ms) |
|---|---:|---:|---:|---:|---:|
| Human | 42.91 | 207.01 | 69.35 | 0.582 | 46.31 |
| Heuristic | 45.01 | 236.36 | 53.98 | 0.141 | 34.97 |
| MCTS | 52.32 | 161.31 | 26.12 | 0.151 | 34.87 |

- Overall peak private memory: **52.80 MiB**, during Human replay. This includes the runtime, game data, native graphics and observer storage; it is not an image-only number or a guarantee under 4 GiB memory pressure.
- Full artwork workload: 60 manifest entries; decoded cache after eviction **15.34 MiB / 17 entries**, within the existing 16 MiB cache cap. Eight cold-cache loads: median 6.2 ms; eight warm-cache loads: median 1.5 ms. These small groups are descriptive samples, not reliable tail-latency estimates.
- Ten repeated enlarged inspectors: GDI **42 → 42**. Process-wide peak GDI was 74. Scenario opening/closing counts are not interchangeable with repeated-cycle leak tests.
- MCTS decision time: 48 samples, median **871.40 ms**, p95 **1232.36 ms**, maximum **1264.07 ms**. This includes current MCTS preparation and search; it does not separately time `Prepare`, which remains part of the agent spike.
- MCTS controller-command p95: **6927.90 ms**. A command may advance multiple AI decisions before the next human boundary, so this is not one engine action's latency. MCTS live engine-apply p95 was **0.207 ms**.
- The explicit 100-pass offscreen paint loop creates a **957 ms synthetic message-loop gap** by deliberately occupying the UI thread. It is reported separately from live-play responsiveness and is not evidence of a normal one-second paint stall.

Interpretation: presentation projection is small relative to current layout/render and MCTS thinking. This run does not justify moving projection off the UI thread. Queue samples are mostly uncontended; they do not establish bounded reads during an active agent. Shutdown observations are ordinary boundary/cleanup samples, not close-during-MCTS evidence. Engine-apply timing currently covers live driver actions; replay reconstruction is not decomposed into engine stages.

Caller-owned image accounting is implemented in the [accounting follow-up](image-memory-accounting.md); Tier B/other-machine and supported-DPI runs remain open. The [close-during-MCTS/detach spike](close-latency-spike.md) separately reports preparation/iteration timings, window close, process exit and observed cleanup; production cancellation and bounded close remain P2b. D6's provisional shared 64 MiB target and degradation policy were accepted on 2026-11-18; hardware validation and P4 enforcement remain incomplete.
