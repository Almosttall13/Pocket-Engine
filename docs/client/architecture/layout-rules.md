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
- **The form follows the usable area, not the stage.** The stage is what is left above the hand, so its shape depends on the hand, which the form decides. `TableLayout.FormFor` reads the stage's shape today; that is harmless only while there is one form.
- **No jump at 0.5625.** At exactly 9:16 the two forms place everything the same. `tall` only shares out the height beyond 16:9, so a window dragged across the breakpoint changes smoothly.
- **Drawers at every size.** The 220 dp side docks, which open at 900 dp wide today, are not used in a portrait window.

## Rules

1. **Tap targets.** Every standalone control takes taps over at least 48 × 48 dp, as the design package's interaction table asks. The drawn control may be smaller. Cards in the hand are exempt, because a hold expands the hand; they keep the `minStrip` share of their width visible.
2. **Gaps.** At least 4 dp between any two zones on the board. Touching on purpose is allowed only where listed: the opponent's HUD bar and hand. The player's HUD bar lies over the hand by design and is exempt.
3. **On screen.** Every zone and overlay surface lies inside the usable area. The hand is exempt at its bottom edge, where cards are cut by `peek`.
4. **Symmetry.** The opponent's half is the player's turned about the stage's centre, within 0.5 dp.
5. **Text fit.** At both text sizes and in both languages, text stays inside its zone. Controls and zone labels are never cut; they may wrap, then shrink to no less than 9 dp. Card names, player names and deck names may end in an ellipsis, with the full text one tap or hover away. Rules text is never cut; it scrolls.
6. **Text and plates on large screens.** Board text and plates (End Turn, piles, HUD bars, zone labels, menu) grow with the stage's width, measured against 360 dp, and stop at 1.5 times their phone size. Large text multiplies on top. Cards and slots keep growing with the stage.
7. **Safe areas.** Nothing is placed under a system bar or cutout; the table's background may run beneath them. Taps may sit in the side gesture strips, but no drag starts there, and the hand's cards can be picked up above the bottom gesture strip.

## What the grid finds today

L2's size grid measures every rule above at 17 sizes (each class's reference size, the ends of its range and both sides of each breakpoint), with a Bench of 3 and 5, a hand of 1 and 10, both text sizes and both languages. It also carries each open surface through every size by ordinary window resizes. These are the faults it finds today: L3's work list, and one item for L4:

| Item | What is wrong | Where |
| --- | --- | --- |
| L3-1 | The edge tabs are 28 wide. On phones they come closer than 4 dp to a deck or Stadium, and lie over it by up to 4.6 dp while the hand is expanded | The width at every size with tabs; the rest on phones |
| L3-2 | End Turn, the Energy orb, the menu's touch area and the effect markers are smaller than 48 on a side; the markers are 32 | 360 dp wide, and up to 480 with the hand expanded; the markers on every phone up to 480 |
| L3-3 | Close, the ruleset rows in Settings, one-line action plates and the choice's eye button are 44 high | Every size |
| L3-4 | The menu's touch area is as little as 0.6 dp from the first Bench slot and, with a Bench of 5, 0.2 dp from the Stadium | Every size |
| L3-5 | On a stage wider than 9:16 the zones close up: deck touches discard, the last Bench slot touches the Energy Zone, End Turn is 0.9 dp from the opponent's Stadium and 1.8 dp from the deck | Wide phones, tablets, 3:4 windows; at 360 x 640 only with the hand expanded |
| L3-6 | A full hand's cards lie up to 5.3 dp over the Energy Zone. While the hand is expanded, the corners of its outer cards are up to 1.5 dp outside the window | Large tables; expanded on phones |
| L3-7 | The stage leaves bands empty: up to 121 dp above and below on tall screens (144 beside docks), up to 47 dp a side on 3:4 screens and 85 with the hand expanded | Tall phones, 3:4 windows |
| L3-8 | Plates grow past 1.5 times their phone size, and text does not grow at all: End Turn's label is 12 dp on a 168 x 100 button at 800 x 1280 | 600 dp and wider |
| L3-9 | The side panels dock in a portrait window | 900 dp and wider |
| L4-1 | An open choice does not follow a window resize: Yes and No, the opening tray and the slots of a list choice keep the widths they were drawn with. Opened on a large window and resized to 360 wide, Yes is 72 dp outside the window and the opening tray's last slot is cut | Every size, after a resize only |

No rule about symmetry or about text fitting is broken: at every size, language and text size, text on the table and on the surfaces over it is whole, inside its place and at least 9 dp (after a resize, L4-1 is the exception). The faults of L3-1, L3-4 and L3-5 have a mirrored twin on the opponent's half where the exact list names one.

### The exact list

