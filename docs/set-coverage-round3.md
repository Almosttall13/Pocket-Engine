# Set Coverage - Round 3: audit of A3a and B3a

Phase 1 of `claude/set-coverage-plan.md` (written 2026-11-08). Dataset: `cards.gameplay.no-image.json`, sha256 `9979040f62d16cdc4e0cf435fea31f39e7c809136c86f16b86e60cf2ee8fbc54`.
This page says what the engine can and cannot write today for the 143 prints of A3a (69) and B3a (74). **It is an audit, not a build list:** nothing here is built yet, and "loads" means the loader accepts the most natural encoding, not that the card plays right (each card still gets its own test when it is encoded).

## How it was done

1. **Classified** every print: Pokemon with an ability, with attack text, with plain attacks; Trainers.
2. **Twin check.** A text counts as having a *twin* when its text, with numbers and the card's own name replaced, equals the text of a card already encoded in the repo. 46 of the 98 effect texts have one; they are written the same way, so they are expected to load. This is precedent, not a probe.
3. **Probes** for the other 52 texts: `A3aB3aProbeTests` loads the most natural encoding of each through the real loader. The expectation was written first; on the first run 15 of 52 differed, and each difference was read. Most were my own slips in the vocabulary (for example, `Denial` takes an `attackId`, and the conditions `firstAttackSincePlayed` and `evolvedThisTurn` already exist), not engine gaps; the encodings were corrected and the expectations of real gaps were recorded.
4. The 48 plain-attack Pokemon have no effect text and are expected to load; the first card file per kind will confirm it.

## Result in one table

| State | Prints | Notes |
|---|---|---|
| No effect text (plain attacks) | 48 | expected to load |
| Effect text with an encoded twin | 46 texts | expected to load (precedent) |
| Effect text, probe loads | 32 probes | includes Miraidon ex / Koraidon ex ability (one shape) |
| **Blocked by a gap** | **19 cards** | 11 gaps, below |
| Already encoded | 2 | A3a Pheromosa, B3a Area Zero |

## The gaps

*Status 2026-11-09 (night): Phase 5 batch 1 (9 cards) is written and waiting for promotion. G5 (`StatusDamageModifier`, Nihilego) is built, which completes the approved build list. G3 (`KnockOut`, Bewear and Raging Bolt) is built. G7 (`RevealDeck`, Looker) is built. G8 (random Energy from the discard pile; Lusamine) is built. G4 (denial kinds `healing`, `tool`, `stadium`; Claydol, Flutter Mane ex) is built. G11 (`energyTypesAttached`, Terapagos ex) is built too. G6 (`supporterPlayedThisTurn`, Silvally) is built too; its probe loads. Status 2026-11-08: G1 (card tags) is built. The probes for Celesteela, Beast Wall, Beastite, Iron Valiant, both Booster Energy Capsules and Professor Turo now load; Lusamine waits for G8, Sada for G2. The dataset does carry `special_tags` (only on tagged prints, which the first read of its fields missed).*

Sizes are a first guess from the refusal message and the code area it would touch: **S** under half a day, **M** about a day, **L** several days. Every gap that is built also gets the full contract (load check, field row, pause entry, result kind, matrix cells, register row, authoring guide).

