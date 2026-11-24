# Card localization importer

Fetch and import printed card names, attack/ability names and rules text from
[Centro Pokemon's public card JSON](https://tcgpocket.centropkmn.com/en_US).
Requires **Node.js 22 or newer**; no npm packages, browser, API key or Python install.

The importer supports the published sets represented by released cards in this
checkout, including C1, older expansions and promos. It discovers source catalog
paths rather than guessing folder names or translating card names to identify them.
`P-A`, `P-B`, `P-C` map to the source's `PROMO-A`, `PROMO-B`, `PROMO-C`.
Only existing released definitions are selected. It does not create missing
printings or import cards from `review-needed` / `work-in-progress`.

## C1 workflow

Run from the repository root. The default selection is C1 and Spanish/French.

```powershell
node tools/localization/localize-cards.mjs fetch --sets C1 --languages es fr
node tools/localization/localize-cards.mjs plan --sets C1 --languages es fr --equivalences tools/localization/c1-english-equivalences.json
```

`fetch` is the only command that accesses the network. It caches English and each
requested language, then writes `.work/fetch.json`. Existing responses are reused;
`fetch --refresh` deliberately replaces them. Requests are sequential, spaced at
least 300 ms apart, have a 30-second timeout, and retry transient failures at most
twice. Cache entries record the URL, retrieval time, SHA-256 and original JSON.
`plan` and `verify` are offline and reject corrupted or absent cache entries.

Read `.work/plan.json` before applying. It contains input file hashes, per-field
before/after values, source URLs and hashes, English wording exceptions, issues
and per-language coverage. Review the three narrowly scoped C1 equivalences in
`c1-english-equivalences.json`: the source explicitly names Sweet Honey for
Ribombee; Jigglypuff uses “any” for two recovery coins; Bewear ex uses “all” for two
heads. Each exception requires the exact local and source English plus the exact
card/field path. Changed wording fails again. English in the cards stays unchanged.
Omit `--equivalences` to get a strict report of these differences instead.

Apply a reviewed preview explicitly:

```powershell
node tools/localization/localize-cards.mjs apply --plan tools/localization/.work/plan.json
node tools/localization/localize-cards.mjs verify --sets C1 --languages es fr --equivalences tools/localization/c1-english-equivalences.json
```

Apply checks every input hash before writing anything, validates patch paths and
preserves canonical English, IDs, gameplay properties and unrequested languages.
Writes use temporary files and rename, with rollback of completed writes on an
ordinary write failure; this is not a crash-atomic multi-file transaction. Do not
edit the selected files concurrently with apply. Generate a fresh preview if any
input file changed. `verify` passes only when no issues or remaining patches exist.
A second preview after a successful import should propose no changes.

## Other sets and languages

```powershell
# Several sets; mixed-case set codes are accepted.
node tools/localization/localize-cards.mjs fetch --sets A1 A1a A2 P-A --languages es fr
node tools/localization/localize-cards.mjs plan --sets A1 A1a A2 P-A --languages es fr

# Every released set represented in the checkout; include all five languages.
node tools/localization/localize-cards.mjs fetch --all --languages es fr it de pt
node tools/localization/localize-cards.mjs plan --all --languages es fr it de pt --equivalences tools/localization/c1-english-equivalences.json

# Small source qualification batch, including older cards and promos.
node tools/localization/localize-cards.mjs fetch --all --cards A1-001 A1a-004 P-A-001 P-C-001 B1-109 C1-001 --languages es fr it de pt
```

| JSON locale | Source locale | Language |
| --- | --- | --- |
| `es` | `es_ES` | Spanish |
| `fr` | `fr_FR` | French |
| `it` | `it_IT` | Italian |
| `de` | `de_DE` | German |
| `pt` | `pt_BR` | Brazilian Portuguese |

No regional override catalogs are introduced. Source variants remain explicit
in the cached URLs. `--repo DIR`, `--cache DIR`, and `--out FILE` override paths;
relative paths resolve from the working directory. Cache and working reports
are ignored by Git. Keep the plan and its cache together for reproducibility.
Without `--all`, `--cards` narrows the selected sets (C1 by default).

## Matching, conflicts and coverage

Cards match by set and collector number. Source catalog locale, entity ID, name
and detail-file identity must agree. English name, category, Pokemon stats,
evolution, attack/ability counts, names, costs, damage and rules text are checked.
Energy tokens (`{Grass}` / `[G]`), whitespace and typographic quotation/minus
characters are normalized for comparison. Imported energy tokens use `[G]` etc.
The engine may encode a printed multiplier entirely in effects; an absent base
damage is allowed for such attacks only when effects exist and English rules
text also matches. Neither effects nor damage values are edited.

Printed field coverage includes a separate `displayName`, attack and ability
names/text, Trainer text and supported Stadium activation names. A damage-only
attack with no printed rule has no rules translation requirement. Missing local
English rules text can be added from a matched source. Fossils map the source's
Fossil category to the engine's Item/Pokemon representation after checking HP,
stage and retreat behavior. Their standard discard action gets the middle of the
source card's three printed sentences; its short action label uses authored UI
translations marked `authored-interface-label` in the preview. Unsupported custom
Trainer activation labels or Pokemon-shaped Trainer moves produce an explicit issue.
Engine prompts, options, chrome, narration, flavor text and artwork are outside
this importer. Different display names such as French Pokemon names do not replace
canonical `name` or `evolvesFrom` strings used by gameplay.

Blank source translations are missing, never English fill-ins. Identical names
across languages are valid when present in the language-specific source.
Nonblank existing translations are preserved when equivalent. Conflicting
translations require review; use `plan --replace-existing` to preview deliberate
replacement. `apply` refuses plans with issues unless `--allow-partial` explicitly
requests only the valid patches. Coverage lists unavailable cards separately;
an unavailable card is never counted as complete simply because its fields could
not be enumerated.

For another English wording difference, add an entry shaped like the C1 examples
to an equivalences file. Include a concrete reason after checking the card/effect.
Exceptions apply only to display-text matching, never identity or stat checks.
They do not constitute a translation review or a review-ledger acceptance.

## Repository integration and release limits

After reviewing an applied batch:

1. Use `dotnet run -c Release --project tools/ReviewCards -- sheet <IDs...>` to
   inspect the changed cards. A human reviewer records acceptance through
   `accept <IDs...> --by <reviewer>`; the importer never signs the ledger.
2. Regenerate `data/cards-desugared` with
   `dotnet run --project tools/DesugarCards -- data/cards data/cards-desugared`.
3. Run `node --test tools/localization/localize-cards.test.mjs` and the repository's
   .NET checks / `tools/ci.sh`. CI runs the offline importer tests on Windows/Linux.

The optional `CardDefinition.DisplayName` and matching schema field let imported
names load without changing canonical names. The client currently still reads
English: selecting localized display fields is separate presentation work.

**Translations currently change the full database content hash**, so applying a
batch can invalidate saved matches even with unchanged gameplay. Coordinate a
shipping batch with the accepted D4 gameplay-identity work; this importer does not
change recording formats or bypass compatibility verification. See
[the match-file contract](../../docs/client/architecture/contracts/07-match-files.md).

The source is an unofficial fan archive, and caching public data does not grant
redistribution rights. Retain provenance and review applicable reuse/attribution
terms before distributing imported text. No source images or artwork are fetched.

## Validation recorded during implementation

On 2026-11-23, fetching all 131 existing C1 cards in English/Spanish/French succeeded.
The offline preview with the three documented equivalences proposed 349 display
fields per language with zero unresolved issues. A six-card sample across A1,
A1a, Promo-A, Promo-C, B1 and C1 also matched in Spanish, French, Italian, German
and Brazilian Portuguese. This is source/mapping validation; translations still
need language review. It is not a claim of complete text coverage for every set.
