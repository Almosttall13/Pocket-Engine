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
| U01 | A player's choice inside a `FlipCoins` branch (`onHeads`, `onTails`, `perHeads`) | Refused at load | "'Heal' can ask a player to choose, but it is inside a FlipCoins branch ..." Way out: fixed or random targets, or choose before the flip and link with `id`/`ref` (targeting-schema §11.3), or - when the choice only matters on a success and nothing else follows it - flip first and act on the result at the top level (`FlipCoins` with no branch, then the effect with `condition: [{check: "triggered", ref}]`; coin-flip-schema "Flip first, then act on the result"; Electric Generator) | (none: Chinchou, Rillaboom and Absol are built flip-first) |
| U02 | A player's choice inside a `Reaction`'s `then` (**except** a standing `knockedOut` Reaction, built 2026-11-11 for Electrical Cord, and a standing `damaged` one, built 2026-12-25 for Jellicent) | Refused at load | the same message, "... inside a Reaction's `then` list" | (none known) |
| U03 | `EnergyDiscard` of unnamed Energy from a *chosen* Pokémon (two dependent choices in one effect) | Refused at load | "EnergyDiscard chooses a Pokemon and then may need to choose which Energy"; split it in two linked effects, or name the type | |
| U04 | `AttachEnergy` from the discard pile to a *chosen* Pokémon with an unnamed Energy type | Refused at load | "AttachEnergy from the Energy Discard Pile chooses a Pokemon and then may need to choose which Energy"; name the type (Volkner and Flame Patch do) or write `energyType: "random"` (Lusamine, built in G8: only the Pokémon is a decision) | |
| U05 | `MoveEnergy` to a *chosen* destination with unnamed Energy | Refused at load | "MoveEnergy chooses the receiving Pokemon and then may need to choose which Energy moves"; fix the destination or use `amount: "all"` | |
| U06 | Any other effect that would need two player choices | Runtime only (audited) | `NotSupportedException` while playing, as the backstop for a primitive registered from outside the engine. Audited in Milestone 3 (plan step 3.2): every built-in primitive that can take a chosen target was played with a chosen target and its other fields, and none needs a second decision that the loader does not already refuse (U03-U05, U25). Switch with a mismatched side is a different problem (U24) | |
| U21 | A choice remembered across turns | Not modeled (narrowed) | **The card shapes are built.** "Choose a spot ... at the end of your opponent's next turn, do 70 damage to (Knock Out) the Pokémon in the spot you chose" is a timed `Reaction` with `anchor: "spot"` (built 2026-12-08; reaction-schema "Spot Reactions"; Meowscarada ex and Armaldo are encoded in review-needed). "For each Pokémon you put into your hand, choose one to shuffle back" (May) is a `ShuffleIntoDeck` whose `exactly` reads the search's `ref`, and is released. What stays unmodeled: a choice of an EMPTY spot (only occupied spots are offered), a choice held for a later turn by anything but a spot Reaction, and nested continuation in general (D3) | (none known) |

## Results, `id` and `ref`

