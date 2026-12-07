# C2 rumor readiness note

**Rumor.** Everything here comes from one image, "C2 - NEW CARD EFFECTS" (owner, 2026-11-08): 19 effect *templates* "found in the files", with every `[Value]` still unknown. No C2 card text exists yet, no file under `data/cards` was written from it, and the probes use placeholder values (damage 20, number 2, a [R] type, the name "Pikachu"). When the real text is released, the survey (`docs/card-pool-survey.md`) and Phases 1 to 5 of `claude/set-coverage-plan.md` run again for it. `C2RumorProbeTests` is the executable version of this page.

A probe says only that the most natural encoding **loads** through the real loader; it does not say the card would *play* right, and the real card may read the template differently. Two expectations were wrong when first run (R10b, R17: predicted refused, they load), and several first encodings were vocabulary slips (a `binding` word, a target keyword), fixed by looking up the schema, not by building anything.

## Result: 19 templates, 22 probes (the Tool template is two probes, R10 and R11, and R10 has a second encoding, R10b)

| Verdict | Templates |
|---|---|
| **Load today** (17) | R01-R09, R12, R14-R20 |
| **Need engine work** (2; R13 built since, see below) | the Tool (R10 loads; its half R11, the damage threshold, is refused), R13 (count Trainer cards in the revealed hand) |
| Engine work: none new. Decisions or checks: see the table | |

## Owner decisions (2026-11-12)

