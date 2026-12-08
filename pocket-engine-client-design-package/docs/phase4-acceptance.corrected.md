# Phase 4 layout, accessibility and playtest acceptance

**2026-12-04 disposition:** retained legacy WinForms execution protocol and spatial-correction history. The [active roadmap](../../docs/client/roadmap/cross-platform-client-roadmap.md) defines current A0–A5 success criteria; P4/P5 references below retain historical scope and do not map directly to those phases. Do not copy this document wholesale into Avalonia acceptance: its Windows harness, UIA and full P5 obligations are historical. For the new slice, [first-playable scope](First%20playable%20scope.md), [shared interactions](interaction-table.md), [rendering/cache](rendering-and-cache-contract.md) and [assets/fonts](assets-and-fonts.md) supersede conflicting prose below. Future Energy is required via merged main 8dc56f5 and regenerated v4 fixtures; do not reapply the historical patch. Concede and expanded animation events remain separately owned/later work.

**Checkpoint:** 2026-11-27. Engineering/evidence owner: Codex. Hardware operation, participant coordination and D12 product decision: User. Phase 4 remains Started. This is an execution protocol; unfilled records are not acceptance evidence.

## Current direction and returned findings — 2026-11-28

User clarified that the current Windows layout is provisional. This work proves core UI/UX functionality and resilience while developing the intended battlefield composition. Passing the previous matrix does not approve its table/list arrangement or freeze the visual design. Further first-time-player trials of that arrangement are paused while hand readability and choice inspection are addressed. The earlier package/protocol below remains the dated baseline.

Returned evidence: low-memory Win10 completed 72 automatic cases and all five facilitator rehearsals at actual 96 DPI. Two Win11 attempts each completed the matrix with 15 crowded-hand visibility failures; their case data contains both 96 and 144 DPI, with two displays connected. Mixed-DPI/harness behavior needs investigation alongside the actual hand problem; neither attempt is a pass. Archive hashes and run identities are retained in TestResults/phase4-reference-review/returned-review.json. Broad manual worksheets remain unfilled.

One experienced card-game participant supplied useful functional findings: hand inspection was not completed after 45 seconds/help; Energy attachment and attacking completed without help in 20 seconds each; the choice task took 60 seconds and required navigation/card-effect explanation; End turn completed without help in 10 seconds. The participant preferred All moves as a workaround for the unreadable hand and requested drag interaction. This is one formative observation, not a verdict on the permanent role of All moves. The returned participant CSV is separate from the automatic run's untouched worksheet.

The immediate defects are discoverable/readable hand cards and inspectable choice cards, including cards offered from a deck/search menu. Every offered card must expose its localized effect through viewer-authorized presentation data before commitment. Inspection/hover/focus must not edit or submit the choice. Successful click routes for Energy, attacks and End turn are retained while adding drag routes.

### Battlefield composition and confirmed positioning

User supplied battle field 1.png (game screenshot with zones isolated) and battle field 2.png (simplified colour regions) as spatial references. Both are portrait phone screenshots. Their relationships define a **portrait stage** that every platform shares: width-driven on phones (aspect 9:16 to 9:20), capped at 3:4 and centred on wide windows, with side panels that dock beside it when the window is wide enough and become drawers when it is not. Windows is not a landscape layout. The authoritative spec is *Battlefield scene spec: positioning and interaction (Phase 4)*; the S1 wireframes (boards A to G2) are the visual reference. Exact dimensions, decorative styling and animation remain iterative.

The opponent's half is the player's half rotated 180 degrees about the stage centre. Anchors below are percentages of the stage, from the player's point of view.

