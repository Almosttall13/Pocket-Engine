# Review Status: First-Draft Findings Against the Code

Current disposition, 2026-11-26: this page preserves the original source-audit findings. T1–T5 are closed; T6 cancellation/explicit-empty initialization repairs are verified and closed by final formal re-review; see the current [interaction closure/transition table](contracts/04-interaction.md) and [change log](CHANGES.md). Cancellation repair is verified, but explicit-empty lifecycle repair is also verified; formal P3 engineering exit is complete locally; hosted CI remains unavailable/deferred.

**P2a publication follow-up (2026-11-21):** session revisions and view scopes now guard live/replay publications and asynchronous completions. Replacement, hand-off/reveal, replay restart and disposal invalidate the previous generation; stale reads cannot rewind state/history/cursors. Scoped art rejects late results and releases their ownership. Typed outcomes/faults, atomic projection failure, production journal and final replacement/close integration remain P2a work. The older static findings below remain historical.

**P1b/P2a follow-up (2026-11-21):** P1b's Presentation assembly and typed/message boundary passed Ubuntu/Windows CI #66; P1b is Done. P2a's session identity/token slice replaces R5's reference-based admission/staleness with full session/decision/viewer values. Numeric decision counters may restart, but live/restored session identities do not. Copied equal-token decisions preserve drafts; old-session values are refused. Publication generations, typed faults/journal and lifecycle work remain unfinished P2a slices. The static tables below remain historical findings, not current verification evidence.

**P1a follow-up (2026-11-21):** the controller and its owned decision/refusal/history/busy/lifecycle state have moved to App; intents were already in App. Serialized host-context dispatch and a portable scripted controller test are implemented. Six Client files now use engine namespaces. The historical findings below describe the earlier slice; complete view-local draft/selection extraction remains P3, and actual Linux execution remains a P1a exit check. P0's later artwork/motion/hardware closeout is recorded in the roadmap and baseline report.

**P0 quick-fix follow-up (2026-11-17):** R4 now shows busy/closing feedback; R9 uses a guarded tracked close operation; R11 reads the client-area animation preference and supports explicit overrides and system changes. Focused Windows quick-fix and existing lifecycle checks pass. The tables below remain the historical static review. Real-machine Animation effects off/on acceptance is still pending for LIF-7. The broader Windows suite currently stops at the supplied-artwork check for missing `C1:C1-008` WebP art, outside these changes.

**Method:** reading the Windows client slice. Nothing was built or run (the client is Windows-only and per-card art is omitted from the slice). "Confirmed" means the code in the slice shows the behaviour. "Not verified" means I did not read the relevant code. Re-check anything that matters before acting on it.

## R-items (second-draft Phase 0 table)

| ID | Finding | Status | Evidence |
|---|---|---|---|
| R1 | Command lock held for the full AI decision; reads queue | **Confirmed** | `LocalGameSession.AdvanceAsync`, `ReadSeatAsync`, `CaptureAsync` all take `_commands` |
| R2 | Close cancels only after taking the lock; agents cannot be cancelled | **Confirmed** | `DisposeAsync` waits on `_commands` before `_closing.Cancel()`; `IAgent` is synchronous and `MctsAgent` has no token |
| R3 | Faulted match cannot be saved, no bundle | **Confirmed, partly by design** | `CanSave => !Faulted`; the engine refuses `Save()` when faulted, and also refuses `ExportRecording()` (`RulesEngine.Recording.cs`) while its recorder is private. `CaptureAsync` calls `ExportRecording()`. A session-side journal or an engine diagnostic export is needed (SES-24, D18) |
| R4 | Input while busy silently discarded | **Confirmed** | `MatchController.RunAsync` returns when `Busy` or `Closing` |
| R5 | Reference-equality staleness; request IDs restart per session | **Confirmed** | `_requestId` starts at 0 per session; `ReferenceEquals` in `SubmitIntentAsync`/`SubmitAsync` |
| R6 | Interaction state spread across form/panels | **Confirmed** | `MatchForm` fields `_selectedCard`, `_benchSource`, `_energyRequest`, `_focusedDecision` |
| R7 | Projection on the UI thread | **Partly** | `PublishView` runs on the awaiting context; cost not measured separately (board refresh p95 8.4 ms in the recorded baseline) |
| R8 | Profile buckets too coarse | **Confirmed** | Buckets such as "host advance through UI continuation" and "view projection" |
| R9 | `async void` close handler may leak exceptions | **Confirmed** | `MatchForm.OnClosing`: no catch around `CloseAsync` |
| R10 | Fire-and-forget artwork loads | **Not verified** | Callers of `LoadAsync` not read |
| R11 | Wrong reduce-motion signal | **Confirmed** | `SystemInformation.IsMenuAnimationEnabled` |
| R12 | No announcement channel | **Confirmed** | No UI Automation notification calls found; accessible names are static English strings |
| R13 | Mixed DPI approach | **Partly** | `PerMonitorV2` in the project, `AutoScaleMode.Dpi`, hand-scaling with `DeviceDpi`; no DPI-change handler found |
| R14 | Hard-coded current/previous rulesets | **Confirmed** | `Program.cs` loads v3 and v2; `MatchController.RulesFor` |
| R15 | Tests locate controls by `Name` | **Confirmed** | Many `Name = "…"` controls and lookups in `PocketEngine.Client.Tests` |
| R16 | Tests hard-code choice-kind count | **Partly** | Tests iterate `Enum.GetValues<ChoiceKind>()`; the user guide states "seven" in prose |

