# D16 cancellable-agent spike

Status: working prototype and initial measurements complete, 2026-11-17. This validates the accepted preparation/decision direction. Production session integration remains Phase 2b.

## Patch integration before the spike

The two user-supplied root patches were applied: `0006-Phase-1-step-4-search-telemetry-per-decision-stats-p.patch` and `wave1-items-tools.patch`. Documentation hunks were remapped to the reorganized engine/cards/simulation folders. The card patch's conflicting reference-data section was merged as 19 new entries, retaining current entries and metadata. Original patch files were preserved; adapted copies and initial focused-test output are under `TestResults/d16-spike/`. The initial 55 patch checks passed before the prototype was added.

## Prototype API and boundaries

`MctsAgent.Prepare(DecisionRequest, CancellationToken)` runs while the caller holds the live-engine gate. It copies the offered actions, draws determinized forks and initializes the trees. Setup and forced decisions use immediate prepared responses. The prepared handle stores forked engines, copied offers, options and context; it stores no live engine, sampler or view.

`await MctsAgent.DecideAsync(prepared, CancellationToken)` runs the prepared search on a worker. It returns an engine action/response proposal and never admits it. The host must reacquire its gate and validate the current session/viewer/decision token and issued offer before applying anything. The agent's owner/epoch check is not a substitute for authoritative session identity.

The handle is owned, single-use and disposable. Successful, cancelled and timed-out workers release their tree references before completion. Abandoning an unused handle also releases its references. Disposing a running handle throws; cancel and await the worker first. One decision worker per agent is allowed. The host serializes preparation and synchronous calls; it may not prepare on that agent while its worker runs.

Synchronous `IAgent`, `GameDriver` and `AsAsync` consumers retain their existing path and offered-action reference behavior. The live client has not been switched to the prototype; its current synchronous adapter still waits during MCTS.

## Cancellation and time budgets

- Check cancellation before/after each sampled fork, at each tree/rollout step, between iterations and before publishing a result. Cancellation does not get counted as a failed simulation.
- Cancelled/timed-out searches discard partial trees and publish no new `LastSearch` or observer record. The next search seed is not consumed by a cancelled search. Tests pin source-state/RNG equality and retry reproducibility.
- The prototype treats `MctsOptions.TimeBudget` as an end-to-end monotonic deadline, including preparation, waiting between phases and worker scheduling. Checks use the clock directly rather than depending on a thread-pool timer. Expiry throws `TimeoutException`; explicit cancellation throws `OperationCanceledException`; neither fabricates a fallback action.
- Existing synchronous time-budget slicing is preserved for compatibility. A deliberate production migration is needed to adopt the stricter policy.
- Individual engine calls/forks and caller-supplied observer callbacks are not preempted. A hard UI/process-close bound cannot be inferred from the sampled cancellation latencies. UI dispatch, slow callbacks and target-machine worst cases must be included in the Phase 2b release gate.

## Initial measurements

Explicit harness: `dotnet run -c Release --project src/PocketEngine.Tests -- --d16-spike`. Optional `DOTNET_PROCESSOR_COUNT=2` and `POCKET_PROFILE_TWO_CPU=1` reproduce this run's two-CPU configuration. Run in an otherwise idle profiling shell, and clear these variables afterwards. JSON and log output are local under `TestResults/d16-spike/`.

Machine: Windows 10 build 19045, .NET 8.0.30, Intel Core i5-6600K, two logical CPUs exposed to .NET, affinity `0x3`. The harness warms up first, then uses five seeded positions (1122–1126) for each thread setting. Normal searches use 200 iterations, eight determinizations and rollout depth 40. Cancellation uses a large iteration budget and is requested after at least one completed iteration. These are small descriptive samples, not timing gates or reliable tail percentiles.

| Metric (five samples per setting) | 1 search thread: median / maximum ms | 2 search threads: median / maximum ms |
|---|---:|---:|
| Prepare | 1.771 / 4.132 | 1.475 / 2.492 |
| Prepared worker decision | 1004.461 / 1418.942 | 628.251 / 730.690 |
| Legacy synchronous decision | 1034.135 / 2533.191 | 604.540 / 842.601 |
| Prototype-gate snapshot read during search | 0.029 / 0.539 | 0.022 / 0.026 |
| Cancel request through worker join and handle release | 0.254 / 1.714 | 0.370 / 0.679 |

All 10 normal samples preserved the legacy action and all non-timing telemetry. All 10 cancellation/read samples preserved the live save and retained zero prepared trees after joining. The simple gate/read harness demonstrates separation; it is not a production `IMatchSession` read/fairness implementation.

A separate measurement used the **actual current `LocalGameSession`** while MCTS was thinking: the read waited **1020.134 ms**, and close waited **1020.453 ms**. The prototype's 50 ms end-to-end budget expired after **50.645 ms**, during decision, with the live state unchanged. Each of these is one observation, not a bound. This confirms the current lock scope is a responsiveness problem and that the two-phase design can avoid it; it does not claim the live client is already fixed.

## Recommendation and remaining scope

Adopt the split. Keep `IAgent` for synchronous tools/tests and add an explicit two-phase live-host port, using this concrete MCTS handle as the reference implementation. Avoid disguising the split as an ordinary `AsAsync` wrapper: preparation needs a known live-engine critical section. Keep offers and setup/choice responses engine-owned and validated.

Phase 2b work after the P2a identity/fault foundations:

1. Harden the shared port and cheap-agent adapters, finalize cancellation/timeout result mapping and observer threading.
2. Move the live turn loop into the session: prepare under its gate, decide outside it, revalidate the authoritative token before admission. Keep pure reads bounded and test read/write fairness.
3. Make close/replacement cancellation-first, join before disposing resources and drop late proposals. Run the actual Windows close/replacement/fault matrix and measure UI/window/process exit on the reference machines.

Updated planning estimate for one experienced developer, excluding P2a and other roadmap work: **2–4 focused days** for engine/API hardening, **4–7** for the session loop/token/read migration and **3–5** for Windows integration/measurement/fault coverage: **9–16 engineer-days total**. These are effort ranges, not calendar commitments. The prototype resolves the main feasibility uncertainty; the remaining work is primarily session/lifecycle integration.

This spike does not complete OFR-11/OFR-12 or SES-8–SES-13. The detached interim-close policy, resource-release measurements on the actual window/process, D18 fault journaling and low-memory-machine runs remain separate work. The user will update the 4 GiB machine to Windows 10; Windows 8 compatibility is no longer a planned task.

## Verification

All **2,225 portable tests passed**, including the default 120-game randomized invariant sweep. The seven `mcts-prepared` checks cover one/multiple-thread parity, cancellation and reproducible retry, isolation from a live mutation, ownership/stale/single-use/disposal rules, queued deadlines, setup/forced decisions and real pending choices. The full Windows workflow suite passed, including Human/Heuristic/MCTS play, save, resume and replay. All 678 regenerated card files match `data/cards-desugared`; the mutation-tool self-test passed. Logs are under `TestResults/d16-spike/`.