| Element | Target behavior/composition |
|---|---|
| Actives | Both Actives share the central axis, prominently facing each other across the middle (player about x38-61, y47-70; opponent about x40-60, y24-44). |
| Benches | Each Bench sits behind its Active, toward that player's outer edge (player y72-88, opponent y10-22). Slot count comes from the ruleset, not a constant of 3. |
| Deck/discard | Rotationally symmetric. Player: deck above discard on screen-right (deck x77-93, y48-63; discard y67-79). Opponent: discard above deck on screen-left (discard x13-24, y17-27; deck y29-43). Public counts and discard inspection remain available. This supersedes the earlier same-side decision, which misread the references. |
| Stadium | One shared engine-owned Stadium, displayed in its owner's zone and moved when ownership changes. The zone is rotational like the piles: player's left (x14-29, y49-63), opponent's right (x70-84, y27-41). Never create a second independent Stadium state. |
| Tools | A small tab outside the card's left edge, stacked for several Tools ("+n" beyond two). Tabs are always on the screen's left for both players and are never rotated with the opponent half. Retain a readable/inspectable host and access to each attached Tool's name/effect. App must preserve typed Tool identities/artwork keys rather than reconstructing them from localized display strings. |
| Hands | Own hand shows inspectable face-up cards; opponent hand uses anonymous card backs/fan derived only from its public count. No hidden card identity/art request is introduced. Keep readable accessible labels and a bounded crowded-hand representation. Maximum hand size comes from the ruleset (`hand.maxSize`). |
| Points | Filled/unfilled circles in the players' corner HUDs (player bottom-left, opponent top-right); the number shown comes from the configured target, not a fixed 3, driven by published scores and the configured target, with text/accessibility equivalents. |
| Energy orb | Player: bottom-right; opponent: top-left. The large icon is this turn's Energy and the small icon is next turn's, for both players. After attaching, the large icon becomes a grey circle until the next turn starts. The next-turn value depends on the engine work below. |
| Input | Drag hand cards to eligible battlefield slots or play zones. Basic placement, evolution, Tool attachment and Trainer/Stadium play must use the current offered action/response. Discard drops are enabled only when an issued choice/offer allows them. Invalid, ambiguous, stale and canceled drops are explained and preserve game state. Click/keyboard routes remain. |

Existing supplied C1 artwork suffices for the first functional scene. Neutral card backs, frames and score markers can be drawn initially; bespoke decorative assets can follow. Bitmap consumers remain on the shared budget, cancellation and viewer-scope pipeline. The engine owns state/legality; App owns semantic interaction; Windows owns drawing/hit testing/focus. A new scene must keep those boundaries.

### Interaction inventory supplement — 2026-11-28

User supplied the following additional behaviors. This inventory records intended features, existing support and unresolved details; it is not an implementation or acceptance claim. Features are staged into reviewable slices rather than all becoming prerequisites for the first wireframe.

