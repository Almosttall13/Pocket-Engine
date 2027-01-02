# Authoring Cards & Effects: A Practical Guide

This is a training doc for anyone adding a new card to the engine. It
explains the shape of a card JSON file, how effects are built out of a
small set of reusable pieces, and the conventions that keep every card
readable by the same engine code — no card-specific logic required.

New here? [Write your first card](authoring-start.md) is the short version, with an
example of each common kind of card.

If you only read one section, read **"Six things that trip people up"**
near the end. Everything else is reference material you'll come back to.

---

## 1. The big picture

A card is a JSON object. Its behavior — what an attack does, what an
ability does, what a Trainer card does — is expressed entirely as a list
of **effects**, not code. The engine reads that list and executes it the
same way for every card, whether it's dealing damage, moving Energy, or
flipping a coin.

This works because effects are **composable**: a small number of effect
*types* (Damage, Heal, AttachEnergy, FlipCoins, …) can be combined,
chained, and nested to express almost any card text. Your job as a card
author is to describe *what* the card does declaratively; the engine
figures out *how* to run it — including pausing for a player decision and
resuming later, which you never have to think about directly.

```
Card JSON  →  loaded & validated  →  list of Effects  →  engine executes them
```

---

## 2. Anatomy of a card file

A card-set file has two top-level fields and a list of cards:

```json
{
  "setId": "A1",
  "setVersion": 1,
  "cards": [ { ... }, { ... } ]
}
```

**Names that must agree** (a test checks all three for every file under `data/cards`):

- `setId` is the set's code as printed on its cards: `A1`, `A1a`, `B2A`, `P-A`, `P-C`. Never a project nickname.
- a card's `id` is its `setId`, a dash and its number: `A1-141`, `P-A-005`, `B2-096`. A card is looked up everywhere by its key, `setId:id` (`A1:A1-141`).
- the file name is the id in lower case, a dash, a kind letter (`p` Pokémon, `i` Item, `s` Supporter, `st` Stadium) and the name: `a1-141-p-mankey.json`.

Deck lists (`data/decks/*.json`) name a card by `set` and `name`. If the set has several cards of that name (Eevee has three prints in A1), the entry
must also say `"id": "A1-206"`; without it the deck is refused as ambiguous rather than settled by whichever print loaded first.

Each card has an `id`, a `name`, a `cardType` (`"pokemon"` or
`"trainer"`), and a nested object matching that type:

```json
{
  "id": "A1-105",
  "name": "Blitzle",
  "cardType": "pokemon",
  "pokemon": {
    "stage": "basic",
    "hp": 60,
    "types": ["lightning"],
    "attacks": [
      {
        "id": "spark",
        "name": "Spark Strike",
        "cost": ["lightning"],
        "damage": 0,
        "effects": [ /* ... */ ]
      }
    ],
    "abilities": [ /* optional, same "effects" shape */ ]
  }
}
```

```json
{
  "id": "A1-301",
  "name": "Potion",
  "cardType": "trainer",
  "trainer": {
    "kind": "item",
    "effects": [ /* ... */ ]
  }
}
```

Attacks, abilities, and Trainer cards all boil down to the same thing: a
list under `"effects"`. Everything below is about what goes in that list.

A Trainer can also declare `playCondition` next to `effects`. Every condition must hold before the card can be played from hand. The engine checks the same conditions when it generates legal actions and when it accepts a submitted play. An individual effect's `condition` controls that effect during resolution, including when another card copies it.

---

Editors can validate a card file against `schemas/card.schema.json` (JSON Schema 2020-12; add `"$schema": "../../../schemas/card.schema.json"` to a set file, or map `data/cards/**` to it in the editor). It catches a misspelt effect `type` or key and a misplaced field; what a value may be (a target, an amount, a duration) is still checked at load. A released card also passes the review gate: see `docs/reviewing-cards.md`.

## 3. Anatomy of one effect

Every effect is a JSON object with a `type` and type-specific fields.
Three fields are shared across almost all of them:

```json
{
  "type": "DamageModifier",
  "direction": "incoming",
  "binding": "instance",
  "target": "self",
  "amount": -10,
  "duration": "permanent",
  "condition": [ /* optional */ ],
  "id": "myId"          // optional, see §6
}
```

- **`type`** — which primitive runs (`Damage`, `Heal`, `AttachEnergy`, …).
- **`target`** — *what* the effect acts on. See §4 — this is the part
  that has the most nuance.
- **`condition`** *(optional)* — an array of conditions, ANDed, that gate
  whether the effect runs at all. **The engine checks it for every effect**
  (the two exceptions read it later, at a different moment: `DamageModifier`
  folds it into the damage it adds, and `Reaction` reads it when its event
  happens). A condition can be about the board, about a Pokémon an earlier
  effect chose, or about an earlier effect's result - see §6.1 - and can use
  `negate`, `anyOf` and `allOf` for "not" and "or" (§6.2).
- **`id`** *(optional)* — exposes this effect's result so a *later*
  effect in the same list can reference it. See §6.

Everything else on an effect is specific to its `type` — `amount` for
`Heal`/`Damage`, `energyType`/`source`/`destination` for `MoveEnergy`,
`onHeads`/`onTails` for `FlipCoins`, and so on. §7 is a quick catalog.

---

## 3a. Which fields each primitive takes

An effect is one flexible record, so the loader cannot tell from its shape that `Draw` has no `energyType`. `EffectFields` (in `src/PocketEngine/Effects/EffectFields.cs`) lists the fields each audited primitive reads, and **the loader refuses any other field on those primitives**, naming the ones they do take. A primitive marked "not audited yet" is not checked, so a field it ignores loads and does nothing; the only ones left are passive-only (they never run, and a reference in a passive is refused at load, U11 in `unsupported-patterns.md`). When you make a primitive read a new field, add it to its row in the same change. The table is generated (`POCKET_UPDATE_DOCS=1` rewrites it).

<!-- field-table:begin (generated from EffectFields.cs; POCKET_UPDATE_DOCS=1 rewrites it) -->
| Primitive | Fields it reads (besides `type`, `id`, `condition`) |
|---|---|
| `ApplyStatus` | `target`, `status`, `statuses`, `pick`, `recoveryCoins`, `poisonDamage`, `chance` |
| `ArrangeDeckTop` | `count`, `per`, `target` |
| `AttachEnergy` | `amount`, `target`, `energyType`, `source`, `filter`, `distribution`, `pool`, `differentTypes`, `perRecipient` |
| `AttachTool` | `target` |
| `ChangeEnergyType` | `target` |
| `ChangeNextEnergy` | `target`, `energyTypes` |
| `Choose` | `options` |
| `CoinModifier` | not audited yet: any field loads, so check its section of this guide |
| `CoinReroll` | not audited yet: any field loads, so check its section of this guide |
| `CopyAttack` | `copyFrom`, `onUnpayable`, `requireCost` |
| `CopySupporter` | `source` |
| `CostModifier` | `amount`, `appliesWhen`, `attackId`, `binding`, `costType`, `duration`, `energyType`, `target` |
| `CreateCard` | `card`, `tag`, `destination`, `target` |
| `Damage` | `amount`, `per`, `target`, `chance` |
| `DamageModifier` | `amount`, `appliesToBench`, `appliesWhen`, `attackId`, `binding`, `direction`, `duration`, `nonStackingGroup`, `target` |
| `DamagePrevention` | `binding`, `direction`, `duration`, `includesAbilityDamage`, `target` |
| `Denial` | `appliesWhen`, `attackId`, `binding`, `deny`, `duration`, `gate`, `pick`, `scope`, `statuses`, `target` |
| `Devolve` | `target` |
| `Discard` | `target`, `filter`, `destination`, `beforeDamage` |
| `Draw` | `amount`, `per`, `target` |
| `EarlyEvolution` | `binding` |
| `EffectPrevention` | `direction`, `duration`, `target` |
| `EndTurn` | none |
| `EnergyDiscard` | `target`, `energyType`, `amount` |
| `EnergyMultiplier` | not audited yet: any field loads, so check its section of this guide |
| `EvolveFromDeck` | `target`, `filter` |
| `EvolveFromHand` | `target`, `skipStage` |
| `EvolvesAs` | `binding`, `card` |
| `ExtraRandomPick` | `amount`, `attackId`, `duration` |
| `FlipCoins` | `coins`, `mode`, `onHeads`, `onTails`, `perHeads`, `target` |
| `ForceNextCoin` | none |
| `Heal` | `amount`, `target`, `filter`, `chance` |
| `HpModifier` | not audited yet: any field loads, so check its section of this guide |
| `KnockOut` | `target` |
| `KnockoutDestination` | `destination` |
| `KnockoutPoints` | `amount` |
| `LookAtDeck` | `target`, `count`, `take`, `destination`, `remainder`, `filter` |
| `MoveDamage` | `target`, `destination`, `amount` |
| `MoveEnergy` | `amount`, `source`, `target`, `destination`, `energyType`, `energyTypes`, `filter`, `distribution`, `pool`, `perRecipient` |
| `PreviousEvolutionAttacks` | not audited yet: any field loads, so check its section of this guide |
| `PutOnBench` | `target` |
| `Reaction` | `anchor`, `binding`, `duration`, `on`, `target`, `then` |
| `ReduceDamage` | `amount` |
| `RemoveStatus` | `target`, `status`, `pick` |
| `RepeatAttack` | `amount` |
| `RerollNextEnergy` | none |
| `RetreatCost` | `amount`, `appliesWhen`, `attackId`, `binding`, `costType`, `duration`, `energyType`, `target` |
| `ReturnPokemon` | `target`, `destination` |
| `ReturnTrainerToHand` | none |
| `RevealDeck` | `target`, `count`, `filter`, `public`, `remainder` |
| `RevealHand` | `target`, `filter`, `public`, `count` |
| `Search` | `count`, `destination`, `filter`, `source`, `target` |
| `SearchRandom` | `count`, `destination`, `filter`, `source`, `target` |
| `SetRemainingHp` | `target`, `amount` |
| `ShuffleDeck` | `target` |
| `ShuffleHandIntoDeck` | `target` |
| `ShuffleIntoDeck` | `target`, `public`, `beforeDamage` |
| `StatusDamageModifier` | `amount`, `binding`, `status` |
| `SurviveKnockout` | `amount` |
| `SwapWithDeck` | `filter`, `target` |
| `Switch` | `target`, `destination`, `chooser` |
| `TakeRandomFromOpponentDiscard` | `count`, `filter` |
| `ToolSlots` | `amount`, `binding` |
| `VariableDamage` | `amount`, `amounts`, `per`, `target`, `direction` |
| `WeaknessMultiplier` | `amount`, `binding` |
<!-- field-table:end -->

Some field names mean different things on different primitives. These are the ones that catch people out:

| Field | Meaning, by primitive |
|---|---|
| `amount` | Usually a number. `"all"` on `EnergyDiscard` and `MoveEnergy`; `"playerChoice"` where the player decides how much. |
| `pool` | With `distribution: "playerChoice"`: the total units the controller splits among the candidates. A number, or `{"ref": id}` for what an earlier effect produced. |
| `pick` | `"random"`: the engine chooses instead of the card naming one. `ApplyStatus`: one Special Condition from `statuses` not already on the target. `Denial`: one of the target's attacks. |
| `take` | `LookAtDeck` only: how many of the looked-at cards the player chooses to put in the hand. `remainder` says where the rest go. |
| `public` | `ShuffleIntoDeck` and `RevealHand`: show the cards to both players (without it, shuffled-in cards are face down and a revealed hand is shown only to its owner). |

---

## 4. Targeting: what a `target` field can look like

`target` answers two questions: **what pool of candidates qualifies**,
and **how many get picked, and by whom**. Most of the time you don't need
to spell both out — a keyword shorthand covers it.

### 4.1 Keyword shorthand (the common case)

| Keyword | Means |
|---|---|
| `"self"` | The Pokémon using this attack/ability. |
| `"activeSelf"` | Your Active Pokémon. |
| `"activeOpponent"` | Opponent's Active Pokémon. |
| `"benchSelf"` / `"benchOpponent"` | Every Pokémon on that bench (an "each" effect — no choice). |
| `"allSelf"` / `"allOpponent"` | Active + Bench on that side (also "each" — no choice). |
| `"chooseOwn"` | You pick 1 of your own Pokémon (Active or Bench). Raises a decision when more than one qualifies. |
| `"chooseOpponent"` | Same, but you pick 1 of the *opponent's* Pokémon. |
| `{ "type": "self" }` | The Pokémon using this attack/ability — the object form of `"self"`. Required (instead of the bare string) for `Discard`; accepted interchangeably with `"self"` everywhere else. |
| `{ "ref": "someId", "of": "target" }` | Reuse a target an *earlier* effect in this list already resolved. See §6. |

A plain keyword is a string. It becomes an object when a plain string
can't express what you need — referencing an earlier result (`ref`) or
self-discarding (`{"type": "self"}`) are the two cases you'll hit most.

