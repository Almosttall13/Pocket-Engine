# Input and intents

**Status:** Milestone 4 B3 (2026-12-13). **Code:** `src/PocketEngine.Client.Core/Input/` (portable, no UI): `InputModel.cs`, `PointerRecognizer.cs`, `TableHitTest.cs`, `IntentRouter.cs`; the client's one adapter is `clients/PocketEngine.Client.Avalonia/TableInput.cs`, and the table carries intents out in `TableInteraction.cs` (in `BattlefieldView.Gestures.cs` until B4 split the view). **Tests:** `InputIntentTests` in the portable suite (`--filter '[input-intent]'`); the smoke harness's gesture, interaction, choice, setup and playable checks drive the real table with mouse and touch.
**Source:** the [client audit](client-audit-2026-12.md) §4.4 and debts TD-09, TD-10 and TD-17; the [Milestone 4 roadmap](../roadmap/milestone-4-client-foundations.md), phase B3; the design package's [interaction table](../../../pocket-engine-client-design-package/docs/interaction-table.md).

Input used to be spread over eight files: every card tile ran its own hold and hover timers and drag threshold, the hand fan, the empty Bench slots, the choice and opening slots, the overlay and the error notice had pointer handlers of their own, and a drop found its slot by matching control names. Now it is one pipeline, and modality (mouse, touch, pen, keys) stops at the first step.

```mermaid
flowchart LR
    P["Pointer, touch, pen<br/>(TableInput, at the view)"] --> R["PointerRecognizer (Core)<br/>slop, hold 300 ms, hover 300 ms"]
    K["Enter, Space, Escape"] --> R
    B["Android Back"] --> R
    R --> G["Gesture + typed target"]
    G --> H["Hit test<br/>InputTargets registry, stage targets,<br/>pick-slot registry (TableHitTest, Core)"]
    H --> I["IntentRouter (Core)<br/>gesture + target + table facts -> intent"]
    I --> V["BattlefieldView carries it out"]
    V --> C["SceneCoordinator.Dispatch<br/>correlation id"]
    C --> S["ClientSession"]
```

## Recognizer

`PointerRecognizer` holds the interaction table's timing and geometry in one place (`InputTiming.Default`):

| Value | Shared value |
| --- | --- |
| Hold (touch, pen) | 300 ms over a card, moving less than the touch threshold |
| Hover preview (mouse only) | 300 ms over the same card, with no press |
| Drag start, mouse | 6 px, or the platform's mouse threshold if larger |
| Drag start, touch and pen | 10 dp; crossing it cancels the hold timer |
| Tap | release within 10 dp of the press, on the same target, with the primary button |
| Drop expansion | 24 dp around an eligible target, clipped to the stage |

It produces `Down`, `Tap`, `Hold`, `HoldEnd`, `HoverEnter`, `Hover`, `HoverEnd`, `HoverExit`, `DragStart`, `DragMove`, `Drop`, `Cancel` and `Back`. One pointer at a time: a second pointer cancels what the first was doing (a carry is never turned into a drop) and both are ignored until lifted. A press that crosses the drag threshold asks whether a carry starts; when the router says no (a sideways drag on the hand is a pan, a read-only card does not move), the press is dropped and the platform's scrolling keeps the pointer. A held contact stays a hold until it is lifted. A redraw of the table ends pending hold and hover timers without a gesture (`Interrupt`); the next mouse move hovers afresh. Its timers run on an `IInputScheduler`: the UI dispatcher in the client, a manual clock in the tests.

## Targets and hit testing

Nothing is decided by a control's name (TD-10). Whoever creates a control that takes input gives it a typed target: a `CardTile` has a `Kind` (hand card, card in play, parked card, list-pick candidate, a card on the sheet of revealed cards or a discard pile), and other controls carry an `InputTargets.Target` attached value (an empty Bench slot with its number, a placed choice pick with its answer, the Energy orb, the hand area, the overlay's scrim, the error notice). `InputTargets.Resolve` walks up from the control under the pointer to the first registered target; a button or scroll bar on the way is an explicit control that handles itself; inside the overlay anything else is its content, and only the scrim itself is the backdrop.

Drops use `TableHitTest` over snapshots of rectangles: the stage's target snapshot (exact eligible hits first, then 24 dp around eligible targets, clipped to the stage; an ineligible target under the point never masks an eligible one, and ties go to the chooser) and the trays' pick-slot registry (a slot within 8 dp, else its row within 24 dp). The trays register their slots as they draw them, typed (`ChoiceSlot` and `ChoiceRow`), so a drop no longer walks the choice layer looking for names. In the opening placement the slots are your own spots on the board and the hand (`OpeningActive`, `OpeningBench`, `OpeningHand`): the spot the point is on, then the hand, then the nearest spot within 24 dp.

