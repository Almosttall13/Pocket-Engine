# Trainer Coverage - Round 4: every Item, Supporter, Tool and Stadium

**Approved by the owner 2026-11-13, with the decisions in section 7 and one priority: Copycat goes first.**

Prepared 2026-11-13, after Round 3 closed A3a and B3a. This is a plan, not a result. Every count comes from the pinned dataset (`cards.gameplay.no-image.json`, sha256 `9979040f...fbc54`, 3,377 prints) and the repo snapshot as of today. Every claim about what the engine can or cannot write is a **hypothesis until a probe test says otherwise** (ground rule 4 of Round 3).

---

## 1. Goal and non-goals

**Goal.** Every Trainer print in the dataset (Item, Supporter, Tool, Stadium, and the Fossil Items) is either promoted, held in `review-needed` with a written reason, or deferred with a register row naming it.

**Non-goals.**
- Pokemon cards (their gaps are separate; where a Trainer gap also unblocks Pokemon, it is noted, not scheduled).
- Nested continuation (U01, U02, U21). Electric Generator is the one exception that needs a narrow answer (G8, decision D4); the choose-first workaround is **not** used.
- Shipping any card from rumored C2 text. The two C2 pieces (R11, R13) stay "build when the real text needs them".
- Effect-descriptor refactor, AI, performance work, changes to the two existing goldens.

The Round 3 ground rules apply unchanged (baseline first; one gap, one change; goldens byte-identical; probe before building; every mechanism gets its full contract; nothing silently unsupported; rumors labelled; one delivery form per change).

---

## 2. What is known today

| Fact | Number |
|---|---|
| Trainer prints in the dataset | **305** (Supporter 148, Item 71, Tool 52, Stadium 34) |
| Unique Trainer names | **177** |
| Encoded and released | 63 prints |
| Encoded, in `review-needed` (waiting for a person: `ReviewCards promote`) | **19** prints |
| Reprints of an encoded name that have no file of their own | **68** prints (a4b 32, b4b 34, a1a 1, P-A 1) |
| **Unencoded names** | **95 names / 155 prints** (Supporter 54, Item 23, Tool 17, Stadium 1) |

The 19 in `review-needed`: Rocky Helmet, Lum Berry, Volkner, Dawn, Poison Barb, Electrical Cord, Elemental Switch, Squirt Bottle, Flame Patch, Professor Sada, Super Potion, Max Repel, Full Heal, Lorelei, Blue's Provocation, Rika, Poke Mart Guy, Rising Star, Abandoned Station. They need review, not engineering.

**Method and caveats**
- Matching is by normalized id and name (accents and punctuation stripped). My first pass mis-counted X Speed and every promo because the repo writes `P-A-002` / `X-Speed` and the dataset writes `pa-002` / `X Speed`. Anything that re-runs this should use the same normalization (`tools/survey/survey.py` was not in the zip I received, so I did not re-use it).
- I could not build the .NET solution in this workspace (no SDK), so **nothing below was probed**. The tiers come from reading the card texts against the docs (`unsupported-patterns.md`, `card-pool-survey.md`, `set-coverage-round3.md`, the effect and filter tables in the authoring guide) and the primitive and predicate lists in `src/PocketEngine/Effects`.
- Four earlier "gaps" are already closed and need only encoding: Denial kinds (`specialCondition`, `healing`, `tool`, `stadium`), `LookAtDeck`, `ArrangeDeckTop`, `PutOnBench`, `KnockOut`, `StatusDamageModifier`, card tags.

---

## 3. The 95 unencoded names, in three tiers

| Tier | Meaning | Names | Prints |
|---|---|---|---|
| **T1 Ready** | a shipped card has the same shape; expected to load | 59 | 92 |
| **T2 Probe** | a natural encoding exists but one piece is unconfirmed (Electric Generator moves to T3) | 28 | 47 |
| **T3 Gap** | I found no primitive that does it (Electric Generator joins in section 3.1 after D4) | 8 | 16 |

Rule for T1: "loads" is not "works" (Round 3 found four such cases: Turo, Repel, Krookodile, Sableye). A behavior row is the proof, not the probe.

### 3.1 T3: engine gaps (8 gaps, 8 cards, 16 prints; G3 deferred)

| Gap | Card | Kind | Prints | Missing piece |
|---|---|---|---|---|
| G1 | Lucky Ice Pop | Item | B2-145, B4B-198, B4B-364 | trainer goes to hand instead of discard on a coin |
| G2 | Eevee Bag | Item | A3B-066, A4B-308, A4B-309 | player picks a mode (Choose 1) |
| G3 | Bounded Field | Stadium | B3-155, B4B-230, B4B-396 | Weakness x2 channel (Stadium). **Built 2026-11-22; all three prints reviewed and promoted 2026-11-24**, with each print played from hand through the Weakness gameplay tests. |
| G4 | Kiawe | Supporter | A3-150 | an effect that ends the turn |
| G5 | Rescue Scarf | Tool | A4-155 | Knock Out destination: hand instead of discard |
| G6 | Drayden | Supporter | B4-151 | one more random pick for a named attack |
| G7 | Team Rocket's Boss | Supporter | B4A-071 | PutOnBench from the opponent's hand, any number |
| G8 | Electric Generator | Item | B2A-086, B4B-199, B4B-365 | Implemented flip-first with a conditional top-level attachment. **All three prints reviewed and promoted 2026-11-24**; each runs the full coin/choice and save/resume tests. |

