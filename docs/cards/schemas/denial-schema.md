# Denial: "can't" effects

Covers every card whose text says a Pokémon or a player **can't** do something for a while: can't attack, can't retreat, loses
Abilities, can't evolve, can't take Energy from the Energy Zone, can't play Supporters, can't play Items.

## Design decision: one primitive, a `deny` vocabulary

**Denial is one effect family with one primitive, `Denial`; what is forbidden is data (`deny`), not a different effect type.**

| Option | Verdict |
|---|---|
| A primitive per denial (`EnergyDenial`, `RetreatDenial`, ... 7+ types) | Rejected. Every one would repeat the same lifecycle (a tag with a duration, bound to a Pokémon or player), the same validation, the same passive form and the same storage. They differ only in *which action the engine refuses*. |
| A family per card/effect | Rejected for the same reason - there is no behaviour that differs, only the name of the action. |
| **One `Denial` primitive + a registry of denial kinds** | **Chosen.** The per-kind engineering is a single legality question at the one place the action happens. |

A *kind* is a name, who it binds, and whether a coin gate is allowed (`DenialKinds`). Adding a kind is **two small steps and no new
primitive**: register it, then ask `Denials.Check` / `Denials.CheckPlayer` where the action is performed and where legal actions are
generated. (Trainer kinds are enforced by name already: `supporter`, `item`, `tool` and `stadium` are all registered, and a Stadium or Tool is refused by the same one check.)

### Relationship to Prevention

"Can't" comes in two flavours that are enforced at different places, so they are different primitives:

| | Prevention (`DamagePrevention`, `EffectPrevention`) | Denial |
|---|---|---|
| Says | an opponent's attack **can't land** on this Pokémon | a Pokémon / player **can't take** an action |
| Enforced at | the point an effect resolves its target (`ResolveSingleTarget`) | the point an action is performed / offered (`RulesEngine`) |
| Regice shrugs it off? | - | Pokémon-bound denial: yes (it is an effect done *to* the Pokémon). Player-bound denial: no (a player is not a Pokémon). |

## Shape

```json
{
  "type": "Denial",
  "deny": "attack" | "retreat" | "abilities" | "evolve" | "attachEnergyFromZone" | "supporter" | "item" | "tool" | "stadium" | "healing" | "specialCondition" | "weakness",
  "target": "<selector>",
  "duration": "opponentNextTurn" | "yourNextTurn" | "thisTurn" | "permanent" | "untilLeavesActive",
  "scope": { "position": "active" | "bench", "filter": { "stage": "basic" } },   // optional
  "gate": "coinFlip",                                                              // optional, kind must allow it
  "binding": "instance" | "team" | "global",                                       // passive abilities only
  "condition": [ ... ]                                                              // honoured, like DamageModifier
}
```

- **Pokémon-bound kinds** (`attack`, `retreat`, `abilities`, `healing`, `specialCondition`, `weakness`): `target` is an ordinary Pokémon target. The tag lives on that Pokémon
  (`CardInstance.Denials`), so it follows the *Pokémon*, not the slot.
- **Player-bound kinds** (`evolve`, `attachEnergyFromZone`, `supporter`, `item`, `tool`, `stadium`): `target` names a **side** with the keywords Draw and
  team modifiers already use - `allOpponent` is your opponent. The tag lives on the player (`PlayerState.Denials`).
- `scope` narrows *which Pokémon the denial concerns* (Aerodactyl: their **Active**; Ninetales: Energy to their **Active**). It is meaningless
  on a tag already attached to one Pokémon, and the loader says so.
- `duration` is required (outside a passive ability): omitted it would silently mean "this turn". `instant` is rejected.
  `yourNextTurn` = the turn after the opponent's reply (Leafon). `untilLeavesActive` ends when the Pokémon leaves the Active Spot (Budew) and
  is only accepted by primitives that run that lifecycle hook.
