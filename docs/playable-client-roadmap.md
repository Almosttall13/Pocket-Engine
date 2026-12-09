# Playable Client Roadmap

> **Historical.** This roadmap describes the WinForms client, retired on 2026-12-09. Its source and commands remain in git history; the current client is under `clients/` ([client README](../clients/README.md)).

## Goal

Build a local application that lets one or two human players complete a Pokémon TCG Pocket game against each other or against the existing `HeuristicAgent` and `MctsAgent`. The client presents engine state and decisions; the rules engine remains authoritative for legality and outcomes.

The implementation should preserve Pocket Engine's headless core and its separation between rules, applications, and agents. The local host is the first application boundary and should leave room for a future network transport without adding network complexity now.

## Current foundation

The repository already provides the main integration seams:

- `RulesEngine.ViewFor(viewerId)` creates a viewer-specific, read-only `GameView`.
- `GenerateLegalActions` supplies actions admitted by the engine's legality rules.
- `PendingChoiceView` describes the active decision, including typed choice kind, candidates, cardinality, options, and visible card keys.
- `GameEvent` and event projection provide a structured, viewer-aware event stream.
- `ExternalAgent` and `GameDriver.WithAsyncAgents` support agents that wait for a human response.
- `HeuristicAgent` and `MctsAgent` provide existing AI opponents.
- `Save` / `Load` preserve game state, including paused decisions; action recordings support deterministic replay.
- The CLI demonstrates a complete human-versus-HeuristicAgent game, but its console UI is not a reusable client layer.

The existing decision contract supports the current `ChoiceKind` values (`Select`, `Distribute`, `Instance`, `EnergyType`, `Order`, `Confirm`, and `Attack`). Nested choices and other explicitly unsupported continuation patterns remain engine limitations; the client must not invent behavior to bypass them.

## Architecture direction

Proposed project split:

- **`PocketEngine.Client`**: reusable view models/presentation state, decision rendering and response construction, and match-history projection. It consumes engine views/events and does not own rules or game state.
- **`PocketEngine.App`**: local session host and desktop application shell. The host owns the `RulesEngine`, `EventBus`, `GameDriver`, and agents; it publishes viewer-specific snapshots and events and routes responses through `ExternalAgent` and the driver.
- **Existing `PocketEngine`**: remains headless and authoritative. It decides legality, resolves actions and choices, and emits state transitions and events.

The UI should render legal actions provided by the engine and submit `PlayerAction` values. It must not independently determine legality. `GameView` is the source for reconstructing displayed board state. Event-driven animations or cues are transient presentation only and must never mutate or replace authoritative state.

## Work phases

### 1. Define the client and host boundary

- Specify how the host starts a game, associates each seat with an agent, advances `GameDriver`, and exposes the current request, view, and events.
- Use `ExternalAgent` for human seats and existing synchronous agents through the async driver path for AI seats.
- Publish each human's own view and redacted event stream; do not expose host-only full-table views to a player.
- Keep presentation state separate from authoritative `GameView` snapshots.

**Exit:** The host can start a session, serve either human seat, accept a response, advance the driver, and return updated per-seat views/events without invoking CLI code.

#### Phase 1 host contract

`PocketEngine.App` is a .NET 8 library that references the engine directly. Create a `LocalGameSession` with a ruleset, card database, seed, and two `LocalSeat` configurations. Each seat supplies its deck and selects a human, heuristic, or MCTS controller. The host gives MCTS its own viewer-specific determinizer and keeps the agents' randomness separate from the match RNG.

