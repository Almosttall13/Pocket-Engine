# 4. Interaction Contract

**Status:** Approved working baseline, 2026-11-17; implementation remains phased
**Owner:** Application team
**Related:** Offers (2), Session (3), Presentation (5)

## 1. Purpose

Turn input from any device into semantic intent, hold transient interaction state in a platform-neutral model, and submit through the session. The engine offers, the player selects or answers, the session submits, the engine decides.

## 2. Rules

**INT-1 [next P3]** All input modalities (mouse, keyboard, drag and drop) produce the same intents and take the same submission path.
**INT-2 [next P3]** Intents carry `ActionId`, `ChoiceContextId` or entity IDs. They never carry a built engine action and never a list position.
**INT-3 [next P3, E3]** Local checks may guide the user but are advisory; the engine's dry run (OFR-6) decides whether a draft is complete or legal.
**INT-4 [next P3]** Interaction state is scoped to one session, viewer and decision token, and is discarded when the token changes.
**INT-5 [now]** Focus, hover, pointer capture and animation belong to views, not to the model.

Scope review, 2026-11-25: INT-1/INT-3 activate with Phase 3's T1–T6/E3 work. Current raw-action/index routes and local draft checks do not satisfy unified intents or engine response dry runs. Final engine admission and all current session/privacy guarantees remain mandatory; the phase-entry coverage test prevents treating this correction as completion.

## 3. Closing the transitional exceptions

| ID | Current code | Closure |
|---|---|---|
| T1 | `AttachToolIntent` makes `MatchController` build a `PlayTrainerAction` with a client-chosen target | E1: select the targeted Tool offer |
| T2 | `BattlefieldProjector` computes `ToolTargets` from `toolsPerPokemon` | E1: derive targets from offers |
| T3 | `SelectActionIntent(int Index)` indexes into `Request.Legal` | `ActionId` (interim App-derived or engine E2) |
| T4 | `SubmitResultAsync(DecisionToken, PlayerAction)` still takes a client-held action after P2a's token slice | SES-6 |
| T5 *(new)* | `ChoiceEditor` decides submittability by bounds and projected distinct-type metadata checks | E3 dry run drives "can submit" and guidance |
| T6 *(new)* | `MatchForm` holds selection, drag source and energy-targeting state | Move to `InteractionModel` in App |

## 4. Interaction model

State: session and token, selected offer/source/target IDs, response draft, mode, last dry-run result, local generation counter. It holds no game state and infers no legality.

| State | Meaning |
|---|---|
| Idle | nothing selected |
| Selecting | an offer, source or target is selected |
| EditingResponse | a structured response draft is open |
| Validating | a dry run is in flight |
| Submitting | one command is in flight |
| Refused | a recoverable refusal is shown |

**INT-6 [next P3]** Transitions are explicit methods or a reducer, with a documented table and tests for invalid transitions. Transitions: select, update draft, dry-run result, submit, accepted, refused, cancel, new publication, hand-off, replacement, fault.
**INT-7 [next P3]** A new token or session resets all decision-scoped state. A refusal of any kind keeps the draft while the token is unchanged. The refusal category (`Incomplete` or `Illegal`, once E3 and E5 provide it) changes the message and which fields are highlighted, not whether the draft survives. A draft is discarded only when the token changes, the player cancels, or the session reports the decision stale. This preserves today's behaviour, which has tests ("preserves a refused choice draft and submits the corrected answer"; the refused opening placement keeps the selected Active and Bench).
**INT-8 [next P3]** Rendering never resets semantic state; a render triggered by a publication is not a state transition. This is not true today: `MatchForm.Render()` clears the selected card, the bench source and the inspector on every publication. It becomes true when the interaction model owns that state (T6).

## 5. Submission

**INT-9 [next P3]** One mutating submission is in flight per session. While one is pending, conflicting controls are disabled with a visible reason.
**INT-10 [next P3]** Input that is ignored must say why: invalid target, no matching offer, ambiguous mapping, stale decision, busy, engine refusal. Silent discard (`MatchController.RunAsync` today) is not allowed.
**INT-11 [next P3]** Duplicate click, key or drop events do not submit twice; the session's token consumption is the guarantee, the UI disable is a courtesy.

## 6. Selection, focus, cancellation

**INT-12 [next P4]** Selection is distinct from keyboard focus and hover. The model owns selection; the view owns focus.
**INT-13 [next P5]** Focus restoration is defined for: source disappears, action completes, decision completes, dialog closes, hot-seat hand-off, replay seek, match replacement. Focus is never restored into a disposed or previous-generation control.
**INT-14 [next P5]** Escape is layered: cancel the most local gesture or draft, then close a transient panel, and never submit or concede.

## 7. Decision treatment

Every `ChoiceKind` and `DecisionKind` has a declared treatment (OFR-13): dedicated renderer, generic renderer built from reusable primitives (candidate selection, multi-select, ordering, numeric allocation, Energy allocation, confirmation), or safe-unsupported (disabled, explained, inspectable). Do not build a control per card effect.

**INT-15 [now]** An unknown schema or malformed request is never submitted speculatively.

## 8. Keyboard and accessibility

**INT-16 [next P5]** Every action and decision is operable by keyboard alone, and selection, validity, disabled and error states do not rely on colour alone.
**INT-17 [next P4]** Interactive controls expose a stable UI Automation `AutomationId`. These IDs serve the accessibility adapter **and** the Windows workflow tests, which today locate controls by `Name` strings (R15). One naming scheme, treated as a test API.

## 9. "All moves"

**D12 resolved for now:** keep "All moves" as a player-facing affordance. Re-evaluate after the first-time-player playtest (roadmap Phase 4).

## 10. Required tests

Transition table including invalid transitions; stale token/session/viewer discarded; duplicate input; mouse/keyboard equivalence; drag/drop cannot bypass offers; draft survival (a draft survives any refusal while the token is unchanged, and the existing refused-draft tests keep passing); resets on handoff/seek/replacement/fault; Escape never submits; every enum member has a declared treatment; keyboard-only completion of each supported schema.
