# Shared client interaction table

Updated 2026-12-05 after A4 verification. This table supersedes conflicting timing, cancellation and gesture descriptions in the scene spec, card composition spec, spike protocol and wireframes. It defines the first playable; rows explicitly marked later do not expand that milestone. The engine owns admission, App owns semantic drafts and submission, and Scene owns pointer capture and transient inspection.

## Timing and geometry

These are starting values for playtesting, expressed in logical pixels/dp rather than physical pixels. Changes belong here once, not in individual screens.

| Parameter | Shared value |
| --- | --- |
| Desktop hover preview | 300 ms over the same card; read-only |
| Touch/pen hold | 300 ms; movement must stay below the 10 dp drag threshold |
| Mouse drag start | 6 logical px, or the platform drag threshold if greater |
| Touch/pen drag start | 10 dp; crossing the threshold cancels the hold timer |
| Hand holds | First hold expands the hand and displays its count. A new press/hold on an expanded card inspects it; the first hold never cascades into the second |
| Touch hit areas | At least 48 x 48 dp for standalone controls; tiny Tool/marker visuals open a host-card details surface when their expanded hit areas would collide |
| Drop hit testing | Actual eligible target first, then at most 24 dp beyond an eligible target edge. Clip expansion to the stage; ties or several matching offers require a chooser. An expanded hit area never authorizes an otherwise ineligible target |
| Feedback | One glow color; distinguish source, selection and target using outline strength, a dot or label. No lift/return animation in the first playable |

## Shared transitions

The pending-choice decision token is separate from the revision used to reject stale displayed-state actions. Do not construct engine actions or recover action IDs by matching localized text.