| Surface | Recorded direction and implementation boundary |
|---|---|
| In-match menu | Circular menu at the bottom-left of the stage opens Concede and local settings, including sound, remaining actions and next-Energy display. Keep settings, game commands and leave/close distinct. Exact settings layout and audio scope remain to be designed. |
| Card inspection | Hover (desktop) or press-and-hold of about 0.3 s (touch) on a visible card opens an inspection overlay on the stage, not a screen-filling view, with proportionate artwork and complete localized card information, including printed HP where applicable. Retain readable text/explicit dismissal and a keyboard alternative; art alone cannot convey all rules. Offer the same inspection for choice/search/discard/Tool cards authorized by the current viewer. |
| Hand gestures | User confirmed: first hold expands the own hand and shows its count; a second hold inspects a chosen card. Drag initiation, hold duration/movement tolerance, cancellation and dismissal of the expanded hand still need an interaction specification. Opponent card backs can reveal only public counts. |
| Available-action glow | Cards in hand and in play receive a blue glow when they have a current legal play/use action. App maps current viewer-issued offers to the relevant card; the renderer does not calculate legality from Energy counts, names or printed text. Keep action availability distinct from selected, focused, hovered, valid-target and chosen-response states. Supplement the glow with a non-colour/accessibility indication. |
| Attack/retreat interaction | The Active is available when at least one attack or retreat option is actually offered. Long press opens the full card; the player explicitly selects the desired attack or Retreat control there. Energy sufficiency is part of engine admission, not a sufficient UI-only test: turn/status restrictions, costs/modifiers, destinations and other conditions still apply. One legal action makes the card available; it does not make every printed action legal. |
| Ability interaction | A usable activated ability contributes to its source card's blue glow. Long press opens the card, then clicking the enabled ability control submits the corresponding offered action or starts its engine-required choice. Passive, already-used or otherwise unavailable abilities remain readable without becoming executable just because text is present. Required triggered choices keep their explicit decision flow. |
| Attached Energy | Every revealed Pokémon on either side has visual attached-Energy type/count indicators, drawn on the bottom edge of the card and straddling it. Use published attached Energy, separate from current Energy Zone stock, next-turn preview, attack/retreat costs and Energy Discard. Keep types/counts understandable when crowded and through accessible text; never reveal an unrevealed opening Pokémon's details. |
| Remaining actions | User confirmed both a remaining-move list and an optional warning before End turn when other moves are available. Use current engine offers and typed availability queries; do not infer legality or count every combinatorial payload. Menu move-list access is now requested; D12's remaining comparison concerns main-scene prominence/placement once card-first routes are usable, rather than removing the requested access. Warning default/wording and settings persistence remain to be settled. |
| Next-turn Energy | User confirmed a preview of next turn's generated Energy. This is an engine-dependent feature, not a UI prediction or another name for current attachable Energy. Show/hide is a local display preference once the engine supplies authorized preview state. |
| Live HP | Battlefield Pokémon show current remaining HP prominently. Keep printed HP, effective maximum HP and damage/current HP distinct. A health bar may follow; numbers remain sufficient for the first slice and must not be replaced with a colour-only indicator. |
| Deck | Click/tap reveals remaining count. An always-visible small count is a proposed default for review. Deck contents/order remain hidden except where an engine-issued choice explicitly reveals cards. |
| Hand count | Expanded hand shows its count; an always-visible count is a proposed default for review. The normal collapsed hand must still be discoverable/readable without knowing a hidden gesture. |
| Discard top | Show a greyed/desaturated version of the last card entering the card discard. Clear the image when the pile becomes empty. Use engine-provided public pile ordering; Energy entering Energy Discard does not fabricate or replace the top card. Keep the original shared artwork immutable and full information inspectable. |
| Discard browser | Click/tap opens a separate view of discarded cards as images and Energy Discard by type/count. Include empty states, readable localized details, scroll handling and Close/Back. Opponent browsing is limited to engine-published public discard information. Default order/grouping remains a presentation choice; it does not reorder game state. |
| Battle start | Dedicated deck/opponent selection, validation/loading/error feedback and start/cancel flow. Reuse existing local Human/Heuristic/MCTS choices and content validation; this does not introduce online matchmaking. Record deck preview and rematch defaults before implementation. |
| Opening placement | Show who goes first and guide Active/Bench placement/confirmation using the engine's setup request. Preserve hidden opposing setup until reveal. UI must make the transition from selection screen to opening to ordinary play understandable. |
| Game end | Dedicated winner/loss/draw/reason view driven by engine outcome, including concession once supported. Record actions for rematch, return to setup, save/replay and exit. Fault/close/abandonment must not be presented as a verified result. Existing result-bar/save/replay support is a foundation, not this completed screen. |

#### Engine/application work explicitly identified

Concession appears in the session contract's command list but has no production player command or engine Concede action/WinReason at this checkpoint. The CLI's quit/concede text exits its loop; it does not provide the required recorded terminal transition. Implement concession through the engine/session boundary, journal and replay, with an identified conceding seat, confirmation and safe handling of in-flight AI work. Availability during setup, an opponent's turn/AI thinking and pending choices needs a policy decision. Closing a window remains a lifecycle operation rather than an implicit concession.

