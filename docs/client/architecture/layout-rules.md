# Layout rules and size classes (Milestone 5 L0)

**Status:** Accepted by the owner on 2026-12-21, by merging PR 117. This is the result of L0 of [Milestone 5](../roadmap/milestone-5-responsive-layout.md).

These are the exact breakpoints and rules the layout is built to (L1, L3, L4) and tested against (L2). Every size is in dp of the **usable area**: the window without the system bars and display cutouts. On the Moto G Power with three-button navigation that is about 360 × 720, not the panel's 360 × 800.

## Breakpoints

Two independent questions decide a layout. Neither asks what kind of device it is, so a desktop window and a tablet of one size look the same.

| Question | Measure | Result |
| --- | --- | --- |
| Which form? | Usable width ÷ height, below 0.5625 (9:16) | `tall` |
| | 0.5625 and above | `portrait` |
| Which scale? | Usable width below 600 | Phone scale |
| | 600 and above | Large scale: the text and plate rule below applies |

| Class | Form | Scale | Reference size |
| --- | --- | --- | --- |
| Tall phone | `tall` | Phone | 360 × 720 |
| Phone | `portrait` | Phone | 360 × 640 |
| Tablet | `portrait` | Large | 800 × 1280 |
| Desktop window | Whichever its shape gives | Whichever its width gives | 720 × 960 (3:4, the widest shape allowed) |

- **Range.** 0.42 to 0.75. Outside it the table is laid out at the nearest limit and centred.
- **The form follows the usable area, not the stage.** The stage is what is left above the hand, so its shape depends on the hand, which the form decides.
- **No jump at 0.5625.** At exactly 9:16 the two forms place everything the same. `tall` only shares out the height beyond 16:9, so a window dragged across the breakpoint changes smoothly.
- **Drawers at every size.** The 220 dp side docks open only in a window that is wider than it is high and at least 900 dp wide.
- **A desktop window stays in the range.** It opens at 9:16, at most 85% of the screen's height and at most 720 × 1280. While it is resized its height is the player's and its width is held between 0.42 and 0.75 of it, never under 360 × 640. It cannot be maximized. The range is `table.json`'s (`PortraitWindow` in Client.Core).
- **A resize only lays out.** Whatever is open or being carried stays as it is and follows the new size; nothing is drawn again.

## Rules

1. **Tap targets.** Every standalone control takes taps over at least 48 × 48 dp, as the design package's interaction table asks. The drawn control may be smaller. Cards in the hand are exempt, because a hold expands the hand; they keep the `minStrip` share of their width visible.
2. **Gaps.** At least 4 dp between any two zones on the board. Touching on purpose is allowed only where listed: the opponent's HUD bar and hand. The player's HUD bar lies over the hand by design and is exempt.
3. **On screen.** Every zone and overlay surface lies inside the usable area. The hand is exempt at its bottom edge, where cards are cut by `peek`.
4. **Symmetry.** The opponent's half is the player's turned about the stage's centre, within 0.5 dp.
5. **Text fit.** At both text sizes and in both languages, text stays inside its zone. Controls and zone labels are never cut; they may wrap, then shrink to no less than 9 dp. Card names, player names and deck names may end in an ellipsis, with the full text one tap or hover away. Rules text is never cut; it scrolls.
6. **Text and plates on large screens.** Board text and plates (piles, HUD bars, zone labels, menu) grow with the stage's width, measured against 360 dp, and stop at 1.5 times their phone size. Large text multiplies on top. Cards and slots keep growing with the stage. So does End Turn, label included (owner, 2026-12-21): it is one button of one size, shape and place, on the middle line between the Active Spots, whatever the screen, the language or the text size.
7. **Safe areas.** Nothing is placed under a system bar or cutout; the table's background may run beneath them. Taps may sit in the side gesture strips, but no drag starts there, and the hand's cards can be picked up above the bottom gesture strip. The side strips count as 24 dp wide: the Energy Zone stays clear of them, and every hand card shows at least 12 dp between them.

## What the grid finds today

L2's size grid measures every rule above at 17 sizes (each class's reference size, the ends of its range and both sides of each breakpoint), with a Bench of 3 and 5, a hand of 1 and 10, both text sizes and both languages. It also carries each open surface through every size by ordinary window resizes. L3 fixed the nine items it first listed (L3-1 to L3-9) and L4 the last one (L4-1: an open choice did not follow a window resize). Nothing is left: every rule holds at every size, language and text size, on the table and on the surfaces over it, opened at a size or resized to it.

### The exact list

