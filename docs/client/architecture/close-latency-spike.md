# Interim close-latency spike

Status: working opt-in prototype and initial measurements complete, 2026-11-17. Production retains wait-for-active-work close. This spike investigates the interim SES-13 policy; it does not complete SES-13/LIF-9 or enable detachment by default.

Owner: Codex (Phase 0 spike); engine + App/client for the P2b integration.

## Ownership and the UI boundary

`DetachedMatchSession` is an internal client-side prototype around the existing `IMatchSession`. It tracks the raw operation task, observes failures independently of a caller's UI continuation and rejects new operations once retired. `Retire()` transfers exclusive ownership to one background cleanup task and returns that same task on repeated calls. Cleanup joins all in-flight operations, then disposes the underlying session exactly once. The task owns the engine/determinizer indirectly through the session until then and clears its references afterwards. `DisposeAsync` still means join cleanup; the explicitly named `Retire` operation permits detaching.

Only the harness sets `MatchController.SessionTransformForSpike` and `DetachCloseForSpike`. For an installed wrapped match, close marks the controller Closing, removes its session and retires it without waiting for its UI command continuation. Existing Closing guards discard late presentation results. A separate controlled UI test keeps the message loop alive, retires during a held raw operation, starts an independent replacement session and then releases the old operation. The old command completes without publishing and disposal occurs once.

Cleanup must not await the controller's UI-bound command: after the main message loop ends that continuation may never resume. The wrapper instead observes/joins raw session tasks using `ConfigureAwait(false)` and a thread-pool cleanup path. Fault tests cover an operation failure, disposal failure and a throwing reporter; none escapes the cleanup task.

The retired engine may finish and commit its already-running action to its private old session. Its result is discarded by the old controller. This is detachment, not cancellation, rollback or bounded resource release.

## Measurement method

Run explicitly on Windows after a Release build:

```powershell
dotnet run --no-build -c Release --project src/PocketEngine.Client.Tests -- --close-latency-spike
```

The parent runs controlled ownership/UI checks and launches isolated child processes for three observations of each mode:

- **wait:** current production close waits for the active command and session disposal.
- **detach-drain:** close the window, keep the process alive, start/read/dispose an independent Human session while the retired MCTS operation drains, then join cleanup.
- **detach-exit:** close the window and return from Main without joining the background cleanup task.

Each child starts cold, with two CPUs (`DOTNET_PROCESSOR_COUNT=2`, affinity `0x3`), Pocket v2, Honey Gather / Mega Greninja, seed 4085175208534514763 and default MCTS (200 iterations, eight determinizations, rollout depth 40, one search thread, no time budget). Close is requested by a 5 ms UI timer after an actual MCTS iteration completes; each probe issues two immediate Close requests to exercise shared shutdown. This measures close during search, not close during preparation. Preparation and each individual iteration are separately observed through opt-in `OperationMetrics`; disabled observers retain the cheap path.

Window-close time runs from the close request to `FormClosed`. Process-exit time uses the same monotonic clock across child/parent and includes process teardown, report writing and parent observation delay. Cleanup time ends when raw operations and session disposal complete; the wait-mode value uses `FormClosed` as an upper bound after disposal. CPU/private bytes are endpoint observations; the post-window CPU interval also includes replacement setup, GC and harness work. After joined cleanup the harness probes collectibility with forced GC for up to three seconds, allowing the completing worker to unwind its final stack frame, then samples 200 ms of idle CPU. An immediate collection probe was unreliable; joined-task completion does not itself mean every worker stack frame has unwound. This is diagnostic GC, not a production policy or proof of native-byte release.

The test creates a real WinForms match window without an artwork service. It is not a full application startup/exit or an image-pressure benchmark. Cold-process JIT, UI dispatch and diagnostic overhead are included. Three samples are descriptive observations, not reliable tail percentiles or shutdown gates. Local JSON/logs are under `TestResults/close-latency-spike/`.

## Initial results

