# Phase 2b bounded shutdown and timing follow-up

**Current status — 2026-11-25:** Phase 2b is Done following the User-authorized formal exit. Named-reference read, cold/fault and current process/service shutdown acceptance are complete. SES-10, SES-13 and LIF-9 temporary exceptions are retired through MC-13/MC-10; the adoption baseline has no active exception. Implementation commit `400ccf6513ae2e9735c100d3eccb19159e3b8513` passed Ubuntu/Windows CI including native client workflows. See the adoption review for exact-revision CI and scope. Earlier sections retain historical Started/pending milestones; they do not reopen the completed engineering exit.

## Implementation — 2026-11-24

Controller close invalidates the view and rejects commands, cancels installed and preparing sessions, then asynchronously joins session cleanup with a 250 ms wait budget. Repeated calls share the same completion, including reentrant requests during notification. A notification failure still runs the join. This wait budget is a production fallback policy; it does not promise a 250 ms total window close on arbitrary hardware.

Successful joins include raw operations, prepared-input disposal and determinizer disposal. The later process integration below adds an explicit owner that joins the match, disposes/joins artwork, runs the settings checkpoint, and releases diagnostics before the window closes. There is currently no persistent settings writer; preference persistence remains P6. The controller does not wait for obsolete UI command continuations that cannot mutate or publish after close.

A timeout is explicit (`SessionJoinResult.TimedOut`, trace warning and `client.shutdown_join_timeout` metric). It permits window close while the independent lifetime owner retains and observes unfinished work until actual disposal. No resource used by that work is forcibly disposed. A timeout never counts as cooperative-close acceptance. Disposal failures remain observed diagnostics, even when their reporting sink throws. Lifetime change notifications replace the old one-millisecond construction polling loop.

## Development reference measurements

Fixture: pocket-v2, Honey Gather / Mega Greninja ex, seed 4085175208534514763, default MCTS 200/8/40/1, first searched decision. Each sample starts a fresh process and proves that a read completes while search is active. These are not OS-cache-cold runs and three samples do not establish tail percentiles.

Named development reference: i5-6600K, Windows 10 build 19045, .NET 8.0.30, two logical processors, affinity 0x3, 96 DPI. Keep the existing 250 ms total-window-close gate. Add a 50 ms development-reference read gate: the P0 production read was about 1,020 ms; the migrated session observation was 0.0343 ms and all six current native reads are below 1 ms. This conservative gate detects engine-lock regressions without converting a functional watchdog into a performance target. Other machines remain report-only until their samples are reviewed.

| Run | Read during search (ms) | Window close (ms) | Resource cleanup after request (ms) | Process exit after request (ms) |
|---|---|---|---|---|
| Initial, three samples | 0.258–0.467 | 40.461–115.506 | 26.805–112.010 | 384.051–445.032 |
| Follow-up, three samples | 0.368–0.840 | 36.335–50.785 | 24.883–44.503 | 311.868–320.166 |

All six samples joined before window close, released the retired session, and reported no escaped or unexpected worker errors. Process-exit observations include the harness's diagnostic collection probe and 200 ms idle observation; they are not a production-process exit bound. Raw initial and timestamped follow-up JSON/logs are under `TestResults/phase2b/bounded-close/`; summaries are in `bounded-native.txt` and `bounded-native-final.txt` beside that directory. Prior failed or historical P0/P2a samples are preserved.

## Reference-machine runner and remaining acceptance

Local validation: all 196 focused portable checks pass, including lifetime, controller, concurrency/parity, contract/ownership and documentation checks. Release builds have zero warnings/errors; complete Windows workflows pass. Evidence is in `TestResults/phase2b/bounded-focused-final.txt`, `bounded-docs-recheck.txt`, `bounded-native-build-final.txt` and `bounded-windows-workflows.txt`. The first focused run's missing documentation-index link was corrected before the final passing run.

Build a self-contained test payload with the existing app-local runtime packager:

```powershell
./tools/Build-Phase0Package.ps1 -Purpose Phase2b -OutputRoot TestResults/phase2b-package
```

On the low-memory Windows 10 AMD A8-6410 / 4 GiB reference and the Windows 11 reference, extract the package and run `Run-BoundedClose.cmd`. Supply a distinct machine label at the prompt. The runner verifies the payload manifest, records machine/DPI information, uses the machine's native processor count/affinity, and archives all three samples and logs under `Results/`. No SDK or upload is required. Run on an otherwise idle desktop and record display changes or interruptions. A command-line checkout alternative is `dotnet run -c Release --project src/PocketEngine.Client.Tests -- --bounded-close-checks --native-cpu`.