- `gate: "coinFlip"` (attack only): the attack may be *tried*; a coin is flipped at that moment and tails stops it (Weezing). It is offered as a legal
  action. This is separate from `FlipCoins`, which resolves now, when the card is played.

## The cards

| Card | Effect |
|---|---|
| Vulpix (flip, heads) / Omastar | `Denial attack`, `target: activeOpponent`, `opponentNextTurn` |
| Weezing | same + `gate: coinFlip` |
| Leafon | `Denial attack`, `target: self`, `yourNextTurn` |
| Arbok / Galvantula | `Denial retreat`, `activeOpponent`, `opponentNextTurn` |
| Budew | `Denial abilities`, `activeOpponent`, `untilLeavesActive` |
| Psyduck / Gengar | `Denial supporter`, `allOpponent`, `opponentNextTurn` |
| Vikavolt / Chingling | `Denial item`, `allOpponent`, `opponentNextTurn` (Fossils are Items, so they are blocked too) |
| Alolan Ninetales | `Denial attachEnergyFromZone`, `allOpponent`, `scope.position: active`, `opponentNextTurn` |
| **Passive:** Aerodactyl | `usage: passive` → `Denial evolve`, `target: allOpponent`, `scope.position: active` |
| **Passive:** Alolan Muk | `usage: passive` → `Denial abilities`, `binding: global`, `scope.filter.stage: basic` |
| Flutter Mane ex | four `Denial`s, `item`, `supporter`, `tool`, `stadium`, each `allOpponent`, `opponentNextTurn` (the text lists all four Trainer kinds) |
| **Timed:** Steelix, Mega Steelix ex | `Denial weakness`, `target: self`, `duration: opponentNextTurn`: "during your opponent's next turn, this Pokémon has no Weakness". Asked once, when an attack is declared against it (AttackResolver), so the Weakness bonus is simply not created. Mega Steelix ex adds a `DamageModifier` incoming -20 for the same window |
| **Passive:** Claydol | `usage: passive` → `Denial healing`, `binding: global` (no `target`): no Pokémon on either side can be healed while it is in play. Blocks `Heal` (single and multi-target); moving damage is not healing and is unaffected |
| Regice | `usage: passive` → `EffectPrevention` (existing) |
| Piloswine / Mamoswine | `usage: passive` → `DamageModifier` incoming `-20` / `-30`, `condition: activeOpponent type fire/water` (existing) |

## Behaviour worth knowing

- **Energy Zone denial covers every route**: the once-a-turn attach *and* effects with `source: energyZone` (Misty, Meltan). Energy from the
  discard pile or another Pokémon is not "from the Energy Zone".
- **Ability denial switches off both** activation and passive effects, so Budew on a Cloyster removes Shell Armor. Order matters: a Denial is an
  *effect*, applied after the attack's damage, so Budew's own hit is still reduced.
- **Ability denial can't depend on itself.** A Pokémon's abilities are off if a *tag* says so or another Pokémon's passive ability-denial reaches it;
  a passive ability-denial is switched off only by a *tag*, never by another passive one. This terminates, and gives the right answer for real cards
  (Alolan Muk is Stage 1, so its Basic-only denial never reaches itself). Two passive ability-denials do not cancel each other.
- **Where legal actions come from**: a denied action is not offered and is rejected with `RuleViolation` naming the kind; the log gets
  `DenialApplied` / `ActionDenied` / `AttackGateCheck` / `AttackFailedDenial`.
- A Denial on the attacker or the acting player is never exempt (Leafon binds Leafon).

## Not done / open

- `Confused` and Weezing's gate are both "flip before attacking". They are separate code paths (Confusion is a status condition); consolidating them
  is possible but was not needed.
- The targeting schema has no "player" entity, so player-bound denials borrow the side keywords. A future `{ "type": "opponent" }` reference
  would be cleaner.
- Only `evolve` via `EvolvePokemonAction` is gated; if Rare Candy-style cards arrive they must ask `Denials.CheckPlayer(..., "evolve", ...)` too.
