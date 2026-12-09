# Client vision: Pocket-Engine client

Status: draft for the owner. Written 2026-11-29; stack decided 2026-12-03 (section 14). Builds on the battlefield scene spec (Phase 4).

**2026-12-03 implementation update:** [first-playable scope](First%20playable%20scope.md), [shared interactions](interaction-table.md), [rendering/cache](rendering-and-cache-contract.md) and [assets/fonts](assets-and-fonts.md) supersede conflicting early recommendations below. First slice targets Windows and Moto G Power (2022)/Android 12, includes public future Energy via the supplied root patch, uses solid-color frames and supplied icons, and selects Gill Sans Nova Heavy/Book plus Futura Heavy. Linux, automatic durable recovery, online art delivery and expanded animation events are later work.

## 1. The vision in one paragraph

The engine is a headless, ruleset-driven rules engine that other apps connect to. The client should be the same kind of thing one layer up: **a data-driven game table that draws whatever the engine's current ruleset and card data describe, identically on phone, Windows and Linux.** Nothing on screen is hard-coded to the first ruleset (3 points, 20-card decks, 3 Bench slots, 10-card hand). Cards are built at run time from card JSON. The layout follows the real game closely, but every count in it is a variable.

## 2. What the engine already gives the client

From `architecture.md`: the engine is C#, one game per thread. A client reads `ViewFor(viewerId)` (a typed, viewer-filtered snapshot that serializes to JSON), `GenerateLegalActions` / `WouldAdmit` (what is offered), and `EventBus.GetLogFor(viewer)` (ordered, redacted events). Rules live in a `Ruleset`. Saves have a documented format. The client never decides legality and never sees the opponent's hidden zones. These boundaries do not change; they are why a thin, portable client is possible.

## 3. Principles

1. **Ruleset-driven, never literal.** The scene reads limits from the ruleset at game start (points to win, `hand.maxSize`, Bench size, Tool slots, deck size). A literal 3 or 10 in scene code is a bug.
2. **One scene definition, many form factors.** Layout is computed from a size budget, not drawn at one resolution. The opponent half stays the player half rotated 180 degrees (Tools excepted).
3. **Cards are composed, not stored.** Frame, art, text and icons are assembled from JSON at run time and cached.
4. **Touch is the baseline.** Every interaction works with a finger. Hover, right-click and keyboard are enhancements.
5. **Same behavior everywhere.** Platform differences live in a thin shell (window, input, storage, app lifecycle). Scene and App layers are shared.
6. **Same boundaries as before.** Engine owns state and legality; App owns offers and tokens; the scene draws and hit-tests.

## 4. Mobile first: recommendation

**Yes, as a design constraint; no, as a ship order.** The reference board is already portrait, so a phone is the natural target. Designing for a thumb and a small screen first makes the desktop version a generous version of the same thing, whereas the reverse makes phones a cramped afterthought. But Windows can still be the first thing built and played, because iteration is fastest there, provided the stack (section 7) runs on all targets from day one.

What mobile-first changes in what we already decided:

| Desktop idea | Mobile-first version |
| --- | --- |
| Hover preview | Press and hold (about 0.3 s) opens the same preview; hover is the desktop mapping of the same "inspect" gesture |
| Left and right side panels | Drawers or bottom sheets by default on phones; side panels appear only when the window is wide enough |
| Small drag thresholds | Shared 48 dp standalone targets, 6 logical px mouse / 10 dp touch drag thresholds, and 300 ms hover/hold; tap-source then tap-target is an alternative to drag |
| Fixed 3:4 stage | Width-driven stage with flexible height. A phone is taller than 3:4 (about 9:19.5), so the extra height goes to the hand, the choice prompt and the move list, not to stretched cards |
| End Turn right of the axis | Must be reachable by the thumb and clear of system gesture areas and notches (safe areas) |
| Window resize | Rotation and split-screen; phones start portrait-only, landscape deferred |

## 5. Cards composed at run time

Sizes in play: full frame 745 x 1040 (ratio 0.72), art 616 x 384 (1.60), simplified frame 745 x 635 (1.17).

