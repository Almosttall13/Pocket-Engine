# Reviewing cards

A card in `data/cards/<set>/` is *released*: the engine plays it. A card is only released after a person has compared its file with the printed card, and the repo
keeps a record of that. `tools/ReviewCards` automates everything except the judgement.

## The pieces

| What | Where |
| --- | --- |
| Cards waiting for review | `data/cards/review-needed/` (not loaded unless asked for); `work-in-progress/` is drafts |
| Reference dataset (trimmed) | `data/reference/cards.json`: name, stage, HP, type, weakness, retreat, points, attacks (cost, damage, text), ability and trainer text, for the cards in this repo only |
| Review ledger | `data/review-ledger.json`: card id → `{hash, reviewed, by, note?, waived?}`. The hash is a SHA-256 of the card's canonical JSON |
| The gate | `ReviewLedgerTests` (runs in `tools/ci.sh`) |

The reference is a trimmed copy of the public `chase-mew/pokemon-tcg-pocket-cards` dataset (`Reference.Url`). It is a second opinion, not the truth: where it and
a card disagree, look at the real card. (A1 Abra, Pinsir and Starmie were checked against pocketmonsters.net this way.)

## Commands

Run from the repo root: `dotnet run -c Release --project tools/ReviewCards -- COMMAND`.

| Command | What it does |
| --- | --- |
| `fetch [--dataset FILE]` | Rebuild `data/reference/cards.json` from the dataset (downloads it, or reads FILE) |
| `sheet [ID...]` | A markdown review sheet per card (all review-needed cards when no id): the reference beside the encoded effects, the tests that name the card, and a checklist |
| `check` | Every problem the gate sees; exit 1 if any |
| `promote ID... --by NAME [--waive CHECK=WHY] [--untested WHY]` | Move review-needed cards into their set folder and record the review. Refuses a card that fails a check, or whose abilities, attacks with effects or Trainer "play" lack an entry in `src/PocketEngine.Tests/CardBehaviorTests.cs` (see below) |
| `accept ID... --by NAME` | Record a new review of a released card that was edited after its last one |
| `baseline [--by NAME]` | Grandfather every released card with no entry (used once, to start the ledger; those entries say `baseline`) |

## The gate

`ReviewLedgerTests` fails when:

1. a released card has no ledger entry, or its content changed since the entry (the hash no longer matches);
2. a card in `review-needed/` or `work-in-progress/` has an entry;
3. an entry names a card that no longer exists;
4. a mechanical check is an Error and not waived. Checks compare name, stage, evolves-from, HP, type, weakness, retreat cost, knockout points, and per attack its
   name, Energy cost (as a multiset), damage and text; ability name and text; trainer kind and text. A base damage of 0 on a card whose effects deal the damage is a
   Warning, not an Error.

Editing a released card therefore always ends in a human: change the file, run `sheet`, read it, `accept`.

## Reviewing one card

1. `sheet ID`: read the reference text against the encoded effects. Is every clause of the printed text in an effect, with the right target, count and timing?
2. Make sure a test PLAYS the card and asserts what a player would see. `src/PocketEngine.Tests/CardBehaviorTests.cs` is the table: one entry per ability, per attack that has effects, and "play" for a Trainer.
   - `Row("Card Name", "attack-or-ability-id", "what it does", () => { ... })` plays the real card file on a fixed board (`new Duel(...)`) and asserts the outcome: the damage, the coins' effect, the Energy that moved, the healing. A row that asserts fewer than twice fails: it cannot be a placeholder.
   - **Naming the card.** A row names its card by its name. When another promoted card has the same name (the same Pokemon printed in two sets: Zeraora, Pawmi), the row names it by its id instead - `Row("A3a-021", ...)` - and `KeyOf` refuses a bare name that two promoted cards share, so a row can never play the wrong print. `ReviewCards promote` accepts either form.
   - `Elsewhere("Card Name", "element", "title of the test")` points at a dedicated test that already covers it; the test must exist (a test registered with that text in its name).
   - Write the row from the PRINTED text, not from the card file, and give it a case the text distinguishes (coins both ways, with and without a Stadium, a full Bench). A row written from the encoding proves only that the encoding is what it is.
   - A promoted card whose element has no entry fails `CardBehaviorTests`; `promote` refuses it before that.
3. `promote ID --by NAME`. A check you disagree with (the dataset is wrong, the text differs by punctuation) is waived with a reason: `--waive "Scratch damage=dataset has a typo"` (the check name is the one `check` prints: `type`, `attacks`, `<attack> damage`, ...).
4. Import the Spanish text with `tools/localization` ([how](../../tools/localization/README.md)). A released card with no Spanish name, attack, Ability or rules text fails the [gameplay coverage check](../client/architecture/gameplay-gaps.md).
