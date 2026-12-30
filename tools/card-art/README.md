# Card art downloader

`fetch-art.mjs` downloads card art, cuts it to 616x384, saves it as WebP under
`data/images/webp` and adds the card, its artist and the picture's address to
`data/images/artwork.json`. It uses [Centro Pokemon's](https://tcgpocket.centropkmn.com/en_US)
public card files, the same source as [the localization importer](../localization/README.md):
no browser, API key or sign-in.

Requires **Node.js 22+**. Install once, from the repository root:

```powershell
npm install --prefix tools/card-art
```

Then, from the repository root:

```powershell
node tools/card-art/fetch-art.mjs                          # every released card that has no art
node tools/card-art/fetch-art.mjs --cards B3-101,B3-102    # these cards, encoded or not
node tools/card-art/fetch-art.mjs --sets B3,B4a            # every card of these sets, encoded or not
node tools/card-art/fetch-art.mjs --sets B3 --dry-run      # only say what it would download
```

Released cards get their art in `data/images`. The art of cards that are not in the game yet
goes to `data/images/unreleased`, in the same layout, so that it is ready but no app package
carries it. After releasing cards, run the tool without options: it moves their art to
`data/images` and downloads whatever is still missing.

Cards that already have art are skipped, so a stopped run can be started again; `--force`
replaces their art. `--out <folder>` writes to another folder. After a new set comes out,
add `--refresh` once, because the card lists are cached in `.work/`. Run `--help` for the rest.

## Which picture a card gets

1. Its own illustration. Almost every card that is not an ex has one, already 616x384.
2. Otherwise the illustration of another printing of the same card. This is how an ex card
   gets its art: the full-art printing's picture, cropped. The credit names that printing's artist.
3. Otherwise, for an ex card, the picture part of its two-star card image. That image is small,
   so the art is less sharp; the run lists these cards.
4. Otherwise nothing. The run lists the card, and the app draws its placeholder face.

A full-art crop starts 12% down the picture. When that cuts off the Pokemon, put the
picture (the file name in the card's `sourceUrl`) in `crops.json` with the part of the height to
start at, and run the tool again for the cards that use it, with `--force`:

```json
{ "B2_202_Mega_Kangaskhan_ex": 0.2 }
```

Card art belongs to its owners. The downloader records the artist and address of each picture
and waits between downloads; keep it that way.

`clients/tools/Test-Artwork.ps1` checks the result (WebP files of at most 128 KB).
`node --test tools/card-art/art.test.mjs` runs the tests, which need no install or network.
