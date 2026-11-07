# Save format (schema v4)

`RulesEngine.Save()` writes `{ Version, Compatibility, State, RngState }`. `Save()` is a **pure read**: it serializes exactly what is there and changes nothing (not the game, the card register, the invariant monitor or the RNG).

| Field | Meaning |
|---|---|
| `Version` | Save schema version (currently 4). Any other version is refused by name: v1 predates compatibility metadata; v2 identified cards by definition only (no instance-level register); v3 kept the cards under a Pokemon and its attached Tools as parallel lists of keys and ids. |
| `Compatibility.Ruleset` | ruleset id + content hash |
| `Compatibility.CardDatabase` | card database id (sets and versions) + content hash of every definition |
| `Compatibility.Rng` | RNG algorithm name + version |
| `State` | the whole game: zones, pending choice, continuations, counters, `Scenario` flag, per player: `CardRegister` (`[{InstanceId, DefinitionKey}]`), `Points`, `PointsConceded`; per card: `Under` (the cards underneath, each `{InstanceId, DefinitionKey}`, bottom first; the bottom one is the Pokemon's own id), `TopCardId` (the id of the card on top) and `AttachedTools` (each `{InstanceId, DefinitionKey}`), and `StatusConditions` (always in declaration order: asleep, burned, confused, paralyzed, poisoned) |

`Load` vets a save **before touching the engine**: compatibility (every difference is reported at once, `SaveIncompatibleException`) -> invariants (always, even if `VerifyInvariants` is off; frames, card register, points) -> RNG restore. A refused load leaves the current game exactly as it was. A successful load clears an `EngineFault`. `SaveHeader.Read(json)` reads version/compatibility/gameId/status/scenario without an engine.

A scenario whose table was edited by hand and not re-baselined saves exactly that, and `Load` refuses it as unsound: call `RebaselineInvariants()` first when the edit is meant.

Optional fields, written only when set (older saves load without them): per player `NextEnergyOverride` (Porygon-Z's changed next Energy) and `NextCoinHeadsTurn` (Will) and `RentalRegister` (the rental cards made by `CreateCard`, as `(instanceId, definitionKey)`; absent when none were made); per Pokémon `AsleepRecoveryCoins` (the number of coins Jigglypuff's Asleep flips at Checkup, omitted when 0); in a paused effect's `Outcome`: `CopiedCardKey` (a Supporter being copied), `CopiedFromKey` / `CopiedAttackId` (an attack being copied) and `PendingCoins` (the coins already flipped while the player decides whether to flip again).

History counters (all written only when set; older saves load without them): per Pokémon `AttacksUsed` and `DamagedByAttackOnTurn`; per player `KnockedOutCount`, `KnockedOutByAttackOnTurn` / `KnockedOutByAttackTypes`, `PointsGainedTurn` / `PointsGainedOnThatTurn`, and `AttackUseTurns` (attack English name, lower case, to the turn numbers it was declared on).

Stadiums: the Stadium in play has an optional `AbilityUsedOnTurn` (player id to the turn number of that player's last use of its ability); absent until someone uses it, and gone when the Stadium is replaced. Continuation frames can now name effect list kind `StadiumAbility` and follow-up `MarkStadiumUsed`.
