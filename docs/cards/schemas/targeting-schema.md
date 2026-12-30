# Targeting Schema (Revision 2)

Defines how effects say *what they act on*, how candidates are found, how
final targets are chosen, and how all of that interacts with the engine's
pause/resume model. This revision is written against the current engine
(`RulesEngine`, `ResolutionContext`/`EffectsFrame` (see `continuations.md`), `PendingChoice`,
`ChoiceResponse`, `IActionGenerator`, `EventBus`) so it can be used to scope
implementation work directly. Section 15 lists the engine-side changes it
implies.

## Summary of changes from Revision 1

| # | Change | Why |
|---|---|---|
| 1 | New cardinality mode `distribute` (allocation, not subset) | "Split N Energy among Benched Pokémon" can't be expressed as a subset |
| 2 | Energy candidates are a **multiset** (`id` + `count`) | 3 Fire Energy on one Pokémon is one identity with multiplicity 3 |
| 3 | `selectionMode` split into `selectionMode` (`choose`/`random`) + `chooser` (`controller`/`opponent`) | "player" was ambiguous; aligns with `Switch.chooser` |
| 4 | Choice-raising rule is defined at runtime ("raise only if a real decision exists") | Removes a fuzzy authoring rule; forced picks never pause |
| 5 | Effective minimum = `min(min, \|candidates\|)` | Prevents unanswerable choices |
| 6 | Result-ref store lives in `ResolutionContext` and survives pause/resume | Refs otherwise break silently after a pause |
| 7 | Dangling-reference policy: **revalidate on use, zone-based** | Defined behavior when a referenced Pokémon leaves play |
| 8 | Evaluation timing per `binding` (instance freezes, team/global stay live) | Prevents the Cubone bug from re-entering via targeting |
| 9 | Lazy choice raising; dependent choices are sequential steps | Fits chained pauses; nested continuation stays out of scope |
| 10 | Canonical candidate-identity encoding; deterministic `contextId` | Replay, network, and agent friendliness |
| 11 | `required` + `TargetSelector.canSatisfy` | Keeps a single source of truth for legality |
| 12 | Specified random-selection algorithm | Replay stability |
| 13 | `visibility` on `PendingChoice` and event redaction | Hidden information |
| 14 | One predicate language shared by `filters` and `condition` | One evaluator in C# |
| 15 | `controller` dropped; `entity: "card"` + full zone list | Remove speculation; match ruleset zones |
| 16 | Load-time desugaring and validation; `TargetsSelected` event | Single engine code path; observability |

---

## 1. The pipeline

```
TargetSpec        = the instruction an effect carries in its "target" field
  ├─ TargetReference   = known target identity — no search happens
  └─ { TargetQuery, SelectionSpec }
       TargetQuery      → CandidateSet        (candidate generation)
       SelectionSpec + CandidateSet → SelectedTargets   (cardinality + who picks)

SelectedTargets → Resolution (DamageModifier, AttachEnergy, ApplyStatus, ...)
```

`TargetSpec` is a discriminated union and is the only thing an effect's
`target` field holds. `CandidateSet` and `SelectedTargets` are runtime
values, never authored in card JSON.

---

## 2. Candidate identity (canonical encoding)

Every candidate is a pair `{ "id": "<canonical id>", "count": <int> }`.
`count` is always `1` except for Energy. One shape everywhere means one
code path for validation, serialization, and agents.

