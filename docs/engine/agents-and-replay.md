# Agents, the action boundary and replay

How an application (a UI, an AI, a network host, a replay viewer) talks to the engine. All of it sits on the one boundary in `architecture.md`: an application submits a `PlayerAction`; the engine admits or refuses it.

## Submitting an action

| Call | A refused action | Use it for |
|---|---|---|
| `PerformAction(action)` | throws `RuleViolation` (code + message) | a caller that expects legality: tests, scripted games |
| `TryPerformAction(action, out transition, out refusal)` | returns `false` and the `Refusal` | a caller that tries things: search-based AI, a UI showing "why not", a server answering a bad message |
| `WouldAdmit(action, out why)` | `false` and the reason, nothing performed | asking before acting |

`TryPerformAction` is the same admission and the same resolution as `PerformAction` (both are one implementation, and the golden refusal log is unchanged), so a refusal changes nothing and costs no exception. Only a **rule** refusal is returned. Misuse (no game yet, called from an event listener) and a faulted engine (`EngineFault`, `InvariantViolation`) still throw: they are not a move the player can retry. Tests: `TryPerformActionTests`.

## Actions as data

`ActionJson` is the wire format of a `PlayerAction`: one JSON object, camelCase, with a `"type"` naming the action and no nulls written.

```json
{"type":"attack","playerId":"A","attackId":"a1-001-1"}
{"type":"submitChoice","playerId":"B","response":{"contextId":"choice-3","selected":[{"id":"pokemon:ci-4","count":1}]}}
```

A Pokemon played onto the Bench names its slot, counted from 0: `{"type":"playBasicPokemon","playerId":"A","instanceId":"ci-12","benchSlot":2}` (also `benchSlot` on a `playTrainer` of a Fossil). The legal actions offer one play for each empty slot of the ruleset's Bench, gaps included; without `benchSlot` the Pokemon goes into the first empty slot, which is what an older recording meant.

Type names: `setupPlacement`, `playBasicPokemon`, `evolvePokemon`, `attachEnergy`, `playTrainer`, `retreat`, `attack`, `useAbility`, `submitChoice`, `endTurn`, `concede`. They are part of the format and do not change; a new action type must be listed on `PlayerAction` (a test fails otherwise).

Reading is strict because the text may come from anywhere: an unknown type, an unknown field, a missing required field or a wrong kind of value is a `JsonException` (`ActionJson.TryDeserialize` returns the reason instead). Reading says nothing about legality: the action still goes through admission. A network host must also bind `playerId` to the authenticated connection; the engine trusts the id an action carries.

`concede` is the one action that is **not** a move: it is admitted on either player's turn, while a choice is pending (whoever's it is) and during setup, it is deliberately absent from `GenerateLegalActions` (so no agent, fuzzer or search ever picks it), and a client asks `CanConcede(playerId)` before offering it. It is recorded and replayed like any other action. A decision-maker that is waiting (a person at a UI) is not interrupted by it: the host submits it between actions on the engine's thread, and the driver must stop when the game is finished. Tests: `ConcedeTests`.

## Recording and replaying a game

The engine's randomness is deterministic, so a game is its start plus the actions it accepted. Set `RulesEngine.RecordActions = true` **before** `StartGame` or `Load`, play, then `ExportRecording()` (legal at any time, not from an event listener). It is off by default (a search-based AI plays thousands of forks and does not want the list), a `Fork()` never records, and a scenario game cannot be recorded.

