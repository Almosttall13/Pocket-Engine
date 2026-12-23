# C2 Legend of the Silver Ocean: release audit and update plan

Written 2026-12-16, the day the set came out. It replaces the guesswork in [c2-rumor-readiness.md](c2-rumor-readiness.md) with the real card text.
**This is an audit and a plan, not a build.** Nothing under `data/cards` is written yet. `C2ReleaseProbeTests` is the executable half of this page.

## Sources

| What | Where | Status |
|---|---|---|
| Card list, rarities, print numbers (C2-001 to C2-132, P-C-001 to P-C-027) | flibustier `dist/cards.json` (the deck-code map's source) | has C2 and P-C up to 027 |
| Card text (attacks, abilities, Trainer text, HP, Weakness, Retreat) | serebii.net card pages, `/tcgpocket/legendofthesilverocean/NNN.shtml` and `/tcgpocket/promo-c/NNN.shtml` | read for C2-001 to C2-088 and P-C-011 to P-C-027 |
| The survey dataset (chase-mew `cards.gameplay.no-image.json`) | `tools/survey/survey.py`, `data/reference/cards.json` | has C2-001 to C2-088 since 2026-12-22 (`data/reference/cards.json` refreshed); still stops at P-C-013 |
| Spanish, French, German text | Centro Pokemon import (`data/reference/localization/c2-es-fr-de-import.json`) | imported 2026-12-22: all 89 C2 files, P-C-001 to P-C-027, A3B-036, B4-037, B4-055; 316 fields per language, no conflicts |

Serebii does not print a card's stage or what it evolves from; the evolution lines below come from the card names and have to be checked on the card itself at review.
Two texts looked odd. **Xatu** (C2-043) is confirmed by the owner (2026-12-16): 10 damage, plus 40 for each Energy attached to the opponent's Active Pokemon (Alakazam's encoding with 40).
**Giant Bomb** (C2-084) reads "the Pokemon this card ia attached to" on the page: a typo, not a rule.

## The set in numbers

| | C2 (88 cards) | New promos (15) |
|---|---|---|
| Plain attacks, no effect text | 32 | 4 |
| Effect text with an encoded twin (written like a card already in `data/cards`) | 35 | 6 |
| No twin, the probe loads | 17 | 3 (Venomoth, Alder, Lechonk) |
| **Needs engine work** | **4** (Giant Bomb, Polteageist, Rotom, Sunken Temple) | **1** (Mega Victreebel ex) |
| Needed another card first | 0 | 1 (Alcremie: Milcery now written, D4) |

C2-089 to C2-132 are alternate-art prints of C2-003 to C2-087 plus four SSR reprints of older Pokemon ex: Alolan Exeggutor ex (C1-005, in the repo), **Wailord ex (B4-037) and Rotom ex (B4-055), not in the repo**, and Mega Eelektross ex (C2-036).
P-C-012 Delibird and P-C-013 Mega Dragonite ex are already encoded; P-C-011 Alcremie never was. The new promos are P-C-014 to P-C-027 (Venomoth, Fennekin and Togepi repeat the C2 card text; Volcarona does not).

## Engine gaps (4, all small)

*Status 2026-12-16: all four are built (G1 `eventDamage`, G2 `per.filter` on `handSize`/`discardSize`, G3 `binding` on a permanent `DamagePrevention`, G4 `ApplyStatus` `poisonDamage`); their probes in `C2ReleaseProbeTests` now load.*

Each one is refused by the loader today (`C2ReleaseProbeTests`, probes marked "is refused (gap)"). Sizes follow the round-3 scale: **S** under half a day.

