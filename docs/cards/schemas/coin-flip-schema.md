# Coin Flip Effect Schema
 
`FlipCoins` isn't an effect with built-in outcomes — it's a randomization
**operator**. It decides how many trials happen and branches into two
effect lists (`onHeads` / `onTails`); everything about what "success" or
"failure" *means* comes entirely from which ordinary effects you nest
inside those branches. This is the key shift from the first draft: axes
2 and 3 aren't fields on `FlipCoins` at all, they're just composition.
 
Two genuinely new primitives fell out of working through every
combination: a `direction` field on the existing `DamagePrevention`
(so an attack can void its *own* damage, not just shield the
defender) and, for self-damage penalties (example 4 below), a
concrete first use of `Damage` — the engine's existing general-purpose
flat/direct damage effect (predates this schema round; already used
by trainer cards like Bolt for "deal N damage" independent of any
attack's own cost math). An earlier draft of this doc proposed a new
`InflictDamage` type for exactly that need without realizing the
capability already existed under a different name — see the "New
primitive" section below for the correction.
 
## Core shape (unchanged from the last draft)
 
```json
{
  "type": "FlipCoins",
  "coins": <int> | "untilTails" | { "subject": "<subject>", "count": "<count>", "filter": { ... } },
  "id": "<name>",
  "target": "<selector>",
  "onHeads": [ <effect>, ... ],
  "onTails": [ <effect>, ... ]
}
```
 
## Axis 1 — how many trials (the `coins` field)
 
- **Bernoulli** (1 trial): `"coins": 1`.
- **Binomial** (N fixed): `"coins": 4`.
- **Geometric** (until tails): `"coins": "untilTails"` — flips repeat
  until the first tails; every flip before that is a heads, and the
  terminating tails is the one flip `onTails` (if present) fires for.
- **State-scaled binomial**: `"coins": { "subject": "self", "count": "energyAttached" }` (a bare
  measure; add `"filter": { "type": "psychic" }` to count one type). There is no `per` wrapper: the loader refuses
  `{ "per": { ... } }` in `coins`. Compute N from board state, then behave like the fixed-N case.
**Cap:** one FlipCoins flips at most **99** coins (`EffectToolkit.MaxCoinFlips`), whatever the
count's source. A written `coins` above 99 is refused at load; a count computed at run time
(a reference, a measure) is clamped to 99; and `"untilTails"` stops after 99 flips even if none
was tails (all 99 then count as heads), so a coin that never lands tails cannot hang the engine.

This axis is the only thing `coins` controls. It says nothing about what
a heads or tails *does*.
 
## Axes 2 & 3 — success / failure, via composition
 
`onHeads` and `onTails` each hold an ordinary effect list — the same
effect types used everywhere else in the schema (`DamageModifier`,
`AttachEnergy`, `ApplyStatus`, `DamagePrevention`, `Draw`, etc.), fired
once per matching flip. There's no closed enum of "outcome categories"
to maintain — anything expressible as an effect is available on either
branch. Your six examples map directly:
 
**1. Fixed 3 trials × Energy generation × tails does nothing:**
```json
{
  "type": "FlipCoins",
  "coins": 3,
  "onHeads": [
    { "type": "AttachEnergy", "target": "self", "energyType": "water", "amount": 1, "source": "energyZone" }
  ]
}
```
 
**2. Fixed 4 trials × damage × tails does nothing:**
```json
{
  "type": "FlipCoins",
  "coins": 4,
  "onHeads": [
    { "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 20, "duration": "instant" }
  ]
}
```
Note the attack's own printed `damage` should be `0` here — see the
gotcha at the bottom.
 
**3. Unbounded trials × Energy generation × tails terminates the process:**
```json
{
  "type": "FlipCoins",
  "coins": "untilTails",
  "onHeads": [
    { "type": "AttachEnergy", "target": "self", "energyType": "lightning", "amount": 1, "source": "energyZone" }
  ]
}
```
"Terminates the process" isn't a failure *effect* — it's just what
`"untilTails"` already means as a sampling structure. No `onTails`
needed unless the card also wants something to happen on that last flip.
 
**4. 1 trial × damage × tails produces a self-damage penalty:**
```json
{
  "type": "FlipCoins",
  "coins": 1,
  "onHeads": [
    { "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 50, "duration": "instant" }
  ],
  "onTails": [
    { "type": "Damage", "target": "self", "amount": 20 }
  ]
}
```
 
**5. 1 trial × defensive state × tails does nothing:**
```json
{
  "type": "FlipCoins",
  "coins": 1,
  "onHeads": [
    { "type": "DamagePrevention", "direction": "incoming", "target": "self", "duration": "opponentNextTurn" }
  ]
}
```
 
**6. Energy count = trials → heads = damage** (Mega Mewtwo Y ex, "Flip a coin for each [P] Energy attached to this Pokémon. This attack does 60 damage for each heads"):
```json
{ "type": "FlipCoins", "id": "flips", "coins": { "subject": "self", "count": "energyAttached", "filter": { "type": "psychic" } } },
{ "type": "VariableDamage", "target": "self", "amount": 60, "per": { "ref": "flips", "of": "count" } }
```
 
## Not a new primitive after all: `Damage`
 
```json
{ "type": "Damage", "target": "<selector>", "amount": <int> }
```
A flat, direct damage event with no relationship to any attack's cost or
base damage — needed for self-damage penalties (example 4) and any
future "deal X damage" that isn't modifying an attack already in
flight. Unlike `DamageModifier`, it has no `direction`/`binding`/
`duration` — there's nothing to bind to or expire, it just happens once,
immediately, when reached. `target` defaults to `"defendingActive"`
when omitted, same as `ApplyStatus`.
 
This was drafted in an earlier pass under the name `InflictDamage`,
proposed as something new the engine needed. It wasn't: `Damage` already
existed, already had this exact shape, and trainer cards (e.g. Bolt)
were already using it for flat, cost-independent damage — this schema
round is just the first to reach for it from *inside* a `FlipCoins`
branch. Renaming the implementation to match the draft name would have
meant renaming a foundational, already-tested primitive to fit a name
that was never built; fixing the name here instead. If you're looking
for this type in older notes or a card diff, `InflictDamage` and
`Damage` are the same thing.
 
## `DamagePrevention` gains `direction`
 
Previously implicit (always "shield the defender"). Now explicit, and
symmetric with `DamageModifier`:
```json
{ "type": "DamagePrevention", "direction": "outgoing" | "incoming", "target": "<selector>", "duration": "<duration>" }
```
- `"incoming"` (the only mode that existed before — omitting `direction`
  still defaults to this, so nothing already written breaks): the
  target takes no damage from an attack.
- `"outgoing"`: the attacker's own attack does nothing. This is the
  proper way to model "flip a coin, if tails this attack does nothing"
  — nest it in `onTails` with `target: "self"`.
This is a small update to the damage-modifier schema too, not just this
doc — flagging so the two stay in sync.
 
## Gotcha: "gated damage" vs "guaranteed damage plus bonus"
 
Two attack shapes look similar in `effects` but need different printed
`damage`:
- **All damage is flip-gated** (example 2 above): printed `damage: 0`,
  the real damage lives entirely in `onHeads`. Forgetting to zero the
  printed damage means the attack deals its base damage *and* the bonus
  even on a whiff.
- **Guaranteed base plus a chance of more** (Alakazam-style, or example
  4): printed `damage` is the real guaranteed floor; `onHeads` layers a
  bonus on top.
Nothing enforces this automatically — it's on whoever writes the card
JSON to set `damage` correctly for which shape they mean. Worth a
validation-layer check later (flag any attack with `damage: 0` and no
`FlipCoins` effect, or any attack with nonzero `damage` where the *only*
effect is a `DamageModifier` roughly equal to it — both smell like the
wrong shape was picked).
 
## Flip first, then act on the result (a choice after the coin)

A branch (`onHeads`, `onTails`, `perHeads`) cannot ask a player anything, so "Flip a coin. If heads, attach an Energy to 1 of your Benched [L] Pokemon" cannot put the attach inside `onHeads`. It does not have to: a `FlipCoins` with no branch records its verdict under its `id`, and any later TOP-LEVEL effect can be gated on it with the `triggered` check. A top-level effect may pause, so the question is asked after the coin, exactly as printed, and the coin is not flipped again when the game resumes (the verdict is part of the saved effect context):

```json
[ { "type": "FlipCoins", "id": "flip", "coins": 1 },
  { "type": "AttachEnergy", "amount": 1, "energyType": "lightning", "source": "energyZone",
    "target": { /* 1 of your Benched [L] Pokemon, chosen by you */ },
    "condition": [ { "check": "triggered", "ref": "flip" } ] } ]
```
Electric Generator is written this way. With `required: true` on the target the Item cannot be played when no Pokemon qualifies (the coin is not flipped); with `required: false` it is played, flipped and does nothing. This is not the "choose before the flip" workaround: the player decides after seeing the coin.

## Card check
 
Current pool only has two `FlipCoins` users — Hypno's Sleep Pendulum
(`coins: 1`, `onHeads` only) and Misty (`coins: "untilTails"`, `onHeads`
only). Both are success-only with no attack-voiding involved, so both
already conform exactly to this shape. No corrections needed.