1. Call `ReadSeatAsync(playerId)` for the starting snapshot. Keep the returned `NextEventSequence` as that seat's cursor and pass it on the next read.
2. Call `AdvanceAsync()` to complete one AI decision or expose a human request. The result reports the game status and the ID of the human seat waiting to answer, if any. The setup phase uses the same cycle, one opening placement per step.
3. Read the seat update again. Only the human who needs to answer receives the request and its session-scoped ID. Setup requests carry the opening hand and an empty legal-action list. The host also supplies opening candidates accepted by engine admission and the ruleset's Bench limit.
4. Call `SubmitAsync(playerId, requestId, action)`. Use an explicit `EndTurnAction` to end the turn. A stale or wrong-seat response is rejected. The engine checks legality before the waiting agent is released, so the client can show a refusal and retry the same request.
5. Read the resulting snapshots and projected events, then advance again. Stop when the view reports a finished match. Dispose the session asynchronously to release a pending request and its agent subscriptions.

The host serializes these calls. Reads occur at decision boundaries, and AI work runs away from the UI thread. The local caller selects which seat to display. A future transport must authenticate the seat before forwarding a read or submission.

### 2. Build the functional board and hand client

- Display Active and Benched Pokémon, damage, attached Energy and Tools, status conditions, Stadium, points, turn/phase information, and applicable persistent effects from engine-provided state.
- Display and inspect the player's hand using card definitions.
- Show available actions from the engine's legal action list and submit actions for Basic Pokémon, evolution, Trainers, Abilities, retreat, attacks, and ending a turn.
- Include discard and game-end views. Keep artwork and animation minimal in this integration milestone.

**Exit:** A player can complete a turn through the UI, and the UI can reconstruct its displayed state from a fresh `GameView`.

#### Phase 2 desktop client

`PocketEngine.Client` is a WinForms application for Windows. It uses the .NET 8 Windows Desktop targeting pack and adds no NuGet dependencies. Build or run it directly so the cross-platform solution can still build without that pack.

Run `dotnet run --project src/PocketEngine.Client` from the checkout. The app uses the shipped decks and `pocket-v2`. Card and board details come from the current `GameView` and visible card definitions. Effective HP and standing-effect summaries are projected by the engine. The UI lists the exact action objects from the decision request and submits the selected object through the session host.

### 3. Implement generic pending-decision handling

- Render every currently supported `ChoiceKind` from `PendingChoiceView` data.
- Use candidates, cardinality, options, and visible card keys to constrain the response UI.
- Construct `SubmitChoiceAction` with the supplied context ID and route it through the host.
- Keep the flow generic; do not add per-card decision screens.

**Exit:** Every pending choice the engine currently supports can be displayed and answered through the client. Unsupported nested-choice compositions remain documented engine scope, not client workarounds.

The desktop client uses the chooser's `PendingChoiceView` to build the answer. Select and distribute choices offer a quantity for each candidate. Instance choices support single or multiple picks. Energy type, attack, and confirmation choices offer one pick. Order choices allow moving items up or down while keeping every offered item in the answer.

Candidate labels use visible board slots and the card keys supplied with the decision. The editor sends the original candidate IDs or option values with the choice's context ID. The local host also checks the seat and request ID. If engine admission refuses the answer, the editor preserves the draft so the player can correct it.

### 4. Integrate local human and AI sessions

- Support two local human seats, including opening placement and promotion choices.
- Support human-versus-`HeuristicAgent` and human-versus-`MctsAgent` games.
- For MCTS, configure the player's `Determinizer` as required by the existing agent contract.
- Handle full-game completion, wins, and draws.

**Exit:** Both humans can complete a full local game; a human can complete a game against either existing AI without CLI-specific functionality.

Choose Heuristic AI, MCTS AI, or Two humans before starting a match. In Two humans mode, the app clears the board, hand, card details, and decision controls before handing the device to the waiting seat. Ready loads that seat's view. The host reports who must answer, including when a pending choice belongs to a player outside their turn. In AI modes, the local host runs the opponent's decisions on a worker thread while the app displays match progress.

### 5. Add event presentation, match history, save/resume, and replay

- Consume projected `GameEvent` values for lightweight cues such as draws, attacks, damage, Energy attachment, status changes, coin flips, knockouts, and points.
- Derive a readable match history from accepted actions and events: actions taken, cards played, damage dealt, knockouts, points awarded, and final outcome.
- Add session-level save/resume and replay flows. On load, restore host/agent/event subscriptions around the loaded engine; use the engine's recording/replay contract for deterministic replay.

