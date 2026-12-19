# Card composition spec

Dec 3, 2026 · @JOHN EGBERT. Updated after owner review. [Rendering/cache](rendering-and-cache-contract.md), [shared interactions](interaction-table.md) and [assets/fonts](assets-and-fonts.md) are the engineering authorities for their subjects.

## 1. Scope and inputs

This spec defines how the client draws a card at runtime from data, with no per-card image. It covers the Full, Board, Mini and Back tiers, the layers, fit and overflow rules, card states and the memory budget. It does not cover animation, foil or holo shaders (deferred), or battlefield positioning (see the scene spec).

**Inputs.** App projects immutable rendering DTOs into `PocketEngine.Presentation`. Scene consumes those DTOs, client templates and authorized artwork resources, never engine `CardView` or engine JSON/effect graphs directly. The source information App projects is:

- The card definition JSON: `id, name, cardType, displayName{lang}`; for Pokémon `pokemon{stage, evolvesFrom, hp, types, weakness, retreatCost, attacks[{id, name{lang}, cost, damage, effects, text{lang}}], abilities}`; for Trainers the `trainer` block.
- Viewer-authorized live card information: instance/definition identity, effective HP/damage, attached Energy, typed Tool identities, conditions, evolution-stack count and effect markers/sources. Executable rows map to current ActionIds/tokens separately from printed display text.
- The art file for the definition key, if one exists (616x384 WebP).

**Historical corpus measurements** (sample reported by the original draft: 883 cards, including 578 Pokémon and 305 Trainers; Basic 316, Stage 1 199, Stage 2 63; 10 Energy types). These are sample observations, not limits. Regenerate the fit sample from the current released catalog rather than treating this snapshot as runtime capacity:

- Names: median 8 characters, 95th percentile 12 (en) and 14 (es). Longest are Trainer Tools, 30 characters (en) and 41 (es).
- At most 2 attacks, at most 5 Energy symbols in a cost, retreat cost at most 4.
- Attack and ability text runs to about 240 characters (fr, de are the longest). Text must therefore fit by rule, not by assumption.

## 2. Layers and render pipeline

A card is composed bottom to top:

1. **Frame template**, chosen by kind/stage/Trainer category and Energy type color. The first playable uses solid-color geometry; supplied decorative frames remain references.
2. **Art**, clipped to the art window. Missing art leaves the frame's plain art well.
3. **Text** from App-projected display data: name, HP, stage label, attack names, cost, damage, effect text, ability, weakness and retreat. Pokémon/attack/ability names use Gill Sans Nova Heavy; descriptions/rules/explanations use Book; HP/damage and other numeric runs use Futura Heavy.
4. **Icons** from supplied semantic resources: Energy sheet crops, five condition images and drawn Tool/buff placeholders. See the asset inventory; the current Energy JPEG is not already a transparent atlas.
5. **State overlay** (glow, selection, target, disabled). Drawn after the cached card, never baked into it.

**Pipeline.** Cache static frame/art rasters by content/template/tier and actual physical-size buckets. Cache shaped text separately by display content, logical width, locale, font identity, text scale and theme. Worker decode/composition is bounded and never started inside paint. Draw text at its logical readable size and overlay live HP, attached Energy, Tools, conditions, markers and action state. A hit or attach never forces art recomposition. Exact keys, ownership, queues and reservations are defined in rendering-and-cache-contract.

**Rules.** Template rectangles and font roles are data; the layout algorithm handles size/locale overflow without card-specific rules. Unknown decorative templates use a neutral frame and complete inspectable description. Golden comparisons use identical bundled fonts and a declared raster tolerance, rather than promising exact platform pixel identity.

## 3. Tiers

| Tier | Size | Used for | Content |
| --- | --- | --- | --- |
| Full | 745x1040 | Inspection, hover preview, deck view | All layers, all attacks, abilities, weakness, retreat |
| Board | 745x635 | Active, Bench, anything on the mat | Simplified frame, no attack rows. Name pill, HP badge, art, attached Energy, Tool tab |
| Mini | About 1/4 of Board | Hand, piles, pick trays, discard | Art, name, type; Energy cost only if there is room |
| Back | Same as Mini | Opponent hand, deck, face-down setup Active | One shared bitmap, no per-card data |

**Art** is the same 616x384 file in every tier. The Full and Board tiers show it at its native aspect; Mini crops to the centre.

**Scaling.** Tier dimensions are design-coordinate aspect ratios. Request the actual logical artwork bounds and convert to device pixels once, rounding raster allocations to 16-pixel buckets with a 2048-pixel dimension cap. Do not use the former four fixed scales or bake essential text into a reduced image. The cache contract specifies native-art limits, padding, reflow and target-size tests.

## 4. Board tier layout

This is the layout approved on wireframe F.

