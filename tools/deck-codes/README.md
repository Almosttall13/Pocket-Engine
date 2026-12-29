# Import Pocket deck QR codes

`import-deck.mjs` converts a Pokémon TCG Pocket deck-share QR into the engine's
`DeckList` JSON: `deckId`, `displayName`, `energyTypes`, and counted card entries
with exact `set`, `id`, and `name` values.

The app reads and shows deck codes itself (Decks > From a QR code) with the same
`card-map.json`; this tool is for adding built-in decks to the repository.
[`show-codes.html`](show-codes.html) shows sample codes on a screen for a phone to scan.

Requires **Node.js 20+**. Install dependencies once, from the repository root:

```powershell
npm install --prefix tools/deck-codes
```

Alternatively, use the included pnpm lockfile:

```powershell
pnpm --dir tools/deck-codes install --frozen-lockfile
```

Import a deck straight from a screenshot of the game's deck-share QR (PNG, JPEG,
WebP, GIF, AVIF, TIFF or SVG all work, and the screenshot needs no cropping):

```powershell
node tools/deck-codes/import-deck.mjs data/images/deck-codes/magnezone-darkrai-ex.png --output tools/deck-codes/examples/magnezone-darkrai-ex.json --id magnezone-darkrai-ex --name "Magnezone & Darkrai ex"
```

A deck code shared from the game's deck builder can carry no Energy selection
(the payload ends with an Energy count of 0). Give the deck's Energy with
`--energy` (one to three types, comma separated, in the order you want them);
it also replaces the code's own selection when there is one:

```powershell
node tools/deck-codes/import-deck.mjs data/images/deck-codes/venusaur-ex-exeggutor-ex.jpg --energy grass --output data/decks/venusaur-ex-exeggutor-ex.json --name "Venusaur ex & Exeggutor ex"
dotnet run --project src/PocketEngine.Cli -- play --deck venusaur-ex-exeggutor-ex
```

Without `--output`, the script prints only JSON to stdout. `--output` writes UTF-8
directly and refuses to replace a file unless you add `--force`. The destination
directory must already exist. Default deck ID and display name come from the
input filename; the QR does not contain a name.

Default card and map paths are relative to the script, so it also works from
another working directory. Run `--help` for `--cards-dir` and `--card-map`
overrides. Importing requires no network access after dependency installation.

## Supplied examples

All seven supplied SVGs were decoded (they live in `data/images/deck-codes/`). Converted JSON files are in
[`examples/`](examples/). Each resolves through `DeckList.LoadFromFile` and
`DeckList.Resolve` and passes standard setup validation with `pocket-v3` and the
current released card catalog.

| SVG | Pokémon line(s) | Selected Energy |
| --- | --- | --- |
| deck-code-1.svg | Diglett/Dugtrio, Barboach/Whiscash, Paldean Wooper/Clodsire | Fighting |
| deck-code-2.svg | Rockruff/Lycanroc ex, Paldean Wooper/Clodsire | Fighting |
| deck-code-3.svg | Eevee/Umbreon, Pidgey/Pidgeotto/Pidgeot | Darkness |
| deck-code-4.svg | Barboach/Whiscash, Paldean Wooper/Clodsire | Fighting |
| deck-code-5.svg | Eevee/Umbreon, Larvitar/Pupitar/Mega Tyranitar ex | Darkness |
| deck-code-6.svg | Cutiefly/Ribombee, Pinsir, Bulbasaur/Ivysaur/Venusaur | Grass |
| deck-code-7.svg | Eevee/Umbreon, Zorua/Zoroark, Gastly/Haunter/Gengar | Darkness |

To import all seven into `data/decks` in PowerShell:

```powershell
Get-ChildItem data/images/deck-codes/*.svg | ForEach-Object {
    node tools/deck-codes/import-deck.mjs $_.FullName --output "data/decks/$($_.BaseName).json"
    if ($LASTEXITCODE -ne 0) { throw "Import failed: $($_.Name)" }
}
```