| Context / input | Behavior | Submission and cancellation |
| --- | --- | --- |
| Visible card: desktop hover | Show a read-only Full preview after the delay, over a region that does not obscure current candidates | Never changes a draft; mouse-out closes the preview |
| Visible card: touch hold | Show the same read-only preview; release closes it. For the collapsed own hand, apply the two-hold rule above | Never submits; opponent hand backs expose counts only |
| Current own card: tap/click | Select an offered hand-card action/targeting draft, or open pinned action rows for an in-play card. Multiple distinct actions require explicit selection | Selection alone never submits. Tapping an explicitly enabled action row is a separate command |
| Read-only or opponent card: tap/click | Open pinned inspection without executable rows | Tapping a backdrop or Close/Back closes inspection |
| Own hand card: drag | Initial horizontal movement pans the hand; initial vertical movement past the threshold starts an authorized card drag. Capture one pointer and show eligible targets derived from the current offers | Either movement cancels hold inspection, including on read-only cards; no engine mutation during movement |
| Draft: release on one unambiguous eligible target | Ask App to validate the completed offered intent, then submit once | Capture the source token/scope; stale or refused submissions preserve the decision and explain the refusal |
| Draft: release inside the stage away from an eligible target | Park the card at the edge and retain the unsubmitted targeting draft | This replaces the earlier invalid-drop return animation. A release is not itself a backdrop tap |
| Parked draft: tap an eligible target | Validate and submit that intent once | If several offers match, show a chooser rather than choosing one |
| Parked draft: tap outside the parked card, candidate targets and explicit controls | Cancel the targeting draft and return to idle | No engine action has happened. The same tap must not activate the board underneath |
| Draft: Escape, right-click, Android Back or release outside the stage | Cancel the most local draft/drag; release capture | Never submits, ends the turn or concedes; do not roll back an accepted engine action |
| Required engine pending choice | Edit only the response draft and inspect authorized candidates. Board targeting, a tray, or a list are treatments of the issued schema | A backdrop tap cannot cancel the engine decision. Back can dismiss inspection or a local picker; it cannot abandon the required choice |
| Choice cardinality | Show a slot summary capped at 16 visuals plus selected/maximum counts for larger card picks. Ordered answers show numeric positions. Enable OK only when App validates the answer, including MinCount, multiplicity, ordering and allocation constraints | The visual cap does not limit the issued answer. Zero/minimum/maximum and quantity limits come from the issued choice; slots alone do not prove validity |
| Required Confirm choice | Render the supplied options, with localized labels | No/Yes submits the corresponding issued response; No is not a client-side undo promise |
| Choice: eye button | Temporarily hide the dim/banner/parked visual while retaining the draft; tap again restores it | Gameplay input is disabled while peeking. Inspection/menu remain usable; their taps do not cancel the parked draft |
| Draft overlay: menu, history, inspection or drawer | Open the requested passive surface and retain the current same-token draft | The triggering tap is consumed by the control and is not backdrop cancellation |
| Token/scope change, handoff, match replacement, replay seek or fault | Cancel capture/timers and retire drafts/overlays that refer to the previous decision or viewer. Clear private surfaces before handoff | Late completion cannot revive old selection, art or commands. Same-token passive redraw does not reset an edited draft |
| Pointer cancellation, second pointer or focus loss | End capture; cancel the active unsubmitted drag, never infer a drop | After a second pointer cancels capture, suppress gameplay from both pointers until release |
| End Turn | Submit its current offered intent once when enabled | Disable while busy, required choice pending, stale, or displayed publication not caught up; no queued taps |
| Opponent / AI turn | Show waiting feedback and the latest authorized board | No local gameplay action without an offer; inspection/menu remain available |
| Submission or displayed-state catch-up | Disable gameplay, availability cues and response submission until the latest authorized publication is displayed | Inputs are discarded, not buffered. Passive inspection uses the displayed snapshot, never undisplayed future state |
| Background / screen lock | Cancel pointer/hold state and stop speculative rendering. Suspend surface updates, release nonvisible image leases and stop admitting new gameplay | An already admitted session operation completes under existing session ownership. Resume re-reads the latest authorized publication before enabling input |
| Android activity recreation / process loss | Rebind to an existing session only if it survives. Otherwise show an explicit session-ended/reload-fixture route | Automatic durable recovery is later work; do not present a lost in-memory turn as resumed. Restarting the prepared fixture must be deliberate |
| Keyboard shortcuts | Escape cancels the nearest local draft or closes a surface; Enter activates the explicitly focused enabled control | Do not advertise full keyboard-only gameplay or screen-reader completion in this slice; those obligations are deferred |
| Retreat, later | App collects destination and exact payment as one validated intent, in either presentation order | Current engine retreat is one action, not an engine-issued payment choice. Never compute payment legality from icon counts |
| Concede, later / separately owned | Confirmation and queuing use the Engine team's concession contract when integrated | No new concession implementation or normal Back-to-concede behavior is authorized by this table |

## Displayed publication and watchdog

Track `(session, viewer, view generation, revision, event cursor)` separately from the decision token. The first playable applies a complete authorized publication without animation and acknowledges it for input only after the matching scene/hit-test model has been installed. Rendering and hit testing use the same immutable layout snapshot.

Use an injected monotonic clock and an initial 3-second catch-up watchdog, an engineering starting value. On timeout, discard only presentation work and install the newest complete authorized publication. If there is no valid publication, keep gameplay disabled and show recovery feedback. Never bypass session busy/fault/decision checks, manufacture a token, or reveal another viewer. Report watchdog activation as a defect even if recovery succeeds. Suspend the timer while the platform surface is inactive; on resume synchronize first.

## Executed A4 evidence — 2026-12-05

Headless real-engine checks exercise valid/expanded, ambiguous, parked and outside-stage drops; hold/pan arbitration; focus-safe hover; pointer cancellation; same-token draft retention; peeking and required-choice Escape; duplicate/stale rejection; busy/catch-up discard and retired-scope callbacks. Windows native gameplay includes hand drag and choice peek/Escape. Android completes the prepared turn, preserves a selected choice across live activity recreation, cancels an Energy draft on screen lock and requires explicit Start after force-stop/relaunch. Rejected/cancelled input does not submit a gameplay command; delayed artwork cannot revive a retired surface. See the [source/APK-bound scene checkpoint](../../clients/scene-evidence.json) for test scopes and separate physical observations. A5 reference performance, emulator survival and owner acceptance remain pending.
