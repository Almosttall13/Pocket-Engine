# Continuations: how the engine pauses and resumes

Anything the engine has to *wait* for - a player's answer, or something earlier finishing - is a **frame**: a plain-data record on
`GameState.Continuations` (`src/PocketEngine/Continuations/`). Frames hold ids, indexes and flags, never closures or live card
references, so a paused game's remaining work is part of its state: it can be inspected, compared in tests, and serialized
(`ContinuationJson`). `EffectRuntime` (Engine/EffectRuntime.cs) is the only code that knows how to run each kind.

## The pieces

| Piece | Meaning |
|---|---|
| `Awaiting` | the one frame that receives the answer to `GameState.PendingChoice` (null when nothing is pending) |
| `Frames` | work that runs once nothing is awaiting; the last element runs first |
| `Deferred` | frames made by the step that is running now, in the order they must run; moved onto `Frames` when the step ends |

| Frame | What it does |
|---|---|
| `EffectsFrame` | runs an effect list (`EffectListRef`: which card's list) from an index, then a `FollowUp` (discard the Trainer, mark an ability used, deal the attack's damage, end the turn). Carries a `ResolutionSnapshot` (the data part of `ResolutionContext`: choice, results, outcome, weakness, ...) |
| `EffectsFrame` for a Choose option | the effects of the option a player picked ("Choose 1: ① ... ②"): a frame of its own (`EffectListKind.ChooseOption`, `Id` "&lt;index of the Choose&gt;:&lt;option index&gt;"; for an attack `AttackChooseOption` and for an Ability `AbilityChooseOption`, whose `Id` starts with the id of the attack or Ability), deferred when the list that asked is over, ahead of the follow-up. Because it is a frame and not a nested list, an option may itself ask a question |
| `PromotionFrame` | receives the answer to "choose a new Active Pokemon" |
| `PromotionRequestFrame` | a promotion that was needed while another choice was outstanding |
| `AttackOverFrame` | waits below everything an attack does. While it waits, a Knocked Out Active is not replaced, so all of the attack's damage and effects land first; then it asks for the promotions (the attacker's first), then ends the turn. For an attack that is used twice in a row it holds the second use (`Then`) and starts it after the promotions |
| `SecondAttackFrame` | the second use of an attack that is used twice in a row (Mega Kangaskhan ex): its own damage to the opponent's Active Pokemon of now, with a new `AttackOverFrame` below it |
| `KnockoutFrame` | a knockout that has to wait for an earlier choice (`killedByInstanceId`: the attacker whose damage did it, when there was one, so "Knocked Out by this Pokémon's attacks" still works after the wait) |
| `TurnEndFrame` | Pokemon Checkup, end-of-turn reactions, then the next turn |
| `StartTurnFrame` | starts a turn |
| `TriggerOfferFrame` | a triggered ability's moment has come (`onEvolve` / `onBench`): raises the yes/no "confirm" choice and, as its receiver, starts the ability's effects on "yes" |

## The three verbs

* `Defer(frame)` - "do this next". Action handlers use it to start their work; a frame uses it for its own continuation. Frames deferred
  by one step run in the order they were deferred, and ahead of anything older.
* `Suspend(pendingChoice, receiverFrame)` - raise a choice and record which frame gets the answer. One choice at a time.
* `Drain()` - run frames until a choice is outstanding or nothing is left. `PerformAction` calls it after every action; answering a
  choice runs the awaiting frame and then drains.

**Nothing runs while a choice is outstanding.** That is the whole ordering guarantee: work that was meant to wait for a choice cannot be
overtaken by it (the old closure chain could not promise this: two knockouts at the Checkup used to start the next turn before the
second promotion was answered).

## Saving and loading

Because every pending step is a plain-data frame on `GameState.Continuations`, a paused game can be saved and loaded: `RulesEngine.Save()` /
`Load(json)` (see "Saving a game" in `docs/effect-contract.md`). The frames, `PendingChoice`, the choice and card-id counters and the RNG position all
travel in the save, so a game loaded mid-choice asks the same question and, once answered, plays on exactly as the original would have.

## Resume equivalence

(The rules a primitive follows to make this true are the **pause contract** in `docs/effect-contract.md`; `PauseContractTests` checks them for every primitive that declares `MayPause`.)

Resuming must give the same game as never pausing. It does because the frame carries the context's data, the effect that paused re-runs
from the start (every primitive that can pause resolves its choice *before* changing anything, drawing RNG or emitting events), and the
follow-up runs exactly where it would have inline. `ContinuationTests` proves it by serializing a paused game's frames to JSON,
restoring them, and comparing the whole event log with an uninterrupted run.

## Rules for engine code

* If a step might raise a choice (a knockout needs a promotion, an effect pauses), put everything that must happen *after* it in a frame -
  do not keep going inline. `ApplyDamage` already defers a knockout behind a pending choice.
* A new frame is a record in `Continuation.cs` (add a `[JsonDerivedType]`), a case in `Execute`, and nothing else.
* Nested effect lists (`FlipCoins` branches) still cannot pause; that is a separate milestone. They CAN contain damage, and so a knockout: the promotion it needs
  is *held* until the outermost nested list has run to its end (`IEffectHost.BeginNestedEffects` / `EndNestedEffects`, owned by `KnockoutResolver`), then requested like
  any other (during an attack, once the whole attack is over: `AttackOverFrame`). It becomes the pending choice, so whatever follows the effect that held the list (later effects, the attack's follow-up) waits behind it. Inside the list,
  later effects (the second heads of a "for each heads" loop) see the board as it is - no Active for the Pokemon that was just Knocked Out - and simply have nothing to hit.
  A Reaction's `then` and a Stadium's end-of-turn effects run the same way (they too run in the middle of something, with nothing to resume into).
* An effect list stops early only for a choice raised WHILE it runs. A choice that was already open when it started (turn-boundary Reactions run after a Checkup
  knockout has asked for a promotion) is not its to wait for. Top-level lists never start with one open: frames do not run while a choice is outstanding.