TurnManager currently samples Energy at StartTurn. NextEnergy is the current attachable Energy, and QueuedEnergy holds additional Energy already generated for that same turn. Neither is a committed future-turn preview. The engine must own when an upcoming Energy value is chosen, stored, exposed and consumed, and how overrides affect it. Include save/replay/RNG, agent-view and hidden-information verification and compatibility review. A client peek at RNG, speculative sampling or relabeling same-turn extras cannot implement this feature.

Before that engine work, specify whether the future preview is public to both players or only its owner, when it becomes known, and whether an effect can replace it. The display preference must not itself draw randomness, regenerate the preview or change which information the engine grants an agent/opponent. These policy details remain open; they do not block the initial spatial wireframe.

The existing description renderer already distinguishes printed stats from live HP/effects, and public views supply pile counts, card discard and Energy Discard. The new card face/inspection/pile views must preserve those distinctions. Tool artwork still needs typed projection metadata rather than lookup by localized display text. Audio playback/assets/service lifetime and volume/mute persistence are new work to scope; a visible sound setting must not pretend to control nonexistent playback.

#### Actionable inspection and cue behavior

User's additional glow/attack/retreat/ability details establish that full-card inspection is also an action surface for current eligible cards. Opening it, expanding the hand or reading a row remains non-mutating; explicitly clicking an enabled action control is a separate semantic command. Pair structured move/ability/cost display with current ActionId/token values in App. Do not recover actions by matching localized labels or hit-testing a prose description. Retreat destination/payment and attack/ability target choices continue through the engine-issued offer/spec path.

Hand/search/discard/replay inspection does not acquire executable attacks/abilities from printed card text. Only the current viewer's actual offers/choice authorize commands; replay stays read-only. If several attack, retreat or ability variants are available, present an explicit selection rather than guessing. An unavailable row can use the existing structured why-not query. Submission repeats session/token/admission validation; stale, busy, faulted or retired views cannot submit through an old card overlay.

Availability glow and per-row enabled state refresh from authoritative publications and input-block state. One available action must not enable all actions on that card. Eligible recipients of a selected drag/choice use target cues distinct from an acting/playable source. Clear or disable actionable cues at handoff, replacement, decision changes, replay/read-only state and blocked input. Do not infer or display an opponent's hidden legal-action set. The wireframe must show availability, selection, focus and target cues together so the visual meanings can be reviewed without committing final styling.

Existing published offers and typed AttachedEnergy data support these additions; they require new scene/inspection presentation and interaction work rather than client-side rules or speculative Energy generation. Draw cues through the existing bounded artwork/rendering pipeline, preserving named fallbacks and reduced-motion behavior.

#### Additional UX behaviors to specify in the wireframe/interaction map

- Define normal click/tap, hover/focus, first/second hold, drag threshold, valid-target highlighting, release-to-submit, invalid/ambiguous drop, Escape/Back and release outside a target. Inspection and hand expansion do not play cards or edit response drafts. Cancel gestures on token/view changes; retain alternate pointer/keyboard access.
- Specify entry points for attacks, abilities, retreat/switch/payment, evolution, Tool attachment and Stadium use/replacement. In the reference game, tapping an Active or Benched Pokémon with a usable action enlarges it in place and shows its ability, attacks and retreat as rows (S1 board C1). The Stadium's visual owner does not determine who may use it; current offers do. Attached overlays cannot be freely moved without an offered action.
- Show turn owner, phase, current attachable Energy, attached Energy/types, conditions, temporary effects and required decisions, including post-knockout promotion. Required choices must identify what is requested, permit candidate inspection and explain incomplete/illegal answers while preserving drafts.
- Define close/back/focus behavior for the menu, expanded hand, card inspection, discard browser and choice overlays. Recommended default: opening these views does not pause the engine or AI; any pause behavior is a separate feature. A new viewer/handoff clears private overlays before reveal.
- Define confirmation for concession and destructive match replacement, optional End turn warnings, and the distinction between save/leave and concede. The menu must identify the local seat and explain unavailable commands during AI work, fault or replay.
- Preserve history/recent events, replay navigation/read-only behavior, save/resume compatibility feedback, AI-thinking/loading feedback, retry/fault guidance and no-double-submit behavior when the old toolbar is replaced. Decide where these remain reachable.
- Minimum client area is 360 x 640 dp. Specify minimum-window/large-text behavior for hand fanning, overlays and piles, empty zones, missing artwork and low-memory fallbacks. Keep counts, HP, score and states readable with text/accessibility equivalents. Full P5 keyboard/focus/announcements keep their scope; the new scene must expose the hooks now.
- Record later product choices explicitly: audio effects/music and volume controls/assets; timers/time limits if desired; deck building/import within the UI; cosmetic animations, final card backs/frames and richer match summaries. These are not inferred from the screenshot or silently added to the first playable slice. Animation must honor reduced motion.