Issued ZIP: `TestResults/phase2b-package/PocketEngine-Phase2b-Windows-x64-20261124-185723-97f63f.zip`, SHA256 `34DBC65695A2E73FCC1BD6FB3AC4C1CFD84DF565BBB6C0429A67704BFD0324A8`. The exact ZIP was extracted into `TestResults/phase2b-package-smoke/` and its bundled-runtime runner passed payload verification, inventory and all three native-CPU samples. Reads were 0.245–0.274 ms and windows closed in 33.089–44.570 ms with cleanup already joined. These native-CPU observations remain report-only; they are a different configuration from the two-CPU named gate. The archived smoke report is under the extracted package's `Results/20261124-185907-6dce54-development-native-BoundedClose.zip`. See `TestResults/phase2b/package-smoke.txt`.

Review the returned measurements against this fixture and the P0 low-memory 18.86-second End turn observation. Separately repeat the existing MCTS workflow diagnostic on that hardware to inspect thinking/input responsiveness; completing its longer watchdog does not establish a normal ten-second workflow pass. The normal watchdog and search defaults are unchanged.

Functional coverage includes held raw work with UI heartbeat, repeated close, stale publication suppression, single disposal, late construction, held asynchronous disposal, late faults, throwing reporters and actual MCTS cancellation. The physical-machine healthy fixture is accepted below. Broader manual responsiveness, cache-cold/fault timing acceptance, process/service-order acceptance and hosted CI remain open. LIF-9 and SES-13 exceptions retain the existing December 1 or earlier phase-exit deadline. Phase 2b remains Started.

## Returned reference evidence — reviewed 2026-11-24

Both root archives identify the issued package and manifest SHA256 `F2BBFE22132DAC0C04ED581D1EBB12F8C8E5DDD259675DC323A0FAF684709A2C`, matching the local manifest. Both use the bundled .NET 8.0.30 runtime and native CPU settings, complete inventory and bounded-close steps with exit code zero and no watchdog timeout, and contain three searched-decision samples. Aggregate data agrees with each individual child report. The console correctly treated these configurations as report-only until this engineering review.

| Machine and recorded configuration | Read during search (ms) | Window close (ms) | Cleanup (ms) | Process observation (ms) |
|---|---|---|---|---|
| Low-memory Win10: AMD A8-6410, build 19045, 4 logical processors / affinity 0xF, 3.44 GiB OS-visible RAM, 1366×768 at 96 DPI | 0.671–0.851 | 101.396–111.358 | 63.948–97.379 | 468.160–697.916 |
| Win11: i7-1265U, build 26200, 12 logical processors / affinity 0xFFF, 15.83 GiB OS-visible RAM, 2256×1504 at 144 DPI | 0.479–1.547 | 69.322–102.039 | 43.002–67.571 | 441.714–466.008 |

Accept the 50 ms read and 250 ms healthy window-close thresholds for this fixture on these two named configurations. All six samples are below those thresholds, join before window close and process exit, collect the retired session, and record zero observed/escaped worker errors. Together with the portable stable-snapshot/concurrency checks, this completes SES-10's scoped read acceptance; MC-13 records the evidence review and its exception is retired. It is a finite fixture acceptance, not a tail-percentile guarantee or a general process-exit bound. No change to production search settings or the normal ten-second workflow watchdog follows from these results. The P0 18.86-second End turn wait measures different work and is not replaced by this close/read fixture.

Raw evidence is preserved unchanged in `reference-BoundedClose-low-memory-win10.zip` (SHA256 `47DE4943088A90DE16E064E835966B7D25D06EE49A0C0E69481D1DFA4C310FC8`) and `reference-BoundedClose-win11-16gb.zip` (SHA256 `2077E395E832FFD4D289BF4EDD37036F5BB832FD4D41FA60B560C146AA528C44`). Extracted copies and machine-readable validation are under `TestResults/phase2b/reference-review/`, with exact run IDs and sample values in `summary.json`.

The raw run IDs use November 25 UTC; this review uses the user's November 24 local date. Run wall-clock spans also include work outside the timed process steps, such as payload verification and operator prompts; do not interpret the low-memory run's overall span as measured search or close execution. The reported latency samples use Stopwatch ticks. The Win11 registry edition string says Windows 10 Pro; retain that raw value and identify the configuration by build 26200, display version 25H2 and CPU, matching the known Win11 reference.

Both manual-note files remain unfilled. MC-10 does not receive completion credit from this narrower automated fixture: cache-cold/fault timing, broader thinking/input responsiveness and full process/service shutdown acceptance still require their own evidence. The controlled timeout, heartbeat and reporter-failure checks passed on each machine, but they do not supply per-case cold/fault timing distributions. LIF-9/SES-13 and Phase 2b remain open; hosted CI for the uncommitted implementation is not claimed.