| Gap | Proposed design | Size | Also unblocks / watch for |
|---|---|---|---|
| G1 | A trainer-disposal override on the play frame: `onPlayed: returnToHand` guarded by a coin or a Heal result | S-M | Touches the Trainer follow-up frame, so check the **save format** first (stop condition). |
| G2 | A `Choose` primitive: `options` are effect lists, one is picked, each option may not itself pause (so no nested continuation). One new choice kind. | M | Eevee Bag now; Dustox and Unown later. New pause kind = **stop condition**, comes back to the owner. Field Blower (T2) may share it. |
| G3 | **BUILT 2026-11-22** (design: g3-weakness-design.md). Original text: a Weakness channel read by the damage pipeline (`WeaknessModifier`, multiplier, Stadium-bindable). Bounded Field gets a register row naming the ~10 cards that wait with it. | M | Bounded Field; also the ~10 Pokemon with "no Weakness / x1.5" texts. Needs a golden check: damage flow is the most pinned code. |
| G4 | An `EndTurn` effect that reuses the turn-end follow-up the attack flow already has | S | Kiawe. Must run after the Energy attach and refuse inside a branch that pauses. |
| G5 | A `KnockoutDestination` edit effect, in the family of `KnockoutPoints` and `SurviveKnockout` | S-M | Rescue Scarf. Decide what happens to the attached cards (assumed: Tools and Energy go to discard, like `ReturnPokemon`). |
| G6 | A timed "chosen N more times" modifier for a named random-target attack | S | Drayden (Draco Meteor). Check how `exactly.per` is stored so the save format does not change. |
| G7 | `PutOnBench` with source `hand` and owner `opponent`, any number, after `RevealHand` | S | Team Rocket's Boss. Hidden information: the sweep must cover it. |
| G8 | **Electric Generator, flip first (D4).** The player's choice of Benched [L] Pokemon happens after the coin, inside the heads branch: this is U01. Narrow design to be written first: one choice, last in the heads branch, nothing after it, so no general nested continuation. | M | **Stop condition:** a design note comes to the owner before any build. If the narrow form is refused, the card is deferred with a register row, not written with the choose-first workaround. |

### 3.2 T2: probe first (28 names, 47 prints)

Each probe is the most natural encoding through the real loader, with the expectation written down before the run. A probe that fails becomes a new gap row (G8 onward); one that loads still needs its behavior row.

| Card | Kind | Prints | What to probe |
|---|---|---|---|
| Pokémon Communication | Item | A2-146, A4B-316, A4B-317 | choice of hand card vs. random deck draw: order and self-draw |
| Nasty Notice | Item | B2B-065 | opponent chooses; discard count = hand size - 4 |
| Maintenance | Item | B2B-066 | play condition + choose 2 from hand |
| Field Blower | Item | B3-147, B4B-202, B4B-368 | one choice across Tools and the Stadium |
| Team Rocket's Thieving Machine | Item | B4A-067 | random Item from the OPPONENT's discard, minus same name |
| Genome Converter Y | Item | PC-009 | chosen source, all Energy, fixed named destination |
| Steel Apron | Tool | A4-153 | Special Condition immunity + recover + -10 |
| Dark Pendant | Tool | A4-154 | damaged Reaction: random card from opponent's hand |
| Heavy Helmet | Tool | B1-219 | condition on the holder's retreat cost |
| Protective Poncho | Tool | B2-147, B4B-209, B4B-375 | prevention only while on the Bench |
| Sitrus Berry | Tool | B1-218 | every turn's end, half-HP condition, discard if healed |
| Cheren | Supporter | B3-151 | incoming reduction only from opposing ex |
| Irida | Supporter | A2A-072, A4B-330, A4B-331 | multi-heal filtered by attached Energy type |
| Iono | Supporter | A2B-069, A4B-340, A4B-341, B2A-089 | count both hands before shuffling |
| Acerola | Supporter | A3-148 | move exactly 40 damage from a filtered own Pokemon |
| Lana | Supporter | A3-152 | play condition: named Pokemon in play, then gust |
| Piers | Supporter | B2-152 | play condition: named Pokemon in play |
| Juggler | Supporter | B2-151 | play condition: 3+ Energy types across the whole board |
| Psychic | Supporter | B4-150 | play condition: Active has an attack by name |
| Serena | Supporter | B1A-069, B4B-219, B4B-385 | filter: Mega Evolution Pokemon ex |
| Calem | Supporter | B2B-068, B4B-215, B4B-381 | count Mega ex on both boards |
| Team Star Grunt | Supporter | B2A-088 | filter: Pokemon that has an Ability |
| Team Rocket's Researcher | Supporter | B4A-069 | filter: name contains 'Team Rocket' |
| Elesa | Supporter | B3B-066 | Tools to hand, both sides |
| Morty | Supporter | A4A-071 | reorder the OPPONENT's deck top, N from board count |
| Hiker | Supporter | A4-161 | N from board count, reorder own deck top |
| Silver | Supporter | A4-158, A4B-336, A4B-337 | choose a Supporter from the revealed hand and shuffle it away |
| Skyla | Supporter | B4-152, B4B-221, B4B-387 | Switch with a Stage 1 condition |

