# 3. Session, Publication and Fault Contract

**Status:** Approved working baseline, 2026-11-17; implementation remains phased
**Owner:** Application team; engine team reviews fault and agent items
**Replaces:** Session lifecycle, State publication, Fault recovery (second draft)
**Related:** Offers (2), Interaction (4), Match files (7), Diagnostics (8)

## 1. Purpose

Define the session that owns one live match: identity, commands, reads, cancellation, how state reaches the UI, and what happens when something fails. These three topics were separate contracts; they are one because they share the same lock, the same IDs and the same failure cases.

## 2. Current behaviour this contract changes

Confirmed in `LocalGameSession` and `MatchController`:

- `AdvanceAsync` holds the command lock across the whole AI decision. `ReadSeatAsync`, `CaptureAsync` and `DisposeAsync` take the same lock.
- `DisposeAsync` signals cancellation only after it has acquired the lock, and `MctsAgent` cannot observe a token anyway. Closing during an MCTS decision therefore waits for the decision to finish.
- Decision counters restart at 1 for every session, but P2a's identity/token slice pairs them with a process-unique `SessionId` and viewer. Session submission and controller/view staleness compare token values; no identity is derived from a game ID, seed or displayed text.
- Any exception from a session operation marks the whole match faulted.
- P0 quick fixes replaced `RunAsync`'s silent busy/closing return with visible feedback. Busy feedback clears when its active command completes; rejected commands are not queued or submitted.
- `RulesEngine.ExportRecording()` refuses once the engine has faulted, so `CaptureAsync` cannot export a recording from a faulted match, and the engine's recorder is private.

The cause of the wide lock is real: `RulesEngine` throws if read from another thread while it changes, and the agent reads the engine inside its decision. The fix is the two-phase agent API in contract 2 (OFR-11), not a different lock primitive.

## 3. Identity

**SES-1 [next P2a]** Each session has an opaque `SessionId`, unique within the process and never reused.
**SES-2 [next P2a]** Each actionable decision has a `DecisionToken(SessionId, DecisionId, ViewerId)`, a value type. `DecisionId` increases within a session and changes whenever the actionable decision changes (new pending choice, turn transition, hand-off, replay seek). Consumers compare tokens by value.
**SES-3 [next P2a]** Every mutating command carries the token it was based on. The session rejects stale, foreign-session, wrong-viewer and consumed tokens without changing state. Reference equality is not used for staleness anywhere.

Identity/token implementation (2026-11-21): Presentation owns readonly value types `SessionId` and `DecisionToken`; App allocates monotonically increasing, nonzero process-local session identities with atomic allocation and no wraparound. Each live/restored session gets a new identity even when its game ID, seed and first decision number match an earlier match. `LocalDecision` and `DecisionPresentation` carry the full token; their numeric ID/viewer properties are derived compatibility accessors, not admission credentials. Tokens round-trip by value through JSON for tests/diagnostics, but are not persistence or security credentials.

`IMatchSession.SubmitDecisionAsync(DecisionToken, PlayerAction)` replaces its seat/request-number overload. The command lock compares the whole token before admission; an invalid response leaves the current token available, and an accepted submission consumes it before completion. Reads/repeated advance while already waiting preserve the token; a newly actionable decision increments the decision counter. App resolves current offers after validating a presented token, so copied display metadata is not trusted. Controller, decision editor and drag/drop staleness no longer use reference equality. Replay has no actionable decisions today; publication generations for seek/hand-off/disposal and the remaining P2a outcomes/lifecycle work are not implemented by this slice.

## 4. States

`Running` (engine progressing or an agent deciding), `WaitingForDecision`, `Completed`, `Faulted` (readable and capturable, not advanceable), `Closing`, `Disposed`.

**SES-4 [next P2a]** Operations after `Closing` or `Disposed` return a typed "closed" result; they do not throw because of disposal.

## 5. Commands and queries

Commands: submit an offered action by `ActionId` and token; submit a typed response by token; advance an agent-controlled decision; concede; replay step/seek (replay-specific API).
Queries: current viewer snapshot, offers and spec, events after a cursor, status, diagnostic capture.

**SES-5 [now]** Queries never advance the engine, run an agent, consume randomness or apply a command.
**SES-6 [next P3]** The engine-action submission API is removed. After the P2a token slice it is `IMatchSession.SubmitDecisionAsync(DecisionToken, PlayerAction)`; callers must instead submit `ActionId` or a typed response (closes T4).
**SES-7 [now]** Mutable engine collections are never exposed across the session boundary.

