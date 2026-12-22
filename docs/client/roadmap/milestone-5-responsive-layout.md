# Milestone 5: responsive layout

**Status:** Accepted by the owner on 2026-12-21, with one change: every device stays portrait-locked and landscape is not considered in any case. **Done:** L0 to L5 are Done and the owner accepted the exit on 2026-12-22.
**Follows:** [Milestone 4: client foundations](milestone-4-client-foundations.md), accepted 2026-12-17.
**Next:** [Milestone 6: gameplay completeness](milestone-6-gameplay-completeness.md), then card animation as Milestone 7 (owner, 2026-12-22).

## Goal

Make the table lay out correctly on every phone, tablet and desktop window in a supported range, proven by automated geometry tests instead of screenshots at a few fixed sizes. The milestone is the groundwork for the animation milestone that follows: once every card's place comes from one portable geometry snapshot, an animation is a move from one snapshot's rectangle to the next.

At the end of the milestone:

- Every size class in the accepted table has a layout, and screen areas outside the range clamp to the nearest class in a way the owner accepts.
- Table geometry (zones, Bench slots, hand, overlay surfaces) is computed in `PocketEngine.Client.Core` from window size, render scale, text size and Bench capacity, with no Avalonia types, and the scene draws from it.
- A size-grid check runs in client CI on every client PR and finds no overlap, off-screen element, undersized tap target or overflowing text.
- Resizing a desktop window or changing the Android window size keeps the match, the open choice and any drag or draft.
- The owner has checked the table by hand on the reference phone, one tablet and the desktop at two window sizes.

## Starting point

The table is already data-driven, but it has one shape: a portrait stage that every screen is fitted to. On main at `5b64bbd`:

| Area | Today | Where |
| --- | --- | --- |
| Table forms | One form, `portrait`, for stage aspect ratios 0.5625 to 0.75 (9:16 to 3:4). Every zone and the Bench slots come from `table.json`; a `crowded` variant handles larger Benches | `TableLayout.cs`, `Assets/Layout/table.json` |
| Other aspect ratios | `FormFor` picks the nearest form and the stage is clamped to its range. A 20:9 phone such as the Moto G Power (usable area about 360 × 720 dp, aspect 0.5) gets the portrait stage at its limit | `BattlefieldStage.cs` |
| Wide windows | At 900 px or wider, the battle log and status panels dock 220 px on each side of the stage; below that they are drawers | `SidePanels.cs` |
| Hand | The fan scales with the stage width from the `hand` block of `table.json` | `HandFan.cs` |
| Overlays | Card inspection is capped at 420 px wide; sheets and drawers size themselves in their components | `TableRenderer.cs`, `OverlayHost.cs` |
| Android | Locked to portrait (`ScreenOrientation.Portrait`) | `MainActivity.cs` |
| Desktop | The window opens at 360 × 640, which is also its minimum size | `App.cs` |
| Text | Standard (1) and Large (1.5), in English and Spanish | `SettingsStore.cs` |
| Checks | Smoke checks run mostly at 360 × 640, with 1366 × 768, 360 × 720 and 360 × 780 for a few cases; layout is otherwise accepted from screenshots | `clients/PocketEngine.Client.Smoke` |
| Component sizes | `BattlefieldStage` is 568 lines against M4's 600-line limit | `SceneDecompositionTests` |

The design package defines the scene as a portrait stage, with the opponent's half turned 180 degrees about the centre. M5 keeps that rule, and every device stays portrait-locked (owner, 2026-12-21).

## Size classes

Four size classes, all portrait, accepted by the owner on 2026-12-21. The exact breakpoints and the layout rules are in [Layout rules and size classes](../architecture/layout-rules.md) (L0); its measurements correct two points here: aspects are of the usable area without the system bars, and text does not grow on tablets today, so the cap comes with growth up to it.