| Entity | Canonical `id` | `count` |
|---|---|---|
| Pokémon in play | `pokemon:<instanceId>` | 1 |
| Card in a non-board zone (hand, deck, discard) | `card:<instanceId>` | 1 |
| Energy attached to a Pokémon | `energy:<pokemonInstanceId>:<energyType>` | number of that type attached |
| Energy in Energy Discard Pile | `energy:discard:<playerId>:<energyType>` | number of that type |
| Tool | `tool:<hostInstanceId>/<toolInstanceId>` (the older `tool:<hostInstanceId>` is still read, and means the host's first Tool) | 1 |
| Trainer (in resolution) | `trainer:<instanceId>` | 1 |

Rules:
- Ids are plain strings, stable, and derived only from state (never GUIDs
  generated at query time), so a `ChoiceResponse` is replayable and
  serializable.
- Pokémon identity is the persistent `InstanceId`. It survives
  repositioning and evolution. Because a Knocked-Out instance moves to
  `Discard` with the same `InstanceId`, "leaving play" is a **zone
  check**, not an identity check (see §9).
- Energy is still not individually identified: two Fire Energy on one
  Pokémon are indistinguishable. Multiplicity is expressed through
  `count`, not duplicate entries.

---

## 3. `TargetReference` — no search, no candidate set

```json
{ "type": "self" }
{ "type": "resultReference", "ref": "<id>" }
```

- `self` resolves to the source Pokémon (`ResolutionContext.SourceInstanceId`).
- `resultReference` resolves to the `SelectedTargets` stored under `ref`
  (see §10), **revalidated on use** (see §9).

Both resolve directly to `SelectedTargets`, skipping `CandidateSet` and
`SelectionSpec`.

---

## 4. Predicates (one language)

`filters` in a query, `filter` in the energy schema, and `condition` in the
damage schema all use the same predicate grammar so there is exactly one
evaluator in C#:

```json
{ "subject": "<subject>", "check": "<check>", "operator": "==" , "value": <any>, "negate": false }
```

- Inside `TargetQuery.filters`, `subject` defaults to `"candidate"` and may
  be omitted: `{ "check": "type", "value": "grass" }`.
- In `condition` arrays, `subject` is required (`self`, `activeSelf`,
  `opponentActive`, `board`, `player`, ...), as today.
- `operator` defaults to `==` (or membership when `value` is an array);
  `negate` defaults to `false`.
- Vocabulary is the union already documented in the damage and energy
  schemas: `type`, `stage`, `category`, `name`, `isEx`, `toolAttached`,
  `remainingHp`, `energyAttached`, `energyAttachedBeyondCost`, etc.

The distinction between `filter` (narrowing a choice among candidates) and
`condition` (gating an effect on a fixed slot) remains **structural**, not
about vocabulary.

---

## 5. `TargetQuery` — candidate generation only

```json
{
  "entity": "pokemon" | "energy" | "card" | "tool" | ["tool", "card"],   // a list only as ["tool", "card"] over zone ["attached", "stadium"]: a Tool or the Stadium, one question (Field Blower)
  "zone": { "location": "<zone>" | ["<zone>", ...], "attachedTo": <TargetQuery> },
  "owner": "self" | "opponent" | "any",
  "filters": [ <predicate>, ... ],
  "relationships": [ <relationship>, ... ]
}
```

**Zones** match the ruleset's zones of play:
`active`, `bench`, `hand`, `deck`, `discard`, `energyDiscard`, and
`attached` (Energy/Tools attached to Pokémon, scoped via `attachedTo`).
The Energy Zone is **not** queryable — it is generative, not a selection
among existing candidates (see the compatibility table).

**`entity: "card"`** covers any card in `hand`, `deck`, or `discard`; use a
`cardType` filter (`pokemon`, `trainer`, `supporter`, ...) to narrow. This
replaces separate `trainer` handling for zone queries. `entity: "trainer"`
from Revision 1 is retired; the trainer currently being resolved is
reachable through `self`-style context, not a query.

**`owner`**: omitted means `"any"`, identical to writing it explicitly.
Write `"any"` explicitly on cards where unrestricted ownership is
deliberate. Owner is resolved relative to the **controller of the
resolving effect**.

**`controller` is removed.** Pocket has no control-change effects, so
`owner == controller` always. Reintroduce it only when a card requires it.

**Relationships** (unchanged in meaning):
- **`attachedTo`** — scopes an Energy/Tool query to the result of a nested
  `TargetQuery` (Lt. Surge).
- **`selectedBy`** — set-membership against an earlier selection in this
  chain:
  ```json
  { "type": "selectedBy", "ref": "<id>", "negate": false }
  ```
  A candidate matches if it is a member of the `SelectedTargets` stored
  under `ref` (revalidated, §9). `negate: true` means "not a member" (e.g.
  "a different Benched Pokémon than the one already chosen"). Distinctness
  *within one selection* needs no relationship — `exactly 2` from one
  `CandidateSet` already yields 2 different candidates.
  For Energy candidates, membership is by `id`, and `count` is compared as
  "candidate count minus already-selected count".

`affectedBy` / `relatedTo` remain deferred (§16).

---

## 6. `CandidateSet`

```json
{ "candidates": [ { "id": "<canonical id>", "count": <int> }, ... ] }
```

Purely "everything that currently matches." Ordered deterministically (see
§12, contract 5). Its **total multiplicity** is the sum of `count` values;
its **size** is the number of entries.

---

## 7. `SelectionSpec` — cardinality, mode, chooser

```json
{
  "cardinality":
      { "mode": "exactly",      "value": <int> | { "per": { ... } } }
    | { "mode": "all" }
    | { "mode": "playerChoice", "min": <int>, "max": <int> }
    | { "mode": "distribute",   "total": <int>, "perTargetMax": <int>, "exact": true },
  "selectionMode": "choose" | "random" | "top",
  "chooser": "controller" | "opponent",
  "required": false
}
```

`value.per` is `{ "subject", "count" }` and may carry `"minus": N` (a whole number, default 0): the count is the measure minus N, never below 0 ("your opponent discards cards from their hand until they have 4": `{ "subject": "opponent", "count": "handSize", "minus": 4 }`, Nasty Notice). It also takes the `filter` an effect's `per` takes: "for each [M] Energy attached to this Pokémon" is `{ "subject": "self", "count": "energyAttached", "filter": { "type": "metal" } }` (Gholdengo ex).

### 7.1 The four cardinality modes

- **`exactly`** — select exactly `value` (or as many as exist, see under-fulfillment).
- **`all`** — every candidate; nothing to decide.
- **`playerChoice`** — the chooser picks a **sub-multiset** of the
  `CandidateSet`; the count *is* the size of what they picked. `min`/`max`
  bound it (`min: 0, max: <all>` for "any number"; `max: 2` for "up to 2").
- **`distribute`** — an **allocation**, not a selection. The chooser
  divides `total` units across candidates, where a single candidate may
  receive several. `perTargetMax` optionally caps units per candidate;
  `exact` (default `true`) requires the whole `total` be spent if capacity
  allows. This is the correct shape for "attach 2 Energy among your
  Benched Pokémon however you like." `SelectedTargets` for this mode carries
  the allocation (`count` per target).

### 7.2 `selectionMode` and `chooser`

- `selectionMode: "choose"` — someone decides. `chooser` is **required** and
  names who: `"controller"` (the effect's controller) or `"opponent"`
  (Sabrina-style forced choices). This is the same vocabulary as
  `Switch.chooser`.
- `selectionMode: "random"` — engine picks via `IRandomProvider`. No
  `chooser`. Never raises a `PendingChoice` (algorithm in §12.4).
- `selectionMode: "top"` — the first `value` candidates in the zone's own
  order: a deck's **top** cards ("discard the top 3 cards of your deck",
  Rhyperior). Only for `exactly`, over `entity: card` in `zone: deck` alone,
  with `owner` `self` or `opponent`, and no `filters` or relationships (with
  a filter it would mean "the top cards that match", which is a different
  thing). No `chooser`, no randomness, never a `PendingChoice`.
- Both are omitted for `all` (nothing to decide) and for queries that
  structurally can only yield the required count.

### 7.3 When a `PendingChoice` is actually raised (runtime rule)

Authors do not decide whether a choice pauses the game; the engine does:

> A `PendingChoice` is raised **only if more than one distinct valid
> selection exists** for the evaluated `CandidateSet`. Otherwise selection
> auto-resolves to the single valid outcome.

Consequences: `exactly 1` from a one-candidate set never pauses;
`exactly 2` of a single Energy identity with `count: 3` never pauses (only
one valid selection); `playerChoice` with a single candidate and
`min == max == count` never pauses.

### 7.4 Under-fulfillment and effective bounds

Let `N` be the set's total multiplicity.

- `exactly v`: effective count is `min(v, N)`.
- `playerChoice`: effective `min` is `min(min, N)`, effective `max` is
  `min(max, N)`. A choice with an unsatisfiable literal `min` is therefore
  never unanswerable.
- `distribute`: effective `total` is `min(total, capacity)` where capacity
  respects `perTargetMax`.
- Under-fulfillment is **not an error** in the targeting layer. Whether a
  smaller result is acceptable is the consuming effect's decision, unless
  `required` is set (§11).

---

## 8. `SelectedTargets`

```json
{ "targets": [ { "id": "<canonical id>", "count": <int> }, ... ] }
```

Always a sub-multiset of the `CandidateSet` it came from. For `distribute`,
`count` is the units allocated to that target. Handed to Resolution as-is.

---

## 9. Reference validity: revalidate on use

A stored `SelectedTargets` is a set of **identities**, not a promise that
they are still valid. Every time a `resultReference` or `selectedBy`
consumes one, each member is revalidated:

1. **Pokémon/Tool/Card**: still present in a zone permitted by the
   originating query's `zone.location` and `owner`. (Zone-based: a
   Knocked-Out Pokémon sharing its `InstanceId` in `Discard` is invalid for
   a `bench`/`active` query.)