For the first prototype prioritize visible hand/choice information, the core card/drag/hold routes, essential HP/turn/Energy state and clear start/end transitions. Record health bars, decorative effects and audio separately. Concession and actual next-turn Energy preview require their engine/application work before presenting working controls for them. Remaining detail choices can be resolved with the wireframe instead of freezing the current appearance.

#### Real-game card actions and pending choices

Taken from the reference game's screenshots. Details and wireframes: scene spec section 12 and S1 boards C1 to G2.

| State | Behavior |
|---|---|
| Card actions (C1) | Tapping an Active or Benched Pokémon with a usable action enlarges the card in place; ability, attacks and retreat become rows. Only offered actions are enabled. |
| Choice banner | A required choice shows its prompt as a banner on the board with the rest dimmed. |
| Parked card (C2) | A card released away from a target parks on the left; valid targets glow; an eye button hides the dim, banner, parked card and overlays so the board can be read. The played card can be cancelled from this state (control not yet confirmed). |
| Dragging (C3) | The card follows the pointer. No eye button; the target under the pointer gets a stronger glow. |
| Confirm (G1) | A confirm dialog before some effects, from the engine's Confirm choice kind. |
| Card picks (G2) | A tray with one numbered slot per required card, from the pending choice's MinCount, MaxCount and Cardinality. OK stays disabled until the count is allowed. |

Later states (turn banners, attack, damage, knock-out sequence, buff and condition markers, opening placement, menu, game over, battle start) are in scene spec sections 13 and 14, with boards H to U4 in the S1 wireframes. Bench Pokémon show only buff or debuff markers; status conditions apply to the Active only.

Glow colours come only from the viewer's current offers. The first playable uses one glow colour; a second colour for targets is deferred. The Auto toggle (an AI decides for you) is deferred.

#### Displayed-state input gating

Game input is blocked, not buffered, until the displayed state reaches the engine's truth. Menu, inspection and drawers stay available, and inspection shows the displayed state. A watchdog force-syncs the displayed state to the truth after a few seconds, so an animation fault cannot lock input. A confirmed concession waits for the displayed state to catch up. The first playable has no animations or AI pauses, but the gate and watchdog exist from the start.

#### Variable rules

Nothing is fixed at 3 points, 20-card decks, 3 Bench slots or a 10-card hand; the ruleset supplies each. Wireframes show defaults. A stress-ruleset gallery (many points, long hand, extra Bench slots) is a layout test, not a separate design.

### Planned delivery sequence

1. Review the S1 wireframes against the two references and the explicit positioning choices. They must show the default hand, pending-choice inspection and the 360 x 640 dp arrangement (boards A to G2 cover these; remaining states are being drawn). Agree spatial relationships before replacing views; this is not final art sign-off.
2. Build a playable vertical slice of the scene: central Actives/behind Benches, readable hand and Basic drag to an offered slot, with candidate inspection. Address the Win11 visibility finding in this work rather than continuing to tune the superseded table layout.
3. Add pile/Stadium zones, evolution/Tool/Trainer drops, Tool overlays, opponent card backs and score circles in reviewable increments. Reuse live/replay presentation and the existing admission/token/resource guards.
4. Test task outcomes and relationships after each increment: correct legal action, invalid/stale drop unchanged, visible/reachable hand, readable candidate rules, privacy, UIA identity and bounded artwork. Replace implementation-specific row/column assertions with approved scene relationships when the renderer changes. Do not weaken rule/privacy/resource checks to make the new view pass.
5. Repeat a short functional playtest once both the card-first and All moves routes work. State the question for each task and record help/errors. Review D12 after that evidence; keep All moves available/default off in the meantime. Visual refinement continues after functional success.