**Targeting a specific species** (e.g. "your Dragonite") is *not* a
keyword or a special object shape — write it as a canonical `query`
with a `name` filter (§4.2):
```json
{ "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "self",
             "filters": [ { "check": "name", "value": "Dragonite" } ] },
  "selection": { "cardinality": { "mode": "exactly", "value": 1 } } }
```

> **Any other object is refused at load.** An object target must have `ref`,
> `query` or `type`; anything else (for example `{ "selector": "chooseOwn", "filter": {...} }`,
> a shape from old design notes) stops the card from loading and says so. If a
> target is anything fancier than a keyword, `ref`, or `{"type": "self"}`, write
> a full `{query, selection}` object.

### 4.2 Canonical object form (when you need more control)

When a keyword doesn't cut it — you need a **filter** on top of a zone,
or a **specific prompt/chooser**, use the full form:

```json
{
  "query": {
    "entity": "pokemon",
    "zone": { "location": "bench" },
    "owner": "self",
    "filters": [ { "check": "type", "value": "water" } ]
  },
  "selection": {
    "cardinality": { "mode": "exactly", "value": 1 },
    "selectionMode": "choose",
    "chooser": "controller",
    "prompt": "Choose one of your Benched Water Pokémon"
  }
}
```

- **`query`** finds the *candidates*: what entity (`pokemon`, `energy`,
  `card`), what zone, whose side, and any `filters` narrowing them
  further.
