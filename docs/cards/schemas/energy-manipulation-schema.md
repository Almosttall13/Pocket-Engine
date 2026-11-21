# Energy Manipulation Effect Schema
 
Organized around eight functional categories. Most of them reuse three
core effect types — `AttachEnergy`, `MoveEnergy`, `EnergyDiscard` — plus
`DamageModifier` / `VariableDamage` / `FlipCoins` from the damage schema.
Only two genuinely new effect types are needed: `EnergyMultiplier` and
`CostModifier`. A general `id`/`ref` mechanism at the bottom replaces the
one-off `$chosen` idea from the previous draft so it works for counts,
not just targets.
 
---
 
## 1. Energy generation / acceleration
 
All of this is `AttachEnergy` with `source: "energyZone"`. `energyType: "random"` draws the type: "take a random Energy from among [G] [R] [W] [L] [P] [F] [D] [M] from your Energy Zone and attach it to 1 of your Benched Pokemon" (Sableye's Jeweled Gift) is `{ "type": "AttachEnergy", "target": <a chosen Benched Pokemon>, "energyType": "random", "source": "energyZone" }`. The engine draws one of the eight producible types (Dragon and Colorless are not among them) with its seeded generator, once per Energy when `amount` is more than 1; the player decides nothing but the Pokemon. The subtypes
differ only in `target` shape and two optional fields, `filter` and
`distribution`.
 
**Fixed, self** — attach to the Pokémon using the attack/ability itself:
```json
{ "type": "AttachEnergy", "target": "self", "energyType": "fire", "amount": 1, "source": "energyZone" }
```
 
**Fixed, specific target** (e.g. Onix-style — names a Pokémon regardless
of position):
```json
{
  "type": "AttachEnergy",
  "target": { "selector": "namedOwn", "name": "Dragonite" },
  "energyType": "dragon",
  "amount": 2,
  "source": "energyZone"
}
```
`target` is normally a plain string selector (`"self"`, `"activeSelf"`,
`"benchSelf"`, etc.). It becomes an object only when a plain string can't
express the selection — naming a specific species is the main case.
 
**Fixed, support** (attaches to whoever is in the Active spot, but only
if they match a type — no player choice involved, unlike "variable/random"
below):
```json
{
  "type": "AttachEnergy",
  "target": "activeSelf",
  "energyType": "lightning",
  "amount": 1,
  "source": "energyZone",
  "condition": [ { "subject": "activeSelf", "check": "type", "value": "lightning" } ]
}
```
Note `condition` here, not `filter` — `activeSelf` is a single fixed
slot that either qualifies or the effect fizzles. `filter` (below) is for
narrowing a *choice among several candidates*.
 
**Variable/random** (Misty — choose a Pokémon of a type once, then flip
until tails, attaching per heads):
```json
{
  "type": "FlipCoins",
  "coins": "untilTails",
  "id": "flip",
  "target": "chooseOwnWater",
  "onHeads": [
    { "type": "AttachEnergy", "target": { "ref": "flip", "of": "target" }, "energyType": "water", "amount": 1, "source": "energyZone" }
  ]
}
```
(See the `id`/`ref` section at the bottom — this replaces the earlier
`"$chosen"` shorthand with the general mechanism.)
 
**Multi-target, "each"** — attach to every qualifying Benched Pokémon:
```json
{
  "type": "AttachEnergy",
  "target": "benchSelf",
  "filter": { "type": "grass" },
  "energyType": "grass",
  "amount": 1,
  "distribution": "each",
  "source": "energyZone"
}
```
 
**Multi-target, player-distributed** — a pool the player splits however
they like:
```json
{
  "type": "AttachEnergy",
  "target": "benchSelf",
  "energyType": "grass",
  "distribution": "playerChoice",
  "pool": 2,
  "source": "energyZone"
}
```
`distribution` is omitted for the default single-recipient case. `"each"`
means the flat `amount` goes to every filtered candidate. `"playerChoice"`
switches from `amount` to `pool` (a total to be divided across candidates
however the controller wants). A `playerChoice` effect does not read
`amount`, so a number there is refused at load; write it as `pool`. (The
keyword `"all"` is accepted, as `MoveEnergy` cards write it, and means "all of
it".) Under `playerChoice`, both `AttachEnergy` and `MoveEnergy` record the
Pokémon that received the Energy under the effect's `id`, so a later effect can
read it (`{"ref": id, "of": "target"}`) as well as the number moved (`of: count`).
 
---
 
## 2. Energy movement / redistribution
 
All `MoveEnergy`. Source and destination can be any board selector on
**either side** — nothing stops `source: "activeOpponent"` for a
steal-style effect; there's no separate mechanism needed for that.
 
```json
{
  "type": "MoveEnergy",
  "source": "<selector>",
  "destination": "<selector>",
  "energyType": "<type>" | "all",
  "amount": <int> | "all",
  "distribution": "playerChoice",
  "pool": <int> | "all",
  "condition": [ ]
}
```
(`distribution`, `pool` and `condition` are all optional; `distribution` only
matters when `destination` has multiple candidates, and `MoveEnergy` supports
`"playerChoice"` only: `"each"` is refused at load because moved Energy is
conserved, so "every destination gets N" has no answer when the source runs
out. `pool` is the number to divide, and `pool` goes with a `distribution`.)
 
- Single energy: `amount: 1`.
- All of a type: `energyType: "fire", amount: "all"`.
- All energy off one Pokémon regardless of type: `energyType: "all", amount: "all"`, `source` resolves to one Pokémon.
- Bench → Active / Active → Bench: set `source`/`destination` accordingly.
- Many → one (Lt. Surge): `source: "benchSelf"`, `destination: "activeSelf"`.
- One → many: `source: "activeSelf"`, `destination: "benchSelf"`, `distribution: "playerChoice"`.
- Opponent's Active → your Active: `source: "activeOpponent"`, `destination: "activeSelf"`.
**Lt. Surge** (unchanged from before):
```json
{
  "type": "MoveEnergy",
  "source": "benchSelf",
  "destination": "activeSelf",
  "energyType": "lightning",
  "amount": "all",
  "condition": [ { "subject": "activeSelf", "check": "name", "value": ["Pikachu", "Raichu"] } ]
}
```
 
---
 
## 3. Energy recovery
 
`AttachEnergy` with `source: "discardPile"`. `energyType: "any"` is for "the player picks which type, subject to what's actually in the discard pile"; it cannot be combined with a *chosen* recipient (refused at load, U04). The draft of this page also proposed `distinctTypes: true` for "attach 3 *different* types" cards; **that field does not exist** and is refused at load (U13). A real card needs it (Professor Sada), so it is to be built, probably under another name (`distinctTypes` already means a player measure); see `unsupported-patterns.md`. `energyType: "random"` with a chosen Pokémon ("choose 1 of your Ultra Beasts; attach 2 random Energy from your discard pile to it", Lusamine) asks only for the Pokémon; the engine draws the Energy (seeded, replay-stable), so it is one decision and loads. A pile with fewer Energy than `amount` attaches what there is.
 
**Attach to a specific target** (Electivire-style):
```json
{ "type": "AttachEnergy", "target": { "selector": "namedOwn", "name": "Electivire" }, "energyType": "lightning", "amount": 1, "source": "discardPile" }
```
 
**Attach to Active / self**: `target: "activeSelf"` or `target: "self"`.
 
**Attach to a Pokémon of a type**: `target: "chooseOwn", "filter": { "type": "psychic" }`.
 
**Attach to a category** (Ultra Beast, Ancient, etc.): `"filter": { "tag": "ancient" }` (a list means any), or the `tag` check in a query. A card carries its tags in a `tags` list (`data/vocabulary/tags.json`: `ancient`, `future`, `ultra_beasts`, `dual_type`; see "Card tags" in `authoring-cards-and-effects.md`). The draft's `category` key does not exist: an unknown `filter` key on `AttachEnergy`, `MoveEnergy` or `EnergyMultiplier` is
refused when the card set loads (U14 in `unsupported-patterns.md`; it used to load and fault when the card was played), and so is a tag outside the vocabulary.

**Attach different types** (Professor Sada, built 2026-11-11, Set Coverage Round 3 gap G2; U13): `differentTypes: true`, with `source: "discardPile"`. `amount` is the most types attached, `target` a keyword for every Pokemon that may receive them, narrowed by `filter`. It is **one decision**: the player picks (Pokemon, type) pairs, at most one pair per type, so the question also decides which types leave the pile. Energy of one type are interchangeable, so the player is never asked which of them. A pile with fewer types than `amount` attaches what there is; no `distribution`, no `energyType` (or `"any"`) is written. (The draft name `distinctTypes` is not used: it already means a player measure.)
```json
{ "type": "AttachEnergy", "target": "allSelf", "filter": { "tag": "ancient" }, "source": "discardPile", "differentTypes": true, "amount": 3 }
```

**Most per recipient** (Electrical Cord, G9): `perRecipient` on a distributed `AttachEnergy` or `MoveEnergy` caps what one Pokemon may be given, so "1 Energy each to 2 of your Benched Pokemon" is `distribution: "playerChoice"`, `pool: 2`, `perRecipient: 1`. With fewer Pokemon than the pool, the pool shrinks to what they can take.
 
---
 
## 4. Energy denial
 
`EnergyDiscard` targeting the opponent, with a new sentinel:
`energyType: "random"` — the engine picks one *attached* energy at
random regardless of type, as distinct from `"all"` (every energy, no
randomness involved).
 
**Random from opponent's Active**:
```json
{ "type": "EnergyDiscard", "target": "activeOpponent", "energyType": "random", "amount": 1 }
```
 
**Random from anywhere on the opponent's board**:
```json
{ "type": "EnergyDiscard", "target": "allOpponent", "energyType": "random", "amount": 1 }
```
 
---
 
## 5. Energy sacrifice
 
Discarding your own Energy as a cost, optionally scaling a benefit by
how many were discarded. Plain discard is just `EnergyDiscard` as
already documented. The "discard N, gain a benefit per N" pattern needs
the effect to expose *how many* were actually discarded (the player may
choose the number), which is where `id`/`ref` come in:
 
```json
{
  "effects": [
    {
      "id": "sacrifice",
      "type": "EnergyDiscard",
      "target": "self",
      "energyType": "any",
      "amount": "playerChoice"
    },
    {
      "type": "VariableDamage",
      "direction": "outgoing",
      "target": "self",
      "amount": 20,
      "per": { "ref": "sacrifice", "of": "count" }
    }
  ]
}
```
`amount: "playerChoice"` is new for `EnergyDiscard` — the controller
picks any number from zero up to what's attached. The `VariableDamage`
effect then reads back how many were actually discarded via `ref`
instead of a live board count, since by the time it resolves the energy
is already gone.
 
For "draw a card for each discarded" instead of damage, same pattern
with a `Draw` effect's `amount` sourced from `ref` instead of a literal
number.
 
---
 
## 6. Energy multiplication
 
New effect type — this is a continuous passive, not an instant action.
It changes how attached energy is *counted* everywhere else in the
engine: paying attack costs, `energyAttached`/`energyAttachedBeyondCost`
conditions, and `per`-based scaling.
 
```json
{
  "type": "EnergyMultiplier",
  "binding": "team",
  "target": "allSelf",
  "energyType": "grass",
  "multiplier": 2,
  "duration": "permanent",
  "condition": [ { "subject": "self", "check": "type", "value": "grass" } ]
}
```
("Every Grass Energy attached to your Grass Pokémon provides 2 Grass
Energy.")
 
**Engine note, flagging since this is more invasive than most effects**:
whatever function currently counts attached energy for cost-payment and
for `condition`/`per` checks needs to consult active `EnergyMultiplier`
effects rather than doing a raw `len()` of attachments. Worth isolating
that into one shared "effective energy count" function now, before more
cards depend on the naive count.
 
---
 
## 7. Energy-cost modification
 
New effect type, generalizing the `RetreatCost` type from round 2 (X-Speed)
so attack costs and retreat costs share one shape instead of drifting into
two:
 
```json
{
  "type": "CostModifier",
  "costType": "retreat",
  "target": "<selector>",
  "amount": -1,
  "duration": "<duration>",
  "attackId": "<attack id>",
  "condition": [ ]
}
```
(`attackId` and `condition` are optional — omit `attackId` to affect all
of this Pokémon's attacks; `condition` for extra gating.)
 
- Costs less for a specific Pokémon: `target` resolves to that instance, no condition needed.
- Costs less if a specific Pokémon is present: `condition: [{ "subject": "board", "check": "pokemonInPlay", "value": "Machamp" }]`.
- Costs less if a tool is attached: `condition: [{ "subject": "self", "check": "toolAttached" }]`.
**Recommend migrating X-Speed** to this shape for consistency (not
changing it now since it's not part of this batch, but flagging so the
old `RetreatCost` type doesn't linger as a second pattern):
```json
{ "type": "CostModifier", "costType": "retreat", "target": "activeSelf", "amount": -1, "duration": "thisTurn" }
```
 
`amount` reduces total cost by N regardless of energy type (colorless-
equivalent reduction). A type-specific reduction (e.g. "the first Water
Energy in this attack's cost is free") isn't modeled yet — add an
`energyType` filter to `amount` only once a concrete card needs it,
rather than guessing the shape now.
 
---
 
## 8. Energy-counting effects
 
No new effect type — this category is `VariableDamage`'s `per` field
(deterministic scaling, already used by Alakazam) and `FlipCoins` with a
computed coin count (stochastic scaling).
 
**Damage scaling off either player's Active** — already generic:
```json
{ "type": "VariableDamage", "direction": "outgoing", "target": "self", "amount": 30, "per": { "subject": "activeOpponent", "count": "energyAttached" } }
```
Swap `"subject": "activeOpponent"` for `"subject": "self"` to scale off
your own Pokémon's energy instead — no schema change needed, `subject`
was already generic.
 
**Coin flip per attached Energy, damage per heads** — `coins` also takes a
bare measure for a computed count, alongside the plain integer and
`"untilTails"` forms (there is no `per` wrapper; the loader refuses one):
```json
{ "type": "FlipCoins", "id": "flips", "coins": { "subject": "self", "count": "energyAttached", "filter": { "type": "psychic" } } },
{ "type": "VariableDamage", "target": "self", "amount": 60, "per": { "ref": "flips", "of": "count" } }
```
The `filter` is optional and limits the count to one Energy type. The damage per heads is a
`VariableDamage` over the flip's `count` (the repo's form for "N damage for each heads", as Iron Hands
and Rowlet do), or `perHeads` when the effect is not damage. `onHeads` runs once, not once per heads.
 
---
 
## AttachEnergy and MoveEnergy, side by side (`distribution: "playerChoice"`)

The two divided forms share a shape (a `pool` of units, one `distribute` choice among the Pokemon the target query matches) and a result (`id` reads the receiving Pokemon; `of: count` reads how many units). They differ in the following ways, each of which is pinned by `EnergyDistributionParityTests`:

| | `AttachEnergy` | `MoveEnergy` |
|---|---|---|
| Where the Energy comes from | the Energy Zone: **new** Energy, so the board gains it. `source: "discardPile"` is refused at load (U23) | the source Pokemon: **moved**, so the board's total is unchanged |
| What `pool` means | the number to divide, taken as written; may be a reference to an earlier result, so `0` is allowed and quietly does nothing (no question, no events) | a number of 1 or more, or `"all"`; clamped to the Energy that can be moved |
| `amount` | refused with a `distribution` unless `"all"` (U19) | refused with a `distribution` unless `"all"` (U19) |
| `each` | supported (every matching Pokemon gets `amount`) | refused (U12) |
| Energy type | one named type, or `"any"` (the player names it) | one named type; `"all"` is expanded by the loader into one effect per type (Lunala) |
| Events | one `EnergyAttached` per unit (a "whenever you attach" reaction sees each) | one `EnergyMoved` per receiving Pokemon, carrying `count` |
| A single candidate | no question: it goes to that Pokemon | no question |
| Protection from effects (`EffectImmunity`) | a protected *recipient* is skipped after the choice | protected *sources* are left out before the choice, and reported after it |

The last row only matters for a Pokemon on the **other** side of the table (protection from an attack's effects never applies to your own Pokemon), and no card attaches or moves Energy there, so the two orders are not observable with a real card. It is recorded here so that a card that does will be written with that in mind.

## Cross-cutting: `id` / `ref`, replacing `$chosen`
 
Any effect may carry `"id": "<name>"` to expose its resolved output for
later reference. Anywhere a field expects a target or a count, it may
instead be `{ "ref": "<name>", "of": "target" | "count" }` to pull that
value from a previously-resolved effect in the same effect list (or an
enclosing `FlipCoins`/loop).
 
This replaces the `"$chosen"` shorthand from the last draft — same idea,
but general enough to also carry counts (needed for energy sacrifice
scaling in §5), not just targets. Two effects reference each other by
name instead of the engine needing a special-cased "the thing the parent
picked" pointer.
 
## Cross-cutting: `filter` vs `condition`, restated
 
- `filter` narrows a **selection among multiple candidates** (search,
  `chooseOwn`, `benchSelf` with several qualifying Pokémon).
- `condition` gates whether an effect **targeting a single fixed slot**
  applies at all (`activeSelf`, `self`) or adds an extra requirement on
  top of a resolved target.
Both accept the same key vocabulary (`type`, `stage`, `category`,
`toolAttached`, `isEx`, `name`, energy-count checks, etc.) — the
distinction is structural (choosing vs. gating), not about which checks
are available.

---

## Implemented (review-needed batch)

| Card text | Authoring |
|---|---|
| Discard a random Energy from the Defending Pokémon (Gyarados) | `EnergyDiscard`, target `activeOpponent`, `chooser: "random"`, `amount: 1` |
| Flip a coin. If heads, discard an Energy (Mawile, Fearow) | `FlipCoins` with `onHeads: [EnergyDiscard ...]` |
| Discard an Energy from this Pokémon (Yanmega, Magnezone) | `EnergyDiscard`, target `self`, optional `energyType` |
| Move an Energy from Bench to Active (Dawn, Elemental Switch) | `MoveEnergy`, `source: "benchSelf"`, `destination: "activeSelf"`; `energyTypes: [...]` restricts types |
| Move all Psychic Energy from one chosen Benched Psychic Pokémon (Genome Converter Y) | `MoveEnergy`, `source: "benchSelf"`, `target` = a canonical Pokémon query choosing exactly one donor, `destination: "activeSelf"`, `energyType: "psychic"`, `amount: "all"`. A source `target` requires all matching Energy, no distribution, and a fixed `self`, `activeSelf`, or `activeOpponent` destination; this keeps it to one decision. |
| Move all Darkness Energy from Bench to this Pokémon (Tyranitar) | `MoveEnergy`, `source: "allSelf"`, `destination: "self"`, `amount: "all"` |
| Move Energy from this Pokémon to a Benched Pokémon (Swanna, Mismagius) | `MoveEnergy`, `source: "self"`, `destination` = a canonical bench query (the player picks) |
| Attach Energy from your Energy Discard Pile (Volkner, Flame Patch) | `AttachEnergy`, `source: "discardPile"`, recipient in `target` |
| Flip 3 coins, discard that many Energy, +30 each (Camerupt) | `FlipCoins` (`id`) -> `EnergyDiscard` (`amount: {ref}`, `id`) -> `VariableDamage` (`per: {ref, of: "count"}`) |
| Each Grass Energy provides 2 (Serperior) | passive ability, `EnergyMultiplier`, `binding`, `energyType`, `multiplier`, `filter` |

Limits: a single primitive may contain at most one player choice (`MoveEnergy` with a chosen destination and unnamed Energy, or `AttachEnergy` from the pile with a chosen recipient *and* unnamed Energy, or `EnergyDiscard` of unnamed Energy from a chosen Pokémon, is refused when the card loads - U03-U05; any other double choice throws `NotSupported` while playing - split into two ids); a Trainer
that would move/attach nothing is still playable; `energyAttachedBeyondCost` ignores `EnergyMultiplier`.