MC-2/MC-6 and P4 exit remain incomplete. A requested sample size or repeated testing of the old appearance is not a substitute for fixing the reported functional gaps. Full P5 keyboard/focus/announcement obligations retain their scope; accessibility hooks must survive the scene replacement.

## Local engineering and reference layout

The native `--layout-acceptance` harness captures English, Spanish and deliberately expanded/CJK labels at minimum/default window sizes. It checks scroll reachability of board/hand controls, space for card name/HP/state lines, pinned turn commands, crowded-hand scrolling and native UIA names/identities. Synthetic enlargement at 1/1.25/1.5/2 changes WinForms geometry/fonts on the current display. It does **not** change Windows DPI or certify monitor transitions. Every case records actual DeviceDpi separately.

The initial review reproduced a minimum-size defect: inline card details/history squeezed the board lists to zero height. The repair bounds those panes, collapses deck/mode setup after entering a match, and uses a scrollable content viewport with a board-space floor. New match, Match setup and turn commands remain outside the scrolling content. Opening details/history/All moves brings the content into view. The nominal 980×640 logical minimum is capped to the monitor's work area at high DPI. The Active receives more width relative to the compact Bench; the drawer retains its intended baseline width. Single-column grids stay within their viewport when fonts/text expand. Scroll clipping cancels tile/preview/tray artwork work and releases images, with reissue on return; late completions remain guarded. At smaller sizes, scroll to inspect supplemental content; closing Card details/History restores space.

Use the same internal package on the low-memory Win10 and Win11 reference machines. Run Run-Layout.cmd at the normal resolution first, using one active primary display for the automatic matrix; reconnect other displays for the manual monitor checks. On a display that offers them, repeat at Windows **100%, 125%, 150% and 200%**, restarting the client/harness after each change. Record unavailable scales rather than substituting the synthetic cases. Return each Results ZIP, including failed attempts.

Open the ordinary client for the physical walkthrough. At each actual scale:

1. Start/resume a match; resize down to its minimum. Check opening, ordinary turn, All moves, a choice, Card details/History together, enlarged card and the why-not dialog.
2. Confirm both sides' Active/Bench names, HP and state are readable or have a usable inspection route; the first and last cards of a crowded hand remain reachable when that state is available. Review the runner's synthetic 30-card screenshots separately; they are rendering fixtures, not resumable matches. Turn commands must stay visible while content scrolls.
3. Check long supplied Spanish text and the retained synthetic/CJK screenshots for clipped labels, overlapping controls, missing glyphs and unreachable buttons. Ellipsized compact labels must have an inspection route; rules text may scroll.
4. With differently scaled monitors connected, move the live window and enlarged dialog between them in both directions. Check bounds, artwork sizing, dialog ownership and no stale private image. Disconnect/reconnect the secondary display while the client is open. Record each resolution/scale and whether a dialog was open.
5. Repeat normal play on the 4 GiB machine, noting missing/fallback artwork and whether text/input remain usable. Existing deterministic budget-denial checks supplement this observation; this is not a new performance target or unrestricted OS-memory-pressure proof.

Record operator/date, package ID, machine/run ID, actual display scales/resolutions, each step's observed result, failures and screenshot locations in manual-notes.md. No step is implicitly passed by a successful automatic run. MC-6 remains incomplete until physical evidence is reviewed.

## Accessibility scope and walkthrough

Phase 4 checks stable IDs and meaningful control names, current-view item exposure, readable geometry and selection distinct from focus/hover. Native property snapshots supplement the existing hot-seat clearing regression; they do not traverse the entire UIA tree or replace assistive-technology use.