| # | Decision |
|---|---|
| R01 | One chosen Pokemon (encoded). |
| R03 | Only the owner's attacks (`binding: team`, encoded). |
| R04 | A denial only blocks attaching; Tools already attached stay (encoded). |
| R09 | Most likely this turn (encoded), **but the door stays open for a passive**: probe R09b writes the same reduction as a passive Ability (`duration: permanent`) and loads. |
| R10 | A behavior test is wanted: **done**, `C2ToolBehaviorTests` plays the Tool-discards-itself encoding (R10b): it stays through the end of the owner's own turn, leaves at the end of the opponent's turn, and the holder stays. Use R10b, not R10 (`self` is the holder). |
| R11, R13 | Agreed: build the two small pieces when the real card text needs them, not now. **R13 is built** (2026-12): the C2 teaser Rotom ("for each Item card in your discard pile") needed the same card-type filter on a card-zone count, so `per.filter` now narrows `handSize` and `discardSize` by `cardType` / `name`. R11 is still open. |
| R15 | The condition is a placeholder by design: the encoding takes any condition the real card names. |
| R20 | Accepted as the global Bench `DamageModifier`; the "Abilities" half is checked when the real card exists. **Checked against the teaser Sunken Temple (2026-12):** a `DamageModifier` does not stop Ability damage, so the card is a global `DamagePrevention` with `includesAbilityDamage`, which needed `binding` readable on `DamagePrevention` (a Stadium must write `binding: "global"`). Built. |
| R05, R08, R09 | **Correction (2026-12):** these probes only proved the file LOADS. The teaser Young Expeditioner (= R08) failed its play test with `condition` (which is checked once, about the card's holder) and passes with `appliesWhen`, which is how Adaman, Cheren and Barry pick the Pokemon a timed modifier reaches. R08 and R09 are rewritten that way; R05 needs a `playCondition` for "your Active X" or the card stays playable with no target. |

## Template by template

| # | Template | Probe | What is open |
|---|---|---|---|
| R01 | Ability: once per turn, [damage] as ability damage to an opponent's Pokemon that already has damage | loads (`Damage` on a chosen opponent Pokemon, filter `damage > 0`) | **Decision:** one chosen Pokemon or each damaged one? The first is encoded; "each" is a `target` of all matching. |
| R02 | Ability: once per turn, draw [number] cards | loads | none |
| R03 | Static: increase damage dealt to Basic Pokemon by [number] | loads (`DamageModifier` outgoing, `binding: team`, condition: the defender is Basic) | **Decision:** only your attacks, or both players' (`binding: global`)? Active only, or Bench damage too? |
| R04 | Static: no player can attach Pokemon Tools | loads (two `Denial`s, `tool`, one per side) | **Decision:** Tools already attached stay (a denial only blocks attaching). |
| R05 | Attach [number] [type] Energy from your discard pile to your Active [card name] | loads (`AttachEnergy`, `filter: { name }`) | none beyond the name |
| R06 | Put [number] random [type] Pokemon from your deck into your hand | loads (`SearchRandom`, filter `type`) | none |
| R07 | Flip a coin. If heads, your [list of Pokemon] do +[damage] to the opponent's Active this turn | loads (a `name` check against a list) | none |
| R08 | Attacks do [number] less damage to your Basic Pokemon during the opponent's next turn | loads | none |
| R09 | Reduce the cost of attacks for [Pokemon 1] and [Pokemon 2] by [number] [type] | loads (`CostModifier`, `costType: attack`) | **Decision:** for how long? `thisTurn` is encoded. |
| R10 | Tool: attach to 1 of your Pokemon; discard it at the end of your opponent's turn | loads two ways; **`{"type":"self"}` means the HOLDER, so it would discard the wrong card**. R10b names the Tool with a Tool-entity query and `isSource`, and also loads | Behavior test done (see Owner decisions). |
| R11 | Tool: if the holder takes at least [number] damage from an opponent's attack, it deals [damage] to the attacker | **refused**: no condition reads the size of the damage in the event (`eventDamage`) | **Engine work (S):** an event-damage condition; the attacker reference already works (Rocky Helmet). |
| R12 | Attack: damage multiplied by the number of [type] Energy attached | loads (`per` with `filter: { type }`) | none |
| R13 | Attack: reveal the opponent's hand; damage is [damage] times the Trainer cards in it | **refused**: a hand count can be narrowed by card NAME only (`handCount:Name`), not by card type | **Engine work (S to M):** a card-type filter on a hand count. `RevealHand` loads. |
| R14 | Attack: an additional [damage] to [number] selected opponent's Pokemon | loads | none |
| R15 | Attack: if this Pokemon moved from the Bench to the Active Spot this turn, apply [condition] | loads (`movedToActiveThisTurn`) | the condition word is a placeholder |
| R16 | Attack: your opponent does not get a point when knocking out your Pokemon during their next turn | loads (a timed `Reaction` that cancels the points) | **Check:** it cancels the whole point award of an ex, not just one point. |
| R17 | Attack: discard 1 Energy from the attacker; the opponent's Active is Knocked Out at the end of the opponent's turn | loads (a timed `Reaction` on `endOfTurn`) | **Check:** "fixed to the Active Pokemon": a Pokemon that moves out before the end of turn is not Knocked Out, a replacement is not either. |
| R18 | Attack: both players draw [number] cards | loads (two `Draw`s) | none |
| R19 | Attack: flip a coin; if heads put [number] random cards from your discard pile into your deck | loads (`ShuffleIntoDeck`, random) | none |
| R20 | Stadium: Benched Pokemon can't be damaged by the other player's attacks or Abilities | loads as a global `DamageModifier` of -9999 on the Bench (`DamagePrevention` cannot be written on a Stadium: it takes no `binding`) | **Decision:** both sides' Benches (encoded), and **Check:** that the modifier also stops damage from Abilities, and what happens to a Bench Pokemon that is moved to the Active Spot. |

## What this means

- **Nothing blocks C2.** Two small engine pieces (R11, R13) would be built once the real values are known and the cards need them; both are well inside what the engine already does (an event condition; a filter on an existing count).
- Seven templates carry a real **decision** (R01, R03, R04, R09, R20, and the timing words in R10, R17); they need the actual card text, not a guess.
- **When C2 is released:** run `tools/survey/survey.py` against it, rerun these probes against the real wording, and open a gap table as for A3a and B3a.
