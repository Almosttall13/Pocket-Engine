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

## Where today's table breaks them

Measured from the baseline. These are L3's work list, and L2's grid may add to it.

| Rule | Today | Where |
| --- | --- | --- |
| Tap targets | Edge tabs are 28 × 56 | Every size |
| | End Turn is 76 × 45 and the Energy orb 58 × 47 | 360 dp wide |
| | The menu's touch area is 44 × 48 | 360 dp wide |
| | One-line action plates are 44 high | Every size |
| Gaps | The menu's touch area is 0.6 to 1.4 dp from the first Bench slot | Every size |
| | Deck touches discard, and the last Bench slot touches the Energy Zone; End Turn is 1.5 dp from the opponent's Stadium | 720 × 960 |
| Text and plates | Text does not grow at all: End Turn's label is 12 dp on a 168 × 100 button | 800 × 1280 |
| Range | The stage stops widening at about 0.65, which leaves 44 dp empty on each side at 0.75 | 720 × 960 |
| Drawers | Side docks open in a portrait window 900 dp or wider | Large desktop windows |

The `portrait` form fits without empty bands from about 0.503 to 0.65 of usable aspect. So the reference phone, at 0.5, is only just past its limit (2 dp above and below); what `tall` gives it is a better use of the 80 dp it has over a 16:9 phone, not the removal of bars.

## Baseline

[`layout-baseline/`](layout-baseline) holds today's table for each reference size, at Standard and Large text, in English and Spanish: one capture of the board, and one JSON file with every rectangle the table placed (zones, hand cards, buttons, the Active's action card and the New match sheet) as `[x, y, width, height]`. The bundled fonts were used.

Run it again from `clients/`:

```powershell
dotnet run --project PocketEngine.Client.Smoke/PocketEngine.Client.Smoke.csproj -c Release -- --layout-baseline-only
```

It writes to `artifacts/layout-baseline/`, with captures of the action card and the New match sheet as well. `--size=360x720` records one reference size, and any other size is measured as a probe. Two runs on one machine gave identical files. Another operating system may draw text slightly differently, so compare the JSON files, and compare captures only with ones made on the same machine. The portable test `TableGeometryTests` reproduces the JSON files without a window.
