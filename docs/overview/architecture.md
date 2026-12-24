# Architecture

The engine is one facade and a handful of parts. Three principles say how they fit together; each is enforced by a test, not only by this page.

## The three principles

1. **The facade owns the public action boundary, not the game's mechanics.**
   `RulesEngine` is where an action enters (`PerformAction`), where it is admitted or refused, where a failure becomes a fault, and where saving and loading live. What an action *does* belongs to a part.
   Enforced by: the refusal contract scans (`RuleViolation` only from admission code), the fault-boundary tests (a failed resolution or an unsound game stops the engine), and the parity goldens (refusals, event order).
   *Today the facade still contains setup, the Basic / evolve / attach hand actions and retreat as partial files. They are named owners in the table below, and are extracted when a family gets its own rules or a second caller, not before. Trainers (one Supporter and one Stadium a turn, Tools, Fossils, Stadium replacement) and abilities (activated, Stadium and triggered) did, and are now `TrainerResolver` and `AbilityResolver`.*

2. **Every important state transition has one canonical owner.**
   The table below says who may write each. A source scan (`OwnershipTests`) fails the build when a transition is written from anywhere else. To move a transition, change the owner here, in `OwnershipTests.Rules` and in the code, together.

3. **Components depend on the capabilities they need, not the entire engine.**
   Parts take small interfaces (`Ports.cs`) in their constructors. `EngineContext` is the composition root: it builds the parts, decides who provides which capability and wires the runtime's handlers; only the facade holds it. Effect code sees `IEffectHost`, never `RulesEngine`.

## The parts

| Part | Owns | Depends on (capabilities) |
|---|---|---|
| `RulesEngine` (facade) | the action boundary, fault state, invariants, save / load, setup, Basic / evolve / attach, retreat | the composition root |
| `Legality` / `ActionGenerator` | what is legal (one set of predicates for admission and for offering actions) | ruleset, cards |
| `AdmissionChecks` | turning a legality answer into a refusal | state, `Legality` |
| `EffectRuntime` | pausing and resuming: `Defer` / `Suspend` / `Drain`, the frame stack, raising a `PendingChoice` | state, cards, events, rng, context factory. It knows no other part: frames and follow-ups are registered by their owners |
| `ChoiceManager` | admitting and applying a player's answer, choice numbering | state, `IWorkScheduler`, `IFrameRunner` |
| `KnockoutResolver` | damage, knockouts, points, promotion, who is on the board | state, ruleset, cards, `IWorkScheduler`, `IChoiceIds`, `IGameEnd` |
| `GameEndResolver` | deciding and finishing the game: wins, draws, the empty-deck loss | state, ruleset, events |
| `TurnManager` | turn start / end, the Checkup, drawing | state, ruleset, `IWorkScheduler`, `IDamageSink`, `IGameEnd` |
| `TrainerResolver` | playing Trainer cards: Items, Supporters, Tools, Stadiums, Fossils | state, ruleset, cards, `IWorkScheduler`, `IEffectHost`, `AdmissionChecks` |
| `AbilityResolver` | activated, Stadium and triggered abilities (the trigger offer and its yes / no question) | state, cards, `IWorkScheduler`, `IChoiceIds`, `IEffectHost`, `AdmissionChecks` |
| `AttackResolver` | attacking | state, ruleset, cards, `IWorkScheduler`, `ITurnFlow`, `IDamageSink`, `IPromotions`, `IGameEnd`, `AdmissionChecks` |

## Transition owners

Enforced by `OwnershipTests` (file level, comments ignored).

| Transition | Owner | Who else may write it |
|---|---|---|
| The game finishes (`Status = Finished`), winner, win reason (a concede included: `GameEndResolver.Concede`) | `GameEndResolver` | nobody |
| A player's Energy Preview is rolled or changed (`PlayerState.EnergyPreview`) | `EnergyZone` (`Engine/EnergyZone.cs`): `TurnManager` (generating), `RulesEngine.Setup` (the first roll) and the Porygon-Z / Rainbow Cave effects all call it | nobody |
| Other status changes (`Setup`, `InProgress`) | `RulesEngine.Setup.cs` | nobody |
| Points | `KnockoutResolver` | nobody |
| A choice is raised or cleared (`PendingChoice`) | `EffectRuntime` raises; `ChoiceManager` clears on the answer | `GameEndResolver` clears when the game ends |
| The frame awaiting an answer (`Awaiting`) | `EffectRuntime` sets; `ChoiceManager` clears | `ContinuationStack` itself |
| Frames queued or dropped | `EffectRuntime` | `GameEndResolver` clears them when the game ends |
| Active player, turn number, turns taken | `TurnManager` | nobody |
| Turn phase | `TurnManager` | `AttackResolver` (to `Attack`) |
| A card enters a hand (the hand limit `hand.maxSize` is applied there) | `PlayerState.AddToHand` (`Model/GameState.cs`): draws, searches, `LookAtDeck`, a bounce, a Devolve and a created card all call it | nobody |
| A rental card is kept out of a deck (`rental.handToDeck`) | `CardEffects.RentalGoesToDiscardInstead`: `ShuffleIntoDeck` and `ShuffleHandIntoDeck` both ask it; enforced by `OwnershipTests` |
| A Pokemon enters, leaves or swaps a slot (Active / Bench) | `KnockoutResolver` (knockout, removal, promotion); `RulesEngine.Setup` (setup); `RulesEngine.HandActions` (playing a Basic); `TrainerResolver` (a Fossil onto the Bench); `RulesEngine.Retreat` (retreat) | `CardEffects` (an effect that puts a Pokemon from the deck onto the Bench): a documented exception |

## Rules of thumb