## Imported photo QR codes (December 2026)

Thirteen QR images in `data/images/deck-codes/` were read with this tool, and all
thirteen ship in `data/decks/`. Nine of them used cards that were still under review
(C2 cards and the cards written for these decks); those were promoted on 2026-12-17
and the decks imported then. `deck-code-8.svg` decodes to the existing
`charizard-fuecoco-ex` deck.

| Image | Deck | Energy |
| --- | --- | --- |
| alolan-exeggutor-ex.jpg | `alolan-exeggutor-ex` | Grass |
| alolan-raichu.jpg | `alolan-raichu` | Lightning |
| charizard-ex-moltres-ex.jpg | `charizard-ex-moltres-ex` | Fire |
| galarian-perrserker-ex.jpg | `galarian-perrserker-ex` | Metal |
| giratina-ex.jpg | `giratina-ex` | Grass, Psychic |
| grimsley.jpg | `grimsley` | Darkness (from the code) |
| lugia-ex.jpg | `lugia-ex` | Water (from the code) |
| mega-delphox-ex.jpg | `mega-delphox-ex` | Fire (from the code) |
| mega-eelektross-ex.jpg | `mega-eelektross-ex` | Lightning |
| mega-starmie-ex.jpg | `mega-starmie-ex` | Water |
| mewtwo-ex-gardevoir.jpg | `mewtwo-ex-gardevoir` | Psychic |
| pikachu-ex-zapdos-ex.jpg | `pikachu-ex-zapdos-ex` | Lightning |
| venusaur-ex-exeggutor-ex.jpg | `venusaur-ex-exeggutor-ex` | Grass |

The codes marked "from the code" select their own Energy. The others select none,
so the Energy above was chosen from the deck's Pokémon and passed with `--energy`
(each command is `node tools/deck-codes/import-deck.mjs data/images/deck-codes/<image> --energy <types> --output data/decks/<deck>.json --name "<name>"`).

Nine more images were added on 2026-12-25. Their codes all select their own
Energy, and all nine ship in `data/decks/`. The 38 cards written for them were
promoted the same day (`Round9PromotedCardTests`):

| Image | Deck | Energy |
| --- | --- | --- |
| hariyama-hala.jpg | `hariyama-hala` | Fighting (the code also selects Metal) |
| hitmonchan-ex.jpg | `hitmonchan-ex` | Fighting |
| jolteon-ex.jpg | `jolteon-ex` | Lightning |
| mega-absol-ex.jpg | `mega-absol-ex` | Darkness |
| mega-altaria-ex.jpg | `mega-altaria-ex` | Psychic |
| mega-blaziken-ex.jpg | `mega-blaziken-ex` | Fire |
| mega-gyarados-ex.jpg | `mega-gyarados-ex` | Water |
| mega-pinsir-ex.jpg | `mega-pinsir-ex` | Grass |
| melmetal-ex.jpg | `melmetal-ex` | Metal |

Ten more images were added on 2026-12-28. Their codes all select their own Energy.
All ten ship in `data/decks/`; the 14 cards that six of them were waiting for were
written, reviewed and promoted the next day (`Round10PromotedCardTests`):

| Image | Deck | Energy |
| --- | --- | --- |
| alolan-dugtrio-ex.jpg | `alolan-dugtrio-ex` | Metal |
| buzzwole-ex.jpg | `buzzwole-ex` | Grass |
| fighting-lycanroc-ex.jpg | `fighting-lycanroc-ex` | Fighting |
| flutter-mane-ex.jpg | `flutter-mane-ex` | Psychic |
| guzzlord-ex.jpg | `guzzlord-ex` | Darkness |
| iron-bundle-ex.jpg | `iron-bundle-ex` | Water |
| koraidon-ex.jpg | `koraidon-ex` | Fighting |
| miraidon-ex.jpg | `miraidon-ex` | Lightning |
| tapu-koko-ex.jpg | `tapu-koko-ex` | Lightning |
| terapagos-ex.jpg | `terapagos-ex` | Lightning, Psychic |