- **`selection`** decides *how many* get picked and *who* picks:
  - `cardinality.mode`: `"exactly"` (a fixed count), `"all"` (everyone
    who qualifies, no decision), `"playerChoice"` (any number in a
    `min`/`max` range), or `"distribute"` (split a pool across several
    targets).
  - `selectionMode`: `"choose"` (a player decides) or `"random"` (the
    engine picks).
  - `chooser`: `"controller"` (the effect's owner picks) or `"opponent"`
    (the other player picks — e.g. Sabrina forcing a switch).
  - `prompt`: the text shown to whoever is choosing.

**You will not always write the full form by hand.** Most cards only
need a keyword. Reach for the canonical form specifically when: you need
to narrow *which Pokémon* qualify (not what energy is on them), or a
chooser other than the default, or a custom prompt.

**Narrowing candidates means `filters` *inside* `query` — nowhere else.**
For an ordinary single-target effect (`Damage`, `Heal`, `ApplyStatus`,
`AttachEnergy` to one Pokémon, and so on), the only thing that narrows a
pool of candidates is the `filters` array in the `query`, exactly as in
the example above (and as in Lilligant's real card). A `"filter": {...}` written next to a
keyword like `"target": "chooseOwn"` looks plausible but is **refused at
load** on an effect that does not read it.
(A handful of effect types *do* have their own top-level `filter` field
with its own meaning — `Search`, `MoveEnergy`, `Discard`, and the
"distributed" form of `AttachEnergy`. Those are the exceptions, not a
general-purpose alternative to `query.filters`.)

**One important rule: a real decision only gets raised when one
genuinely exists.** If `"chooseOwn"` only has one candidate on the board,
the engine picks it automatically — no pause, no prompt. You don't need
to special-case "what if there's only one."

---

## 5. `filter` vs `condition` — the distinction that matters

These two get confused constantly because they use the *same* predicate
vocabulary (`type`, `stage`, `category`, `isEx`, `tag`, `toolAttached`, energy
counts, etc.) — the difference is **structural**, not about which checks
are available:

- **`filter`** narrows a **selection among several candidates**. It lives
  inside a `query` and answers "which of these several things qualify?"
  (e.g. "which Benched Pokémon are Water-type" before the player picks
  one).
- **`condition`** gates whether an effect **on a single, already-fixed
  slot** applies at all (e.g. "only pay off if your Active is a
  Water-type" — there's no candidate set to narrow, `self`/`activeSelf`
  is already one specific Pokémon).

Rule of thumb: if there's a *pool to narrow before someone picks*, that's
a `filter`. If there's *one fixed thing whose eligibility you're
checking*, that's a `condition`.

```json
// filter: narrowing a pool of several Benched Pokémon before picking one
// (the filter lives inside query - see §4.2's warning about this)
{
  "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self", "filters": [ { "check": "type", "value": "water" } ] },
  "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" }
}

// condition: gating a fixed-slot effect (activeSelf is already ONE Pokémon)
{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 30, "duration": "instant",
  "condition": [ { "subject": "self", "check": "type", "value": "water" } ] }
```

---

## 6. Composability: `id` and `ref`

Any effect may carry `"id": "<name>"`. A **later** effect in the *same*
effect list may then reference what that effect resolved to, instead of
resolving its own target independently:

```json
{ "ref": "<name>", "of": "target" }   // reuse the RESOLVED TARGET
{ "ref": "<name>", "of": "count" }    // reuse a COUNT it produced
```

This is how you write "choose a Pokémon, then do something *to that same
Pokémon*" without asking the player to choose twice, and it's the
backbone of a lot of two-step card text:

```json
{
  "effects": [
    {
      "id": "chosen",
      "type": "Heal",
      "target": "chooseOwn",
      "amount": 30
    },
    {
      "type": "RemoveStatus",
      "target": { "ref": "chosen", "of": "target" }
    }
  ]
}
```
*"Heal 30 damage from 1 of your Pokémon, and it recovers from all Special
Conditions."* The player picks once; `RemoveStatus` reuses that pick.

*The full contract, with what is refused, is in §6a; this section is the how-to.*

**Scope**: an `id` is visible to later effects in the same list, and to
effects nested inside it (a `FlipCoins`'s `onHeads` can reference the
`FlipCoins` effect's *own* `id`, since the target is pinned before any
coin is flipped). It is **not** visible outside that list.

**When to use `ref` vs a fresh `chooseOwn`:** if the card's own wording
says "it" or "that Pokémon" — referring back to something already
chosen — use `ref`. If it's naming an *independent* choice ("and then
choose a different Pokémon…"), give that effect its own target and let it
raise its own decision.

### 6.1 What a result holds, and how to read it

An `id` can leave up to three kinds of result, depending on the effect that
made it (each primitive declares which; see `effect-contract.md`):

| Kind | What it is | Read it as |
|---|---|---|
| **selection** | the Pokémon (or cards) it resolved | `{"ref": id, "of": "target"}` in `target`, `destination`, a MoveEnergy `source`; `{"ref": id}` as a condition `subject` |
| **number** | heads flipped, Energy moved or discarded, cards drawn, damage dealt | `{"ref": id, "of": "count"}` in `amount`, `coins`, `pool`, `per`, or a condition `value` |
| **verdict** | whether a coin flip met its success criterion (any heads; with `"mode": "all"`, every coin) | `{"ref": id, "of": "triggered"}` as a number (1 / 0), or the `triggered` condition |

Asking for a kind the effect never produces (`"of": "count"` on a `Heal`) is
a **load error** that names the effect and what it does produce. So are an
unknown `of`, a reference to an id defined later (or not at all), and a
reference where results no longer exist (a passive ability, a `Reaction`'s
own `condition`, `appliesWhen`).

**A selection is checked again every time it is used.** A Pokémon that has
been Knocked Out, or has left the zone it was chosen from (a Benched Pokémon
that was then switched Active), is dropped; the effect then sees nothing and
does nothing. It never errors. A result survives a pause and a save/load.

**Selecting without acting.** To choose a Pokémon and use it later, give the
choosing effect the `id`. When the card's text has no action for that first
choice, `{"type": "Heal", "amount": 0, ...}` with a query target is the
existing way to write a selection-only step.

Conditions that read results (all go in the `condition` array of the effect
they gate; an effect cannot read its own result, because its condition is
decided before it runs):

| Write | Holds when |
|---|---|
| `{"subject": {"ref": "p"}, "check": "damage", "operator": ">", "value": 0}` | the Pokémon chosen earlier (`p`) has damage **now**. A Pokémon that is no longer a legal target makes the condition false, whatever the `quantifier` |
| `{"check": "selected", "ref": "p"}` | the selection still has a member (none to choose from, or the Pokémon is gone, is "no") |
| `{"check": "ran", "ref": "x"}` | effect `x` ran (it was not skipped by its own condition, and did not find nothing to do: a `Switch` with nobody on the Bench to switch in has not run, so "if you do" reads false) |
| `{"check": "resultCount", "ref": "x", "operator": ">=", "value": 1}` | the number `x` produced compares as written |
| `{"check": "triggered", "ref": "f"}` | the coin flip `f` succeeded |
| `"value": {"ref": "d", "of": "count"}` on any numeric check | the comparison uses an earlier result as the number |

`selected`, `ran` and `triggered` are yes/no checks: add `"value": false` for
"not". `MoveEnergy` can also take its Energy **from** a chosen Pokémon:
`"source": {"ref": "donor", "of": "target"}` (a keyword such as `"benchSelf"`
still works). A card with a reference source is always playable; if the chosen
Pokémon holds nothing, the effect simply moves nothing.

### 6.1a Reading a result that was skipped, is stale, or is out of scope

The composition contract in one table. Every row is run by `CompositionMatrixTests` (the grid of reads against situations is in `composition-matrix.md`) or by `CompositionInteractionTests`; none of it is a guess.

| Situation | What a read sees |
|---|---|
| The producer was **skipped by its own `condition`** (or could do nothing: a `Switch` with no Benched Pokémon) | `ran` is false; `selected` is false; a `target`, `destination`, `source` or `subject` read is an empty set (the effect does nothing; a `subject` condition is false **even with `quantifier: "none"`**); a number read (`amount`, `coins`, `pool`, `per`, `value`, `resultCount`) is **0**; `triggered` is false. Nothing is asked and nothing faults. |
| The Pokémon it selected has since been **Knocked Out or left the zone** | a selection read is empty (the effect does nothing; it does **not** fall through onto the Pokémon that replaced it); `selected` is false; a `subject` condition is false. `ran` stays **true** (it asks whether the effect ran, not whether its Pokémon is still there). Numbers and verdicts do not go stale. |
| The list **pauses** (a choice, a promotion after a Knockout, a division of Energy) | results survive the pause, and a save and load at the pause; the effects after it read exactly what they would have read without it. A list that Knocks Out the opponent's Active and then reads the id sees `ran` true and the Knocked Out Pokémon as nothing. In an attack the promotion waits until the whole attack is over, so later effects see no Active in that spot. |
| The producer is **inside a branch** (`onHeads`, `onTails`, `perHeads`) | its `id` is visible only to later effects **of the same branch**; reading it after the branch is refused at load (U07). Produce it before the flip, and link with `id`/`ref`, if the outside needs it. |
| The reader is **inside a branch** | it reads normally. A reader that can ask a player to choose (a MoveEnergy with a reference `source`, a divided AttachEnergy, anything in the pause table) is refused there at load (U01), whether or not it would have needed to ask. |
| **Two Pokémon of one list are Knocked Out** (both Actives) | the player whose turn it is promotes first, then the opponent; the rest of the list runs after both have promoted (for an Ability or a Trainer card; an attack's list runs to its end first, and then both promote). With one Benched Pokémon the promotion needs no question. |
| **The game is decided** in the middle of a list | the rest of the list still runs, including a later effect that asks a question; the result is settled when the list is finished (U20). |

### 6.2 "Not" and "or"

Entries of a `condition` array are ANDed. Two optional fields cover the rest:

* `"negate": true` on any entry turns it around. It is applied last, after a
  `quantifier`: `{"subject": "benchSelf", "check": "damage", "operator": ">", "value": 0, "negate": true}`
  is "none of your Benched Pokémon has damage... or there are none".
* `{"anyOf": [ ... ]}` holds when at least one member does; `{"allOf": [ ... ]}`
  when every member does (only needed inside an `anyOf`). An entry is a
  `check`, an `anyOf` or an `allOf`, never a mix, and a group carries nothing
  but `negate`. Groups nest. `"anyOf": [...], "negate": true` is "neither".

Careful with `negate` and a chosen Pokémon: the plain check about a Pokémon
that is gone is false, so its negation is **true**. If the card means "it is
there and ...", say so: `[{"check": "selected", "ref": "p"}, {..., "negate": true}]`.

### 6.2b Arithmetic

A number that depends on the board or an earlier result is written as a measure or an expression instead of a literal (see `targeting-schema.md` section 21):

```json
{ "type": "Heal", "target": "activeSelf",
  "amount": { "op": "product", "args": [ 10, { "subject": "activeSelf", "count": "energyAttached" } ] } }
```

`op` is `sum`, `product`, `min`, `max` or `difference` (exactly two arguments, first minus second); arguments nest. "At most 40, 10 for each Energy" is a `min` of `40` and the `product`. Results never go below 0. `per` still works for `Draw` and variable damage with a plain number `amount`; anything else uses an expression, and the two cannot be mixed. `Damage`, `HpModifier` and `CostModifier` keep requiring a literal.

### 6.3 Worked examples

`docs/examples/composed-effects.json` holds three small cards, loaded and
played by the test suite (`ComposableEffectTests`), so they cannot drift from
the engine:

* **Field Medic** - choose a Benched Pokémon, heal it, and draw only if it has
  no damage afterwards (`selected`, a reference `subject`).
* **Energy Courier** - choose a Benched Pokémon, move all its Energy to the
  Active Pokémon, and heal only if any Energy moved (reference `source`,
  `resultCount`).
* **Lucky Charm** - flip 2 coins; heal on any heads; draw if both were tails
  **or** the Active has no damage afterwards (`triggered`, `anyOf`).

---

## 6a. The composition contract

This is the whole contract for effects that depend on one another, in one place. §6 and §8 are the how-to; this section is what the engine promises and what it refuses. Each rule is run by a test (named in brackets); everything refused is a row of `unsupported-patterns.md`, and what every kind of read sees in every situation is the grid in `composition-matrix.md`.

1. **What an `id` exposes.** An effect that carries an `id` leaves up to three results: the **Pokémon it selected** (`Targets`), a **number** (`Count`: damage dealt, cards drawn, Energy moved) and a **verdict** (`Verdict`: a coin flip came up heads). Which primitive leaves which is the table in §6.1. [`ResultContractTests`]
2. **Who can see it.** Later effects of the same list, and effects nested under the producer (a `FlipCoins` branch sees the `FlipCoins`'s own `id`). Not an `id` defined later (U08), not the same `id` twice (U09), not an `id` produced inside a branch read after it (U07), not an enclosing list's `id` from a `Reaction`'s `then` (U17). [`UnsupportedPatternsTests`, matrix column "producer inside a branch"]
3. **Which read needs which result.** A *Pokémon* read (`target`, `destination`, a `MoveEnergy` `source`, a condition `subject`, a query's `selectedBy`) needs `Targets`. A *number* read (`amount`, `coins`, `pool`, `per`, a condition `value`, `resultCount`) needs `Count`. `triggered` needs a verdict; `ran` and `selected` accept any. `Damage` takes only a written number (U10): scale damage with `VariableDamage` and `per`. [`CompositionMatrixTests`]
4. **One decision per effect.** A primitive asks a player at most one thing. "Choose a Pokémon, then choose which Energy" is two effects linked by `id`/`ref`; the known two-stage shapes are refused when the card loads (U03, U04, U05, U25), and every other primitive was audited for it (U06). [`UnsupportedPatternsTests`]
5. **Where a decision may appear.** Not inside a `FlipCoins` branch or a `Reaction`'s `then` (U01, U02): choose before the flip and link with `id`/`ref`, or, when the choice only matters on a success, flip first with a branch-less `FlipCoins` and put the choosing effect at the top level with `condition: [{check: "triggered", ref}]` (coin-flip-schema, "Flip first, then act on the result"; Electric Generator). Not remembered across turns or repeated once per item (U21, nested continuation, out of scope). A reader that *can* ask is refused inside a branch even if it would not have needed to. [`UnsupportedPatternsTests`, matrix]
6. **A condition is decided before its effect runs**, so it can read any earlier `id` but never its own (U26). The same holds for `appliesWhen` and a `Reaction`'s own `condition`, and for anything read later than the list (a passive ability, a Stadium's standing effect): no results exist there, so a reference is refused at load (U11). [`UnsupportedPatternsTests`]
7. **A skipped or stale result reads as empty, 0 or false, never as an error.** A producer skipped by its own `condition`: `ran` and `selected` and `triggered` are false, a Pokémon read is empty (the effect does nothing; a `subject` is false even with `quantifier: "none"`), a number read is 0. A producer whose Pokémon has since been Knocked Out or left play: the read is empty, it does **not** fall through onto the replacement, and `ran` stays true. [§6.1a, `CompositionMatrixTests`, `CompositionInteractionTests`]
8. **Results survive a pause and a save and load.** A list that pauses (a choice, a promotion after a Knockout, a division of Energy) continues with the same results, and a game saved at the pause and loaded again continues identically. Nothing random is drawn before a decision (a `chance` is rolled after it), so answering never re-rolls. [`CompositionMatrixTests` (save/load column), `PauseContractTests`, `ContinuationMatrixTests`]
9. **A list always finishes.** Knocking out the last Pokémon does not stop the list: later effects still run, including one that asks a question, and the game is decided when the list is done (U20). [`CompositionInteractionTests`]
10. **Fields are audited.** For every primitive in `EffectFields`, a field it does not read is refused at load, not ignored; a `filter` that is read as Pokémon checks accepts only keys that are Pokémon checks (U14); a divided Energy effect reads `pool`, not `amount` (U19). A primitive that produces a result and has no row there fails the build. [`FieldAuditTests`]
11. **Everything else is refused, by name.** If it is not in `unsupported-patterns.md` and not accepted by the tests above, it is a defect to report, not a restriction to work around.

## 7. Effect catalog (quick reference)

| Type | Does | Key fields |
|---|---|---|
| `Damage` | Flat, direct damage, independent of the attack's own cost/base damage. | `target`, `amount` |
| `Heal` | Removes damage counters. | `target`, `amount` |
| `ApplyStatus` | Inflicts a Special Condition. | `target`, `status` |
| `RemoveStatus` | Clears all Special Conditions from the target. | `target` |
| `AttachEnergy` | Attaches Energy from the Energy Zone or discard pile. `amount` (default 1) Energy go onto the one target, each as its own attachment: "Take 2 [F] Energy from your Energy Zone and attach it to this Pokemon" is `amount: 2` (Pupitar, Rika). | `target`, `energyType`, `amount`, `source` |
| `MoveEnergy` | Moves already-attached Energy between Pokémon. | `source`, `destination`, `energyType`, `amount`, `filter` |
| `EnergyDiscard` | Discards attached Energy. | `target`, `energyType`, `amount` |
| `Discard` | Discards cards, a Pokémon, an attached Tool, or the Stadium — one generalized "move to a discard pile" effect. | `target` (canonical form only — see §7.1) |
| `Switch` | Repositions a Pokémon from Active to Bench, promoting a replacement. | `target`, `chooser` |
| `Draw` | Draws cards. | `target`, `amount` |
| `Search` | Pulls a card from the deck into hand. | `target`, `filter` |
| `DamageModifier` | Adds/subtracts from damage dealt or received. | `direction`, `binding`, `target`, `amount`, `duration`, `condition` |
| `VariableDamage` | Scales damage by a board-state count: `amount` is a rate (20 more for each), or `amounts` is a table indexed by the count (a bonus that does not grow evenly). | `target`, `amount` or `amounts`, `per` |
| `CostModifier` | Changes an attack's or retreat's Energy cost. | `costType`, `target`, `amount`, `duration` |
| `DamagePrevention` | Reduces damage to 0. | `direction`, `target`, `duration`, `includesAbilityDamage`, `binding` (permanent only: a Stadium's is `global`) |
| `EffectPrevention` | The opponent's attacks apply none of their non-damage effects to the target. | `direction`, `target`, `duration` |
| `Denial` | A standing "can't": attack, retreat, abilities, evolve, Energy Zone attach, Supporters, Items. See `docs/denial-schema.md`. | `deny`, `target`, `duration`, `scope`, `gate` |
| `FlipCoins` | Randomizes; branches into `onHeads`/`onTails` effect lists. | `coins`, `target`, `onHeads`, `onTails` |

Full field-by-field detail for each of these lives in the schema docs —
this table is for "which one do I want," not the complete spec.

### 7.1 `Discard` — one effect, every zone

`Discard` covers cards in a hand or deck, a Pokémon discarding *itself*
(e.g. a Fossil card leaving play), an attached Tool, or the shared
Stadium slot. Which one happens is decided entirely by the *shape* of
`target` — there's no separate field naming "which kind of discard this
is":

```json
// A card from a hand or deck: canonical query/selection, entity "card"
{ "type": "Discard",
  "target": {
    "query": { "entity": "card", "zone": { "location": "deck" }, "owner": "self" },
    "selection": { "cardinality": { "mode": "exactly", "value": 3 }, "selectionMode": "random" }
  }
}

// A Pokemon discarding ITSELF - same "self" reference every other
// Pokemon-context effect uses, not a query at all
{ "type": "Discard", "target": { "type": "self" } }
```

**`Discard` always needs the full canonical `target` shape (or `{"type":
"self"}`/a `ref`) — there is no zone keyword shorthand for it**, unlike
`AttachEnergy`/`EnergyDiscard`/`MoveEnergy`, which still have one. That's
deliberate: "which zone, which entity" is exactly the thing that varies
from card to card here, so a shorthand would only ever cover one case.

A Tool discarded, or the Stadium discarded, land in *their own owner's*
discard pile automatically — you don't need to say whose. A Pokémon
discarding itself is *not* a knockout: no point goes to the opponent,
even though a replacement still gets promoted if it was your Active.

**"Before doing damage, discard all Pokémon Tools from your opponent's Active Pokémon"** (Hariyama, Starly, Rookidee, Corvisquire) is a `Discard` with `"beforeDamage": true` over a Tool query (`entity: "tool"`, `attachedTo` the opponent's Active, `cardinality: all`). It runs before the attack's damage, so a Tool that reduces or prevents damage no longer does. Without the flag a `Discard` runs after the damage like every other effect, which is what Purrloin's "Discard all Pokémon Tools from your opponent's Active Pokémon" (no "before") says. The flag is only meaningful inside an attack. With nothing to discard the attack still does its damage. It is left out of the card-database hash while unset, so no existing save or fixture is affected.

### Stadiums — standing effects of the table

A Stadium card (`"kind": "stadium"`) is written like a Pokémon Tool: playing it just puts it
in play, and its `effects` are the **standing** effects it has while it is there. They are
read live, never run, so there is nothing to clean up when it leaves. There is one Stadium
slot for the whole table: playing a Stadium discards the one already there to *its owner's*
discard pile (the same card, same id), and if the old one was keeping a Pokémon alive
(Starting Plains' +20 HP) that Pokémon is Knocked Out like any other. A Stadium whose **name** matches the one
in play cannot be played at all (either player, any print of the card): it is refused and never offered.

Rules for the effects:

- `"binding": "global"` is required — a Stadium reaches both players' Pokémon.
- Which Pokémon it applies to is the effect's `condition`, written about **`self` = the Pokémon
  being asked about**. For the outgoing-damage channel that is the *attacker* (Training Area);
  for max HP and retreat cost it is the Pokémon whose HP / cost is being read.
- A Stadium can feed the numeric and boolean channels: `DamageModifier` (outgoing / incoming),
  `DamagePrevention`, `EffectPrevention`, `CostModifier` (retreat) and `HpModifier`. Denials,
  Reactions and `EnergyMultiplier` have no holder to anchor to yet, and the loader says so (see below for the Stadium's own triggers).

```json
// Starting Plains (B2-154): each Basic Pokémon in play gets +20 HP
{ "type": "HpModifier", "amount": 20, "binding": "global",
  "condition": [{ "subject": "self", "check": "stage", "value": "basic" }] }

// Sunken Temple (C2-088): no damage to Benched Pokémon (both sides) from the opponent's attacks AND Abilities
{ "type": "DamagePrevention", "direction": "incoming", "binding": "global", "duration": "permanent", "includesAbilityDamage": true,
  "condition": [{ "subject": "self", "check": "zone", "value": "bench" }] }

// Training Area (B2-153): attacks used by Stage 1 Pokémon do +10 to the opponent's Active
{ "type": "DamageModifier", "amount": 10, "direction": "outgoing", "binding": "global",
  "condition": [{ "subject": "self", "check": "stage", "value": "stage1" }] }

// Peculiar Plaza (B2-155): Psychic Pokémon have a Retreat Cost 2 less
{ "type": "CostModifier", "costType": "retreat", "amount": -2, "binding": "global",
  "condition": [{ "subject": "self", "check": "type", "value": "psychic" }] }
```

#### A Stadium that does something: `endOfTurn` and `ability`

Two more fields on a Stadium trainer give it effects that actually run (examples: `examples/stadium-effects.json`; real cards under `data/cards/b`):

- **`endOfTurn`** - "At the end of each player's turn, that player ..." (Hiking Trail, Soothing Shore). A list of ordinary effects, run at the end of the turn - after the Pokémon's own `endOfTurn` reactions and BEFORE the Pokémon Checkup (so Soothing Shore's heal lands before Poison and Burn) - **as the player whose turn it was** (`target: "self"` is that player, whichever side owns the Stadium). It runs between turns, so it cannot ask anyone to choose: a choosing effect in it is refused at load.
- **`ability`** - "Once during each player's turn, that player may ..." (Arcade, Area Zero, Fragrant Forest, Mesagoza, Rainbow Cave, Kid's Room). One ability (`id`, `text`, `effects`; no `usage` or `trigger`). It is offered to **each** player once per turn as an ordinary `UseAbilityAction` whose `SourceInstanceId` is the Stadium card, and it may ask for choices like any ability. Each player's use is recorded on the Stadium, so a replacement Stadium starts fresh. It is not an "Ability" of a Pokémon: ability denials do not stop it.

```json
// Hiking Trail: draw until 3 cards in hand
"endOfTurn": [ { "type": "Draw", "target": "self",
  "amount": { "op": "difference", "args": [ 3, { "subject": "player", "count": "handSize" } ] } } ]

// Area Zero: shuffle a Basic from hand into the deck; if you did, draw
"ability": { "id": "zero", "effects": [
  { "id": "s", "type": "ShuffleIntoDeck", "target": { "query": { ...hand, filters: Basic Pokémon }, "selection": { ..., "required": true } } },
  { "type": "Draw", "target": "self", "amount": 1, "condition": [ { "check": "resultCount", "ref": "s", "operator": ">=", "value": 1 } ] } ] }
```

Put `required: true` on a chosen card ("a Basic Pokémon from your hand") so the ability is not offered when there is nothing to choose. `RerollNextEnergy` (Rainbow Cave) moves the Energy waiting in the user's Energy Zone to their Energy Discard Pile and produces the next one (a queued one if the Zone makes several a turn, otherwise a new random one; under a ruleset with `turn.energyPreview` the previewed type, after which a new preview is rolled); it cannot be used when the Zone holds no Energy. Kid's Room is Tool-search first, then the shuffle, so a chosen Tool card can come straight back: a corner the printed text leaves unclear.

### `Switch` — repositioning the Active Pokémon

Two shapes cover everything you'll need:

```json
// Self-switch (Abra): you retreat yourself, YOU pick the replacement
{ "type": "Switch", "target": { "type": "self" }, "chooser": "controller" }

// Force-switch (Sabrina, Zubat): the OPPONENT's Active is switched out,
// but THEY pick who replaces it - not you
{
  "type": "Switch",
  "target": { "query": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 } } },
  "chooser": "opponent"
}
```

- **`target`** decides *whose* Active gets switched out — `{"type":
  "self"}` for your own, or a query with `owner: "opponent"` for
  theirs. This is independent of `chooser`.
- **`chooser`** decides *who picks the replacement* — `"controller"`
  (the effect's owner) or `"opponent"` (the other player). A self-switch
  almost always pairs with `chooser: "controller"`; a forced switch
  (moving the *opponent's* Active) almost always pairs with `chooser:
  "opponent"`, matching the real rule that the player being forced out
  still gets to choose who comes in.
- `Switch` is **free**: no retreat cost is paid, and — matching the real
  rule that a *forced* switch isn't a voluntary retreat — it works even
  on an Asleep or Paralyzed Pokémon, which couldn't retreat on its own.
  The outgoing Pokémon recovers from all Special Conditions once it
  hits the Bench, same as any other retreat.
- You may see `"destination": "bench"` on existing `Switch` effects
  (Abra, Sabrina, Zubat all have it) — it's harmless, but the engine
  doesn't actually read it; the Bench is the only place a switched-out
  Pokémon can go, so there's nothing to say. Don't worry about setting
  it on a new card either way.

### `DamageModifier` and `DamagePrevention` — reducing, vs. preventing, damage

These are the two tools for "this Pokémon takes less damage," and
picking the right one matters:

- **`DamageModifier` with a negative `amount`** is a *partial* reduction
  — "10 less damage," stacking additively with anything else in play. Use
  this for "-N damage" text.
- **`DamagePrevention`** is a *full* block — "no damage at all" — for
  "prevent all damage" text. It isn't a `DamageModifier` with some huge
  negative number; it's its own effect type, precisely because "reduce
  to zero regardless of anything else" isn't a quantity you add.

**`DamageModifier`'s three axes.** It's the one type with the most
knobs, so it's worth calling out explicitly:
- **`direction`**: `outgoing` (you deal more/less) or `incoming` (you
  take more/less).
- **`binding`**: `instance` (tags one specific card — follows it if it
  retreats, doesn't transfer to whoever replaces it), `team` (re-checked
  live — "whoever's Active right now"), or `global` (like `team`, but
  affects both players — stadiums).
- **`duration`**: `"instant"`, `"thisTurn"`, `"opponentNextTurn"`,
  `"permanent"`, or `{ "until": <predicate> }`.

Picking the wrong `binding` is the classic bug: a debuff meant to follow
"the opponent's current Active" needs `instance`, not `team` — otherwise
it silently reattaches to whoever the opponent switches in next.
Conversely, a buff meant to help "whoever's attacking for you this turn"
(Giovanni: +10 damage) needs `team`, since it shouldn't be pinned to one
specific card.

### Passive abilities (`"usage": "passive"`)

An ability with `"usage": "passive"` is never activated: its effects are simply *always on* while its card is in
play. It is how "This Pokémon takes -10 damage from attacks" (Cloyster, Melmetal) is written:
```json
{
  "id": "shell-armor",
  "name": { "en": "Shell Armor" },
  "usage": "passive",
  "effects": [
    { "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -10, "duration": "permanent" }
  ]
}
```
Rules the loader enforces (a violation fails the card load with its key and path, instead of an ability that quietly
does nothing):
- Only primitives that declare a passive channel qualify: today `DamageModifier`, `DamagePrevention` (incoming),
  `EffectPrevention` (incoming) and `Denial` (Aerodactyl, Alolan Muk). Anything else (e.g. `Damage`) is rejected.
- `duration` must be omitted or `"permanent"`; `target` must be omitted or `"self"`. Reach comes from `binding`:
  `instance` (default) = this Pokémon only, `team` = all of its owner's Pokémon, `global` = everyone.
- `condition` works and is evaluated live.
- Passive effects are **read, not run**: they are computed from the Pokémon's *current* card every time the rules
  ask, so evolving into the card starts the effect and leaving play ends it, with nothing to clean up. A passive
  ability cannot be used (`UseAbilityAction` is rejected and never offered).

Passive reductions apply to damage from *attacks* only - see "Where damage comes from" below.

### Triggered abilities (`trigger`) and turn triggers

Two different things are called "trigger" on cards; they use two different tools.

**"When you play this Pokemon from your hand ..., you may ..."** is an ability with `"trigger": "onEvolve"` (played to evolve a Pokemon in play) or `"onBench"` (played onto
your Bench). The engine asks the player "use it?" right then (a yes/no choice); on yes the effects run like any ability's, so they may ask for choices of their own. It is only
offered when it could do something (its `condition` holds, a required selection has a candidate). It is never used by hand, and `usage` is `onceEachTurn` or omitted:

```json
{ "id": "soothing-song", "name": { "en": "Soothing Song" }, "usage": "onceEachTurn", "trigger": "onEvolve",
  "effects": [ { "type": "Heal", "amount": 60, "filter": { "type": "water" }, "target": { "query": ..., "selection": ... } } ],
  "text": { "en": "..." } }
```

**"At the end of your turn / During Pokemon Checkup / At the beginning of your turn, ..."** is a `passive` ability holding a `Reaction` on `endOfTurn`, `pokemonCheckup` or
`startOfTurn` (each fires for every Pokemon in play, so say whose turn with the `eventTurn` check). A Reaction cannot ask for a choice, except a standing one `on: "damaged"` (Jellicent: "take a [W] Energy ... and attach it to 1 of your Benched Pokemon", asked right after the damage) or `on: "knockedOut"` (Electrical Cord: "move 2 [L] Energy ... to 2 of your Benched Pokemon"): the engine runs that one as an effect frame of its own ahead of the Knockout, while the Pokemon still has its Energy and Tool, so its `then` may ask the player (a timed Reaction left by an attack still may not):

| Text | `on` | conditions |
|---|---|---|
| At the end of your turn, if in the Active Spot | `endOfTurn` | `zone` active, `eventTurn: own` |
| At the end of your opponent's turn | `endOfTurn` | `eventTurn: opponent` |
| At the end of each turn | `endOfTurn` | (none) |
| During Pokemon Checkup | `pokemonCheckup` | (none; it happens after every turn) |
| At the beginning of your turn | `startOfTurn` | `eventTurn: own` |
| At the end of your first turn | `endOfTurn` | `eventTurn: own`, player `turnsTaken` `== 1` |

Worked, tested examples: `docs/examples/triggers.json` (Chorus Hound: heal a chosen Pokemon on evolving; Gale Roamer: switch out the opponent's Active on benching, the opponent
choosing; Night Nurse: heal at the end of your turn). The schema is in `reaction-schema.md`.

### Evolving from the deck, and taking cards from the discard pile

**`EvolveFromHand`** puts a card from your HAND onto one of your Pokemon "to evolve it" (Rare Candy). `target` is the Pokemon that evolves (a canonical query is a choice like any other); `skipStage: true` takes the card two stages up (a Stage 2 for a Basic), otherwise a card that evolves directly from it. Put the conditions in the target query: the `evolutionInHand` check (`value: "skipStage"` for the two-stage form) keeps only Pokemon that have a fitting card in the hand and that the ruleset's evolution timing rules (not on your first turn, not the turn it was played, not twice in a turn) allow to evolve now, which is exactly Rare Candy's "you can't use this card during your first turn or on a Basic Pokemon that was put into play this turn". The player chooses the Pokemon; if different cards in the hand fit it (Froakie: Greninja and Mega Greninja ex), the player then chooses the card (two copies of one card are not a choice). It counts as having evolved this turn and never offers an `onEvolve` ability. Produces the evolved Pokemon and a count (0 or 1).

```json
{ "type": "EvolveFromHand", "skipStage": true,
  "target": { "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "self",
                         "filters": [ { "check": "stage", "value": "basic" }, { "check": "evolutionInHand", "value": "skipStage" } ] },
              "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } }
```

**Ending the turn ("Your turn ends.").** `{ "type": "EndTurn" }`, as the LAST top-level effect of a Supporter or an Item (Kiawe), or of a once-each-turn Ability that the player activates ("If you use this Ability, your turn ends", Giratina ex). It takes no fields and no condition, and the turn ends after everything else is done. Anywhere else the card is refused.

**Choosing a mode ("Choose 1: ① ... ②").** `Choose` holds 2 to 4 `options`, each `{ "id", "label": {"en": ...}, "condition": [...] (optional), "effects": [...] }`. It must be the LAST top-level effect of a Supporter, an Item, an ATTACK or an ABILITY the player uses (the picked option runs when the list is over, in a frame of its own), so it is refused in a Tool, a Stadium, a passive Ability, a coin flip branch, a Reaction, another option, or anywhere but last; an option may not hold a `Choose`, a `CopySupporter` or an `EndTurn`. An option MAY ask the player to choose (Field Blower-style "which Tool?"), because it is not nested inside the question: it runs after it. The question is a `mode` choice (`Options` are the option ids, `OptionLabels` the texts a client shows, answered with one id, public to both players). An option is on offer while its `condition` holds (judged on the acting player's board, before the question); with exactly one on offer the player is not asked, and with none the card is still played and does nothing. Every pick is logged as `ModeChosen { player, optionId, asked }`. Eevee Bag is the example (`data/cards/review-needed/a3b-066-i-eevee-bag.json`). **In an attack** (Dustox, Select Powder: "Choose either Poisoned or Confused. Your opponent's Active Pokémon is now affected by that Special Condition."): the Choose is the last effect of the attack, the attack's own damage lands first, then the question is asked of the attacker, and the picked option runs after it; the turn ends when the option is over. The Defending Pokémon is pinned when the attack is declared, so if the damage Knocks it Out the option's `ApplyStatus` has nothing to affect (the Pokémon that is promoted is not touched): give each option `"condition": [{"subject": "attack", "check": "defenderKnockedOut", "negate": true}]` and the question is not asked at all then. An option's `condition` may use attack checks only inside an attack. An option of an attack's Choose runs after the damage, so it may not hold an effect that belongs before or inside the hit (a damage bonus, `RevealHand`, a `beforeDamage` Discard): the loader says so. **In an Ability** (Unown, CHECK: "choose either player. Look at the top card of that player's deck"): the same, as the last effect of an Ability that is not passive, with one option per player. The real card is `data/cards/review-needed/b1-007-p-dustox.json`.

**One question over a Tool or the Stadium ("discard a Tool, or the Stadium").** A query's `entity` may be a list, but only `["tool", "card"]` with `zone.location` exactly `["attached", "stadium"]` (every other list is refused at load). The candidates of both kinds are pooled into ONE prompt, so the card needs one `Discard`, not a `Choose`: `{ "entity": ["tool", "card"], "zone": { "location": ["attached", "stadium"] }, "owner": "any" }` (Field Blower). `owner` limits the Tools; the shared Stadium is offered whoever owns it. With nothing in play the card is still played and does nothing.

**Getting the card back ("put this card into your hand instead of the discard pile").** `{ "type": "ReturnTrainerToHand" }` marks the played Item to go to the hand, not the discard pile, when its effects are over (Lucky Ice Pop). It is accepted only in an Item, at the top level of `effects` or inside a coin flip's `onHeads` / `onTails`; a Supporter (it could be copied), Tool, Stadium, attack, Ability, Reaction or `Choose` option is refused at load. "If you healed any damage in this way" is `resultCount >= 1` on the Heal's `id`, NOT `ran` (a Heal of an undamaged Pokémon still ran). The card keeps its id; the event `TrainerReturnedToHand` records it.

**Returning Tools to the hand ("return all Pokémon Tools ... to their owner's hand").** `Discard` with `"destination": "hand"` over a `tool` query moves each Tool to ITS OWNER's hand instead of the discard pile (Elesa: `owner: "any"`, `cardinality: all`). `destination` is read only as `"hand"` and only when `entity` is `"tool"` (anything else is refused at load). A hand with no room leaves that Tool attached (the same rule as every card entering a hand), and a Tool that raised maximum HP can leave its Pokémon Knocked Out. Reported as `ToolsReturnedToHand` (per owner), not as a discard.

**Play conditions ("You can use this card only if ...").** Put the restriction in `trainer.playCondition`, a list of the same entries as an effect's `condition` (all must hold), and NOT on an effect: an effect's `condition` only makes that effect do nothing, so the card stays a legal play and a Supporter is spent for nothing. While a `playCondition` fails the card is absent from `GenerateLegalActions`, a forced play is refused with code `PLAY_CONDITION`, and `RulesEngine.WhyNotPlayable(playerId, handCardInstanceId)` returns the reason (the sentence of the card text) for a client to show beside the greyed-out card. It is read from the acting player's side before anything resolves, so only checks about the board and the players are allowed (`points`, `pokemonInPlay`, `distinctTypes`, `turnsTaken`, `hasAttack`, ...): a `ref`, attack or event check is refused at load, and so is `playCondition` on a Tool or a Stadium (only Supporters and Items) or an empty list. A Supporter copied by Penny or Smeargle is judged by its own `playCondition` on the COPIER's board; when it fails the copy does nothing. `ReviewCards check` warns when a card's text says "You can use this card only if" and the card has no `playCondition`. Lusamine, Beast Wall, Rising Star, Blue's Provocation, Lana, Piers, Juggler and Psychic use it.

**Unknown members, notes and lenient loading.** A `condition` entry (and the `anyOf` / `allOf` inside it) or a query `filters` entry with a member the loader does not read is refused at load, naming the member, where it is and the likely intent (`filter` inside `energyAttached` -> `energyType`; `quantifer` -> `quantifier`). Before, a query filter dropped such a member silently, so the condition checked something other than the card text. To leave a note for yourself or a reviewer, start the member name with `_` or `x-` (`"_note": "try +60?"`): it is allowed and ignored. For experiments and play testing a host may load leniently, `CardDatabase.FromFiles(paths, tags, lenientMembers: true)` or `new CardDatabase { LenientMembers = true }`: the card then loads, and every unknown member is a line in `db.Warnings` (path included). CI, the review gate and `ReviewCards promote` always load strictly, so a card with an unknown member cannot be promoted.

A search `filter` key `notName` ("except any Team Rocket's Thieving Machine": `{ "cardType": "item", "notName": "Team Rocket's Thieving Machine" }`; a name or a list of names, none of which the card may have). A search always reads YOUR OWN deck or discard pile: an opponent-side `target` on `Search`/`SearchRandom` is refused at load (it used to be ignored).

A search `filter` key `nameContains` ("a Pokémon that has "Team Rocket" in its name", Team Rocket's Researcher: `{ "cardType": "pokemon", "nameContains": "Team Rocket" }`): the card's printed name contains the text, case-sensitive; several texts separated by `|` match a name that contains any of them. An empty value is refused at load.

**A Switch that needs a particular Active (Skyla: "Switch your Active Stage 1 Pokémon...").** `Switch` ignores a filter, so the restriction is a `playCondition` on the Trainer (not an effect `condition`, which would leave the card playable and spend the Supporter for nothing): `"playCondition": [ { "subject": "activeSelf", "check": "stage", "value": "stage1" }, { "subject": "benchSelf", "check": "zone", "value": "bench", "quantifier": "any" } ]` (a Stage 1 Active and at least one Benched Pokémon).

**Prevention that also covers Abilities (Protective Poncho).** An Ability's damage is subject to no modifier or prevention, by design. A passive, incoming, permanent `DamagePrevention` with `"includesAbilityDamage": true` is the one exception: it also stops damage that the OPPONENT's Abilities do to its holder (never your own Ability's, never a Trainer's). `{ "type": "DamagePrevention", "direction": "incoming", "target": "self", "duration": "permanent", "includesAbilityDamage": true, "condition": [ { "subject": "self", "check": "zone", "value": "bench" } ] }`. Refused at load on an outgoing or non-permanent prevention.

Related Phase 1b additions: a search `filter` key `hpAtMost` ("a Basic Pokemon with 50 HP or less": `{ "cardType": "pokemon", "stage": "basic", "hpAtMost": "50" }`, Lisia); the check `playedThisTurn` ("a Pokemon that was put into play this turn"; `negate` for "was not", Quick-Grow Extract); `CopyAttack` `copyFrom: "ownBench"` (the attacks of your Benched Pokemon, except any Pokemon ex; with `onUnpayable: "nothing"` - Ditto, Copy a Friend); and a selection cardinality that reads an earlier effect's count - `"cardinality": { "mode": "exactly", "value": { "ref": "found" } }` ("for each Pokemon you put into your hand in this way, choose a Pokemon to shuffle back": May).

**`EvolveFromDeck`** puts a random card from your deck onto one of your Pokemon "to evolve it". `target` is the Pokemon that evolves (default `"self"`; a canonical query is a choice like any other). `filter` (`type`, `name`, `stage`) narrows the cards that may be put on it. The deck card must name the Pokemon's current form in its `evolvesFrom`; the engine picks among the matches at random and shuffles the deck.

```json
{ "type": "EvolveFromDeck", "target": "self" }
{ "type": "EvolveFromDeck", "filter": { "type": "grass" },
  "target": { "query": { "entity": "pokemon", "zone": { "location": ["active","bench"] }, "owner": "self", "filters": [ { "check": "type", "value": "grass" } ] },
              "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } }
```

Rules that differ from playing the card from your hand: the first-turn, just-played and already-evolved timing rules do not apply (Caterpie evolves at the end of your first turn), the "can't play Pokemon from your hand to evolve" denial does not apply, and no `onEvolve` ability is offered (that trigger is for a card played from the hand). The Pokemon still counts as having evolved this turn, so it cannot be evolved again from the hand until next turn. If nothing matches the effect does nothing; the card or ability is not playable at all when no Pokemon could evolve. It produces the evolved Pokemon (`target`) and how many evolved (`count`, 0 or 1).

**`Search` / `SearchRandom` with `"source": "discard"`** read your discard pile instead of your deck ("put a Supporter card from your discard pile into your hand"). Everything else is as for a deck search (`filter`, `count`, `destination`), except that nothing is shuffled.

**`MoveEnergy` with `"energyType": "random"`** moves `amount` Energy picked by the engine (seeded, never pauses): "move a random Energy from your opponent's Active Pokemon to this Pokemon".

No new primitive is needed for "reveal their hand" (`RevealHand`), "choose a Supporter you find there and discard it" (`RevealHand`, then `Discard` of a card in the opponent's hand with a `cardType` filter) or "shuffle their hand into their deck, then they draw a card for each point they still need" (`ShuffleHandIntoDeck`, then `Draw` with `per: {"subject": "opponent", "count": "pointsNeeded"}`). All of these are worked in `examples/trigger-primitives.json`.

**`Damage` with a `per`** does its `amount` once for each thing counted on the Pokemon it hits, read after that Pokemon is chosen: "20 damage to 1 of your opponent's Pokemon for each Energy attached to that Pokemon"
(Tapu Lele) is `{ "type": "Damage", "target": <1 of the opponent's Pokemon>, "amount": 20, "per": { "subject": "target", "count": "energyAttached" } }`. The only subject is `target`, and only `Damage` has it: "more damage for each ..."
of anything else is a `VariableDamage`. Counting 0 is no damage at all, so nothing is added to it.

**`EarlyEvolution`** (passive only, no fields but `binding: "instance"`) lets the Pokemon that has it evolve during its owner's first turn and the turn it was put into play. The clause
"as long as this Pokemon is in the Active Spot" is its `condition` (Eevee, Boosted Evolution: `{ "type": "EarlyEvolution", "condition": [ { "subject": "self", "check": "zone", "value": "active" } ] }`).
It does not lift the "not twice in a turn" rule, and a `Denial` of evolving still holds.

### Effects added for the 23 cards that had none

Each of these is written in full, from the printed text, and played in `src/PocketEngine.Tests/MissingCardEffectTests.cs`. That file is the place to copy from when a card is encoded.

| The card says | How it is written |
|---|---|
| "20 damage for each Energy attached to all of your opponent's Pokémon" (Espeon, Zoroark, Eelektross) | `VariableDamage` with `per: { "subject": "opponent", "count": "energyInPlay" }`; a `filter` of `type` narrows it. An Energy counts once, whatever it provides |
| "for each Pokémon Tool attached to all of your Pokémon" (Emolga) | `per: { "subject": "player", "count": "toolsInPlay" }` |
| "If you have 5 or more [P] Energy in play" (Galarian Rapidash) | the player check `energyInPlay` with `energyType`, `operator` and `value` |
| "for each Trainer card in your opponent's deck" (Porygon-Z) | `per: { "subject": "opponent", "count": "deckSize", "filter": { "cardType": "trainer" } }` |
| "Discard the top card of your deck. If that card is an Item, 20 more damage" (Pachirisu, Dugtrio) | `Discard` with an `id`, then `VariableDamage` with `per: { "ref": id, "of": "target", "filter": { "cardType": "item" } }`: how many of the cards that effect selected match. The discard runs before the damage because the damage reads it |
| "Reveal the top 3 cards of your deck. 60 damage for each Pokémon with a Retreat Cost of 3 or more you find there. Shuffle the revealed cards back" (Golurk, Team Rocket's Wobbuffet) | `RevealDeck` with `target: "self"`, `count`, `remainder: "shuffle"` and an `id`, then the same filtered `per`. `retreatCostAtLeast` is the printed cost; `nameContains` finds "Team Rocket" |
| "Reveal all your Pokémon in play and in your hand that have the Puppy Pile attack, 20 damage for each" (Lillipup, Growlithe, Rockruff) | `RevealHand` with `public: true` and `filter: { "hasAttack": "Puppy Pile" }`, and two `VariableDamage`, over `boardSize` and `handSize`, with that filter |
| "Your opponent's Active Pokémon's remaining HP is now 10" (Xatu), "Halve your opponent's Active Pokémon's remaining HP, rounded down" (Bidoof) | `SetRemainingHp` with `amount: 10`, or the measure `{ "subject": "activeOpponent", "count": "halfRemainingHp" }`. It is not damage: no Weakness, no modifiers, no Reactions to damage. It never gives HP back. `halfRemainingHp` rounds down to a whole ten (70 leaves 30, 10 leaves 0, a Knock Out): the card does not say what "rounded down" means at 5, so this is our reading |
| "This Pokémon may have up to 2 Pokémon Tool cards attached to it" (Revavroom) | a passive `ToolSlots` with `amount: 2`. It limits attaching: while the Ability is switched off no second Tool fits, but one already attached stays (our reading). Devolved into a Pokémon without it, the last Tool attached is discarded |
| "This Ability works if you have any Unown in play with an Ability other than GUARD" (Unown) | `condition: [{ "subject": "player", "check": "pokemonWithOtherAbilityInPlay", "value": "Unown" }]`: that side has one of the named Pokémon in play whose Ability has another name than this Pokémon's own. The printed cards are read, so an Ability that is switched off still counts |
| "Each of your Pokémon that has any [P] Energy attached recovers from all Special Conditions and can't be affected by any" (Comfey, Teal Mask Ogerpon ex) | a passive `Denial` `deny: "specialCondition"`, `binding: "team"`, with `appliesWhen: [{ "subject": "self", "check": "energyAttached", "operator": ">=", "value": 1, "energyType": "psychic" }]`. Any Pokémon that becomes immune to a Special Condition it has recovers from it |
| "Look at a random card from your opponent's hand" (Team Rocket's Kecleon) | `RevealHand` with `count: 1` |
| "This Pokémon can evolve into any Pokémon that evolves from Eevee if you play it from your hand" (Eevee ex) | a passive `EvolvesAs` with `card: "Eevee"`. The usual timing rules stay, and an effect that evolves from the deck still looks at the printed name |
| "+30 HP for each [G] Energy attached to it" (Serperior) | a passive `HpModifier` with `per: { "subject": "self", "count": "energyAttached", "filter": { "type": "grass" } }`. Losing the Energy can Knock the Pokémon Out |
| "Before doing damage, shuffle all Pokémon Tools from each of your opponent's Pokémon into their deck" (Hoopa) | `ShuffleIntoDeck` with `beforeDamage: true` and a `tool` query |
| "During your opponent's next turn, ... when your opponent's Active Pokémon retreats, this attack does 40 damage to the new Active Pokémon" (Galarian Stunfisk) | a timed `Reaction` on `opponentRetreated` whose `then` damages `{ "ref": "attacker" }` (see `reaction-schema.md`). Like all damage from a Reaction it has no Weakness: our reading |
| "You may move any amount of Energy from your Pokémon in play to your other Pokémon in any way you like" (Delcatty) | a last `Choose` (move, or leave it) whose option is a `MoveEnergy` with `source` and `destination` both `"allSelf"`, `energyType: "all"` and `distribution: "playerChoice"`: each type is picked up and put where the player says |
| "This attack will be used twice in a row ... The second attack does 40 damage" (Mega Kangaskhan ex) | `RepeatAttack` with `amount: 40`, the attack's one effect. The second attack follows the replacement of a Knocked Out Pokémon, hits the Active Pokémon of that moment, and has its own Weakness, modifiers and Reactions |
| "1 of your opponent's Pokémon is chosen at random for each [M] Energy attached to this Pokémon. For each time a Pokémon was chosen, do 40 damage to it" (Gholdengo ex) | `Damage` of 40 with `selectionMode: "random"`, `withReplacement: true` and `exactly` with `value: { "per": { "subject": "self", "count": "energyAttached", "filter": { "type": "metal" } } }` |
| "Until this Pokémon leaves the Active Spot, this Pokémon's Heat-Up Crunch attack does +30 damage. This effect stacks" (Mega Mawile ex) | `DamageModifier` on `self` with `attackId` and `duration: "untilLeavesActive"`, which only a modifier on one Pokémon accepts |

### Intercepting damage and Knockouts

"Flip a coin. If heads, prevent that damage", "if this Pokémon would be Knocked Out ... its remaining HP becomes 10", "when this Pokémon is Knocked Out ... your opponent can't get any points for it" and "if your opponent's Pokémon is Knocked Out by damage from this Pokémon's attacks, ..." are all a `Reaction` on one of four events (`damageIncoming`, `wouldBeKnockedOut`, `knockedOut`, `knockedOutOpponent`), with `ReduceDamage`, `SurviveKnockout` or `KnockoutPoints` in its `then`, and a `FlipCoins` around them for the coin. See `reaction-schema.md`, "Changing the outcome", and `examples/interception.json`.

### Where damage comes from: attacks vs. everything else

Whether a hit is subject to weakness, "damage from attacks" modifiers (Cloyster, Mr. Mime, Giovanni), and damage/effect
prevention depends on **what caused it**, not on which effect type dealt it:

| Source | `DamageApplied.reason` | Weakness | Modifiers (`-10`, `+10`) | Damage prevention | Effect prevention |
|---|---|---|---|---|---|
| An attack's printed damage, or a `Damage` effect inside an attack (bench snipe, chosen target) | `attack` | Active only (the one that was defending when declared) | incoming: any Pokémon; outgoing: opponent's Active only | yes | yes (non-damage effects) |
| An attack's `Damage` to the attacker's own Pokémon (a self-damage penalty) | `recoil` | no | no | no | no |
| An ability (Greninja's Water Shuriken) | `ability` | no | no | no | no |
| A Trainer card (Bolt) | `trainer` | no | no | no | no |
| A Reaction's `then` (Rocky Helmet hurting the attacker) | `reaction` | no | no | no | no |
| Poison / Burn at the Checkup | `poison` / `burn` | no | no | no | no |
| Anything else (a Stadium's end-of-turn effect, a primitive registered from outside) | `other` | no | no | no | no |

**What the event says.** `DamageApplied` carries `reason` (the column above) on every hit. `weaknessBonus` is added only to a hit that Weakness added to: the points it added (the flat +20, or the doubling under Bounded Field), counted BEFORE the defender's own reductions, so `amount` can be less than the damage without it. It is left out of the event when Weakness did not apply. Weakness applies once per attack, to the hit on the Pokémon that was the Defending Pokémon when the attack was declared, so a second hit on the same Pokémon (an attack's own `Damage` effect) does not carry it. A hit cut to nothing (prevented, or reduced to 0) emits no `DamageApplied`, so it has no Weakness label either. Weakness is not a reason: it is part of an attack's damage, so it is reported beside the reason on the one event, not as a second event.

**Taking a card from the opponent's discard pile (Team Rocket's Thieving Machine).** `{"type": "TakeRandomFromOpponentDiscard", "filter": {"cardType": "item", "notName": "Team Rocket's Thieving Machine"}}` puts one random matching card of the opponent's discard pile into your hand (the game's RNG, never a question). The card **changes owner**: it is yours from then on (your discard pile, your deck if shuffled in), both players see which card (`CardTaken`), and the accounts say so: the taker's `TakenCards`, the first owner's `GivenAwayCardIds` (a card taken back simply clears both). The card cannot be played when no card matches (`CanResolve`, so it is absent from the legal actions with `NO_VALID_TARGET`), and a full hand is no obstacle: the card being played has left the hand, which is the room the taken card takes. A Pokémon Tool is not an `item` for this filter. `Search` / `SearchRandom` with an opponent-side `target` stay refused (U28).

**Weakness and its exceptions (G3).** Weakness is a flat +20 (the ruleset's `weakness.defaultValue`), decided when the attack is declared and applied once, to the Active Pokémon that was defending.
Order inside one attack: the attacker's outgoing bonuses (Giovanni, Clemont's Backpack), then Weakness, then the defender's incoming modifiers, then damage prevention.
- `ignoresWeakness: true` on an attack ("This attack's damage isn't affected by Weakness" - Hitmonchan ex): no Weakness bonus, and no Bounded Field doubling.
- `ignoresOpposingEffects: true` on an attack ("... or by any effects on your opponent's Active Pokémon" - Ledian, Staryu, Starmie): as above, and the damage also skips everything the defender's side contributes
  (incoming-damage tags and passives such as Cheren's -100, and "prevent all damage"). What the attacker's side adds (its own outgoing modifiers, Giovanni) still applies. A copied attack
  (CopyAttack) takes the flag from the card that is attacking, so it does not carry the flag over.
- `Denial` kind `weakness` ("this Pokémon has no Weakness", Steelix): see the denial schema.
- `WeaknessMultiplier` (Stadium only; Bounded Field: `amount: 2`, `condition` about the ATTACKER, `{"subject": "self", "check": "isMega", "negate": true}`): Weakness becomes "multiply
  everything dealt so far" instead of +20, so (40 + 10) x 2 = 100; the defender's reductions come after the doubling.

A `Damage` effect from an attack aimed at your **own** Pokémon (recoil) is left alone: reductions and shields protect
against the *opponent's* attacks. Modifiers only apply if the attack really deals damage - a bench-only attack
(Hitmonlee) is not made to hit the Active by Giovanni's +10.

**Damage to the Bench** is an ordinary `Damage` with a Bench query (`"chooser": "controller"`, `"owner": "opponent"`,
`"zone": {"location": "bench"}`). Pheromosa keeps `damage: 20` (the Active) and adds the 30-damage effect; Hitmonlee has
`damage: null` and only the effect. **Damage from an ability** is the same `Damage` inside an ability with
`"usage": "onceEachTurn"`; a knockout it causes scores the point and asks for a promotion, and the turn continues.

`DamagePrevention`'s two directions:
```json
// "incoming" (default if omitted): THIS Pokemon takes no damage from
// attacks for `duration` - e.g. "flip a coin, if heads, prevent all
// damage during your opponent's next turn"
{ "type": "DamagePrevention", "direction": "incoming", "target": "self", "duration": "opponentNextTurn" }

// "outgoing": voids THIS ATTACK's own damage entirely - "if tails, this
// attack does nothing" (Moltres's Sky Attack)
{
  "type": "FlipCoins", "coins": 1,
  "onTails": [
    { "type": "DamagePrevention", "direction": "outgoing", "target": "self" }
  ]
}
```
For the `outgoing` case, author it exactly like Sky Attack: a top-level
`FlipCoins` on the attack, with `DamagePrevention(direction: "outgoing")`
inside `onTails`. The engine specifically knows to check for this shape
and evaluates it *before* computing or applying any of the attack's own
damage — so it works correctly even when the attack has a large printed
`damage`, and even if that damage would otherwise be lethal. You don't
need to do anything differently for a lethal-damage attack; just nest it
the same way.

`incoming` immunity only ever blocks **attack** damage — it does not
stop Poison/Burn ticks or a Trainer card's flat damage, matching the
real rule that those aren't "attacks."

**`EffectPrevention` is the other half** of "prevent all damage from *and effects of* attacks" (Dugtrio) - damage
is not an effect, so the two are separate primitives and a card that says both writes both:
```json
{ "type": "FlipCoins", "coins": 1, "onHeads": [
  { "type": "DamagePrevention", "direction": "incoming", "target": "self", "duration": "opponentNextTurn" },
  { "type": "EffectPrevention", "direction": "incoming", "target": "self", "duration": "opponentNextTurn" } ] }
```
While it is in force, no effect of an opponent's *attack* lands on that Pokémon - status, Energy discard, forced
switch, modifier tags, ... - and the log shows `EffectPrevented`. It never blocks abilities, Trainer cards, damage,
the Pokémon's own attack effects, or anything already applied. Use `opponentNextTurn`, `thisTurn` or `permanent`;
`instant` is rejected for a prevention (it used to silently become `thisTurn`), and so is a duration written in
`direction`. Every effect that acts on a Pokémon gets this for free by resolving its target the standard way -
see `docs/effect-contract.md`.

### Card tags (`tags`) and the `tag` check

Some cards belong to a group that other cards talk about: "your Ancient Pokémon", "an Ultra Beast", "a Future Pokémon". A Pokémon card says which groups it is in with a `tags` list on its `pokemon` block (or on a Fossil's `playAsPokemon`):

```json
"pokemon": { "stage": "basic", "hp": 70, "types": ["grass"], "tags": ["ultra_beasts"], "weakness": "fire", ... }
```

* **A tag has no rules of its own.** It means something only because an effect reads it, with the `tag` check, which works like any Pokémon check (§5): as a `condition` (`{ "subject": "self", "check": "tag", "value": "ancient" }`, also in `appliesWhen`), or as a query filter (`"filters": [ { "check": "tag", "value": ["future"] } ]`). A list means any of them.
* **The tags are a closed list kept as data**, in `data/vocabulary/tags.json` (`ancient`, `future`, `ultra_beasts`, `dual_type`: the public dataset's `special_tags` names). A tag that is not in the list is refused when the card loads, and so is a `tag` check that names one, with the allowed names in the message; so is an empty list or a repeated tag.
* **To prototype a card with a new tag, add the tag to that file.** No code change is needed. Cards loaded from `data/cards` read the file next to them; a card file loaded on its own (a test) uses the copy embedded in the build, so a prototype in a test needs the build to be redone once.
* **Tag a card the way the dataset does.** `ReviewCards check` compares a card's `tags` with the dataset's `special_tags` (the reference copy keeps them), and a test does the same for every card in `data/cards`. A missing tag is an error because an effect that reads it would not see the card. An untagged card has no `tags` member at all.

### Fossils (Trainers played as Pokémon)

A Fossil is an `item` whose `trainer` block carries `playAsPokemon` - a full Pokémon definition used while the card is
on the board. Nothing about Fossils is special-cased in the engine:
```json
"trainer": {
  "kind": "item",
  "playAsPokemon": {
    "stage": "basic", "hp": 40, "types": [], "retreatCost": 0, "canRetreat": false, "attacks": [],
    "abilities": [ { "id": "discard-from-play", "effects": [ { "type": "Discard", "target": { "type": "self" } } ] } ]
  },
  "effects": []
}
```
Playing it puts it on the Bench (needs a free spot) instead of resolving and discarding it. In play it is a Pokémon:
40 HP, knocked out for a point, promotable, evolved from by name (`"evolvesFrom": "Dome Fossil"` - so the Trainer's
`name` must match exactly). In hand or deck it is still a Trainer: it is not a Basic Pokémon for Poké Ball, mulligans or
setup. `canRetreat: false` is the general "can't retreat" switch. Its discard ability has no usage limit, so it can be
used any time on your turn; discarding is not a knockout.

### One more random pick for an attack (Drayden)

`ExtraRandomPick` leaves a tag on the player's team for this turn: "1 of your opponent's Pokémon is chosen 1 more time for the Draco Meteor attack used by your Pokémon" is `{ "type": "ExtraRandomPick", "attackId": "draco-meteor", "amount": 1, "duration": "thisTurn" }`. `attackId` is the id of the attack on the Pokémon's card, `amount` is a whole number of extra picks (1 or more) and `duration` can only be `"thisTurn"` (the default). It only changes an attack whose target selection is `selectionMode: "random"` with `withReplacement: true`: that selection picks its usual number of times plus the tags' amounts, and a Pokémon picked several times still takes one hit. Only the tags of the player using the attack count. It never asks the player anything.

### Costs that change (attack cost and retreat cost)

`CostModifier` changes what something costs, for a while (`duration`) or as a passive. `costType` is `"retreat"` (the default) or `"attack"`; `amount` is negative for "less" and positive for "more". An attack-cost change names the Energy type it adds or removes in `energyType` (default `colorless`): "cost 1 less [G]" removes a Grass from the cost (nothing happens if the cost has none), "cost 1 [C] more" adds a Colorless. Additions are applied before removals, and a change names one type only.

| Text | Written as |
|---|---|
| "If this Pokémon has a Tool, its attacks cost 1 less [G]" (Cherubi) | passive `CostModifier` `costType: "attack"`, `amount: -1`, `energyType: "grass"`, `condition` on `self` |
| "As long as this Pokémon is Active, your opponent's Active Pokémon's attacks cost 1 [C] more" (Goomy) | passive, `binding: "opponent"`, `condition` (the holder is Active), `appliesWhen` (the subject is Active) |
| "Your Future Pokémon's attacks cost 1 less [C]" (Iron Valiant) | passive, `binding: "team"`, `appliesWhen` on the Pokémon's `name` or a `type` |
| "During your opponent's next turn, the Defending Pokémon's attacks cost 1 [C] more" (Oranguru, Wo-Chien) | `CostModifier` `costType: "attack"`, `target: "activeOpponent"`, `duration: "opponentNextTurn"`; a second `CostModifier` with `costType: "retreat"` for "and its Retreat Cost" |
| "During this turn, attacks used by your X and Y cost 2 less [C]" (Barry) | `CostModifier` `costType: "attack"`, `binding: "team"`, `duration: "thisTurn"`, `appliesWhen` on the name |
| "If this Pokémon has damage on it, this attack can be used for 1 [L]" (Boltund, Veluza) | on the attack: `"alternateCosts": [{ "cost": ["lightning"], "condition": [...] }]`. The attacker may pay the printed cost or any alternative whose condition holds; modifiers apply to whichever is paid |
| Retreat cost of other Pokémon (Shaymin, Bombirdier, Beldum, the Balloons, Ariados, Goo-zooka) | the same effect with `costType: "retreat"` (or none) and the same `binding` / `appliesWhen` forms |

Conditions about the player's own counts are available too: `"subject": "player"` (or `"opponent"`) with `check` one of `handSize`, `deckSize`, `discardSize`, `benchSize`, `points`, `pointsNeeded`, `distinctTypes` (the distinct Pokémon types in play, Rising Star), `energyInPlay` (all the Energy on that side's Pokémon, or the `energyType` named: Galarian Rapidash) and `energyTypesInPlay` (the distinct types of Energy attached over the Active and Bench, Juggler: 3 Fire Energy is 1; not `distinctTypes`) and an `operator` and `value` ("if you have no cards in your deck": `deckSize == 0`). An attack's `energyAttachedBeyondCost` still counts against the PRINTED cost. Example cards: `examples/cost-modifiers.json`.

### Random picks, copied effects and coin tricks

Everything here is in `examples/random-copy-coins.json` and played by `RandomAndCopyTests`.

| Text | Written as |
|---|---|
| "1 of the Defending Pokémon's attacks is chosen at random; it can't use it next turn" (Quagsire) | `Denial` `deny: "attack"`, `pick: "random"` |
| "This Pokémon can't use Big Beat" (and the like) | `Denial` `deny: "attack"`, `attackId: "bash"` (only that attack is refused) |
| "1 Special Condition (from among Burned, Confused, Poisoned) that isn't already affecting it is chosen at random" (Alolan Muk ex, Dustox) | `ApplyStatus` `pick: "random"`, optional `statuses: [...]` (default all five); nothing left to pick does nothing |
| "A random card from each hand is shuffled into its owner's deck" (Prank Spinner, Krookodile per heads) | `ShuffleIntoDeck` with a canonical card `target` (as `Discard`) and `"public": true`; shown to both players, each affected deck shuffled once. Without `public` a card shuffled in from a HAND is face down (May, Area Zero): the event tells only its owner which card, everyone else how many |
| "Discard the Energy generated in your Energy Zone; the next Energy is produced" (Rainbow Cave) | `RerollNextEnergy`, in a Stadium's `ability` |
| "Change the type of a random attached Energy to a random type" (Smeargle) | `ChangeEnergyType` (target default `activeOpponent`; optional `energyTypes`) |
| "The next Energy generated for your opponent is a random type" (Porygon-Z) | `ChangeNextEnergy` (optional `energyTypes`); used up by the next generation, saved with the game. Under a ruleset with `turn.energyPreview` it changes the opponent's Energy Preview instead (both players see it; the Zone makes it at the opponent's next turn) |
| "Use a random attack from your opponent's hand and deck as this attack" (Mew) | `CopyAttack` `copyFrom: "opponentHandAndDeck"`; the cost must be paid unless `requireCost: false`; an unpayable attack does nothing |
| "Use the effect of a random Supporter in your opponent's deck / hand" (Penny, Smeargle's Ability) | `CopySupporter` `source: "opponentDeck" \| "opponentHand"`; must be the LAST effect of a Trainer's or Ability's own list; never picks a card that itself copies a Supporter; a deck is shuffled afterwards. Its effects run in their own frame, so a choice they ask pauses and resumes, and the Trainer card is discarded / the Ability marked used only after them |
| "The next coin flip this turn: the first coin is heads" (Will) | `ForceNextCoin`; applies to any `FlipCoins` of that player this turn, used up by the first |
| "After you flip coins for an attack of your [R] Pokémon, you may ignore the results and flip again; once each turn" (Victini) | passive ability `CoinReroll` `source: "attack"`, `energyTypes: ["fire"]` |
| the same for a Trainer card's coins (Gholdengo) | passive ability `CoinReroll` `source: "trainer"` |
| "Flip 3 more coins for the Rabbit Jumping attack used by your Pokémon" (Raboot) | passive ability `CoinModifier` `attack: "Rabbit Jumping"` (English attack name), `amount: 3`, `binding: "team"`; every Pokémon of yours with such an ability adds its amount to that attack's coins |
| "This Pokémon can't be affected by any Special Conditions" (Zangoose) / "can't be Asleep" (Hoothoot) | passive ability `Denial` `deny: "specialCondition"`, `target: "self"`, `duration: "permanent"`; add `statuses: ["asleep"]` to refuse only those |
| "Your opponent's Active Pokémon is now Asleep. Your opponent flips 2 coins for this Special Condition and is still Asleep if either is tails" (Jigglypuff) | `ApplyStatus` `status: "asleep"`, `recoveryCoins: 2`; at each Checkup the Pokémon flips every coin and wakes only if all are heads (stored on the Pokémon as `AsleepRecoveryCoins`, omitted from a save when 0) |
| "Your opponent's Active Pokémon is now Poisoned. Do 30 damage to this Pokémon instead of the usual amount for this Special Condition" (Mega Victreebel ex, Toxicroak) | `ApplyStatus` `status: "poisoned"`, `poisonDamage: 30`; stored on the Pokémon as `PoisonDamage` (omitted from a save when 0) and read at each Checkup instead of the ruleset's 10. Standing bonuses still add: each Nihilego's More Poison is +10, so 30 becomes 40 with one and 50 with two. Poisoned again by another effect, it takes that effect's amount |
| "Put a Sweet Honey rental card into your hand" (Ribombee, Honey Gather) | `CreateCard` `card: "Sweet Honey"`, `tag: "rental"`, `destination: "hand"`. The card comes from outside the game: it is on the player's `RentalRegister` (not the deck's card register), needs room under `hand.maxSize` (at the limit the Ability cannot be used), goes to the discard pile when played like any card, and counts for `handCount`. The named card must exist in the database (checked at load) |
| "Put 2 random cards from among Super Potion, Max Repel and Full Heal from your deck into your hand" (Poké Mart Guy) | `SearchRandom` with `filter: { "name": ["Super Potion", "Max Repel", "Full Heal"] }`, `count: 2`, `destination: "hand"`. Any `filter` value may be a list; a card matching any of them qualifies (stored joined with `\|`, written back as a list) |
| "Put a random card that evolves from Eevee from your deck into your hand" (Eevee) | `SearchRandom` with `filter: { "cardType": "pokemon", "evolvesFrom": "Eevee" }` |
| "Choose a Pokémon in your hand and switch it with a random Pokémon in your deck" (Pokémon Communication) | `SwapWithDeck` with a canonical hand `target` (the player chooses, `required`) and `filter: { "cardType": "pokemon" }`. The deck is searched BEFORE the chosen card goes in, so that exact card can never come back (another copy of it can). With no match in the deck nothing moves: the chosen card stays in the hand, a `SearchResolved` with no cards is told (the client shows "There are no cards in the deck that can be a target of the effect"), and the Item is discarded as usual. Do not build this from `ShuffleIntoDeck` + `SearchRandom`: that order can hand back the card just sent. |
| "Look at the top 3 cards of your deck and put 1 of them into your hand. Shuffle the other cards back into your deck" (Serena's Choice) | `LookAtDeck` with `count: 3`, `take: 1`, `destination: "hand"`, `remainder: "shuffle"` (or `"bottom"`, or omit it to leave them on top). The player chooses, so it can pause; with no more cards than may be taken there is nothing to ask. Not combinable with `filter` |
| "Look at the top 4 cards of your deck. Put all [kind] you find there into your hand. Shuffle the other cards back into your deck" (Traveling Merchant, Sightseer, Puppy-Loving Girl) | `LookAtDeck` with `count: 4`, a `filter`, `destination: "hand"` and `remainder: "shuffle"` (the engine takes ALL matches, no choice; the deck is shuffled once only when other cards were left, reported as `DeckShuffled`). The filter may use `hasAttack` ("the Puppy Pile attack", a Pokemon with an attack of that name). |
| "... Then, you may shuffle your deck" (Rotom Dex; any "you may" that ENDS an Item or Supporter) | `Choose` as the last effect with two options: the step (`ShuffleDeck`, `target: "self"`) and a decline option whose `effects` is `[]`. An option with no effects is allowed only when another option has some. `ShuffleDeck` shuffles the controller's deck and reports `DeckShuffled`. |
| "20 more damage for each type of Energy attached to this Pokémon" (Terapagos ex) | `VariableDamage` with `per: { "subject": "self", "count": "energyTypesAttached" }`; counts different types, so three Fire Energy is 1 |
| "20 more damage for each [P] Energy attached to this Pokémon" (Espeon) | `VariableDamage` with `per: { "subject": "self", "count": "energyAttached", "filter": { "type": "psychic" } }` (a list of types counts any of them) |
| "Move all Energy from this Pokémon to your Benched Pokémon in any way you like" (Lunala) | `MoveEnergy` with `source: "activeSelf"`, `destination: "benchSelf"`, `energyType: "all"`, `amount: "all"`, `distribution: "playerChoice"` (optionally `pool: "all"`). The loader stores it as one effect per Energy type, each asking once how to divide that type among the Bench; types the Pokémon has none of ask nothing. It cannot have an `id` |
| "Reveal all Sweet Honey in your hand. 50 damage for each Sweet Honey revealed" (Vespiquen, Honey Rush) | `RevealHand` with `public: true`, `filter: { "name": "Sweet Honey" }` (both players are shown the cards, as a `CardsRevealed` event), then `VariableDamage` with `per: { "subject": "player", "count": "handCount:Sweet Honey" }` |

A re-flip is offered only for a top-level `FlipCoins` with fixed `coins` and no pinned `target` (not inside another flip's branches, a Reaction, or `untilTails`), once per holder per turn. The coins are flipped and shown first; the player is then asked (yes/no, the same `confirm` choice a triggered ability uses). The flipped coins are saved with the paused effect, so the answer cannot change them: "no" keeps them, "yes" flips again and the new results stand.

### `FlipCoins` is a randomizer, not an outcome

`FlipCoins` doesn't have built-in "success"/"failure" behavior — it just
decides how many trials happen (`coins`: a fixed number, `"untilTails"`,
or a board-state-scaled count) and runs whatever effects you put in
`onHeads`/`onTails`. Anything expressible as an ordinary effect can go in
either branch:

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
*"Flip a coin. If heads, this attack does 50 more damage. If tails, this
Pokémon takes 20 damage."*

---

### Things that happened earlier (history)

The engine remembers a few facts so cards can ask about them. Turns are numbered across both players, so "your opponent's last turn" is the turn before the current one and "your last turn" is two back.

| Card text | Write |
|---|---|
| "Flip 3 coins. If 1 of them is heads, 20 more damage. If 2 are heads, 50 more. If all 3 are heads, 120 more" (Iron Moth) | `FlipCoins` with an `id`, then `VariableDamage` with `amounts: [0, 20, 50, 120]` and `per: { "ref": "<that id>", "of": "count" }` (the table is indexed by the number of heads; a count past the end uses the last entry) |
| "Attach 3 different types of Energy from your discard pile to your Ancient Pokémon in any way you like" (Professor Sada) | `AttachEnergy` with `source: "discardPile"`, `differentTypes: true`, `amount: 3`, `target: "allSelf"` and `filter: { tag: "ancient" }`: one question, which type goes to which Pokémon |
| "If the [L] Pokémon this is attached to is Knocked Out in the Active Spot by damage from an opponent's attack, move 2 [L] Energy and attach 1 each to 2 of your Benched Pokémon" (Electrical Cord) | A Tool with a `Reaction` `on: "knockedOut"` (conditions: `zone` active, `type` lightning, `eventSourceZone`), whose `then` is a `MoveEnergy` from `{ref: holder}` with `distribution: "playerChoice"`, `pool: 2`, `perRecipient: 1` |
| "+40 for each of your Pokémon Knocked Out" (Kingambit) | `VariableDamage` with `per: {subject: "player", count: "knockedOutCount"}` |
| "+50 for each point your opponent got last turn" (Hisuian Basculegion) | `per: {subject: "opponent", count: "pointsGainedLastTurn"}` |
| "+N for each time you used Sweets Relay" (Alcremie) | `per: {subject: "player", count: "attackUses:Sweets Relay"}`; the name is required, and is the key (not the attack id) because one attack is printed on several cards |
| "if you played a Supporter card from your hand during this turn" (Silvally) | condition `{subject: "player", check: "supporterPlayedThisTurn"}`; `"value": false` for "if you did not". True only on that player's own turn (the counter is not reset until their next turn starts, so it is stale on the opponent's turn and the check ignores it); takes no `operator` |
| "if you used Sweets Relay last turn" | condition `{subject: "player", check: "usedAttackLastTurn", value: ["Sweets Relay"]}` |
| "if one of your [D] Pokémon was Knocked Out last turn" (Zarude) | `{subject: "player", check: "knockedOutLastTurn", value: ["darkness"]}`; no `value` means any Pokémon |
| "if this Pokémon was damaged by an attack last turn" (Wobbuffet) | `{subject: "self", check: "damagedByAttackLastTurn"}`; only damage taken in the Active Spot counts |
| "if this Pokémon evolved this turn" (Politoed) | `{subject: "self", check: "evolvedThisTurn"}`, optionally `value: ["Poliwhirl Cub"]` to name the form it evolved from |
| "the first time this Pokémon attacks after coming into play" (Iron Bundle ex) | `{subject: "self", check: "firstAttackSincePlayed"}`; counted when the attack is declared, so it is true during that first attack and false from the second on; the count starts over when the Pokémon leaves play |

A check or measure that names an attack needs the name; the loader refuses `attackUses:` and `usedAttackLastTurn` without one. Example cards: `docs/examples/history-counters.json`.

## 8. Six things that trip people up

*What the engine promises about results, pauses and refusals is §6a; the items below are the mistakes people make anyway.*

**1. Don't mix a canonical `target` with legacy shorthand fields.**
For effects that still HAVE a shorthand (`AttachEnergy`, `EnergyDiscard`,
`MoveEnergy`), once you write a full `{ "query": ..., "selection": ...
}` object, that's authoritative — the engine won't also merge in an
`amount`/`chooser` field sitting next to it. Pick one style per effect.
`Discard` doesn't have a shorthand at all anymore (see §7.1) — canonical
form, or `{"type": "self"}`, every time.

**2. `filter` on a Pokémon-moving effect narrows the *Pokémon*, not the
Energy.** For `MoveEnergy`, `energyType` says what kind of Energy moves;
`filter` says which *Pokémon* count as valid sources by their own
type/stage — completely independent of what's attached to them. "Move a
Water Energy from 1 of your Benched **Water Pokémon**" needs *both*:
`"energyType": "water"` *and* `"filter": { "type": "water" }`. Leaving
the `filter` off would let a Grass Pokémon holding a stray Water Energy
qualify — which is wrong.

**3. One real decision per effect.** If a card's text implies two
sequential choices ("choose a Pokémon, then choose Energy on it"),
that's **two effects** in the list, linked by `id`/`ref` — not one effect
that tries to ask two questions. The engine can pause and resume a whole
effect *list*, but not in the middle of a single effect's own logic.

**4. `"all"` never pauses; a `chooser` always can.** If you want "every
qualifying Pokémon, no decision," use `cardinality.mode: "all"`. If you
want a *player* to decide, use `"exactly"`/`"playerChoice"` with a
`chooser`. Don't reach for a `chooser` "just in case" on an effect that's
really meant to hit everyone — it'll only raise a pause when there's more
than one candidate, but it's still the wrong shape for what the card is
supposed to do.

**5. Effects nested inside `onHeads`/`onTails` (or any nested list)
can't raise their own player decision.** Everything a nested effect
targets has to already be resolvable without asking — a fixed selector
(`self`, `activeOpponent`), or a `ref` to something the *outer* effect
already resolved before flipping. If a nested effect's target would need
its own real choice, restructure the card so that choice happens *before*
the coin flip, in the outer effect, and reference it via `ref`.

**6. Load the card, don't just read the JSON.** Run every new file
through a plain JSON validator (`python -m json.tool your-card.json`,
or your editor's own linting) *before* anything else — a missing comma
or a stray bracket is by far the most common mistake, and it's instant
to catch this way. Once it parses, load the whole card set: a `ref` to
an `id` that doesn't exist, a duplicate `id`, a `chooser` missing where
`selectionMode: "choose"` needs one, an impossible `distribute` bound —
these are all caught automatically the moment the card set loads, with
the offending card's key and effect path in the error. Treat a clean
parse and a clean load as your first two correctness checks, before
writing any manual test for the card's behavior.

**7. Names and type strings must match EXACTLY — same case, every time.**
`evolvesFrom: "Eevee"` will not match a card whose own `name` is
`"eevee"`; the evolution would never become legal. The whole card
database is now checked when it loads (`CardDatabase.ValidateEvolutionLinks`):
an `evolvesFrom` that matches no card name, or matches only cards of the wrong
stage, fails the load and names the card (and the near miss, if a case-insensitive
match exists). Likewise `"cost": ["Water"]` will never be paid by attached
`"water"` Energy — the attack becomes permanently unusable. Both checks
are exact-string and case-sensitive on purpose (so a real "different
species" typo doesn't get silently forgiven), which means a *casing*
typo gets the same silent treatment as a real mismatch. Species names
are Title Case; every type/energy string (`"fire"`, `"water"`,
`"lightning"`, …) is lowercase, matching every existing card — copy the
casing from a card you know works rather than retyping it.

**8. A `condition` is decided before its effect runs, from the state at that
moment.** It gates every effect, so a conditional `Heal`, `Draw` or
`ApplyStatus` is written with a `condition` on it - there is no need to wrap
it in anything. What trips people up: (a) an effect cannot read **its own**
result in its own `condition`; (b) `DamageModifier` and `Reaction` read their
condition later (when the damage is worked out / the event happens), so they
cannot read results of the list they sit in; (c) `negate` on a condition about a
Pokémon that is gone is true (§6.2); (d) a `filter` inside a query is evaluated
while the candidates are found and cannot read results at all.

---

## 9. Worked example: writing a new card from scratch

Let's author a fictional attack: *"Flip a coin. If heads, take a Fire
Energy from your Energy Zone and attach it to 1 of your Benched Fire
Pokémon. This attack does 30 damage to 1 of your opponent's Pokémon."*

Breaking down the text:
- A guaranteed effect: 30 damage to a *chosen* opposing Pokémon (not
  necessarily the Active) — an ordinary `Damage` effect with
  `target: "chooseOpponent"`.
- A coin-flip-gated bonus: on heads, attach Fire Energy to a chosen
  Benched Fire Pokémon — `AttachEnergy` with `source: "energyZone"`,
  filtered to Fire-type Benched Pokémon. The player picks the Pokémon, so
  it can't sit inside `onHeads` (§8, item 5): flip first, then make it
  depend on the flip.

```json
{
  "id": "attack-ember-share",
  "name": "Ember Share",
  "cost": ["fire"],
  "damage": 0,
  "effects": [
    {
      "type": "Damage",
      "target": "chooseOpponent",
      "amount": 30
    },
    {
      "type": "FlipCoins",
      "id": "flip",
      "coins": 1
    },
    {
      "type": "AttachEnergy",
      "condition": [ { "check": "triggered", "ref": "flip" } ],
      "target": {
        "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self", "filters": [ { "check": "type", "value": "fire" } ] },
        "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" }
      },
      "energyType": "fire",
      "amount": 1,
      "source": "energyZone"
    }
  ]
}
```

Notes on the choices made here:
- `damage: 0` on the attack itself, because *all* of this attack's
  damage lives inside the `effects` list (the guaranteed `Damage` effect)
  — not in the printed `damage` field. Mixing the two (nonzero printed
  `damage` *and* a `Damage`/`DamageModifier` effect doing roughly the
  same amount) is a classic sign the wrong shape was picked.
- The Energy attachment has a `triggered` condition that reads the flip,
  because it's conditional; the damage effect has none, because it's
  guaranteed.
- `AttachEnergy`'s target uses a canonical query with a `filter` in the
  `query` (narrowing *which* Benched Pokémon qualify) rather than a
  `condition` (which would gate a single fixed slot) — because there
  could be several Fire-type Benched Pokémon to choose from. The filter
  has to live inside `query`, not as a sibling field next to `target`'s
  shorthand keyword — see §4.2.

Load the card set, confirm it validates cleanly, and you're done — no
engine code required.

---

## 10. Checklist before submitting a new card

- [ ] `damage` on the attack is `0` if all damage is inside `effects`;
      nonzero only if some damage is guaranteed and the effects list
      layers a *bonus* on top.
- [ ] Every `target` is either a plain keyword or a full canonical
      `{query, selection}` object — not a mix of both styles.
- [ ] Any `filter` narrows a *pool of candidates*; any `condition` gates
      a *single fixed slot* (or an effect, using the board or an earlier
      result). Not interchangeable.
- [ ] Every `ref` names an `id` defined **earlier**, and asks for what that
      effect produces (`target`, `count` or `triggered`); the loader refuses
      anything else.
- [ ] Wherever the text says "if you did", "if it ...", "otherwise" or
      "or", the JSON uses `ran` / `selected` / `resultCount` / `triggered`
      and `anyOf` / `negate` (§6.1-6.2), not a workaround.
- [ ] Two sequential decisions are two effects linked by `id`/`ref`, not
      one effect asking twice.
- [ ] Nothing inside `onHeads`/`onTails` (or any nested list) needs a
      *new* player decision that wasn't already resolved before entering
      it.
- [ ] The card set loads without a validation error.
- [ ] The card's printed text and its JSON say the same thing — reread
      both side by side once more before calling it done.

## Knockout points

`pokemon.knockoutPoints` (optional, integer ≥ 1) is how many points the opponent scores when this Pokémon is Knocked Out. Leave it out for a regular Pokémon: the ruleset's `win.pointsPerKnockout` applies. Use 2 for an "ex" and 3 for a "Mega ex". The value of the card in play counts (an evolved Pokémon is worth what its top card says).

`toolSlotFree` (no value) is true for a Pokémon that can hold another Pokémon Tool, i.e. has fewer attached than it may hold: the ruleset's `board.toolsPerPokemon`, or the `amount` of its own `ToolSlots` Ability. It is the filter a Tool card is attached by; `toolAttached` with `negate` still means "has no Tool at all".

## Load-time checks added with the P1 work

The loader refuses (with the card and the path) what used to load and misbehave in play:

- `exactly k` over a query that can match several candidates needs `selectionMode` (`choose` + `chooser`, or `random`); only one side's Active Spot is single by construction.
- Filter and condition **values** come from closed vocabularies: `type` / `eventEnergyType` / `energyType` are the ten Energy types, `stage` is basic / stage1 / stage2, `status` is the five Special Conditions or `any`, `cardType` is pokemon / trainer / item / supporter / stadium / tool. A misspelling is an error, not a filter that never matches.
- A damage bonus (`VariableDamage`, an `instant` `DamageModifier`) must be at the top level of the attack, not inside a `FlipCoins` branch: there it would skip weakness, modifiers and reactions. Flip first (give the flip an `id`) and let the top-level bonus read it with `per` / `ref`.
- `Search` / `SearchRandom` read `source` `deck` (default) or `discard`, need `destination` `hand` or `bench`, and a `filter` of the keys `cardType`, `stage`, `name`, `type`.
- `coin.headsChance` must be below 1 (an `untilTails` flip would never end).
- A card's `condition` is evaluated once, by the engine, with the attack's cost.
- `FlipCoins` with `untilTails` reports `CoinsFlipped` before the effects its coins cause.

## Card folders

`data/cards/<set>/` holds released cards. `review-needed/` and `work-in-progress/` are **not** loaded by `CardDatabase.FromDirectory` unless a caller passes `Unreleased.ReviewNeeded` / `Unreleased.WorkInProgress` (the test suite does; the CLI and real games do not), and no shipped deck may use a card from them. `data/cards-desugared/` mirrors those two folders.