Record a keyboard/Narrator walkthrough as an exploratory finding list: start/resume, select and inspect a card, choose a move, complete an opening/choice, scroll content, open/close dialogs, hand off between humans and replace/replay a match. Inspect the hot-seat curtain before Ready and confirm the previous hand/rules/choice are absent from visible controls and accessible items. Record missing names, trapped focus, selection confusion, colour-only states or private text with the action that exposed them. Do not copy private test information into public diagnostics.

Full keyboard-only completion, layered Escape/focus restoration, announcement prioritization, screen-reader full-match, contrast and non-colour acceptance remain **Phase 5** obligations (INT-13/14/16 and PRS-13). MC-3/4/5/7 remain incomplete; this protocol does not retag them or claim their completion. Phase 4 must still repair any privacy or unusable-layout regression its own changes introduce.

## First-time-player protocol and D12

Recruit three people who have not used this client, if available; record the actual sample and their familiarity with the card game. This is a small formative study, not statistical validation. A smaller sample or missing task must be reported explicitly for User disposition. Use participant IDs rather than names. The facilitator prepares the fixtures and may explain the rules needed to understand each goal, but gives no UI navigation hints during the initial attempt.

Use PLAYTEST.md and the matching blank CSV from the package. The facilitator resumes the specified fixture before each task so no long game or random draw is required. Each fixture is a real recorded match generated through engine actions and replay-verified against the packaged rules/cards; no developer panel or hand-edited game state is involved. Do not show facilitator metadata to participants before the attempts.

| Task | Goal shown to participant | Fixture |
|---|---|---|
| T1 | Find a card in your hand and read its full rules and illustrator credit. Tell us which card you chose. | 01-card-energy.pocketmatch |
| T2 | Attach the available Energy to one of your Pokémon. | Reload 01-card-energy.pocketmatch |
| T3 | Make one attack against the opponent. | 02-attack.pocketmatch |
| T4 | Complete the choice the game is asking you to make. | 03-choice.pocketmatch |
| T5 | Finish your turn without making another move. | Reload 01-card-energy.pocketmatch |

For each task record completion, elapsed seconds, misclicks/errors, help requested/given (with exact words), route used, whether All moves was found/used, and participant comments. Stop the initial unassisted attempt at three minutes or when the participant asks to stop. Then help them finish if needed and record that separately as assisted completion. Technical fixture failures are task failures to investigate, not participant errors. No score is inferred from the time limit.

After all initial tasks, show the existing All moves toggle and ask the participant to repeat an action-selection task with it available. Record whether it helped identify an offered action, caused confusion, hid the normal context route, or was preferred over selecting a card. This prompted follow-up is **not** independent first-discovery evidence. Keep the ordinary client and default-off All moves behavior for the initial attempts.

D12 review combines the task records and comments. Current recommendation remains **keep All moves available, default off**, pending evidence. If it rescues action discovery, retain it and consider clearer labeling; if it confuses users, propose a concrete label/placement or contextual change and retest. Removing or relegating it requires evidence that ordinary card/target routes cover the tasks and an explicit User product choice. Codex summarizes observations, assistance and limitations; User decides whether to retain, revise or defer. No automatic test or facilitator-only dry run decides D12.

## Evidence and exit boundary

Local output lives under TestResults/phase4-acceptance/. Returned package runs retain inventory, exact payload hashes, actual DPI, screenshots, native properties and untouched failure logs. Playtest/manual files remain explicitly NOT PERFORMED until an operator records observations. Keep automated layout success, physical layout acceptance, assistive-technology exploration and first-time-player results distinct.

Review against [the Phase 4 exit criteria](../../docs/client/roadmap/windows-client-roadmap.md#phase-4--views-battlefield-ux-and-image-lifecycle-after-3), [manual check scope](../../docs/client/architecture/manual-checks.md) and [D12](../../docs/client/architecture/decision-register.md). Update those dispositions only after the corresponding evidence exists. Hosted validation remains pending independently.