Windows 10 build 19045, .NET 8.0.30, Intel Core i5-6600K, two logical CPUs, affinity `0x3`, DPI 96 (100%). This is the same development reference as the [initial performance baseline](performance-baselines.md), which reported 23.95 GiB physical RAM; RAM was not recaptured in each child. Each row has three cold child-process observations; cells show **median / maximum milliseconds**. These include cold JIT/runtime effects and should not be compared directly with D16's warmed search samples.

| Policy | Window close | Process exit after request | Joined cleanup after request |
|---|---:|---:|---:|
| Current wait | 7509.7 / 8196.5 | 7866.1 / 8539.4 | ≤7509.7 / ≤8196.5 (window-close upper bound) |
| Detach, keep process alive and drain | 38.1 / 42.5 | 9099.2 / 10910.0 | 8705.3 / 10542.4 |
| Detach, return from Main | 21.3 / 21.9 | 247.4 / 248.8 | Not joined; incomplete at exit snapshot |

- All nine searches reached a real iteration before the close request. The six joined cases each completed all 200 iterations. The immediate-exit snapshots recorded only 1–3 completed iterations and unfinished cleanup; process termination may stop the remaining background work without executing managed disposal.
- Nine preparation observations: median **110.4 ms**, range **94.7–379.8 ms**. Across the 1,200 iterations in joined cases: median **35.2 ms**, p95 **80.2 ms**, maximum **260.6 ms**. These are descriptive timings on this host, not worst-case bounds.
- In the three detach/drain cases the process consumed **5.22–5.66 CPU seconds after window close**, including replacement setup/GC/harness work. Independent replacement sessions reached their human boundary and were disposed in **17.3–38.6 ms** while the retired operation was owned separately.
- Retired sessions were collectible in all six joined cases. Collection probes took **10.9–90.4 ms**, including GC and any unwind delay. No further MCTS iterations appeared after joined cleanup. Process CPU over the following 200 ms ranged **0–46.9 ms**; that sample is not a guarantee of zero runtime/background overhead.
- Detach/drain endpoint private memory was at most **30.00 MiB at request** and **28.09 MiB after joined cleanup, GC and idle sampling**. These are endpoint process figures, not exact native-byte accounting or a long-run leak/pressure test. Immediate-exit memory is explicitly not an after-cleanup measurement.
- Controlled ownership, repeated retirement, post-retirement rejection, operation/disposal/reporting faults and late UI completion/replacement checks passed. All nine measured games had **zero observed or escaped errors**. Raw per-process timing arrays and metadata are in `measurements.json` and the child JSON/logs under `TestResults/close-latency-spike/`.

## Interpretation and remaining work

Detaching can separate window responsiveness from search completion. When the process stays alive, the old search still consumes CPU and retains its resources until joined cleanup. If Main returns while thread-pool search is unfinished, process exit can precede managed cleanup: OS process teardown is not evidence that the cleanup path ran. The replacement/drain case is the evidence for observed disposal and collectible session ownership.

**Recommendation:** keep the interim implementation opt-in. Use D16's cancellable-agent/session migration for the final close policy. A fast window close alone is insufficient to claim graceful bounded shutdown, and a soft MCTS `TimeBudget` cannot supply that guarantee. If detachment is adopted for replacement, use an explicit retired-owner registry/join policy and bound the number/resources of retired sessions.

Production adoption would still need authoritative session/view-generation invalidation, a defined retirement-versus-process-exit policy, bounded replacement accumulation and full startup/load/candidate-preparation/artwork-service coverage. The spike is scoped to an installed match with a running search; it does not validate every close/replacement entry point. Real-machine MC-10 evidence, other hardware and worst-case preparation/iteration/fault coverage remain open. No manual template or final P2b requirement receives completion credit.

## Validation

Release solution and Windows-test builds passed with zero warnings/errors. All **82 focused portable regression checks passed**, including the new MCTS timing parity/throwing-observer test, D16/D18 cases, session/driver, telemetry, architecture, docs and coverage checks. The **full Windows workflow suite passed** with the opt-in hooks disabled, including Human/Heuristic/MCTS play, save, resume and replay. The explicit close-spike run passed its controlled ownership/UI checks and all nine child-process observations. This turn did not rerun the complete portable suite; local logs are under `TestResults/close-latency-spike/`.
