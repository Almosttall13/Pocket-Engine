# Assets, typography and reference device

Updated 2026-12-04 following owner direction. Paths below refer to the repository assets; no image files were altered during this inventory.

## First-playable appearance

Use simple solid type-colored backgrounds/frames with the supplied real card illustrations. Decorative Full and Board frame examples already exist in [the asset directory](../../data/images/assets); adoption of their styling is later work, not an asset-delivery blocker. Missing art remains a solid well with readable text.

| Resource | Existing input | Integration treatment |
| --- | --- | --- |
| Full frame examples | `asset-card-*.png`, generally 744x1039; experimental templates include 745x1040 | Reference only for this slice; do not render their baked sample numbers/rules as live data |
| Compact frame examples | `asset-card-border-{darkness,dragon,grass}.png` and `proposal-simplified-v1.png`, 744x634 | Reference for Board proportions; no assumption that every type already has a compact frame |
| Energy icons | `asset-energy-icons.jpg`, 736x329 | Supplied 2x5 sheet: Grass, Fire, Water, Lightning, Psychic / Fighting, Darkness, Metal, Colorless, Dragon. Create explicit semantic crop rectangles and verify ordering; never use enum ordinal order (Dragon/Colorless differ) |
| Conditions | `asset-status-{burn,confusion,paralysis,poison,sleep}.png`, 45-73 px square | All five named condition inputs exist; remove the old claim that Sleep/Burn/Confusion art is still missing |
| Card tags | `asset-tag-{ancient,future,promo}.png` | Existing optional resources; keep gameplay identity distinct from graphics |
| Tool/buff markers | No dedicated Tool/buff icon was identified in the supplied filenames | Draw a simple T tab and marker glyph with semantic inspection text until replaced |

The Energy sheet is JPEG with a light background, not a transparent atlas. Map/crop it deliberately and verify matte edges at phone sizes; do not assume drop-in transparent sprites. Derived atlas creation belongs to implementation and must preserve the original asset. Asset mapping and fallback remain explicit, not guessed from localized display names.

## Typography

| Role | Exact bundled face | Archive entry |
| --- | --- | --- |
| Pokémon names, attack names and ability names | Gill Sans Nova Heavy, normal width, weight 800 | gill-sans-nova.zip: gillsansnova_heavy.ttf |
| Attack/ability descriptions, rules and explanatory text | Gill Sans Nova Book, normal width, weight 400 | gill-sans-nova.zip: gillsansnova_book.ttf |
| HP and damage numbers; other displayed numeric values | Futura Heavy, supplied weight 900 | futura-heavy.zip: Futura Heavy/Futura Heavy.otf |
| Mixed prose/numeric display | Shape separate semantic runs | Preserve localized punctuation/signs/units; never derive gameplay from rendered strings |
| CJK | Deferred for first playable | No CJK font download, bundling or first-slice glyph gate |

**Update 2026-12-09 (owner decision).** The design faces are not stored in the repository. The client uses Gill Sans Nova Heavy/Book and Futura Heavy from a local font folder when present, and the bundled SIL Open Font License stand-ins (Inter ExtraBold, Inter Regular, Jost Black) when not; each role falls back on its own. Energy and type symbols are original drawn shapes stored as SVG path data in `energy-types.json`; the Energy JPEG sheet below is no longer used by the client.

Owner confirmed on 2026-12-04 that the fonts may be bundled. Record this as owner-supplied licensing/provenance, not a newly inferred license grant. Retain the archive notices, face hashes and exact files; do not modify embedding flags or apply synthetic bold. The Futura file identifies itself as Futura Medium/Bold in legacy naming and Futura/Heavy in typographic naming, so bind the exact resource rather than guessing a family name. Gill's selected faces are normal-width, not the Condensed/ExtraCondensed variants. Verify English/Spanish accents, punctuation, +, minus, multiplication, percentages and digits at 1x/1.5x. Typography selection and file availability are settled; rendering measurements are pending.
## Reference device and platform evidence

Owner confirmed Moto G Power (2022), Android 12. The exported protocol records 4 GB RAM and 720x1600; capture actual device density, font scale, OS build, ABI and renderer with each test run. Windows reference is the Windows 10 VM capped at 4 GB / 2 vCPUs. The 2 GB emulator is a memory/recreation test, not evidence of a physical 2 GB phone's GPU performance. Windows and Android gate this slice; Linux remains a later client target.

Pin compatible Avalonia/SkiaSharp/.NET/Android SDK versions at bootstrap and record the exact versions. Font selection, asset availability and platform requirements are not performance evidence.