| ID | Pattern | Status | What happens |
|---|---|---|---|
| U07 | Reading, after a `FlipCoins`, an `id` that was produced inside one of its branches | Refused at load | "ref 't' is not defined earlier in scope". An `id` is visible to later effects of the same list and to effects nested under it, not the other way round |
| U08 | A reference to an `id` defined *later* in the list | Refused at load | "ref ... is not defined earlier in scope" |
| U09 | The same `id` on two effects of one list | Refused at load | "duplicate id" |
| U16 | A condition `subject` reference to an `id` that does not exist | Refused at load | "ref ... is not defined earlier in scope" |
| U17 | A `Reaction`'s `then` reading an `id` of the list that contains the `Reaction` | Refused at load | "ref ... is not defined earlier in scope" |
| U26 | An effect's own `condition` reading that effect's own `id` ("heal only if this heal ran") | Refused at load | "ref ... is not defined earlier in scope". A condition is decided *before* its effect runs, so it cannot see the effect's own result; read an earlier effect's id instead |
| U10 | A computed or referenced `Damage` `amount` (halve the remaining HP; damage equal to a result) | Refused at load | "Damage needs a numeric `amount`". Arithmetic and references are accepted by `Heal`, `Draw` and the other number readers, not by `Damage`; `VariableDamage` with `per` is the way to scale damage. Setting or halving the remaining HP is not damage: that is `SetRemainingHp` (Bidoof's Super Fang, Xatu) |
| U11 | A reference read inside a passive ability, a Stadium's standing effect, a `Reaction`'s own `condition`, or `appliesWhen` | Refused at load | "a reference to 'x' cannot be used here: this is read later, when the results of the effect list no longer exist". Results exist only while a list runs; these are read later, when the list is long gone (targeting-schema section 21). Proved for all four places | |

## Energy primitives

| ID | Pattern | Status | What happens | Cards it blocks |
|---|---|---|---|---|
| U12 | `MoveEnergy` with `distribution: "each"` | Refused at load | "MoveEnergy's only `distribution` is \"playerChoice\"". Moved Energy is conserved, so "each destination gets N" has no answer when the source runs out (D2) | (none) |
| U19 | `playerChoice` with an `amount` other than `"all"` (`AttachEnergy` or `MoveEnergy`) | Refused at load | "distribution 'playerChoice' divides `pool` and does not read `amount`"; write the number as `pool` | (none) |
| U13 | `AttachEnergy`: "attach N *different* types of Energy" (the `distinctTypes` idea) | Refused at load (unknown member) | "The JSON property 'distinctTypes' could not be mapped ..." No such field exists. **Built 2026-11-11 under another name**, `differentTypes` (Professor Sada); the name `distinctTypes` stays refused | Professor Sada |
| U14 | An unknown key in a legacy `filter` on a Pokemon-checking effect (`AttachEnergy`, `MoveEnergy`, `EnergyMultiplier`), for example `"category": "ancient"` | Refused at load | "unknown key 'category': a filter here checks the Pokemon, so it can only use ..." (fixed in Milestone 3; it used to load and end in an `EngineFault` when the card was played). The card tag it was reaching for is not modeled: see below | Professor Sada, the Ancient Booster Energy Capsule |
| U22 | `energyAttachedBeyondCost` with an `EnergyMultiplier` | Runtime only | the multiplier is not applied; documented in energy-manipulation-schema | |
| U23 | `AttachEnergy` with a `distribution` and `source: "discardPile"` (divide Energy from the discard pile among several Pokemon) | Refused at load | "a `distribution` attaches new Energy and does not take it out of the Energy Discard Pile ..." Found in step 1.3: it used to load and attach Energy while leaving the pile full, so Energy was created from nothing. No card needs it (Professor Sada is the nearest, and needs the build described below) | (Professor Sada, later) |
| U24 | `Switch` whose `destination` query reads the other player's Bench than the one whose Active `target` names | Refused at load | "the replacement comes from the Bench of the player whose Active is switched (...), but this query reads the ... Bench: set its `owner`". Found by the step 3.2 audit: it used to load, and playing it ended in an `EngineFault` ("the target is not on the Bench") after the choice was answered | |
| U25 | `MoveDamage` to a chosen `destination` (a second choice in one effect) | Refused at load | "the Pokemon that receives the damage is fixed ('self' or a ref), not chosen - a second choice in one effect cannot be resumed". Already refused before Milestone 3; recorded here so it is not forgotten | |

## Ordering and timing

| ID | Pattern | Status | What happens |
|---|---|---|---|
| U15 | `CopySupporter` that is not the last effect of its list | Refused at load | "CopySupporter has to be the LAST effect of its list" |
| U27 | `Choose` ("Choose 1: ① ... ②") anywhere but as the LAST top-level effect of a Supporter, an Item, an attack or an Ability the player uses: in the middle of a list, in a coin flip branch, a Reaction, another option, a passive Ability, a Tool or a Stadium | Refused at load | "Choose has to be the LAST top-level effect of a Supporter's or an Item's `effects`". The option runs when the list is over, in its own frame; running it mid-list would need the general nested continuation that is out of scope |
| U28 | `SearchRandom` / `Search` with an opponent-side `target` or the opponent's discard pile: "put a random Item card from your opponent's discard pile into your hand" | Refused at load | "reads only your own deck or discard pile; an opponent-side `target` would be ignored, so it is refused". A search used to read YOUR pile whatever `target` said (Thieving Machine took your own Item). **Built 2026-11-22 as its own effect:** `TakeRandomFromOpponentDiscard` (the card changes owner; see the authoring guide), so Thieving Machine no longer needs this shape; the refusal stays for every other search | Team Rocket's Thieving Machine (B4A-067) |
| U29 | A general optional step ("you may ...") in the MIDDLE of an effect list, in a coin flip branch, a Reaction or an attack: there is no yes/no choice there | Not modeled | **The common case is built (2026-11-18, Rotom Dex A3-145):** a "you may" that ends the list is a `Choose` with the step as one option and an option with NO effects as the decline ("Look at the top card of your deck. Then, you may shuffle your deck" is `LookAtDeck`, then a `Choose` of `ShuffleDeck` or nothing); `ShuffleDeck` is the new effect, and a `Choose` option may now be empty so long as one option has an effect. What stays unmodeled is the same position limit as U27: a "may" that is not last. No card needs it today. | (none known) |
| U30 | A `Reaction` with `anchor: "spot"` that is standing (no `duration`, or `permanent`), answers an event that is not announced to the whole board (`damaged`, ...), has a `binding`, or targets every Pokemon | Refused at load | "a Reaction with `anchor: \"spot\"` ...", naming what to change. A spot reaction is left for a while by an attack or a Trainer and hears only `endOfTurn`, `pokemonCheckup` and `startOfTurn`; it marks one spot |
| U20 | Expecting the game to end the moment the opponent's last Pokémon is Knocked Out in the middle of a list | Runtime only (a rule, not a refusal) | later effects of the same list still run, including ones that ask a question, and the result is decided when the list finishes. Probably the intended rule (the whole attack resolves, then Knockouts count); recorded here so nobody relies on the opposite. A pinning test is planned (plan step 2.2) |

## Needed by a real card: "attach N different types" (U13, with U14)

The full public dataset (3,377 prints, 921 unique effect texts) has one text that needs it: **Professor Sada** (b3a-072), "Attach 3 different types of Energy from your
discard pile to your Ancient Pokémon in any way you like." Building it is more than one field, and the parts should be built in this order:

1. **Card tags: built (Set Coverage - Round 3, G1).** The dataset marks cards with `special_tags` (`ancient` 17 prints, `ultra_beasts` 36, `future` 17, `dual_type` 2). A Pokémon card now carries `tags` from `data/vocabulary/tags.json`, and the `tag` check reads them (a condition or a query filter), so "your Ancient Pokémon" can be written; see "Card tags" in `authoring-cards-and-effects.md`. A `category` filter is still refused at load (U14).
2. **A pool with one Energy per type.** The player chooses which types (when the pile holds more than three) and then which Pokémon gets each Energy. That is two dependent choices, so it is either one new kind of choice or a loader expansion into several effects like Lunala's (`ExpandMoveAllEnergy`), and the pause table needs a row for it.
3. **A name other than `distinctTypes`**, which already means a player measure (Rising Star).

## Not a pattern, but easy to confuse with one

* `MoveEnergy` with `distribution: "playerChoice"` works (Lunala); an `id` on it records the receiving Pokémon (fixed in the Milestone 3 work).
* `amount: "all"` together with `playerChoice` is accepted and means "all of it"; the number to divide is `pool`.
