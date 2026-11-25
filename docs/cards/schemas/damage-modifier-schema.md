# Damage Modifier Effect Schema

Covers taxonomy categories 1–5 (flat and conditional outgoing/incoming modifiers)
under one effect type: `DamageModifier`. Categories 6–8 get their own types
(see bottom) because they aren't just "add/subtract a number."

## Core shape

```json
{
  "type": "DamageModifier",
  "direction": "outgoing" | "incoming",
  "binding": "instance" | "team" | "global",
  "target": "<selector>",
  "amount": <signed integer>,
  "duration": "<duration>",
  "condition": [ <predicate>, ... ]   // optional, ANDed
}
```

### `direction`
- `outgoing` — changes damage the subject *deals* when attacking.
- `incoming` — changes damage the subject *receives* when attacked.

### `appliesToBench` (optional, stored outgoing modifiers)

Set `appliesToBench: true` for a modifier such as Lorelei's that adds damage to each opposing Pokémon an attack hits. Outgoing modifiers default to the opponent's Active. A Bench hit keeps its own damage and immunity rules. The modifier applies only when the attack already deals damage to that target.

### `binding` — this is the field that fixes the Cubone bug
- `instance` — the effect resolves `target` to one concrete Pokémon
  **once**, at the moment the effect is applied, and attaches to that
  card object. If that Pokémon retreats to the bench, the marker goes
  with it — it does **not** transfer to whatever replaces it in the
  slot. This is what a "debuff the current opponent's Active" attack
  needs.
- `team` — re-evaluated live as "whichever Pokémon of this player is
  relevant right now" (usually whoever is Active when they attack).
  No specific object is tagged. This is what Giovanni needs: it
  doesn't matter which of your Pokémon attacks this turn, they all
  get +10.
- `global` — same idea as `team` but for both players (stadiums).

### `target`
Selector resolved against `binding`: `self`, `activeSelf`,
`activeOpponent`, `allSelf`, `allOpponent`, `benchSelf`, `benchOpponent`, etc.

### `binding: "opponent"` and a passive's `appliesWhen`
A passive effect normally reaches the holder (`instance`), the holder's team (`team`) or everyone (`global`). `opponent` reaches the Pokémon of the holder's OPPONENT (Goomy: "attacks used by your opponent's Active Pokémon cost 1 more"). The effect's `condition` is about the HOLDER ("as long as this Pokémon is in the Active Spot"); a passive's `appliesWhen` is about the Pokémon it is being read for (`self` is that Pokémon): "your Fighting Pokémon" (Lucario), "your Active Basic Pokémon" (Shaymin), "the Active Pokémon". Both are live, nothing is copied onto the board. This works on every channel a passive can feed (damage, retreat cost, attack cost, HP, immunities).

### `duration`
String for common cases: `"instant"`, `"thisTurn"`, `"opponentNextTurn"`,
`"permanent"`. For anything that expires on a condition rather than a
turn boundary, use an object: `{ "until": <predicate> }`.

### `nonStackingGroup` (optional, passive numeric modifiers)

Use the same nonempty group on copies of a passive `DamageModifier` that contribute only once, such as Melmetal's Metal Scrum. For each Pokémon and damage direction, the engine counts the first applicable modifier in that group. Give every modifier in a group the same amount. Modifiers with distinct groups or no group still add normally.

