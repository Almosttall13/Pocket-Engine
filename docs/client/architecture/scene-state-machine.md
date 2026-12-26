# Scene state machine

**Status:** Milestone 4 B2 (2026-12-13), with B4's scene changes and feedback queue (2026-12-13). **Code:** `src/PocketEngine.Client.Core/SceneStates.cs`, `SceneStateMachine.cs`, `FeedbackLedger.cs` and `FeedbackQueue.cs` (portable, no UI), driven by `SceneCoordinator` in `clients/PocketEngine.Client.Avalonia`. **Tests:** `SceneStateMachineTests` and `SceneDecompositionTests` in the portable suite (`--filter "Scene "`, `--filter scene-decomposition`).
**Source:** the [client audit](client-audit-2026-12.md) §4.3 and debts TD-06, TD-07, TD-11 and TD-15; the [Milestone 4 roadmap](../roadmap/milestone-4-client-foundations.md), phase B2.

The table's lifecycle is three small machines instead of about twenty flags and a generation counter in the view. The coordinator owns all three:

- **Surface**: where the view is in its life (attached, loading, drawn, paused, failed).
- **Match phase**: where the match on screen is for the player, read from the session after every change.
- **Admission**: whether input for a publication may go to the session. It is orthogonal to the other two and keeps the session's exact A4 rule.

Gestures now go through the input pipeline (B3, [Input and intents](input-and-intents.md)); since B4 the view is a composition root over components (`OverlayHost`, `ChoicePresenter`, `FeedbackPresenter`, `ResultSheet`, `TableRenderer`, `TableInteraction`, `SidePanels`) that keep the small states of their own; the machine decides what happens to them when the surface or the publication changes, and in which order Back takes them.

## Who does what

```mermaid
flowchart LR
    Host["ClientHost<br/>session, artwork, surface activity,<br/>resource report, clock"] --> Coord
    View["BattlefieldView<br/>draws only"] --> Coord["SceneCoordinator<br/>attach, load, changes,<br/>layout acknowledgement, watchdog"]
    Coord --> SM["SceneStateMachine (Core)<br/>surface, phase, admission,<br/>tokens, Back order, feedback ledger"]
    SM --> Session["ClientSession<br/>(ISceneSession)"]
    SM --> Obs["SceneDiagnostics<br/>(ISceneObserver): startup markers,<br/>layout timing, log lines"]
```

- `ClientHost` (TD-11) owns what `App` kept in statics: the process's session (it survives an Android activity recreation), the artwork cache, whether the host's surface is active, the resource report and its timer, the clock feedback is timed by, and the view factory override. `App`'s static members are now one-line forwards, so the hosts and the smoke checks call them as before.
- `SceneCoordinator` (TD-06) binds one view to its session and host. It turns the machine's answers into calls on the view: draw, show the loading, paused or ended placeholder, put cues on the admitted state. The view no longer declares `_attached`, `_suspended`, `_renderPending`, `_generation`, the watchdog or any startup flag; a portable test keeps it that way.
- `SceneDiagnostics` (TD-15) is the machine's observer. It writes the startup markers (`view-attached`, `view-content-observed`, `preview-layout-ready`, `new-match-ready`, `live-input-ready`), times measure, arrange and build per startup phase, writes the one-off `PocketEngine.Scene installed` and `PocketEngine.Session bound` lines, and writes a `PocketEngine.Scene unexpected phase move` line for a phase move the table below does not list. The markers and their order are unchanged, so `Measure-AndroidStartup.ps1` reads them as before.

## Surface

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Detached
    Detached --> Loading: Attach
    Loading --> Ready: ContentLoaded
    Loading --> LoadFailed: ContentFailed
    Loading --> Detached: Detach
    Ready --> Suspended: Suspend
    Ready --> Detached: Detach
    Suspended --> Ready: Resume
    Suspended --> Detached: Detach
    LoadFailed --> Detached: Detach