### 3.3 T1: expected ready (59 names, 92 prints)

Families: seven Fossils; timed `DamageModifier` boosts by name list (Cynthia, Sophocles, Hau, Nemona, Korrina, Clemont's Backpack); timed incoming reductions (Adaman, Jasmine); Heal with Count (Mallow, Diantha, Whitney, Marlon); `SearchRandom` and `LookAtDeck` (Galactic Grunt, Elder, Fisher, Arven, Cabbie, Sightseer, Traveling Merchant, Puppy-Loving Girl, Clemont); Retreat and attack `CostModifier` (Barry, Goo-zooka, balloons, Inflatable Boat); the survey's built-and-not-encoded set (Hala, Iris, Will, Penny, Wallace, Lucky Mittens, Lucky Egg, Clear Veil, Leaf and Elegant Cape).

<details><summary>Full list</summary>

| Card | Kind | Prints | Note |
|---|---|---|---|
| Armor Fossil | Item | A2-145 | twin shape shipped |
| Plume Fossil | Item | B1-214 | twin shape shipped |
| Cover Fossil | Item | B1-216 | twin shape shipped |
| Jaw Fossil | Item | B2-144 | twin shape shipped |
| Sail Fossil | Item | B2-146 | twin shape shipped |
| Claw Fossil | Item | B4-146 | twin shape shipped |
| Root Fossil | Item | B4-147 | twin shape shipped |
| Fishing Net | Item | A3-143 | twin shape shipped |
| Rotom Dex | Item | A3-145 | twin shape shipped |
| Prank Spinner | Item | B1-213 | twin shape shipped |
| Hitting Hammer | Item | B1-215 | twin shape shipped |
| Order Pad | Item | B4-145, B4B-200, B4B-366 | twin shape shipped |
| Team Rocket's Goo-zooka | Item | B4A-068 | twin shape shipped |
| Clemont's Backpack | Item | B1A-066 | twin shape shipped |
| Leaf Cape | Tool | A3-147, A4B-324, A4B-325 | twin shape shipped |
| Leftovers | Tool | A3B-067 | twin shape shipped |
| Inflatable Boat | Tool | A4A-067 | twin shape shipped |
| Lucky Mittens | Tool | B1-220 | twin shape shipped |
| Metal Core Barrier | Tool | B2-148, B4B-210, B4B-376 | twin shape shipped |
| Big Air Balloon | Tool | B2A-087 | twin shape shipped |
| Lucky Egg | Tool | B3-148, B4B-205, B4B-371 | twin shape shipped |
| Small Balloon | Tool | B3B-064, B4B-206, B4B-372 | twin shape shipped |
| Elegant Cape | Tool | B3B-065, B4B-211, B4B-377 | twin shape shipped |
| Deceptive Needle | Tool | B4-148, B4B-204, B4B-370 | twin shape shipped |
| Clear Veil | Tool | B4-149 | twin shape shipped |
| Team Galactic Grunt | Supporter | A2-151 | twin shape shipped |
| Cynthia | Supporter | A2-152 | twin shape shipped |
| Celestic Town Elder | Supporter | A2A-073 | twin shape shipped |
| Barry | Supporter | A2A-074 | twin shape shipped |
| Adaman | Supporter | A2A-075 | twin shape shipped |
| Team Rocket Grunt | Supporter | A2B-072 | twin shape shipped |
| Ilima | Supporter | A3-149 | twin shape shipped |
| Guzma | Supporter | A3-151 | twin shape shipped |
| Sophocles | Supporter | A3-153 | twin shape shipped |
| Mallow | Supporter | A3-154 | twin shape shipped |
| Hau | Supporter | A3B-068 | twin shape shipped |
| Penny | Supporter | A3B-069, B2A-092 | twin shape shipped |
| Will | Supporter | A4-156 | twin shape shipped |
| Lyra | Supporter | A4-157, A4B-332, A4B-333 | twin shape shipped |
| Fisher | Supporter | A4-159 | twin shape shipped |
| Jasmine | Supporter | A4-160 | twin shape shipped |
| Whitney | Supporter | A4A-069 | twin shape shipped |
| Traveling Merchant | Supporter | A4A-070 | twin shape shipped |
| Marlon | Supporter | B1-221 | twin shape shipped |
| Hala | Supporter | B1-222 | twin shape shipped |
| Fantina | Supporter | B1-224 | twin shape shipped |
| Copycat | Supporter | B1-225, B4B-225, B4B-391 | twin shape shipped |
| Clemont | Supporter | B1A-068, B4B-218, B4B-384 | twin shape shipped |
| Diantha | Supporter | B2-149, B4B-214, B4B-380 | twin shape shipped |
| Sightseer | Supporter | B2-150 | twin shape shipped |
| Nemona | Supporter | B2A-090 | twin shape shipped |
| Arven | Supporter | B2A-091, B4B-222, B4B-388 | twin shape shipped |
| Iris | Supporter | B2B-067, B4B-212, B4B-378 | twin shape shipped |
| Korrina | Supporter | B3-149, B4B-217, B4B-383 | twin shape shipped |
| Cabbie | Supporter | B3-150 | twin shape shipped |
| Parasol Lady | Supporter | B3-152 | twin shape shipped |
| Puppy-Loving Girl | Supporter | B3B-067, B4B-216, B4B-382 | twin shape shipped |
| Wallace | Supporter | B3B-068, B4B-223, B4B-389 | twin shape shipped |
| Team Rocket's Master Plan | Supporter | B4A-070 | twin shape shipped |

</details>

### 3.4 Stadiums

Only **Bounded Field** is unencoded (G3). Twelve are released, one (Abandoned Station) waits in review, and the rest of the Stadium prints are a4b/b4b reprints (section 5).

---

## 4. Phases

Effort: S under half a day, M about a day, L several days. Each phase ends in a gate.

### Phase 0. Baseline and decisions (S)
1. One green `tools/ci.sh`, golden hashes and test count recorded in this plan.
2. Pin the dataset hash again; put the normalized matching (section 2) into `tools/survey/survey.py` so counts here are reproducible, and add a **Trainer coverage** section to its report.
3. Decisions D1-D4 and priority P1 are recorded (section 7, done 2026-11-13).
**Gate 0:** baseline recorded.

### Phase 1. Promote what is already written (S, needs a person)
Run `ReviewCards check` and `sheet` for the 19 `review-needed` Trainers, compare with the printed text, then `ReviewCards promote ... --by NAME`. Regenerate `data/cards-desugared`. This removes 19 of the 82 "encoded" names from doubt and finds any systematic error in Round 3's generator early.
**Gate 1:** 19 promoted or each held with a reason.

### Phase 2. Probe the unknowns (M)
Write `TrainerProbeTests` in the style of `A3aB3aProbeTests`: one probe per T2 card (29) and one per T3 card (7), expectation first, then run. Re-check a sample of five T1 cards (one per family) as controls. Output: the **gap table**, with every T2 card moved to T1 or to a numbered gap.
**Gate 2:** every one of the 95 names is T1, or tied to a gap row, or deferred with a reason. Report to the owner before anything is built.

### Phase 3. Triage and build the gaps (L)
Same rules as Round 3 Phase 2 and 4: order by cards unblocked, then size; one change per gap; the probe becomes a test that fails first; full contract per mechanism (load-time check, `EffectFields` row, pause entry, result kind, composition-matrix cells, register row, authoring guide, generated schema and docs); full CI; goldens unchanged.
- **Suggested order:** G4, G7, G6 (small, one card each) → G5 → G1 → G2 → G8 (after its design note is approved) → new gaps from Phase 2. G3 is deferred.
- **Pare-down trigger (same as Round 3):** more than 12 distinct gaps, or more than 40 texts needing new work, and I stop and show the table.
- **Stop conditions:** a new pause kind (G2: approved in principle by D2, but the design note still comes back), a save-format or ruleset-hash change (G1, G6), a golden that must change, G8's design, a Trainer that needs general nested continuation.
**Gate 3:** each gap built or deferred with a register row; CI green on Linux and Windows.

### Phase 4. Encode and review in waves (L)
Cards go into `data/cards/review-needed/`, checked with `ReviewCards check` against the dataset (name, text, type, tags), each with a **behavior row derived from the card text, not from the encoding**, then promoted.

| Wave | Cards | Notes |
|---|---|---|
| **4-0** | **Copycat first (owner priority)**: encode, behavior row, promote, and its 3 prints (b1-225, b4b-225, b4b-391) | Runs right after Gate 1, before the waves, in parallel with Phase 2 if the T1 control probes agree. It is a T1 card (the Polteageist pattern: `ShuffleHandIntoDeck`, then `Draw` with `per` over the opponent's hand size); the row must check that the count is read **after** the shuffle of your own hand and from the opponent's hand, and the hidden-information sweep must stay clean. |
| 4a | 7 Fossils, X-style Items and Tools in T1 (about 27 names) | Mostly copies of a shipped shape; fastest way to find any generator defect. |
| 4b | T1 Supporters (about 32 names) | Boosts, heals, searches, looks. |
| 4c | T2 cards that probed clean | After Phase 2. |
| 4d | T3 cards, one per gap | Each lands with its engine change. |

Each wave: batch of at most about 20 cards, a full CI run, the 150-game hidden-information sweep, and a short status paragraph here. New hidden-information events are expected for Dark Pendant, Silver, Morty, Hiker, Team Rocket's Boss, Nasty Notice, Prank Spinner and Pokemon Communication; each needs a deliberate entry in the non-interference sweep, not a broad one.
**Gate 4:** all 95 names promoted, held with a reason, or deferred.

### Phase 5. Reprints (M, depends on D1)
68 prints of encoded names have no file (a4b 32, b4b 34, a1a 1, P-A 1), plus the extra prints of newly encoded names (for example Iono has 4 prints, Irida 3, Copycat 3).
Plan for the recommended option (D1a): generate one file per print from the promoted original, with its own id and set, through a tool (`tools/ClonePrints`), run `ReviewCards check` on all of them, and give each ledger entry the note "identical to <original id>". The behavior table already accepts ids (Round 3, section 27), and the engine already tolerates shared names. If D1b (an alias mechanism) is chosen instead, it is its own change with a save-format check.
**Gate 5:** every Trainer print in the dataset resolves to a card in the database.

**Built 2026-11-23.** `ReviewCards clone-prints --dataset FILE [--dry-run]` writes one file per Trainer print that is word-for-word (name, subtype, text) the same as a card already in the database: 120 prints (A1A, A4B, B2A, B4B, P-A-008). Released originals get a copy next to them (new folders `a4b/`, `b4b/`) plus a ledger entry noted "identical to <original id>"; review-needed originals (Electric Generator B4B-199/365, Bounded Field B4B-230/396) stay in `review-needed/` with no ledger entry. Prints that read differently from the original are listed and left alone (none found). Gate 5 holds for every Trainer print whose original is built.

**Reviewed 2026-11-24.** Electric Generator B2a-086/B4B-199/B4B-365 and Bounded Field B3-155/B4B-230/B4B-396 now all have individual ledger reviews and exact-print gameplay evidence. Acerola, Hiker, Morty and Cheren were promoted in the same 22-print review; the review queue is empty. See the [review record](../review-needed-coverage-plan.md#remaining-mechanics-and-reprints--2026-11-24) for sources and test coverage.

### Phase 6. Close
Windows and Ubuntu CI, nightly sweep (5,000 games, fresh seed), `POCKET_NI_GAMES=150 POCKET_NI_STRIDE=1`, goldens at baseline, README and docs updated (`card-pool-survey.md`, `unsupported-patterns.md`, this plan's status), new coverage numbers from the survey.

---

## 5. Reprints in detail

Affected print ids: A1A-063, A4B-310, A4B-311, A4B-312, A4B-313, A4B-314, A4B-315, A4B-318, A4B-319, A4B-320, A4B-321, A4B-322, A4B-323, A4B-326, A4B-327, A4B-328, A4B-329, A4B-334, A4B-335, A4B-338, A4B-339, A4B-342, A4B-343, A4B-344, A4B-345, A4B-346, A4B-347, A4B-348, A4B-349, A4B-350, A4B-351, A4B-352, A4B-353, B4B-201, B4B-203, B4B-207, B4B-208, B4B-213, B4B-220, B4B-224, B4B-226, B4B-227, B4B-228, B4B-229, B4B-231, B4B-232, B4B-233, B4B-234, B4B-235, B4B-236, B4B-367, B4B-369, B4B-373, B4B-374, B4B-379, B4B-386, B4B-390, B4B-392, B4B-393, B4B-394, B4B-395, B4B-397, B4B-398, B4B-399, B4B-400, B4B-401, B4B-402, PA-008

Every one of these is a real card a player can hold; a deck list that names `a4b-322` will be refused today. The decision is D1.

---

## 6. Exit criteria

1. Every Trainer print in the pinned dataset is promoted, held in `review-needed` with a reason, or deferred with a register or backlog row.
2. Every mechanism built here has the full M3 contract; the build fails if one is missing.
3. Goldens `event-log.txt` and `refusal-log.txt` are byte-identical to the Phase 0 baseline; any new golden is a separate reviewed file.
4. Each new card has a behavior row written from the printed text.
5. Hidden-information sweep passes with only deliberate, narrow Intended entries.
6. Windows and Ubuntu CI, the nightly sweep and the 150-game sweep pass on the final state.
7. The survey reports Trainer coverage and says 0 unencoded.

---

## 7. Decisions (owner, 2026-11-13)

| # | Question | Decision |
|---|---|---|
| D1 | The 68 reprint prints: one generated file per print, or an alias? | **One generated file per print.** The ledger note is "identical to <original id>". |
| D2 | Build the mode choice (G2) for Eevee Bag and likely Field Blower? | **Build it.** The design note still comes back before the build (new choice kind). |
| D3 | Weakness channel (G3) for Bounded Field? | **Defer.** Bounded Field gets a register row; it waits with the ~10 Pokemon that need the same channel. |
| D4 | Electric Generator: choose-first workaround, or flip first? | **Flip first, as the card reads.** The workaround is dropped; the card becomes gap G8 and is deferred if the narrow design is refused. |
| P1 | Priority | **Copycat is produced first** (Phase 4, step 4-0). |

---

## 8. Risks

| Risk | What reduces it |
|---|---|
| T1 is a guess; some cards load but do nothing. | Behavior rows from the printed text; five control probes in Phase 2. |
| A gap I did not see (earlier rounds found four or five new ones per round). | Phase 2 reports before any build; pare-down trigger. |
| Touching the Trainer play frame or the damage pipeline moves a golden. | G1 and G3 last in their groups; goldens checked after each. |
| Review volume (about 95 + 68 prints) overwhelms the one person who can promote. | Waves of at most about 20; reprints promoted by "identical to" check; `ReviewCards check` does the number comparison. |
| Generator or dataset text errors repeat across a wave. | Wave 4a first, and review its sheet before 4b starts. |
| Matching slips (ids, punctuation) hide cards. | Normalization lives in the survey script and has a test. |

---

## 9. Status

| Phase | Status |
|---|---|
| 0 Baseline and decisions | **done 2026-11-13** (section 10) |
| 1 Promote the 19 | not started |
| 2 Probes | **done 2026-11-14; STOPPED at the pare-down trigger** (section 12): owner to approve the build list |
| 3 Build the gaps | not started |
| 4 Encode in waves | not started (Copycat first) |
| 5 Reprints | **done 2026-11-23** (PR #17; 120 prints, `ReviewCards clone-prints`) |
| 6 Close | **run 2026-11-24; criterion 7 met on 2026-11-24 once the six names landed** (section 13) |

---

## 10. Phase 0 results (2026-11-13)

**Environment.** .NET SDK 8.0.134 on Ubuntu 24.04, Release build, from the `RulesEngine.zip` snapshot. The zip has **no `PocketEngine.sln`, no `tools/ci.sh`, no `tools/survey/`, no `.github/` and no Client projects**, so I could not run `tools/ci.sh` itself. I built `PocketEngine.Tests` (which pulls in the engine, App, Simulation, Cli and ReviewCards) and ran its runner directly, which is the test part of the gate. The invariant sweep and desugared-data check from `ci.sh` were **not** run; neither were the nightly or 150-game sweeps (Phase 6).

| Item | Result |
|---|---|
| Build | succeeded, 0 warnings, 0 errors (warnings are errors in this repo) |
| Tests | **1,865 run, 1,862 pass, 3 fail**; about 2 minutes |
| Golden `event-log.txt` | `a95922e51c845d8202766f376f8cc3d82829c71dcadf75398a40fc633bf7edbe` (matches the Round 3 baseline prefix `a95922e5...`), unchanged by the run |
| Golden `refusal-log.txt` | `6fd647903c79a78d3ca640b1b5066c7afd7832a50fa64a420c22ef487302aa53` (matches `6fd64790...`), unchanged by the run |
| `data/cards/review-needed` | 229 files |

**The 3 failures, all about the snapshot, not the engine**
1. **Review gate (2 tests)** failed with `PocketEngine.sln not found`. With an empty stand-in `.sln` in my scratch copy only, both pass. Not a real failure; the real repo has the file.
2. **`Docs: the README links every page in docs/`** fails with "docs the README does not mention: `README.md`, `c2-rumor-readiness.md`". Two causes in the snapshot, to check against your repo:
   - `docs/c2-rumor-readiness.md` is not linked from the root `README.md` (Round 3's Gate 6 says it should be; the root README in the zip has no mention).
   - `docs/README.md` is a **stray older copy** of the root README (297 vs 314 lines), and `docs/docs/c2-rumor-readiness.md` and `docs/src/` are stray nested copies. They look like packaging artifacts, not repo content.
   If your repo is green on CI, this is the zip; if it is red, the fix is one README line plus deleting the strays.

**Not yet done from Phase 0:** step 0.2's survey change (normalized matching and a Trainer coverage section) needs `tools/survey/survey.py`, which is not in the zip; please send it, or tell me to write it fresh from `trainers2.json`-style logic. Gate 0 is met for the baseline numbers above; the survey change moves to the start of Phase 2.

---

## 11. Step 4-0: Copycat (2026-11-14)

**Built.** `B1-225 Copycat` as `data/cards/review-needed/b1-225-s-copycat.json`: `ShuffleHandIntoDeck` (self), then `Draw` with `per` over the opponent's `handSize`. It is the same pair of effects Chatot's Mimic already ships, so **no engine change**. The dataset text is identical for all three prints (b1-225, b4b-225, b4b-391); the two b4b prints are reprints and come in Phase 5 (D1), with the "identical to B1-225" ledger note.

**Tests (4 new; suite 1,869, was 1,865).** One behavior row (`Copycat / play`) played with the opponent holding 0, 1, 4 and 8 cards: the player's hand (two other cards) goes into the deck, one card is drawn per opponent card (or what the deck holds), **Copycat itself ends in the discard pile and is not shuffled into the deck**, the opponent's hand and deck are untouched, and the deck is shuffled once. `Round4PromotedCardTests` (new, 3 generic tests: names at keys; every Trainer plays from a hand with Pokemon in play or is cleanly refused) and `CardBehaviorTests` reads it through `Promoted`.
- **The row bites.** I broke the card three ways, rebuilding each time: counting your own hand instead of the opponent's, removing the shuffle, and shuffling the opponent's hand. Each one failed the row.
- **A slip I made and fixed:** the row was first inserted where it ran no test; the "exactly one entry" gate still passed because the entry existed. It now sits with the other rows in the static constructor. Worth knowing for later waves: that gate does not prove a row runs.
- Generated files refreshed: `data/cards-desugared` (+1), `data/reference/cards.json` (additive: Copycat, plus Electrical Cord, Iron Moth and a few Round 3 cards the reference file did not yet hold).

**Gate results.** Full `tools/ci.sh` build and tests: 1,869 run, 1,868 pass, 1 fail, the same docs-README failure as Phase 0 (a zip artifact; section 10). Mutation self-test ok; desugared data current; hidden-information sweep at 150 games / every decision passes; goldens byte-identical (`a95922e5...`, `6fd64790...`). The 1,000-game invariant sweep inside `ci.sh` passes. No new Intended entry was needed (Copycat reveals nothing).

**Your steps (ledger).** Apply `copycat-step-4-0.patch`, then `ReviewCards check`, `ReviewCards sheet B1-225`, compare with the printed card, `ReviewCards promote B1-225 --by NAME`, regenerate `data/cards-desugared` (delete it and run `DesugarCards data/cards data/cards-desugared`), commit the moved file, the ledger and the desugared folder.

---

## 12. Phase 2 results (2026-11-14): the gap table, and a stop

**What ran.** `TrainerProbeTests` (new, 48 tests, suite now 1,917): 43 load probes (30 for the 28 T2 cards, since two cards have two encodings; 8 for T3, Electric Generator among them by D4; 5 T1 controls) plus 5 play checks for the loaded cards that carried the most doubt. Expectations were written before the first run. **First run: 38 of 43 matched; 5 did not** (Thieving Machine, Genome Converter Y, Irida, Team Rocket's Researcher list form, Mallow); about a dozen encodings had to be corrected from the schema, because I used the wrong word (a cardinality keyword, `ref` placement, `coins: untilTails`, a string where the filter wants a string). Those are vocabulary slips, not gaps, and are listed in the file's comments.

**The play checks found three cards that LOAD but do not work** (the fifth "loads is not works" case after Turo, Repel, Krookodile and Sableye). The probes now pin today's behavior and fail loudly when a fix lands:
- Thieving Machine takes an Item from **your own** discard pile; `target` is ignored when `source` is a discard pile.
- Team Rocket's Boss places **nothing**, with no question asked, even over your own hand: `PutOnBench` reads only a discard pile or a deck.
- Maintenance is offered with one other card in hand: `required` counts the card being played as one of the cards it asks for.

### 12.1 Where the 95 names stand now

| State | Names | Cards |
|---|---|---|
| T1 ready (shape shipped) | 59 | see 3.3 |
| T2 loads, behavior row decides (Pokemon Communication, Genome Converter Y, Dark Pendant, Protective Poncho, Irida, Lana, Piers, Juggler, Team Rocket's Researcher with an explicit name list, Silver, Skyla) | 11 | |
| **Blocked by a gap** | **25** | Maintenance, Thieving Machine, Team Rocket's Boss, Eevee Bag, Field Blower, Lucky Ice Pop, Bounded Field, Kiawe, Rescue Scarf, Drayden, Electric Generator, Iono, Nasty Notice, Heavy Helmet, Serena, Calem, Team Star Grunt, Psychic, Steel Apron, Sitrus Berry, Cheren, Hiker, Morty, Acerola, Elesa |

70 of 95 are expected to be encodable now. Pokemon Communication carries a **behavior risk**: the printed order is "choose, then draw a random one from the rest", and the natural encoding shuffles first and then draws, so it can hand back the card just sent. Its row must test that, and it may turn into a gap.

### 12.2 The gap table (21 open + 1 deferred)

This is **over the pare-down trigger (more than 12 gaps)**, so nothing is built until you choose. Sizes are my estimate from reading the source; each gap's probe is in `TrainerProbeTests`.

| Gap | Cards | Missing piece (what the loader or play check said) | Size | Notes |
|---|---|---|---|---|
| G4 | Kiawe | no `EndTurn` effect | S | |
| G6 | Drayden | no extra-random-pick modifier for a named attack | S | |
| G7 | Team Rocket's Boss | `PutOnBench` cannot read a hand (it loads and does nothing) | S | hidden information: reveal first |
| G9 | Thieving Machine | `SearchRandom` ignores `target` for a discard source; no "except this name" | S | loads, plays wrong |
| G10 | Maintenance | `required` counts the Trainer itself in the hand | S | any Trainer with a required hand pick: audit the shipped ones |
| G11 | Iono | `ShuffleHandIntoDeck` produces no Count a later `Draw` can read | S | |
| G12 | Nasty Notice | a cardinality is a number or `per` over a deck: no "hand size minus 4" | S | |
| G13 | Heavy Helmet | no `retreatCost` check | S | |
| G15 | Team Star Grunt | no `hasAbility` check | S | also helps Pokemon |
| G16 | Psychic | no `hasAttack` (attack name) check | S | |
| G19 | Sitrus Berry | `remainingHp` cannot be compared with half of `maxHp` | S | Bidoof-style "half" |
| G2 | Eevee Bag, Field Blower | mode choice (`Choose`) | M | **approved by D2**; Field Blower needs it for "a Tool or the Stadium" |
| G14 | Serena, Calem | no `mega` filter key; `per` cannot count Pokemon in play with a filter | S-M | two small pieces |
| G23 | Elesa | `Discard` has no `destination` (Tools back to hand) | S-M | |
| G5 | Rescue Scarf | no Knock Out destination | S-M | |
| G1 | Lucky Ice Pop | no "this card goes to hand" disposal | S-M | save-format check |
| G18 | Steel Apron | no "when attached" trigger (`toolAttached`) for "recover from all Special Conditions" | S-M | the two standing halves already load |
| G20 | Cheren | an incoming modifier cannot read the attacker ("from Pokemon ex") | M | the attacker reference is refused in a standing condition |
| G21 | Hiker, Morty | `ArrangeDeckTop` has an integer `count` only and no `target` (Morty reorders the OPPONENT's deck) | M | hidden information; Morty is the harder half |
| G22 | Acerola | `MoveDamage` reads no `amount`; the destination is a Pokemon of the other side | M | |
| G8 | Electric Generator | a choice after the flip (U01) | M | stop condition: design note first (D4) |
| G3 | Bounded Field | Weakness channel | M | **deferred (D3)** |
| (G17) | Team Rocket's Researcher | a name-contains filter | S | **optional**: the explicit list loads, but must be kept up to date by hand |

### 12.3 Two findings that are not single-card gaps

- **F1. A failed `condition` does not make a Trainer unplayable.** Lana, Piers, Juggler and Psychic ("You can use this card only if...") would be playable and would spend the Supporter for nothing, exactly as the shipped Lusamine, Beast Wall and Rising Star do today (their rows accept either outcome). In the real game you cannot play them. Decision **D5** below.
- **F2. An unknown member inside a filter predicate is silently ignored.** Irida's first encoding put `"filter": {"type":"water"}` inside an `energyAttached` check (the real member is `energyType`); it loaded and healed **every** Pokemon. Other effect fields are refused (`MoveDamage does not read amount`), predicates are not. Proposal: refuse unknown members in a check at load, with a test (S), and audit the 63 shipped Trainers for one that relies on it.

### 12.4 Recommended build list (for Gate 2)

| Tier | Gaps | Cards unblocked | Why |
|---|---|---|---|
| A: build, one change each | G4, G6, G7, G9, G10, G11, G12, G13, G15, G16, G19, plus F2 | 11 cards | each is S, none touches a pause, the save format or a golden |
| B: build (D2) | G2 | 2 | already approved; its design note still comes back |
| C: your call | G14, G23, G5, G1, G18 | 6 | S-M each; G1 needs a save-format check |
| D: recommend defer | G20, G21, G22 | 4 | M, each needs a design (attacker conditions; opponent-deck reorder with hidden information; moving damage across sides) |
| E: stop, as agreed | G8 (design note first), G3 (deferred) | 2 | |

If Tiers A, B and C are all built, **93 of 95** names are encodable (D and E excepted: 5 cards stay deferred plus Bounded Field and Electric Generator pending their own decisions). Tier A + B alone makes 83 of 95.

### 12.5 Decisions needed (Gate 2)

| # | Question | Recommendation |
|---|---|---|
| D5 | F1: add a Trainer-level play condition that hides the card from the legal actions (and the AI), or keep today's "playable but does nothing"? | Add it: M, but it makes four new cards and five shipped ones right, and stops the AI wasting Supporters. Needs a design note (it touches legal-action generation). |
| D6 | Approve Tier A and B; decide Tier C; confirm Tier D is deferred. | As in 12.4. |
| D7 | F2: refuse unknown members in predicates at load. | Yes, with an audit of shipped cards first. |

**Not changed by this phase:** no engine code, no card file, goldens untouched. `TrainerProbeTests.cs` is the only change (patch attached).

---

## 13. Phase 6 results (2026-11-24)

Run on `main` after PR #18 (all promotions merged).

| Check | Result |
|---|---|
| `tools/ci.sh` (build, 2,565 tests, 1,000-game sweep, desugared data current) | pass |
| Nightly-style sweep (`POCKET_SMOKE_GAMES=5000`, seed 207810000) | pass |
| `POCKET_NI_GAMES=150 POCKET_NI_STRIDE=1` (non-interference tests) | pass |
| Golden `event-log.txt` | `168bccb5...`, unchanged |
| Golden `refusal-log.txt` | `37a4468c...`, unchanged |
| Windows CI | not run from this environment (GitHub Actions job `windows-latest`; check the PR) |

**Trainer coverage (survey, pinned 3,377-print dataset): 291 of 305 Trainer prints have a card file; 14 are unencoded.** Exit criterion 7 ("0 unencoded") is therefore not met. The 14 prints, 6 names, are the T2 cards that were never encoded: Irida (A2A-072, A4B-330, A4B-331), Silver (A4-158, A4B-336, A4B-337), Protective Poncho (B2-147, B4B-209, B4B-375), Skyla (B4-152, B4B-221, B4B-387), Dark Pendant (A4-154) and Team Rocket's Researcher (B4A-069). They need a probe and a register or backlog row each (criterion 1).

**Found while closing.** PR #16 (Thieving Machine) was opened against `g3-weakness`, which had already been merged, so the engine change and card never reached `main`. Re-applied as PR #19. Until it merges, B4A-067 counts as unencoded on `main` (15 prints).

The survey now prints this Trainer coverage section (`tools/survey/survey.py`), and its two closed gaps (a choice after a coin flip; Weakness / effect bypass) are marked DONE.

**Update, same day: the six names are encoded.** Irida, Silver, Skyla, Protective Poncho, Dark Pendant and Team Rocket's Researcher (14 prints) are in `review-needed/`; the survey now reads 305 of 305 Trainer prints with a card file, 0 unencoded. All six loaded with their probe encodings; two needed something new. (1) Filter key `nameContains` for the Researcher (the explicit list would have named 33 Pokemon and gone stale). (2) `DamagePrevention.includesAbilityDamage` for Protective Poncho: an Ability's damage is subject to no prevention by design, and this opt-in on a passive, incoming, permanent prevention covers the OPPONENT's Abilities (decided by the owner, 2026-11-24). Skyla's Stage 1 and Bench restrictions are a `playCondition`. Tests: `SixNamesCardTests` (13); mutation on the new code: no survivors that are not equivalent. The cards await promotion.

