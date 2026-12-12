# Milestone 4: client foundations

**Status:** Accepted by the owner on 2026-12-12. No phase is started yet.
**Source:** the [client audit of December 2026](../architecture/client-audit-2026-12.md). Debt IDs (TD-nn) refer to its register.
**Follows:** the [cross-platform client roadmap](cross-platform-client-roadmap.md). Its A5 phase is signed off with deferred follow-ups (PR #94).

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
| B0 Baseline and guardrails | Perf counters, a scripted headless scenario and a recorded baseline; all image memory reported | M (3–4 days) | Not started |
| B1 Portable client core | `PocketEngine.Client.Core` with the session adapter, choice and opening drafts and a settings store, tested by the portable runner | M (3–4 days) | Not started |
| B2 Scene state machine | Surface, match-phase and admission machines with a transition table and invariant tests; `SceneCoordinator` and `ClientHost` extracted | L (6–8 days) | Not started |
| B3 Input and intents | Pointer recognizer, hit tester with typed registries, intent router with table tests | L (6–8 days) | Not started |
| B4 Scene decomposition | `OverlayHost`, `ChoicePresenter`, `FeedbackPresenter`, `TableRenderer` with keyed reconciliation; typed scene changes | XL (10–15 days, 4 PRs) | Not started |
| B5 One resource ledger | Printed bakes, card-part bitmaps and text cache under one ledger with the artwork cache; owner sets the combined budget | M (3–4 days) | Not started |
| B6 Exit review | Exit metrics measured and compared, documents updated, AOT profile re-recorded | S (1 day) | Not started |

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

## B1: Portable client core

Addresses TD-14, TD-13, TD-05 and TD-08.

- Create `PocketEngine.Client.Core` (net8.0, no packages), referenced by `PocketEngine.Client.Avalonia` and by `PocketEngine.Tests`.
- Move `ClientSession`, `DisplayStamp`, `MatchDecks`, the logic half of `ChoiceSurfaces.cs` (`ChoiceDraft`, `Classify`, `IsSupported`), `NewMatchPreferences` and the opening-draft helpers. Startup markers go through an interface, so Core does not depend on `StartupTrace`.
- Expose `CanSubmit`, `Closing` and the current draft on `ClientSession`, so the scene no longer reaches into `MatchController`.
- Project only the language on screen; project the other when Settings switches.
- Add `SettingsStore` for language and text size beside the deck picks.
- Add an architecture test: Core references neither Avalonia nor any client assembly.

**Success:** the moved code's existing smoke checks pass; new portable tests cover admission, choice drafts and settings on Ubuntu and Windows; startup is unchanged after the AOT profile is re-recorded.

## B2: Scene state machine

Addresses TD-06, TD-11, TD-15 and TD-07 (after an owner decision).

- Implement the surface, match-phase and admission machines in Core, following the audit's §4.3. Publish the transition table as a page under `docs/client/architecture/`.
- Add invariant tests for the six invariants in the audit (no submission without admission for the displayed stamp; leaving Ready cancels gestures and targeting; Back order; same-token continuity; feedback shown once; Closed and LoadFailed admit nothing). Use a fake `TimeProvider` and a fake session.
- Extract `SceneCoordinator` from `BattlefieldView` (attach and detach, `SessionChanged`, `AcknowledgeLayout`, `SurfaceChanged`, admissions, `RunFlow`). It replaces generation guards with state-scoped tokens.
- Extract `ClientHost` to own what `App` keeps in statics today (`ProcessSession`, the artwork cache, surface activity, the resource timer, the view factory override).
- Move startup instrumentation into a diagnostics observer called at state transitions.
- **TD-07 (owner decision 2026-12-12):** a desktop window that loses focus keeps the table live; the table suspends only when the window is minimized (and, on Android, when the app goes to the background).

**Success:** invariant tests pass in the portable suite; the smoke harness passes unchanged; `BattlefieldView` no longer declares lifecycle flags.

## B3: Input and intents

Addresses TD-09, TD-10 and TD-17.

- Add a `PointerRecognizer` that holds the tap slop, the 300 ms hold and the 300 ms mouse-only hover in one place, and produces Tap, Hold, Hover, DragStart, DragMove, Drop, Cancel and Back gestures for mouse, touch and pen. Keys (Enter, Space, Escape) and Android Back feed the same gestures.
- Add a `HitTester` over the stage's layout and target snapshots and a typed slot registry. No logic matches control names.
- Add the `IntentRouter` in Core: gesture, target and match phase map to an intent. Table-driven tests follow the design package's interaction table.
- Remove pointer handling from `CardTile` and `BattlefieldView.Gestures.cs`. Intents go through the coordinator with a correlation id that `ClientErrors` records.

**Success:** intent-table tests pass in the portable suite; the gesture and interaction smoke checks pass; a native Windows drag and an Android touch walkthrough of the prepared turn pass.

## B4: Scene decomposition and incremental rendering

Addresses TD-01, TD-02, TD-03 and TD-12. Four PRs, in this order:

1. `OverlayHost`: drawers, inspection and the offer chooser, with one overlay stack for Back and Escape. New match, Settings, menu and Concede become small content builders.
2. `ChoicePresenter`: the Board, Hand, List and Confirm treatments and the opening placement.
3. `FeedbackPresenter` with a Core `FeedbackQueue`: moments, coin, reveal and first-turn banners, the waiting pill, the error notice and the result banner, keyed by session and event sequence and timed by `TimeProvider`. The settable static timings go away.
4. `TableRenderer`: stage and hand with tiles reconciled by instance id. Typed scene changes from the coordinator. Only a scope change rebuilds; interaction and busy changes update cues and admission only. Tiles are registered once per render, so no layout pass walks the visual tree.

**Success:** `BattlefieldView` is at most about 400 lines with no partial files; the B0 counters show zero full builds for same-scope publications and zero visual-tree walks per layout pass; the smoke harness passes, with name-based checks replaced by component-level checks where the component now exposes the state.

## B5: One resource ledger

Addresses TD-04.

- Add `ResourceManager` as the single owner of the process ledger. `ArtworkCache` keeps its contract and code. Printed-card bakes, `CardParts` layers and tinted copies, and the text cache report and reserve through the same ledger.
- Run the headless resource gallery and workload checks with the combined ledger.
- **Owner decision, deferred until B0's profiling is in (2026-12-12):** the combined Android image budget (today 16 MiB artwork plus a separate 24 MiB bake budget, plus card parts that nothing accounts). The owner sets it from B0's measured numbers.

**Success:** no image pixels held by the client are outside the ledger; teardown reaches zero owned bytes for every owner; the owner records the budget.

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
3. B5: the combined Android image budget. Deferred 2026-12-12 until B0's profiling results are in.
4. ~~S2: whether Linux CI starts now.~~ Not now (2026-12-12): Linux CI waits until the owner decides when to support Linux.
