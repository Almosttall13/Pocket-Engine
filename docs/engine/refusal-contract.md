# The refusal contract

## What is guaranteed (enforced by the engine)

`RulesEngine.PerformAction` handles every action in two phases that never mix:

| Phase | Code | May do | May raise |
|---|---|---|---|
| **Admission** | `Admit` -> `AdmitPlayTrainer`, `AdmitAttack`, ... (and `CheckActing`, `ChoiceResolver.Check`) | read the game | nothing: it **returns** a `Refusal?` (null = admitted) |
| **Throwing** | `PerformAction` | - | `RuleViolation`, made from the `Refusal` admission returned (`Refusal.ToException()`) - the only place it exists |
| **Resolution** | `Resolve` -> `ApplyPlayTrainer`, ..., then the continuation frames and every effect primitive | change the game | nothing deliberate: any exception is an `EngineFault` |

* A **refusal** (`RuleViolation`) therefore happens before anything has changed. The game, events, RNG and counters are exactly as they were.
* If anything fails **after** resolution has begun - a bug in a primitive, a card the loader should have rejected, even a `RuleViolation` thrown by mistake - the exception is wrapped in `EngineFault` (original as `InnerException`). The game may be half-changed, so the engine **refuses every further action** (`IsFaulted`) until `StartGame` or `Load` replaces the game. It is never reported as "your move was illegal".
* An **invariant failure** (`VerifyInvariants` on) faults the engine the same way: the game after an action is unsound, or an admission changed something. `InvariantViolation` is still thrown, then `IsFaulted` is true and every further `PerformAction` throws `EngineFault`; `WouldAdmit` is false, `GenerateLegalActions` is empty and `Save()` is refused (a damaged game must not become a save). `CheckInvariants()` stays callable for diagnosis (the live state is internal; `ViewFor(null)` shows the whole table). `Load`/`StartGame` recover. With `VerifyInvariants` off nothing is checked, so nothing faults on this path.
* Each `Apply*` method may assume its `Admit*` passed. Choice answers are validated in admission (`AdmitSubmitChoice`) before the frame that asked is resumed.
* No transaction machinery is involved: there is no rollback. Legality is simply decided first, and a failure after that is loud and terminal.
* The enforcement does not depend on `VerifyInvariants`.

A source-scan test (`Refusal contract: RuleViolation is constructed only by admission code`) fails the build if `new RuleViolation(` appears anywhere but `Refusal.ToException`, `Admit*`/`Assert*`/`RequireActingPlayer`/`StartGame`/`StartGameState` in the engine (`RulesEngine.*.cs` and its parts: `AttackResolver`, `TurnManager`, `KnockoutResolver`, `ChoiceManager`, `AdmissionChecks`), `ChoiceResolver`, or `SetupValidation`.

## One question, asked of everyone

`Admit(action)` is the single legality question. `PerformAction` asks it and throws the answer; `WouldAdmit` asks it and reports; the **action generator** is `candidates ∩ Admit` - it enumerates what a player might try and keeps exactly what `Admit` accepts - so what is offered can never drift from what is allowed. A test checks both directions at every step of seeded real games: every generated action is admitted, and every candidate is generated if and only if it is admitted. A `ChoiceResponse` must name the choice it answers (`ContextId` is required; a mismatch is `CHOICE_CONTEXT_MISMATCH`).

## What is verified, not guaranteed (diagnostic)

That an `Admit*` method really **reads only** - that it does not mutate before refusing - is a property of its code, not something the language can enforce. With `VerifyInvariants` on, `RefusalAudit` snapshots state, RNG, event count and counters before the action and fails with an `InvariantViolation` if a refused action changed any of them. Admission calls into effect code in one place (`EffectRegistry.CanResolve` on the engine's own `Registries`, "can this do anything right now?"); a primitive that mutates there is exactly what the audit catches (tested by leaking on purpose).

## `VerifyInvariants`

`VerifyInvariants = false` turns off **diagnostics only** (after-action soundness checks, the card-count history, the refusal audit). It does not change legality, outcomes, events or RNG, and it does not weaken validation of outside data: `StartGame` and `Load` always validate. A game played with it on and off is identical, move for move (tested).

## Refusal codes a client explains

A refusal's `Code` is stable and culture-free; its `Message` is an English diagnostic. The refusals a player meets on their own cards carry their own codes, so a client can put the reason in its words: `NOT_YOUR_TURN`, `NOT_ACTION_PHASE`, `FIRST_TURN_NO_ATTACK`, `ASLEEP_OR_PARALYZED`, `DENIED`, `NOT_ENOUGH_ENERGY`, `NO_VALID_TARGET`, `ALREADY_RETREATED`, `CANNOT_RETREAT`, `RETREAT_TARGET`, `RETREAT_COST`, `ABILITY_USED` and `CONDITION_NOT_MET`. Anything else is still `RULE_VIOLATION` or its own code.

`RulesEngine.UnavailableMoves(player)` asks admission about every printed attack and ability on the player's own Pokémon in play (and the Stadium's), every attack their Active may use from a card it evolved from (Celebi's Time Recall, Memory Light: `UnavailableMove.FromCardKey` names that card), and their Active's retreat, and lists those it refuses, each with the code (a retreat with nobody on the Bench is `RETREAT_NO_BENCH`). The presentation gives such an attack a row of its own, `attack:<card>/<id>` (`CardRowPresentation.AttackRowId`), listed in `CardFacePresentation.GrantedAttacks` with its live values from `AttackValuesView.FromCardKey`, so its offer and its refusal never land on an own attack's row. `RulesEngine.RetreatPayments(player)` lists every distinct way the Active can pay its retreat cost, the generator's canonical payment first. The legal-action generator still names one payment per retreat, so agents and search are unchanged; the App's human seat offers one retreat per way to pay, each admitted, so the player picks which Energy to discard.

`RulesEngine.FirstTurnLimits()` lists what the ruleset does not let the player whose turn it is do on this turn because it is a first turn, each with a stable code: `FIRST_TURN_NO_ENERGY` (`turn.firstTurnGeneratesEnergy`), `FIRST_TURN_NO_DRAW` (`turn.firstPlayerDrawsOnFirstTurn`), `FIRST_TURN_NO_ATTACK` (`turn.firstPlayerCanAttack`, also attack admission's refusal code) and `FIRST_TURN_NO_EVOLVE` (`turn.canEvolveOnOwnFirstTurn`, counted per player). The Energy Zone, the draw, attack admission and evolving read the same checks (`FirstTurnLimits` in the engine), so the list always matches what the engine does. `GameView.TurnLimits` carries it to every seat, and the presentation as `TurnPresentation.FirstTurnLimits`.
