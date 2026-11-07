# Unsupported composition patterns (the register)

One list of what an effect list **cannot** express, and what happens when someone writes it. It exists so that "no undocumented unsupported behaviour remains"
(Milestone 3, exit criterion 3) can be checked rather than believed. Everything else in `docs/` describes what works; this page is the complement.

Each row has a stable ID (`U01`...). `UnsupportedPatternsTests` loads the card JSON for every row marked **Refused at load** and checks that the loader says no, naming the
fragment shown, and it checks that every ID on this page is accounted for in the test (and the other way round). Add a row here and in the test together.

| Status | Meaning |
|---|---|
| **Refused at load** | the card set fails to load, naming the card and the effect path; proved by `UnsupportedPatternsTests` |
| **Runtime only** | the loader accepts it and the engine stops or ignores it while playing; the reason a load check is not possible (or not yet written) is given |
| **Open** | a defect: the loader accepts it and the engine misbehaves; to be fixed, not to be relied on |
| **Not modeled** | there is no way to write it; nothing to load |

Decisions behind the rows (recorded in `claude/m3-closure-plan.md`): **D1** `AttachEnergy` "N different types" is wanted by a real card (U13), so it is to be built, not
declared unsupported; **D2** `MoveEnergy` supports `distribution: "playerChoice"` only; **D3** nested continuation is out of scope for Milestone 3.

## Player choices

| ID | Pattern | Status | What happens | Cards it blocks |
|---|---|---|---|---|
| U01 | A player's choice inside a `FlipCoins` branch (`onHeads`, `onTails`, `perHeads`) | Refused at load | "'Heal' can ask a player to choose, but it is inside a FlipCoins branch ..." Way out: fixed or random targets, or choose before the flip and link with `id`/`ref` (targeting-schema §11.3) | Chinchou (Luring Glow), Rillaboom, Absol |
| U02 | A player's choice inside a `Reaction`'s `then` | Refused at load | the same message, "... inside a Reaction's `then` list" | (none known) |
| U03 | `EnergyDiscard` of unnamed Energy from a *chosen* Pokémon (two dependent choices in one effect) | Refused at load | "EnergyDiscard chooses a Pokemon and then may need to choose which Energy"; split it in two linked effects, or name the type | |
| U04 | `AttachEnergy` from the discard pile to a *chosen* Pokémon with an unnamed Energy type | Refused at load | "AttachEnergy from the Energy Discard Pile chooses a Pokemon and then may need to choose which Energy"; name the type (Volkner and Flame Patch do) | |
| U05 | `MoveEnergy` to a *chosen* destination with unnamed Energy | Refused at load | "MoveEnergy chooses the receiving Pokemon and then may need to choose which Energy moves"; fix the destination or use `amount: "all"` | |
| U06 | Any other effect that would need two player choices | Runtime only | `NotSupportedException` while playing. U03-U05 are the known cases and are checked at load; whether other combinations exist is not yet audited (plan step 3.2) | |
| U21 | A choice remembered across turns; "for each card you put in your hand, choose one to shuffle back" | Not modeled | no continuation can hold a choice past the turn it was made, or loop a choice per item. Nested continuation is out of scope (D3) | Armaldo, Meowscarada ex, May |

## Results, `id` and `ref`

| ID | Pattern | Status | What happens |
|---|---|---|---|
| U07 | Reading, after a `FlipCoins`, an `id` that was produced inside one of its branches | Refused at load | "ref 't' is not defined earlier in scope". An `id` is visible to later effects of the same list and to effects nested under it, not the other way round |
| U08 | A reference to an `id` defined *later* in the list | Refused at load | "ref ... is not defined earlier in scope" |
| U09 | The same `id` on two effects of one list | Refused at load | "duplicate id" |
| U16 | A condition `subject` reference to an `id` that does not exist | Refused at load | "ref ... is not defined earlier in scope" |
| U17 | A `Reaction`'s `then` reading an `id` of the list that contains the `Reaction` | Refused at load | "ref ... is not defined earlier in scope" |
| U10 | A computed or referenced `Damage` `amount` (halve the remaining HP; damage equal to a result) | Refused at load | "Damage needs a numeric `amount`". Arithmetic and references are accepted by `Heal`, `Draw` and the other number readers, not by `Damage`; `VariableDamage` with `per` is the way to scale damage. Cards: Bidoof (Super Fang), Xatu |
| U11 | A reference read inside a passive ability, a `Reaction`'s own `condition`, or `appliesWhen` | Runtime only | documented in targeting-schema §21 ("where a reference cannot be read"); **not yet probed** in this pass, so the load behaviour is unconfirmed |