## Routing table

`IntentRouter.Rules` is an ordered table: the first rule whose gesture, target kind and condition match decides the intent, and a gesture no rule matches means nothing. The conditions read `IIntentFacts`, which the view answers from the scene state machine (its match phase and token), the session (admission, targeting, offers) and the drafts on screen. No pointer kind reaches the router; a portable test checks that by reflection and runs the same gestures from mouse, touch, pen and keys. The last column names the interaction-table row each rule implements. A portable test keeps this table and the code's the same.

<!-- intent-rules -->
| # | Gesture | Targets | When | Intent | Interaction table row |
| --- | --- | --- | --- | --- | --- |
| 1 | `Back` | any | always | `Back` | Draft: Escape, right-click, Android Back |
| 2 | `Cancel` | any | always | `CancelGesture` | Pointer cancellation, second pointer or focus loss |
| 3 | `Down` | any | away from the hand, hand expanded, not a hand pick | `CollapseHand` | Hand holds |
| 4 | `HoverEnter` | `HandCard` | always | `Highlight` | Visible card: desktop hover |
| 5 | `HoverExit` | `HandCard`, `BoardCard`, `ParkedCard`, `CandidateCard`, `ShownCard` | always | `Unhover` | Visible card: desktop hover |
| 6 | `Hover` | `HandCard`, `BoardCard`, `ParkedCard`, `CandidateCard`, `ShownCard` | live | `Preview` | Visible card: desktop hover |
| 7 | `HoverEnd` | `HandCard`, `BoardCard`, `ParkedCard`, `CandidateCard`, `ShownCard` | always | `ClosePreview` | Visible card: desktop hover |
| 8 | `Hold` | `HandCard` | live, hand collapsed | `ExpandHand` | Hand holds |
| 9 | `Hold` | `HandCard`, `BoardCard`, `ParkedCard`, `CandidateCard`, `ShownCard` | live | `Preview` | Visible card: touch hold |
| 10 | `HoldEnd` | `HandCard`, `BoardCard`, `ParkedCard`, `CandidateCard`, `ShownCard` | always | `ClosePreview` | Visible card: touch hold |
| 11 | `Tap` | `Backdrop` | drawer or inspection open | `CloseOverlay` | Read-only or opponent card: tap/click |
| 12 | `Tap` | `Backdrop` | targeting | `Back` | Parked draft: tap outside |
| 13 | `Tap` | `Background`, `HandArea` | targeting, no overlay | `CancelTargeting` | Parked draft: tap outside |
| 14 | `Tap` | `Notice` | always | `DismissNotice` | Submission or displayed-state catch-up |
| 15 | `Tap` | `EmptyBench` | live, targeting, eligible | `Target` | Parked draft: tap an eligible target |
| 16 | `Tap` | `EmptyBench` | live, targeting | `CancelTargeting` | Parked draft: tap outside |
| 17 | `Tap` | `ParkedCard`, `ShownCard` | live | `Inspect` | Read-only or opponent card: tap/click |
| 18 | `Tap` | `CandidateCard` | live | `PickEntry` | Required engine pending choice |
| 19 | `Tap` | `ChoiceSlotCard` | live | `ReturnPick` | Choice cardinality |
| 20 | `Tap` | `HandCard`, `BoardCard` | not live | `None` | Token/scope change |
| 21 | `Tap` | `HandCard`, `BoardCard` | no match, or not admitted | `Inspect` | Submission or displayed-state catch-up |
| 22 | `Tap` | `HandCard`, `BoardCard` | targeting, eligible | `Target` | Parked draft: tap an eligible target |
| 23 | `Tap` | `HandCard`, `BoardCard` | targeting | `CancelTargeting` | Parked draft: tap outside |
| 24 | `Tap` | `HandCard`, `BoardCard` | phase Opening, candidate | `PlaceOpening` | Required engine pending choice |
| 25 | `Tap` | `HandCard`, `BoardCard` | picks on the table, candidate | `PickEntry` | Required engine pending choice |
| 26 | `Tap` | `HandCard` | playable, needs a target | `SelectSource` | Current own card: tap/click |
| 27 | `Tap` | `HandCard` | playable | `SelectSourceAndInspect` | Current own card: tap/click |
| 28 | `Tap` | `HandCard`, `BoardCard` | otherwise | `Inspect` | Read-only or opponent card: tap/click |
| 29 | `DragStart` | `HandCard` | sideways | `Pan` | Own hand card: drag |
| 30 | `DragStart` | `HandCard`, `BoardCard`, `CandidateCard` | live, admitted, candidate, picks by slot, not peeking | `CarryPick` | Own hand card: drag |
| 31 | `DragStart` | `HandCard` | live, admitted, playable | `CarryCard` | Own hand card: drag |
| 32 | `DragStart` | `EnergyOrb` | Energy attachable | `CarryEnergy` | Own hand card: drag |
| 33 | `DragStart` | `CardRow` | always | `DragRow` | Deck editor: drag the deck's row |
| 34 | `Drop` | any | candidate on a pick slot, admitted | `DropPick` | Draft: release on one unambiguous eligible target |
| 35 | `Drop` | any | candidate elsewhere | `None` | Draft: release inside the stage away from an eligible target |
| 36 | `Drop` | any | publication changed | `CancelTargeting` | Token/scope change |
| 37 | `Drop` | any | outside the stage | `CancelTargeting` | Draft: release outside the stage |
| 38 | `Drop` | any | one offer | `Submit` | Draft: release on one unambiguous eligible target |
| 39 | `Drop` | any | several offers | `ChooseOffer` | Drop hit testing |
| 40 | `Drop` | any | Energy off every target | `CancelTargeting` | Draft: release inside the stage away from an eligible target |
| 41 | `Drop` | any | play zone, one play | `Play` | Draft: release on one unambiguous eligible target |
| 42 | `Drop` | any | play zone, several plays | `ChoosePlay` | Drop hit testing |
| 43 | `Drop` | any | otherwise | `Park` | Draft: release inside the stage away from an eligible target |

