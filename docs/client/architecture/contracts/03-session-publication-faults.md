# 3. Session, Publication and Fault Contract

**Status:** Approved working baseline, 2026-11-17; implementation remains phased
**Owner:** Application team; engine team reviews fault and agent items
**Replaces:** Session lifecycle, State publication, Fault recovery (second draft)
**Related:** Offers (2), Interaction (4), Match files (7), Diagnostics (8)

## 1. Purpose

Define the session that owns one live match: identity, commands, reads, cancellation, how state reaches the UI, and what happens when something fails. These three topics were separate contracts; they are one because they share the same lock, the same IDs and the same failure cases.

## 2. Current behaviour this contract changes

Confirmed in `LocalGameSession` and `MatchController`:

- P2b now uses a serialized mutation queue plus a separate engine gate. The session owns live setup/action/choice decisions; preparation and admission run on a worker under the engine gate, while agent thinking runs outside it. Reads and captures use only the engine gate. `GameDriver` remains unchanged for tools, tests and simulation.
- `DisposeAsync` now signals cancellation before waiting and joins the decision owner before disposing determinizer/prepared resources. Replacement and shutdown reasons are distinct. The controller still uses interim retirement; its bounded cancel/join UI/process policy and named-hardware acceptance remain unfinished P2b work.
- Decision counters restart at 1 for every session, but P2a's identity/token slice pairs them with a process-unique `SessionId` and viewer. Session submission and controller/view staleness compare token values; no identity is derived from a game ID, seed or displayed text.
- Typed operation/domain outcomes now distinguish expected refusal, agent failure, display failure, persistence and read-only session faults; the old blanket-fault behavior is replaced.
- P0 quick fixes replaced `RunAsync`'s silent busy/closing return with visible feedback. Busy feedback clears when its active command completes; rejected commands are not queued or submitted.
- `RulesEngine.ExportRecording()` refuses once the engine has faulted, so `CaptureAsync` cannot export a recording from a faulted match, and the engine's recorder is private.

The engine still forbids reads while it changes. The new two-phase path addresses that constraint by preparing detached input under the gate, then searching without reading the live engine. Continuous read/mutation tests exercise both directions of fairness; their functional watchdogs are not hardware performance gates.

## 3. Identity

**SES-1 [next P2a]** Each session has an opaque `SessionId`, unique within the process and never reused.
**SES-2 [next P2a]** Each actionable decision has a `DecisionToken(SessionId, DecisionId, ViewerId)`, a value type. `DecisionId` increases within a session and changes whenever the actionable decision changes (new pending choice, turn transition, hand-off, replay seek). Consumers compare tokens by value.
**SES-3 [next P2a]** Every mutating command carries the token it was based on. The session rejects stale, foreign-session, wrong-viewer and consumed tokens without changing state. Reference equality is not used for staleness anywhere.

Identity/token implementation (2026-11-21): Presentation owns readonly value types `SessionId` and `DecisionToken`; App allocates monotonically increasing, nonzero process-local session identities with atomic allocation and no wraparound. Each live/restored session gets a new identity even when its game ID, seed and first decision number match an earlier match. `LocalDecision` and `DecisionPresentation` carry the full token; their numeric ID/viewer properties are derived compatibility accessors, not admission credentials. Tokens round-trip by value through JSON for tests/diagnostics, but are not persistence or security credentials.

`IMatchSession.SubmitResultAsync(DecisionToken, PlayerAction)` replaces its seat/request-number overload. The command lock compares the whole token before admission; an invalid response leaves the current token available, and an accepted submission consumes it before completion. Reads/repeated advance while already waiting preserve the token; a newly actionable decision increments the decision counter. App resolves current offers after validating a presented token, so copied display metadata is not trusted. Controller, decision editor and drag/drop staleness no longer use reference equality. Replay has no actionable decisions today; publication generations for seek/hand-off/disposal and the remaining P2a outcomes/lifecycle work are not implemented by this slice.

## 4. States

`Running` (engine progressing or an agent deciding), `WaitingForDecision`, `Completed`, `Faulted` (readable and capturable, not advanceable), `Closing`, `Disposed`.

**SES-4 [next P2a]** Operations after `Closing` or `Disposed` return a typed "closed" result; they do not throw because of disposal.

## 5. Commands and queries