| # | Gap | Cards | What the loader says | Size |
|---|---|---|---|---|
| G1 | A condition that reads **how much damage the event dealt** (`eventDamage`), for "takes 120 or more damage" | C2-084 Giant Bomb | `unknown condition check 'eventDamage'` | S. The "do 80 to the Attacking Pokemon" half already works (Rocky Helmet). The damage read must be the final amount after Weakness and reductions |
| G2 | A **`cardType` filter on a player's hand or discard count** (`handSize`, `discardSize`) | C2-049 Polteageist ("Trainer card in the opponent's hand"), C2-033 Rotom ("Item card in your discard pile"); also B4-055 Rotom ex, needed for the C2-129 reprint | `filter only applies to a player counting benchSize or boardSize` | S. `FilterProblem` and the two player measures; `cardType` already exists as a check |
| G3 | **A Stadium that prevents damage, Ability damage included**. A Stadium must say `binding: global` and `DamagePrevention` takes no `binding`; a global `DamageModifier` of -9999 loads but Ability damage skips every modifier (`AttackDamage.ApplyDetailed`) | C2-088 Sunken Temple ("by the opponent's attacks **and abilities**") | `DamagePrevention does not read binding` | S. Let a Stadium's `DamagePrevention` take `binding: global`; `StadiumPassives` already feeds the immunity channel that Protective Poncho's `includesAbilityDamage` reads |
| G4 | **Poison that deals a set amount** for this one application ("Do 30 damage to this Pokemon instead of the usual amount") | P-C-017 Mega Victreebel ex; also A2a Toxicroak (not in the repo) | `ApplyStatus does not read amount` | S to M. A per-instance poison amount kept with the status (cleared when it is cured), read at Pokemon Checkup; `StatusDamageModifier` (Nihilego's +10) is still added on top (decision D5). The survey already lists this gap ("poison damage changed") |

G1 and G3 matter most: Sunken Temple is the set's Stadium, and the same set's Venomoth (Stinging Scales) is exactly the Ability damage it has to stop.

## Owner decisions (2026-12-16)

| # | Card | Decision | What it means for the encoding and the tests |
|---|---|---|---|
| D1 | C2-072 Jirachi, Doom Desire | **No Knock Out if the Defending Pokemon leaves the Active Spot** (retreat or switch) | The Reaction stays on that Pokemon (probe V17) and its `then` also checks the holder is still in the Active Spot. Tests: it stays Active (Knocked Out), it retreats (not). Note: evolving also ends it, because the engine clears effects on a Pokemon that evolves (the same rule as every other "during your opponent's next turn" effect on the Defending Pokemon) |
| D2 | C2-052 Machamp, Goal-Saving Chop | **Blocks every point the opponent would score during their next turn** | `KnockoutPoints: all`, team-wide, for that turn (probe V16). Tests: a Knock Out by attack (ex and Mega ex too), and by Poison or Burn at the Checkup that ends their turn |
| D3 | C2-088 Sunken Temple | **Protects both players' Benches** from the other player's attacks and Abilities | Built on G3. Your own attack's damage to your own Bench is not the opponent's, so it is not prevented. Tests: Venomoth's Stinging Scales, Dragapult's Dragon Darts and Hoopa's Devilish Hands against it |
| D4 | P-C-011 Alcremie | **Write the missing Sweets Relay card.** | **Done:** A3B-036 Milcery is in `review-needed/` (it is what Alcremie evolves from and has Sweets Relay itself), played by `C2CardPlayTests` |
| D5 | P-C-017 Mega Victreebel ex, Noxious Acid | **Nihilego still adds its +10, once per Nihilego in play**: 30, 40 with one, 50 with two | G4 sets the base Poison amount for that Pokemon (instead of the ruleset's 10); `StatusDamageModifier` (Nihilego's More Poison) is added on top. Each Nihilego's More Poison already stacks (`StatusDamageModifierTests` checks two and three). Tests: 30 alone, 40 with one Nihilego, 50 with two, back to 10 if it is cured and Poisoned again by another card |
| D6 | C2-043 Xatu, Psychic | **10, plus 40 for each Energy on the opponent's Active Pokemon** (the serebii text is right) | Alakazam's encoding (A1-117) with 40 |
| D7 | C2-084 Giant Bomb | **"120 or more damage" counts the damage after every modifier** (Weakness, reductions, Stadiums) | G1's `eventDamage` reads the damage actually taken. Tests: 110 (no), 120 (yes), 140 with Young Expeditioner's -20 (yes), 130 with -20 (no) |
| D8 | B4-037 Wailord ex, B4-055 Rotom ex | **Write both this round**, so the C2-128 and C2-129 SSR reprints have a card | Wailord ex is a twin (recovers from all Special Conditions); Rotom ex's Junk Spark is the same G2 count as C2 Rotom |
| D9 | Every card in this round | **Import Spanish, French and German text** | Phase 3, after promotion: the importer (`tools/localization`) only reads released cards. It needs `ptcgp-assets.centropkmn.com` allowed in this environment's network settings and the source to have published C2 |

### Still to check while writing (no decision needed)

| Card | Check |
|---|---|
| C2-084 Giant Bomb | Discards itself at the end of the opponent's turn (Metal Core Barrier's encoding); the 120 threshold is D7 |
| C2-013 Braixen, Alluring Fireball | "If you do" after a forced switch: damage only if the opponent still has a Benched Pokemon after the switch. Test with an empty Bench (no damage at all) |
| C2-005 Venomoth, Stinging Scales | The real text says **each** damaged Pokemon (the rumor's R01 assumed one): written as "all matching" (probe V01); not offered when no opponent's Pokemon has damage |
| C2-041 Togekiss, Cheering Tailwind | The real text is about the **attacker** being Basic (the rumor's R03 assumed the defender): written like Training Area, your attacks only, opponent's Active only |

## Plan

**Phase 0. Pin the text (half a day).** Save the scraped text with the date and URLs next to the audit, mark Xatu's and Giant Bomb's wording as checked against the game, and fill in stage and evolves-from for every card.
Evolution lines: Oddish, Gloom, Bellossom; Venonat, Venomoth; Wimpod, Golisopod; Larvesta, Volcarona; Fennekin, Braixen, Mega Delphox ex (Fire/Psychic, a dual type, like C1); Sizzlipede, Centiskorch;
Horsea, Seadra, Kingdra; Staryu, Mega Starmie ex; Wailmer, Wailord; Mareanie, Toxapex; Pikachu, Alolan Raichu; Chinchou, Lanturn; Tynamo, Eelektrik, Mega Eelektross ex; Togepi, Togetic, Togekiss;
Natu, Xatu; Frillish, Jellicent; Sinistea, Polteageist; Machop, Machoke, Machamp; Barboach, Whiscash; Baltoy, Claydol; Sandygast, Palossand; Carvanha, Sharpedo; Purrloin, Liepard;
Pawniard, Bisharp, Kingambit; Skrelp, Dragalge; Galarian Meowth, Galarian Perrserker ex; Dreepy, Drakloak, Dragapult; Pidgey, Pidgeotto, Pidgeot; Shroodle, Grafaiai.
Promos: Bellsprout, Weepinbell, Mega Victreebel ex; Mareep, Flaaffy, Ampharos.

**Phase 1. Close the four gaps (1 to 2 days).** G1, G2, G3, then G4. Each gets the usual contract (load check, field row, pause entry, register row, authoring guide) and flips its probe in `C2ReleaseProbeTests` from refused to loads.

**Phase 2. Write the cards (1 to 2 days).** 88 files `review-needed/c2-NNN-*.json`, 15 promo files `review-needed/p-c-0NN-*.json`, in this order: plain and twin cards first (67 + 10), then the 20 probe cards, then the 5 gap cards.
Extend `C2CardPlayTests` (it already plays Milcery) for the new behaviour: every row of the decision and check tables above, plus Silver Feather (only an Active Lugia ex), Canari (Basic Lightning only), Grimsley (Liepard or Bisharp only), Alder (two Colorless off, never below zero), Claydol (Tools already attached stay) and Kingdra/Lanturn/Mega Eelektross ex Energy counts.
Also write B4-037 Wailord ex and B4-055 Rotom ex (decision D8) so their C2 SSR reprints have a card behind them.

*Status 2026-12-16: Phase 2 is done.* 105 files are in `data/cards/review-needed/`: C2-001 to C2-088, P-C-011 and P-C-014 to P-C-027, B4-037 Wailord ex and B4-055 Rotom ex (plus A3B-036 Milcery from D4). All load, and `data/cards-desugared` is regenerated.
`C2CardPlayTests` has 16 play tests on the real files: every decision D1 to D7, the four checks above, and the cards listed in this phase. `PcPromoTests` now plays the real P-C-011 Alcremie instead of its own copy.
One thing found on the way: the "ran" check (did the forced switch happen) was true even when the opponent's Bench was empty. Fixed before promotion: a `Switch` that switches nobody now reads as not ran, so B3a Sandy Shocks (it did 50 to the Active with an empty Bench), Braixen, and Miraidon ex / Koraidon ex's "if you do" all follow the text.

*Pre-promotion checks (2026-12-16), from the owner's review:* Sunken Temple's `binding: "global"` was already enforced (a Stadium's effects reach every Pokemon in play; the Bench `condition` narrows them), and now has tests for both Benches, both Actives, Ability damage and a player's own attack on their own Bench. A Poison's own amount is reset whenever Poison is removed (with a new invariant). Rare Candy now asks which card when different Stage 2 cards fit the Basic. Erika's Grass filter was ignored by `Heal` and now narrows the choice.

**Phase 3. Release (half a day of tooling, plus your review).** `ReviewCards sheet` and `accept` the first card by hand into a new `data/cards/c2_legend_of_the_silver_ocean/` (as the C1 README describes), `promote` the rest, regenerate `data/cards-desugared`,
import es/fr/de text with `tools/localization` (decision D9), rebuild `tools/deck-codes/card-map.json` (the C2 alt-art and SSR prints must map to their cards), and add the C2 entities to `artwork.json` as art arrives.

*Scheduled 2026-12-22:* Phases 3 and 4 are phase S1 of [Milestone 6](../../client/roadmap/milestone-6-gameplay-completeness.md).

*S1 preparation (2026-12-22), before the owner's review:*
- `data/reference/cards.json` refreshed from the chase-mew dataset, which now has C2: 71 of the 86 cards are compared with the official text. All agree, apart from one wording fix in Giant Bomb's text and the six "x" attacks, which have no printed base damage. P-C-014 to P-C-027 are not in the dataset yet; their text is from serebii.net. Mega Delphox ex (C2-014, already released) gained its missing `dual_type` tag, accepted by Claude as a mechanical fix.
- `Round8PromotedCardTests` lists the 86 cards, and `CardBehaviorTests` has one entry for each of their 92 attacks, Abilities and Trainers: 36 plain-damage rows, 20 pointing at `C2CardPlayTests`, and 36 written for this. Older rows that named Baltoy, Claydol, Carvanha, Sandygast, Sharpedo, Palossand, Oranguru and Kingambit now name them by id, because C2 reprints those names.
- A dry run (all 86 promoted in a scratch copy) passed the gameplay coverage check after one fix: Dragapult's question now has Spanish text. The other test failures in that run are the expected promotion follow-ups: the client fixtures' card-database hash and the review ledger.
- The review sheet is `c2-review-sheet.md` in the project files. Promotion: `dotnet run --project tools/ReviewCards -- promote <ids> --by <name>`, then regenerate `data/cards-desugared`, update the client fixtures' `cardDbHash`, and import es/fr/de text (needs `ptcgp-assets.centropkmn.com` allowed).

**Phase 4. After release.** Re-run `tools/survey/survey.py` once chase-mew publishes C2, check the client draws a Fire/Psychic Mega ex and a Tool that discards itself, and add a C2 deck or two for the arena.

Estimated total before your review: about 4 days of work. Nothing here touches B5.

## Every card

"probe Vnn" is the probe in `C2ReleaseProbeTests`; **Gn** is a gap above. "twin" means a card already in `data/cards` has the same text, numbers and names aside.

| Card | Name | State | Text |
|---|---|---|---|
| C2-001 | Oddish | plain | Stampede 20 |
| C2-002 | Gloom | plain | Slap 40 |
| C2-003 | Bellossom | twin: A1-071 Seadra pattern, all opponents (Articuno ex Blizzard) | Petal Blizzard This attack does 40 damage to each of your opponent's Pokémon. |
| C2-004 | Venonat | plain | Beam 30 |
| C2-005 | Venomoth | probe V01 | Stinging Scales Once during your turn, you may use this Ability. Do 10 damage to each of your opponent's Pokémon that has damage on it / Fla |
| C2-006 | Shuckle | twin (exact text) | Double Whip Flip 2 coins. This attack does 30 damage for each heads. 30x |
| C2-007 | Wimpod | plain | Ram 40 |
| C2-008 | Golisopod | twin: A1-126 Mr. Mime (Barrier Attack) | Armor Press During your opponent's next turn, this Pokémon takes \u221230 damage from attacks. 60 |
| C2-009 | Dhelmise | twin: A1-225 Sabrina (as an attack) | Push Down Switch out your opponent's Active Pokémon to the Bench. (Your opponent chooses the new Active Pokémon.) 50 |
| C2-010 | Larvesta | plain | Ram 10 |
| C2-011 | Volcarona | twin: A1-017 Venomoth pattern (ApplyStatus burned) | Heat Wave Your opponent's Active Pokémon is now Burned. 30 |
| C2-012 | Fennekin | plain | Scratch 20 |
| C2-013 | Braixen | probe V23 | Alluring Fireball Switch in 1 of your opponent's Benched Pokémon to the Active Spot. If you do, this attack does 40 damage to the new Active |
| C2-014 | Mega Delphox ex | twin: C1-083 Gengar (two statuses) + dual type (V22) | Mystic Flare Your opponent's Active Pokémon is now Burned and Confused. 110 |
| C2-015 | Sizzlipede | plain | Flare 40 |
| C2-016 | Centiskorch | plain | Heat Crawler 120 |
| C2-017 | Horsea | plain | Razor Fin 20 |
| C2-018 | Seadra | plain | Sharp Fin 30 |
| C2-019 | Kingdra | probe V12 | Aqua Burst This attack does 30 damage for each Water Energy attached to this Pokémon. 30x |
| C2-020 | Staryu | plain | Spinning Attack 40 |
| C2-021 | Mega Starmie ex | twin (exact text) | Galaxy Knuckle This Pokémon also does 20 damage to itself. 150 |
| C2-022 | Lapras | twin: B3a-053 Walking Wake + Energy type | Tornado Shot Discard a Water Energy from this Pokémon, and this attack also does 30 damage to 1 of your opponent's Benched Pokémon. 40 |
| C2-023 | Wailmer | twin (exact text) | Hold Still Heal 30 damage from this Pokémon. |
| C2-024 | Wailord | plain | Heavy Impact 100 |
| C2-025 | Piplup ex | twin: B2a-086 Electric Generator (Energy Zone to a chosen Benched Pokemon) | Bratty Bubble Take a Water Energy from your Energy Zone and attach it to 1 of your Benched Pokémon. 40 |
| C2-026 | Wishiwashi | twin: A1-140 Dugtrio (Dig) | Dive Flip a coin. If heads, during your opponent's next turn, prevent all damage from-and effects of-attacks done to this Pokémon. 40 |
| C2-027 | Mareanie | plain | Peck 20 |
| C2-028 | Toxapex | twin (exact text) | Pin Missile Flip 4 coins. This attack does 40 damage for each heads. 40x |
| C2-029 | Pikachu | twin: A1-115 Abra (Teleport) + type filter | Volt Switch Switch this Pokémon with 1 of your Benched Lightning Pokémon. 20 |
| C2-030 | Alolan Raichu | probe V15 | Zip-Zap Surfing During this turn, if this Pokémon moved from your Bench to the Active Spot, your opponent's Active Pokémon is now Paralyzed. |
| C2-031 | Chinchou | plain | Gentle Slap 30 |
| C2-032 | Lanturn | probe V25 | Aqua Spark If this Pokémon has any Water Energy attached, this attack does 60 more damage. 60+ |
| C2-033 | Rotom | probe V20 **G2** | Junk Spark This attack does 10 more damage for each Item card in your discard pile. 10+ |
| C2-034 | Tynamo | twin (exact text) | Thunder Wave Flip a coin. If heads, your opponent's Active Pokémon is now Paralyzed. 10 |
| C2-035 | Eelektrik | plain | Static Shock 30 |
| C2-036 | Mega Eelektross ex | twin: A2-057 Electivire (extra Energy) | Thunderstrike Cannon If this Pokémon has at least 2 extra Lightning Energy attached, this attack does 80 more damage. 120+ |
| C2-037 | Stunfisk | twin: A1-061 Poliwrath (Counterattack) | Body Trap If this Pokémon is in the Active Spot and is damaged by an attack from your opponent's Pokémon, do 20 damage to the Attacking Poké |
| C2-038 | Morpeko | plain | Electro Ball 40 |
| C2-039 | Togepi | plain | Fairy Wind 10 |
| C2-040 | Togetic | plain | Flap 20 |
| C2-041 | Togekiss | probe V03 | Cheering Tailwind As long as this Pokémon is in play, atacks used by your Basic Pokémon do +30 damage to your opponent's Active Pokémon / Sp |
| C2-042 | Natu | twin (exact text) | Triple Strike Flip 3 coins. This attack does 10 damage for each heads. 10x |
| C2-043 | Xatu | twin: A1-117 Alakazam (Psychic) | Psychic This attack does 40 more damage for each Energy attached to your opponent's Active Pokémon. 10+ |
| C2-044 | Sigilyph | probe V24 | Powerjack If your opponent's Active Pokémon has an Ability, this attack does 40 more damage. 10+ |
| C2-045 | Frillish | plain | Rain Splash 30 |
| C2-046 | Jellicent | plain | Wave Splash 70 |
| C2-047 | Hoopa | twin: A1-185 Dragonite (Draco Meteor, random with replacement) | Devilish Hands 1 of your opponent's Pokémon is chosen at random 6 times. For each time a Pokémon was chosen, do 20 damage to it. |
| C2-048 | Sinistea | probe V18 | Dual Draw Each player draws a card. |
| C2-049 | Polteageist | probe V13 **G2** | Poltergeist Look at your opponent's hand, and this attack does 40 damage for each Trainer card you find there. 40x |
| C2-050 | Machop | twin: A2-056 Electabuzz (Charge) | Training Take a Fighting Energy from your Energy Zone and attach it to this Pokémon. |
| C2-051 | Machoke | plain | Beatdown 70 |
| C2-052 | Machamp | probe V16 | Goal-Saving Chop During your opponent's next turn, they can't get any points. 100 |
| C2-053 | Barboach | twin (exact text) | Slight Intrusion This Pokémon also does 10 damage to itself. 30 |
| C2-054 | Whiscash | twin (exact text) | Fight Back If this Pokémon has damage on it, this attack does 60 more damage. 40+ |
| C2-055 | Baltoy | plain | Sand Spray 20 |
| C2-056 | Claydol | probe V04 | Seal in Clay As long as this Pokémon is in play, each player can't attach any Pokémon Tools from their hand. / Spinning Attack 40 |
| C2-057 | Relicanth | twin: A1-140 Dugtrio (Dig) | Dive Flip a coin. If heads, during your opponent's next turn, prevent all damage from-and effects of-attacks done to this Pokémon. 50 |
| C2-058 | Sandygast | plain | Hook 50 |
| C2-059 | Palossand | plain | Spooky Sand 100 |
| C2-060 | Carvanha | plain | Darkness Fang 40 |
| C2-061 | Sharpedo | twin (exact text) | Crunch Discard a random Energy from your opponent's Active Pokémon. 70 |
| C2-062 | Purrloin | plain | Cat Kick 30 |
| C2-063 | Liepard | twin (exact text) | Spike Draw Draw a card 30 |
| C2-064 | Pawniard | plain | Cut 20 |
| C2-065 | Bisharp | twin: A3a-006 Buzzwole ex (Big Beat) | Slashing Strike During your next turn, this Pokémon can't use Slashing Strike 90 |
| C2-066 | Kingambit | twin: A3a-006 Buzzwole ex (Big Beat) | Slashing Strike During your next turn, this Pokémon can't use Slashing Strike 130 |
| C2-067 | Skrelp | twin (exact text) | Spit Poison Your opponent's Active Pokémon is now Poisoned. |
| C2-068 | Dragalge | twin (exact text) | Smokescreen During your opponent's next turn, if the Defending Pokémon tries to use an attack, your opponent flips a coin. If tails, that at |
| C2-069 | Galarian Meowth | plain | Metal Claw 20 |
| C2-070 | Galarian Perrserker ex | twin: A3a-043 Guzzlord ex (per-heads Energy discard), 2 coins | Scritch-Scratch Nails Flip 2 coins. For each heads, discard a random Energy from your opponent's Active Pokémon. 70 |
| C2-071 | Mawile | twin (exact text) | Surprise Attack Flip a coin. If tails, this attack does nothing. 60 |
| C2-072 | Jirachi | probe V17 | Doom Desire Discard all Energy from this Pokémon. At the end of your opponent's next turn, Knock Out the Defending Pokémon. |
| C2-073 | Dreepy | plain | Bite 20 |
| C2-074 | Drakloak | plain | Dragon Headbutt 60 |
| C2-075 | Dragapult | probe V14 | Dragon Darts This attack does 60 damage to 2 of your opponent's Pokémon. |
| C2-076 | Pidgey | twin (exact text) | Quick Attack Flip a coin. If heads, this attack does 20 more damage. 10+ |
| C2-077 | Pidgeotto | twin: A2a-056 Mawile (Iron Beam Breaker) | Peck Bugs If your opponent's Active Pokémon is a Grass Pokémon, this attack does 40 more damage. 30+ |
| C2-078 | Pidgeot | probe V02 | Mach Draw Once during your turn, you may use this Ability. Draw a card / Wing Attack 70 |
| C2-079 | Lugia ex | twin: B3a-055 Raging Bolt (discard all Energy) | Cutting Wind 50 / Sea Guardian's Storm Discard all Energy from this Pokémon 200 |
| C2-080 | Oranguru | plain | Whap Down 50 |
| C2-081 | Shroodle | plain | Spray Fluid 20 |
| C2-082 | Grafaiai | twin (exact text) | Venomous Hit Your opponent's Active Pokémon is now Poisoned. 50 |
| C2-083 | Silver Feather Trainer | probe V05 | Attach 2 Water Energy from your discard pile to your Active Lugia ex |
| C2-084 | Giant Bomb Pokémon Tool | probe V10 loads, V11 **G1** | If this card is attached to a Pokémon, discard it at the end of your opponent's turn. If the Pokémon this card ia attached to is in the Acti |
| C2-085 | Canari Supporter | probe V06 | Put 2 random Basic Lightning Pokémon from your deck into your hand You may play only 1 Supporter card during your turn. |
| C2-086 | Grimsley Supporter | probe V07 | Flip a coin. If heads, during this turn, attacks used by your Liepard or Bisharp do +100 damage to your opponent's Active Pokémon You may pl |
| C2-087 | Young Expeditioner Supporter | probe V08 | During your opponent's next turn, all of your Basic Pokémon take -20 damage from attacks from your opponent's Pokémon You may play only 1 Su |
| C2-088 | Sunken Temple Stadium | probe V19 loads, V19b **G3** | Prevent all damage done to Benched Pokémon (both yours and your opponent's) by the opponent's attacks and abilities This card stays in play  |
| P-C-011 | Alcremie | probe V27; Milcery (A3B-036) written for it, D4 | Sweets Overload This attack does 40 damage for each time your Pokémon used Sweets Relay during this game 40x |
| P-C-012 | Delibird | already in data/cards | Box of Surprises Flip a coin. If heads, this attack does 70 damage to your opponent's Active Pokémon. If tails, heal 30 damage from your opp |
| P-C-013 | Mega Dragonite ex | already in data/cards | Draconic Meteor 1 of your opponent's Pokémon is chosen at random. Do 250 damage to it |
| P-C-014 | Venomoth | probe V01 | Stinging Scales Once during your turn, you may use this Ability. Do 10 damage to each of your opponent's Pokémon that has damage on it / Fla |
| P-C-015 | Bellsprout | twin (exact text) | Trip Over Flip a coin. If heads, this attack does 20 more damage. 10+ |
| P-C-016 | Weepinbell | twin (exact text) | Blot Heal 10 damage from this Pokémon. 30 |
| P-C-017 | Mega Victreebel ex | probe V21 **G4** | Noxious Acid Your opponent's Active Pokémon is now Poisoned. Do 30 damage to this Pokémon instead of the usual amount for this Special Condi |
| P-C-018 | Heracross | twin (exact text) | Megahorn Flip a coin. If tails, this attack does nothing. 130 |
| P-C-019 | Volcarona | twin (exact text) | Flare Shot Discard all Energy from this Pokémon. 180 |
| P-C-020 | Fennekin | plain | Scratch 20 |
| P-C-021 | Bouffalant | twin: coin bonus (A1 family) | Rising Lunge Flip a coin. If heads, this attack does 40 more damage. 40+ |
| P-C-022 | Lechonk | probe V26 | Follow the Scent Flip a coin. If heads, put a random card from your discard pile into your hand. |
| P-C-023 | Alder Supporter | probe V09 | During this turn, attacks used by your Bouffalant and Volcarona cost 2 less Colorless Energy You may play only 1 Supporter card during your  |
| P-C-024 | Togepi | plain | Fairy Wind 10 |
| P-C-025 | Mareep | plain | Rear Kick 10 |
| P-C-026 | Flaaffy | plain | Electric Punch 40 |
| P-C-027 | Ampharos | twin (exact text) | Zapping Bullet 1 of your opponent's Benched Pokémon is chosen at random. This attack also does 20 damage to it. 90 |

## Promotion (2026-12-22)

The owner reviewed the 86 S1 cards and promoted them (`ReviewCards promote ... --by "JOHN EGBERT"`). Spanish, French and German text was then imported for 118 released cards with `tools/localization` (record: `data/reference/localization/c2-es-fr-de-import.json`; English wording exceptions, where the engine writes a type as a word and the source uses its icon: `tools/localization/c2-english-equivalences.json`). The import re-signs those cards in the ledger as "Claude (automated localization import)", with each earlier review kept in the record. The deck-code map already covered every C2 and promo print. The owner's review also covered the 8 other cards in review (B1 Wurmple, Cascoon and Dustox; B2a Sprigatito, Floragato and Meowscarada ex; B4 Anorith and Armaldo), so they were promoted the same day, with their es/fr/de text (`data/reference/localization/b1-b2a-b4-review-es-fr-de-import.json`). `review-needed/` is now empty.

## Extras (2026-12-23)

- Two sample decks: `mega-victreebel-ex` (Grass: Mega Victreebel ex with Venomoth's Stinging Scales) and `dragapult` (Fire and Psychic: Dragapult with Volcarona).
- A dual-type Pokémon now prints both type symbols where the owner's construction files put them (Full card only: on the board card the HP badge keeps that spot, at the owner's choice), and its background is split along their dividing line, from (700, 0) to (203, 1040) on the Full card (first type left, second right). The name fills the files' Name Label box, and a Mega ex prints its text black with a white outline (all but its name, weakness and retreat). Before, the client drew only the first type. The golden image `card-dual-type.png` covers it.