2. **Energy**: the host Pokémon (or discard pile) still holds the type.
   The member's `count` is clamped to what is currently attached.
3. Invalid members are dropped; the result may be empty.

An empty result is valid and well-formed (§13). What it means is the
consuming effect's decision, exactly like a zero-candidate `CandidateSet`.

The originating `zone`/`owner` are recorded alongside the stored result
(§10) so revalidation needs no re-parsing of the query.

---

## 10. Result references and pause/resume

Any effect may carry `"id": "<name>"` to expose its resolved output.
Selections expose `SelectedTargets`; other effects may expose counts (see
the energy schema's `{ "ref", "of": "count" }`).

**Storage.** `ResolutionContext` carries a
`Dictionary<string, ResolvedResult>` (`SelectedTargets` plus its originating
zone/owner, or a count). This store **must** be carried through
`EffectsFrame` (as a `ResolutionSnapshot`) and preserved by the resume path
(`suspended.Context with { Choice = ... }`). Refs that work inline but
break after a pause are the single most likely bug here.

**Scope.** An `id` is visible to later effects in the same effect list and
to effects nested in it (`onHeads`/`onTails`, loops), **including the
effect's own `id` to its nested effects** (a `FlipCoins` pins its target
*before* flipping, so `onHeads` can `{ "ref": <its own id> }`). It is not
visible outside that list. At runtime there is one `Results` dictionary per
resolution, so the *loader* enforces the scope rule and rejects duplicate
ids anywhere in a card's effect tree (`EffectListValidator`).

**Counts.** A count produced by an effect (`EffectResult.Count`) is recorded
in `Results` by the effect runner, next to any targets that effect recorded,
so `{ "ref", "of": "count" }` and target refs share one store.