```

Every move the machine makes. Any other trigger is ignored and leaves the state as it is (a resume of a Ready table, a suspension while loading, which the coordinator applies once the content is in).

<!-- surface-transitions -->
| From | Trigger | To | Meaning |
| --- | --- | --- | --- |
| `Detached` | `Attach` | `Loading` | the view is attached to a window or activity |
| `Loading` | `ContentLoaded` | `Ready` | the packaged content is loaded: the session's surface is attached and the table is drawn |
| `Loading` | `ContentFailed` | `LoadFailed` | the content could not be loaded |
| `Loading` | `Detach` | `Detached` | detached before the content arrived; the late content is dropped |
| `Ready` | `Suspend` | `Suspended` | the app went to the background (Android) or the window was minimized (desktop) |
| `Ready` | `Detach` | `Detached` | the view left the window |
| `Suspended` | `Resume` | `Ready` | back in the foreground: the session synchronizes, then the table is drawn again |
| `Suspended` | `Detach` | `Detached` | the view left the window while paused |
| `LoadFailed` | `Detach` | `Detached` | the failed view left the window |

What each move does besides changing the state:

- **Attach** starts a new surface token. **ContentLoaded** attaches the session's surface (`AttachSurface`) and reads the match phase. If the host's surface is not active then, the coordinator suspends at once; if a match is already running (an Android activity recreation), the session resumes and synchronizes.
- **Leaving Ready** (Suspend or Detach) ends the render on screen and cancels any gesture. **Suspend** also suspends the session's surface (nothing is admitted, peeking ends) and cancels targeting; the view shows "Paused" and lets the text and speculative art caches go. **Resume** resumes the session, which synchronizes and notifies, and that notification draws the table.
- **Detach** ends the surface token and with it every render's token, and detaches the session's surface. It keeps the session's selection: the session outlives the view, and on Android the pause before a recreation has already cancelled it. It keeps the last stamp drawn, so a view attached again to the same publication keeps its overlays.
- **TD-07** (owner decision 2026-12-12): on desktop the window's minimized state is the only thing that suspends the table. Losing focus keeps it live. On Android, pause and resume suspend and resume as before.

## Match phase

The phase is read from the session's facts after every change (`MatchPhases.Of`), in this order: closing → `Closed`; a start in progress → `Starting`; no match started → `NoMatch`; a result → `Result`; an answer being sent → `Waiting`; your opening placement → `Opening`; a pending choice → `Choosing`; offered actions → `Targeting` when a card or the Energy waits for its target, else `MyTurn`; otherwise `Waiting`.

The phase always follows the session. A move that is not in the table is reported to the observer (and logged) instead of being refused, so a gap in the table shows up in the logs and the portable suite rather than as a frozen table. The portable suite plays a seeded match (New match, the opening placement, three turns, a concede, Play again, close) and requires every move to be listed here; the full smoke harness logs no unexpected move.

```mermaid
stateDiagram-v2
    direction LR
    [*] --> NoMatch
    NoMatch --> Starting
    Starting --> Opening
    Starting --> Waiting
    Starting --> MyTurn
    Starting --> Choosing
    Opening --> Waiting
    Waiting --> MyTurn
    Waiting --> Choosing
    MyTurn --> Targeting
    Targeting --> MyTurn
    Targeting --> Waiting
    MyTurn --> Choosing
    Choosing --> Waiting
    MyTurn --> Waiting
    MyTurn --> Result
    Waiting --> Result
    Result --> Starting
    Waiting --> Closed