Commands: submit an offered action by `ActionId` and token; submit a typed response by token; advance an agent-controlled decision; concede; replay step/seek (replay-specific API).
Queries: current viewer snapshot, offers and spec, events after a cursor, status, diagnostic capture.

**Concede (implemented).** `IMatchSession.ConcedeResultAsync(viewer)` is the one command without a decision token: a player may give up on either turn and whatever is pending, so it is not an offer. It runs on the mutation queue like every move, so it waits for a move already being made (an AI's decision included) and is applied between moves, never inside one; the decision the seat held becomes stale. It is refused for an AI seat or an unknown one (`session.concede.seat`) and once the match is over (`session.concede.refused`); success is `Completed`. It is journaled and recorded like any other action, and a match file holding one verifies and restores finished. The controller exposes `CanConcede` (a match is running and a person's seat is on screen, not a hot-seat hand-off) and `ConcedeAsync()`, which is not busy-gated: pressed during the opponent's turn, the running advance reaches the finished match itself. Engine rule: `docs/overview/game-rules.md`; tests: `ConcedeTests`, `ConcedeSessionTests`, `ControllerHostTests`.

**SES-5 [now]** Queries never advance the engine, run an agent, consume randomness or apply a command.
**SES-6 [next P3]** The public engine-action submission API is removed. Player callers use `SubmitOfferResultAsync(token, ActionId)` or `SubmitResponseResultAsync(token, MatchIntent)`; `ValidateResponseResultAsync` is a pure query. App converts typed responses and resolves retained offers under the engine gate. Full-token mismatch returns StaleToken, including for validation queries. The internal `ILegacyActionSubmission` seam supports existing tests/spikes only; reflection checks reject public raw-action submissions on session/controller types (closes T4).
**SES-7 [now]** Mutable engine collections are never exposed across the session boundary.

## 6. Concurrency and agents

**SES-8 [next P2b]** At most one mutating operation per session. The lock protects (a) taking a snapshot and preparing an agent, and (b) applying a command. It is not held while an agent thinks.
**SES-9 [next P2b]** Per decision, the session loop is: lock → snapshot, legal list, `Prepare` → unlock → `DecideAsync(prepared, token)` → lock → revalidate token and offer → `TryPerformAction` → unlock → publish.
**SES-10 [next P2b]** Reads during agent thinking return the last published state within a bounded time. The bound is set from Phase 0 measurement on named hardware, not from a number in this document.
**SES-11 [next P2b]** Fairness: queued mutations are not starved by a stream of reads, and required UI reads are not starved by a stream of mutations. Verified by test with a slow fake agent.
**SES-12 [next P2b]** Cancellation reasons are distinct: application shutdown, match replacement, user cancel (if supported), agent time budget, read cancellation. A cancellation before admission means the proposal is dropped. A cancellation after admission does **not** roll back anything; the engine admitted the action and may be paused at a choice.
**SES-13 [next P2b]** Closing marks the session `Closing`, signals cancellation, **then** waits for active work, within a measured bound. The UI never waits synchronously on the UI thread.

**Interim close policy (until E7 lands).** MCTS runs on thread-pool threads (`Parallel.For`) and accepts an optional `MctsOptions.TimeBudget`, and the engine instance belongs to the session alone. Closing MAY detach the in-flight decision: mark the session `Closing`, discard its result, observe/log exceptions and allow the window to close. Detached work retains ownership of its engine, determinizer and other required resources until completion, then releases them through an observed cleanup path; replacement must not dispose resources still in use. `TimeBudget` is a soft search budget, not a hard end-to-end shutdown bound: preparation occurs before timed searches and elapsed time is checked between iterations. Phase 0 measures preparation, individual iterations, window close, process exit, escaped exceptions, and CPU/memory release before adopting the policy. The same policy covers replacement, where the process remains alive. It does not make search cancellable. A Windows test and MC-10 verify the interim policy; they do not satisfy the final P2b cancellation-first release gate.