- Extract only when there is a clear owner: a family with its own rules or a second caller. A tiny class made to shrink `RulesEngine` is not an owner.
- A part asks for a capability (a new method on an interface in `Ports.cs`) rather than for another part. If two parts need each other, one of them is probably doing the other's job.
- A part never keeps its own copy of the game: it reads it through `IGameStateSource`, because `StartGame` and `Load` replace it.
- Nothing in resolution refuses (see `refusal-contract.md`); nothing mutates in admission.

## The boundary: what the outside world can see and call

- **One thing at a time.** Event listeners run synchronously, in the middle of an action. While the engine is changing the game (an action, `StartGame`, `Load`), a call to `PerformAction`, `StartGame`, `Save` or `Load` is refused with an `InvalidOperationException`; a listener may read (`ViewFor`, `WouldAdmit`, `GenerateLegalActions`) but acts, saves or loads only after `PerformAction` has returned.
- **Hidden information for a search.** A `GameView` is what a player may see, but it cannot be turned back into a game (it has no turn flags, effect tags or paused effects), and a search has to play what-if games. So the sampling is done on the engine's side: `Determinizer(engine, viewerId).Sample(rng)` forks the game and re-deals only the hidden zones from what the viewer may know (the table, the sizes of the hidden zones, the deck lists, and what the viewer was shown, learned from `RulesEngine.Observe(viewerId, ...)`, which delivers events as that player may see them), with a random stream of its own. A searching agent receives these samples and never the real hidden cards or dice. `DeterminizerTests` enforce it. See agents-and-replay.md, "The search player".
- **Threads.** One engine is one game on **one thread at a time**; it is not a thread-safe object and does not pretend to be. What is shared between engines is read-only: the `CardDatabase` (and its `Registries`) and the `Ruleset`. So parallel work - a search, rollouts, a batch of simulations - gives each thread its own engine, a `Fork()` or a game of its own, over the same cards (any number of threads may `Fork()` the same idle engine at once: a fork only reads; what is refused is a fork, a read or an action while another thread is changing the game, and an action while another thread is forking it); nothing else is needed, and the engine keeps no global game state (the only statics are caches and counters: the event-shape cache and the target-keyword cache are locked or concurrent, the hand-built card id counter is atomic, `Reactions`' nesting depth is per thread). A thread that breaks the rule is told so: while one thread is changing a game (an action, `StartGame`, `Load`), any call from ANOTHER thread - a read such as `ViewFor` included, which would see the game half-done - throws `InvalidOperationException`. Once the action has returned, a different thread may use the engine (an async agent's continuation does); two at once may not. Enforced by `ParallelSafetyTests`: forks played on many threads end exactly as the same forks played one after another, the shared cards and rules come out unchanged, and a planted shared RNG or an unguarded read fails them. The guard is a check on overlapping calls, not a lock: a call that begins in the instant before another thread's action begins is not caught, so the rule is the design and the guard is its alarm. Measured (2 cores, whole games over one shared database): 1.8 times the decisions per second on 2 threads.
- **Read-only views.** The live `GameState` is internal. `RulesEngine.ViewFor(viewerId)` returns a `GameView`, a snapshot for one viewer (every part of it a copy - its `StadiumView` too): own hand but only the size of the opponent's, no deck contents for anyone (only `ViewFor(null)`, the whole table for hosts, tests and replays), and an opponent's opening board face down until both are placed. A view is typed for the client that reads it: Energy is `EnergyType`, Special Conditions are `StatusCondition`, and the kind of a pending choice is a `ChoiceKind` (`TypedViewTests` fails for a kind the engine can raise that the enum lacks); it serializes to JSON with those as words (`ActionJson.Options`). `StartGame` returns nothing, and `PerformAction`'s `StateTransition` carries only the submitter's own view and events (`ResultingState`, `Events`); everyone else is served through `ViewFor(id)` and `EventBus.GetLogFor(id)`, so forwarding a result as-is cannot leak the opponent's hand, deck or draws.
- **Copying a game.** `RulesEngine.Fork()` returns an independent engine at the same point (state, RNG position, invariant history, settings; fresh event bus unless one is given) for looking ahead, undo and fuzzing; it costs a `GameState.Clone()`, about 50 times less than `Save` + `Load`. The copy shares nothing editable with the original: the tags, the pending choice and the frames' plain data are shared because they are never edited after they are built, and everything else is copied by hand. A new list, set, dictionary or card-holding field on `GameState`, `PlayerState`, `CardInstance` or `StadiumInPlay` must be copied in its `Clone()` and added to `ForkTests.Editable`; the tests fail until it is. Not callable from an event listener (like `Save`), nor from a faulted engine. `IRandomProvider.Fork()` gives the copy its own stream at the same position.
- **Effect-host capabilities** (`SwitchActive`, `RemovePokemonFromBoard`, `EnergyAttachedFromZone`, `ToolAttached`, `NextChoiceContextId`, ...) are explicit `IEffectHost` implementations: effects get them, callers of the facade do not.
- **Hidden information in events.** Events that carry it have an `audience` and a `redact` list (`EventRedaction`): `CardDrawn` (which card), `SearchResolved` (what was found; `count` stays visible), `SetupPlacement` (the placement; `benchCount` stays), `ChoicePending` and `TargetsSelected`. `GameEvent.ProjectFor(viewer)` / `EventBus.GetLogFor(viewer)` apply it. `BoardRevealed` carries both placements once both are in. Instance ids are handed out after a shuffle of the deck list, and the deck is shuffled again, so an id says nothing about the card or its position.
- **Order.** The Checkup (status damage, recovery coins, end-of-turn reactions) runs in `TurnOrder`, never in storage order: the coin sequence depends on it.
- **Attack damage** goes to the Pokemon pinned as the Defending Pokemon when the attack was declared and is credited to the attacker pinned then; an effect that moves either does not redirect the hit.
