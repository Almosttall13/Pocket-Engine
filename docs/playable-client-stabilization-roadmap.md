# Playable Client Stabilization

> **Historical.** This roadmap describes the WinForms client, retired on 2026-12-09. Its source and commands remain in git history; the current client is under `clients/` ([client README](../clients/README.md)).

**Status** — Approved. Phases 1 through 5 are implemented, and the native dialog smoke test passed. Hosted CI verification is pending.

## Goal

A player can finish a complete game in every supported mode, save at a decision, resume from that position, and replay the result. When an operation fails, the client explains what happened and offers a recovery path appropriate to the state of the match.

This milestone covers the existing Windows desktop client and local session host. Use the current projects and test runners. Keep game legality, state transitions, and event redaction in the engine. The desktop client consumes the current seat's `GameView` and projected events.

## Starting point

- The portable suite completes and replays matches in all three modes through `LocalGameSession`. A separate test saves an unanswered private choice, resumes it, and replays the completed game.
- Windows CI drives the real `ChoiceEditor` for all seven choice kinds and checks snapshot and event presentation. It exercises the editor and formatter directly. The match window's command flow, file dialogs, handoffs, and shutdown still need workflow coverage.
- `MatchForm` owns WinForms controls, session progression, seat handoff, choice submission, file commands, and presentation. Its busy flag disables commands and cancels a close request while work is underway.
- `LocalMatchFile` checks several envelope and recording properties. Resume reconstructs the recording before replacing the session. The application needs consistent validation and error messages for opening, resuming, and replaying a file.

## Delivery plan

### 1. Establish the workflow tests and split the form

Start with deterministic Windows tests that drive the match window through New match, opening placement, an ordinary action, and a hot-seat handoff. Assert the controls and state a player can observe. Extend the existing Windows test project and drive control commands on the UI thread. Inject the seed through the match form constructor. Add file path and confirmation inputs at narrow boundaries in Phases 2 and 3 so their tests can use the same command handlers without depending on system dialogs.

Extract responsibilities in the existing projects as the tests pin behavior.

| Component | Responsibility |
| --- | --- |
| `MatchForm` | Compose the controls, wire commands, and show native dialogs and confirmations. |
| `MatchController` | Own the live session lifecycle and progression. Route decisions, coordinate handoff and replacement, and handle busy, fault, and close states. |
| `MatchRenderer` | Derive board, hand, card details, and match status from the current seat's snapshot. Reuse `MatchText` for formatting and render only the perspective the controller makes available. |
| `DecisionPanel` | Show opening placement, legal actions, or the existing `ChoiceEditor`. Manage the draft and its feedback, and send the requested action and decision identity to the controller for submission. |
| `MatchHistory` | Keep the existing projection of readable history and recent cues from events visible to one seat. The controller selects which seat's history can be shown. |

Start with handoff state in `MatchController` so the same owner controls the waiting seat and which view may be revealed. Extract a `HandoffController` if the handoff rules grow enough to justify a component with its own state transitions and tests.

Keep file format validation and restore in `PocketEngine.App`, using `LocalMatchFile` and `LocalGameSession.Restore`. If the compatibility work needs one shared entry point for opening, saving, and validating files, add a small `MatchFileService` there. The form chooses the path, and the controller decides when a validated match replaces the current session.

Use ordinary constructor parameters at the test boundaries. Preserve the player perspective and keyboard shortcuts as the form changes.

**Done when** the baseline workflow runs through the actual form, presentation can be exercised from a supplied view and projected events, and the form delegates session and display decisions to the extracted components.

### 2. Validate and document the three file contracts

See [Client match files](client-match-files.md) for the compatibility contract and behavior of both desktop commands.

| Format | Owner and compatibility contract |
| --- | --- |
| Engine save | `SaveGame` stores engine state and RNG. Its version, ruleset, card database, and RNG identity govern whether the engine can load it. |
| Recorded game | `RecordedGame` stores the initial setup or save, accepted actions, and expected outcome and state hash. Playback checks recording version, engine save version, and engine compatibility, then verifies the result. |
| Local match file | `LocalMatchFile` wraps a recording with its own version, seat controllers, and optional MCTS settings. The current desktop format requires a standard two-player recording from the opening. Resume and replay both depend on a compatible recording. |

Keep valid existing `.pocketmatch` files readable. Validate the envelope, controllers and search settings, required recording fields, and compatibility before replacing the current session. Retain the engine's distinction between an incompatible file and a recording whose actions or final state diverge. Give the player an actionable message and keep technical details available for diagnosis.

Add fixtures for malformed outer and inner JSON, missing fields, unknown versions at each layer, invalid controller values or seat counts, invalid search options, incompatible card databases and rulesets, tampered actions, and final-state mismatch. Include a valid current-format file as a compatibility fixture. Exercise both Resume match and Open replay where their behavior differs.