Phase 0 evidence for the interim close policy is in [the close-latency spike](../close-latency-spike.md): the opt-in wrapper preserves observed ownership/cleanup and suppresses late UI publication. Fast process exit can precede managed cleanup; keeping the process alive retains search CPU/resources until completion. P2a now uses the observed owner in production, with at most two owned/preparing sessions per controller and no further replacement while retired cleanup is pending. Window close retires installed and preparing sessions without joining UI continuations; late construction is also retired independently. Background cleanup joins raw work before disposing its resources. Process exit may interrupt managed cleanup; it is never reported as a successful drain. The final cancellation-first gate and real-machine MC-10 acceptance are still open.

Production-loop implementation (2026-11-23): `RunMutationAsync` reserves the serialized command queue before dispatching onto a worker, so preparation/admission do not run on a caller UI thread. `AdvanceCoreAsync` prepares a viewer-scoped request and owned input under the engine gate, releases it for `DecideAsync`, then reacquires it and checks session/decision/viewer identity, revision, issued offer and engine admission. Optional trainer/attack/ability choice data is checked by engine admission. Human submission uses the same mutation owner and journal boundary directly. Revisions distinguish a thinking snapshot from the subsequent admitted state, including failures. Pure reads/captures do not wait for thinking and never advance agents or RNG.

`ITwoPhaseAgent` and `IPreparedAgentDecision` are the shared engine port. Native MCTS uses its detached-fork payload; cheap adapters copy snapshots/offers and reject foreign, stale, reused or disposed handles. The session joins the worker before releasing its payload even for a noncooperative late result, and never applies a proposal after close. Heuristic, default MCTS and prior/choice MCTS recordings match the synchronous driver, including engine RNG. `OperationOutcome.Cancellation` distinguishes application shutdown, match replacement, agent budget expiry, caller read cancellation and independent agent cancellation. A cancelled read does not cancel search. No user-facing cancel-search command is introduced.

The default player-query surface keeps its original read overload and adds a cancellation-token overload. Local sessions cancel their gate wait; the owner wrapper forwards that token and tracks the operation. Compatibility wrappers may cancel only their caller wait through the default interface method. A closed production session reports Closed; an otherwise cancelled read reports Cancelled/ReadCancellation without mutation. Time budgets use the prepared MCTS deadline starting at Prepare, including preparation and worker scheduling; synchronous tools retain the existing budget semantics.

Controller bounded join is implemented as of 2026-11-24, with a 250 ms asynchronous wait policy and explicit timeout ownership. MC-13 records SES-10 read acceptance. MC-10's 2026-11-25 physical-reference review accepts the fresh-process cold/fault and current shutdown/service-order fixture for LIF-9/SES-13; both temporary exceptions are retired. See [bounded shutdown evidence](../phase2b-bounded-shutdown.md) for recorded configurations, timing bounds and deferred-case scope. Functional watchdogs do not replace measured performance acceptance; phase-exit/CI review remains separate.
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
**SES-20 [next P2a]** Match replacement, hot-seat hand-off, replay seek and form disposal each advance the view generation (SES-16) and invalidate pending asynchronous completions. Per-request cancellation/disposed-control checks remain additional guards, not substitutes for a matching view scope.

Publication/generation implementation (2026-11-21): `SeatUpdate` reads `SessionId`, session `Revision`, viewer snapshot, decision and event cursor under the existing session lock. Revision starts at one and advances for each new driver step and admitted human submission under that lock, including submissions that fault during completion. Repeated advance while waiting, reads, captures and refusals do not advance it. Rendering does not allocate session revisions; a boundary publication may skip intermediate revisions. The public `BattlefieldPresentation` carries session/revision/viewer/generation, its optional decision token and event cursor. History records the revision of the publication where an event first appears, and refuses reuse across different session identities even when game/viewer names match.

App's owner-thread `ViewPublicationGate` captures `ViewScope(SessionId, ViewerId, Generation)`. Live and replay forms check it immediately before rendering: session/viewer/generation must match trusted host configuration and revision must exceed the last applied value. Reset the scope only from host lifecycle changes, never from an arriving frame. Replacement, hand-off/reveal, replay restart (the current seek operation) and disposal advance generations. Repeated scopes keep the revision watermark; a new scope can display the same session revision for a different viewer. Gate disposal rejects further completions. Thread-affinity checks are enforced in App and the UI adapters.

