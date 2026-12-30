# Card-pool survey: which real cards hit the open composition gaps

Written 2026-10-20. Question: before building nested continuation, result contents or cross-turn results, do real cards need them?

## Method

* **Pool:** the public dataset `chase-mew/pokemon-tcg-pocket-cards` (`data/v5/cards.gameplay.no-image.json`): 3,233 prints, 876 unique effect texts (ability, attack and Trainer text).
* **Shipped:** a text counts as shipped when a card with the same name and the same move name is in `data/cards` (including `review-needed/`). 709 unique texts are not shipped.
* **Buckets:** keyword patterns, first match wins (so a card appears in one bucket only). 563 texts matched no pattern and were **not** reviewed one by one. Their count is not a measure of unsupported cards.
* **Checked against the engine:** the main claims below were tried by loading real card encodings (Rillaboom, Diantha, Arboliva, Aipom, Manaphy) in a throwaway test.
* **Not done:** every card was not encoded. "Unshipped" means "not in the repo", not "unsupported".

## The open composition gaps: how many real cards need them

| Gap | Cards | Verdict |
|---|---|---|
| Choice inside a coin-flip branch or a Reaction's `then` | Rillaboom, Chinchou (flip, then switch in a chosen Benched Pokemon), Absol (flip, reveal hand, choose a Supporter to discard). Confirmed: the loader refuses Rillaboom's encoding. | 3 cards |
| Choice remembered across turns | Armaldo, Meowscarada ex ("the spot you chose", acted on at the end of the opponent's next turn). Quagsire (a random attack chosen now, denied next turn) is the same shape. | 2-3 cards |
| Result contents / repeat over a selection | Manaphy, Carbink (loads today: AttachEnergy with a 2-Pokemon selection). Gyarados, Slowking, Mega Rayquaza ex, and the Puppy Pile family use a Count (works). May ("for each Pokemon you put in your hand, choose one to shuffle back") is the only real "results hold cards" case. | about 1 card |

Conclusion: the three big engine pieces are not justified by real cards. A fourth gap did show up and was fixed, below.

## Fixed during the survey

**Heal did not report how much it healed.** "If you healed any damage in this way" (Diantha, Lucky Ice Pop, Mallow, Arboliva, Sitrus Berry) could not be written, because `resultCount` on a Heal was refused at load, and `ran` is true even when nothing was healed. `Heal` now declares `Targets | Count`; the Count is the damage actually healed (0 when there was none). (The multi-target heal already returned this and the declaration was wrong.) Test: `composable: Heal reports the damage it actually healed...`.

## Larger gaps the survey found that are not about composition

* **Missing triggers.** `ReactionTrigger` is `Damaged`, `EnergyAttachedFromZone`, `EndOfTurn`. The engine has no "when you play this Pokemon from your hand to evolve / put it onto your Bench" trigger: 18 unshipped texts, 19 cards (Charmeleon, Crawdaunt, Delcatty, Drizzile, Galarian Perrserker, Inteleon, Koraidon ex, Milotic, Miraidon ex, Misdreavus, Poltchageist, Polteageist, Raichu, Raticate, Roaring Moon, Samurott, Sylveon ex, Team Rocket's Raticate ex and Weezing ex). 13 texts (15 cards) need "during Pokemon Checkup", "at the end of your turn", "at the beginning of your turn" or "at the end of your first turn" (Entei ex, Flygon ex, Garganacl, Glaceon ex, Meloetta, Raikou ex, Snorlax ex, Suicune ex, Zeraora, Caterpie, Darkrai, Leftovers, Sitrus Berry ...). 23 texts (28 cards) use other trigger shapes (Knocked Out, "first damaged after coming into play", "whenever your opponent attaches", "would be Knocked Out").
* **Random choice among targets.** "1 of your opponent's Pokemon is chosen at random N times" (Wugtrio ex, Noivern, Rayquaza ex, Mega Ampharos ex, Magcargo, Zapdos, Gholdengo ex ...). Not tested here.
* **Copy / reuse another card's effect** (Penny, Smeargle, Mew, Clefairy/Mimikyu partly shipped) and **coin re-roll** abilities (Victini, Gholdengo): 5 cards, each needing its own mechanism.

## Recommendation

1. Do not build nested continuation, result contents or cross-turn results now; revisit if more of the 3-card and 2-card groups appear in the next sets.
2. The triggers are where real cards are blocked. "When played / evolved / benched from hand" and the turn-boundary triggers (about 30 cards between them) are an engine feature of their own (a trigger event plus the ability usage rule), separate from composition.
3. Re-run this survey when a new set is added (the script is a few dozen lines; the dataset is public).

## Update: trigger work (2026-10-20)

Built after this survey (tests in `TriggeredAbilityTests`, `TurnTriggerTests`; schema in `reaction-schema.md`):

* **`trigger: onEvolve` / `onBench`** on an ability: a yes/no offer when the Pokemon is played from hand, then the ability runs like any other, so its own choices work. Covers the 18 "when you play this Pokemon from your hand to evolve / onto your Bench" texts, including the ones that need a choice (Delcatty, Milotic, Roaring Moon, Koraidon ex) - provided the effects themselves exist (see below).
* **`pokemonCheckup` and `startOfTurn` Reaction events and the `eventTurn` check** (`own` / `opponent`): "At the end of your turn", "During Pokemon Checkup", "At the beginning of your turn", "At the end of your first turn". Covers the 13 turn-boundary texts that only need a Reaction-sized effect (draw, heal, damage, attach from the Energy Zone).

Corrections to the survey above:
* The "other trigger shapes" bucket (23 texts, 28 cards) over-counted. Most of it is already supported by `damaged` / `energyAttachedFromZone` with `eventKnockedOut` / `eventEnergyType` (Darkrai ex, Cresselia ex, Spiritomb, Team Rocket's Electrode, Komala ...). What is really missing there: damage interception with a coin flip ("flip a coin, if heads prevent that damage / -100 damage": Meowth is shipped but Bastiodon, Hisuian Goodra, Togekiss are variants), "would be Knocked Out" replacement (Conkeldurr, Ursaluna, Hala), "first damaged after coming into play" (Mimikyu ex), "when this Pokemon is Knocked Out, flip a coin ... no points" (Dusknoir, Glimmora), and "Knocked Out by this Pokemon's attacks" (Garchomp, Zoroark, Lucky Mittens, Iris).
* A triggered ability is only as good as its effects. Several still need a primitive that does not exist yet: put a random Pokemon / evolution card from the deck onto a Pokemon (Porygon2, Caterpie, Quick-Grow Extract), "reveal the opponent's hand" with a follow-up choice, shuffle the opponent's hand into their deck with a points-dependent draw (Polteageist), move a random Energy between Pokemon (Team Rocket's Raticate ex).

## Update: primitives behind the triggered abilities (2026-10-21)

Checked each card text against the engine before building anything. Of the six named gaps, three needed new engine work and three already worked:

| Card text | Result |
|---|---|
| Put a random card from your deck that evolves from this Pokemon onto it (Porygon2, Caterpie); choose 1 of your [G] Pokemon, put a random [G] Pokemon from your deck that evolves from it onto it (Quick-Grow Extract, Wallace) | **New: `EvolveFromDeck`** |
| Put a Supporter card from your discard pile into your hand (Delcatty); put 2 random Pokemon Tool cards from your discard pile into your hand (Galarian Perrserker) | **New: `source: "discard"` on `Search` / `SearchRandom`** |
| Move a random Energy from your opponent's Active Pokemon to this Pokemon (Team Rocket's Raticate ex) | **New: `energyType: "random"` on `MoveEnergy`** (`EnergyDiscard` already had it) |
| Discard a random Energy from your opponent's Active Pokemon (Crawdaunt) | Already worked (`EnergyDiscard`, `random`) |
| Have your opponent reveal their hand (Misdreavus); reveal it, choose a Supporter and discard it (Absol) | Already worked (`RevealHand`, then `Discard` of a chosen card in the opponent's hand) |
| Shuffle their hand into their deck, then draw 1 per point they still need (Polteageist) | Already worked (`ShuffleHandIntoDeck`, then `Draw` with `per` on the opponent's `pointsNeeded`) |

All eight are written as cards in `examples/trigger-primitives.json` and played through the real engine in `TriggerPrimitiveTests`.

## Update: random picks, copied effects and coin tricks (2026-10-22)

Correction to the earlier gap list: random targeting with repeats (`selectionMode: "random"`, `withReplacement`, `exactly.per`) and copying an opposing attack (`CopyAttack`) already existed; Wugtrio ex, Mega Ampharos ex and Zapdos's any-owner pick needed nothing new. Gholdengo ex's hits count only its [M] Energy, which needed a `filter` on `exactly.per` (built since). What was built:

| Family | Cards | Written as |
|---|---|---|
| Random attack denied / random Special Condition | Quagsire, Alolan Muk ex, Dustox; "can't use <attack>" texts | `Denial` `pick`/`attackId`; `ApplyStatus` `pick` |
| Random cards shuffled in | Prank Spinner, Krookodile | `ShuffleIntoDeck` |
| Energy types | Smeargle, Porygon-Z | `ChangeEnergyType`, `ChangeNextEnergy` |
| Copying | Mew (opposing hand and deck), Penny, Smeargle's Ability | `CopyAttack opponentHandAndDeck`, `CopySupporter` |
| Coins | Will, Victini, Gholdengo | `ForceNextCoin`, passive `CoinReroll` |

Rules decisions to confirm: Mew's random attack still needs its Energy cost (`requireCost: false` waives it) and does nothing when it can't be paid; Penny and Smeargle copy through a Supporter that must be the last effect of its list; a re-flip is offered only at the top level of an effect list. Not covered: Lucky Ice Pop (a coin decides where the card goes).

## Update: survey re-run after the trigger, interception, random, copy and coin work (2026-10-22)

Same dataset and method as above (3,233 prints, 876 unique texts; 709 not in `data/cards`). "Not in the repo" still does not mean "unsupported": no real card was encoded in this pass. Each gap below was found by (a) a keyword pass over all 709 unshipped texts, including a read of the 434 distinct patterns that no earlier bucket caught, and (b) checking the engine for the primitive, or loading a probe card to see whether the loader accepts it. Counts are cards whose text matches, so a few are false positives.

**Closed since the first survey (no longer gaps):** when-played/evolved/benched triggers (19 cards), Checkup and start/end-of-turn triggers (15), Knocked Out / first-damaged / would-be-Knocked-Out triggers (28), random targeting with repeats, random denied attack, random Special Condition, random cards shuffled in, Energy type changes, copying an attack or Supporter (Penny, Smeargle, Mew), Will, Victini, Gholdengo. Confirmed to load today: discard the top card of a deck, delayed damage at the end of the opponent's next turn (Mismagius), random Energy discard across the whole board, random card onto the Bench.

**Gaps that remain, largest first:**

| Gap | Cards | What is missing |
|---|---|---|
| ~~Attack costs changed by a passive or a condition~~ | about 21 | **Closed (2026-10-23)**, see the update below |
| History the engine does not keep ("Knocked Out N times this game", "first time this Pokémon used an attack after coming into play", "used Sweets Relay last turn", "damaged during the opponent's last turn", "points the opponent got last turn") | about 20 (Kingambit, Iron Bundle ex, Flutter Mane ex, Alcremie, Appletun, Bouffalant, Wobbuffet, Hisuian Basculegion ...) | per-Pokémon and per-player counters plus checks. `knockedOutLastTurn` and `movedToActiveThisTurn` already exist; the rest do not |
| Stadiums with their own effects ("at the end of each player's turn, that player ...", "once during each player's turn, that player may ...") | 8 (Arcade, Area Zero, Fragrant Forest, Hiking Trail, Kid's Room, Mesagoza, Rainbow Cave, Soothing Shore) | a Stadium can only feed the damage, retreat and HP channels; it cannot hold a Reaction or a usable ability. Needs a per-player "once each turn" use |
| Weakness and effect bypass ("damage isn't affected by Weakness / by effects on the Defending Pokémon", "has no Weakness", Weakness x1.5) | about 10 (Hitmonchan ex, Ledian, Morgrem, Mega Medicham ex, Steelix, Mega Steelix ex, Bounded Field ...) | no channel for Weakness changes or for ignoring defender effects |
| Status immunity ("can't be Asleep", "can't be affected by any Special Conditions") | 5 (Arceus ex, Comfey, Hoothoot, Steel Apron, Teal Mask Ogerpon ex) | closed by the `specialCondition` denial (C1 Phase 2 G2) |
| A player picks a mode ("Choose 1: ① ... ② ...", "choose either Poisoned or Confused") | 2 (Eevee Bag, Dustox's second text) | no mode-choice primitive |
| Computed damage amount (halve the remaining HP, set it to 10) | 2 (Bidoof, Xatu) | `Damage` requires a literal `amount`; arithmetic is accepted by Heal and Draw only. Confirmed. **Closed since**: `SetRemainingHp` |
| Hand-size arithmetic ("draw until you have as many cards as your opponent", "draw a card for each card in their hand") | 3 (Aipom, Copycat, Iono) | `handSize` is a condition check but not a count usable in an expression. Confirmed |
| Stacking boost until the Pokémon leaves the Active Spot | 2 (Miltank, Mega Mawile ex) | `DamageModifier` refuses `untilLeavesActive` (Denial accepts it). Confirmed. **Closed since** for a modifier on one Pokémon |
| Evolution rule overrides (Rare Candy skips a stage, Eevee ex evolves into any Eevee evolution, Eevee evolves the turn it is played) | 3 | no override of the evolution timing and line rules; `EvolveInPlace` only skips them for effects |
| Poison damage changes (Toxicroak 40, Nihilego +) / healing denied (Claydol) | 4 | the Checkup damage is fixed; no "can't be healed" denial kind |
| A used-twice attack (Mega Kangaskhan ex); instant Knock Out (Raging Bolt); discard the Active Pokémon (Guzzlord, Scream Tail) | 4 | no primitive; the last two might be a Discard of a Pokémon, not tried. The used-twice attack is **closed since**: `RepeatAttack` |
| Small items | about 8 | Tools per Pokémon above one (Revavroom, Slowking); a Pokémon's extra type (Urshifu x2); an Ability that needs another Unown's Ability; `RemoveStatus` with `pick: "random"` (Blissey; the field is accepted and ignored, so it needs a check); put the opponent's Basic Pokémon from their hand onto their Bench (Team Rocket's Boss); random Energy type from the Zone (Sableye, unverified) |
| Still open from the first survey | 3 + 2 + 1 | a choice inside a coin-flip branch or a Reaction (Rillaboom, Chinchou, Absol: the loader refuses them); a choice remembered across turns (Armaldo, Meowscarada ex); "for each Pokémon you put in your hand, choose one to shuffle back" (May) |

**Reading the table.** The two biggest groups (attack-cost passives and history counters) are about 40 cards between them and each is one engine feature, not 20 cards' worth of new ideas. After those, Stadium effects (8) and the Weakness/immunity pair (about 15) are the next two features with a real card count. Everything else is two to four cards per feature. Most of the remaining unshipped texts that I read are plain damage, heal, Energy, status, draw and search effects that need no new feature and are only waiting to be encoded; I did not count them.

**Recommended next order:** passive attack-cost modifier; the history counters; Stadium reactions; Weakness and status-immunity channels; then the small items.

## Update: damage interception and Knockout triggers (2026-10-22)

Built the remaining real trigger gaps, using the exact card texts from the dataset. Four Reaction events that fire before the outcome is settled (`damageIncoming`, `wouldBeKnockedOut`, `knockedOut`, `knockedOutOpponent`), three edit effects (`ReduceDamage`, `SurviveKnockout`, `KnockoutPoints`), a per-Pokémon "first hit" count and the `notYetDamagedByAttack` / `eventSourceZone` checks:

| Card | Text | How it is written |
|---|---|---|
| Bastiodon, Hisuian Goodra | flip a coin; if heads, takes −100 / −80 damage | `damageIncoming`, `FlipCoins`, `ReduceDamage` |
| Togekiss | flip a coin; if heads, prevent that damage | same, `amount: "all"` |
| Mimikyu ex | first damaged by an attack after coming into play: prevent | `damageIncoming` + `notYetDamagedByAttack` |
| Conkeldurr, Ursaluna | would be Knocked Out: flip a coin, heads: not Knocked Out, 10 HP | `wouldBeKnockedOut`, `SurviveKnockout` |
| Hala | the named Pokémon survive at 10 HP during the opponent's next turn | timed `wouldBeKnockedOut` on all matching Pokémon |
| Dusknoir, Glimmora | when Knocked Out, flip a coin; heads: no points | `knockedOut`, `KnockoutPoints: "all"` |
| Garchomp, Zoroark | Knocked Out an opponent's Pokémon: immune to damage and effects next turn | `knockedOutOpponent`, timed `DamagePrevention` + `EffectPrevention` |
| Lucky Mittens | holder Knocked an opponent's Pokémon Out: draw a card | Tool, `knockedOutOpponent`, `Draw` |
| Iris | your Haxorus Knocks the Active Pokémon Out this turn: one more point | timed `knockedOutOpponent` + `eventSourceZone`, `KnockoutPoints: 1` |

## Update: attack-cost and retreat-cost modifiers (2026-10-23)

Correction first: the survey said timed attack-cost changes (Barry) already worked. They did not: `CostModifier` with `costType: "attack"` loaded and silently did nothing. It now works, and the loader refuses the shapes that would still do nothing.

Built: attack cost changes per Energy type (passive, timed on a Pokémon, timed on a team), alternative costs on an attack (Boltund, Veluza), `binding: "opponent"` for passives (Goomy), `appliesWhen` on passives so an effect can pick the Pokémon it applies to (Iron Valiant, Shaymin, Lucario-style damage boosts, Bombirdier), and player-count conditions (`handSize`, `deckSize`, `discardSize`, `benchSize`, `points`, `pointsNeeded`), which were missing even though the earlier survey assumed hand-size conditions worked. Cards covered by the text patterns: Abomasnow, Cherubi, Goomy, Stoutland, Aromatisse, Flapple, Porygon-Z, Wynaut, Oranguru, Wo-Chien, Team Rocket's Tinkaton, Iron Valiant, Barry, Boltund, Veluza, and the retreat-cost texts (Shaymin, Bombirdier, Beldum, Latios, Tatsugiri, Jumpluff, Ariados, Goo-zooka, the Balloons, Leaf, X Speed). Newly expressible with the same passive filter (not yet encoded): Lucario, Aegislash, Politoed, Falinks, Lilligant, Unown and other "your X Pokémon" boosts. Conditions on player counts also unlock Buzzwole, Pheromosa, Chimecho, Grumpig and Ludicolo.

Not covered: "Arceus in play" style conditions were not retried here, and an attack-cost change that names two types needs two effects.

## Update: history counters (2026-10-23)

Closed: the "remember what happened earlier" gap (about 20 cards). Built: Knock Outs suffered, points gained last turn, attack-use counts and "used last turn", a type filter on `knockedOutLastTurn`, `damagedByAttackLastTurn`, `evolvedThisTurn` (optionally by pre-evolution name) and `firstAttackSincePlayed`. Cards covered: Kingambit, Hisuian Basculegion, Alcremie, the Sweets Relay users, Zarude, Wobbuffet, Politoed, Iron Bundle ex and, by the same checks, Flutter Mane ex ("didn't move from the Bench" would be `movedToActiveThisTurn` negated, not yet verified against the card).

Still open: Mega Kangaskhan's repeat attack is a separate gap. Remaining gaps after this: Stadium effects, Weakness / status-immunity channels, poison damage and "can't be healed", repeat attack / instant Knock Out, evolution rule overrides, computed Damage amounts, mode choice and the small items; plus the three older ones (a choice inside a coin-flip branch, a choice remembered across turns, May).

## Update: Stadium effects (2026-10-23)

Closed: the eight Stadiums with effects of their own. A Stadium trainer now takes `endOfTurn` (runs for the player whose turn ended: Hiking Trail, Soothing Shore) and `ability` (once per player per turn: Arcade, Area Zero, Fragrant Forest, Mesagoza, Rainbow Cave, Kid's Room), plus one new primitive, `RerollNextEnergy`. The eight cards are real files under `data/cards/b` (desugared copies regenerated). Compositions that were already possible are used for the rest (hand-size arithmetic in `Draw`, `SearchRandom`, `ShuffleIntoDeck`, coin flips).

Not done: Stadium Reactions on Pokémon events (none of the eight needs one), and Kid's Room's "random Tool from the deck" can return the very card chosen if it is a Tool. Remaining gaps: Weakness / status-immunity channels, poison damage and "can't be healed", repeat attack / instant Knock Out, evolution rule overrides, computed Damage amounts, mode choice and the small items; plus the three older ones.


## Update: survey re-run and plan (2026-10-26)

Same dataset (3,233 prints, 871 unique effect texts by the script's normalisation; the earlier counts, 876 and 709, used slightly different whitespace handling). The method is now a script, `tools/survey/survey.py` (`python3 tools/survey/survey.py [--dataset cards.json] [--list GAP]`), so the next re-run is one command. Its gap table is a list of patterns at the top of the file: edit it when a gap closes.

**Probes.** Each earlier "gap" that had a natural encoding was loaded through the real loader (`SurveyProbeTests`, one test per probe, expectation written down: closing a gap flips a test). Results:

| Real text | Verdict | What the loader says |
|---|---|---|
| Phanpy Flail (damage equal to the damage on this Pokémon) | **closed** | loads: `VariableDamage` with `per: damage` |
| Slowking ex Hand Kinesis (20 per card in your hand) | **closed** | loads: `per` over the player measure `handSize` |
| Aipom Imitate (draw until you have as many cards as your opponent) | **closed** | loads: `Draw` with a `difference` of two hand sizes |
| Lucky Egg (draw until you have 5 cards) | **closed** | loads: `knockedOut` Reaction with the same arithmetic |
| Leaf Cape (+30 HP on a [G] Pokémon) | **closed** | loads: `HpModifier` with a type condition |
| Clear Veil (prevent attack effects on the holder) | **closed** | loads: `EffectPrevention`, `permanent` |
| Chimecho Extrasensory (same number of cards in hand as your opponent) | open | a player condition's `value` cannot be another player's measure (`handSize` needs a numeric `value` or a Pokémon measure) |
| Dedenne ex / Emolga (damage per Tool attached to all your Pokémon) | open | `unknown count 'toolsAttached'` |
| Bidoof Super Fang (halve the remaining HP) | **closed** | `SetRemainingHp` with the measure `halfRemainingHp`; `Damage` still needs a literal amount |
| Hoothoot Insomnia (can't be Asleep) | **closed** | loads: `Denial` `specialCondition` (`statuses` narrows it; none = every Special Condition) |
| Chinchou Luring Glow, Rillaboom (flip, then switch in a chosen Benched Pokémon) | open | a choice inside a `FlipCoins` branch cannot pause |

So the old "hand-size arithmetic" gap is mostly closed; what is left of it is comparing two players' hand sizes in a condition (one card).

**Coverage (new).** `data/cards` holds 354 cards: 336 of the dataset's 1,384 unique card names (24%). 1,115 of the 3,233 prints share a name with a card in the repo (34%). A1 is complete (225 of 226); every later set is thin (A1a 42 of 68, A2 56 of 155, A4b 159 of 353, B2a 3 of 93). One repo card is not in the dataset by id (`a2-169` Rhyperior, an alternate print the dataset leaves out). The review sweep that followed this survey found Blue and Leaf filed one number too high (now `a1a-067` and `a1a-068`) and corrected 25 released cards in all (`docs/reviewing-cards.md`).

**The finding that changes the plan.** The unshipped texts are 697, but only about 38 cards sit behind a confirmed engine gap. The rest, about 640 texts, are keyword-classified as "not written yet" and are mostly a writing job:

| Gap (confirmed by a probe or by reading the code) | Texts | Cards |
|---|---|---|
| Weakness / effect bypass ("isn't affected by Weakness", "has no Weakness", Weakness x1.5) | 7 | 10 (Hitmonchan ex, Ledian, Morgrem, Steelix, Mega Steelix ex, Mega Medicham ex, Bounded Field) |
| Special Condition immunity (closed, C1 Phase 2 G2: `specialCondition` denial) | 5 | 5 (Arceus ex, Comfey, Hoothoot, Steel Apron, Teal Mask Ogerpon ex) |
| A player picks a mode | 3 | 3 (Eevee Bag, Dustox, Unown) |
| Poison damage changed / healing denied | 3 | 3 (Toxicroak, Toxapex, Claydol) |
| Evolution rule overrides | 3 | 3 (Rare Candy, Eevee ex, Eevee) |
| Count of Tools attached | 3 | 3 (Emolga, Dedenne ex, Elesa) |
| Computed `Damage` amount | 2 | 2 (Bidoof, Xatu) |
| Instant Knock Out / discard this Pokémon | 2 | 2 (Bewear, Klefki) |
| Stacking boost until the Pokémon leaves the Active Spot | 2 | 2 (Miltank, Mega Mawile ex) |
| A choice inside a coin-flip branch | 2 | 2 (Rillaboom, Chinchou) |
| Compare two players' hand sizes | 1 | 1 (Chimecho) |
| More than one Tool on a Pokémon | 1 | 1 (Revavroom) |
| Not classified | 4 | 4 (Octillery, Will, Regigigas, Wailord ex: each probably writable, not tried) |

**What this does not tell us.** "Not written yet" is a keyword guess, not a probe: in every earlier pass, encoding real cards turned up a few new gaps that no keyword predicted. The honest size of the unknown is not measurable from the dataset alone.

### Plan

1. **Make bulk encoding safe first** (this round): a JSON Schema for card files, and a review sheet plus promote tool that checks each encoded card against the dataset (name, HP, type, costs, damage, weakness, retreat, text) before it leaves `review-needed/`. Writing 600 cards by hand without that is how typos ship.
2. **Measure the unknown with a sample.** Encode a stratified sample of about 40 "not written yet" texts (each family, each set generation) into `review-needed/`, with the sheet. The share that hits a new gap is the real hit rate; scale the rest of the work from it.
3. **Close the open gaps by cards unlocked**, one feature each: Weakness / effect bypass (10 cards), Special Condition immunity (5), the Tool count measure (3), mode choice (3), poison damage and heal denial (3), evolution overrides (3), computed Damage (2), instant Knock Out (2), stacking until leaving the Active Spot (2), a choice inside a coin-flip branch (2), then the single-card items. Each closes with its probe flipping from "refused" to "loads" and a test for the card itself.
4. **Encode by set,** oldest first (A1a, A2, A2a, A2b, A3 ... ), into `review-needed/`, promoting after review. Re-run the survey after each set; the coverage table is the progress bar.
5. **Keep the survey honest:** the probe tests fail when a gap closes or reopens, and the script's pattern table is edited in the same change.

## Update: Dual Fusion (C1) probes (2026-10-30)

The dataset now holds the 131 main C1 cards (`c1`) and the 13 `pc` promos. `C1ProbeTests` loads the most natural encoding of 39 C1 texts through the real loader (same method as `SurveyProbeTests`; the expectation is written down, so closing a gap flips a test). Result: **dual type already loads** (`Types` is a list; weakness and the `type` check read every entry); 24 shapes load as written; the rest are gaps, all added to `tools/survey/survey.py`:

| Gap | Cards | What the loader said (now: closed in Phase 2, see the plan doc) |
|---|---|---|
| Rental cards (a card brought in from outside the game, rental-tagged, goes to the discard pile, needs hand space) | Ribombee | no effect creates a card |
| Hand limit (a draw at the maximum draws nothing; a multi-card draw stops at it) | none yet; needed by rental cards | no ruleset field, no `Draw` rule |
| Stadium-in-play condition | Mega Mewtwo X ex | unknown condition check `stadiumInPlay` |
| Distinct Pokemon types in play | Rising Star | unknown condition check `distinctTypes` |
| Special Condition immunity | Zangoose | unknown denial kind `specialCondition` (already open) |
| Status recovery coins set by the effect | Jigglypuff | no such field on `ApplyStatus` |
| Extra coins for a named attack | Raboot | no such passive |
| Count of named cards in hand | Vespiquen | `per` has no card-by-name count |
| Search filter by a list of names, or by "evolves from" | Poke Mart Guy, Eevee | `filter.name` takes one string; `evolvesFrom` is not a key (so Eevee's Signs of Evolution cannot be written) |
| Look at the top N, take any 1, shuffle the rest back | Serena's Choice | `LookAtDeck` needs a `filter` to take a card and knows only `remainder: bottom` |
| Typed Energy count ("for each [P] Energy attached to this Pokemon") | Espeon, Mega Mewtwo Y ex (`pc`) | `per.filter` only applies to `benchSize` |
| Move ALL Energy, split by the player | Lunala | `playerChoice` needs a numeric `pool`; `"all"` is refused |

**Status (2026-10-31): all twelve are closed** by Phase 2 (G1 rental cards, G2 Special Condition immunity, G3/G4 `stadiumInPlay` and `distinctTypes`, G5 `recoveryCoins`, G6 `CoinModifier`, G7 `handCount:<name>`, G8 the ruleset `hand` block, G9 list filters and `evolvesFrom`, G10 `LookAtDeck` `take`, G11 typed Energy count, G12 `MoveEnergy` `distribution: "playerChoice"`). `C1ProbeTests` now expects every probe it lists to load except the ones that document a shape that is still wrong on purpose.

## Update: Dual Fusion (C1) encoded, and the pre-constructed decks (2026-11-01)

All 131 main C1 cards are encoded in `data/cards/review-needed/` (checked against the dataset), plus 14 cards from other sets that the six C1 pre-constructed decks use: A2 Combee, A4 Tyranitar and A2 Giant Cape (earlier), and Lisia (B1), Ditto (B1a), Quick-Grow Extract (B1a), Wynaut (B4), Lillie (A3), Wally (B4), Suicune ex (A4a), Rare Candy (A3), May (B1), Flutter Mane (B3b) and Arena of Antiquity (B3). Nothing is promoted yet: promotion is a human review, starting with the bootstrap in `data/cards/c1_dual_fusion/README.md`.

Features added after the twelve gaps above, each with tests: `EvolveFromHand` (Rare Candy), the `hpAtMost` search filter and Mon check (Lisia), `CopyAttack` from `ownBench` (Ditto), a card count taken from an earlier result (`cardinality: {"ref": id}`, May), the `playedThisTurn` and `evolutionInHand` checks, and target queries that can read the live game. `AttachEnergy` with `amount` above 1 now attaches one at a time (Pupitar, Rika). `RevealHand` runs before damage (Honey Rush shows its Sweet Honey first).

The six pre-constructed decks are staged in `data/decks/review-needed/` (see its README for the swap that replaces the five older decks once the cards are promoted). The search player and its sampler are checked on them in `C1SearchTests`.