The grid reads the rows of this table, and there are none now. It fails on a fault that is not here, at a size that is not named, or worse than its row; and on a row that is no longer true, so a fix takes its row away. "Worst" is how far the rule is missed. The failure message gives the size, the setting, both rectangles and the row as it should be. Do not add a row to let a new fault through without the owner's agreement.

| Item | Rule | What | Worst, dp | Sizes |
| --- | --- | --- | --- | --- |

### How the layout keeps the rules

`table.json` places the zones for a few stage shapes, called stops, and everything between two stops moves in a straight line, so a gap that is kept at both is kept in between and nothing jumps while a window is resized.

- **`portrait`** has stops at stage aspects 1.0 (a 3:4 window with its hand expanded), 0.8696, 0.7273 and 0.633 (9:16 with its hand collapsed). No portrait window in the range leaves an empty band.
- **`tall`** extends `portrait` with one more stop, 0.465, for the tallest window. Its extra height opens the middle of the table and the rows of each half, and gives larger hand cards. At 9:16 the two forms are the same.
- **Plates** stop at 1.5 times the size the form gives them on a 360 dp stage. Text on the board grows by the same factor.
- **A discard pile** takes a tap over at least 48 dp, although its plate is 36 dp wide on a phone: the area grows from the plate towards the middle of the table, and stops at a Bench slot.
- **Overlay surfaces** keep their phone widths below 600 dp. From there the sheets and drawers widen with the window, up to 1.4 times (440 to 616 dp).
- **A Bench of up to 3** has the menu button to its left, just above the first slot's Tool marker. A larger Bench sends it to the corner below.

### Running the grid

The grid has two halves with one set of rules (`src/PocketEngine.Tests/LayoutGrid.cs`). Both run in client CI on every client pull request.

- **Geometry**, without a window: tap targets, gaps, on screen, symmetry, empty bands, plates, docks and where drags start, also with the hand expanded and at render scales 1, 1.75 and 2. From the repository root: `dotnet run --project src/PocketEngine.Tests -c Release -- --filter "Layout grid"`.
- **Drawn**, in the smoke harness: text fit, size and growth on the table, and the surfaces over it (menu, New match, playing someone nearby with its pages for hosting and joining, the decks, choosing one, a built-in deck, the deck editor, new and full, its filters and details, the question before a deck is deleted, a deck from a code and a deck as one, Concede, Settings, Battle Log, the match history, empty and full, and the question before it is cleared, match status, an inspected card, the Active's actions, the list, board and Yes/No choices, the questions of a retreat (where to, and which Energy pays), the opening placement (its spots and Start, empty, full, and without an Active; the hand covers no spot), the cards an effect showed, both discard piles, the result for every way a match can end and the final board behind it, the play zone, the parked card, and the notices of a paused and a stopped match). From `clients/`: `dotnet run --project PocketEngine.Client.Smoke/PocketEngine.Client.Smoke.csproj -c Release -- --layout-grid-only`. `--part=table` or `--part=surfaces` runs half of it.

The surfaces are measured in two separate passes. *Opened* judges each one as it is laid out for a size: it is opened at that size, or, for a choice that is already being asked, drawn again there. *Resized* judges what a player sees when the window changes: the surface is opened once at 360 x 640 and once at 899 x 1440, and carried through the other sizes with nothing drawn again. The second pass reports under rules that begin with "resized"; `resized surface place` compares each surface, control, card and slot with where it is when opened at that size.

It does not judge the offer chooser, the docked side panels and the banners. Safe areas (rule 7) are checked by the smoke harness's table section (`--table-only`): with room taken for system bars, the table and the surfaces over it stay inside what is left, and the table gets its size back when the bars go.

## Baseline

[`layout-baseline/`](layout-baseline) holds the table as L3 left it for each reference size, at Standard and Large text, in English and Spanish: one capture of the board, and one JSON file with every rectangle the table placed (zones, hand cards, where buttons take a tap, the Active's action card and the New match sheet) as `[x, y, width, height]`. L0's set, from before the new forms, is in the history of this folder. The bundled fonts were used.

Run it again from `clients/`:

```powershell
dotnet run --project PocketEngine.Client.Smoke/PocketEngine.Client.Smoke.csproj -c Release -- --layout-baseline-only
```

It writes to `artifacts/layout-baseline/`, with captures of the action card and the New match sheet as well. `--size=360x720` records one reference size, and any other size is measured as a probe. Two runs on one machine gave identical files. Another operating system may draw text slightly differently, so compare the JSON files, and compare captures only with ones made on the same machine. The portable test `TableGeometryTests` reproduces the JSON files without a window.