**Layers:** frame template (by card kind and Energy type) + art + text from JSON (name, HP, attacks and costs, ability, Weakness, Retreat, set number) + Energy and status icons from a shared atlas. Text is drawn as vector or distance-field text so it scales and localizes for free.

**Three render tiers:**

| Tier | Used for | Frame |
| --- | --- | --- |
| Full | Inspection overlay | 745 x 1040, all text |
| Board | Active, Bench, Stadium | Simplified 745 x 635: art, name, HP, Energy icons, status and Tool markers only |
| Mini | Hand fan, piles, opponent backs | Art crop or back, name if it fits |

**Why the simplified frame earns its place.** On the 600 px reference stage a Bench slot is about 72 px wide. A full frame there is about 100 px tall; the simplified frame is about 61 px, saving roughly 39 px per row. At 72 px wide no text is legible anyway, so the board never needs the full frame. That saved height is what makes 4 or 5 Bench slots, more Tool icons or an Energy row possible.

**Cost and benefit.** Art-only storage is about 3.3 times fewer pixels per card than a full image (236,544 against 774,800) before compression. Cache static art/frame rasters at actual device sizes, shape text separately at readable logical sizes, and prioritize currently authorized visible cards. Do not precompose private opponent-deck identities in Scene or require every source-size image to fit in memory.

**Risks to design for:** long ability text and localization overflowing a fixed frame (needs shrink-to-fit and a cap); first-draw hitches on low-end phones; special rarities (foil, full-art, holo) that need shader layers, which we defer.

**Where the data lives.** Card JSON carries game data. A separate client presentation file should map a card to its frame template and art path, so presentation never leaks into engine card data. Open question: does the engine's card database already carry art references?

## 6. Variable rules and how the layout answers

| Variable | Default | Layout response |
| --- | --- | --- |
| Points to win | 3 | Pips up to about 5; beyond that a number ("4 / 8") |
| Bench slots | 3 | Evenly spaced up to 5 using the Board tier; beyond that shrink, then two rows or scroll |
| Hand size (`hand.maxSize`) | 10 | Fan overlap increases with count; beyond about 12 the hand scrolls |
| Deck size | 20 | Only a count; no per-card visuals |
| Tools per Pokémon | 1 | Stack of icons down the screen-left edge of the slot; 3 or more collapse to "+n", tap to list |
| Attached Energy | any | Icon row wraps; past a limit it switches to per-type counts |

**Proof by test:** keep a "stress ruleset" gallery (for example 6 Bench slots, 15-card hand, 8 points, 4 Tools) that renders the scene in every release. If it overflows, the build notices.

## 7. Cross-platform

Split Windows into shared **Scene** (layout, drawing, hit testing) and thin **Platform shell** (window, input mapping, storage paths, lifecycle, safe areas). App projects rendering DTOs; Scene does not consume engine CardView/JSON. The slice synchronizes after background/resume and explicitly handles a lost session. Durable automatic save/recovery is later work; the shared table forbids pretending an in-memory session survived process loss.

The engine is C#, so the shortlist is stacks that run C# well on Windows, Linux, Android and iOS, plus stacks that need a bridge. The stack is decided (2026-12-03): Avalonia with SkiaSharp custom rendering for the board and cards (section 14).

| Option | Strength | Check before committing |
| --- | --- | --- |
| Unity | C# native, mature mobile and desktop | Licensing and runtime terms; heavy for a 2D card table |
| Godot 4 with C# | Light, 2D-friendly, open source | State of C# export on iOS and Android in the version we would use |
| Avalonia | C# UI on Windows, Linux, macOS, Android, iOS | Custom-drawn scene performance, animation tooling |
| Flutter or web (PWA) | Strong cross-platform UI | Needs a bridge: engine as a service or compiled to WebAssembly; adds a boundary to test |

**Stack decision (2026-12-03).** Avalonia with SkiaSharp custom rendering for board/card visuals. No spike was run. Reuse portable controller/presentation layers, extending typed metadata/adapters; no direct engine input in Scene. Required future Energy is supplied by the separate Engine patch. The packet's decision record supersedes the Windows-only non-goal for this migration; active repository contracts still need coordinated adoption.