**Done when** a supported file resumes and replays, and each failure class produces an expected result without replacing the current match.

### 3. Make session transitions and failures deliberate

| Scenario | Expected behavior |
| --- | --- |
| New match or resume with an active match | Ask before replacing the current match. Cancel keeps it playable. Validate the replacement before committing the switch. |
| Failed restore or missing card definitions | Explain the affected file, deck, or card when known. Keep the prior match available after a failed replacement. Show a startup error with a recovery step if the installed card data cannot load. |
| Exception during an AI decision | Stop advancing and clear any stale submit controls. Show which operation failed and offer a new match or resume from a saved match. Offer retry only if the host can establish a safe decision boundary. |
| Close during an AI decision or a human request | Record the close request and stop scheduling further decisions. Cancel cooperatively where supported, or finish the in-flight decision before disposal. Keep the UI responsive and close once cleanup completes. |
| Replay divergence or exception | Stop playback, keep the last verified view available, and show the failed action position when known. The live match stays available. |
| Late response or completion after replacement | Discard updates from the previous session and release its resources once. Keep the new seat and decision controls consistent. |

Use deterministic tests that hold or fault an operation at a known point. Cover cancel, successful replacement, restore failure, AI failure, close while busy, and replay failure. Check the resulting enabled controls and whether another action can safely be taken.

The desktop host finishes an AI decision already in flight before closing. It skips further decisions and disposes the session once the current command exits. The Windows workflow tests inject faults and hold operations at the session boundary so they can verify cleanup without depending on AI timing.

**Done when** each scenario has a tested recovery or shutdown path and no stale completion can alter a replacement match.

### 4. Improve choice guidance and refusal feedback

Display what the current decision requires using the engine-provided candidates, bounds, and cardinality. Show the running count or allocation where useful, make optional empty choices explicit, and keep focus on the next input. Guide users away from incomplete answers when the requirements are explicit in the view. Route submitted answers through the existing engine admission path.

Distinguish incomplete input, an engine refusal, and a stale request. An engine refusal for the current decision preserves the draft and explains how to correct it. A stale request refreshes the current decision or returns to the seat handoff. Ensure messages and controls are cleared when the waiting player changes.

The Windows tests validate editor responses for all seven kinds with engine admission checks. They also exercise a live Serena's Choice decision and hot-seat handoff to check draft preservation, correction, and stale responses.

**Done when** valid answers can be sent for all seven kinds, a refused answer can be corrected in the same editor, and a stale answer cannot affect another decision.

### 5. Close the workflow gate and publish the client guide

Extend Windows coverage through the match window for the workflows below. Keep the existing control tests for all seven choice kinds and the portable host tests for all three modes.

- Start a match, place the opening board, submit an action, resolve a real pending choice, and reach a final result.
- Drive each of the seven choice kinds through the match window using deterministic fixtures. Assert that the correct controls appear, Submit routes the answer to the waiting seat, and the next decision or result appears. Reuse real session scenarios where they can reliably produce the choice.
- Reject and correct a response through the visible controls. Cover single selection, multiple selection, optional empty answers, allocation, and ordering where applicable.
- Hand off between local seats at setup, a turn change, and a choice outside the answering player's turn. Assert that the prior hand, history, and decision are hidden until Ready reveals the correct seat.
- Save a match at a decision, resume it, answer the restored choice, finish the match, and replay the result. Check replay stepping, restart, and final outcome.
- Verify replacement, close, file errors, and AI and replay failures using the lifecycle tests from the earlier phases.

Run the Windows workflow tests in the existing Windows CI job with a timeout and diagnostics that identify the failed workflow and state. Trial a separate smoke test that launches the packaged client and finishes a short seeded game. Add it to the required gate if the runner can operate it reliably. Keep native filename entry and cancellation in the manual checklist if Windows CI cannot drive the system dialogs reliably.

The [Windows client guide](playable-client-guide.md) covers launch, play, recovery, and verification. The Windows CI step runs the in-process match window workflows with a timeout and uploads their output. A published executable was also tested locally through a two-turn Heuristic AI match. Native filename entry is in the manual checklist.

## Milestone exit

- A full game completes in Two humans, Heuristic AI, and MCTS AI modes. Each mode has a save, resume, and replay check through the host. Both local seats see the right decisions and a consistent final result.
- Every supported choice kind can be answered through the match window in an automated fixture. A live session workflow proves play resumes after a refusal and corrected answer.
- A game saved during a private choice resumes with that choice and history intact. A completed game replays to the recorded outcome without revealing the other seat's private information.
- The documented file, AI, replay, replacement, and shutdown failures have tested outcomes. Users can recover, replace the match, or close the client as appropriate.
- The portable suite and Windows client gate pass in CI. The client guide includes verified launch and play instructions plus the manual checks for any workflows outside the automated gate.