**Lifetime.** A result is snapshotted at the moment its step resolves and
never re-evaluated; only revalidated on use (§9).

---

## 11. Evaluation timing

### 11.1 By damage-schema `binding`

| `binding` | Query is evaluated | Stored as |
|---|---|---|
| `instance` | **Once, when the effect is applied**; resulting identities are frozen onto the affected card object | Identities (Cubone-style: does not follow the slot) |
| `team` | **Live**, each time the modifier is consulted | The query itself |
| `global` | **Live**, each time the modifier is consulted | The query itself |

Effects with no `binding` (`AttachEnergy`, `MoveEnergy`, `EnergyDiscard`,
`ApplyStatus`, etc.) evaluate their query when their step is reached.

### 11.2 Lazily, never ahead of time

A step's query is evaluated **when that step is reached**, not when the
effect list starts. With chained pauses (a knockout promotion, then an
effect choice), earlier steps and forced promotions change the board; later
candidates must reflect that. The only frozen snapshot in the pipeline is a
`PendingChoice`'s `candidates`, and that is frozen only from the moment the
choice is raised.

### 11.3 Dependent choices are sequential, not nested

"Choose a Pokémon, then choose Energy on it" is **two steps** linked by
`id`/`ref` and `attachedTo`, each with its own `PendingChoice`:

```json
[
  { "id": "who", "type": "MoveEnergy_Step1", "target": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } },
  { "type": "EnergyDiscard", "target": { "query": { "entity": "energy", "zone": { "location": "attached", "attachedTo": { "resultReference": "who" } } }, "selection": { "cardinality": { "mode": "playerChoice", "min": 0, "max": 2 }, "selectionMode": "choose", "chooser": "controller" } } }
]
```
(illustrative; effect naming follows the other schemas). A single nested
`SelectionSpec` is not allowed — nested continuation is a separate concern
outside this milestone's scope.

---

## 12. Evaluation contracts

`TargetSelector.Evaluate(TargetQuery, GameState, ResolutionContext) → CandidateSet`
is a **pure function**.

1. **No side effects.** Never mutates `GameState`, `ResolutionContext`, or
   any candidate.
2. **Deterministic.** Same inputs always give an equal `CandidateSet`.
3. **Conjunctive.** Entity, zone, owner, every filter, and every
   relationship must all match.
4. **`attachedTo` recurses.** The nested query is evaluated first; outer
   candidates are filtered by membership in that inner set. Energy `count`
   comes from the outer candidate's own attachment.