Controller reads/advances/submissions capture a scope before awaiting, reject obsolete completions before changing current state/history/cursors, and reject older/duplicate reads within the same scope. Replacement preparations also carry an attempt counter so an older candidate cannot install after a newer one; failed/obsolete candidates are disposed. Preparing a candidate preserves the existing match on failure. Accepted commands publish at the next fresh boundary; hot-seat transitions clear private presentation immediately. Views bind tile/preview/status/full-card loads to their captured scope and dispose stale owned images, including providers that ignore cancellation and same-key art across replacement. Replay/save success callbacks also check their originating scope. Typed outcomes and atomic projection recovery are described in §§9–10 below. The production journal and interim replacement/close policy are described below; final cancellation-first shutdown remains P2b.

Do not move projection off the UI thread until a measurement shows it matters. Board refresh p95 is 8.4 ms in the recorded baseline; projection is not measured separately, so Phase 0 adds that measurement.

**[gated]** At-least-once delivery, event retention and gap/resync protocols apply only if a remote consumer is approved.

**Two tables, one match (implemented 2026-12-29, Milestone 11 N1).** `SharedMatch` owns a session with two human seats and gives each table an `ISharedSeat`, an `IMatchSession` that speaks for one player. It runs inside one program; no network code is involved.

- **Opening:** both people are asked at the same time and may answer in either order (`LocalGameSession.PeoplePlaceTogether`, off for every other match). A placement leaves the other player's decision and draft as they were.
- **Updates:** each accepted move becomes one redacted update for each seat, kept until that table takes it. `AdvanceResultAsync` steps to the next update and never moves the game. The one exception to one update per move: a table that sends its own placement before it has shown the other's gets both in one update. A concede keeps the moves a table has not shown yet as their own updates, and the result follows them.
- **Waiting:** `MatchController.JoinAsync` never shows the hand-off screen. While the other player decides, `AwaitingOpponent` is true and the controller is not busy. `ISharedSeat.Arrived` starts the next step, so a concede also shows while this player is deciding.
- **Limits of a seat:** it refuses the other player's reads, answers and concede, and any capture, because a recording holds both hands. The match id does not contain the seed, and the controller's `Seed` is 0.
- **Failures:** a move that fails after admission stops both tables, and so does a check of an answer that itself fails (a wrong or late answer is only refused). No move is made after that. A seat that leaves is closed; the other keeps waiting, and the match ends with its last seat. What leaving means for the players is Milestone 11 N4.

Tests: `SharedMatchTests`.

**The same match over a connection (implemented 2026-12-29, Milestone 11 N2).** `SeatHost` plays one seat of a `SharedMatch` for the guest at the other end of a connection, and `RemoteSeat` is that seat in the guest's program: an `ISharedSeat` like the one it stands for. Both keep a seat's updates in the same `SeatFeed`.

- **Messages:** a 4-byte length, then JSON. The host sends a welcome, each update as it comes, and one reply to each request. The guest sends a draft to check, an answer or a concede. The reply to an accepted move carries the updates it led to, so a table never sees its answer accepted and the board still without it.
- **Identity:** a request names the decision it answers and nobody it speaks for; a message with a player's name in it is refused. `SessionId` stays local to each program and is not sent.
- **Refusals:** a message that cannot be read, is over 64 KB, or answers a decision that is gone is refused, and the match goes on. A length over 16 MB is not a message, and the connection ends.
- **Events** keep their exact type. An event type with an open-ended field needs an entry in `EventJson.OpenFields`; `LanWireTests` fails without it.
- **On the phone** the release build leaves out framework code that nothing calls by name, and the serializer looks some up by name. `Wire` names what it needs, and CI plays the LAN tests on a framework trimmed the same way (`clients/PocketEngine.Client.TrimCheck`).
- **A lost connection** stops the guest's table like any other failure (`connection.lost`), unless the match was over. The seat in the host's program stays open; `LanHost` then stops the match (below). Coming back is Milestone 11 N4.

**Hosting and joining (N3).** `LanHost` listens on one of eight fixed ports from the moment a player hosts. A guest introduces itself with its name, deck and the identities of its cards and rules, and the host answers before anyone sits down:

- **Turned away:** other cards, rules or protocol (`Version`), a deck the host's own rules refuse (`Deck`), or a host that is playing or answering someone else (`Busy`). The host judges the deck itself; what the guest's device says about it does not count.
- **Asked:** the host's player sees the name and lets the guest in or says no. The guest gets a key, with which only that guest can come back for another match. It tells guests apart and is no protection against someone who reads the network: the connection is not encrypted, as the plan decided.
- **Lost:** a guest whose connection ends in the middle of a match stops it at the host's table with the code `connection.lost`. Coming back to a match is phase N4.