## 8. Open questions

**Decided 2026-11-29**

1. Mobile first is the design constraint. Phones are portrait-only at first.
2. Device floor: Windows 10 on an i3 with 4 GB, and a Redmi 9A or Galaxy A01 class phone (section 10).
3. Concede is held by the engine until a pending choice resolves, and a confirmed concede waits for the displayed state (scene spec).
4. Game input is gated until the displayed state reaches the truth; the watchdog is accepted (scene spec, section 9).
5. Board tier: the 745 x 635 frame without attack rows; scale the frame, not essential text; attack cost, name and damage appear when needed; name top-left and HP beside the type icon (section 12).
6. Attached Energy on the bottom edge of the card; Tools in a tab outside the left edge (wireframe F).
7. Offline approach accepted (section 13). A desktop Active-card variant with attack rows is liked and deferred.
8. Phone artwork target of 16 MiB accepted as provisional; Avalonia enforcement is not implemented yet. Existing Windows 64 MiB enforcement is an implementation reference, not proof of new-renderer behavior.
9. Reference device: Moto G Power (2022), owner-confirmed Android 12.
10. Stack: Avalonia with SkiaSharp custom rendering for card visuals, decided 2026-12-03 without a spike (section 14). Accessibility is dropped from scope for now.

**Still open**

1. Stack decision record is supplied as decision-record-client-stack.md; active repository contracts still need migration before client bootstrap. The stack itself is decided.
2. Per-card art budget: approve the proposal in section 15.
3. Memory testing on an emulator capped at 2 GB, because the one real phone has 4 GB (section 10).

## 9. Next steps

1. Approve the minimum window rules and the art plan.
2. Redraw wireframes B to D mobile-first.
3. Measure `/data/images/` (file count, total size by format) to size the art plan.
4. Build the first playable on Avalonia and SkiaSharp, then run the acceptance checks in section 14 on the floor devices.
5. Implement the supplied composition, cache and shared-interaction specifications; their existence is no longer an open drafting task.

## 10. Device floor and testing

The floor is Windows 10 on an i3 with 4 GB, and a Redmi 9A or Galaxy A01 class phone. As I recall, both phones have 720-pixel-wide screens (about 360 dp) and commonly 2 GB of RAM; check this against the real spec sheets.

- **Memory comes first, not CPU.** A full 745 x 1040 card is 3.1 MB as a 32-bit texture. A Board-tier card at phone size is under 0.1 MB. Decoded art at 616 x 384 is about 0.95 MB, so 40 cards in play at source size would be about 38 MB. Rules: at most one Full-tier texture alive at a time, and decode art at the size the tier needs, never at source size.
- **Starting budgets to confirm on the first playable** (my proposals, not measurements): 30 fps while dragging on the phones, a cold start of a few seconds, a texture budget of tens of MB.
- **Emulators** are good for screen size, density, safe areas and RAM caps (for example an Android emulator at 720 x 1600, 320 dpi, 2 GB). They cannot reproduce a weak GPU or heat, so read their frame times as optimistic. A Windows 10 VM capped to 2 cores and 4 GB approximates the i3 for memory and CPU but is pessimistic for graphics.
- **Recommendation:** add one used, floor-class phone as the performance reference and use emulators for everything else. Without it, "runs on a Redmi 9A" is a guess.