```

The diagram leaves out the moves every live phase shares (to `Result`, to `Starting` for New match, and to `Closed`); the table has them all.

<!-- match-transitions -->
| From | To | Meaning |
| --- | --- | --- |
| `NoMatch` | `Starting` | Start, New match or a prepared match |
| `Starting` | `NoMatch` | the start did not deal a match |
| `Starting` | `Opening` | a new match was dealt: your opening placement |
| `Starting` | `Waiting` | the opponent moves first |
| `Starting` | `MyTurn` | a prepared match starts on your turn |
| `Starting` | `Choosing` | a prepared match starts on a pending choice |
| `Starting` | `Result` | a prepared match is already over |
| `Opening` | `Waiting` | Start was pressed: the placement is sent |
| `Waiting` | `Opening` | the placement was refused, or the opponent placed first |
| `Waiting` | `MyTurn` | a publication offers you actions |
| `Waiting` | `Choosing` | a choice is raised (on either turn) |
| `Waiting` | `Targeting` | an answer that kept the selected card was refused |
| `MyTurn` | `Targeting` | a card or the Energy is selected |
| `MyTurn` | `Choosing` | a publication with a pending choice |
| `MyTurn` | `Waiting` | End Turn or an action was sent |
| `Targeting` | `MyTurn` | the target was cancelled |
| `Targeting` | `Waiting` | the target was sent |
| `Choosing` | `Waiting` | the answer was sent |
| `Choosing` | `MyTurn` | the choice was answered and your turn goes on |
| `Opening`, `Waiting`, `MyTurn`, `Targeting`, `Choosing` | `Result` | the match ended (a Knockout, deck-out or concede) |
| `Opening`, `Waiting`, `MyTurn`, `Targeting`, `Choosing` | `Starting` | New match replaces the match on screen |
| `Result` | `Starting` | Play again or New match |
| `NoMatch`, `Starting`, `Opening`, `Waiting`, `MyTurn`, `Targeting`, `Choosing`, `Result` | `Closed` | the controller is closing |

`Closed` is final: nothing leaves it.

## Admission

| State | When |
| --- | --- |
| `Blocked` | no session (a preview table), a surface that is not Ready, a `Closed` match; or, from the session: no match started, no attached surface, busy, peeking, closing, input blocked, or a read-only or stale publication |
| `Unacknowledged` | the stamp is not the session's current one, or the surface has not yet acknowledged laying it out |
| `Admitted` | the current stamp, laid out on screen and acknowledged |

`ClientSession.CanAdmit(stamp)` is now `Admission(stamp) == Admitted`, the same rule as before; every send (`SubmitAsync`, `SubmitOpeningAsync`, `SubmitChoiceAsync`, the draft edits) still checks it. The scene asks the machine (`Admits`), which adds the surface and `Closed` checks. The coordinator acknowledges a stamp only once its render is arranged, then refreshes every control's enabled state.

## Renders and tokens

A session change asks for one render: a burst of changes before it runs draws once (`SessionChanged` returns whether to post). The render runs only if the surface is still Ready. Each render calls `BeginRender(stamp)`, which ends the previous render's token and hands out a new one, a child of the surface's token. The same publication drawn again (`Same`, below) keeps its token while it is live, because since B4 the table updates in place and controls drawn for that publication stay on screen holding it; a new publication, another match, a suspension or a detach ends it as before. Closures the view builds (a button's click, an artwork lease's authorization, a drag's permission) hold that token and do nothing once it has ended. That replaces the view's `_generation` counter, its 16 captures and 27 comparisons.

`BeginRender` also says what the new publication means for the table's local state:

| Change | Meaning |
| --- | --- |
| `First` | the first render on this surface |
| `Same` | the same publication drawn again (a language or text-size change, a resume, a view attached again): inspection, the open drawer and the offer chooser stay |
| `NewStamp` | a new publication in the same match: they close |
| `NewScope` | another match: they close and any gesture is cancelled |

Since B4 the change also decides how much of the table is drawn (`SceneChanges.Of`, the `SceneChange` enum):

| Scene change | When | What is drawn |
| --- | --- | --- |
| `Rebuild` | `First` or `NewScope`, or the table on screen was replaced (paused, loading, a language or text-size change) | the table from scratch |
| `Publication` | `NewStamp` | the stage and the hand reconciled by card instance id: a tile whose card draws the same (`CardEquality`) is kept, others are drawn new; overlays of the old publication close |
| `Interaction` | `Same` (a draft edit, targeting, busy) | only the cues, admission and the layers that follow the session's state |

Only a scope change rebuilds; the perf scenario gates zero full builds for every same-scope step (`clients/perf-budget.json`). Each component registers its admission updates under its own owner, so a layer that is not redrawn keeps its controls' admission while another one redraws.

When the session's current publication belongs to another match than the one drawn, `SessionChanged` reports `ScopeChanged`: the render on screen ends, any gesture is cancelled and the view shows "Loading match" until the new one is drawn. When the controller is closing it reports `Closed`: the render ends and the view shows "Match ended".

## Back and Escape

`SceneBack.Next` takes one step, in this order: cancel a drag; close an open overlay (a drawer or an inspected card, then the result of a finished match, which leaves the final board); cancel targeting (and close the offer chooser); leave peeking, which brings the choice back; with a required choice pending, do nothing more (`KeepChoice`); otherwise nothing is open. Android's Back is the table's whenever `SceneBack.Next` has a step to take: a carried card, an open overlay, targeting or peeking (`SceneBack.Handles`, which reads the same order); otherwise the platform takes it and leaves the app. Until the B4 review it left out the carried card and peeking, so Back during a pick drag or while peeking left the app.

## Invariants

Each is a portable test in `SceneStateMachineTests`, with a fake session and a fake `TimeProvider`; 1 is also checked against a real session.

| # | Invariant | Test |
| --- | --- | --- |
| 1 | No submission leaves the client unless admission is `Admitted` for the stamp on screen. | `Scene invariant 1` |
| 2 | Leaving Ready, or another match, cancels any gesture and targeting and ends the render on screen; overlays of an older publication close. | `Scene invariant 2` |
| 3 | Back cancels a gesture, then closes an overlay, then cancels targeting, then leaves peeking. It never abandons a required choice. | `Scene invariant 3` |
| 4 | The same publication keeps inspection, the open drawer, the offer chooser and an open discard pile; a new one closes them. Cards an effect showed stay until the player closes them. | `Scene invariant 4` |
| 5 | Each feedback cue shows at most once per (session, event sequence), and its time keeps running across redraws and language changes. | `Scene invariant 5` |
| 6 | `Closed` and `LoadFailed` admit nothing. | `Scene invariant 6` |

Two points differ from the audit's wording, to keep the table's behaviour unchanged (Milestone 4 is behaviour-preserving):

- **Invariant 4** is kept by publication stamp, as the table has always done, not by decision token. With the token rule a drawer would stay open while the opponent moves (the token stays empty across the opponent's moves while the stamp changes). B4's `OverlayHost` keeps the stamp rule unchanged; switching remains a behaviour change for the owner to decide.
- **Invariant 5** covers the card moments, which take their first-shown time from the machine's `FeedbackLedger`. Since B4 the coin, reveal and first-turn banners, the waiting pill and the error notice are timed by the same clock through the Core `FeedbackQueue` (timings in `FeedbackTimings`, set on `ClientHost.Feedback`); the settable static timings on the view are gone.

## Changes found while extracting

- A malformed choice with no option list (contract check INT-15 "missing-options") made the printed-card prebake throw part-way through a render. The old view hid the throw because the build had already bumped its generation counter; the coordinator's load guard caught it. The prebake now skips the cards of a choice the table cannot answer, as inspection already did, and a render that fails after the content has loaded is recorded through `ClientErrors` instead of being taken for a load failure.
- The scene used to project the table's language as a side effect of its scope check, on the controller's context. The coordinator keeps that projection explicit (`SessionChanged`), because the posted render runs at Render priority, where the controller refuses to project.