## Cold/fault and full-process integration — 2026-11-24

Production `Program` now composes `ClientProcessLifetime` and passes its shared asynchronous close operation to `MatchForm`. Shutdown is ordered: invalidate/cancel/join match → stop accepting artwork requests and join accepted decodes → settings checkpoint → diagnostics disposal → window close. A startup/host-loop failure keeps pumping a temporary application context until bounded shutdown finishes, rather than synchronously waiting on a UI task. There is no persistent settings implementation in this phase; the matrix exercises ordering/failure with an in-memory callback and never writes a preferences file.

`LocalCardArtwork.DisposeAsync` waits for accepted requests to release their decoder/reservation ownership; synchronous disposal remains available and does not block the UI. Service cleanup uses one dedicated shutdown worker so it cannot queue behind the agent thread pool. Match join has its existing 250 ms wait budget; process services have a separate 250 ms wait budget. These wait budgets do not imply a 250 ms total window bound in every failure case.

`MatchShutdownStatus` exposes completion and failure counts without private exception data. Explicit `IShutdownDiagnostics` capability carries cleanup exceptions to the process-owned correlated diagnostic collector. Failure collection finishes before the lifetime signals completion. Shutdown records retain the original exception without duplicate critical-path exception formatting or modal notifications. Completed-but-faulted cleanup is distinguished from a clean shutdown. A throwing service, settings callback or reporter cannot skip subsequent stages. A timed-out match/service yields `Deferred`, retains a process-rooted cleanup owner, and earns no clean-shutdown credit. Real process exit can still interrupt a noncooperative fallback; the controlled timeout cases release their gates and verify eventual disposal without forcibly releasing resources in use.

### Matrix and timing scope

`--shutdown-acceptance` launches two fresh child processes for each of ten cases: no-match startup, close during construction, construction failure, match-disposal failure, process-service failure, settings failure, reporter failure, held process service, held match worker, and real MCTS cancellation. Each case checks resource order, single disposal/checkpoint, truthful `Complete`/`Faulted`/`Deferred` classification, correlated failure capture and zero artwork ownership endpoints. Monotonic stage timestamps identify delays. The default Windows suite also exercises artwork joining, ordered process close, repeated close and service/reporter faults without imposing machine-specific timing gates.

Fresh-process/JIT-cold means the application has not prewarmed its close path; OS file caches remain uncontrolled. The process-exit measurement includes the test host's final assertions and JSON write, but no deliberate GC/idle probes. It is a complete test-host exit observation through the production shutdown pipeline, not an OS-boot-cold claim or a measurement of production executable startup.

Provisional gates apply only to the existing named development reference: ordinary/fault-completed windows ≤250 ms and test-host process exit ≤1,000 ms; deliberately deferred windows ≤750 ms and eventual controlled-release process exit ≤1,500 ms. Other hardware is report-only until reviewed. The 60-second child and one-hour package watchdogs are functional safeguards, not performance targets. Every timing miss is retained and makes the named-reference matrix fail after collecting the remaining cases.

The initial matrix exposed a harness mistake requiring a stale UI command continuation to finish after loop exit; corrected it to await actual resource cleanup, which is independent of that continuation. Subsequent cold runs retained a 266.349 ms construction-close observation and a 253.774 ms preparation-failure miss. Stage tracing showed critical-path duplicate exception formatting and service scheduling delay; removed duplicate formatting and used the dedicated worker. No timing thresholds were relaxed. Earlier logs/child reports remain under `TestResults/phase2b/shutdown/`, `shutdown-matrix.txt`, `shutdown-matrix-final.txt` and `shutdown-matrix-profile.txt`.

The optimized 20-sample development run passes all functional and timing assertions: ordinary windows 82.493–179.163 ms, ordinary process exit 167.278–434.564 ms; deferred windows 297.275–338.339 ms, controlled-release process exit 518.917–600.360 ms. Every injected failure is captured once, all remaining teardown stages complete once, no error dialog appears, and artwork endpoints are zero. See `TestResults/phase2b/shutdown-matrix-optimized.txt` and its timestamped matrix directory.

For physical acceptance, the new Phase2b payload includes **Run-Shutdown.cmd**. Run it on both named reference machines and return each `Results/...zip`. The runner verifies payload/machine identity, preserves all 20 raw samples, and validates ownership/classification; other-machine timings still need engineering review. LIF-9/SES-13 and Phase 2b remain open until that review and required CI/exit checks; no unfilled manual template receives credit. The 45 adoption-baseline entries retain their existing deadlines.