**Reference device (2026-11-29).** The Moto G Power (2022) has a MediaTek Helio G37, 4 GB of RAM and a 720 x 1600 screen ([GSMArena](<https://m.gsmarena.com/motorola_moto_g_power_(2022)-11211.php>)). Its screen matches the floor phones and its chip is in the same low-end class (from memory). Its 4 GB is about double the 2 GB I expect on the floor phones. Use it for frame time and touch feel, and test memory on an emulator capped at 2 GB.

## 11. Card art storage

`/data/images/` holds art as both PNG and WebP. Ideas, from least to most effort:

1. **Ship one format per target.** Keep PNG as the master outside the build and ship WebP only. Shipping both stores every image twice; measure the saving first. *Built (2026-12-09): the client reads only WebP; `clients/tools/Test-Artwork.ps1` enforces the 128 KB cap below and `Export-Artwork.ps1` stages WebP only. New WebP files are lossy at quality 80.*
2. **Lossy WebP for shipped art.** Illustrations often compress far below lossless PNG with little visible loss. Check a sample by eye before adopting. Avoid AVIF on the floor devices: smaller files, but slower decoding.
3. **Pre-sized variants built at publish time:** full (616 x 384), half (308 x 192) and a thumbnail. Each tier loads the smallest one that fits, so a weak phone never downscales at run time.
4. **A thumbnail atlas per set** for the Mini tier and the hand: one file, fewer reads and draw calls.
5. **Load on demand.** Ship a starter set and fetch the rest by set, deck art first (the deck lists are known at game start), cached on disk with a hash manifest so only changed files download. This needs a decision on offline play.
6. **Deduplicate by hash** in the manifest when cards share art.

First step: count the files and total size by format, then size the plan from those numbers.

## 12. Board-tier frame: recommendation

Use the 745 x 635 frame without attack rows (mock-up v1) as the Board tier, and show attack information as live UI instead of printed text.

- **Frame text cannot be read on a phone board.** A phone Bench slot is about 65 dp wide, so the frame scales to about 0.09. Printed attack text roughly 35 px tall comes out near 3 dp. It would need a slot about 200 dp wide to reach 10 dp, wider than any phone board slot (the Active slot at 22% of 360 dp is about 79 dp). Printing attacks on the Board tier costs height and buys no legibility.
- **Height per row at 65 dp wide:** v1 is 55 dp, v2 (about 745 x 880) is 77 dp, the full frame is 91 dp. v1 saves about 36 dp (39%); v2 saves about 14 dp (15%).
- **Scale the frame, not the essential text.** Name, HP, attached Energy, damage counters and status draw as overlays at a fixed legible size (about 10 to 12 sp), independent of the frame scale.
- **Attack cost, name and damage appear when needed:** in the attack list of the move sheet (built from the engine's offers and drawn as UI at full size) and in inspection. That keeps v2's information where it can be read.
- **Energy on the bottom edge; Tools in a tab outside the left edge.** Owner decision 2026-11-29: attached Energy icons sit at the bottom of the card, straddling its lower edge to save margin, and no longer use the weakness and retreat bar. The Tool marker is wireframe E option 3, a tab outside the left edge that stacks down the edge for several Tools. It needs about 10 dp of gap beside each slot and about 4 dp of height below the row; wireframe F shows both.
- **Gap in both mock-ups:** neither shows where name and HP go. Proposal: name in the top-left pill, shortened with an ellipsis if needed, and HP as a badge beside the type icon.
- **Later option:** v2 can return as a desktop Active-card variant if that slot reaches about 200 dp. It is a second template to maintain, so leave it until the first playable is in use.

## 13. Offline play and the art manifest

- **Offline works by design.** Composition is local, so rendering needs no network. A game needs on the device: frame templates and icons (few and small), the ruleset, card JSON, and art for the cards in play (at most 40 distinct cards with two 20-card decks).
- **Missing art degrades gracefully.** A card without its art still renders from frame and text, so the game stays playable and the art fills in when it arrives.
- **Prefetch saved decks while online.** After that those decks play offline, and saves resume through the existing save format.
- **The stale hash.** One hash over all cards changes on every edit, so it is almost always stale. Use three levels: a top hash (did anything change?), a hash per set, and a hash per card. Name art files by content hash so a cached file is never stale and never downloaded twice; only the small manifest changes. The client requests only the cards in the decks being played. Offline, use cached art even if the manifest is out of date and refresh later. In development, a switch that bypasses the cache avoids chasing stale files.
- **The 64 MiB cap.** The repo (decision D6, \`docs/client/architecture/\`) defines the 64 MiB as accounted artwork pixels per client instance, not the whole process; the runtime and native graphics are separate. The Windows client measures 38.80 MiB accounted and 52.8 to 57.7 MiB process private at its peaks, and the existing Windows 64 MiB cap is enforced; Avalonia and Android enforcement remain implementation work. The tiered design should need far less: 40 Board-tier cards at phone size are about 2.3 MB and one Full-tier inspection texture about 2.9 MB, so a phone artwork target of 16 MiB looks sufficient and leaves room for the runtime. The first playable should confirm this. D6's accepted degradation policy (text placeholders under pressure) already matches the missing-art fallback above.

## 14. Stack decision and trade-offs

**Decision (2026-12-03): Avalonia with SkiaSharp custom rendering for the card and board visuals.** The owner chose it after further investigation and without running the spike in the stack spike protocol; the owner is confident it meets the use case. Avalonia supplies the window, panels, menus, dialogs, text input and platform hosts. The board and the composed cards are drawn on a SkiaSharp canvas, so a card looks the same on every platform. The options below are kept as the record of what was weighed.

**Consequences and what is still unverified.** The first playable doubles as the test.

- Check the current Android and iOS support and the renderer in the Avalonia version chosen before depending on them. The comparison below was written on 2026-11-29 and notes that version 12 rebuilt its renderer.
- iOS needs a Mac to build and sign, and none is on hand. iOS is deferred; Windows, Linux and Android come first.
- Accessibility is out of scope for now. A custom-drawn board has no free UI Automation or TalkBack tree, so the cost is deferred, not removed.
- Replacing WinForms is a stated non-goal of the Windows roadmap, so a decision record must be added to the repo's decision register. A draft is in the Project as `claude/decision-record-client-stack.md`.
- Run beside WinForms until the explicit prepared-turn slice passes; the owner then retires WinForms. This does not require full-feature/manual parity and deliberately reduces initial workflows. Preserve historical WinForms evidence without crediting it to Avalonia.

**What holds the Windows client back is the view layer, not hand-rolling.** WinForms and GDI+ run only on Windows, so they cannot reach Android, iOS or Linux. The repo also records Windows-specific costs: GDI handle growth under mixed DPI (inspector windows rising from 55 to 131 handles, then plateauing after collection) and CPU-drawn bitmaps. The valuable part is already portable: the controller and presentation layers run without WinForms (D7, D14). A new stack replaces only the view: drawing, hit testing, input, text, window and lifecycle.

| Option | What you gain | What you give up |
| --- | --- | --- |
| Keep WinForms, add a separate mobile view later | No migration risk; Windows ships on the current path | Layout, card composition and hit testing built twice and likely to drift; no Linux; breaks "same behavior everywhere" |
| Own scene on SkiaSharp, with a thin host per platform | The hand-rolled approach with one small dependency; identical card pixels everywhere; GPU backends (OpenGL, Metal, Vulkan) available | You write each host: window, touch, text input, lifecycle, packaging. SkiaSharp is a drawing API, not a UI framework |
| Avalonia | One framework for Windows, macOS, Linux, iOS, Android and WebAssembly; ready-made controls for panels, menus, dialogs and text input | A larger dependency and learning curve; the board is still custom-drawn; version 12 rebuilt its renderer, so expect churn; footprint on a 2 GB phone is unmeasured |
| Godot 4 with C# | Input, animation, shaders (for foil effects), audio and an export pipeline included | C# export to Android and iOS was Experimental in 4.2 (January 2024; check the current version); the engine owns the main loop and adds its own memory baseline; a different programming model |
| Unity | Mature mobile support, C# | Heavy for a 2D card table on 2 GB phones; licensing and runtime terms to review |
| Flutter or web | Strong UI tooling | Needs a bridge to the C# engine and a rewrite of the portable layers; adds a boundary to test |

**What any custom-drawn canvas costs.** Standard WinForms controls give screen readers a UI Automation tree for free. A board drawn on a canvas does not, so the accessible-decision requirement means building that tree by hand on every option except WinForms. Accessibility is dropped for now (2026-12-03), so this cost is deferred, not removed.

**Superseded lean.** Before the decision the lean was a SkiaSharp scene, with Avalonia as the alternative if hosts and non-board screens were not to be hand-written. The decision takes both: Avalonia for hosts and ordinary screens, SkiaSharp for the board and cards. Godot is not chosen; it would matter only if animation and foil shaders became a priority.

**Acceptance checks on the first playable (replacing the spike gates).** Measure on the Moto G Power, a Windows 10 VM capped at 4 GB and a 2 GB emulator: idle and in-match memory; frame time while dragging; cold start; text quality; effort in days to get drag, press-and-hold and a drawer working; package size; and whether CI can build each target. The thresholds proposed in the spike protocol still stand as proposals until the owner approves them. If a check fails on a floor device, revisit this decision rather than lower the threshold silently.

Sources: [Godot C# platform state](https://godotengine.org/article/platform-state-in-csharp-for-godot-4-2/), [SkiaSharp](https://mono.github.io/SkiaSharp/), [Avalonia](https://avaloniaui.net/avalonia), [GSMArena, Moto G Power (2022)](<https://m.gsmarena.com/motorola_moto_g_power_(2022)-11211.php>), and the repo's `docs/client/architecture/` files.

## 15. Art measurement plan

This was not documented before: "measure C1 first" was my shorthand, not a plan. The purpose is to size shipped and on-device art for all 3,879 cards and to set a per-card budget that catches growth early.

**Historical draft measurements of `data/images` (reported 2026-11-29)**

Current 2026-12-03 checkout inventory: artwork.json has 158 entries, including 131 C1; png/ has 162 PNG files at 616x384; webp/ has 156 files, largest 123,150 bytes. Counts describe this checkout, not complete identity/attribution coverage or runtime memory. The original 60-entry sample below is retained as historical input for its size projection; remeasure before using that projection for packaging.

| Item | Result |
| --- | --- |
| Manifest entries | 60 (33 from C1, 27 from other sets), 1.5% of 3,879 |
| Image size | All 616 x 384 |
| PNG | 60 files, average 393 KB, largest 589 KB |
| WebP | 151 files, median 39 KB, 90th percentile 61 KB, largest 120 KB |
| Same card in both formats | 54 pairs: PNG 21,083 KB, WebP 2,087 KB, about 10 times smaller |
| PNG only | 6 cards |

The historical WebP/manifest count mismatch is not a current 60-entry backlog. Reconcile the current manifest and file identities during asset integration.

**Projection for 3,879 cards, one 616 x 384 image each** (an upper bound if alternate cards share art)

| Format | Per card | Total |
| --- | --- | --- |
| PNG | 393 KB average | about 1.45 GB |
| WebP | 42 KB average | about 159 MB |
| WebP | 61 KB (90th percentile) | about 231 MB |

**What to measure, and how**

1. **Shipped bytes per card.** A script over `artwork.json` reports median, 90th percentile and largest per set. Run it in CI so growth shows up.
2. **Visual quality.** For about 20 cards across sets, compare WebP at two or three quality settings with the PNG master, by eye and with a similarity score. Pick the lowest setting with no visible loss.
3. **Decode time and memory per card** on the Moto G Power and a Windows 10 VM, at full size and half size: median and 95th percentile milliseconds, and decoded bytes. This is part of the first playable's acceptance checks; the existing image-memory ledger covers Windows.
4. **Coverage.** The share of the 3,879 cards that have art. Cards without art render with the placeholder, so this is the art backlog, not a failure.

**Proposed budget (for approval):** a hard cap of 128 KB per WebP file (the current largest is 120 KB) and a target median of 40 KB or less. Pre-sized variants are derived at build time. The total shipped target is set after the first playable, and if about 150 MB is too large to install, art loads on demand.

**Caveat:** 60 cards are not representative of 3,879. Full-art and special-rarity cards may be larger, so re-run the script as sets are added.

**2026-12-04 status:** Energy Preview is merged at 8dc56f5 / PR #40; use pocket-v4 and the Presentation Preview field. Concede and expanded events are separately owned work, not verified here. Names use Gill Sans Nova Heavy, prose Book and HP/damage Futura Heavy; supplied font archives are owner-authorized for bundling. CJK is deferred. Process-loss fixture restart and the normal-art versus pressure-fallback rule are approved. First-playable scope and the asset inventory take precedence over historical statements above.
