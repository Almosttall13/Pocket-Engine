# Review-Needed card coverage plan

Baseline is the [card pool in PR #9](https://github.com/Almosttall13/Pocket-Engine/pull/9) at `53c46d7`. The review sheet shows **106 prints and 107 missing behavior entries**. Heatran has two missing entries. Nine prints also account for **16 mechanical discrepancies**. Set counts are A1a 5, A2 16, A2a 4, A3 8, A4 4, B1 1, B1a 2, B3 3, and C1 63. The inventory covers this queue, including its 17 Trainers.

All six batches have been promoted. `ReviewCards check` passes and the queue is empty. The behavior tests also caught three rules issues. Metal Scrum now applies once per recipient, Spacial Rend only discards the opponent's Stadium, and Max Repel, Blue's Provocation, and Rising Star enforce their play conditions before leaving the hand.

## Additional wave and promo review — 2026-11-21

The additional 71 prints were reviewed and promoted: 59 Trainers from waves 1–4c and 12 P-C promos. All were compared with the pinned reference, their encoded effects were reviewed clause by clause, and exact-print gameplay evidence was added to `CardBehaviorTests` and the Round 4 inventory. No mechanical-check waiver or untested promotion was needed. The ledger records Codex as reviewer; the queue is empty. P-C-011 Alcremie was not in this queue; its missing evolution line remains outside the released pool.

Three corrections were required before promotion:

- The seven Fossils now have the printed Colorless type in play. Each is played and its discard ability is used without awarding Knock Out points. [Armor Fossil text](https://pocket.limitlesstcg.com/cards/A2/145); [official discard ruling](https://support.pokemon.com/hc/en-us/articles/38906248102292-Pok%C3%A9mon-TCG-Pocket-Battle-Rules-FAQ).
- Clemont's Backpack now boosts damage to opposing Benched Pokémon as well as the Active Pokémon. Spread-attack tests cover both named attackers and an ineligible attacker. [Exact print](https://pocket.limitlesstcg.com/cards/B1a/66).
- Genome Converter Y now asks for one Benched Psychic donor and moves only that Pokémon's Psychic Energy. Its canonical source selection covers two eligible donors, an invalid answer, save/resume, and the pause contract; unsupported combinations needing another decision are rejected at load. [Exact print](https://pocket.limitlesstcg.com/cards/P-C/9).

The P-C reprints also have gameplay tests using their own keys, alongside comparisons with the C1 originals. The review additionally checked [Metal Core Barrier](https://pocket.limitlesstcg.com/cards/B2/148), [Iris](https://pocket.limitlesstcg.com/cards/B2b/67), [Hala](https://pocket.limitlesstcg.com/cards/B1/222), [Fisher](https://pocket.limitlesstcg.com/cards/A4/159), [Wallace](https://pocket.limitlesstcg.com/cards/B3b/68), [Deceptive Needle](https://pocket.limitlesstcg.com/cards/B4/148), and [Clear Veil](https://pocket.limitlesstcg.com/cards/B4/149) against their exact printed entries. Mega Mewtwo Y ex's displayed 60× is computed per heads, rather than added as base damage; its Psychic-only coin count and three-point Knock Out value are tested. [Promo details](https://pocketdb.net/en/cards/90/PK_90_022970_00).

Validation: Release build with zero warnings or errors; all 2,431 tests pass with `POCKET_SMOKE_GAMES=1000`; mutation scanner self-test passes; `ReviewCards check` passes; all 730 generated card files match a fresh regeneration, with no stale review-folder copies.

## Remaining mechanics and reprints — 2026-11-24

All 22 remaining prints were reviewed and promoted with `ReviewCards promote --by Codex`, with no check waivers or untested exceptions. Their metadata and printed text agree with the pinned reference. Clause-by-clause review found no card encoding corrections necessary. `data/review-ledger.json` records the review, and both source and generated review queues are empty.

The English card entries used for the comparison are below. B4B-365 is listed among Electric Generator's versions on the B2a-086 and B4b-199 entries; its individual page was unavailable during this review. Its pinned reference agrees, and its own print runs the complete Electric Generator gameplay tests.

| Reviewed prints | Printed entries | Gameplay evidence |
| --- | --- | --- |
| A3-148 Acerola | [Acerola](https://pocket.limitlesstcg.com/cards/A3/148) | `TrainerTierDTests`: chosen damaged Palossand/Mimikyu only, up to 40 moved, no Weakness, Knock Out points, invalid choices and save/resume. |
| A4-161 Hiker; A4a-071 Morty | [Hiker](https://pocket.limitlesstcg.com/cards/A4/161), [Morty](https://pocket.limitlesstcg.com/cards/A4a/71) | `TrainerTierDTests`: count the controller's matching type, reorder the correct deck, preserve private information, reject invalid orders and the wrong chooser, resume saved choices. |
| B1-025 Grookey; B1-026 Thwackey; B1-027 Rillaboom | [Grookey](https://pocket.limitlesstcg.com/cards/B1/25), [Thwackey](https://pocket.limitlesstcg.com/cards/B1/26), [Rillaboom](https://pocket.limitlesstcg.com/cards/B1/27) | Exact-print plain attack rows use printed Energy costs and assert 20/50/120 damage. `CoinThenChoiceCardTests` covers Rillaboom's heads-only switch, once per turn even on tails, empty Bench, and save/resume. |
| B1-124 Hitmonchan ex; B1-150 Absol | [Hitmonchan ex](https://pocket.limitlesstcg.com/cards/B1/124), [Absol](https://pocket.limitlesstcg.com/cards/B1/150) | `WeaknessCardTests` checks Quick Straight; `Round5PromotedCardTests` checks actual two-point Knock Out. `CoinThenChoiceCardTests` checks Absol's damage, public reveal, controller's Supporter-only discard choice, tails, empty eligible pool, invalid answers and save/resume. |
| B1a-051 Steelix; B1a-052 Mega Steelix ex | [Steelix](https://pocket.limitlesstcg.com/cards/B1a/51), [Mega Steelix ex](https://pocket.limitlesstcg.com/cards/B1a/52) | `WeaknessCardTests`: 100/120 attack damage, no Weakness, Mega's -20 reduction, and expiry through normal turn actions. `Round5PromotedCardTests` checks Mega's actual three-point Knock Out. |
| B2-001 Ledyba; B2-002 Ledian; B4-032 Staryu; B4-033 Starmie | [Ledyba](https://pocket.limitlesstcg.com/cards/B2/1), [Ledian](https://pocket.limitlesstcg.com/cards/B2/2), [Staryu](https://pocket.limitlesstcg.com/cards/B4/32), [Starmie](https://pocket.limitlesstcg.com/cards/B4/33) | Exact-print Ledyba row pays Colorless with Water for 10 damage. `WeaknessCardTests` verifies Swift ignores Weakness and defending effects; controller's outgoing bonuses still apply. |
| B2a-086, B4B-199, B4B-365 Electric Generator | [B2a-086](https://pocket.limitlesstcg.com/cards/B2a/86), [B4b-199 and listed reprint B4b-365](https://pocket.limitlesstcg.com/cards/B4b/199) | Every print runs `TrainerGeneratorTests`: heads/tails, eligible Benched Lightning recipients, invalid recipient and chooser, no eligible Bench, discard timing, Energy source and saved choice. |
| B3-151 Cheren | [Cheren](https://pocket.limitlesstcg.com/cards/B3/151) | `TrainerTierDTests`: Watchog and Stoutland, ex/non-ex attackers, Active and Bench damage, ineligible defenders, and next-turn expiry. |
| B3-155, B4B-230, B4B-396 Bounded Field | [B3-155](https://pocket.limitlesstcg.com/cards/B3/155), [B4b-230](https://pocket.limitlesstcg.com/cards/B4b/230), [B4b-396](https://pocket.limitlesstcg.com/cards/B4b/396) | Every print runs `WeaknessCardTests`, played from hand: both players, ordinary and Mega attackers, matching and absent Weakness, bonuses before multiplication and reductions after it. |
| P-A-095 Chinchou | [Chinchou](https://pocket.limitlesstcg.com/cards/P-A/95) | `CoinThenChoiceCardTests`: heads-only controller-chosen switch, one/many/no opposing Benched Pokémon, tails, invalid choices and save/resume. |

The 23 attack, ability and Trainer elements are registered in `CardBehaviorTests`; `Round5PromotedCardTests` inventories all 22 exact prints. Before promotion, all 409 focused behavior and dedicated tests passed. Generated copies were regenerated, and the 22 matching obsolete review-folder copies removed.

The full gate exposed a generated-data defect: `CardSetDesugarer` converted Morty's `ArrangeDeckTop.target: allOpponent` into a Pokémon query, which the primitive correctly refuses because that field names a deck's owner. The converter now preserves that player keyword. The canonical-target audit checks this explicit exception, and all 24 Tier D cases now run on both authored and generated card data, including Morty's hidden-information and save/resume cases. All 57 focused generated-data, Tier D, denial-equivalence and Round 5 inventory tests passed after the fix.

The 150-game hidden-information sweep also exercised Absol's public hand reveal. The harness now recognizes that intended disclosure only for B1-150's `ominous-claw`, with the opposing hand's `CardsRevealed` event present in both twins; other public-reveal events receive no blanket allowance. During a pending hand choice, only offered cards explicitly named by a public reveal are kept fixed. Negative checks cover the wrong print, attack, hand owner and absent event.

Final validation: the full run passed 2,623 other tests, including the 1,000-game invariant sweep. After the harness correction, both hidden-information tests passed over 15,874 decisions in 150 games at stride 1 (37 intended differences, none unexplained). Together these passing runs cover all 2,625 registered tests. Release build: zero warnings/errors. All 16 localization tests, `ReviewCards check`, the mutation scanner self-test, and the byte comparison of all 868 generated card files pass. All 22 promoted source files retain their original content; only Morty's generated target needed correction.

## Last six Trainer names and Thieving Machine — 2026-12-08

The final 15 prints in the queue were reviewed and promoted with `ReviewCards promote --by Claude`, with no check waivers or untested exceptions. Their printed text matches the pinned reference and the English card entries below. A clause-by-clause review found no encoding corrections were needed. Both the source and generated review queues are now empty.

| Reviewed prints | Printed entries | Gameplay evidence |
| --- | --- | --- |
| A2a-072, A4b-330, A4b-331 Irida | [Irida](https://pocket.limitlesstcg.com/cards/A2a/72) (lists both A4b reprints) | `Round6PromotedCardTests`, per print: played from hand, heals 40 from Active and Benched Pokémon with any [W] Energy, never below 0, not Pokémon without [W] or the opponent's. |
| A4-158, A4b-336, A4b-337 Silver | [Silver](https://pocket.limitlesstcg.com/cards/A4/158) (lists both A4b reprints) | Per print: public reveal of the whole hand, the Silver player chooses, only Supporters offered, wrong card and wrong chooser refused, save/resume, still playable with no Supporter. `NonInterferenceTests` already allows the reveal for all three keys. |
| B4-152, B4b-221, B4b-387 Skyla | [Skyla](https://pocket.limitlesstcg.com/cards/B4/152) (lists both B4b reprints) | Per print: Stage 1 Active switches with the chosen Benched Pokémon, chooser and invalid answers, save/resume; not playable with a Basic Active or empty Bench, and stays in hand. |
| B2-147, B4b-209, B4b-375 Protective Poncho | [Protective Poncho](https://pocket.limitlesstcg.com/cards/B2/147) (lists both B4b reprints) | Per print, played from hand: prevents the opponent's attack and Ability damage on the Bench, prevents nothing in the Active Spot. `SixNamesCardTests` covers the holder's own Ability damage still landing. |
| A4-154 Dark Pendant | [Dark Pendant](https://pocket.limitlesstcg.com/cards/A4/154) | Played from hand: one random opposing hand card is shown to both players and shuffled in; no effect on a Benched or non-[D] holder, from Ability damage, or with an empty hand. |
| B4a-069 Team Rocket's Researcher | [Team Rocket's Researcher](https://pocket.limitlesstcg.com/cards/B4a/69) | `SixNamesCardTests` (until-tails count, tails first, fewer matches than heads) plus a Round 6 case where a Team Rocket Item and a plain Pokémon in the deck are never taken. |
| B4a-067 Team Rocket's Thieving Machine | [Thieving Machine](https://pocket.limitlesstcg.com/cards/B4a/67) | `ThievingMachineTests` plays B4A-067: owner transfer, excluded cards, unplayable with no Item, save/load and invariants. |

One ruling is not confirmed by an official source. When Dark Pendant's [D] holder is Knocked Out by the attack, the engine still triggers it, because the `damaged` reaction fires before the Knock Out, the same way it does for Rocky Helmet. A test pins this reading. Change it if an official ruling says otherwise.

The full-art versions listed on those pages (A2a-087, A4-198, B2-234, B4-192, B4a-085) are not in the card pool and were not part of this queue.

## Workflow for each batch

1. Run `dotnet run -c Release --project tools/ReviewCards -- sheet <ids>`. Compare the exact set and collector number with the English card image in Pokémon TCG Pocket. Check the [official Pocket battle rules FAQ](https://support.pokemon.com/hc/en-us/articles/38906248102292-Pok%C3%A9mon-TCG-Pocket-Battle-Rules-FAQ) for timing or rules interactions. Use the image and applicable rulings to determine whether to edit the card JSON, correct the pinned reference, or record a narrowly sourced exception. Keep a source and decision for each of the nine discrepancies.
2. Add one `Row("ID", "element", ...)` or `Elsewhere("ID", "element", ...)` per required element in [CardBehaviorTests](../src/PocketEngine.Tests/CardBehaviorTests.cs). Link an existing test only if it plays the exact print and checks the printed behavior. If a test only loads the card, sets up its effect directly, or covers half the condition, extend it or add a new row. Use explicit targets and Energy for assertions about legality or choices so the fixture can catch a wrong cost or chooser. Include plain attack rows where the promoted-card inventory requires them.
3. Run the new behavior and linked dedicated tests before promotion. Use `dotnet run -c Release --project src/PocketEngine.Tests -- --filter "card behavior"` and add repeatable `--filter` arguments for the linked test names. `TestData.All` includes the review queue, so add the print to the existing promoted-card test inventory in the batch and exercise it while its data is still in Review-Needed. If a card still fails, keep it queued and record the failing scenario and the smallest fix it needs. Promote the ready IDs with `ReviewCards promote <ids> --by <reviewer>` and regenerate `data/cards-desugared`, including removal of the old generated review-needed copies.
4. Verify `ReviewCards check`, the behavior table, and `tools/ci.sh`. Check the released card set for newly broken name-only lookups and make them print-specific. Where a card introduces or changes a pending choice, cover the chooser, valid and invalid answers, and resuming that interaction through the existing save/replay harness. Exercise the Windows client for decisions whose shape changes. Include any printed behavior corrections, exact test names, and still-blocked IDs in the batch PR.

## 1. Reference corrections (9 prints)

Treat these values as findings from the pinned reference until confirmed against the specific print. Resolve the discrepancies while writing the behavior cases in this table.

All nine now match the pinned reference and the English card entries linked below. The four A2 ex prints award two points when Knocked Out. Lum Berry uses the shorter printed wording and still resolves at the end of the turn before Checkup. The Blood Fang comparison remains under test with a synthetic fixture. [Yanmega ex](https://pocket.limitlesstcg.com/cards/A2/7), [Pachirisu ex](https://pocket.limitlesstcg.com/cards/A2/61), [Weavile ex](https://pocket.limitlesstcg.com/cards/A2/99), [Darkrai ex](https://pocket.limitlesstcg.com/cards/A2/110), [Lum Berry](https://pocket.limitlesstcg.com/cards/A2/149), [Mawile](https://pocket.limitlesstcg.com/cards/A2a/56), [Crunch Lycanroc](https://pocket.limitlesstcg.com/cards/A3/100), [Blood Fang Lycanroc](https://pocket.limitlesstcg.com/cards/A3/101), [Drampa](https://pocket.limitlesstcg.com/cards/A3/124), [Mismagius](https://pocket.limitlesstcg.com/cards/B1a/31).

| Print | Discrepancy | Behavior coverage |
| --- | --- | --- |
| A2-007 Yanmega | Reference has **Yanmega ex**, worth 2 Knock Out points | Air Slash deals 120 and discards one random attached Energy. Confirm the two-point award. Use the print ID in the current Yanmega energy test when renaming. |
| A2-061 Pachirisu | Reference has **Pachirisu ex**, worth 2 Knock Out points | Sparking Gadget deals 40 without a Tool and 80 with one. Confirm the two-point award. |
| A2-099 Weavile | Reference has **Weavile ex**, worth 2 Knock Out points | Scratching Nails deals 30 against an undamaged Active and 70 against a damaged Active. Confirm the two-point award. |
| A2-110 Darkrai | Reference has **Darkrai ex**, worth 2 Knock Out points | Nightmare Aura deals 20 when Darkness Energy is attached to this print from the Energy Zone. Exercise the wrong type, source, or recipient as controls. Confirm the two-point award. |
| A2-149 Lum Berry | Card text adds a pre-Checkup clause absent from the reference | Verify printed wording and timing independently. Play the Tool, cause two compatible conditions, verify the cure and discard before Checkup where the ruling supports it, and verify the Tool stays attached with no condition. |
| A2a-056 Mawile | Iron Beam Breaker costs one Colorless in the reference and one Metal in the card | Exercise a non-Metal Energy payment and 20/50 damage against non-Metal/Metal defenders. |
| A3-100 Lycanroc | Reference has **Crunch** for Fighting, Fighting, Colorless and 80 damage. The file has **Blood Fang** for two Fighting and 50 base damage. | Check both Lycanroc prints in the app. For Crunch, verify cost, 80 damage, and heads-only random discard from the opponent's Active. Move the existing Blood Fang HP comparison test to its verified print or retain it with a synthetic fixture. Correct the misspelled filename when moving the print. |
| A3-124 Drampa | Reference retreat cost is 2. The card says 1. | Assert the paid retreat and Berserk with damaged and undamaged friendly Benches. |
| B1a-031 Mismagius | Stored Power costs two Psychic in the reference and one in the card | Verify the cost and that only Psychic Energy moves to the chosen friendly Benched Pokémon. |

## 2. Energy and retreat (27 prints)

Reuse exact-print tests for Magnezone, Camerupt, Dawn, Elemental Switch, Flame Patch, and Volkner where they assert the right targets and amounts. Extend Jungle Totem to cover two Serperior in play and the Grass Pokémon restriction. Test each Retreat Cost waiver with and without its trigger. For attachment and movement, assert Energy type, source, destination, and conservation where Energy moves. Cover partial supply, mixed types, no eligible Bench target, and Lunala's split across two chosen targets. Exercise the boundary just below each extra-Energy threshold.

| Print | Missing behavior entry |
| --- | --- |
| A1a-006 Serperior | `jungle-totem` |
| A1a-009 Dhelmise | `energy-whip` |
| A2-053 Magnezone | `thunder-blast` |
| A2-056 Electabuzz | `charge` |
| A2-057 Electivire | `exciting-voltage` |
| A2-078 Giratina | `levitate` |
| A2-153 Volkner | `play` |
| A2-154 Dawn | `play` |
| A2a-013 Heatran | `speed-link`, `ragin-mad-strike` |
| A2a-070 Arceus | `power-blast` |
| A3-021 Wimpod | `wimp-out` |
| A4-063 Swanna | `feathery-cyclone` |
| A4-151 Elemental Switch | `play` |
| A4-152 Squirt Bottle | `play` |
| B1-217 Flame Patch | `play` |
| B3-022 Camerupt | `eruption` |
| B3-097 Kubfu | `training` |
| C1-010 Sawsbuck | `leaf-litter-tackle` |
| C1-016 Charmander | `ember` |
| C1-018 Charizard | `flame-aura` |
| C1-031 Blastoise | `aqua-charge` |
| C1-060 Espeon | `brainwave` |
| C1-066 Lunala | `wings-of-the-moone` |
| C1-078 Whiscash | `power-press` |
| C1-101 Giratina ex | `dragon-impact` |
| C1-108 Porygon | `powered-ball` |
| C1-128 Rika | `play` |

## 3. Damage and coin flips (18 prints)

Reuse scripted-coin and damage helpers. Assert base and bonus damage on both sides of each condition, with the condition applied to the correct Pokémon or side. Use coin sequences that distinguish per-head damage, all-heads bonuses, until-tails, and doing nothing on tails. Include one Weakness case for damage calculated by an effect. Extend or link existing condition tests only after confirming each case uses its assigned print.

| Print | Missing behavior entry |
| --- | --- |
| A1a-015 Salandit | `venoshock` |
| A2-098 Sneasel | `double-scratch` |
| A2-111 Skarmory | `metal-arms` |
| A2a-009 Carnivine | `power-link` |
| A3-112 Absol | `unseen-claw` |
| B3-021 Numel | `knock-away` |
| C1-019 Volcanion | `dynamite-steam` |
| C1-025 Fuecoco ex | `feisty-flames` |
| C1-052 Wigglytuff | `do-the-wave` |
| C1-055 Alakazam | `mind-jack` |
| C1-063 Mimikyu | `dress-up` |
| C1-068 Dugtrio | `triple-smash` |
| C1-070 Rhydon | `megahorn` |
| C1-084 Umbreon | `moonlit-raid` |
| C1-091 Mega Skarmory ex | `shredding-claw` |
| C1-095 Solgaleo | `claws-of-the-sunne` |
| C1-104 Pidgeot | `clean-hit` |
| C1-118 Bewear ex | `hyper-lariat` |

## 4. Healing, status, and prevention (20 prints)

Cover the amount healed, correct recipient, and what happens with no damage or no removable status. Use normal turn transitions to verify that sleep recovery, paralysis, prevention, and attack denial start and expire on the right turns. For Dig, check both attack damage and effects. For Melmetal, verify the type filter and that two copies do not stack. For Super Potion, verify that Energy is discarded only when damage was healed. For Full Heal, use concurrent statuses and keep the other Pokémon unchanged.

| Print | Missing behavior entry |
| --- | --- |
| A1a-016 Salazzle | `poison-claws` |
| A4-104 Pupitar | `guard-press` |
| C1-001 Bulbasaur | `leech-seed` |
| C1-002 Ivysaur | `leaf-drain` |
| C1-003 Venusaur | `sunny-heal` |
| C1-004 Exeggcute | `nap` |
| C1-013 Genesect | `signal-beam` |
| C1-027 Armarouge | `boundless-power` |
| C1-029 Squirtle | `bubble` |
| C1-039 Basculin | `rock-head` |
| C1-051 Jigglypuff | `soothing-lullaby` |
| C1-067 Diglett | `dig` |
| C1-081 Gastly | `severe-gas` |
| C1-083 Gengar | `twilight-poison` |
| C1-086 Seviper | `venomous-fang` |
| C1-097 Melmetal | `metal-scrum` |
| C1-111 Snorlax | `body-slam` |
| C1-112 Zangoose | `immunity` |
| C1-120 Super Potion | `play` |
| C1-122 Full Heal | `play` |

## 5. Combat interactions and turn timing (21 prints)

Use explicit game actions and assert the outcomes through actual turn boundaries. Cover Active versus Bench, attack damage versus status or recoil, attack-caused Knock Outs and points, empty Bench, and effect expiration. Rocky Helmet and Poison Barb should be played from hand before their trigger. For Lapras, Dewgong, and Zoroark, answer specific candidate IDs and verify that unchosen targets or attacks are untouched. For Lorelei, test an eligible and an ineligible attacker and next-turn expiry.

| Print | Missing behavior entry |
| --- | --- |
| A1a-056 Druddigon | `rough-skin` |
| A2-065 Togekiss | `overdrive-smash` |
| A2-089 Rampardos | `head-smash` |
| A2-148 Rocky Helmet | `play` |
| A3-022 Golisopod | `first-impression` |
| A3-039 Alolan Sandslash | `spike-armor` |
| A3-054 Pyukumuku | `innards-out` |
| A3-146 Poison Barb | `play` |
| C1-005 Alolan Exeggutor ex | `long-neck-hammering` |
| C1-024 Cinderace | `spinning-kick` |
| C1-028 Ceruledge | `rally-back` |
| C1-033 Dewgong | `dual-blizzard` |
| C1-035 Cloyster | `blizzard` |
| C1-037 Lapras | `ice-blade` |
| C1-045 Electrode | `self-destruct` |
| C1-074 Paldean Clodsire | `earthquake` |
| C1-080 Lycanroc ex | `reflexive-retaliation` |
| C1-088 Zoroark | `foul-play` |
| C1-100 Mega Dragonite ex | `draconic-meteor` |
| C1-110 Porygon-Z | `overdrive-smash` |
| C1-125 Lorelei | `play` |

## 6. Deck, switching, and Stadium effects (11 prints)

Use mixed eligible and ineligible cards, empty sources, and fixed random outcomes. Test hidden information from both seats for Amoonguss. Verify who chooses the replacement for Max Repel and Blue's Provocation, and include failed preconditions for Blue and Rising Star. Exercise Abandoned Station on both players' turns, with heads, tails, and a second attempt in the same turn. Test Palkia with the opponent's Stadium, the attacker's own Stadium, and an empty slot. Its current encoding has no ownership condition, and the shared Stadium query ignores `owner`. Confirm that a condition on the opposing player handles ownership before considering any engine change.

| Print | Missing behavior entry |
| --- | --- |
| B1a-030 Misdreavus | `lead` |
| C1-012 Amoonguss | `astonish` |
| C1-038 Palkia | `spacial-rend` |
| C1-092 Dialga | `roar-of-time` |
| C1-102 Pidgey | `find-a-friend` |
| C1-107 Eevee | `signs-of-evolution` |
| C1-121 Max Repel | `play` |
| C1-126 Blue's Provocation | `play` |
| C1-129 Poké Mart Guy | `play` |
| C1-130 Rising Star | `play` |
| C1-131 Abandoned Station | `play` |

## Delivery order and completion

Start the exact-print reference checks in batch 1 and the existing-test review in batch 2 together. Promote the first verified Energy and retreat cards as soon as their batch checks pass. Batches 3 and 4 can use the same fixed-board helpers. Keep the timing, target selection, and hidden-information cases in batches 5 and 6 in smaller PRs so failures can be traced to a specific mechanic.

Close the plan when all 106 prints have passing behavior coverage, the reference discrepancies on nine prints have documented resolutions, and CI passes for the promoted batches. An unresolved print keeps its exact failing action or source discrepancy in the batch record until it can be fixed and promoted.