## 6. Concurrency and agents

**SES-8 [next P2b]** At most one mutating operation per session. The lock protects (a) taking a snapshot and preparing an agent, and (b) applying a command. It is not held while an agent thinks.
**SES-9 [next P2b]** Per decision, the session loop is: lock → snapshot, legal list, `Prepare` → unlock → `DecideAsync(prepared, token)` → lock → revalidate token and offer → `TryPerformAction` → unlock → publish.
**SES-10 [next P2b]** Reads during agent thinking return the last published state within a bounded time. The bound is set from Phase 0 measurement on named hardware, not from a number in this document.
**SES-11 [next P2b]** Fairness: queued mutations are not starved by a stream of reads, and required UI reads are not starved by a stream of mutations. Verified by test with a slow fake agent.
**SES-12 [next P2b]** Cancellation reasons are distinct: application shutdown, match replacement, user cancel (if supported), agent time budget, read cancellation. A cancellation before admission means the proposal is dropped. A cancellation after admission does **not** roll back anything; the engine admitted the action and may be paused at a choice.
**SES-13 [next P2b]** Closing marks the session `Closing`, signals cancellation, **then** waits for active work, within a measured bound. The UI never waits synchronously on the UI thread.

**Interim close policy (until E7 lands).** MCTS runs on thread-pool threads (`Parallel.For`) and accepts an optional `MctsOptions.TimeBudget`, and the engine instance belongs to the session alone. Closing MAY detach the in-flight decision: mark the session `Closing`, discard its result, observe/log exceptions and allow the window to close. Detached work retains ownership of its engine, determinizer and other required resources until completion, then releases them through an observed cleanup path; replacement must not dispose resources still in use. `TimeBudget` is a soft search budget, not a hard end-to-end shutdown bound: preparation occurs before timed searches and elapsed time is checked between iterations. Phase 0 measures preparation, individual iterations, window close, process exit, escaped exceptions, and CPU/memory release before adopting the policy. The same policy covers replacement, where the process remains alive. It does not make search cancellable. A Windows test and MC-10 verify the interim policy; they do not satisfy the final P2b cancellation-first release gate.

Phase 0 evidence for the interim close policy is in [the close-latency spike](../close-latency-spike.md): the opt-in wrapper preserves observed ownership/cleanup and suppresses late UI publication. Fast process exit can precede managed cleanup; keeping the process alive retains search CPU/resources until completion. Detachment remains disabled in production. The final cancellation-first gate and real-machine MC-10 acceptance are still open.

## 7. Atomicity

Replace "an action applies completely or not at all" with:

- **Admission atomicity:** a refused command changes nothing (the engine's `RefusalAudit` enforces this under `VerifyInvariants`).
- **Admitted command:** may progress deterministically and may pause at a pending choice; the engine's continuation state is preserved.
- **Failure after admission:** an `EngineFault`; no rollback is claimed (see §10).

## 8. Publication

The existing `SeatUpdate(View, Events, NextEventSequence, Decision)` is read under one lock, so snapshot and events already come from the same point. The event log is an in-memory append-only list with an integer sequence number. This draft therefore adopts the simplest of the three earlier models and drops delivery guarantees, retention and gap handling.

**SES-14 [next P2a]** A publication carries `SessionId`, a `Revision` (increments on every accepted command and every agent step that changes state), `ViewerId`, the presentation snapshot, `DecisionToken?` and the event cursor (the engine event sequence reached).
**SES-15 [now]** Snapshot and events in one publication come from the same moment (one critical section).
**SES-16 [next P2a]** The UI applies a publication only if its session is current, its viewer is current, its revision exceeds the last applied one, and its view generation is current. This check runs on the UI context immediately before applying.
**SES-17 [now]** The event cursor is the engine's sequence number; duplicates are dropped by sequence; a cursor outside `[0, Count]` is an error, not a silent reset.
**SES-18 [next P2a]** A projection failure never publishes a partial presentation; the last good presentation is shown only as stale with input disabled until a fresh projection succeeds.
**SES-19 [now]** Events explain; the snapshot is truth. The UI never rebuilds state from events.
**SES-20 [next P2a]** Match replacement, hot-seat hand-off, replay seek and form disposal each advance the view generation (SES-16) and invalidate pending asynchronous completions. The client has no view generation today; completions are guarded by per-request cancellation and disposed-control checks.

Do not move projection off the UI thread until a measurement shows it matters. Board refresh p95 is 8.4 ms in the recorded baseline; projection is not measured separately, so Phase 0 adds that measurement.

**[gated]** At-least-once delivery, event retention and gap/resync protocols apply only if a remote consumer is approved.

## 9. Typed results

**SES-21 [next P2a]** Session operations return typed outcomes: progressed, waiting for decision, completed, stale token, refused (incomplete or illegal, with code), cancelled, timed out, faulted, closed, infrastructure failure. A refusal is data, not an exception.

## 10. Faults

Engine behaviour that settles the earlier open question: if resolution fails after admission, the engine raises `EngineFault`, refuses further actions, refuses `Save`, and keeps `State` readable. Engine faults are therefore never retryable. It also refuses `ExportRecording()` (`RulesEngine.Recording.cs`), which is why SES-24 needs a journal or an engine diagnostic export (D18).

| Domain | Examples | Scope | Class |
|---|---|---|---|
| Expected refusal | stale token, incomplete response | Operation | none (not a fault) |
| Agent failure | exception, timeout, cancel | Operation | Retryable (state unchanged, bounded) |
| Projection | view builder throws | Viewer/publication | Retryable from fresh snapshot |
| Presentation / artwork | control or decode failure | Component | Degrade to placeholder |
| Persistence | save/load I/O, incompatibility | File operation | none for live session |
| Engine fault / invariant violation | `EngineFault`, `InvariantViolation` | Session | **ReadOnly** (inspect/capture) or Terminal |
| Infrastructure | content catalog gone, OOM | depends | classify per case |

**SES-22 [next P2a]** Operation failures are classified by this table, not by exception type alone and not by "any exception faults the match". The current catch-all in `RunSessionOperationAsync` is replaced.
**SES-23 [next P2a]** Each failure result states whether authoritative state may have changed, whether the token is still valid, and whether retry is safe.
**SES-24 [next P2a]** On an engine fault the session MUST export the successful action prefix plus the separately identified failing submission and outcome, so an engine-resolution fault can be reproduced. D18 accepts a **session-side journal first**: opening setup, seed, rules/deck/content identity, successful actions and decision tokens, plus the in-flight submission captured before calling the engine. A refused submission never enters the successful prefix; a failed submission is never represented as a successfully completed action. Classify whether admission/state change is known, or explicitly uncertain. The successful prefix MUST equal the engine recorder for healthy games (tested). The engine appends actions only after resolution and invariant checks succeed, and refuses normal recording export after faulting: merely exporting its existing recorder would lose the failing submission. The P0 spike must prove faithful capture across human and AI paths; use E8 only if it establishes a blocker. Either design preserves the failing submission separately, and diagnostic output remains distinct from a resumable match file.
**SES-25 [now]** Retries only when state is known unchanged; maximum attempts and cancellation are specified at each retry site. An ambiguous outcome (timeout after submission) is resolved by querying the session, never by resubmitting.
**SES-26 [next P2a]** Player-facing fault text is localized, says what to do next, and exposes no hidden state or stack trace. A display problem is never presented as a lost match.

## 11. Required tests

Stale, foreign, wrong-viewer and consumed tokens rejected without mutation. Concurrent submissions serialize and only one consumes a decision. Reads during a slow fake agent are bounded. No starvation either way. Cancellation before admission drops the proposal; during an admitted continuation does not roll back. Close signals before waiting and is bounded during MCTS. Dispose idempotent; post-dispose calls typed. Engine-fault session is readable, not advanceable, and exports its admitted-action journal. The journal equals the engine recording on healthy games. Reproducing the journal by replay reproduces the injected fault. Publication ordering and view-generation tests with controlled async completion. Projection failure publishes nothing partial. Queries do not consume randomness.

## 12. Open items

Default agent time budget and per-agent overrides. Whether user-visible "cancel search" exists. Exact shutdown bound (Phase 0). D18 journal-first feasibility and conservative admission/outcome classification are demonstrated in the [Phase 0 spike](../d18-fault-capture-spike.md); production token/outcome and export integration remain Phase 2a.