**Exit:** Events drive presentation without changing game state; a saved match resumes; a completed match can be replayed and inspected in history.

The client keeps a separate history for each seat and clears the displayed history during handoff. Projected events supply the history and recent action cues. The board still comes from the current `GameView`.

The desktop saves a versioned `.pocketmatch` file containing the engine recording and seat controller settings. Resuming replays the accepted actions, verifies the checkpoint against the engine's saved-state hash, and rebuilds the projected event log before it asks for the next decision. MCTS learns from its projected event history on restore. The restored board, pending decision, and engine RNG are exact. The agents start a new decision sequence for future moves.

Open replay starts a separate engine and shows one seat's view. Step or play through the recorded actions, or restart from the opening. At the end, the replay verifies the recorded outcome and state. Resume and replay require compatible cards and rules.

### 6. Complete the integration gate

Cover the agreed acceptance criteria across both human seats and both AI opponents: generic choice coverage, engine-owned legality, view reconstruction, event/state separation, save/resume/replay, and independence from CLI behavior. Add durable integration coverage for the host and UI-facing contracts as implementation proceeds.

**Exit:** The application completes a full game through the local host and satisfies the acceptance criteria below.

The portable suite runs complete local matches in all three play modes through `LocalGameSession`. It checks private seat views, choices sent to a player outside their turn, refusals without state changes, and matching results and projected events on replay. The saved-match test covers restoring a private choice and completing the game.

Windows CI also runs `dotnet run -c Release --project src/PocketEngine.Client.Tests`. The test program drives the desktop editor for every choice kind and checks the resulting answers with the engine. It also checks that a serialized `GameView` reconstructs card details, and that projected events produce cues and history without changing the snapshot or exposing the opponent's draw.

## Acceptance criteria

1. Two humans can complete a full game.
2. A human can complete a full game against `HeuristicAgent` and `MctsAgent`.
3. Every currently supported `PendingChoice` can be presented and answered from its data.
4. The client never independently determines game legality.
5. The UI can reconstruct its displayed state from a `GameView`.
6. Events can drive presentation without changing game state.
7. A game can be saved, resumed, and replayed.
8. A full game can run without CLI-specific functionality.
9. Functional integration is the focus; elaborate artwork and animation are not required.

## Next major milestone

Once the complete-match client and stabilization work are accepted, the proposed follow-on is the **Reusable Battlefield** milestone: contextual gameplay, clearer decision UX, and stronger match presentation built from reusable presentation components. Its framework, rendering, artwork/cache, animation, and future networking boundaries are planned in [the Reusable Battlefield roadmap](playable-client-battlefield-roadmap.md).

## Decisions before implementation

1. **Desktop UI technology and dependency policy.** The repository currently has no third-party package dependencies and its NuGet configuration clears package sources. Select a framework and decide whether to change that constraint before adding the app shell.
2. **Project boundaries.** Confirm the proposed `PocketEngine.Client` and `PocketEngine.App` split, especially whether the local session host belongs in the app project or a separate host library.
3. **Hot-seat privacy.** Define the handoff behavior that prevents the next local player from seeing the previous player's hand or pending decision on a shared device.

## Existing contracts to preserve

- Keep the engine as the sole authority for action legality and state transitions (`docs/architecture.md`, `docs/refusal-contract.md`).
- Use viewer-specific `GameView` and event projection; never send a whole-table host view to a player (`docs/architecture.md`).
- Route asynchronous human decisions through `ExternalAgent` / `IAsyncAgent` and `GameDriver` (`docs/agents-and-replay.md`).
- Treat the event stream as an observable record of engine outcomes, not as an alternate state store (`docs/architecture.md`).
- Preserve the engine's save compatibility and deterministic recording/replay contracts (`docs/save-format.md`, `docs/agents-and-replay.md`).
- Do not imply support for effect/choice compositions listed as unsupported (`docs/unsupported-patterns.md`, `docs/continuations.md`).