- **Name** sits in a pill at the top-left. **HP** is a badge beside the type icon, showing remaining HP (`MaxHp` minus `Damage`), not the printed number. When `MaxHp` differs from the definition, the badge uses a changed colour.
- **Attached Energy** straddles the bottom edge: half on the card, half below, overlapping left to right.
- **Tools** (updated 2026-12-18, owner): the first Tool's art in the Tool frame, over the card's lower left edge and about 16% of the card's width outside it, with no name; a +X badge at its bottom right counts X more Tools. It stays on the screen's left for both players (the opponent's board is rotated 180°, the marker is not). The evolution count is no longer drawn on the board card.
- **Marker.** A buff or debuff marker sits under HP; condition markers stack below it. Under the standard rules the Bench has no conditions; consume the published state rather than implementing a separate condition-legality rule in Scene. Bench markers sit inside the corner to preserve Tool spacing.
- **Essential text** (name, HP, damage taken, Energy count) stays at 10 to 12 sp at the smallest supported window (360x640 dp). Nothing essential is smaller.
- **Damage** is shown as a number on the card face, in the same place for both players.

The opponent's side is the same card rotated 180° as a whole, with one exception: text and icon glyphs are drawn upright by the scene, so the opponent's name pill is the only place a rotated card needs a second draw path.

## 5. Fit and overflow rules

Every rule below is a function of the data, so it is the same on every platform.

- **Name.** Fit within the template, then ellipsize without crossing the text floor. Never wrap in Board; Full may wrap to two lines. Inspection exposes the complete name.
- **Attack and ability text.** Full tier only. More opens complete scrollable details at the user's text scale; it does not recursively reopen Full at a larger scale. All enabled controls remain reachable at 1.5x. Historical maximum text length is a stress sample, not a data limit.
- **Energy cost** (up to 5 symbols): one row, symbols overlap if needed. Above 5, switch to a count.
- **Attached Energy on Board tier.** Up to 6 symbols overlapping on the bottom edge; beyond that switch to one symbol per type with a count ("Fire x4"). The scene may pass a narrower width on small windows and the same switch applies.
- **Tools.** The first two get a tab each; a third or more collapses into a single tab with "+n". Tapping lists them. Stress case: 4 Tools.
- **Evolution stack** (`Under`): shows only the top card. A small "n" count appears when more than one card is underneath.
- **Missing art.** Draw the frame and text, and a flat type-coloured well. No placeholder image, no error.
- **Missing language string.** Fall back to `en`, then to the `name` field. Never show a key.
- **Text scale.** A 1.5x user text scale applies to Full tier text and to Board essentials; the Board tier then drops the HP badge's icon and keeps the number.
- **CJK.** Deferred from the first playable. Its font fallback and line-breaking checks return in a later language milestone; English and Spanish remain required.

## 6. Card states

States are overlays on the cached bitmap. They never change layout or size.

| State | Look | Notes |
| --- | --- | --- |
| Normal | None |  |
| Hover (Windows) | Read-only preview after 300 ms; no animated lift in this slice | Touch uses the shared 300 ms hold and two-hold hand rule |
| Actionable | Glow ring | One glow colour in the first playable; a second colour is deferred |
| Selected | Brighter ring and lift | One selection at a time |
| Parked | Unsubmitted targeting card at the stage edge | Backdrop tap cancels the draft; eligible-target tap validates/submits. Required engine choices are not cancellable this way |
| Eligible target | Ring on each legal target |  |
| Disabled | 60% opacity, no ring | Legal cards stay in place; nothing is hidden |
| Knocked out | Later stack feedback as in the scene spec | Animation and expanded events are deferred |

The ring colour, width and lift are theme tokens, so one change restyles every tier. The overlay is always drawn by the scene, not by the card, so hit testing and drawing agree.

## 7. Cache, memory and decode budget

- **Decoded art** is the big cost: a 616x384 image is about 0.9 MiB as 4 bytes per pixel. Art is accounted as pixels, per decision D6.
- **Limits.** Phone: 16 MiB of art (provisional). Windows: 64 MiB (D6). The cap counts accounted artwork pixels, not whole-process memory.
- **Eviction.** One shared ledger with pre-allocation reservations and unleased LRU eviction. Android unleased-cache target is 4 MiB inside its 16 MiB total; Windows is 16 MiB inside 64 MiB. Shared immutable leased rasters are charged once and remain alive through render completion. If visible work cannot reserve memory, preserve frame/text and return explicit budget denial instead of exceeding the cap.
- **Prefetch** authorized visible/inspectable cards only, on a single bounded worker with at most 32 queued unique raster requests. No private-deck identities reach Scene and no intro is required to hide loading.
- **Compressed art budget.** The earlier 128 KB cap / 40 KB median remains a proposed asset-publishing target, separate from runtime pixel accounting; it is not silently approved by the cache design.
- **Decode** on a worker thread, never on the UI thread. A draw that misses the cache draws the frame and text first and the art when it arrives, so a stall cannot freeze a frame.
- **Phone check.** Survive 5 minutes of play on a 2 GB emulator with the cap held. The numbers are the provisional thresholds from the spike protocol, now acceptance checks on the first playable.

## 8. Tests and open items

**Tests**

- **Golden images.** Render a fixed set of cards in each tier and compare pixels, with a small tolerance for platform font differences. The set includes Basic, Stage 2, Trainer, Tool, missing art, the longest name in each language and a 240-character attack text.
- **Stress gallery.** A ruleset gallery with 6 Bench slots, a 15-card hand, 8 points and 4 Tools on one card, at 360x640 dp and at the Windows maximum.
- **Cache test.** Run a scripted match and assert the art cap is never exceeded.
- **Fit test.** First playable checks the released catalog in English and Spanish at 1x/1.5x, including long names/prose and accents. Other language/script gates, including CJK, are deferred; historical corpus measurements are not hard limits.
- **Rotation test.** The opponent side matches the player's side rotated 180°, apart from upright glyphs.

**Open items**

- Solid-color frames are the approved initial treatment. Explicit Energy/condition mappings, Tool tabs and effect/evolution counts pass the A3 gallery and phone readability review. Decorative frames remain later work.
- Exact font files are supplied in the root archives and owner-authorized for bundling. Use normal-width Gill Sans Nova Heavy/Book and Futura Heavy per the asset inventory; CJK fallback is deferred.
- Final Mini tier size depends on the hand wireframe at 15 cards.
- The 16 MiB phone cap is provisional until measured on the Moto G Power (2022).
- Foil, holo and shader layers are deferred.