A code is the host's IPv4 address, its port and a check character that finds every single wrong character (`LanCode`). `LanPlay` in the shared client holds all of this for a session, so it outlives an Android activity.

**Found without a code (N5).** A guest's device asks everyone on its networks once a second, over UDP on the same eight ports (`LanSearch`), and a host answers that guest alone with its name, from the port it hosts on. So the guest never listens, which Windows would ask about.

- **Listed** only while someone new could ask: not while the host answers someone, deals or has had a guest. A host that stops answering goes from the list after 3.5 seconds of silence, checked once a second.
- **Every version** sends and reads these two packets alike. Another version's match is listed, and joining it says to update.
- **Not vital:** when the port is taken or the network drops such questions, the code still works. Android drops them unless asked not to, so a phone asks while it waits for a guest (`ClientHost.HearNetwork`).

**Timed (N6).** Each end of a line confirms what it has read as soon as it arrives, not only with its next sign of life. The host times its moves until the guest has confirmed them (`LanLine.Arrivals`), and the guest times its own until the host has accepted them (`RemoteSeat.Answers`). A move during which the connection was lost does not count. `LanPlay` writes one `PocketEngine.Lan` line to the console for each match, without names or cards.

Tests: `LanMatchTests`, `LanWireTests`, `LanLobbyTests`, `LanDropTests`, `LanSearchTests`, and `NearbyChecks` between two drawn tables.

## 9. Typed results

**SES-21 [next P2a]** Session operations return typed outcomes: progressed, waiting for decision, completed, stale token, refused (incomplete or illegal, with code), cancelled, timed out, faulted, closed, infrastructure failure. A refusal is data, not an exception.

Outcome implementation (2026-11-21): `IMatchSession` requires `AdvanceResultAsync`, `ReadResultAsync`, `SubmitResultAsync` and `CaptureResultAsync`, returning `SessionResult<T>`. `OperationOutcome` is presentation-owned semantic metadata: kind/code, fault domain, authoritative state-change certainty, token validity, retry safety, safe `MessageRef` and correlation ID. Exception objects stay internal to App diagnostics. `SessionCompatibility` and concrete legacy helpers preserve the throwing surface only for existing tools/spikes; the production controller consumes typed operations. Session classification occurs under the command lock using actual engine-fault state and a trusted pre-submission agent boundary. After Closing/Disposed, typed operations return Closed; this does not claim bounded reads or cancellation-first shutdown, which remain P2b.

Expected missing payloads use `response.incomplete`, stale/foreign/consumed tokens use `decision.stale`, and engine admission refusals use `response.illegal` while preserving the current token. The engine's existing refusal detail remains a legacy English fallback; richer engine refusal codes/dry runs remain E3/E5 in P3. Agent errors/cancel/timeout before submission are known unchanged and permit one explicit recovery attempt per click, with no automatic retry. An exception named `EngineFault` thrown by an agent does not by itself fault the engine. Actual engine faults/invariants latch a read-only session; ambiguous submission failures also block further mutation, with state/token uncertainty explicit and retry disabled. Read-only views remain queryable; normal resumable capture is denied after a session fault. Separate diagnostic capture is available through the explicit local `ISessionDiagnostics` capability (SES-24), outside `IMatchSession`.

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

