# Milestone 4: client foundations

**Status:** Done. The owner accepted the milestone on 2026-12-12 and its exit on 2026-12-17. B0 done 2026-12-12; B1, B2 and B4 2026-12-13; B3, B5 and B6 2026-12-17.
**Source:** the [client audit of December 2026](../architecture/client-audit-2026-12.md). Debt IDs (TD-nn) refer to its register.
**Follows:** the [cross-platform client roadmap](cross-platform-client-roadmap.md). Its A5 phase is signed off with deferred follow-ups (PR #94).
**Followed by:** [Milestone 5: responsive layout](milestone-5-responsive-layout.md).

## Goal

Make the client easier to work on and to manage before more card coverage or polish. The milestone changes structure, not features: a player should see the same game at the end of it, and the startup numbers the owner accepted on 2026-12-12 (about 4.0 s to the start screen and 1.2 s from Start to a playable deal on the Moto G Power) should hold.

At the end of the milestone:

- `BattlefieldView` is a thin shell. Its 13 responsibilities live in named components with their own state.
- Scene lifecycle is an explicit state machine with a written transition table and invariant tests that run without a window, on Ubuntu and Windows.
- Input reaches the game as modality-neutral intents.
- A publication in the same match no longer rebuilds the whole scene.
- All image memory the client holds is accounted in one ledger.
- Frame-time, allocation and memory counters exist end to end, and CI gates the deterministic ones.

## Scope and rules

- **Behaviour-preserving.** Each phase lands as small PRs. The headless smoke harness, the portable suite and both Release builds stay green at every PR. A behaviour change (for example TD-07) needs an owner decision first and its own PR.
- **No new frameworks.** Avalonia and plain C# composition only, as in D19 and the cross-platform roadmap's dependency policy. The new `PocketEngine.Client.Core` assembly targets net8.0 with no packages, so the portable runner can test it.
- **Deterministic quantities gate, wall-clock timings report.** CI fails on counts (builds, walks, allocations, ledger bytes). Frame times and memory on devices are recorded, never used as a CI gate.
- **Startup.** Moving code invalidates the AOT startup profile (`startup.aprof`). Re-record it at the end of each phase that moves startup-path code (B1, B2, B4).

**Out of scope** (deferred by the owner): save, resume and replay UI; MCTS in the client; hot-seat (D21); timers; iOS; the A5 follow-ups (Windows 10 reference VM, re-measuring frames and survival on the final candidate, emulator cold start). New card faces and visual polish wait unless a side objective needs them.

## Phase status

| Phase | Result | Effort | Status |
| --- | --- | --- | --- |
| B0 Baseline and guardrails | Perf counters, a scripted headless scenario and a recorded baseline; all image memory reported | M (3–4 days) | Done |
| B1 Portable client core | `PocketEngine.Client.Core` with the session adapter, choice and opening drafts and a settings store, tested by the portable runner | M (3–4 days) | Done |
| B2 Scene state machine | Surface, match-phase and admission machines with a transition table and invariant tests; `SceneCoordinator` and `ClientHost` extracted | L (6–8 days) | Done |
| B3 Input and intents | Pointer recognizer, hit tester with typed registries, intent router with table tests | L (6–8 days) | Done |
| B4 Scene decomposition | `OverlayHost`, `ChoicePresenter`, `FeedbackPresenter`, `TableRenderer` with keyed reconciliation; typed scene changes | XL (10–15 days, 4 PRs) | Done |
| B5 One resource ledger | Printed bakes, card-part bitmaps and text cache under one ledger with the artwork cache; owner sets the combined budget | M (3–4 days) | Done |
| B6 Exit review | Exit metrics measured and compared, documents updated, AOT profile re-recorded | S (1 day) | Done |

Effort is focused engineering time including verification. It is provisional, not a schedule. The total is about 32–44 days.

Allowed statuses are Not started, Started and Done, as in the cross-platform roadmap. A phase is Done when every success criterion has executed evidence or the owner records a scope change.

```mermaid
flowchart LR
    B0["B0 Baseline"] --> B1["B1 Client.Core"]
    B1 --> B2["B2 State machine"]
    B2 --> B3["B3 Input and intents"]
    B3 --> B4["B4 Scene decomposition"]
    B0 --> B5["B5 Resource ledger"]
    B4 --> B6["B6 Exit review"]
    B5 --> B6
```

B5 depends only on B0 and can run alongside B1–B4.

## B0: Baseline and guardrails

Addresses TD-16, TD-19 and the reporting part of TD-04.

- Add client perf counters: full builds, tiles reconciled or created, controls created, visual-tree walks, layout passes and allocated bytes per publication, plus ledger bytes per owner (artwork, printed bakes, card parts, text cache).
- Add a scripted headless scenario to the smoke harness: deal, opening placement, three turns with an Energy attachment, an attack, a list choice, then a result. It writes the counters as a JSON artifact in client CI.
- Emit frame intervals (`TopLevel.RequestAnimationFrame`) as `PocketEngine.Perf` lines during publication bursts and drags. Add a "publication burst" workload to `Measure-AndroidFrames.ps1` next to the drag workload.
- Report printed-card bake bytes and `CardParts` bitmaps in `ReportResources`. Reporting only; the budgets do not change in B0.
- Write down the AOT profile re-record step (command, device and the check that the APK grew as expected).

**Success:** the artifact is produced in CI; baseline values are recorded in a new section of this page; one phone run of the publication-burst workload is recorded *as information* (not as A5 acceptance).

### B0 tooling

- **Counters.** `ClientPerf` (`clients/PocketEngine.Client.Avalonia/ClientPerf.cs`) counts, on the UI thread: change notifications, publications (new display stamps built), full builds, card tiles created and reconciled (reconciled stays 0 until B4), controls in each new scene (counted on its first layout, only when a check or a diagnostic run asks), layout passes, acknowledgements, visual-tree walks by call site, and bytes allocated and milliseconds spent inside `Build` and `AcknowledgeLayout`.
- **Image ledger.** `ClientPerf.Ledger` reports decoded pixel bytes (width × height × 4) now and at peak for the artwork cache, the printed-card bakes (the full-size drawing and its scaled copy counted while a card is baked), the card parts (decoded layers, tinted backgrounds and the kept grey texture) and the text cache. `App.ReportResources` now writes them on a `PocketEngine.Images` line with the managed heap, and the scene counters on a `PocketEngine.Scene` line, after the unchanged `PocketEngine.Resources` line (Android's log keeps only about 1,000 characters of a line). Budgets are unchanged.
- **Scripted scenario.** `PerfScenarioChecks` in the smoke harness (`--perf-only` runs it alone) plays a seeded pocket-v4 match (pikachu-ex against honey-gather, seed 4100, you first, opponent pacing 300 ms): the deal, the opening placement by tap, three of your turns with an Energy attachment and an attack where offered, each followed by the opponent's turn, then the prepared 03-choice deck search (opened, edited twice, answered) and a Concede to the result. It writes `artifacts/perf-scenario.json` (uploaded with the client CI artifacts) and fails if a gated count (publications, full builds, tiles created, controls created, tree walks) goes over its step budget in `clients/perf-budget.json`. Milliseconds and bytes are recorded, never gated.
- **Frame intervals.** With `ClientPerf.FramesEnabled` on (desktop: `--perf`; Android: the intent extra `pocketengine.diagnostics.frames`), each publication or drag starts or extends a `RequestAnimationFrame` sampling window that ends 1.5 s after the last one, then writes one `PocketEngine.Perf` line: workload, frames, median, p95, worst, intervals over 33 and 50 ms and the scene work done in the window; the build times and the intervals follow on `"Kind":"list"` lines of at most 100 values. Turning sampling on also writes a `"Kind":"targets"` line with where the opening candidates, Ready and End Turn are in physical pixels. Sampling keeps the render loop ticking, so it is off in normal play.
- **Phone workload.** `Measure-AndroidFrames.ps1 -Workload publication-burst` launches through the New match sheet, turns on frames and resource sampling, taps the first visible opening candidate and Ready where the app reports them (deals are random, so fixed coordinates miss), taps End Turn once after 3 s and records SurfaceFlinger presents for 15 s while the opponent's paced moves publish, with the in-app `PocketEngine.Perf` lines, the last resource report and `dumpsys meminfo` per run. The drag workload is unchanged.

### Re-recording the AOT startup profile

`startup.aprof` names methods, so it goes stale when startup-path code moves (B1, B2, B4) or Avalonia or .NET is upgraded. On the PC that has the Android toolchain, with the reference phone (Moto G Power, 720 × 1600) connected and unlocked:

1. In `clients/PocketEngine.Client.Android`, add the recorder for this run only: `dotnet add package Mono.AotProfiler.Android`. Do not commit the reference.
2. Build, install and start profiling with the JIT on: `dotnet build -c Release -t:BuildAndStartAotProfiling -p:AndroidEnableAotProfiler=true -p:RunAOTCompilation=false -p:ClientAndroidMode=Baseline -p:ClientAndroidAbi=android-arm64`. If `aprofutil` reports a permission error, add `-p:AndroidNeedsInternetPermission=true`.
3. On the phone, wait for the start screen, tap Start, then the New match sheet's Start, and wait for the opening placement (one launch and one deal, as the first recording did).
4. Stop and collect: `dotnet build -c Release -t:FinishAotProfiling -p:ClientAndroidMode=Baseline -p:ClientAndroidAbi=android-arm64`. The profile lands as `custom.aprof` in the project folder; replace `startup.aprof` with it and remove the package reference.
5. Build the FullAot candidate (`tools/Build-AndroidClient.ps1 -Mode FullAot`) and compare its APK size with the previous FullAot build. The first profile added about 0.9 MB; if the new APK is close to that much smaller, the profile is empty or missed the launch path, so record it again.
6. Run `tools/Measure-AndroidStartup.ps1` (five launches) and compare with the accepted 4.0 s to the start screen and 1.2 s from Start to a deal.

S4 turns these steps into a script.

### B0 baseline (headless, 2026-12-12)

From `PerfScenarioChecks` at 360 × 640, render scale 1, English, text size 1 (Linux headless; three runs agree to within one publication per step). Per publication over the whole match: 1.31 full builds, 12.3 tiles and 337 controls created, 2.5 layout passes, 8.3 visual-tree walks, 2.7 MB allocated in `Build` and `AcknowledgeLayout`, 12.9 ms per build on the PC.

| Step | Publications | Full builds | Tiles created | Controls created | Layout passes | Tree walks |
| --- | --- | --- | --- | --- | --- | --- |
| Deal | 1 | 1 | 5 | 273 | 2 | 7 |
| Opening placement | 1 | 3 | 17 | 550 | 11 | 31 |
| Turn 1: End Turn and opponent | 7 | 8 | 60 | 1,761 | 14 | 46 |
| Turn 2: Energy | 1 | 2 | 18 | 325 | 3 | 6 |
| Turn 2: attack and opponent | 12 | 13 | 130 | 3,712 | 25 | 89 |
| Turn 3: Energy | 1 | 2 | 22 | 342 | 3 | 6 |
| Turn 3: attack and opponent | 9 | 10 | 117 | 2,959 | 18 | 63 |
| List choice: open | 1 | 2 | 23 | 711 | 4 | 15 |
| List choice: two edits | 0 | 2 | 20 | 662 | 4 | 14 |
| List choice: answer | 2 | 2 | 16 | 280 | 3 | 6 |
| Concede to result | 1 | 2 | 16 | 574 | 4 | 16 |

Walks by site over the match: tile gesture binding 128, tile cues 84, eligible-target rectangles 87. A choice edit with no new publication still rebuilds the whole scene (two full builds for two edits).

Image memory, decoded pixels at render scale 1 (peaks over the match): artwork 1.4 MiB, printed-card bakes 10.4 MiB (including the 3 MiB full-size drawing while a card is baked), **card parts 25.3 MiB**, text cache 0.1 MiB. The card parts are decoded at the construction size (745 × 1040) and let go when the bake queue empties, so they are a transient peak, but the largest one, and outside every budget today. Parts do not scale with the screen; art and bakes grow with render scale (a phone at scale 2 holds about four times as many bake and art bytes). The phone numbers follow.

### B0 baseline (Moto G Power, 2026-12-12)

FullAot ARM64 APK of commit `8100007` (32,645,827 bytes), English, text size 1, three runs of each workload with the first as warm-up. The runs used local copies of the scripts that found the opening card on screen and joined cut log lines; the script in this PR now does both itself. Recorded as information, not as A5 acceptance.

**Publication burst** (the opening placement, then the opponent's paced turn, 900 ms per move):

| Measure | Run 2 | Run 3 |
| --- | --- | --- |
| In-app frames, opponent's turn: median / p95 / worst | 17.0 / 32.0 / 234 ms | 17.2 / 27.3 / 325 ms |
| Frames over 50 ms in that window | 15 (7 publications, 8 full builds) | 10 (5 publications, 6 full builds) |
| Full build on the phone | 65–150 ms | 74–107 ms |
| Worst frame after tapping the opening card | 722 ms | 614 ms |
| PSS after the burst | 297,883 KB | 295,232 KB |

A full build costs 65–150 ms on the phone against 13–18 ms on a PC, so every opponent move drops four to nine frames; between moves the table runs at 60 Hz. SurfaceFlinger's own intervals are not usable for this workload, because the table presents only when something changes.

**Image memory after the burst** (decoded pixels at the phone's render scale; the peaks are over the run):

| Owner | Held | Peak | Budget today |
| --- | --- | --- | --- |
| Artwork | 0.7 MiB | 1.6 MiB | 16 MiB |
| Printed-card bakes (19 cards) | 16.0 MiB | 19.0 MiB | 24 MiB, separate |
| Card parts | 0 | 22.3 MiB (19.2 in run 3) | none |
| Text cache | 0.1 MiB | 0.1 MiB | 2 MiB |

Summed peaks come to about 43 MiB. The card parts are the largest single owner and are covered by no budget; they are let go when the bake queue empties. Native heap PSS was 91–93 MB and graphics 44–46 MB. The managed-heap figures were lost to the cut log lines and are not recorded.

**Drag** (the A5 workload, same APK): median 33.07 ms, p95 49.54 ms, worst 49.8 ms, nothing over 50 ms, but about 90% of intervals over 33 ms. The A5 run of 2026-12-05/06 recorded a 16.54 ms median, so the drag now runs at about 30 Hz instead of 60. The hand and the start scene differ from that run (printed cards in the hand landed on 2026-12-11), so this is not yet shown to be a regression; it is for B4 and the A5 follow-up re-measure to confirm.

## B1: Portable client core

Addresses TD-14, TD-13, TD-05 and TD-08.

- Create `PocketEngine.Client.Core` (net8.0, no packages), referenced by `PocketEngine.Client.Avalonia` and by `PocketEngine.Tests`.
- Move `ClientSession`, `DisplayStamp`, `MatchDecks`, the logic half of `ChoiceSurfaces.cs` (`ChoiceDraft`, `Classify`, `IsSupported`), `NewMatchPreferences` and the opening-draft helpers. Startup markers go through an interface, so Core does not depend on `StartupTrace`.
- Expose `CanSubmit`, `Closing` and the current draft on `ClientSession`, so the scene no longer reaches into `MatchController`.
- Project only the language on screen; project the other when Settings switches.
- Add `SettingsStore` for language and text size beside the deck picks.
- Add an architecture test: Core references neither Avalonia nor any client assembly.

**Success:** the moved code's existing smoke checks pass; new portable tests cover admission, choice drafts and settings on Ubuntu and Windows; startup is unchanged after the AOT profile is re-recorded.

### B1 result (2026-12-12)

- **Assembly.** `src/PocketEngine.Client.Core` (net8.0, no packages, references App only) is in `PocketEngine.sln` and `clients/PocketEngine.Clients.slnx`. It lives under `src/` because APP-12 forbids a portable project from referencing `clients/`. The client projects import its namespace globally, so the scene's code reads as before.
- **Moved.** `ClientSession`, `DisplayStamp` and `MatchDecks`; `ChoiceDraft`, `ChoiceEntry`, `ChoiceLayout`, `Classify` and `IsSupported` (the choice count wording stays in the scene as `ChoiceDraftText.CountText`, since it reads the scene's text table); `NewMatchPreferences`; the scenario names (`ClientScenarios`, which `SceneResources` aliases). The opening helpers became `OpeningDraft` (tap target, move, Bench limit), which `BattlefieldView.Opening.cs` now calls. Startup markers go through `IClientDiagnostics`; the app passes `StartupTrace.Diagnostics`, checks pass nothing.
- **TD-13.** `ClientSession` exposes `CanSubmit`, `Closing`, `ChoiceDraftAnswer` and `CurrentStamp`. No scene file reads `Controller` any more (`App.ReportResources` included).
- **TD-05.** A publication projects only the language last asked for; the other is projected when first asked for and kept until the next publication. In the perf scenario, allocation on the UI thread over the deal and the first two turns fell from 137 MiB to 129–132 MiB.
- **TD-08.** `SettingsStore` keeps the language and the text size in `settings.json` beside `new-match.json` (`ClientStorage` is their shared folder). The app opens with the stored settings and saves them when Settings changes them, so they now survive a restart and an Android activity recreation. A missing, corrupt or unknown file reads as English at Standard text. Checks that build their own views are unaffected.
- **Tests.** `ClientCoreTests` in the portable suite: APP-13 boundary, admission (surface, acknowledgement, peek, suspend, replaced surface, a sent stamp), one-language projection, choice drafts against the prepared 03-choice, 04-yes-no and 05-board-pick, draft editing and malformed choices, the opening placement through the engine, and settings round-trips. APP-2 now allows the scene to reference Client.Core.
- **No regression (headless, Linux).** The smoke harness gives the same results as on the B0 code up to the large-text checks; on this Linux container both the B0 code and B1 then stop in `ResourceChecks` with an `OutOfMemoryException` (it is a Windows-CI check today; not caused by B1). The text cache, resource workload, perf scenario and contract sections pass when run alone. The perf scenario keeps the B0 shape: full builds per step stay within one of B0's on every step (2 per list-choice step, as before), and three B1 runs give 47–48 full builds, 449–454 tiles, 295–305 tree walks against 48, 454 and 298 for B0, within the run-to-run variation of the opponent's turns.
- **Windows client CI** (PR 98): the desktop job's full smoke harness, the three Android builds and the Ubuntu portable suite pass.
- **AOT profile and startup (Moto G Power, 2026-12-13).** `startup.aprof` re-recorded on the B1 code (2,766,966 → 2,764,692 bytes; it now names the methods that moved to Client.Core). The FullAot arm64 APK is 32,674,597 bytes with either profile (alignment padding; no 0.9 MB drop, so the profile covers the launch). Five launches each, B1 code:

  | Median (samples, ms) | New profile | Old profile | Accepted |
  | --- | --- | --- | --- |
  | Launch to start screen | 4,177 (4,380 / 4,177 / 4,383 / 4,150 / 4,169) | 4,200 (4,432 / 4,116 / 4,200 / 4,593 / 4,197) | 4.0 s |
  | Start to deal | 1,135 (1,130 / 1,330 / 1,198 / 1,135 / 1,128) | 1,177 (1,177 / 1,176 / 1,635 / 1,161 / 1,227) | 1.2 s |

  The new profile is no worse than the old one. The start screen is about 0.2 s over the accepted 4.0 s with either profile; the B0 code was not measured in the same session, so whether that is B1 or day-to-day variation is not shown. Publication burst (information): median 17.0–17.2 ms, p95 22–39 ms, full builds 62–138 ms on the phone, in line with B0.
- **Found while measuring.** `Measure-AndroidFrames.ps1 -Workload publication-burst` misses its taps: the reported targets leave out the 77 px status bar, and End Turn's position is reported while the opening tray is up (it moves from y 646 to 721 once play starts). The runs above used a corrected local copy. Fixed in the same PR: the Android host passes the table's position on the screen (`ClientPerf.ScreenOffset`) before frame sampling starts, the table reports its targets again once the opening placement has left and play is laid out, and the script taps End Turn at that second report. `PerfScenarioChecks` checks that the second report matches End Turn.
- **Done (owner, 2026-12-13).** The owner accepted the 4.18 s start screen as within day-to-day variation and marked B1 Done. 

## B2: Scene state machine

Addresses TD-06, TD-11, TD-15 and TD-07 (after an owner decision).

- Implement the surface, match-phase and admission machines in Core, following the audit's §4.3. Publish the transition table as a page under `docs/client/architecture/`.
- Add invariant tests for the six invariants in the audit (no submission without admission for the displayed stamp; leaving Ready cancels gestures and targeting; Back order; same-token continuity; feedback shown once; Closed and LoadFailed admit nothing). Use a fake `TimeProvider` and a fake session.
- Extract `SceneCoordinator` from `BattlefieldView` (attach and detach, `SessionChanged`, `AcknowledgeLayout`, `SurfaceChanged`, admissions, `RunFlow`). It replaces generation guards with state-scoped tokens.
- Extract `ClientHost` to own what `App` keeps in statics today (`ProcessSession`, the artwork cache, surface activity, the resource timer, the view factory override).
- Move startup instrumentation into a diagnostics observer called at state transitions.
- **TD-07 (owner decision 2026-12-12):** a desktop window that loses focus keeps the table live; the table suspends only when the window is minimized (and, on Android, when the app goes to the background).

**Success:** invariant tests pass in the portable suite; the smoke harness passes unchanged; `BattlefieldView` no longer declares lifecycle flags.

### B2 result (2026-12-13)

- **Machines.** `SceneStateMachine` in Client.Core (`SceneStates.cs`, `SceneStateMachine.cs`) holds the surface machine (Detached, Loading, Ready, Suspended, LoadFailed), the match phase read from the session after every change (NoMatch, Starting, Opening, Waiting, MyTurn, Targeting, Choosing, Result, Closed) and admission (Blocked, Unacknowledged, Admitted; `ClientSession.CanAdmit` is now `Admission(stamp) == Admitted`, the same rule). It talks to the session through `ISceneSession`, which `ClientSession` implements. The transition tables, the phase rules, Back's order and the invariants are on a new page, [Scene state machine](../architecture/scene-state-machine.md); a portable test keeps the page's tables and the code's the same.
- **Tokens.** Each render gets a `SceneToken`, a child of the surface's token; every closure the view builds holds one. The view's `_generation` counter (16 captures, 27 comparisons) is gone.
- **`SceneCoordinator`** (TD-06) now owns attach and detach, the content load, session changes, layout acknowledgement and admission refresh, the host's surface, the display watchdog and `RunFlow`. `BattlefieldView` declares no lifecycle flag (`_attached`, `_suspended`, `_renderPending`, `_generation`, the watchdog and the startup flags are gone); a portable test checks it.
- **`ClientHost`** (TD-11) owns the session, the artwork cache, surface activity, the resource report and timer, the feedback clock and the view factory override. `App`'s statics are now forwards to `ClientHost.Process`, so Android, the resource probe and the smoke checks are unchanged. The settable static timings on `BattlefieldView` stay until B4's `FeedbackQueue`.
- **`SceneDiagnostics`** (TD-15) is the machine's observer: the startup markers, layout and build timing per startup phase and the one-off log lines moved out of the view. The smoke harness writes the same startup markers in the same order. A phase move the table does not list is logged as `PocketEngine.Scene unexpected phase move`; the full smoke run logged none.
- **TD-07.** A desktop window that loses focus keeps the table live; only a minimized window suspends it (`App.CreateDesktopWindow` watches `WindowState` instead of `Activated`/`Deactivated`). Android is unchanged.
- **Tests.** `SceneStateMachineTests` (13 portable tests): the surface table move by move, the page, the phase rules, a seeded real match from New match through three turns, a concede, Play again and close that moves only along the table, render coalescing and tokens, and the six invariants of the audit with a fake session and a fake `TimeProvider` (invariant 1 also against a real session). Invariant 4 is kept by publication stamp, as the table always has, not by decision token, which would keep a drawer open over the opponent's moves; that change is left for an owner decision in B4. Invariant 5 covers the card moments, which now take their first-shown time from the machine's `FeedbackLedger`; the banners keep their timers until B4.
- **Found while extracting.** A malformed choice with no option list (INT-15 "missing-options") made the printed-card prebake throw part-way through a render; the old view hid it behind its generation guard. The prebake now skips the cards of a choice the table cannot answer, and a render failure after the content loaded is recorded through `ClientErrors` instead of being taken for a load failure.
- **No regression (headless, Linux).** The full smoke harness prints the same check lines as main up to the large-text checks, where both stop in `ResourceChecks` with the known Linux `OutOfMemoryException`; the text cache, resource workload, table contract, card renderer and contract sections pass when run alone, as on main. The perf scenario passed three runs out of three within `perf-budget.json`, with counts in main's range (one run of main's own code went over on `turn-2-energy` tree walks, 12 against 10, the timing jitter the budget allows for elsewhere; not caused by B2).
- **Windows client CI** (PR 99): the desktop job's full smoke harness, the three Android builds and the Ubuntu portable suite pass.
- **AOT profile and startup (Moto G Power, 2026-12-13).** `startup.aprof` re-recorded on the B2 code (2,764,692 → 2,779,793 bytes, 22,015 methods). The FullAot arm64 APK is 32,707,365 bytes with the new profile and 32,699,173 with the old one (no 0.9 MB drop, so the profile covers the launch). Five launches each, B2 code; the old-profile APK was built with `--no-incremental`, because an incremental FullAot build does not notice a changed `startup.aprof`:

  | Median (samples, ms) | New profile | Old profile | B1 | Accepted |
  | --- | --- | --- | --- | --- |
  | Launch to start screen | 4,282 (4,282 / 4,183 / 4,242 / 4,439 / 4,288) | 4,228 (4,444 / 4,190 / 4,210 / 4,519 / 4,228) | 4,177 | 4.0 s |
  | Start to deal | 1,240 (1,166 / 1,240 / 1,089 / 1,292 / 1,291) | 1,155 (1,089 / 1,145 / 1,450 / 1,211 / 1,155) | 1,135 | 1.2 s |

  The two profiles are within run-to-run noise of each other. Against B1 the start screen is 50–100 ms slower and the deal 0–100 ms slower; the start screen is over the accepted 4.0 s with either profile (as B1's was), and the new profile's Start-to-deal median is 40 ms over 1.2 s while the old one's is under. Both are well inside the measuring script's own 2.0 s target.
- **Done (owner, 2026-12-13).** The owner accepted the startup numbers above as day-to-day variation, as for B1, and marked B2 Done.

## B3: Input and intents

Addresses TD-09, TD-10 and TD-17.

- Add a `PointerRecognizer` that holds the tap slop, the 300 ms hold and the 300 ms mouse-only hover in one place, and produces Tap, Hold, Hover, DragStart, DragMove, Drop, Cancel and Back gestures for mouse, touch and pen. Keys (Enter, Space, Escape) and Android Back feed the same gestures.
- Add a `HitTester` over the stage's layout and target snapshots and a typed slot registry. No logic matches control names.
- Add the `IntentRouter` in Core: gesture, target and match phase map to an intent. Table-driven tests follow the design package's interaction table.
- Remove pointer handling from `CardTile` and `BattlefieldView.Gestures.cs`. Intents go through the coordinator with a correlation id that `ClientErrors` records.

**Success:** intent-table tests pass in the portable suite; the gesture and interaction smoke checks pass; a native Windows drag and an Android touch walkthrough of the prepared turn pass.

### B3 result (2026-12-13)

- **Pipeline.** In Client.Core (`src/PocketEngine.Client.Core/Input/`): `PointerRecognizer` holds the slop (6 px mouse or the platform's, 10 dp touch and pen), the 300 ms hold (touch, pen) and the 300 ms hover (mouse only) and produces Down, Tap, Hold, HoldEnd, HoverEnter, Hover, HoverEnd, HoverExit, DragStart, DragMove, Drop, Cancel and Back; Enter, Space, Escape and Android Back feed the same gestures. `TableHitTest` hit-tests drops over the stage's target snapshot and a typed pick-slot registry. `IntentRouter` maps gesture, typed target and the table's facts (match phase, admission, targeting, drafts) to an intent through an ordered rule table. The page [Input and intents](../architecture/input-and-intents.md) publishes the table; a portable test keeps the page and the code the same.
- **Client.** `TableInput` is the one adapter: it reads every pointer, key and Back event at the view and names targets through `InputTargets`, a typed registry (a tile's `Kind`, an attached target on Bench slots, placed picks, the orb, the hand area, the scrim and the error notice). `CardTile` and `HandFan` take no input any more, and `BattlefieldView.Gestures.cs` reads no pointer: it routes gestures, carries out intents and draws a carry. No scene logic matches control names (the parked card, the pick slots, Ready and the drawer's scroller are typed or fields); the names stay as the smoke harness's contract (TD-09, TD-10).
- **Correlation ids (TD-17).** Every session operation goes through `SceneCoordinator.Dispatch(intent, operation)` with the next correlation id; `ClientErrors` records the id and the intent's kind with a failure. The coordinator's `async void RunFlow` and `async void Attached` are gone.
- **Tests.** `InputIntentTests` (11 portable tests): the recognizer with a manual clock (tap, hold, thresholds, carry, second pointer, capture loss, hover, keys, redraws), the hit test, 75 routing cases drawn from the interaction table's rows (every rule reached), the same gestures from mouse, touch, pen and keys giving the same intents with no pointer kind reaching the router, the page, and a source check that only `TableInput` reads pointers, that the scene keeps no timers, thresholds or name-matching logic of its own and that the client has no `async void`.
- **No regression (headless, Linux).** The gesture, interaction, choice, setup, playable, new-match, match-flow and moments checks pass, as do the text cache, resource workload, table contract, card renderer and contract sections and the perf scenario. The full smoke run stops in `ResourceChecks` with the known Linux `OutOfMemoryException`, as main does. One alignment with the interaction table: a second pointer now also ends a press or hold that has not become a carry.
- **Perf scenario.** Gesture binding no longer walks the visual tree: tree walks over the scripted match fell from about 300 (B0: 298, 128 of them binding gestures) to 156, and `turn-2-energy` now walks 2 times against its budget of 10. Builds, tiles and controls are unchanged (48 full builds, 452 tiles). The budgets are unchanged.
- **Windows client CI** (PR 100): the desktop job's full smoke harness, the three Android builds and the Ubuntu portable suite pass.
- **Native Windows (2026-12-13, desktop Release of `9471d47`, real mouse).** A Basic dragged to an empty Bench slot lands there; a card let go on the stage away from targets parks at the left edge and a click on the table cancels it; the Energy orb dragged to the Active attaches; a 300 ms hover shows the Full preview; Escape during a drag and a right-click on a parked draft cancel with no move; minimize and restore keep the table. **Found:** a right-click while the left button still carried a card did not cancel the drag, because Windows reports a second mouse button as a move, not a press. Fixed in the same PR (`TableInput` reads it from the move); the interaction smoke check now right-clicks during a drag with the left button held, and failed before the fix.
- **Android touch walkthrough (Moto G Power, 2026-12-13, FullAot arm64 of `9471d47`, 32,748,325 bytes, 40,960 more than B2's).** Start and New match's Start; the opening's Active by tap and a Basic dragged onto Bench 1, then Ready; the Energy orb dragged to the Active; a Basic dragged to the Bench; a sideways swipe on the hand starts no drag; the first hold expands the hand and a second hold previews a card; Android Back cancels a parked draft and keeps the app open; End Turn; Rare Candy dropped in the play zone plays it (its one offer). No `PocketEngine.Error`, unexpected phase move or fatal line in the log.
- **Startup (same APK, five launches, profile not re-recorded).** Launch to start screen median 4,010 ms (3,961–4,044; B2 4,282, accepted 4.0 s); Start to deal median 1,216 ms (1,099–1,309; B2 1,240, accepted 1.2 s). No slip, so the profile stays as B2 recorded it.
- **Ready for the owner's acceptance.** Every success criterion has executed evidence; the right-click fix is checked headless, not yet again by hand on Windows.
- **Windows hand checks done (owner, 2026-12-17),** the right-click fix included. B3 is Done.

## B4: Scene decomposition and incremental rendering

Addresses TD-01, TD-02, TD-03 and TD-12. Four PRs, in this order:

1. `OverlayHost`: drawers, inspection and the offer chooser, with one overlay stack for Back and Escape. New match, Settings, menu and Concede become small content builders.
2. `ChoicePresenter`: the Board, Hand, List and Confirm treatments and the opening placement.
3. `FeedbackPresenter` with a Core `FeedbackQueue`: moments, coin, reveal and first-turn banners, the waiting pill, the error notice and the result banner, keyed by session and event sequence and timed by `TimeProvider`. The settable static timings go away.
4. `TableRenderer`: stage and hand with tiles reconciled by instance id. Typed scene changes from the coordinator. Only a scope change rebuilds; interaction and busy changes update cues and admission only. Tiles are registered once per render, so no layout pass walks the visual tree.

**Success:** `BattlefieldView` is at most about 400 lines with no partial files; the B0 counters show zero full builds for same-scope publications and zero visual-tree walks per layout pass; the smoke harness passes, with name-based checks replaced by component-level checks where the component now exposes the state.

### B4 result (2026-12-13)

- **One PR, not four.** The four steps landed together on one branch: the components share one context (`TableContext`) and the incremental update needs all four in place before any count moves, so separate PRs would each have carried a temporary adapter.
- **Components** (`clients/PocketEngine.Client.Avalonia`). `BattlefieldView.cs` is now a composition root of 257 lines in one file (the 8 partial files are gone); it projects the publication, asks the coordinator what changed and hands the render to the components in order. `OverlayHost` (drawers, inspection and the offer chooser on one layer, one entry for Back and Escape) with `TableSheets` (menu, Concede, Settings), `NewMatchSheet` and `OfferActions` as content builders; `ChoicePresenter` (Board, Hand, List and Confirm treatments and the opening placement, 600 lines) with `ChoiceAnswers` (Yes/No and the side panel's text list); `FeedbackPresenter` (moments, coin, reveal and first-turn banners, the waiting pill, the error notice and the result banner); `TableRenderer` (stage and hand); `TableInteraction` (B3's gesture code: carry, preview, parked card); `SidePanels` (docks, tabs, Battle Log and match status).
- **Incremental rendering.** The coordinator's `BeginRender` result maps to a typed `SceneChange` (Core, `SceneChanges.Of`): only the first render, another match, or a replaced table (paused, loading, a language or text-size change) rebuilds. A new publication in the same match reconciles the stage's items and the hand by instance id, keeping each tile whose card draws the same (`CardEquality` in Core, which compares the presentation records' arrays by content; a portable test fails when a property is added to them and not compared). The same publication again (a draft edit, targeting, busy) refreshes only cues, admission and the layers whose own key changed: the choice layer redraws only when its stamp, draft, validation, targeting, busy or peeking changed. The same publication keeps its render token while live, so kept controls stay authorized. Admission updates are owned per component, so a layer that is not redrawn keeps its controls' admission. Tiles are registered once per render (stage, hand, list-pick candidates, the carry and the parked card), and cues, eligible rectangles and the dim are computed from that registry: no layout pass walks the visual tree.
- **Feedback queue (TD-12).** `FeedbackQueue` in Core times the moments, banners, waiting pill and error notice on the scene's `TimeProvider`, keyed by session and event sequence (moments) or session (banners). The timings are a `FeedbackTimings` record on `ClientHost.Feedback`; the settable statics `BattlefieldView.MomentTime` and the banner and notice times are gone (the moments smoke check sets a longer time on its own host).
- **Perf scenario (headless, three runs).** Against B3 on main: full builds 47 → 2 (the deal and the prepared choice scenario, both another match), visual-tree walks 160 → 0, tiles created 447 → 40–43, build allocation in the scripted window about 84 → 12 MB. `ControlsCreated` now counts controls as they load (a class handler on `Loaded`) instead of walking each new scene on its first layout, so an update counts only what it drew new: about 1,880 over the scenario. `clients/perf-budget.json` is lowered: `FullBuilds` exact (0 on every same-scope step), `TreeWalks` 0, tiles and controls the most seen plus 25% and 2; publications unchanged. The perf JSON now also reports `Updates`.
- **Found in review.** Android Back was the table's only while an overlay was open or a card was targeting (`SceneBack.Handles`), although the Back order cancels a carry first: Back during a drag that starts no targeting (a list-pick candidate, an opening card) or while peeking went to the platform and left the app. `Handles` now follows `Next`'s order. The interaction and choice smoke checks raise the real `BackRequested` event during a hand-card drag and a list-pick drag; the pick check fails on the old rule.
- **Found while splitting.** The hover-preview smoke check also failed on a hidden overlay layer left with an inspection's light scrim; the layer now returns to its drawer scrim when closed. A list-pick candidate glowed only after a tree walk; candidates are now registered tiles.
- **Tests.** `SceneDecompositionTests` (7 portable tests): the scene-change rule, the same-publication token, the feedback queue on a fake clock (moments once and expiring across redraws and a language change; coin, reveal and first-turn banners once per match; waiting delay; notice replacement and expiry), `CardEquality` with its property coverage, and a source check (the view is one file of at most about 400 lines, no scene component is over 600 lines or walks the tree, no settable static timing). `SceneStateMachineTests` and `InputIntentTests` now read the component files, and the Back test checks `Handles` against `Next` for every case. A new smoke section, `ReconciliationChecks` (`--reconciliation-only`), changes the presentation under a drawn table through the view's render path and checks the controls: a damaged card gets a new tile, a promoted card fills the Active slot and its Bench slot clears, a card that left play has no tile, unchanged cards keep their control instances, and a changed hand keeps the model's order with each card's visible part hitting that card; it fails when `CardEquality` ignores damage. The moments check also requires each moment still on screen at a later publication to be laid out over its slot (30 to 40 such checks per language in a run).
- **No regression (headless, Linux).** The full smoke harness prints the same check lines as main up to the large-text checks, where both stop in `ResourceChecks` with the known Linux `OutOfMemoryException`; the text cache, resource workload and contract sections pass when run alone, and the perf scenario passed three runs out of three within the lowered budget.
- **Windows client CI** (PR 101): the desktop job's full smoke harness, the three Android builds and the Ubuntu portable suite pass.
- **Phone (Moto G Power, 2026-12-13, FullAot arm64 of `6acf5e7`, 32,797,477 bytes, 49,152 more than B3's).** Publication burst, run 1 as warm-up; the PC had no PowerShell 7, so the scripts ran as Windows PowerShell 5.1 copies that differ only in paths, process arguments and quoting.

  | Measure | Run 2 | Run 3 | B0 (runs 2 / 3) |
  | --- | --- | --- | --- |
  | In-app frames, opponent's turn: median / p95 / worst | 17.15 / 18.73 / 217 ms | 17.17 / 19.14 / 297 ms | 17.0 / 32.0 / 234 and 17.2 / 27.3 / 325 ms |
  | Frames over 50 ms in that window | 10 | 4 | 15 / 10 |
  | Publications / full builds in that window | 9 / 0 | 5 / 0 | 7 / 8 and 5 / 6 |

  Every frames window of the three runs, the opening placement's included, had no full build. The p95 fell from 27–32 ms to about 19 ms; the remaining slow frames are not builds. In run 3 the app went second, so the opponent's turn shared its window with the opening placement, whose first interval (649 ms, as run 2's placement window's 670 ms) is left out above. No `PocketEngine.Error`, unexpected phase move or fatal line in any log.
- **AOT profile (same phone).** `startup.aprof` re-recorded on the B4 code (2,779,793 → 2,802,599 bytes, 22,191 methods; one launch and one deal through adb taps). The FullAot APK with it is 32,805,669 bytes, 8,192 more than with B3's profile (no 0.9 MB drop, so the profile covers the launch). Five launches each:

  | Median (samples, ms) | New profile | B3's profile (control) | B3 | Accepted |
  | --- | --- | --- | --- | --- |
  | Launch to start screen | 4,283 (4,602 / 4,122 / 4,149 / 4,510 / 4,283) | 4,165 (4,438 / 4,048 / 4,186 / 4,145 / 4,165) | 4,010 | 4.0 s |
  | Start to deal | 1,072 (1,072 / 1,146 / 1,171 / 1,059 / 993) | 1,073 | 1,216 | 1.2 s |

  Start to deal is about 140 ms faster than B3 with either profile. The start screen is 150–270 ms over 4.0 s with either profile, whose samples overlap, so the profile is not the cause; B2 measured 4,282 ms on the same phone and the owner accepted that as day-to-day variation. The phone was charging over USB at 92% and 25 °C.
- **Startup accepted (owner, 2026-12-13).** The owner accepted the 4,283 ms launch to the start screen.
- **Walkthroughs (owner, 2026-12-13).** The owner walked through the B4 build by hand on the Moto G (touch: opening placement and reveal, Energy and Bench drags, Android Back during a drag, the opponent's turn and its moments, menu, Battle Log and inspection closed with Back, a list pick) and on Windows (mouse: Bench drag, park and cancel, Energy drag, hover preview, Escape during a drag, minimize and restore); everything behaved as before.
- **Done (owner, 2026-12-13).** Every success criterion has executed evidence; the owner marked B4 Done.

## B5: One resource ledger

Addresses TD-04.

- Add `ResourceManager` as the single owner of the process ledger. `ArtworkCache` keeps its contract and code. Printed-card bakes, `CardParts` layers and tinted copies, and the text cache report and reserve through the same ledger.
- Run the headless resource gallery and workload checks with the combined ledger.
- **Owner decision, deferred until B0's profiling is in (2026-12-12):** the combined Android image budget (today 16 MiB artwork plus a separate 24 MiB bake budget, plus card parts that nothing accounts). The owner sets it from B0's measured numbers.

**Success:** no image pixels held by the client are outside the ledger; teardown reaches zero owned bytes for every owner; the owner records the budget.

### B5 result (2026-12-17)

- **`ResourceLedger`** (`src/PocketEngine.Client.Core/ResourceLedger.cs`, portable) keeps one account of client memory by owner (artwork, printed bakes, card parts, text cache) under one combined budget, with an optional cap per owner inside it. `TryReserve` is for memory the client can do without (an art decode that shows its placeholder and retries, a prebake, a cached text run): it fails past the owner's cap or the budget. `Charge` is for memory it cannot do without (the parts a card is drawn from, a bake a face on screen waits for): it is always counted, and an overdraft is recorded when the budget is still passed. Either one first asks the other owners to give back memory they hold idle, the cheapest to make again first: text runs, then card parts (only while nothing is being baked), then art no one leases, then bakes no face holds. The ledger never holds its lock while it calls an owner, and owners called from another owner's thread never wait (the artwork cache uses `Monitor.TryEnter`; the bakes, parts and text give back only on the UI thread and otherwise later), so no owner can deadlock another.
- **`ResourceManager`** (`clients/PocketEngine.Client.Avalonia/ResourceManager.cs`) owns the process ledger: the combined budget (Android and desktop constants), the text cache's 2 MiB cap, `Unaccounted` (where an owner's own count differs from the ledger's) and `ReleaseIdle`. The resource report writes a `PocketEngine.Ledger` line after the `PocketEngine.Images` line.
- **Owners.** `ArtworkCache` keeps its contract and its own cap (16 MiB Android, 64 MiB elsewhere); with a shared ledger every byte it reserves or owns is also reserved there, and when the shared budget denies a decode it retries when another owner releases. A cache built without a ledger keeps a private one, as before (the resource checks' caches). The process cache, every `BattlefieldView` that makes its own, and the resource workload's cache use the process ledger. `PrintedCards` charges the full-size drawing and the scaled copy before each is made, releases them when they are let go (and on a failed bake), skips a prebake that does not fit the combined budget (a face that needs it bakes it then) and keeps its 24 MiB trim. `CardParts` charges every decoded layer, tinted background and the kept grey texture. `SceneTextBlock` reserves each cached run; one that does not fit is shaped uncached, as one over its cap already was.
- **Found while accounting.** B0's ledger counted only the Full card's parts: the board card's construction (PR #107) decodes its own layers and tints, about 10 MiB more at the peak of the headless scenario, which nothing reported. `CardParts.HeldBytes` and the ledger now include them.
- **Checks.** `ResourceLedgerTests` (5 portable tests, the budget setter included): caps and budget, cross-owner give-back order, required charges and overdrafts, peaks, denials and underflows, and concurrent balance. The perf scenario now requires after every step that no owner holds memory outside the ledger, and after the match that teardown leaves zero bytes for every owner; it reports the combined peak against the budget. The resource workloads run with the combined ledger, check the gallery is fully accounted and within the budget, and require zero bytes for every owner after the stop.
- **End-to-end give-back and retry (review follow-up, 2026-12-17).** `LedgerChecks` in the smoke harness (`--ledger-only`, and in the full run after the perf scenario) runs on the process ledger with the budget lowered. Deferred: three idle bakes fill the budget, a Full art decode on the decoder thread is denied (the bakes can give back only on the UI thread, so they do it later), and the art on screen retries by itself and draws (Missing, BudgetUnavailable, Ready) inside the budget. Immediate: idle art fills the budget and a bake charged on the UI thread takes its room at once. Both end with nothing outside the ledger and teardown to zero. Writing it found a race, now fixed: when memory came back after the shared budget denied a decode but before its waiters had the result, the version they held already counted that release, and the art could wait until some later release. The cache now counts ledger releases and moves the version on once more after the waiters hear of the denial. The check passes with and without that window being hit (it is not forced headless). `ResourceLedger.SetBudget` lets the owner's setting, and the check, change the budget.
- **Headless numbers (Linux, 360 × 640 at scale 1).** Owner peaks summed 49 MiB (art 1.4, bakes 11.2, parts 36.3 MiB with the board card's); the most held at the same moment was 46.8 MiB, inside the 128 MiB desktop budget, with no denials or overdrafts. Scene counts are in main's range and within `perf-budget.json`.
- **No regression (headless, Linux).** The portable suite passes (3,055 tests). The full smoke harness prints the same check lines as main up to the large-text checks, where both stop in `ResourceChecks` with the known Linux `OutOfMemoryException` (main's `--resources-only` stops the same way here); the text cache, resource workload, perf scenario and contract sections pass when run alone.
- **Phone run (Moto G Power, 2026-12-17).** PR #108 at 0173c83, FullAot arm64 Release, `Measure-AndroidFrames.ps1 -Workload publication-burst` (a Windows PowerShell 5.1 copy differing only in paths, quoting and argument passing), five samples; run 2's Start tap missed in the first batch, so runs 2–5 were taken one at a time. Peaks from the `PocketEngine.Ledger` lines, in MiB:

  | Run | Combined | Card parts | Printed bakes | Artwork | Text |
  | --- | --- | --- | --- | --- | --- |
  | 1 | 43.1 | 26.8 | 17.2 | 1.5 | 0.1 |
  | 2 | 50.5 | 31.6 | 20.4 | 1.6 | 0.1 |
  | 3 | 43.0 | 26.5 | 16.8 | 1.5 | 0.1 |
  | 4 | 47.9 | 31.6 | 17.4 | 1.6 | 0.1 |
  | 5 | 53.9 | 34.5 | 20.1 | 1.6 | 0.1 |

  No denials, overdrafts or underflows; the ledger fell back to 14–18 MiB after each peak; PSS 309–324 MiB. Frames pooled over the runs: in-app median 17.1 ms, p95 34.9 ms, the longest stall per run 459–818 ms. Battery 34–35% charging over USB, 26.5–26.8 °C. The runs cover the opening turns without inspecting a card, and the report comes every 10 s, so about the last 5 s of each 15 s run are not sampled. Card parts are the largest owner and have no cap of their own.
- **Combined budget (owner, 2026-12-17).** 96 MiB on Android (`ResourceManager.AndroidBudgetBytes`), 128 MiB elsewhere. The phone's 53.9 MiB peak fits 64 MiB, but the owner chose the looser budget for assets that do not exist yet (backgrounds, coins) and larger decks and Benches. The old separate caps (16 MiB art, 24 MiB bakes, 2 MiB text) stay inside it.
- **Every success criterion has executed evidence:** nothing outside the ledger (perf scenario, resource workloads, `LedgerChecks`), teardown to zero for every owner (the same), the budget recorded by the owner. B5 waits for the owner to mark it Done. `startup.aprof` needs no re-record for B5 (no startup-path code moved beyond the ledger's calls).

## B6: Exit review

| Measure | Audit baseline (2026-12-12) | Exit target |
| --- | --- | --- |
| `BattlefieldView` size | 2,298 lines, 9 partial files, 104 fields, 958 decision points | ≤ 400 lines, 1 file |
| Largest scene-layer component (card renderer excluded) | 2,298 lines | ≤ 600 lines |
| Full builds per same-scope publication | ≥ 1 | 0 |
| Visual-tree walks per layout pass | ≥ 3 | 0 |
| Client logic tested by the portable runner | none | state machines, intent table, drafts, settings |
| Image memory outside the ledger | printed bakes (24 MiB budget) and card parts | none |
| Gesture thresholds defined in | 2+ places | 1 |
| Startup on the phone | 4.0 s to start screen, 1.2 s Start to deal (accepted) | Not worse beyond run-to-run noise, after the AOT profile is re-recorded; one five-launch series if the owner wants it |

Record the result here and add a decision-register entry for the scene architecture (proposed as D22) once the owner accepts it.

### B6 result (2026-12-17)

Measured on `main` at 6404670 (B5 merged).

| Measure | Audit baseline (2026-12-12) | Exit target | Measured | Met |
| --- | --- | --- | --- | --- |
| `BattlefieldView` size | 2,298 lines, 9 partial files | ≤ 400 lines, 1 file | 264 lines, 1 file | Yes |
| Largest scene-layer component (card renderer excluded) | 2,298 lines | ≤ 600 lines | 600 (`ChoicePresenter`); next `BattlefieldStage` 560, `TableInteraction` 481, `FeedbackPresenter` 445 | Yes, at the limit |
| Full builds per same-scope publication | ≥ 1 | 0 | 0 on every same-scope step; 2 over the scenario, both another match (the deal and the prepared choice) | Yes |
| Visual-tree walks per layout pass | ≥ 3 | 0 | 0 over the scenario | Yes |
| Client logic tested by the portable runner | none | state machines, intent table, drafts, settings | `SceneStateMachineTests` (13), `InputIntentTests` (11), `SceneDecompositionTests` (7), `ResourceLedgerTests` (5) and B1's drafts, session adapter and settings tests | Yes |
| Image memory outside the ledger | printed bakes (24 MiB budget) and card parts | none | none: the perf scenario checks after every step, `LedgerChecks` and the resource workloads | Yes |
| Gesture thresholds defined in | 2+ places | 1 | `InputTiming.Default` in Client.Core (`Input/InputModel.cs`); `TableInput` only raises the mouse slop to the platform's | Yes |
| Startup on the phone | 4.0 s, 1.2 s (accepted) | Not worse beyond run-to-run noise, after the AOT profile is re-recorded | Start screen median 4,286 ms with main's profile and 4,377 ms with a new one; Start to deal 1,160 and 1,105 ms (ten launches each) | Yes: Start to deal within 1.2 s; the start screen accepted by the owner (2026-12-17) |

- **Source counts.** `wc -l` on `clients/PocketEngine.Client.Avalonia`; the card renderer (`PrintedCard` 920, `CardFace` 798, `CardParts` 486) is excluded as the target says. `SceneDecompositionTests` keeps the view and the scene components to these limits.
- **Perf scenario (headless, Linux, three runs).** Every run passes within `clients/perf-budget.json`: 12 steps, 37–38 publications, 2 full builds, 40 tiles and 1,724–1,729 controls created, 78–79 layout passes, 0 visual-tree walks. Image peaks summed 48.9–49.0 MiB (art 1.4, bakes 11.2, parts 36.3); the most held at once was 46.8 MiB of the 128 MiB desktop budget, and teardown left 0 bytes in the ledger. Against the B0 baseline: full builds about 48 → 2, tree walks about 300 → 0, tiles created about 450 → 40.
- **Other checks (headless, Linux).** The portable suite passes (3,055 tests). `--ledger-only` and `--reconciliation-only` pass.
- **AOT profile and startup (Moto G Power, 2026-12-17).** Measured at `64046707` (main), FullAot arm64 Release. `startup.aprof` was re-recorded by the steps above (one launch and one deal through adb taps): 2,802,599 → 2,813,721 bytes, 22,191 → 22,294 methods, SHA-256 `cc6973509f0204e49916004af714dc6be3416fc8a111b22a6fbf1fec54af2775`. Both FullAot APKs are 48,632,714 bytes: the hashes differ and the new one has 888 more bytes of compiled code, hidden by padding, so the profile covers the launch (no 0.9 MB drop). Five launches per series, in the order new, old, old, new, because the first series sped up from launch to launch. In ms:

  | Series | Launch to start screen | Median | Start to deal | Median |
  | --- | --- | --- | --- | --- |
  | New profile, 1 | 4,496 / 4,866 / 4,270 / 4,381 / 4,132 | 4,381 | 1,322 / 1,271 / 1,056 / 1,029 / 1,051 | 1,056 |
  | Main's profile, 1 | 4,403 / 4,318 / 4,252 / 4,283 / 4,289 | 4,289 | 1,105 / 1,174 / 1,210 / 1,199 / 1,147 | 1,174 |
  | Main's profile, 2 | 4,220 / 4,333 / 4,393 / 4,247 / 4,278 | 4,278 | 1,229 / 1,049 / 1,173 / 1,082 / 1,082 | 1,082 |
  | New profile, 2 | 4,391 / 4,356 / 4,296 / 4,811 / 4,372 | 4,372 | 1,146 / 1,186 / 1,540 / 1,065 / 1,024 | 1,146 |

  Over ten launches each: start screen 4,286 ms with main's profile and 4,377 ms with the new one, Start to deal 1,160 and 1,105 ms. The ranges overlap, so the new profile gives no gain rather than a proven slowdown (B4 saw the same: 4,283 against 4,165 ms). **Main's B4 profile is kept**; the new one is not committed. Start to deal is within the accepted 1.2 s. The start screen is 4.3–4.4 s, as at B2 (4,282 ms) and B4 (4,283 ms, accepted by the owner on 2026-12-13), and above the 4.0 s of 2026-12-12. Battery 39% charging over USB, 27.2–28.4 °C, no throttling. The phone had `debug.mono.profile` set from before; it was cleared before timing (whether it touched earlier runs is not known). This PC has no PowerShell 7, so the APKs were built with the build script's `dotnet build` command directly (without its source-hash checks) and launches timed with a Windows PowerShell 5.1 copy of `Measure-AndroidStartup.ps1` with the same timing logic.
- **Accepted (owner, 2026-12-17).** The owner accepted about 4.3–4.4 s to the start screen, kept main's B4 profile and accepted the milestone's exit. B3, B5 and B6 are Done with it, and the scene architecture is recorded as [D22](../architecture/decision-register.md).

## Side objectives

These run independently of B0–B6. None of them waits for the main track, and the main track does not wait for them.

| ID | Objective | Date | Independence rule |
| --- | --- | --- | --- |
| S1 | **C2 card set release** | 2026-12-16 | Engine, data and art only (see the [C2 readiness note](../../cards/coverage/c2-rumor-readiness.md); R11 and R13 are built only if the real card text needs them). C2 PRs do not edit `BattlefieldView*.cs`. If a C2 card needs new table UI, it is built in the B-phase component that owns it. |
| S2 | Linux client CI job | Deferred (owner, 2026-12-12) | Not started until the owner decides when Linux is supported. When started, it runs the existing headless smoke harness on `ubuntu-latest` and touches only the workflow file. |
| S3 | Split the roadmap from its evidence log (TD-18) | Any time | Moves the A5 narrative into an evidence page and leaves criteria and status in the roadmap. Docs only. |
| S4 | AOT profile re-record script (TD-19) | Before B1 ends | A script plus a doc step; no app code. |
| S5 | Smoke harness reporting (TD-20) | Any time | Machine-readable pass and fail output per check; no change to the checks themselves. |

## Owner decisions this milestone asks for

1. ~~Accept or change the milestone (phases, order, exit targets).~~ Accepted as proposed, 2026-12-12.
2. ~~TD-07: suspend a desktop table only when minimized, not on focus loss (in B2).~~ Agreed 2026-12-12: keep running on focus loss, pause only when minimized.
3. ~~B5: the combined Android image budget.~~ 96 MiB (owner, 2026-12-17), after a 53.9 MiB peak on the Moto G.
4. ~~S2: whether Linux CI starts now.~~ Not now (2026-12-12): Linux CI waits until the owner decides when to support Linux.