## T-items (transitional action-ownership exceptions)

| ID | Status | Evidence |
|---|---|---|
| T1 `AttachToolIntent` builds a `PlayTrainerAction` | **Confirmed** | `MatchController.SubmitIntentAsync` |
| T2 Projector computes `ToolTargets` | **Confirmed** | `BattlefieldProjector.Action` |
| T3 Intent identifies offer by position | **Confirmed** | `SelectActionIntent(int Index)`, `Request.Legal[selection.Index]` |
| T4 Session accepts a client-held `PlayerAction` | **Confirmed** | `IMatchSession.SubmitDecisionAsync(…, PlayerAction)` |
| T5 *(new)* `ChoiceEditor` decides submittability | **Confirmed** | bounds checks and `Multisets.NormalizeAllocation` in `ChoiceEditor` |
| T6 *(new)* `MatchForm` holds selection/targeting state | **Confirmed** | same fields as R6 |

## G-items (image provider)

| ID | Status | Evidence |
|---|---|---|
| G1 Budget counted cache only | **Accounting repaired; total enforcement pending** | Owned handles and in-flight pixel reservations are counted; the implemented cap still covers cache only. See [image-memory accounting](image-memory-accounting.md); D6/IMG-11–IMG-12 remain open |
| G2 Fixed pixel sizes | **Not verified** | callers pass `Size bounds`; DPI use not checked |
| G3 Fire-and-forget exceptions | **Not verified** | |
| G4 Failed loads retried | **Confirmed** | no negative cache; missing art goes to a placeholder |
| G5 Linear cache scan | **Confirmed** | `LinkedList` scan in `Load` |
| G6 No total-memory assertion | **Not verified** in tests; the provider has no total accounting |

## New findings

| Finding | Evidence |
|---|---|
| `MatchController`, intents and interaction state live in the WinForms project, so interaction logic is untestable off Windows | `src/PocketEngine.Client/MatchController.cs` (`internal`) |
| Presentation types expose engine types and English strings | `BattlefieldPresentation.cs`: `ChoiceKind`, `GameStatus`, `DistributeCardinality`, `ChoiceResponse` |
| Seven client files use engine namespaces | `ChoiceEditor`, `DecisionPanel`, `MatchController`, `MatchForm`, `MatchRenderer`, `Program`, `ReplayForm` |
| `.pocketmatch` resume is replay from the opening, not `SaveGame` | `LocalMatchFile` embeds `RecordedGame`; `LocalGameSession.Restore` uses `GameReplay` |
| No file-size limit; search options only lower-bounded | `LocalMatchFile.ReadAsync`; `MctsOptions.Validate` |
| Any session exception marks the match faulted | `MatchController.RunSessionOperationAsync` |
| Docs list rulesets v1/v2; client runs v3 | Root `README.md`, `docs/README.md`, `Program.cs` |
| Hosted-CI timing gates conflict with baselines taken on a two-CPU Windows 10 box | `ci.yml` and roadmap baseline table |

## Verification pass (revision 2)

A second reading of the slice, to check the claims this package relies on. Static only; nothing was built or run.

**Confirmed in code**

| Claim | Evidence |
|---|---|
| `RulesEngine` rejects reads from another thread while it changes | Thread-ownership checks in `RulesEngine.cs` and `RulesEngine.Fork.cs` |
| `IAgent` is synchronous; `AsAsync` wraps it inline | `IAgent.cs`, `SyncAgentAdapter` |
| MCTS runs on thread-pool threads, with an optional time budget | `Parallel.For` in `MctsAgent.cs`; `MctsOptions.TimeBudget` |
| Search options are validated only at lower bounds | `MctsOptions.Validate` (`Threads`, `Iterations`, `Determinizations` at least 1; `TimeBudget` positive) |
| A faulted engine refuses fork and recording export | `RulesEngine.Fork.cs`, `RulesEngine.Recording.cs` |
| Rendering resets selection, bench source and inspector on every publication | `MatchForm.Render()` |
| A refused choice draft is kept today, with tests | `DecisionPanel.ShowRefusal`; "preserves a refused choice draft and submits the corrected answer" in `MatchWindowChecks` |
| There is no "view generation" concept in the client or App code | No matches for "generation" |
| Reduce-motion reads the menu-animation flag | `MatchForm.cs`, `SystemInformation.IsMenuAnimationEnabled` |

**Corrections this produced:** INT-8, SES-20, LIF-8 and PRS-4 were tagged `[now]` and are not true today (now `[next Pn]`); IMG-5, IMG-14 and APP-10 had their view-generation or session-identity clauses separated from what is true today; INT-7 would have changed tested behaviour; SES-24 was a "verify" that is really a design item; LIF-7 named a WPF API.

**Still not verified:** `RefusalAudit` under `VerifyInvariants`; `GenerateLegalActions` filtering through admission and retreat expansion; `GameDriver` decide-before-mutate order; `ChoiceEditor` and `Multisets` duplication (T5); the absence of a file-size check beyond `ReadAllTextAsync`; the event log being in-memory and append-only; fire-and-forget artwork loads (R10, G3); DPI use at artwork call sites (G2). Re-check these before acting on them.