## Decoding and identity resolution

The [documented payload format](https://github.com/KevinGutowski/tcgp-deck-qr/blob/main/docs/format.md)
is Base64 encoding of counted groups of unsigned, big-endian 24-bit card
identities (Trainers first, Pokémon second), followed by counted Energy bytes.
Trainer identities include a 10,000,000 offset. Repeated identities are copies.
Selected Energy types become lower-case engine strings in their original order.

The game draws its deck QR codes as separate dots on a blue gradient, with
rounded finder marks and a deck-box icon in the centre. Ordinary scanners,
`jsqr` included, cannot read that, so the importer has its own reader for it:

- **Screenshots and other raster images.** The image is binarized (global Otsu,
  then a local threshold for busy full-screen captures) and split into connected
  components. The three finder marks are the hollow rings with a solid block at
  their centre that form a right-angled isosceles triangle. They give the
  orientation and an approximate QR size; the module grid is then fitted to the
  data dots themselves, because the game draws its finder marks slightly off the
  grid. Each module is sampled, the finder and timing patterns are redrawn, and
  `jsqr` decodes the result with QR error correction recovering the modules
  under the icon. Scale, aspect, rotation, JPEG/WebP compression and the
  surrounding phone UI do not matter. Conventional QR images are tried with
  `jsqr` directly first.
- **The supplied SVGs** are dotted version-9 codes with a `0 0 61 61` viewBox.
  Their vector modules are read directly.

Neither path guesses card data hidden by the icon: an unreadable code fails.
For a code these paths cannot read, use an external QR reader and pass its
Base64 text in a `.txt` file or with `--payload`:

```powershell
node tools/deck-codes/import-deck.mjs --payload "BASE64_FROM_QR_READER" --output data/decks/imported.json --name "Imported deck"
```

QR identities represent playable cards rather than a specific artwork.
`card-map.json` maps them to print IDs using image asset identities from
[flibustier's database](https://github.com/flibustier/pokemon-tcg-pocket-database).
For each identity, the first available printing in the sorted map is chosen.
Alternate artwork can therefore become its ordinary printing. Different playable
cards sharing a name are never substituted for one another.

Names come from the local engine files, avoiding punctuation mismatches such as
`X Speed` versus `X-Speed`, or curly versus straight apostrophes in
`Professor's Research`. Promo sets become the engine's `P-A`, `P-B`, or `P-C`.
The importer excludes top-level `review-needed` and `work-in-progress` folders,
just like `CardDatabase.FromDirectory`.

Malformed payloads, unknown identities, missing released cards, wrong card
categories, illegal copy counts and decks without a Basic Pokémon fail with a
nonzero exit status before JSON is written. There is no partial-deck fallback.
The engine remains responsible for validating effect definitions and running
games.

## Refresh the map and run tests

For a new set, download a new `dist/cards.json` snapshot from the database above
and rebuild the map. Its source URL and the input's SHA-256 are recorded in the
generated file. Card definitions must also exist in the engine's released pool.

```powershell
node tools/deck-codes/build-card-map.mjs path/to/cards.json
node --test tools/deck-codes/import-deck.test.mjs
```

The builder accepts a second argument for a separate output map; select that
file with `--card-map`. Dataset attribution and its license are in
[`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).

Tests cover all seven SVGs, a plain QR photo with no Energy selected
(`venusaur-ex-exeggutor-ex.jpg`, imported with `--energy`), and an unedited
in-game screenshot (`data/images/deck-codes/magnezone-darkrai-ex.png`, kept as a
reader sample; its deck is no longer shipped, so the expected JSON lives in
`examples/`; also checked shrunk,
enlarged, as JPEG and WebP, greyscale, tilted, sideways, stretched and inside a
simulated full-screen capture) against fixed payloads and expected JSON, Energy
selection, malformed data, unavailable cards, copy limits, Basic Pokémon,
mapping generation, UTF-8 output, working-directory independence and overwrite
protection.