**SES-22 [next P2a]** Operation failures are classified by this table, not by exception type alone and not by "any exception faults the match". The old catch-all in `RunSessionOperationAsync` is replaced with operation/domain handling.
**SES-23 [next P2a]** Each failure result states whether authoritative state may have changed, whether the token is still valid, and whether retry is safe.
**SES-24 [next P2a]** On an engine fault the session MUST export the successful action prefix plus the separately identified failing submission and outcome, so an engine-resolution fault can be reproduced. D18 accepts a **session-side journal first**: opening setup, seed, rules/deck/content identity, successful actions and decision tokens, plus the in-flight submission captured before calling the engine. A refused submission never enters the successful prefix; a failed submission is never represented as a successfully completed action. Classify whether admission/state change is known, or explicitly uncertain. The successful prefix MUST equal the engine recorder for healthy games (tested). The engine appends actions only after resolution and invariant checks succeed, and refuses normal recording export after faulting: merely exporting its existing recorder would lose the failing submission. The P0 spike must prove faithful capture across human and AI paths; use E8 only if it establishes a blocker. Either design preserves the failing submission separately, and diagnostic output remains distinct from a resumable match file.
Production journal implementation (2026-11-21): every new/restored session captures an owned origin recording before driver work and journals all human/AI submissions before engine application. The successful suffix plus origin equals the healthy engine recorder; restored prefixes are not duplicated. Entries carry the actual session ID, submission sequence, controller and full human decision token. Refused/faulted/uncertain attempts stay separate, including bounded exception detail. Snapshots include the revision and safe classified outcome/correlation ID, can be captured after engine or ambiguous faults without reading the faulted recorder, and are rejected by match/replay loaders. `ISessionDiagnostics.CaptureDiagnosticResultAsync` is an explicit local capability on session/controller, absent from the player-facing interface. It returns sensitive, unredacted JSON in memory; it neither writes files nor sends telemetry. The warned, bounded `.pocketdiag` package/export UI remains P6.

**SES-25 [now]** Retries only when state is known unchanged; maximum attempts and cancellation are specified at each retry site. An ambiguous outcome (timeout after submission) is resolved by querying the session, never by resubmitting.
**SES-26 [next P2a]** Player-facing fault text is localized, says what to do next, and exposes no hidden state or stack trace. A display problem is never presented as a lost match.

Projection/fault handling implementation (2026-11-21): App forks viewer history/name caches, adds the event delta and builds/verifies the complete presentation before committing history, cursor, raw update, model or revision watermark. A failed build leaves all committed data intact. Only a last-good model from the same session/viewer may remain, explicitly `IsStale` with gameplay input disabled; otherwise the surface is empty. Advancing the generation invalidates old art/completions. Correlated projection failures do not fault authoritative gameplay. Explicit Retry view reads a fresh snapshot at the last committed cursor, rebuilds the whole projection and commits once; it never resubmits or advances. If the AI loop was paused before another decision, a separate Continue resumes it.

An agent failure can refresh the authoritative post-command view without retrying the agent. The failed AI step being unchanged does not roll back a preceding successful human action. Engine/ambiguous faults expose read-only inspection with gameplay disabled and no synthesized win/loss result. Persistence and selected-deck validation failures leave the existing match playable. Fault guidance uses L0 semantic messages and English fallback, independent of engine language/state; translated catalogs remain P4. Unknown exceptions are not echoed to players. Resource failures such as OOM are infrastructure failures with automatic retry disabled. Diagnostic exception details are logged against the outcome correlation ID.

Whole-action guarantee (Milestone 6 G5, 2026-12-23): after an engine fault the controller does not read the seat again, so the surface keeps the last publication from before the failed command, marked read-only, and never shows the half-changed state. It stays readable in either language, and resuming the surface does not read the seat either. The faulted session stays capturable. `ClientSession.Trouble` tells the client whether the match is `Paused` (nothing lost, `TryAgainAsync` recovers the view or the agent) or `Stopped` (only a new match goes on), and a start that fails is reported and leaves the match before it playable.

## 11. Required tests

Stale, foreign, wrong-viewer and consumed tokens rejected without mutation. Concurrent submissions serialize and only one consumes a decision. Reads during a slow fake agent are bounded. No starvation either way. Cancellation before admission drops the proposal; during an admitted continuation does not roll back. Close signals before waiting and is bounded during MCTS. Dispose idempotent; post-dispose calls typed. Engine-fault session is readable, not advanceable, and exports its admitted-action journal. The journal equals the engine recording on healthy games. Reproducing the journal by replay reproduces the injected fault. Publication ordering and view-generation tests with controlled async completion. Projection failure publishes nothing partial. Queries do not consume randomness.

## 12. Open items

Default agent time budget and per-agent overrides. Whether user-visible "cancel search" exists. Exact shutdown bound (Phase 0). D18 journal-first feasibility and conservative admission/outcome classification are demonstrated in the [Phase 0 spike](../d18-fault-capture-spike.md); production journal/token/outcome capture is now integrated in P2a; packaged export remains P6.
