# Save format (schema v5)

`RulesEngine.Save()` writes `{ Version, Compatibility, State, RngState }`. `Save()` is a **pure read**: it serializes exactly what is there and changes nothing (not the game, the card register, the invariant monitor or the RNG).

The writer uses generated JSON metadata with the existing converters and byte-for-byte reflection parity checks. The reader retains its established reflection contracts and default-value behavior. This is an implementation change, with no schema/version or recorded-state hash change. New converters that delegate serialization to another type must include that nested contract in the write context; localized labels and selected-target arrays have explicit registrations. The context is nested under the partial `CardInstance` solely to preserve access to its private JSON constructor. Its writer-only options avoid init-only constructor binding for `EffectCondition`; they must not be reused for reading saves.

| Field | Meaning |
|---|---|
| `Version` | Save schema version (currently 5). Any other version is refused by name: v1 predates compatibility metadata; v2 identified cards by definition only (no instance-level register); v3 kept the cards under a Pokemon and its attached Tools as parallel lists of keys and ids; v4 kept the Bench as a list without gaps. |
| `Compatibility.Ruleset` | ruleset id + content hash |
| `Compatibility.CardDatabase` | card database id (sets and versions) + content hash of every definition |
| `Compatibility.Rng` | RNG algorithm name + version |
| `State` | the whole game: zones, pending choice, continuations, counters, `Scenario` flag, per player: `CardRegister` (`[{InstanceId, DefinitionKey}]`), `Points`, `PointsConceded`; per card: `Under` (the cards underneath, each `{InstanceId, DefinitionKey}`, bottom first; the bottom one is the Pokemon's own id), `TopCardId` (the id of the card on top) and `AttachedTools` (each `{InstanceId, DefinitionKey}`), and `StatusConditions` (always in declaration order: asleep, burned, confused, paralyzed, poisoned) |

`Load` vets a save **before touching the engine**: compatibility (every difference is reported at once, `SaveIncompatibleException`) -> invariants (always, even if `VerifyInvariants` is off; frames, card register, points) -> RNG restore. A refused load leaves the current game exactly as it was. A successful load clears an `EngineFault`. `SaveHeader.Read(json)` reads version/compatibility/gameId/status/scenario without an engine.

A scenario whose table was edited by hand and not re-baselined saves exactly that, and `Load` refuses it as unsound: call `RebaselineInvariants()` first when the edit is meant.

Optional fields, written only when set (older saves load without them): per player `EnergyPreview` (the type the Energy Zone generates next, under a ruleset with `turn.energyPreview`; an older save has none) and `NextEnergyOverride` (Porygon-Z's changed next Energy, used only when there is no preview) and `NextCoinHeadsTurn` (Will) and `RentalRegister` (the rental cards made by `CreateCard`, as `(instanceId, definitionKey)`; absent when none were made) and `TakenCards` / `GivenAwayCardIds` (a card that changed player, Team Rocket's Thieving Machine: the taker lists it in `TakenCards` as `(instanceId, definitionKey)`, its first owner lists the id in `GivenAwayCardIds`; each stays in its first owner's `CardRegister`; both absent until a card is taken); per Pokémon `AsleepRecoveryCoins` (the number of coins Jigglypuff's Asleep flips at Checkup, omitted when 0) and `PoisonDamage` (the Pokémon's own Poison amount from Mega Victreebel ex's Noxious Acid, omitted when 0, which means the ruleset's); in a paused effect's `Outcome`: `CopiedCardKey` (a Supporter being copied), `CopiedFromKey` / `CopiedAttackId` (an attack being copied) and `PendingCoins` (the coins already flipped while the player decides whether to flip again).

History counters (all written only when set; older saves load without them): per Pokémon `AttacksUsed` and `DamagedByAttackOnTurn`; per player `KnockedOutCount`, `KnockedOutByAttackOnTurn` / `KnockedOutByAttackTypes`, `PointsGainedTurn` / `PointsGainedOnThatTurn`, and `AttackUseTurns` (attack English name, lower case, to the turn numbers it was declared on). Per player `RerollAbilitiesUsedThisTurn`: the ids of the flip-again Abilities (CoinReroll, such as Luxury Coin) used this turn, so a second copy cannot offer another re-flip; cleared when that player's turn starts.

Stadiums: the Stadium in play has an optional `AbilityUsedOnTurn` (player id to the turn number of that player's last use of its ability); absent until someone uses it, and gone when the Stadium is replaced. Continuation frames can now name effect list kind `StadiumAbility` and follow-up `MarkStadiumUsed`.

An outgoing damage modifier tag can store `AppliesToBench` for effects such as Lorelei. Saves omit the field when it is false.

## Additions for `Choose` (mode choices)

Three additive members, none of which changes `Version` or the ruleset hash: `PendingChoice.OptionLabels` (the texts of a `mode` choice's options; omitted from the save when null, so every older save loads unchanged), `AttackOutcome.ChosenOption` inside a frame's resolution snapshot (omitted when null; set between the answer to a `mode` question and the end of the effect list that asked), and the effect-list kind `ChooseOption` (`Id` "&lt;index of the Choose&gt;:&lt;option index&gt;", rebuilt from the card, like `ReactionThen`). `TrainerChooseTests` saves mid-question and mid-option, loads, answers and compares the whole save with an uninterrupted run.

## Additions for the promotion after an attack

One additive member, which changes neither `Version` nor the ruleset hash: the frame kind `attackOver` (a player id), waiting in a game saved in the middle of an attack. A save made in the middle of an attack before it existed has none and finishes that attack in the old order. A recording is replayed under the current rules, so one in which an attack Knocked Out the Active and went on may no longer replay.

## Additions for `ReturnTrainerToHand`

One additive member, which changes neither `Version` nor the ruleset hash: `AttackOutcome.TrainerToHand` inside a frame's resolution snapshot (omitted when null, so every older save loads unchanged; set when the effect runs, read by the Trainer's follow-up when the card's effects are over). No new frame kind, follow-up kind or event field is saved. The event `TrainerReturnedToHand` is new in the event log only. `TrainerLuckyIcePopTests` saves at the re-flip question (Gholdengo) before the flag is set, and `ContinuationMatrixTests` round-trips a snapshot with the flag set.

## Additions for `ExtraRandomPick`

One additive member, which changes neither `Version` nor the ruleset hash: `PlayerState.TeamExtraPicks`, a list of timed tags (`AttackId`, `Amount`, `ValidAtTurnNumber`) left by Drayden. It is written only while the list is not empty, so every older save loads unchanged and a game that never plays Drayden saves byte-for-byte as before. A loaded save's tags are re-checked by `SavedTagValidator` (a tag needs an attack and 1 or more extra picks). A tag is never removed: it simply stops counting after its turn, like every other timed tag.

## Additions for spot Reactions

One additive member, which changes neither `Version` nor the ruleset hash: `PlayerState.SpotReactions`, the timed Reactions left on one of the player's spots (`anchor: "spot"`: Meowscarada ex, Armaldo). Each holds the Reaction effect itself, its lifetime (`Lifetime`, a timed tag), the spot (`Position` "active" or "bench", and `BenchIndex`), the player who left it (`SourcePlayerId`) and the Pokemon whose attack did (`SourceInstanceId`, which may since have left play). It is written only while the list is not empty, so every older save loads unchanged and a game without a spot Reaction saves byte-for-byte as before. A loaded save's tags are re-checked by `SavedTagValidator` (a known position, a known player, and the same effect checks a card gets). A tag is dropped once its turn has passed, the next time a turn-boundary event is announced. The events `SpotMarked` and `SpotReactionTriggered` are new in the event log only.

## The Bench by slot (version 5)

`PlayerState.Bench` is a `BenchSlots`: numbered slots, counted from 0, that keep their place. A Pokemon goes into the slot it was played into (`PlayBasicPokemonAction.BenchSlot`, `PlayTrainerAction.BenchSlot` for a Fossil) or, when no slot is named (an effect that puts a Pokemon onto the Bench, the opening placement), the first empty one. A Pokemon that leaves the Bench leaves a gap; a retreat or switch trades places, so the Pokemon leaving the Active Spot takes the slot of the one coming in. The save writes the Bench as one array in slot order with `null` for each gap before the last Pokemon (`[a, null, b]`), so a Bench without gaps looks exactly as it did in version 4; the shape still changed (an older engine cannot read a gap), which is why the version moved to 5. `SpotReactionTag.BenchIndex` is the slot. The invariants refuse a Pokemon past the ruleset's last slot. The state fingerprint ignores which slot a Pokemon is in unless a reaction waits on a Bench spot.

Win reasons are written as words (`points`, `no_pokemon_to_promote`, `deck_empty`, `turn_limit`, `concede`). `concede` was added without a version change: it only appears in a game that a player gave up, and no older save holds one.