A `RecordedGame` holds: the format version; the ruleset, card database and RNG identity (`SaveCompatibility`); how the game began (`StartGame`'s arguments plus the RNG position, or the save it was loaded from); the accepted actions; and the outcome (status, winner, turn and a SHA-256 of the final `Save()`). `ToJson()` / `RecordedGame.FromJson()` read and write it with `ActionJson`'s options.

`GameReplay.Run(recording, ruleset, cards)` plays it again and verifies that it ended as recorded; `GameReplay.Begin(...)` returns a `ReplaySession` that steps one action at a time (`Next()`, `Position`, `Finish()`) for a viewer. A replay under other rules or cards is refused whole with every difference named (`SaveIncompatibleException`, as for a load). A replay that stops being the recorded game throws `ReplayDivergedException` with the action index: an action the engine now refuses, or a final state that is not the recorded one.

**One requirement:** the engine's random stream must be the engine's alone. Agents that draw from the same generator move it between actions in a way the actions do not show. Give agents their own (`GameDriver.AgentRng(seed)`); the final-state check reports it as a divergence if they did not. Tests: `ActionJsonAndReplayTests` (real games through JSON and back, byte-identical event logs, tampered recordings).

## Agents

An agent is a player's decision-maker. It is handed the table **as its player may see it** (`GameView`) and the engine's own list of what is legal, and returns a decision; it holds no reference to the engine.

```csharp
public interface IAgent
{
    string PlayerId { get; }
    SetupPlacementAction DecideSetup(GameView view);
    SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal);
    PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal);   // null = end the turn
}
```

`IAsyncAgent` is the same with `ValueTask` results and a `CancellationToken`, for a decision-maker that has to wait (a person at a UI, a network player). `agent.AsAsync()` makes a synchronous agent one.

| Agent | What it is |
|---|---|
| `HeuristicAgent` | a fixed priority list (Basics, evolve, abilities, Energy, Supporter, Potion, Items, the best attack). Deterministic given its RNG. The baseline a stronger AI is measured against. It is *not* random about its turn, so it keeps reaching the same kinds of action |
| `UniformRandomAgent` | picks uniformly from the legal actions (ending the turn included). Reaches every kind of action: the agent for fuzzing and coverage, and a floor any AI should beat |
| `MctsAgent` | a search player: for each decision it plays out many what-if games and picks the action that does best (Monte Carlo tree search, UCT). It sees only its `GameView`, the legal list and a `Determinizer`. See "The search player" below |
| `ExternalAgent` | an `IAsyncAgent` whose answers come from outside: it exposes what it is waiting for (`Pending`, `Requested`) and `Respond(action)` answers it from any thread. For a UI or a network player |

`GameDriver` runs a game: `Step` / `Run` for agents that answer at once, `StepAsync` / `RunAsync` / `SetupAsync` (with `GameDriver.WithAsyncAgents`) for agents that may wait. The synchronous calls refuse a driver that has an async agent. The engine is touched only after an agent has answered, so a wait, a cancellation or an exception from the agent leaves the game as it was and the step can be asked again. It stays **strict**: a refused action an agent picked from the legal list is a bug, not a skipped move. Tests: `AgentTests`.

## The search player (MCTS)

`MctsAgent` thinks before it acts. It needs more than an `IAgent` gets, because a search must *play* what-if games, and a `GameView` is not enough to rebuild a game (it has no turn flags, effect tags or paused effects). So the host gives it a **`Determinizer`**, made for that player before the game starts:

```csharp
var engine = new RulesEngine(ruleset, cards, bus, rng);
var agentA = new MctsAgent("A", cards, new Determinizer(engine, "A"), new MctsOptions { Iterations = 400 });
engine.StartGame(...);
new GameDriver(engine, new IAgent[] { agentA, other }).Run(...);
```

**Hidden information.** `determinizer.Sample(rng)` forks the real game and deals the hidden zones again - the opponent's hand and deck, and the order of the player's own deck - using only what that player may know. The agent only ever receives these forks, never the real hidden cards and never the real dice (a sample has its own random stream). What the player may know is the table as its view shows it, the *size* of every hand and deck, **the deck lists** (the opponent's hidden cards are their deck minus every card in view; this is the "known deck list" assumption), and what it was *shown*:

- a hand revealed to it (Hand Scope, Psy Report) stays in that hand in every sample;
- the top cards of a deck it looked at (Pokedex) stay on top, in order; when one is drawn it moves to the hand and is still known;
- a shuffle, a search, or cards put into a deck makes that knowledge stale, and it is dropped (forgetting is always safe; keeping something stale would not be);
- the cards a choice it is answering offers stay where they are.

What it learns comes from its own event stream (`RulesEngine.Observe(viewerId, handler)`: every event as that player may see it), never from the game state. `DeterminizerTests` hold it to this: two real games that look the same to the player but differ in the hidden cards and in the next dice give the same sample, and deliberately breaking either makes the test fail.

**The search.** Each decision it draws `Determinizations` samples, searches each one (UCT) and adds the counts at the root; it plays the most visited action. The values are kept for whoever chose the action, so the opponent plays its best too. A search keeps a **transposition table**: a position is a node found by its `StateFingerprint` (a hash of the state as the save format writes it, ignoring the random stream and the *order* of the Bench, the discard pile and the hand; which Bench slot a Pokemon is in counts only while a reaction waits on a Bench spot), and an action is an edge out of it. So the many orders of a turn's independent moves (attach, play a Basic, evolve, in any order) arrive at one node and share what has been learned, instead of each order being a branch searched from nothing. The table merges only positions the save format cannot tell apart, so it is exact, not a guess about which moves commute. The search plays a Pokemon onto the Bench in the first offered slot only (`MctsSearch.FirstBenchSlotOnly`): the engine names every empty slot so a player can choose, but which slot it is changes nothing the search weighs, and searching each would split one move into as many branches as there are empty slots. Chance is never replayed: every playout rolls its own dice, so a coin flip lands differently each time and its outcomes, being different positions, each build their own statistics. Past the tree a rollout is played by `RolloutPolicy` (`UniformRandom` or `Heuristic`) for at most `RolloutDepth` decisions, and an unfinished position is judged by `MctsEvaluation` (points first, then HP and Energy on the board). `MctsAgent.LastSearch` reports the positions held (`States`) and how often two routes met at one (`Merges`).

**Priors.** The heuristic's priority list is `ActionScorer`; with `MctsOptions.Prior = Heuristic` the search uses its scores as priors (PUCT) and with `RolloutChoices = Heuristic` its rollouts answer pending choices by them. Off by default. See `docs/simulation-platform.md`, "Priors and choice answers", and the simulation pages for what it does to the search and the confirmation that it is stronger.

**Telemetry.** A search agent can say how it searched without that changing a single decision: `MctsSearchReport.Stats` (how the iterations were spent, how deep the trees got, the rollouts, how the root visits fell, where the time went) and an optional `MctsObserver` told about every decision. See `docs/simulation-platform.md`, "Search telemetry", and `docs/simulation-baselines.md` for what it shows about the default player (about a quarter of each tree's budget goes to trying each root action once, and the trees are close to one move deep).

**Strength is one knob: `Iterations`.** A named difficulty level is a set of `MctsOptions`. With an iteration budget a decision is reproducible (same game, seed and budget give the same action, on any `Threads`: root parallelism, one whole determinization per thread). `TimeBudget` caps wall-clock time instead and is not reproducible.

**Measuring it.** `dotnet run -c Release --project src/PocketEngine.Cli -- arena --iterations 200 --opponent heuristic --pairs 25` plays pairs of games (same seed and decks, seats swapped) and prints the score with a 95% interval. `MctsArena` is the same thing as a library call. Measure on `pocket-v2` (`pocket-v1` has no turn limit, so games nobody can win never end).

**Not searched / known limits.**
- The opening placement uses `HeuristicAgent`'s (it is a choice among combinations, made with every board face down).
- `GenerateLegalActions` offers one canonical answer for an action that carries its own choice (a Trainer's target, say), so the search cannot weigh the others. Widening that list where it matters is the first thing to try if the player plays such cards badly.
- An opponent's hidden cards are only as good as the known-deck-list assumption.
- A turn is a long sequence of moves, so the tree is wide and shallow. The transposition table removes the *repeated* work of different orders, but it can only help once the search is deep enough for two orders to meet: at 120 iterations about 0-6% of the playouts reached a position by a second route, at 800 iterations 3-17% (`MctsTests`). Below a few hundred iterations breadth, not repetition, is what limits the search.

**First measurements** (`pocket-v2`, the challenger against `HeuristicAgent`, 25 pairs = 50 games each, seats swapped, 8 determinizations, 2 cores; score = wins + half the draws; the 95% interval is about +/-13 points):

| Search | Score | W-L-D |
|---|---|---|
| 200 iterations, uniform rollouts, depth 40 | 43% | 20-27-3 |
| 200 iterations, **heuristic** rollouts, depth 40 (the default) | **66%** | 31-15-4 |
| 200 iterations, heuristic rollouts, depth 20 | 55% | 23-18-9 |
| 200 iterations, heuristic rollouts, 4 determinizations | 57% | 25-18-7 |
| 400 iterations, heuristic rollouts, depth 40 | 60% | 27-17-6 |

The transposition table was measured separately, on the default settings, over 100 games each (50 pairs, the same seeds; the interval is about +/-10 points):

| Search (200 iterations, heuristic rollouts, depth 40) | Score | W-L-D | Time for 100 games |
|---|---|---|---|
| before: every order of the same moves its own branch | 59% | 54-36-10 | 841 s |
| after: a transposition table | 64% | 58-30-12 | 898 s |

That is five points in the right direction and well inside the noise, at about 7% more time per game (fingerprinting costs about as much as a save). It is a real saving in work done, not yet a measured gain in strength; the earlier table's 66% (50 games) is the same configuration and the same kind of noise.

What this does and does not say: heuristic rollouts are clearly better than uniform ones (random play almost never decides a game within the turn limit, so uniform rollouts mostly return the evaluation function's guess). The four heuristic rows cannot be told apart at this sample size, and doubling the budget did not help, so the next gains are probably not in more iterations but in the shape of the search (a prior from the heuristic to order the moves, widening the choices the legal list offers; fewer equivalent move orders is done, see below). Treat all of it as a first pass: a settings change needs several hundred games to show.
