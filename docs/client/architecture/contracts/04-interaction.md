# 4. Interaction Contract

**Migration scope — 2026-12-04:** D19/D20 and the [cross-platform roadmap](../../roadmap/cross-platform-client-roadmap.md) govern the new Avalonia UI. Existing engine/App/Presentation authority/privacy/token invariants remain. WinForms controls, Bitmap/GDI ownership and UIA evidence below describe the legacy adapter. Apply [the packet's shared contracts](../../../../pocket-engine-client-design-package/docs/index.md) for the new renderer, platform lifecycle, exact fonts and artwork budgets; screen-reader/full-keyboard/announcement obligations are deferred without dropping cancellation, state clarity or semantic test identities.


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

Implementation review, 2026-11-26: all player click/key/drop routes use Presentation intents and the typed session port. App owns interaction state; engine dry runs supply draft validation. Final admission repeats validation under the session gate. The assertions below and native workflows cover the migration. The [formal P3 review](../phase3-exit-review.md) initially found missing affected-field feedback; remediation now maps engine results in App to ResponseField values and renders category-specific bordered field guidance. Those checks verify affected-field feedback, but the repeated review reproduced a canceled draft being restored by a same-token render (P3-EXIT-2). P3-EXIT-2 is repaired with authoritative App cancellation and silent widget projection. Formal re-review found P3-EXIT-3: explicit empty drafts are still treated as uninitialized during rendering. P3-EXIT-3 is now repaired with an explicit draft lifecycle and locally verified by controller/native regressions. Final formal re-review verifies all P3 interaction requirements and closes T1–T6 locally; hosted CI remains unavailable/deferred.

## 3. Closing the transitional exceptions

| ID | Current code | Closure |
|---|---|---|
| T1 | Closed 2026-11-25: `AttachToolIntent` removed; all Tool inputs select an engine-issued per-target offer | E1 implemented; session resolves the offer ID |
| T2 | Closed 2026-11-25: projected `ToolTargets` and projector Tool-capacity calculation removed | Target highlighting/drop routing correlate offered target IDs |
| T3 | Closed 2026-11-25: `SelectActionIntent(ActionId)` replaces action positions | Canonical App-derived IDs scoped by the token |
| T4 | Closed 2026-11-26: public session submission accepts an offer ID or typed response | Raw actions remain only in an internal test/spike compatibility seam; SES-6 reflection checks enforce the public boundary |
| T5 | Closed 2026-11-26: editors produce drafts, including incomplete/illegal ones | Engine validation alone enables submission and supplies semantic guidance |
| T6 | Repair verified, 2026-11-26: App owns Uninitialized/Edited/Cancelled draft lifecycle; an Edited draft may be null | Default initialization is permitted only in Uninitialized; native projection preserves empty selection; retained P3-EXIT-3 regression passes; T6 closed by final formal re-review |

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
**INT-8 [next P3]** Rendering never resets semantic state; a render triggered by a publication is not a state transition. `MatchForm` must restore source selection, targeting and drafts from the App model; same-token publications must preserve them. Rendering must not recreate a canceled draft or replace an explicitly empty draft with widget defaults. Both retained regressions now pass. DraftLifecycle distinguishes an uninitialized editor from an explicit empty edit or cancellation, and controller refresh respects that distinction.

Implementation transition table (2026-11-26). Calls run on the controller owner context. `Allows` describes event eligibility; each method also checks token/generation and validation. Rejected semantic inputs publish a reason.

| Input | Allowed state / guard | Result |
|---|---|---|
| Publish same non-null token | Any | Replace offered presentation metadata; preserve semantic state |
| Publish new token, handoff, replacement or cleared/faulted view | Any | Clear draft, selection, targeting, validation; increment generation |
| Select source / target mode | Any except Submitting; current token | Update IDs/targeting; Idle becomes Selecting |
| Edit draft | Any except Submitting; matching token; changed payload or suspended validation | Store typed draft; increment generation; Validating |
| Dry-run result | Validating; matching token and generation | Apply typed result; Selecting for an offer or EditingResponse for a response; late results discarded |
| Submit | Selecting / EditingResponse / Refused; matching token and engine Ok | Submitting; duplicate submission/edit/cancel gets busy guidance |
| Accepted / stale / invalid-token submission | Submitting; matching token | Clear decision-scoped state; await a fresh publication |
| Recoverable refusal | Submitting; matching token | Refused; retain draft and selection; category controls guidance |
| Uncertain failure | Submitting; matching token | Retain draft but invalidate validation; controller blocks unsafe commands |
| Cancel | Any except Submitting | Clear semantic state and invalidate outstanding dry runs; retain token plus IsDraftCancelled until explicit edit/new decision |
| Projection failure | Current view | Suspend validation, preserve draft/selection/cancellation, increment generation; refresh cannot restart a canceled draft |
| Stale validation query | Current view | Return StaleToken without mutation; controller clears stale draft and refreshes authoritative decision/handoff |

Render refresh uses controller RefreshDraftAsync rather than treating widget values as an explicit edit. DraftLifecycle is Uninitialized on a new token, Edited after any explicit edit/first initialization (including a null payload), and Cancelled after cancellation. Refresh may consume initial widget defaults only in Uninitialized; Edited revalidates its exact model value and Cancelled refuses reinitialization. Same-token publication and validation suspension preserve lifecycle; new-token publication resets it. Cancel projects cleared controls silently (no focus jump or draft event); explicit Reset still emits an edit when the editor is already empty.

`ResponseValidationTests` exercise every engine choice kind, opening purity and token-scoped query/submission. `InteractionModelTests` enforce generation, transition and retention guards. Windows workflows exercise actual click/key/drop routes, complete matches, correction, stale/handoff clearing and forced re-render retention. Broader P4/P5 accessibility/focus/playtest obligations remain phased.

## 5. Submission

**INT-9 [next P3]** One mutating submission is in flight per session. While one is pending, conflicting controls are disabled with a visible reason.
**INT-10 [next P3]** Input that is ignored must say why: invalid target, no matching offer, ambiguous mapping, stale decision, busy, engine refusal. Silent discard (`MatchController.RunAsync` today) is not allowed.
**INT-11 [next P3]** Duplicate click, key or drop events do not submit twice; the session's token consumption is the guarantee, the UI disable is a courtesy.

## 6. Selection, focus, cancellation

**INT-12 [next P4]** Selection is distinct from keyboard focus and hover. The model owns selection; the view owns focus.
**INT-13 [next P5]** Restore ordinary control focus safely after applicable source/action/decision/dialog/handoff/seek/replacement transitions; never target a disposed or previous-generation control. D20 defers the full keyboard/accessibility walkthrough, not this safety property. The new slice follows its shared interaction table.
**INT-14 [next P5]** Escape/Back cancels the nearest unsubmitted gesture/draft or closes a transient panel, and never submits or concedes. Required engine choices are not undone. D20 does not defer this ordinary cancellation behavior.

## 7. Decision treatment

Every `ChoiceKind` and `DecisionKind` has a declared treatment (OFR-13): dedicated renderer, generic renderer built from reusable primitives (candidate selection, multi-select, ordering, numeric allocation, Energy allocation, confirmation), or safe-unsupported (disabled, explained, inspectable). Do not build a control per card effect.

**INT-15 [now]** An unknown schema or malformed request is never submitted speculatively.

## 8. Keyboard and accessibility

**INT-16 [next P5]** Selection, validity, disabled and error states do not rely on colour alone. Full keyboard-only completion of every action/decision is deferred by D20 and is not a P5 or first-slice acceptance obligation. New touch/pointer paths retain state clarity.
**INT-17 [next P4]** Interactive controls expose a stable UI Automation `AutomationId`. These IDs serve the accessibility adapter **and** the Windows workflow tests, which today locate controls by `Name` strings (R15). One naming scheme, treated as a test API.

## 9. "All moves"

**D12 resolved for now:** keep "All moves" as a player-facing affordance. Re-evaluate after the first-time-player playtest (roadmap Phase 4).

## 10. Required tests

Transition table including invalid transitions; stale token/session/viewer discarded; duplicate input; mouse/keyboard equivalence; drag/drop cannot bypass offers; draft survival (a draft survives any refusal while the token is unchanged, and the existing refused-draft tests keep passing); resets on handoff/seek/replacement/fault; Escape never submits; every enum member has a declared treatment; keyboard-only completion of each supported schema.