## Energy primitives

| ID | Pattern | Status | What happens | Cards it blocks |
|---|---|---|---|---|
| U12 | `MoveEnergy` with `distribution: "each"` | Refused at load | "MoveEnergy's only `distribution` is \"playerChoice\"". Moved Energy is conserved, so "each destination gets N" has no answer when the source runs out (D2) | (none) |
| U19 | `playerChoice` with an `amount` other than `"all"` (`AttachEnergy` or `MoveEnergy`) | Refused at load | "distribution 'playerChoice' divides `pool` and does not read `amount`"; write the number as `pool` | (none) |
| U13 | `AttachEnergy`: "attach N *different* types of Energy" (the `distinctTypes` idea) | Refused at load (unknown member) | "The JSON property 'distinctTypes' could not be mapped ..." No such field exists. **Needed by a real card, so to be built (D1)**; see below | Professor Sada |
| U14 | An unknown key in a legacy `filter` on a Pokémon-moving effect (for example `"category": "ancient"` on `AttachEnergy`) | **Open** | the card **loads**, and playing it ends in an `EngineFault` ("Unknown predicate check 'category'") after the turn has begun to change the game. The same card with a known key (`"type"`) works. Found by probe; a load check is the fix | Professor Sada, the Ancient Booster Energy Capsule |
| U22 | `energyAttachedBeyondCost` with an `EnergyMultiplier` | Runtime only | the multiplier is not applied; documented in energy-manipulation-schema | |

## Ordering and timing

| ID | Pattern | Status | What happens |
|---|---|---|---|
| U15 | `CopySupporter` that is not the last effect of its list | Refused at load | "CopySupporter has to be the LAST effect of its list" |
| U20 | Expecting the game to end the moment the opponent's last Pokémon is Knocked Out in the middle of a list | Runtime only (a rule, not a refusal) | later effects of the same list still run, including ones that ask a question, and the result is decided when the list finishes. Probably the intended rule (the whole attack resolves, then Knockouts count); recorded here so nobody relies on the opposite. A pinning test is planned (plan step 2.2) |

## Needed by a real card: "attach N different types" (U13, with U14)

The full public dataset (3,377 prints, 921 unique effect texts) has one text that needs it: **Professor Sada** (b3a-072), "Attach 3 different types of Energy from your
discard pile to your Ancient Pokémon in any way you like." Building it is more than one field, and the parts should be built in this order:

1. **Card tags.** The dataset marks cards with `special_tags` (`ancient` 17 prints, `ultra_beasts` 36, `future` 17); the engine has no concept of a card tag, so "your Ancient Pokémon" cannot be written. The same tag serves the Ancient Booster Energy Capsule (+40 HP) and the Ultra Beast cards (Lusamine). Until it exists, a `category` filter must be refused at load (U14).
2. **A pool with one Energy per type.** The player chooses which types (when the pile holds more than three) and then which Pokémon gets each Energy. That is two dependent choices, so it is either one new kind of choice or a loader expansion into several effects like Lunala's (`ExpandMoveAllEnergy`), and the pause table needs a row for it.
3. **A name other than `distinctTypes`**, which already means a player measure (Rising Star).

## Not a pattern, but easy to confuse with one

* `MoveEnergy` with `distribution: "playerChoice"` works (Lunala); an `id` on it records the receiving Pokémon (fixed in the Milestone 3 work).
* `amount: "all"` together with `playerChoice` is accepted and means "all of it"; the number to divide is `pool`.
