# D18 journal-first fault-capture spike

Status: historical working opt-in prototype, 2026-11-17; production journal integrated 2026-11-21. The session can preserve a faithful successful prefix and a separately identified failing submission without an engine diagnostic-export API. The description below records the original spike. Every production session now creates this journal automatically; the former enable hook is only `ConfigureEngineForTest`. `ISessionDiagnostics` provides explicit in-memory capture, separate from resumable saves and player views. Production entries use actual session/decision tokens, revision and classified correlated outcomes. SES-24 has implementation and automated coverage; the packaged diagnostic-bundle release requirements remain P6.

## Capture boundary and ownership

`SubmissionJournal` lives in `PocketEngine.App`. The original `LocalGameSession.EnableJournalSpike` is internal and used only by the spike tests, between operations. It captures one healthy `ExportRecording()` as its origin. That origin contains the opening players/decks, game ID, seed, RNG snapshot, rules mode, rules/card/RNG compatibility identity and recording/save versions. A restored session captures its complete existing recording as the origin, then appends only new successful submissions.

The driver has a small internal submission delegate, accessible to App through friend-assembly access. Every setup, action and pending-choice path passes the exact action through this boundary, including an EndTurn created when an agent returns no action. The ordinary driver still calls `PerformAction` directly when the delegate is absent. Public engine export behavior and normal client scheduling are unchanged.

At the boundary the journal:

1. Copies the action to its wire form before calling the engine and stores an in-flight entry.
2. Records a prototype session GUID, monotonic submission number, player/controller and the human request ID where applicable.
3. Calls `PerformAction` once. Only a normal return appends the action to the successful prefix and clears the in-flight entry.
4. On an exception, retains the submission separately with its outcome, exception type and bounded exception detail, then rethrows the original exception. A fault or uncertain result stops further journal submissions.

Snapshots own copies of the entry array and contain immutable strings/records. They read no engine state and call neither `Save` nor `ExportRecording`; capture works after either normal resolution faults or post-resolution invariant failures. The normal match-file capture still refuses on a faulted engine.

These prototype IDs establish capture correlation, not the authoritative P2a `SessionId`/revision/viewer/decision-token contract. Production integration must use the real tokens for AI as well as human submissions. Refused or stale human requests rejected by session preflight never reach the engine-submission journal.

## Outcome classification

| Observation at the actual application boundary | Journal outcome | Admission | Authoritative state |
|---|---|---|---|
| `PerformAction` returns | Append successful entry | Completed successfully | Whatever the engine committed |
| `RuleViolation` and engine remains healthy | Refused; no successful entry | Not admitted | Unchanged, per engine refusal contract |
| Engine is faulted, including `InvariantViolation` | Faulted; separate failing entry | Unknown | May have changed |
| Other exception without a faulted engine | Uncertain; separate entry | Unknown | May have changed; do not retry automatically |
| Agent cancels/fails before submitting | No submission exists | Not attempted | No action applied through this boundary |

An `EngineFault` alone does not prove admission succeeded: invariant/audit failures can occur during admission too. The prototype deliberately reports uncertainty instead of asserting a phase it cannot observe. No engine phase hook is needed for faithful reproduction.

## Replay and artifact separation

The diagnostic snapshot contains `OriginRecordingJson`, ordered `Successful` entries and one optional `Attempt`. Reproduction first replays and verifies the origin recording, then applies successful entries, then attempts the separately stored failing action. It never inserts that failed action into a recording's successful `Actions` array or invents a final-state hash for the faulted game.

The in-memory JSON format is explicitly `pocketengine.d18-spike` with `schemaVersion`, sensitivity and redaction fields. Both ordinary match-file and recording readers reject it. It is **not** the production `.pocketdiag` format. It contains both players' private information, is marked unredacted, and is never written or transmitted automatically. This spike adds no export button or disk logger.

Tests reproduce injected observer failures with the same controlled injection installed on the replay engine, and reproduce an injected invariant failure with the same mutation. An action log does not make external observer code, custom runtime registrations or a different engine build self-contained. Production bundles need a precise build/content identity and relevant environmental diagnostics; fatal process failure or memory exhaustion cannot be promised an in-memory export.

## Evidence and remaining work

All **15 D18 tests passed**, together with related driver, session, action JSON/replay, refusal/audit, D16, architecture and documentation/coverage checks: **108 tests passed, zero failures**. The full Windows workflow suite passed, including Human/Heuristic/MCTS play, save, resume and replay. The Release solution and Windows test project built with zero warnings/errors; 22 documentation/architecture/coverage checks passed again after the final report updates. Local output is under `TestResults/d18-spike/`. This turn ran focused portable regression coverage, not another full portable-suite run; the preceding D16 task's full run passed 2,225 tests before these additions.

The complete healthy games compare every successful prefix to the engine recorder and compare replay saves (including RNG/counters): Human and Heuristic each completed 67 successful actions; MCTS completed 127. Their unredacted diagnostic snapshots were 22,907, 21,844 and 39,558 UTF-8 JSON bytes respectively. These are fixture sizes, not a chosen memory/file budget. Additional cases cover normal and restored origins, opening-placement and pending-choice faults, post-resolution invariant failure, stable export after fault, mutable snapshot isolation, refusal/stale/foreign requests, and cancellation while awaiting an agent.

**Recommendation:** adopt journal first. No journal blocker was found, so **E8 is not needed for the accepted design**. Keep normal faulted-engine save/recording restrictions intact.

Phase 2a must still integrate the journal with authoritative tokens and typed outcomes, ReadOnly/Terminal session behavior, last-good publications and redacted player messages. The production `.pocketdiag` writer needs a bounded-size policy that preserves an explicit complete prefix or clearly reports incomplete capture, a manifest with precise build/content identity, privacy confirmation, atomic writing and I/O-failure coverage. The current prototype journal is intentionally in-memory and unbounded; its exception detail alone is capped at 8,192 characters with an explicit truncation flag. These are remaining implementation tasks, not evidence for completing SES-24 or the production diagnostic-bundle contract.

Phase 0 remains Started pending image accounting/budget, other-machine measurements, manual acceptance and the remaining decision/owner review. D16 and D18's feasibility spikes are now reported.
