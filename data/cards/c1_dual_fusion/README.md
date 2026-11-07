# C1 Dual Fusion - released cards

This folder is empty on purpose. The 131 C1 cards are encoded and waiting in `../review-needed/` (`c1-NNN-*.json`), and `tools/ReviewCards promote` only moves a
card into a set folder that already holds a released card of the same set. The first card has to be released by a person:

1. `dotnet run -c Release --project tools/ReviewCards -- sheet C1-001` and read it against the real card (`data/reference/cards.json` is a second opinion, not the truth).
2. Move `review-needed/c1-001-p-bulbasaur.json` into this folder by hand, then record the review: `... -- accept C1-001 --by <your name>`
   (`accept` writes the ledger entry; the review gate refuses a released card without one).
3. From then on `promote C1-0NN --by <your name>` moves each reviewed card here, then regenerate `data/cards-desugared`:
   `dotnet run --project tools/DesugarCards -- data/cards data/cards-desugared`.

`promote` refuses a card that has effects and no test file naming it. `src/PocketEngine.Tests/C1CardPlayTests.cs` plays most of the new mechanics (and names those cards);
the rest of the C1 cards use encodings that released A1-B3 cards already use, so their existing tests cover the mechanism, or need `--untested "<why>"`.