| Class | Examples | Available space | Stage | Around the stage |
| --- | --- | --- | --- | --- |
| Tall phone | Moto G Power (720 × 1600), 360 × 780 | Aspect 0.42 to 0.5625 | New `tall` form: same zones, using the extra height for the hand and the gap between the Active Spots instead of clamping | Safe areas and gesture insets kept clear |
| Phone | 360 × 640, 3:4 phones | Aspect 0.5625 to 0.75 | Today's `portrait` form, unchanged | Drawers for the battle log and status |
| Tablet | 7 to 11 inch tablets, at least 600 dp wide | Aspect about 0.6 to 0.75 | `portrait` form at a larger scale; text and plates stop growing past a cap so cards do not look blown up | Drawers |
| Desktop window | Any portrait window from 360 × 640 up to the screen's height | Held to portrait proportions by the window (aspect 0.42 to 0.75) | The `tall` or `portrait` form, whichever the window's shape matches | Drawers |

Every device is portrait-locked: Android phones and tablets through the activity, and desktop windows by keeping their width at most 0.75 of their height while resizing. A screen area that is not portrait (for example an Android split-screen half) keeps today's behaviour, the portrait stage clamped to fit, and is not designed further.

## Scope and rules

- **Layout only.** A player sees the same game at every size: no new cards, choices, screens or rules. A change to what a screen shows needs an owner decision and its own PR.
- **Data first.** New forms and breakpoints go in `table.json` and the size-class table, not in code constants. Code places nothing at fixed coordinates, as today.
- **Deterministic checks gate, screenshots inform.** CI fails on geometry violations and counts. Screenshots are for the owner's review, never a CI gate.
- **Animation-ready, not animated.** L1's snapshot is keyed so that the animation milestone can compare two of them card by card. No motion is added in M5.
- **Every PR stays green.** The portable suite, the smoke harness and both Release builds pass at every PR, as in M4.