| # | Gap | Cards blocked | What the loader says | Size |
|---|---|---|---|---|
| G1 | **Card tags** (`ancient`, `future`, `ultra_beasts`, `dual_type`): a `tag` condition check and a `tag` filter key. **Built 2026-11-08** (probes now load; Sada still needs G2) | **9**: Celesteela, Beast Wall, Beastite, Lusamine, Iron Valiant, Ancient Booster Energy Capsule, Future Booster Energy Capsule, Professor Sada, Professor Turo | `unknown condition check 'tag'`, `unknown filter check 'tag'` | M |
| G2 | **Sada**: "3 different types of Energy from the discard pile, in any way you like" | 1 (Sada; also needs G1) | `distinctTypes` is not a field (U13) | **L** (see below) |
| G3 | **Knock Out** an opponent's Pokemon as an effect (**built 2026-11-09**) | 2: Bewear, Raging Bolt | `unknown effect type 'KnockOut'` | M (it must go through the normal Knock Out flow: points, promotion, reactions) |
| G4 | **More Denial kinds**: healing (global, passive), Tool cards, Stadium cards. **Built 2026-11-09** | 2: Claydol (healing); Flutter Mane ex (Tool, Stadium; its Item and Supporter parts already load) | `unknown denial kind 'healing'`, `'tool'`, `'stadium'` | S to M |
| G5 | **Poison damage amount** changed by an ability (+10) (**built 2026-11-09**) | 1: Nihilego | `DamageModifier does not read 'source'` | M |
| G6 | **"You played a Supporter this turn"** as a condition on the player (`playedThisTurn` is about a Pokemon). **Built 2026-11-09** as `supporterPlayedThisTurn` | 1: Silvally | `playedThisTurn is about a Pokemon` | S |
| G7 | **Reveal the Supporters in the opponent's deck** (**built 2026-11-09**) | 1: Looker | `unknown effect type 'RevealDeck'` | S to M (new hidden-information event: the non-interference sweep must cover it) |
| G8 | **Random Energy from the discard pile to a chosen Pokemon**. **Built 2026-11-09** | 1: Lusamine (also G1) | "AttachEnergy from the Energy Discard Pile chooses a Pokemon and then may need to choose which Energy" (U04) | S to M |
| G9 | **A choice inside a Reaction's `then`**, plus "1 Energy each to 2 chosen Pokemon" | 1: Electrical Cord | `MoveEnergy` `distribution` and a choice in a Reaction (U02, U12) | **L, and a stop sign** (nested continuation) |
| G10 | **Tiered bonus read from a coin result** (1 heads +20, 2 heads +50, 3 heads +120) | 1: Iron Moth | "a reference to 'f' cannot be used here: this is read later" | M; flat `Damage` loads but skips Weakness, so it is **not** the printed card |
| G11 | **Count of Energy types attached** (`per`). **Built 2026-11-09** | 1: Terapagos ex | `unknown count 'energyTypesAttached'` | S |

Card counts do not add up to 19 because Lusamine is in G1 and G8, and Sada in G1 and G2.

## Reading the table

* **G1 is the one that matters:** 9 of the 19 blocked cards need it, in both sets (Ultra Beasts in A3a, Ancient and Future in B3a). It is also the prerequisite for Sada.
* **Stop sign:** G9 (Electrical Cord) is the nested-continuation case the plan puts out of scope. Recommended: defer, register row (U02 already covers it, with this card named).
* **Not blocked, but worth a test of its own when encoded:** every "loads" card still needs a play test. The riskiest: Zeraora (turn-count Reaction), Miraidon ex and Koraidon ex (move all Energy after a switch), Glimmora (Knock Out points from a coin), Garganacl (Pokemon Checkup heal), Altaria (prevention on one branch of a coin).
* **Counts against the plan's pare-down trigger** (more than 12 distinct gaps, or more than 40 texts needing new work): 11 gaps, 19 cards. **Below the trigger**, so the plan does not ask you to pare anything down; Gate 2 is your approval of the build list.

## Sizing Professor Sada (G2)

Sada's difficulty is not the tag. It is that one card asks the player for **two dependent things**: which Energy (the pile may hold more than three types; they must be 3 *different* types) and which Ancient Pokemon each goes to. The register's U13 notes say the same.

| Option | What it is | Cost | Verdict |
|---|---|---|---|
| (a) Two effects linked by `id`/`ref` | A first effect chooses the Energy; a second distributes them | A new **result kind** (a set of Energy cards) and its matrix cells, plus a choice of 3 distinct types | Larger than it looks: breaks "results are Pokemon, numbers or verdicts" |
| (b) One decision with a richer answer | The existing "distribute among Pokemon" choice, but each unit also carries an Energy type: the answer is "this Pokemon gets these types", checked as 3 distinct types available in the pile | An extended answer shape for one existing choice (not a new pause kind), U23 relaxed for a discard-pile source that *moves* Energy (nothing is made from nothing), legal-action enumeration for agents | Smaller, and keeps one decision per primitive |

My view, to be proven in Phase 3's design note: **(b)**, sized **L** on its own, mostly in the legal-action enumeration for the agents and the save/replay checks. If it turns out to need a new pause kind, that is a stop condition and it comes back to you. Sada is **one card**; the plan lets you defer it without blocking anything else.

## Suggested build order (for Gate 2, not yet a decision)

1. **G1 tags** (9 cards; prerequisite for Sada).
2. The small gaps with one card each, in the order that unblocks the most play: G6, G11, G4, G8, G7.
3. **G3 Knock Out** (2 cards) and **G5 poison** (1 card).
4. **G10** and **G2 (Sada)**, only if you want them: both are L-ish for a single card.
5. **G9**: deferred (stop sign).

If everything in steps 1 to 3 is built, 16 of the 19 blocked cards become encodable.

## Rerunning

```
python3 tools/survey/survey.py --dataset cards.json        # coverage and gaps per set
dotnet test --filter "A3a/B3a probe"                         # the probes
```

When a gap is built, its probe flips from "refused" to "loads" (change the expectation in the same change) and a real test takes over.