### `appliesWhen` (optional, timed modifiers only)
Conditions checked each time the modifier is read, against the Pokémon dealing/receiving the damage (Blaine: target is Ninetales/Rapidash/Magmar; Red: opponent's Active is `isEx`). See `information-and-board-effects.md`.

**Naming the attacker in an INCOMING modifier** (Cheren: "take -100 damage from attacks from your opponent's Pokémon ex"): there is no `attacker` subject, and none is needed. An incoming modifier is only ever read for attack damage dealt to the holder's side, and the Pokémon making an attack is its owner's Active, so from the defender's side the attacker is `activeOpponent`: `"appliesWhen": [{ "subject": "self", "check": "name", "value": ["Watchog", "Stoutland"] }, { "subject": "activeOpponent", "check": "isEx" }]`. It holds for a Bench hit too (the attacker is still the Active). Put it in `appliesWhen`, not `condition`: on a Trainer the effect's `condition` is a condition for PLAYING the card, and an `{ "ref": "attacker" }` subject is refused.

### `condition` (optional)
Array of predicates, ANDed. Each predicate names a `subject` so the
same check vocabulary works regardless of which effect it's gating:

```json
{ "subject": "opponentActive", "check": "isEx" }
{ "subject": "opponentActive", "check": "type", "value": "fire" }
{ "subject": "opponentActive", "check": "stage", "value": "basic" }
{ "subject": "self", "check": "toolAttached" }
{ "subject": "self", "check": "toolAttached", "value": "giant-cape" }
{ "subject": "self", "check": "remainingHp", "operator": ">=", "value": 100 }
{ "subject": "player", "check": "pointsScored", "operator": ">=", "value": 1 }
{ "subject": "board", "check": "pokemonInPlay", "value": "Mewtwo" }
{ "subject": "self", "check": "retreatCost", "operator": ">=", "value": 2 }
{ "subject": "self", "check": "sameAttackUsedLastTurn" }
{ "subject": "self", "check": "energyAttached", "energyType": "water", "operator": ">=", "value": 4 }
{ "subject": "self", "check": "energyAttachedBeyondCost", "energyType": "water", "operator": ">=", "value": 2 }
{ "subject": "activeSelf", "check": "name", "value": ["Pikachu", "Raichu"] }
```
(The last three were added by the energy-manipulation schema; listed here
too since `condition` is shared vocabulary and `DamageModifier` itself
uses `energyAttachedBeyondCost` — see Blastoise below. `coinFlip` is
deliberately absent — see the "resolved" note near the bottom.)

## Examples

**Cubone — Growl** (category 2: outgoing negative, instance-bound):
```json
{
  "type": "DamageModifier",
  "direction": "outgoing",
  "binding": "instance",
  "target": "activeOpponent",
  "amount": -20,
  "duration": "opponentNextTurn"
}
```
Resolves "activeOpponent" once, tags that specific card. If it
retreats, the tag is now on a benched Pokémon and never applies again
during the effect's window — a fresh Active attacks at full damage.

**Giovanni** (category 1: outgoing positive, team-bound):
```json
{
  "type": "DamageModifier",
  "direction": "outgoing",
  "binding": "team",
  "target": "self",
  "amount": 10,
  "duration": "thisTurn"
}
```

**Permanent damage reduction, e.g. a rock-type passive** (category 3):
```json
{
  "type": "DamageModifier",
  "direction": "incoming",
  "binding": "instance",
  "target": "self",
  "amount": -10,
  "duration": "permanent"
}
```

**Conditional: +30 if opponent's Active is an ex** (category 5):
```json
{
  "type": "DamageModifier",
  "direction": "outgoing",
  "binding": "team",
  "target": "self",
  "amount": 30,
  "duration": "thisTurn",
  "condition": [
    { "subject": "opponentActive", "check": "isEx" }
  ]
}
```

**Conditional on energy count: Blastoise — Hydro Pump** (category 5,
using the `energyAttachedBeyondCost` check from the energy schema —
+60 only if the attack's own cost isn't the only Water Energy attached):
```json
{
  "type": "DamageModifier",
  "direction": "outgoing",
  "binding": "instance",
  "target": "self",
  "amount": 60,
  "duration": "instant",
  "condition": [
    { "subject": "self", "check": "energyAttachedBeyondCost", "energyType": "water", "operator": ">=", "value": 2 }
  ]
}
```

## Related but separate effect types (categories 6–8)

These don't fit "add/subtract a flat number" and should stay as their
own types rather than being crammed into `DamageModifier`:

**`DamagePrevention`** (category 6 — replaces damage with 0). Coin-flip
gating goes through `FlipCoins`/`onHeads`, not a `condition` predicate
— see the "resolved" note below:
```json
{
  "type": "FlipCoins",
  "coins": 1,
  "onHeads": [
    { "type": "DamagePrevention", "direction": "incoming", "target": "self", "duration": "opponentNextTurn" }
  ]
}
```

**`StatusDamageModifier`** (category 7 — modifies Poison/Burn ticks,
not attack damage):
```json
{
  "type": "StatusDamageModifier",
  "statusType": "poisoned",
  "amount": 10,
  "target": "activeOpponent",
  "duration": "permanent"
}
```

**`VariableDamage`** (category 8 — scales with a count, e.g. Alakazam's
Psychic: "+30 damage for each Energy on opponent's Active"):
```json
{
  "type": "VariableDamage",
  "direction": "outgoing",
  "target": "self",
  "amount": 30,
  "per": {
    "subject": "activeOpponent",
    "count": "energyAttached"
  }
}
```
This turned out simple enough to keep as an effect layered on top of
the attack's flat `damage` rather than needing a full formula field on
`damage` itself. Revisit only if a future card needs something this
can't express (e.g. multiplying rather than adding per unit).

## Prevention that covers Abilities: `includesAbilityDamage` (Protective Poncho)

Damage from an Ability is not an attack, so no modifier or prevention applies to it (`AttackDamage.Apply` returns the amount unchanged). One opt-in exception: a passive, incoming, permanent `DamagePrevention` with `"includesAbilityDamage": true` makes the damage that the OPPONENT's Abilities do to the holder 0, while its `condition` holds (Poncho: only while the holder is on the Bench). It never touches your own Ability's damage or a Trainer's damage. A timed prevention (a stored tag) cannot carry the flag; the loader refuses it on an outgoing or non-permanent prevention. Not a save-format change: the flag is read from the card, like any passive effect.

## Non-damage effects that showed up alongside these

**`Switch`** — repositions a Pokémon; has nothing to do with damage,
so it doesn't use `direction`/`binding` at all. `chooser` says who
picks the replacement:
```json
{
  "type": "Switch",
  "target": "self",
  "chooser": "controller",
  "destination": "bench"
}
```
`target: "self", chooser: "controller"` = the classic "switch yourself
with a Benched Pokémon, you pick which one" (Abra). `target:
"opponentActive", chooser: "opponent"` = force the opponent's Active
out, they pick the replacement (Sabrina).

## Resolved: coin-flip probability goes through `FlipCoins`

Was an open inconsistency in an earlier draft of this doc: Pikachu's `ApplyStatus` used a `chance` float
(`"chance": 0.5`), while the damage-prevention example above used a `condition` predicate
(`{"subject": "coinFlip", "result": "heads"}`) for the same concept. `docs/coin-flip-schema.md` settled this:
`FlipCoins`/`onHeads`/`onTails` is the one way to express a random, binary outcome — both `chance` and the
`coinFlip` condition are retired (that attack no longer exists as of round 4; the `condition` line stayed in
this doc's vocabulary list past that point, which is why it's now removed above). `condition` predicates stay
reserved for non-random board-state checks, as originally intended.

**Reflected/counterattack damage, bench snipe, bonus damage events**
(your "not modification proper" bucket) are also a different type —
they create a *new* damage event rather than modifying an existing
one. The coin-flip schema introduces exactly this, for self-damage
penalties, under the existing `Damage` effect type — the engine's
general-purpose flat/direct damage primitive; it predates this doc
round and already had this shape, so no new type was needed (an
earlier draft called it `InflictDamage`, proposing it as new work
before realizing the capability already existed — see
`docs/coin-flip-schema.md`'s "Not a new primitive after all" note).
It still has no `trigger` field, so it can't yet model a *reactive*
event fired automatically off another action (`onAttack`, `onDamaged`,
etc.) — only damage an effects list explicitly reaches. Add `trigger`
when a concrete card needs that.

**Cross-cutting: `id`/`ref`.** `condition` predicates gate an effect on
board state; they aren't how one effect passes a value to another. For
that, `energy-manipulation-schema.md` introduces a general `id`/`ref`
mechanism — any effect may carry `"id": "<name>"`, and a later effect in
the same list may reference its resolved target via
`{"ref": "<name>", "of": "target"}` (Misty pins a chosen Pokémon this
way) or, in principle, a count via `{"ref": "<name>", "of": "count"}`
(the energy-sacrifice pattern: discard N as a cost, then scale a
`VariableDamage` by how many). `DamageModifier` doesn't use `ref` itself
(its `target` is always its own selector). `VariableDamage.per` does accept
`{ "ref": "<name>", "of": "count" }` (and `{subject, count}`), so the sacrifice
pattern works end to end; what a read of it sees when the producer was
skipped is in `composition-matrix.md` (the `per` row).

## Status damage: `StatusDamageModifier` (Nihilego)

A passive-only standing effect for the damage Poison or Burn deals at the Pokémon Checkup. `amount` is added to the ruleset's amount (Poison 10, Burn 20; floored at 0), `status` is `poisoned` or `burned`, and `binding` says whose Pokémon it reaches: `opponent` for Nihilego's More Poison ("your opponent's Active Pokémon takes 10 more damage from being Poisoned"; Poison only ever hurts an Active Pokémon). Nothing is stored; the effect is read live from the ability, so it ends when the holder leaves play or its Abilities are switched off. It is not damage from an attack, so none of the attack's modifiers apply to it.

```json
{ "type": "StatusDamageModifier", "binding": "opponent", "status": "poisoned", "amount": 10 }
```