The table's explicit controls (End Turn, the Energy orb's tap, OK, Start in the opening placement, an action row, the Energy that pays for a retreat, the offer chooser, New match's Start, Play again, Concede, a list pill, Yes and No) keep their buttons, so Enter and Space on a focused button work as before; their clicks dispatch the matching intent (`EndTurn`, `SelectEnergy`, `SelectRetreat`, `SubmitChoice`, `SubmitOpening`, `SubmitOffer`, `StartMatch`, `Concede`, `EditChoice`, `CancelTargeting`).

The card browser works like one of them: its list takes the toolkit's own tap and finds the card under it, because a list of a thousand cards has no control for each, and a tap that stops the moving list opens nothing. Over a card being read lies a backdrop like the overlay's, so a tap beside the card and Back are the same step. The deck editor's two lists take taps the same way: the lower left corner of a card the deck holds, 48 dp square, is its minus, the rest of the card adds a copy, and a hold (by finger or mouse) opens it to read. A mouse also drags the row of the deck's cards sideways: the row is a target of its own (`CardRow`), and for touch and pen the adapter leaves it to the toolkit's scrolling.

## Intents and correlation ids

Every session operation the table starts goes through `SceneCoordinator.Dispatch(intent, operation)` (TD-17). Each gets the next correlation id; a failure is recorded by `ClientErrors` with that id and the intent's kind (`ClientErrorRecord.Correlation` and `.Intent`, and `#id Kind` on the `PocketEngine.Error` line), and opens match status while the view is attached. The returned task never fails, so nothing is fire-and-forget any more: the coordinator's `async void RunFlow` and `async void Attached` are gone, and a portable test keeps the client free of `async void`. The machine's own operations (cancelling targeting when the surface pauses, resuming) dispatch as `Lifecycle`. The view keeps the last 64 routed intents (`RecentIntents`) for checks and diagnostics.

## What this changed

- `CardTile` takes no input: its hold and hover timers, drag threshold, `CanDrag`, `PreferHorizontalScroll`, `DragRequested`, `PreviewRequested`, key handler and the `inspect` callback are gone. `HandFan` no longer watches the mouse; the router's `Highlight` and `Unhover` raise and lower its card.
- `TableInteraction.cs` (B3's `BattlefieldView.Gestures.cs`, a component of its own since B4) reads no pointer: it routes gestures, carries out intents and draws a carry (ghost, play zone, parked card, preview). `CardTap`, `BindCardGestures`, `BindEnergyDrag`, the drag and release handlers and the view's own pointer handlers went into the recognizer and the routing table.
- The Bench slots, the choice and opening slot cards, the overlay and the error notice lost their pointer handlers to typed targets.
- Name-based logic left the scene: the parked card is `TargetKind.ParkedCard`, pick slots are registered, the drawer's scroller is a field. Control names stay as the smoke harness's contract.
- **Perf scenario:** no gesture binding walks the visual tree any more (the B0 baseline had 128 `bind-gestures` walks over the match). Tree walks over the scripted match fell from about 300 to 156 (`tile-cues` and `eligible-rects` remain, for B4), and `turn-2-energy` now walks twice against a budget of 10.

## Not changed

- Behaviour is meant to stay the same, with one alignment to the interaction table: a second pointer now also cancels a press or hold that has not become a carry yet (before, only a carry), and both pointers are ignored until lifted.
- A preview's placement, the play zone, the ghost and the parked card are drawn as before. Moving them into presenters, keyed tiles and typed scene changes is B4.