5. **Deterministically ordered.** Board position (Active, then Bench slots
   in order), then hand/discard order, then deck order; Energy candidates
   ordered by host position, then energy type in a fixed ordering (the
   ruleset's type list order).
6. **Total.** Always returns a well-formed `CandidateSet`, possibly empty;
   never throws for "nothing matched."
7. **Freshly evaluated.** Not cached across resolution steps (§11.2).

### 12.4 Random selection algorithm

`selectionMode: "random"` draws `k` units **without replacement** from the
ordered `CandidateSet` (expanded by `count`, in order) using successive
`IRandomProvider.Pick` calls over the shrinking list (one draw per unit,
which is a partial Fisher–Yates in effect), where
`k = min(requested, N)`. The **number of RNG calls depends only on `k`**,
never on candidate contents. This keeps seeded games stable across
refactors that don't change `k`. Any change to candidate ordering or
sampling procedure is a **replay-breaking change** and must be treated as
one.

---

## 13. Zero candidates

An empty `CandidateSet` or `SelectedTargets` is valid. What it means —
no-op, fallback effect, or failing the whole action — is entirely up to the
consuming effect (or to `required`, below), never to the query or the
`SelectionSpec` on the effect's behalf.

---

## 14. Choices, legality, hidden information, events

### 14.1 `PendingChoice` and `ChoiceResponse`

```
PendingChoice = {
  "contextId":   "<deterministic counter, e.g. choice-17>",
  "kind":        "select" | "distribute",
  "playerId":    "<chooser player id>",
  "candidates":  [ { "id": "<id>", "count": <int> }, ... ],   // frozen CandidateSet
  "cardinality": <copied from SelectionSpec, with effective bounds applied>,
  "visibility":  "public" | "chooserOnly"
}

ChoiceResponse = {
  "contextId": "<must match>",
  "selected":  [ { "id": "<id>", "count": <int> }, ... ]      // select
  // or
  "allocations": [ { "id": "<id>", "count": <int> }, ... ]    // distribute
}
```

- `contextId` is a deterministic per-game counter. **Never** a GUID or
  timestamp — either breaks replay determinism.
- `candidates` is frozen at raise time and not re-derived on response.
- Validation (contract 7 below) is strict: never coerce or correct.

### 14.2 `required` and legality

`SelectionSpec.required: true` declares that the effect cannot meaningfully
resolve without targets. "Cannot resolve" is judged against the **nominal**
minimum (`exactly v` needs `v`, `playerChoice` needs `min`, `distribute`
needs capacity for `total`, `all` needs one) and never less than 1 target:
the *clamped* effective minimum of §7.4 is always satisfiable by
construction, so testing against it would make `required` meaningless. The
engine exposes:

```
TargetSelector.CanSatisfy(TargetSpec, GameState, ResolutionContext) → bool
```

The Trainer being played is still in the hand when this is asked, but it has left it when it resolves, so a `hand` query never offers the card that is being played: Maintenance ("shuffle 2 cards from your hand") is playable only with two OTHER cards in hand.

`GenerateLegalActions` uses it to filter Trainers/Abilities/Attacks that
cannot possibly resolve, using the **same** `Evaluate` the engine uses at
resolution time. This preserves the single-source-of-truth property that
`HasSufficientEnergy`/`CanEvolveNow` already provide. Limitations:
- Only steps whose queries do not depend on an unresolved `resultReference`
  or `selectedBy` are checked; dependent steps are assumed satisfiable
  (conservative — never hides a legal action).
- Effects without `required` are always considered legal (current behavior).

### 14.3 Hidden information

Some candidates are hidden from the opponent (deck contents, cards in
hand). `visibility: "chooserOnly"` means the `candidates` list is delivered
only to the chooser. The `ChoicePending` event must **not** include
`Options`/`candidates` for non-chooser observers, and `TargetsSelected`
(below) redacts hidden ids the same way (count only). The engine holds the
full data; redaction is a projection applied when producing events/state
views for a given viewer.

### 14.4 Events

```
TargetsSelected {
  contextId?, effectId?, mode, resolution, chooser?,
  candidateCount, selected            // [{ id, count }], redacted per visibility
}
```

`resolution` is `auto` (no decision existed), `random`, or `supplied` (a
player's answer; `contextId` then names the `PendingChoice` it answered).
`selected` and `ChoicePending.candidates` are structured `[{ "id", "count" }]`
lists, not strings, so log/replay tooling never parses ids.

Emitted once per selection that involved a chooser or randomness, including
auto-resolved ones, so the CLI log and replay tooling can explain *why*
something was hit. **Structurally fixed selectors** (`activeOpponent`,
`benchSelf`, ... - no `selectionMode`) are silent: announcing them would add
an event to nearly every attack for no explanatory value.

Hidden information is carried as event metadata, not by mutating the log:
an event whose payload has `audience` (a player id) and `redact` (payload
keys) is projected per viewer by `EventBus.GetLogFor(viewerId)` /
`GameEvent.ProjectFor`, which removes those keys for everyone but the
audience. Counts (`candidateCount`) stay visible.

---

## 15. Engine impact

| Area | Change |
|---|---|
| `ResolutionContext` / `EffectsFrame` | Add `Results` store; carried through pause/resume in the frame's `ResolutionSnapshot` |
| `TargetSelector` (was `TargetSeletor.cs`) | `Evaluate`, `Select`, `CanSatisfy`, `Revalidate` as pure/near-pure functions; fixes filename typo |
| `PendingChoice` | Replace `Kind/Options/MinCount/MaxCount` with `contextId`, `kind`, `candidates` (id + count), `cardinality`, `visibility` |
| `ChoiceResponse` / `ChoiceResolver` | `selected`/`allocations` as `{id,count}`; validation implements contracts 5–7 |
| `GenerateChoiceResponses` | Enumerate from `candidates`; for `distribute`, offer one canonical allocation (same precedent as canonical retreat energy set) |
| `EventBus` | Add `TargetsSelected`; add viewer-based redaction |
| Card loader | Desugar shorthand → canonical `TargetSpec`; run load-time validation (below) |
| `IActionGenerator` | Use `CanSatisfy` for `required` effects |
| `Rng` / `IRandomProvider` | Add `k`-of-`N` sampling helper implementing §12.4 |

**Load-time validation** (reject the card, with the card key in the error):
- A `resultReference`/`selectedBy` names an `id` not defined earlier in scope.
- Duplicate `id` within one scope.
- `distribute.total` < 0, `perTargetMax` < 1, or `min > max` on `playerChoice`.
- `selectionMode: "choose"` without `chooser`, or `random`/`all` with one.
- A `controller` key (retired) or an unknown zone/entity name.
- A single `SelectionSpec` that depends on another choice inside itself
  (nested continuation; see §11.3).

---

## 16. Compatibility table: every existing selector, desugared

Card JSON authored against the previous draft keeps working; desugaring
happens once at load time. Changed rows are marked.

`ArrangeDeckTop.target` names the deck's owner rather than a Pokémon selection. Its `"self"` and `"allOpponent"` player keywords stay as strings in generated card data; an omitted target still means the controller's deck. The primitive rejects Pokémon queries here. The Tier D gameplay tests exercise both authored and generated Hiker and Morty cards.

| Shorthand | Desugars to |
|---|---|
| `"self"` | `TargetReference`: `{ "type": "self" }` |
| `{ "ref": "<id>", "of": "target" }` | `TargetReference`: `{ "type": "resultReference", "ref": "<id>" }` |
| `"activeSelf"` | Query: `{ entity: pokemon, zone: { location: active }, owner: self }` + Selection: `{ cardinality: { mode: exactly, value: 1 } }` |
| `"activeOpponent"` | Same, `owner: opponent` |
| `"benchSelf"` | Query: `zone.location: bench, owner: self` + `{ cardinality: { mode: all } }` |
| `"allSelf"` / `"allOpponent"` | `zone.location: [active, bench]` + `{ cardinality: { mode: all } }` |
| `"chooseOwn"` (+ `filter`) | Query with `filters` + `{ cardinality: exactly 1, selectionMode: choose, chooser: controller }` — **changed** (was `"player"`) |
| `"ownDeck"` (+ `filter`) | Query: `entity: card, zone.location: deck` + `{ cardinality: exactly 1, selectionMode: random }` |
| `{ selector: namedOwn, name }` | Query with `filters: [{ check: name, value }]` + `{ cardinality: exactly 1, selectionMode: choose, chooser: controller }` (2 copies can legally be in play) |
| `EnergyDiscard amount: "playerChoice"` | `{ cardinality: { mode: playerChoice, min: 0, max: <N> }, selectionMode: choose, chooser: controller }` over an Energy query |
| `AttachEnergy`/`MoveEnergy` `distribution: "playerChoice", pool: N` | `{ cardinality: { mode: **distribute**, total: N, exact: true }, selectionMode: choose, chooser: controller }` — **changed** (was `playerChoice` subset, which could not give one Pokémon multiple units) |
| `AttachEnergy`/`MoveEnergy` `distribution: "each"` | `{ cardinality: { mode: all } }` over the filtered candidates, flat `amount` applied per target |
| `EnergyDiscard energyType: "random"` | Energy query + `{ cardinality: exactly 1, selectionMode: random }` |
| `MoveEnergy source: "benchSelf"` (Lt. Surge) | Query: `entity: energy, zone: { location: attached, attachedTo: <bench query> }` + `{ cardinality: { mode: all } }` |
| `AttachEnergy source: "energyZone"` | Outside this system — generative |
| `Switch chooser: controller / opponent` | `chooser` field unchanged; now the same vocabulary as `SelectionSpec.chooser` |

---

## 17. Runtime contracts and test properties

1. **Determinism** — evaluating the same query twice on unchanged state gives equal `CandidateSet`s.
2. **Purity** — evaluation makes no observable change to `GameState` (snapshot equality).
3. **Soundness** — every candidate independently verifies against all constraints.
4. **Completeness** — every entity satisfying all constraints appears in the set.
5. **Subset property** — `SelectedTargets` is a sub-multiset of its `CandidateSet`; `distribute` never exceeds a candidate's capacity or `perTargetMax`.
6. **Under-fulfillment is defined, not an error** — a small set returns all available; only `required` (via `CanSatisfy`) treats it as a failure.
7. **Round-trip validity** — a `ChoiceResponse` that is not a valid sub-multiset/allocation of its `PendingChoice.candidates`, violates effective bounds, or has a mismatched `contextId` is rejected, never coerced.
8. **Snapshot immutability** — mutating `GameState` after a `PendingChoice` is raised does not change its `candidates`.
9. **Multiset correctness** — Energy with `count > 1` validates and selects correctly (e.g. `exactly 2` of Fire×3 yields `{fire, 2}`).
10. **Auto-resolve** — no `PendingChoice` is raised when only one distinct valid selection exists.
11. **Resume equivalence** — resolving with a pause mid-list produces the same final state as resolving inline with the same choice.
12. **Ref persistence** — results defined before a pause are usable after it.
13. **Stale refs** — a referenced Pokémon that is Knocked Out, retreated out of the required zone, or otherwise gone is dropped on use; the effect sees an empty set.
14. **Seeded replay** — `random` selection produces identical logs across runs for a given seed; RNG call count depends only on `k`.
15. **Shorthand equivalence** — each shorthand and its canonical desugared form produce identical `CandidateSet`s and identical logs.
16. **Redaction** — hidden candidates never appear in another viewer's `ChoicePending`/`TargetsSelected` events.
17. **Legality parity** — for `required` effects, `GenerateLegalActions` omits an action iff `CanSatisfy` is false at resolution time.

---

## 18. Query immutability

A `TargetQuery` is a declarative value with no mutable state, parsed once
from card JSON. The same instance is safely re-evaluated many times
(legality checks, every effect firing) and shared across the process
lifetime; only its output varies with `GameState`. Never clone or re-parse.

---

## 19. What's deferred, and why

The list of composition patterns an effect list cannot express, with what the loader does with each, is `unsupported-patterns.md`; this section is the older, shorter list of design deferrals.

- **`affectedBy` / `relatedTo`** — need `ResolutionContext` action-tracking that does not exist yet.
- **Full cardinality algebra** (`atLeast`, `atMost`, `range`) — `exactly`, `all`, `playerChoice`, `distribute` cover the current pool; add more when a card needs it.
- **`controller` on queries** — no control-change effects in Pocket.
- **Per-card Energy identity** — only if a card must distinguish two same-type Energy on one Pokémon.
- **Nested continuation** — dependent choices are modeled as sequential steps (§11.3); true nesting is a separate milestone.
- **Type-specific cost reductions and `Predicate` extensions** — added per concrete card, as in the other schemas.

---

## 20. Implementation status

Implemented and covered by tests (see `src/PocketEngine.Tests`; `--list` shows each as `[group] name`):

- Everything in §1-§18, wired through the primitive families (`DamageEffects`, `EnergyEffects`, `CardEffects`, `StandingEffects`, `FlowEffects`) and `EffectToolkit` (single-Pokemon targets, `EnergyDiscard`, `Switch`,
  `MoveEnergy` hosts, `AttachEnergy` distribution), `RulesEngine` (promotion, `select`/`distribute` legal
  responses, `required` legality shared by `GenerateLegalActions` and `PerformAction`) and the loader.
- **Authorable in card JSON**: string shorthands, `{ref, of}`, and the canonical `{type}` / `{query, selection}`
  object forms (parsed by `EffectTargetConverter` into `EffectTarget.Spec`; malformed specs fail the *load*).
  `AttachEnergy` accepts `distribution: "each" | "playerChoice"` + `pool`; `MoveEnergy` accepts `distribution: "playerChoice"` + `pool` only (Lunala; `each` is refused, U12).
- **Load-time validation** (`CardDatabase.LoadSet` -> `EffectListValidator`): dangling/duplicate ids, unknown
  keywords/zones/entities/checks, chooser/mode/bounds rules, distribution rules. A bad card is rejected with its
  key and effect path.
- **Behaviour deliberately unchanged**: `Search`/`SearchRandom`/`ArrangeDeckTop` keep their pre-schema pausing and
  RNG use (migrating them changes seeded logs; §12.4). They still raise fully-formed `PendingChoice`s.
- **One choice per primitive**: an effect needing two dependent choices must be authored as two effects linked by
  `id`/`ref` (§11.3). The known cases (`EnergyDiscard`, `AttachEnergy` from the discard pile, `MoveEnergy`, `MoveDamage` to a chosen destination) are refused when the card loads (U03-U05 and U25 in `unsupported-patterns.md`); the other primitives were audited for it in Milestone 3 (U06) and the runtime throws `NotSupportedException` as a backstop for any registered from outside.

The Energy Discard Pile is modeled (`PlayerState.EnergyDiscard`; the `energyDiscard` zone yields `energy:discard:<player>:<type>`
candidates), as are discard-pile recovery (`AttachEnergy.source: "discardPile"`) and `VariableDamage.per: { ref, of: "count" }`.
`MoveEnergy.distribution: "playerChoice"` is modeled (Lunala), and an `id` on a distributed `AttachEnergy` or `MoveEnergy` records the Pokémon that received the Energy. Still not modeled: "attach N *different* types of Energy" (Professor Sada; U13, wanted by a real card, to be built after Milestone 3) and card tags such as Ancient (an unknown `filter` key is refused at load, U14). What a read of an earlier result sees in every situation is `composition-matrix.md`. Everything an effect list cannot express is in `unsupported-patterns.md`.


---

## 21. Reading results: conditions, `source`, and what a reference may ask for (composable effects)

An effect `id` exposes up to three **kinds** of result, declared by its primitive (`EffectPrimitive.Produces`): **targets** (the selection it resolved), a **count**, and, for `FlipCoins`, a **verdict**. The loader refuses a reference that reads a kind its producer never records (`"of": "count"` on a `Heal`), instead of letting it read 0.

| Read as | Written | Needs |
|---|---|---|
| a selection | `{"ref": id, "of": "target"}` in `target`, `destination`, MoveEnergy's `source`; `{"ref": id}` as a condition `subject` | targets |
| a number | `{"ref": id, "of": "count"}` in `amount`, `coins`, `pool`, `per`, a condition `value` (`"of": "target"` = how many it selected) | count / targets |
| a coin-flip verdict | `{"ref": id, "of": "triggered"}` as a number (1 / 0), or the `triggered` condition | verdict |

`of` is one of `target`, `count`, `triggered`; anything else, a reference to an id not defined earlier in scope, or a reference whose producer does not make that kind, is a **load error** naming the card, the effect path and what the producer does produce. Where a reference cannot be read (a passive ability, a Reaction's own `condition`, `appliesWhen`: all read later, when no results exist) it is refused too.

**Conditions about results.**
* `"subject": {"ref": "p"}` makes a Pokemon check (`damage`, `energyAttached`, `status`, ...) about the Pokemon an earlier effect selected, **as it is now**. The reference is revalidated on use (section 9): a Pokemon that has been Knocked Out or left the zone it was chosen from is dropped, and a condition about a subject that resolves to nothing is **false for every quantifier**, `none` included (otherwise "none of them is damaged" would turn true exactly when the Pokemon is gone).
* `"value": {"ref": "d", "of": "count"}` compares a numeric check with an earlier result.
* `{"check": "triggered", "ref": "f"}` is true when the coin flip `f` met its success criterion: at least one heads, or every coin heads with `"mode": "all"` (`untilTails`: at least one heads). `"value": false` asks for the opposite. A flip that never ran (its own `condition` failed) has not triggered. No `subject` and no `operator`.
* A condition is decided before its own effect runs, so it cannot read its own `id`. Because it is evaluated at run time from the saved results, a condition reads the same thing after a pause and a save/load as without them. An attack's damage bonus whose condition reads a result pulls the producer in front of the damage, like any other reference.

**MoveEnergy `source`.** A keyword (`"benchSelf"`) or `{"ref": id, "of": "target"}`: the Pokemon an earlier effect selected, revalidated on use, narrowed by the effect's `filter` like a keyword source, and still subject to EffectPrevention. A source that resolves to nothing moves nothing. **Legality:** the Pokemon is not chosen yet when the card's playability is asked, so a reference source never makes a card unplayable (like a reference `destination`); the effect just moves nothing if the chosen Pokemon holds no matching Energy. Dependent-choice rules (one decision per primitive) are unchanged; a reference source with a chosen destination and unnamed Energy is refused as before.

**Required fields.** `Heal` needs `amount` (a number or a reference; `0` is how a selection-only step is written), `AttachEnergy` needs `energyType` (a type, or `"any"`), `FlipCoins` needs `coins` (a number, a reference, or `"untilTails"`). These are **load-time** rules only: the runtime keeps its old defaults for code that builds effects by hand and for primitives registered from outside, and no shipped card was affected.

**More result checks.** All are `Result`-subject checks: no `subject`, no `operator` except `resultCount`, and each is refused at load unless `ref` names an earlier effect that can produce the kind read.
* `{"check": "selected", "ref": "p"}`: the selection `p` still has at least one member **now** (revalidated, so a Pokemon that is gone counts as empty). Needs targets. `"value": false` asks for "nothing selected".
* `{"check": "ran", "ref": "x"}`: effect `x` ran rather than being skipped by its own `condition`. Any effect with an `id` can be asked this. The engine records `Ran` in the result when the effect completes.
* `{"check": "resultCount", "ref": "x", "operator": ">=", "value": 1}`: compares the number `x` produced (Energy moved, cards drawn, heads flipped, ...). Needs count; `value` may itself be a reference.

**Not and or.** Any condition entry may carry `"negate": true`, applied last (after a `quantifier`, and after the "subject resolves to nothing is false" rule, so the negation of a gone Pokemon is true: say `selected` first when "it is there and..." is meant). A group, `{"anyOf": [...]}` or `{"allOf": [...]}`, holds when some / every member does; groups nest and may be negated. A group carries only its list (and `negate`): mixing it with a `check`, leaving it empty, or putting leaf fields beside it is a load error, as is a leaf without a `check`. References inside groups are checked exactly like top-level ones. Entries of the `condition` array are still ANDed.

**Worked examples** (loaded and played by `ComposableEffectTests`): `docs/examples/composed-effects.json`. The how-to is in `authoring-cards-and-effects.md` section 6.

**Arithmetic and measures in a number.** Anywhere a number may be a reference (`amount` of effects that read it through the shared number reader, `coins`, `pool`) it may also be:
* a **measure**, `{"subject": "activeSelf", "count": "energyAttached"}` (the vocabulary of `per`, including a player's `benchSize` with `filter`), read off the board when the effect runs;
* an **expression**, `{"op": "sum" | "product" | "min" | "max" | "difference", "args": [ operand, ... ]}`, whose operands are numbers, `{ref, of}` references, measures or further expressions. `difference` takes exactly two (first minus second); the others one or more.

"Heal 10 for each Energy on your Active Pokemon" is `{"op": "product", "args": [10, {"subject": "activeSelf", "count": "energyAttached"}]}`; "heal 20 per heads, at most 40" is a `min` of 40 and a `product`. Evaluated when the effect runs, from the saved results and the live board, so it reads the same after a pause and a save/load. The result is computed in 64 bits, clamped, and **never below 0** (a quantity: 20 minus 50 is nothing). Load errors: an unknown operator, the wrong number of arguments, a keyword operand, a reference to an id not defined earlier or that does not produce what is read, an unknown measure, and `per` beside a computed `amount` (write a `product`). Primitives that need a literal number (`Damage`, `HpModifier`, `CostModifier`) still refuse a computed one; variable damage keeps `per`.

**More required fields (load time only).** `Draw` needs an `amount` or a `per`; `EnergyDiscard` needs `energyType` or `energyTypes` (left out, the runtime discards *all* attached Energy); `Discard` needs a canonical `target` (a keyword or a reference threw when the card was played).

**Heal's Count.** `Heal` leaves a Count as well as a selection: the damage it actually healed (0 when there was none to heal, summed over every Pokemon of a multi-target heal). "If you healed any damage in this way" is `{"check": "resultCount", "ref": "h", "operator": ">=", "value": 1}` on the effect with `id: "h"`; `ran` would be true even when nothing was healed.