Final local validation: all 60 focused portable controller/lifetime/concurrency/architecture/ownership/documentation checks pass (`TestResults/phase2b/shutdown-portable.txt`), as do complete Windows workflows including the new process-owner check (`shutdown-windows-workflows.txt`). Release builds have zero warnings/errors. The default suite verifies the raw-operation/disposal failure totals do not double-count when cleanup is harvested more than once. The matrix also verifies startup/host-loop cleanup's temporary message pump and continuation after a service/reporter fault.

Issued follow-up ZIP: `TestResults/phase2b-shutdown-package/PocketEngine-Phase2b-Windows-x64-20261125-051018-3e03de.zip`, SHA256 `6E3A75524B56E5FE53C75D8A2B70726675DB0ABB151D65FF88AA15DC1C241EA7`. The exact archive was extracted and its bundled-runtime `ShutdownAcceptance` runner passed payload verification, inventory and all 20 native-CPU cases. The smoke run is `20261125-051946-be13ee-development-native-ShutdownAcceptance` under `TestResults/phase2b-shutdown-package-smoke/`; console output is `TestResults/phase2b/shutdown-package-smoke.txt`. Native-CPU smoke timings are report-only, not a replacement for the two-CPU development gate or physical-reference acceptance. Raw filenames use UTC; review dates in this page use the user's local calendar.

## Returned shutdown matrix — reviewed 2026-11-25

Both returned archives match the issued package name and manifest SHA256 `B5EA476A4CF719777983A04B573DD70E12AE04B4360B0A62F7E71EADBF48C948`. Each records the bundled .NET 8.0.30 runtime, native CPU configuration, successful inventory/matrix steps and all ten scenarios with two samples each. Individual child reports match their aggregate records. The console's report-only disposition is superseded by this scoped engineering acceptance on the recorded configurations.

| Recorded machine | Maximum non-timeout window close (ms) | Maximum non-timeout test-process exit (ms) | Maximum deferred window close (ms) | Maximum controlled-release process exit (ms) |
|---|---|---|---|---|
| AMD A8-6410, Win10 build 19045, 4 logical processors / affinity 0xF, 96 DPI | 238.471 | 443.215 | 387.981 | 666.558 |
| i7-1265U, Win11 build 26200, 12 logical processors / affinity 0xFFF, 144 DPI | 224.676 | 406.439 | 380.383 | 636.799 |

All 40 samples meet the reviewed thresholds: non-timeout windows ≤250 ms and test-host exit ≤1,000 ms; deferred windows ≤750 ms and eventual controlled-release exit ≤1,500 ms. The low-memory preparation-failure sample has about 12 ms window headroom; preserve it as a regression fixture. Two samples per scenario do not establish tail percentiles or an all-loads guarantee.

Every case has zero escaped errors and zero final cache, outstanding-image, decoder, queue and request ownership endpoints. Match disposal precedes process services; service completion/failure precedes the settings checkpoint and diagnostics release. Non-timeout cleanup completes before window close. Intentional faults remain `Faulted` with exactly one captured failure; held workers/services remain `Deferred`, retain ownership at window close, and dispose exactly once after their controlled release. They do not count as clean shutdowns. Healthy cases, including actual MCTS cancellation, report `Complete` with zero failures.

Accept LIF-9 and SES-13 for the current process-service set and recorded fresh-process fixture, supported by the portable/native cancellation, UI-heartbeat, reentrant close and fault checks. MC-10 records the evidence review; its previous template is completed for this scope and both temporary exceptions are retired. This is engineering review of automated reference evidence, not a claim that the unrelated manual preference templates were performed. OS file caches remain uncontrolled; settings persistence remains P6; process figures are test-host exit observations through the production pipeline. Future services/settings must extend the same shutdown ordering and tests.

Raw archives remain unchanged in the root and are also retained as `original.zip` under their hash-qualified directories in `TestResults/phase2b/shutdown-reference-review/`. Validation checks package identity, machine/child consistency, all 40 classifications/timing thresholds, every ownership endpoint and the stage ordering; its machine-readable summary is `summary.json` in that directory.

| Machine | Run ID | Returned archive SHA256 |
|---|---|---|
| low-memory-win10 | `20261125-153519-cba0ab-reference-ShutdownAcceptance` | `5BA273DDA614DCF2E3AB72EA1C8F36B18B158DD126E2E603C04E3EDDA595C805` |
| win11-16gb | `20261125-152108-c03337-reference-ShutdownAcceptance` | `B2A9B56593D11D2209D314D3092E23A36F3B33EB9F1CF1C21E102B4403C69764` |

No production changes, benchmark reruns or hosted-CI claims result from this evidence review. The 45 adoption-baseline entries and their deadlines are unchanged; remediation and hosted CI/phase-exit review remain before Phase 2b can be marked Done.
