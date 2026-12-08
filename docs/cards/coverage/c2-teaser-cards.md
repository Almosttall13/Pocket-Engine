# C2 (Legend of the Silver Ocean) teaser cards

The 21 cards shown in the C2 teaser trailer (2026-12), encoded from press coverage (bonus-action, pokeled, dexerto and search snippets). Game8, Pokemon-Zone, PokeBeach and Bulbapedia refused the fetch, so **no card was compared with its printed face**. Everything is in `data/cards/review-needed/` (never loaded by the game; the review gate keeps it out of the ledger until a person promotes it).

## What is confirmed and what is not

The owner's spreadsheet of the trailer cards (2026-12-07) is the source for **types, stage, HP, weakness, retreat, rarity, attack names, energy costs, damage and effect text, Trainer text** of all 21 cards; every card file was compared with it field by field. Confirmed by the owner afterwards: Sandygast's attack and the evolution lines. Still **not** confirmed:

- **Sandygast's attack** was blank in the sheet; the owner confirmed it is `Hook`, 50 (Fighting, Colorless, Colorless).
- **Evolution lines** (the sheet has no "evolves from" column): the owner confirmed Braixen, Staryu, Gloom, Drakloak, Pikachu, Tynamo and Seadra. Braixen and Drakloak are not shared yet and no card in the pool is named either, which is why Mega Delphox ex and Dragapult wait in `data/drafts/c2/`.
- **Card numbers.** `C2-001`...`C2-021` follow the sheet's row order, not the set. Rarity is in the sheet but not stored in card files.
- Kingdra's attack is spelled **Agua Burst** as in the sheet (id `agua-burst`).

## Two cards wait outside the tree

`data/drafts/c2/` holds **Mega Delphox ex** (evolves from Braixen) and **Dragapult** (from Drakloak). No card in the pool is named Braixen or Drakloak, and the loader refuses an evolution that can never be played, so they cannot sit in `review-needed/` until those cards exist (probably elsewhere in C2). Their play tests load the draft next to a stand-in pre-evolution.

## Probe results (`C2TeaserProbeTests`, expectation written first)

| | Expected | Got |
| --- | --- | --- |
| T01-T08, T10-T12, T14, T15 | load | loaded |
| T09 Rotom, Junk Spark: 10 per Item card in your discard pile | refused (no filter on a card-zone count) | refused, **built** |
| T13 Sunken Temple: no damage to Bench from attacks **and Abilities** | loads | loaded as a `DamageModifier`, but the play test showed Ability damage still went through; the correct `DamagePrevention` was refused (the Stadium validator demands `binding`, the primitive refused it), **built** |
| T07 Alolan Raichu, T14 Young Expeditioner | load | loaded; Young Expeditioner's play test failed (`condition` vs `appliesWhen`), encoding corrected |

A probe that says "loads" is not a result: three of these only became true behavior through `C2TeaserCardPlayTests`.

## Engine changes (two, each one gap)

1. `per.filter` on `handSize` / `discardSize` (`cardType`, `name`): Rotom, and the old R13.
2. `DamagePrevention` reads `binding` (only `global`), so a Stadium can prevent damage including Ability damage: Sunken Temple. One line changed in `frozen/field-table.md`, for review.

## The 150-game non-interference sweep (found while adding these cards)

With the C2 cards in the pool, `POCKET_NI_GAMES=150 POCKET_NI_STRIDE=1` failed on two Penny plays (seeds 70 and 112). **Young Expeditioner was not involved**: adding any card reshuffles which games are played, and these seeds happened to have Penny copy **Silver**. Silver's own text reveals the opponent's hand publicly, so the reveal is by design, and the engine behaved correctly. The sweep only knew a reveal as "a Silver played from the hand" or "Absol's attack", both decided before the action; Penny's copied Supporter is chosen at random during it, so the reveal looked like a leak. Fixed in the harness only:

- `IsPennySilverReveal` recognises a played Penny whose events show a `SupporterCopied` naming a Silver and a `CardsRevealed` for the opposing hand (unit-tested, with the negative cases).
- The hand-kept twin must copy the same Silver to be comparable, but its reordered deck makes Penny pick at random, so up to 40 spare twins (same hand, other deck orders) are tried to find one that does.
- Penny copying any other Supporter is unchanged: `SupporterCopied` stays in the `Intended` list, as before.