The grid reads these rows. It fails on a fault that is not here, at a size that is not named, or worse than its row; and on a row that is no longer true, so a fix takes its row away. "Worst" is how far the rule is missed. The failure message gives the size, the setting, both rectangles and the row as it should be. Do not add a row to let a new fault through without the owner's agreement.

| Item | Rule | What | Worst, dp | Sizes |
| --- | --- | --- | --- | --- |
| L3-1 | gap | deck / match-status-tab | 8.6 | 360x720, 360x648, 360x640, 412x660 |
| L3-1 | gap | opponent deck / battle-log-tab | 8.3 | 360x648, 360x640, 412x660 |
| L3-1 | gap | stadium / battle-log-tab | 7.5 | 360x648, 360x640, 412x660 |
| L3-1 | gap | opponent stadium / match-status-tab | 7.2 | 360x648, 360x640, 412x660 |
| L3-1 | tap target | battle-log-tab | 20.0 | 360x720, 360x857, 412x915, 360x648, 360x640, 412x660, 480x640, 599x1064, 800x1280, 600x960, 768x1024, 899x1440, 720x960, 540x960, 605x1440 |
| L3-1 | tap target | match-status-tab | 20.0 | 360x720, 360x857, 412x915, 360x648, 360x640, 412x660, 480x640, 599x1064, 800x1280, 600x960, 768x1024, 899x1440, 720x960, 540x960, 605x1440 |
| L3-2 | tap target | energy | 1.2 | 360x720, 360x857, 360x648, 360x640, 480x640 |
| L3-2 | tap target | effects | 15.6 | 360x720, 360x857, 412x915, 360x648, 360x640, 412x660, 480x640, 900x1200 |
| L3-2 | tap target | opponent effects | 15.6 | 360x720, 360x857, 412x915, 360x648, 360x640, 412x660, 480x640, 900x1200 |
| L3-2 | tap target | end-turn | 3.0 | 360x720, 360x857, 360x648, 360x640, 412x660, 480x640 |
| L3-2 | tap target | menu | 4.1 | 360x720, 360x857, 360x648, 360x640, 412x660, 480x640 |
| L3-3 | surface tap target | match status button | 4.0 | 360x720, 360x857, 412x915, 360x648, 360x640, 412x660, 480x640, 599x1064, 800x1280, 600x960, 768x1024, 899x1440, 720x960, 540x960, 605x1440 |
| L3-3 | surface tap target | menu button | 4.0 | every size |
| L3-3 | surface tap target | new match button | 4.0 | every size |
| L3-3 | surface tap target | concede button | 4.0 | every size |
| L3-3 | surface tap target | settings button | 4.0 | every size |
| L3-3 | surface tap target | settings newmatch_ruleset | 4.0 | every size |
| L3-3 | surface tap target | battle log button | 4.0 | every size |
| L3-3 | surface tap target | actions action_row | 4.0 | every size |
| L3-3 | surface tap target | choice eye choice_eye | 4.0 | every size |
| L3-4 | gap | bench / menu | 3.4 | every size |
| L3-4 | gap | menu / stadium | 3.8 | 360x648, 360x640, 412x660, 480x640, 800x1280, 600x960, 768x1024, 899x1440, 720x960 |
| L3-5 | gap | bench / energy | 4.0 | 360x648, 360x640, 412x660, 480x640, 800x1280, 600x960, 768x1024, 899x1440, 720x960 |
| L3-5 | gap | deck / discard | 4.0 | 360x648, 360x640, 412x660, 480x640, 800x1280, 600x960, 768x1024, 899x1440, 720x960, 540x960 |
| L3-5 | gap | deck / end-turn | 2.2 | 360x648, 360x640, 412x660, 480x640, 800x1280, 600x960, 768x1024, 720x960 |
| L3-5 | gap | opponent bench / opponent energy | 4.0 | 360x648, 360x640, 412x660, 480x640, 800x1280, 600x960, 768x1024, 899x1440, 720x960 |
| L3-5 | gap | opponent deck / opponent discard | 4.0 | 360x648, 360x640, 412x660, 480x640, 800x1280, 600x960, 768x1024, 899x1440, 720x960, 540x960 |
| L3-5 | gap | end-turn / opponent stadium | 3.1 | 360x648, 360x640, 412x660, 480x640, 800x1280, 600x960, 768x1024, 899x1440, 720x960 |
| L3-6 | gap | energy / hand card | 5.3 | 800x1280, 600x960, 768x1024, 899x1440, 720x960 |
| L3-6 | on screen | hand card | 1.5 | 360x720, 360x857, 412x915, 360x648, 360x640, 599x1064, 540x960, 605x1440 |
| L3-7 | empty band | ends | 144.1 | 360x857, 412x915, 605x1440, 900x1200, 1080x1440 |
| L3-7 | empty band | sides | 85.1 | 412x660, 480x640, 800x1280, 600x960, 768x1024, 899x1440, 720x960 |
| L3-8 | plate size | deck | 35.9 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 1080x1440 |
| L3-8 | plate size | discard | 35.9 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 1080x1440 |
| L3-8 | plate size | opponent deck | 35.9 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 1080x1440 |
| L3-8 | plate size | opponent discard | 35.9 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 1080x1440 |
| L3-8 | plate size | opponent hud | 151.0 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 1080x1440 |
| L3-8 | plate size | end-turn | 75.5 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 1080x1440 |
| L3-8 | plate size | player-hud | 151.0 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 1080x1440 |
| L3-8 | text growth | bench | 7.5 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | deck | 12.0 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | discard | 12.0 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | effects | 7.5 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | opponent bench | 7.5 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | opponent deck | 12.0 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | opponent discard | 12.0 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | opponent hud | 8.3 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | opponent effects | 7.5 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | end-turn | 9.0 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | menu | 15.0 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | stadium | 7.5 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | opponent stadium | 7.5 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-8 | text growth | player-hud | 8.3 | 800x1280, 600x960, 768x1024, 899x1440, 720x960, 605x1440, 900x1200, 1080x1440 |
| L3-9 | drawers | side panels | 220.0 | 900x1200, 1080x1440 |
| L4-1 | resized surface place | list choice slot | 297.0 | every size |
| L4-1 | resized surface place | yes or no confirm_no | 52.0 | every size |
| L4-1 | resized surface place | yes or no confirm_yes | 96.0 | every size |
| L4-1 | resized surface on screen | yes or no confirm_yes | 72.0 | 360x720, 360x857, 412x915, 360x648, 360x640, 412x660 |
| L4-1 | resized surface place | opening | 33.0 | every size |
| L4-1 | resized surface place | opening slot | 84.0 | every size |
| L4-1 | resized surface text fit | opening text | 33.7 | 360x720, 360x857, 360x648, 360x640 |