**Out of scope:** gameplay completeness and decision coverage, results, match history, session recovery, card animation, new card faces, landscape on any device, iOS, screen readers (D20), Linux CI (S2 of Milestone 4, still waiting for the owner's decision on Linux support).

## Phase status

| Phase | Result | Effort | Status |
| --- | --- | --- | --- |
| L0 Size classes and rules | Exact breakpoints, written layout rules, a baseline screenshot set per class | S (1–2 days) | Done |
| L1 Portable geometry | `TableGeometry` in Client.Core, keyed by stable ids; the scene draws from it | M (4–6 days) | Done |
| L2 Geometry acceptance | Size grid in client CI: overlap, on-screen, tap targets, symmetry, text fit | M (3–5 days) | Done |
| L3 Forms and surroundings | The `tall` form, overlays per class, tablet cap, Android safe areas | L (7–10 days) | Done |
| L4 Resize and windows | Portrait-held desktop windows; resize keeps match, choice, drag and draft | S–M (2–4 days) | Done |
| L5 Exit review | Exit targets measured, documents updated | S (1–2 days) | Done |

Effort is focused engineering time including verification. It is provisional, not a schedule. The total is about 18–29 days. Statuses are Not started, Started and Done, as in M4. A phase is Done when every success criterion has executed evidence or the owner records a scope change.

```mermaid
flowchart LR
    L0["L0 Size classes"] --> L1["L1 Portable geometry"]
    L1 --> L2["L2 Geometry acceptance"]
    L2 --> L3["L3 Forms and surroundings"]
    L2 --> L4["L4 Resize and windows"]
    L3 --> L5["L5 Exit review"]
    L4 --> L5
```

L1 is the phase everything else waits on: the grid tests the snapshot, the new forms are drawn from it, and the animation milestone will compare two snapshots to move cards. L3 and L4 touch different code (forms and overlays against resize handling) and can run side by side once L2's grid is in CI.

## L0: Size classes and rules

- Fix the breakpoints of the size-class table above.
- Write the layout rules: minimum tap target, minimum gap between zones, the text-fit rule, safe areas and gesture insets, and the text and plate cap for tablets.
- Record one baseline screenshot set per class from today's code, at both text sizes, in English and Spanish.
- Add this roadmap to the docs index (done with this page).

**Result (2026-12-21):** the breakpoints, the rules and the list of what breaks them today are in [Layout rules and size classes](../architecture/layout-rules.md), with the baseline set beside it. The owner accepted them by merging PR 117.

**Success:** the owner accepts the breakpoints and the rules; the baseline set is stored under `docs/client/`.

## L1: Portable geometry

- Move `TableLayout`, `TableForm`, `BenchGeometry` and `HandStyle` to Client.Core. Only the asset loading stays in the Avalonia assembly.
- Add a `TableGeometry` snapshot that holds every rectangle the scene places (zones, Bench slots, hand cards, menu, overlay surfaces), keyed by stable ids (zone name, card instance id).
- `BattlefieldStage`, `HandFan` and `SidePanels` draw from the snapshot.

**Success:** the same pixels as before at the L0 baseline sizes; an architecture test keeps the geometry free of Avalonia; two snapshots can be compared id by id.

**Result (2026-12-21):**

- **In Client.Core (`Layout/`):** `TableLayout` with its forms, Bench and zones, `HandStyle`, `OverlaySurface` and `TableGeometry`. The Avalonia assembly keeps `PackagedLayout`, which only opens `table.json`.
- **The snapshot.** `TableGeometry.Create` takes the window size, the render scale, the Bench size and what there is to place, and returns every zone, Bench slot, hand card, card back, side panel, edge tab and HUD bar in window coordinates, and the most room each overlay surface may take. The table works it out once as it is measured, before anything on it; the stage, both hands, the HUD bar and the side panels draw from it.
- **What still needs the scene.** How tall a sheet is, and the height of the "Hand N" pill, follow their text, so only Avalonia can measure them. The pill's height is an input, and it is the only way text size reaches the geometry today.
- **Comparing.** `TableGeometry.Compare` follows a card by its instance id, so a card played from the hand to the Bench is one change with both places.
- **Not in the snapshot.** The play zone, the parked card and the choice surfaces still take their place in the scene, from the zones the stage drew.
- **Evidence.** At the four baseline sizes, the 16 records and all 48 captures are identical to the code before the move. So are five more sizes, among them 1200 × 800 with the panels docked. `TableGeometryTests` reproduces the 16 records in the portable runner, with no window. `GeometryChecks` in the smoke harness checks that what is drawn is where the snapshot says, also with the hand expanded and at render scale 1.75.

## L2: Geometry acceptance

- A size grid: every class, both text sizes, English and Spanish, a Bench of 3 and 5, a hand of 1 and 10 cards.
- Portable tests check overlap, on-screen, tap-target size and mirror symmetry. A headless smoke section checks text fit, which needs Avalonia to measure.

**Success:** the grid runs in client CI on every client PR; each failure names the size, the setting and the two rectangles; today's code passes, or each failure is logged as an L3 item (a resize fault as an L4 item).

**Result (2026-12-21):**

- **The grid.** 17 sizes: each class's reference size, the ends of the aspect range, and both sides of 9:16, 600 dp and 900 dp. At each, a Bench of 3 and 5, a hand of 1 and 10, both text sizes and both languages.
- **Geometry, without a window** (`LayoutGridTests`): tap targets, gaps, on screen, mirror symmetry, empty bands, plate sizes and docks, also with the hand expanded and at three render scales.
- **Drawn, headless** (`LayoutGridChecks`, `--layout-grid-only`): text fit, size and growth on the table, and the sheets, drawers, choices, inspected cards, play zone and parked card over it, which L1 left out of the snapshot. It also checks that the scene draws what the portable half judges. It is a step of its own in client CI, which now runs the portable layout tests too: a change to `table.json` alone did not run them before.
- **Today's code** breaks tap target, gap, on-screen, empty-band, plate and dock rules. Text fit and symmetry hold everywhere. The faults are logged as [nine L3 items](../architecture/layout-rules.md#what-the-grid-finds-today), and the grid holds the table to exactly that list: a new or worse fault fails, and so does a listed one that is gone.
- **For L4.** A choice's surfaces take their widths from the window when they are drawn and do not follow a resize: with Yes/No open, going from 1080 to 360 dp wide leaves Yes 72 dp outside the window. The grid measures open surfaces after an ordinary resize, apart from its measurement of freshly drawn ones, and lists this as item L4-1 (seven rows). Sheets, drawers, inspected cards, the play zone and the parked card do follow a resize.

## L3: Forms and surroundings

- The nine items [the grid lists](../architecture/layout-rules.md#what-the-grid-finds-today); a fix takes its rows out of that list.
- The `tall` form in `table.json`.
- Overlay surfaces (inspection, choice sheets, New match, menu, drawers) sized per class.
- The text and plate cap for tablets; Android safe areas.

**Success:** the grid is green for every class; the owner approves one screenshot set per class.

**Result (2026-12-22):** built, and the screenshots approved by the owner by merging PR 122.

- **The grid.** All nine L3 items are fixed and their 54 rows are gone. The seven rows of L4-1 are the only ones left. The grid also has a new rule: drags do not start in the side gesture strips.
- **Forms.** `table.json` is version 2: a form gives the zones for a few stage shapes and the table moves in straight lines between them. `portrait` covers 9:16 to 3:4, `tall` adds the shapes down to 0.42. A test drags a window through the whole range and finds no jump.
- **What moved.** The edge tabs, End Turn, Energy, effect markers and menu take taps over at least 48 dp. To make room, Bench slots are 6% narrower on phones, the Stadium sits at the outer edge, and the menu button is a little above the Bench's first slot. End Turn is one pill on the middle line, in a lane between the two Active Spots, 78 x 48 dp on a 360 dp phone and scaled with the table everywhere else, the same in both languages and at both text sizes (owner, 2026-12-21). On squarer windows the Active cards are smaller to keep the lane open.
- **Large screens.** Plates stop at 1.5 times their phone size and board text grows with them; End Turn scales with the table instead. The enlarged Active's plates, text and Energy scale with its card. Side panels are drawers in every portrait window. Sheets and drawers widen up to 1.4 times.
- **Safe areas.** The table and the surfaces over it are laid out for the room between the system bars. A new check found that a change of the bars alone did not lay the table out again; that is fixed. It was checked on the Moto G Power in L5.
- **Baseline.** The [screenshot set](../architecture/layout-baseline) and its 16 records were made again from the new layout.

## L4: Resize and windows

- Desktop windows open at a portrait size that fits the screen and are held to portrait proportions while resizing; the minimum stays 360 × 640.
- Live resize and Android window-size changes keep the match, an open choice, a drag in progress and any draft.
- An open choice's surfaces follow the new size (found in L2).

**Success:** smoke checks resize mid-choice and mid-drag; no full scene rebuild on a resize within one class.

**Result (2026-12-22):** built, and accepted by the owner by merging PR 123. The device checks are part of L5.

- **An open choice follows the window.** Its slots, candidates, card and answers are sized again as the table is measured (`StageFit`), not only when they are drawn. The seven rows of L4-1 are gone, and the grid's list of known faults is empty.
- **What is carried stays carried.** A held card or Energy keeps following the pointer and takes the new size; its play zone, the parked card and a hovered card's preview move with the table.
- **Checked against the engine** (`ResizeChecks`, `--resize-only`, part of the full smoke run): a picked list choice, Yes/No, the opening, a carried card, candidate and Energy, the play zone, a parked card, a preview and New match go through 11 sizes, in and out of the range, and are then answered or dropped. Every resize, across classes too, makes 0 full builds, 0 updates and 0 new tiles.
- **The desktop window** opens at 9:16 on its screen, is held between 0.42 and 0.75 and has no maximize button, so the docked side panels no longer appear on a desktop with a landscape screen. On Windows the outline is held while an edge is dragged; a size the system sets, such as a snap to half the screen, is put right just after. `clients/tools/Test-DesktopWindow.ps1` checks the native window in client CI.
- **Android.** The activity handles a changed window size itself instead of being made again, and asks Android 16 to keep the portrait lock on tablets, which it otherwise ignores for an app that targets SDK 36. Android has announced that SDK 37 takes this request away. Both were tried on an Android 16 emulator in L5.

## L5: Exit review

| Measure | Today (2026-12-21) | Exit target |
| --- | --- | --- |
| Table forms | 1 (`portrait`); 2 since L3 | One per stage shape in the size-class table (at least `portrait` and `tall`) |
| Sizes checked automatically | 4 fixed sizes, by screenshot; 17 since L2 | Full grid in client CI: every class, both text sizes, both languages |
| Geometry violations in the grid | 61 listed faults: 54 in nine L3 items, 7 in one L4 item (L2); 7 since L3; 0 since L4 | 0 |
| Where table geometry is computed | Avalonia scene components | Client.Core, tested by the portable runner |
| State kept across a resize | Not checked; kept in every smoke case since L4 | Match, open choice, drag and draft kept in every smoke case |
| Full builds on a resize within one class | Not measured; 0 since L4 | 0 |
| Largest scene-layer component | 600 lines (`ChoicePresenter`); `BattlefieldStage` 568 | Still at most 600 |
| Startup on the Moto G Power | 4.3–4.4 s to the start screen, about 1.1 s Start to deal (accepted 2026-12-17) | Not worse beyond run-to-run noise; AOT profile re-recorded if startup code moved |
| Perf scenario counts | M4 exit: 2 full builds, 0 tree walks over the scenario | Same or better |

### L5 result (2026-12-22)

Measured on `main` at e7811c2 (L4 merged).

| Measure | Exit target | Measured | Met |
| --- | --- | --- | --- |
| Table forms | One per stage shape, at least `portrait` and `tall` | 2: `portrait` and `tall` | Yes |
| Sizes checked automatically | Full grid in client CI | 17 sizes, a Bench of 3 and 5, a hand of 1 and 10, both text sizes, both languages, in client CI: 272 tables and 3,136 surfaces drawn, about 36,000 texts measured | Yes |
| Geometry violations in the grid | 0 | 0, and the list of known faults is empty | Yes |
| Where table geometry is computed | Client.Core, tested by the portable runner | `src/PocketEngine.Client.Core/Layout`, held by `TableGeometryTests` and `LayoutGridTests` | Yes |
| State kept across a resize | Match, open choice, drag and draft in every smoke case | Kept through 92 resizes (`--resize-only`) | Yes |
| Full builds on a resize within one class | 0 | 0, and 0 across classes | Yes |
| Largest scene-layer component | At most 600 lines | 608 (`CardInspection`) as L4 left it; 599 (`ChoicePresenter`) after the fix below; `BattlefieldStage` 571 | Yes, after a fix |
| Startup on the Moto G Power | Not worse beyond run-to-run noise | Start screen 4,275 / 4,272 / 4,316 ms and Start to deal 1,033 / 1,023 / 1,078 ms (medians of three series of five launches, main's profile) | Yes |
| Perf scenario counts | 2 full builds, 0 tree walks, or better | 2 full builds, 0 tree walks in three runs | Yes |

- **Component size.** `CardInspection` had grown to 608 lines in L3 without failing a check, because the check read a list of files it was not on. The notes below an inspected card are now in `CardNotes`, moved unchanged, and the check reads every file of the scene except the card renderer.
- **Perf scenario (headless, Linux, three runs).** Within `clients/perf-budget.json`: 12 steps, 36 publications, 2 full builds, 40 tiles and 1,714–1,721 controls created, 70–72 layout passes, 0 tree walks. At M4's exit it was 37–38 publications, 1,724–1,729 controls and 78–79 layout passes. Image peaks summed 50.0 MiB (M4: 48.9–49.0), the most held at once 47.7 MiB of the 128 MiB budget.
- **Other checks (headless, Linux).** The portable suite passes (3,073 tests).
- **AOT profile and startup (Moto G Power).** FullAot arm64 Release. L1 moved startup code, so `startup.aprof` was recorded again (2,802,599 → 2,848,853 bytes) and compared, five launches per series, in ms:

  | Series, in the order run | Launch to start screen | Median | Start to deal | Median |
  | --- | --- | --- | --- | --- |
  | New profile, 1 | 4,402 / 4,322 / 4,201 / 4,266 / 4,158 | 4,266 | 1,014 / 1,058 / 948 / 1,105 / 1,046 | 1,046 |
  | Main's profile, 1 | 4,496 / 4,299 / 4,186 / 4,275 / 4,140 | 4,275 | 1,089 / 988 / 1,033 / 1,021 / 1,055 | 1,033 |
  | Main's profile, 2 | 4,662 / 4,658 / 4,272 / 4,206 / 4,249 | 4,272 | 1,056 / 1,023 / 1,116 / 1,017 / 963 | 1,023 |
  | New profile, 2 | 4,576 / 4,156 / 4,300 / 4,157 / 4,138 | 4,157 | 1,049 / 1,073 / 1,079 / 1,076 / 1,105 | 1,076 |
  | New profile, 3 | 4,625 / 4,271 / 4,238 / 4,295 / 4,180 | 4,271 | 1,075 / 1,043 / 1,016 / 977 / 787 | 1,016 |
  | Main's profile, 3 | 4,677 / 4,277 / 4,367 / 4,316 / 4,167 | 4,316 | 1,042 / 1,078 / 1,077 / 1,092 / 1,099 | 1,078 |

  The profiles are the same within noise, so **main's is kept** and the new one is not committed. A PC build ran during the first series and may have touched the first launch of the second, so the last two were added with nothing else running. Battery 35–36% charging over USB, 22.9–24.5 °C. The APK with main's profile is 48,747,402 bytes.
- **System bars (Moto G Power, 3-button navigation).** Nothing sits under the status bar or the navigation bar on the start screen, New match, the opening, the table, the menu and the Active's actions. Cards picked up 16 and 21 px above the navigation bar were placed. Gesture navigation was not tried.
- **Tablet (Android 16 emulator, 800 × 1280 dp).** The same screens stay clear of the system bars. With the system turned to landscape the app stays portrait. In split screen, with the divider moved both ways, the match and a placed opening Active are kept in the same activity. In the smallest split (about 252 × 393 dp, below the supported sizes) the edge tabs overlap the Deck and the Stadium. No real tablet was available to test.
- **Desktop window (Windows).** `Test-DesktopWindow.ps1` passes its 7 checks on the owner's PC: 497 × 884 at the start, held at 0.75 from either edge, and a landscape size put right.
- **A crash, fixed.** On Android 16, leaving with Back while the opening placement was open and opening the app again crashed it, and the match was lost. The new table is first measured 1 dp wide, and L4's sizing gave the slots a negative width. A picked list choice failed the same way in the harness. `StageFit` now has a narrowest size, and `ResizeChecks` opens the table again at 1 dp with a list choice, Yes/No and the opening. On the emulator the opening, a list choice and Yes/No now survive it.
- **Left open: the Back key on Android 16.** One press of a keyboard's Back key counts as Back twice: it closes the menu, then leaves the app. The on-screen button and the swipe work. `EnableOnBackInvokedCallback = false` on the activity stops it, but Back then does nothing when nothing is open, as on the Moto G. This is input, not layout, and is not changed here.
- **Accepted (owner, 2026-12-22).** The owner accepted the milestone's exit without a check on a real tablet: the tablet layout rests on the Android 16 emulator.

## Owner decisions

| # | Decision | Answer (owner, 2026-12-21) |
| --- | --- | --- |
| 1 | The milestone: phases, order and exit targets | Accepted as proposed |
| 2 | One portrait stage on every screen, or a separate landscape table | One portrait stage on every screen |
| 3 | Orientation | Every device portrait-locked, tablets and desktop windows included; landscape is not considered in any case |
| 4 | Reference tablet | The Android emulator at 800 × 1280 first, with a hand check on a device before L5 if one is available |
| 5 | Desktop window size | Opens at a portrait size that fits the screen and is held to portrait proportions while resizing; minimum stays 360 × 640 |
| 6 | Linux desktop in the hand checks | Not in M5; it stays with the S2 decision |

## Risks

| Risk | Effect | Handling |
| --- | --- | --- |
| Moving geometry out of `BattlefieldStage` changes pixels | Golden images and hand-tuned spacing (PRs 111 and 112) regress | L1 must match the L0 baseline before any form changes |
| Text fit can only be measured with Avalonia | The grid splits into a fast portable part and a slower headless part | Run the full text grid nightly and a reduced grid on PRs if CI time grows |
| No tablet on record | Tablet layout is judged from the emulator only | Decision 4: the emulator first, a device check before L5 |
| The Linux `OutOfMemoryException` in `ResourceChecks` | Headless grid runs on Linux may hit it | Run the grid as its own `--x-only` section, as the perf scenario does |
| Startup drift | More forms and the geometry snapshot add launch work | Parse `table.json` once, as today; measure in L5 |
| Scope creep into gameplay or animation | The milestone stops being about layout | The scope rules above; new needs go to the next milestones |
| Owner device time | Each class needs a hand check | Batch the hand checks into L3's screenshot review and L5 |