The `portrait` form fits without empty bands from about 0.503 to 0.65 of usable aspect. So the reference phone, at 0.5, is only just past its limit (2 dp above and below); what `tall` gives it is a better use of the 80 dp it has over a 16:9 phone, not the removal of bars.

### Running the grid

The grid has two halves with one set of rules (`src/PocketEngine.Tests/LayoutGrid.cs`). Both run in client CI on every client pull request.

- **Geometry**, without a window: tap targets, gaps, on screen, symmetry, empty bands, plates and docks, also with the hand expanded and at render scales 1, 1.75 and 2. From the repository root: `dotnet run --project src/PocketEngine.Tests -c Release -- --filter "Layout grid"`.
- **Drawn**, in the smoke harness: text fit, size and growth on the table, and the surfaces over it (menu, New match, Concede, Settings, Battle Log, match status, an inspected card, the Active's actions, the list, board and Yes/No choices, the opening tray, the play zone and the parked card). From `clients/`: `dotnet run --project PocketEngine.Client.Smoke/PocketEngine.Client.Smoke.csproj -c Release -- --layout-grid-only`. `--part=table` or `--part=surfaces` runs half of it.

The surfaces are measured in two separate passes. *Opened* judges each one as it is laid out for a size: it is opened at that size, or, for a choice that is already being asked, drawn again there. *Resized* judges what a player sees when the window changes: the surface is opened once at 360 x 640 and once at 899 x 1440, and carried through the other sizes with nothing drawn again. The second pass reports under rules that begin with "resized"; `resized surface place` compares each surface, control, card and slot with where it is when opened at that size.

It does not judge safe areas (rule 7), which the geometry does not know yet, or the offer chooser, the docked side panels and the banners.

## Baseline

[`layout-baseline/`](layout-baseline) holds today's table for each reference size, at Standard and Large text, in English and Spanish: one capture of the board, and one JSON file with every rectangle the table placed (zones, hand cards, buttons, the Active's action card and the New match sheet) as `[x, y, width, height]`. The bundled fonts were used.

Run it again from `clients/`:

```powershell
dotnet run --project PocketEngine.Client.Smoke/PocketEngine.Client.Smoke.csproj -c Release -- --layout-baseline-only
```

It writes to `artifacts/layout-baseline/`, with captures of the action card and the New match sheet as well. `--size=360x720` records one reference size, and any other size is measured as a probe. Two runs on one machine gave identical files. Another operating system may draw text slightly differently, so compare the JSON files, and compare captures only with ones made on the same machine. The portable test `TableGeometryTests` reproduces the JSON files without a window.
