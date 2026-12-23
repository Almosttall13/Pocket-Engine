# Battlefield scene spec: positioning and interaction (Phase 4)

Drafted Nov 29, 2026. Replaces the battlefield positioning text in `phase4-acceptance.md`. Where the two disagree, this page wins. Status words: **Decided** (owner stated it), **Accepted** (owner approved a proposal), **Open** (needs an answer), **Deferred** (intentionally later).

**Updated 2026-12-03:** [first-playable scope](First%20playable%20scope.md) governs the milestone. [Shared interactions](interaction-table.md) supersede earlier timing/cancellation rules; [rendering/cache](rendering-and-cache-contract.md) governs inputs and memory; [assets/fonts](assets-and-fonts.md) records Android 12, solid-color frames, supplied icons and selected fonts. Later reference-game states below remain design inventory, not first-slice prerequisites.

## 1. What was wrong in the old text

- It said both players' deck and discard go on the screen-right side. **That is wrong.** The scene uses rotational symmetry (section 4).
- It said "Windows landscape composition", but both reference images are portrait. The scene is a **portrait stage** centered in a landscape window (section 3).
- It never defined "mirror", "lane" or "owner-relative". Section 2 does.
- The positioning prose is a sketch of the two reference images. Section 5 gives the anchors as numbers so two people build the same thing.

## 2. Terms

- **Stage**: the portrait board. It is width-driven on phones, with extra height for hand/prompts, and capped at 3:4 on wide windows; card aspect ratios do not stretch.
- **Panel**: a side region outside the stage. Panels collapse to drawers.
- **Axis**: the horizontal line between the two Actives. Stage center is the point halfway across the axis.
- **Player half / opponent half**: below / above the axis.
- **Rotation rule**: the opponent half is the player half rotated 180 degrees about stage center. A thing that sits at screen-right on the player half sits at screen-left on the opponent half, and a thing lower on the screen sits higher.
- **Slot**: one place a card can sit (Active, a Bench position, a pile, the Stadium zone).
- **Offer**: an action the engine currently issues to the viewer. Only offers make something playable, glowing, or draggable.

## 3. Frame

```
+---------+-------------------------------+---------+
| left    |  STAGE (portrait, about 3:4)  | right   |
| panel   |  board + hand                 | panel   |
| (collap-|                               | (collap-|
|  sible) |  [ INSPECTION OVERLAY ]       |  sible) |
| events, |  large card, rules,           | remain- |
| history |  action buttons               | ing     |
|         |                               | moves,  |
|         |                               | choice  |
+---------+-------------------------------+---------+
```

- **Decided.** Stage is centered and width-driven on phones; wide windows cap it at 3:4 and fit available height. Extra window width goes to side panels; extra phone height goes to hand/prompts.
- **Decided.** Both panels collapse to drawers on narrow windows. The stage never reflows into a different arrangement.
- **Decided.** Card inspection appears as an overlay on the stage, like the real game. It is not in a side panel.
- **Left panel**: recent events, history, match info. **Right panel**: remaining moves, the choice prompt and candidate list. These are the proposed jobs; the exact split is **Open** until the wireframe is reviewed.
- **Open.** Overlay placement during a pending choice. The overlay must not cover the candidates the player is deciding between. Wireframe state C shows the proposal: the overlay sits over the half of the stage that holds no candidates, and the board behind it dims.
- **Resolved later in section 11.** Target minimum client area is 360x640 logical units. Record actual logical work area separately from physical pixels; a 1366x768 display at 150% is about 910x512 logical and cannot be treated as a 640-high minimum-size pass. Smaller work areas need an explicit viewport/reachability check.

## 4. Symmetry rule and its one exception

1. **Decided.** Define the layout once, for the player half. Draw the opponent half by rotating that definition 180 degrees about stage center. One layout definition drives both halves, so the rule is directly testable.
2. **Decided.** Both players' cards are the same size. An Active is larger than a Bench card, as in the references.
3. **Exception, Decided.** Tool icons are on the **left side for both players** and are not rotated. (Assumption to confirm: left edge of the host card.)
4. **Open.** Hand fans. Player hand is face-up at the bottom edge. Opponent hand is card backs at the top edge, built from the public count only.

## 5. Anchors

Approximate positions read off the reference image (543x726), as percent of stage width and height from the top-left. They are for relative placement, not pixel truth. The reference is drawn by hand, so the opponent column is not an exact rotation of the player column; the implementation uses the exact rotation.

| Slot | Player half | Opponent half (rotated) | Status |
| --- | --- | --- | --- |
| Active | x 38-61, y 47-70 | x 40-60, y 24-44 | Decided |
| Bench (3 slots) | x 24-76, y 72-88, behind the Active | x 28-72, y 10-22 | Decided; empty slots drawn as outlines (Accepted) |
| Deck | screen-right, upper: x 77-93, y 48-63 | screen-left, lower of the two: x 10-24, y 29-43 | Decided |
| Discard | screen-right, lower: x 79-93, y 67-79 | screen-left, upper of the two: x 13-24, y 17-27 | Decided |
| Stadium zone | screen-left: x 14-29, y 49-63 | screen-right: x 70-84, y 27-41 | Decided |
| Energy Zone orb | bottom-right, center (80, 94) | top-left, center (26, 7) | Accepted |
| Points | bottom-left HUD bar, at the bottom of the window over the hand (owner, 2026-12-18) | top-right HUD bar, y 0-4 | Decided |
| Hand | bottom edge, x 29-71, y 91-100 | top edge, x 34-67, y 0-7 | Decided |
| Menu button | left of the Bench, level with its cards' tops; above the Bench when 4 or 5 slots fill the row (owner, 2026-12-18) | none | Decided |
| End Turn | right of the axis, about y 42-48 | none | Accepted |

- **Pile order rule.** Player: deck above discard. Opponent: discard above deck. Both follow from the rotation.
- **Stadium.** One shared engine-owned Stadium, drawn in its **owner's** zone. It moves when ownership changes. Never keep a second Stadium state in the scene.
- **HUD bars** hold points (filled and unfilled circles), the player name and a **reserved timer slot** (clock icon and mm:ss; empty until a time-limit feature exists). Names truncate with a tooltip.

## 6. What a Pokemon card on the stage shows

Priority order, highest first. If space runs out at minimum size, drop from the bottom.

1. Name and current HP as a number (top-right). Never replaced by a bar.
2. Attached Energy type and count icons, small, lower-left. Shown for every revealed Pokemon on both sides.
3. Special Condition markers.
4. Tool icon on the left side.
5. Availability glow (blue = has a current offer). Needs a non-color cue as well.
6. Evolve cue (second color): **Deferred.**

Printed HP, effective maximum HP and damage stay distinct; the card shows current HP. Unrevealed opening Pokemon show nothing about themselves.

## 7. Input

Use the [single shared interaction table](interaction-table.md). Starting values are 300 ms hover/hold, 6 logical px mouse drag (at least the platform threshold), 10 dp touch/pen drag, and 48 dp standalone touch hit areas. Release inside the stage off target parks an unsubmitted card; a subsequent backdrop tap cancels it. Release outside the stage cancels. No return/lift animation in the first playable. A required engine pending choice cannot be undone by backdrop cancellation.

Every drag has a tap/click-source then tap/click-target route. Full keyboard-only gameplay is deferred; ordinary Escape/Back and explicit-control behavior are specified in the shared table.

**Hand.** Mouse: hover raises a card, hover or click opens inspection. Touch: first hold expands the hand and shows its count, second hold inspects a card. The hand is always visible and fanned. Overlap is computed from the current hand size, with a minimum visible strip per card. Do not hard-code 10. Read the limit from the ruleset, because later modes or card effects may change it.

**Inspection overlay states.** Hover preview (non-modal, dismisses on mouse-out). Pinned (click or hold; dismiss with Escape or click outside). Action controls inside the overlay (attack, retreat, ability) are enabled only by a current offer. Opening or dismissing inspection never plays a card or edits a choice draft.

## 8. Boundaries that do not change

- Engine owns state and legality. App owns semantic interaction and projects typed Presentation rendering data. Shared Scene owns drawing/hit testing; platform shells own hosting, input mapping and lifecycle. Scene has no direct engine CardView/JSON input.
- The scene never computes legality from names, Energy counts or printed text. Glow, drag targets and enabled buttons come from the viewer's current offers.
- Opponent hand shows card backs from the public count only. Never show the opponent's legal-action set.
- Clear private/obsolete overlays on handoff, replacement, replay seek, token/scope changes or fault. Catch-up alone preserves passive same-view inspection, as required in section 9; inspection uses only the displayed authorized snapshot.

## 9. Opponent-turn feedback

- **Decided.** The first playable has no animations and no AI thinking pauses. The board shows final state at once.
- **Accepted groundwork:** (a) the scene reads a displayed state through one entry point; (b) each result's events arrive as an ordered, viewer-filtered list; (c) every board change maps to an event (audit this); (d) a reduced-motion flag exists from day one, and animations-off is its default (replaced on 2026-12-23: motion is on unless the device asks for reduced motion, see [Milestone 7](../../docs/client/roadmap/milestone-7-card-animation.md)).
- **Open:** the displayed-state model for later animation (the engine stays the truth; the screen replays events and a skip lands on the true state). Owner is reviewing the explanation.
- Animated events to cover later: attack, damage, heal, knockout, status applied or cleared, coin flip, evolution, Energy attached, card played, draw, shuffle, point gained, discard, removed from discard. A separate `battlefield-feedback.md` will hold the event table.

**Input while the displayed state catches up (decided 2026-11-29).** Game input is blocked until the displayed state has reached the engine's truth. Looking around is never blocked.

| Input | While catching up | Why |
| --- | --- | --- |
| Game actions: drag, tap-to-play, attack, retreat, End Turn, answering a choice | Blocked, not buffered | Offers belong to the truth; a buffered tap would act on a board the player has not seen |
| Glow, drop targets, enabled buttons | Off until caught up | They come from current offers |
| Menu and history | Allowed | They do not change the game |
| Inspect (hover, press-and-hold, pinned) | Allowed, shows the displayed state | Inspection must not reveal what the animation has not shown yet |
| Panels and drawers | Allowed; the move list is greyed | The list is built from offers |
| Concede | The menu opens; the confirmed concede is submitted once caught up | It is an engine action, so it follows the same rule as a pending choice |
| Skip (when animations exist) | Allowed | Jumps the displayed state to the truth |

A watchdog starts at 3 seconds as an engineering default using an injected monotonic clock. It installs the newest valid viewer-scoped publication or keeps gameplay disabled with recovery feedback; it never bypasses a busy/faulted session. Background/resume and publication identity follow the shared table. The first playable has no animation timeline.

## 10. Decisions summary

| # | Item | Status |
| --- | --- | --- |
| 1 | Portrait stage, overlay on stage, both panels collapsible | Decided |
| 2-3 | Rotation rule; Actives on axis | Decided |
| 4 | Equal sizes between players; Active larger than Bench | Decided |
| 5 | Ruleset Bench count, empty outlines (three in standard examples) | Decided |
| 6 | Pile positions (player right, opponent left; discard above deck on the opponent side) | Decided |
| 7 | Stadium in owner's left zone | Decided |
| 8 | Tools left for both players, no rotation | Decided |
| 9-11 | Energy icons, live HP, own hand | Decided |
| 12 | Hand size from ruleset | Decided, conditional |
| 13-15 | Opponent hand backs; hand gestures; points | Decided |
| 16-18 | Energy orb; menu; End Turn | Decided |
| 19 | Blue glow decided; evolve cue | Deferred |
| 21 | Drag thresholds | Accepted |
| 22-24 | Discard top; browser; deck count | Decided |
| 25 | Reserved timer slot | Decided |
| 26 | Feedback: no animation in first playable | Decided; model awaiting review |
| 27 | Concede | Recorded queued policy; implementation separately in flight; later client work |
| 28 | Next-turn Energy preview | Required in slice; supplied energy-preview.patch, integration pending |
| 29 | Start, opening and end screens | Later |
| 30 | All moves available, default off | Decided |

## 11. Questions: answered and still open

**Answered by the owner on 2026-11-29**

1. **Tool icon placement:** the left edge of the whole card slot, not of the card art.
2. **Inspection during a pending choice:** the board is dimmed.
3. **Panel contents split:** accepted as drafted.
4. **Next-turn Energy preview:** public to both players. The supplied Engine patch rolls initial previews after setup, consumes/advances a preview when Energy is generated, and supports explicit effect-driven changes. Render the published value, never assume it cannot change until a turn boundary. Save/replay/RNG evidence belongs to patch integration.
5. **Concede:** available in every scenario listed, including while a choice is pending, but it only takes effect once the pending choice is resolved. The conceding seat is recorded.

**Still open**

**Answered in the second round (2026-11-29)**

1. **Concede:** the engine queues the request and applies it when the pending choice resolves. Accepted.
2. **Displayed state:** input is gated until the displayed state reaches the truth, with the menu and inspection always available (section 9).
3. **Mobile first** is the design constraint; phones are portrait-only at first. Device floor: Windows 10 on an i3 with 4 GB, and a Redmi 9A or Galaxy A01 class phone.

**Approved in the third round (2026-11-29):** the displayed-state input gating in section 9, and the rule that a confirmed concede waits until the displayed state has caught up.

**Minimum window size (accepted with wireframe D, 2026-11-30)**

| Case | Rule |
| --- | --- |
| Smallest client area | 360 x 640 (dp on phones, logical pixels on Windows) |
| Reference phones | Both floor phones are about 360 dp wide and about 760 to 800 dp tall (from memory; check the spec sheets) |
| Stage | Width-driven. On phones the aspect runs from 9:16 to 9:20; on wide windows it is capped at 3:4. Extra phone height goes to the hand and the prompt |
| Right panel docks | When window width is at least stage width + 280 |
| Left panel docks | When window width is at least stage width + 560 |
| Narrower than that | Both panels are drawers |
| Touch target floor | 48 dp standalone controls per shared table. Five 56 dp Bench slots plus four 12 dp gaps and two 16 dp margins occupy 360 dp; Tool tabs use host-card inspection when separate hit areas collide |
| Check on Windows 10 at 1366 x 768 | At 100% and about 690 logical usable height, stage is about 517 wide and both panels can dock. Record actual scale/work area; at 150% repeat reachability rather than reusing physical-pixel arithmetic |

**Still open**

1. The watchdog has a starting value of 3 seconds in the shared table; tune from evidence while retaining publication/decision guards.
2. Questions from the second wireframe round are in section 14.

## 12. Card actions and pending choices (from the real game, 2026-11-30)

Wireframes C1 to C3, G1 and G2 (later boards are in section 13) in the Design artifact "Battlefield wireframes (S1)" draw these states. The real game uses on-board overlays, not a move list.

| State | What happens | Notes |
| --- | --- | --- |
| Card actions (C1) | Tap an Active or Benched Pokémon with a usable action. The card enlarges and its ability, attacks and retreat become plates over it (owner, 2026-12-18): retreat over the printed retreat bar, one size for every cost (room for five Energy) and a little past the card's right edge, cost first; attacks and abilities stacked above it, right edges aligned, from the card's left edge, attack names starting after room for five Energy; a marker for each attached Tool up the left side above them. A Benched Pokémon's ability sits just under the art frame. Names stay on one line, drawn smaller when long, and a cost of 0 shows nothing. Attached Energy is a line below retreat from the plates' left edge (more than five: one of each type with its count); a live badge with the HP left and the type symbol covers the printed HP | Usable plates are shaded dark, light, dark from left to right: abilities and attacks in the Pokémon's type colour with the blue glow, retreat in light grey without it. Unavailable plates are `#9CA8B4`, with the reason only in their spoken name; Energy the cost lacks is grey. The board is lightly dimmed, tapping outside closes it |
| Confirm (G1) | Some cards ask first, for example "Use the effect of Kid's Room?" with the card enlarged and No and Yes buttons | Pending choice of kind Confirm |
| Pick cards from the hand (G2) | A tray with one numbered slot per required card, eligible hand cards glow, OK enables when the count is allowed | Slot count comes from the pending choice's MinCount, MaxCount and Cardinality. A range needs a rule: show MaxCount slots and enable OK from MinCount |
| Pick a target, card parked (C2) | A card released off target inside the stage parks on the left; eligible targets glow and a banner states the request | Backdrop tap cancels an unsubmitted draft only. Required engine choices use their issued response semantics |
| Pick a target, dragging (C3) | The card follows the pointer, targets glow, the target under the pointer glows more strongly (accepted proposal) | No eye button while dragging. Releasing off a target parks the card |
| Eye button | Hides the dim, banner, parked card and any other overlay to show the board | Appears once a card is parked or an ability is choosing, not during a drag |

**Energy orb.** The large icon is this turn's Energy and the small icon is next turn's, for both players. After this turn's Energy is attached, the large icon becomes a grey circle until the next turn starts; the small icon stays.

**Decisions and removals.** The choice prompt is a banner on the board; the right panel keeps a text list of the same choice for keyboard and screen readers. First playable uses one glow colour; two colours (yellow for abilities, blue for targets) come later. The phone bottom move sheet is dropped because the card rows replace it.

**Resolved.** Backdrop tap cancels an unsubmitted parked draft; explicit controls consume their own taps. Required engine choices cannot be rolled back this way. Auto remains deferred.

## 13. Turn flow, damage, knock-out, setup and menu (from the real game, 2026-12-01 to 2026-12-02)

Observed in the owner's screenshots of the real game and drawn in boards H to U4 and O of the Design artifact "Battlefield wireframes (S1)". Anything marked "mine" is not observed. All of these events run behind the displayed-state gate in section 9.

| State | Board | What happens | Notes |
| --- | --- | --- | --- |
| Turn change | H | A tilted banner crosses the board: "Your turn" in blue, "Opponent's turn" in red. A dark pill below reads "Current turn: N", counting both players' turns | No dim. The opponent's banner colour is as observed; the clock beside each name is a per-player match clock, drawn as a placeholder |
| Attack choice | C1, L | Tapping the attack row shows an "Advantage" tag on the attacker and a "Weakness" tag on the defender when the type matchup applies | Tags come from the engine's weakness data, not from client rules |
| Attack declared | I1, I2 | The attacker enlarges and a banner names the attack and the Pokémon. Your banner takes the attack's type colour; the opponent's is grey. A pill can say how many cards the effect uses, for example "There are 2 cards that can be targeted by the effect" | The event needs the cards the attack reveals |
| Damage | J, L | A burst shows the number, with a label: "Weakness" or a condition name such as "Poison". The defender's HP counts down and the bar drains | Burst label comes from the event: amount and reason |
| Knock-out | L | No single screen. Sequence: HP reaches 0, the whole stack (Basic, evolutions, Tool) moves toward the discard, the cards enter the discard in order with the Tool on top, then the points band | The event must carry the stack in order |
| Point scored | K | The board blurs and a blue band shows the scorer, the avatar and numbered circles, with the new point filled | Circle count is the points target from the ruleset |
| Promotion | M | After a knock-out the owner picks a replacement. White pill: "Please choose a Pokémon to switch in". Bench candidates glow blue. Light wash, eye button, menu | Same screen as retreat's Bench pick |
| Waiting for opponent | R | The same pill with red text: "Waiting for opponent…". Nothing glows | No eye button seen. Concede still queues |
| Retreat | O, M | The retreating Pokémon enlarges. Pill: "Please choose 2 Energy to discard". A tray labelled Discard has one numbered slot per Energy; the attached Energy sit below as glowing chips; OK stays grey until the slots are full. Then the Bench pick | Order of the two screens is not confirmed. Slot count and Energy come from the pending choice |
| Evolve | N | Works like playing an effect card: drag onto an eligible Pokémon to evolve at once, or release elsewhere to park the card on the left and tap a glowing target | Banner wording is mine |
| Pick from a list | G3 | A deck search opens a full-height tray: pill prompt, one numbered slot per card, candidates in a scrolling grid, greyed OK, eye button | Differs from G2, where the board stays visible |
| Buffs and conditions | P | Round markers under the HP number, stacked downward. See below |  |
| Match introduction | U1 | Full-screen "VS.": the opponent on a red band, the player on a blue band | Avatars, profile line and badges are online features and are dropped |
| Going first | U2 | A coin screen: "Going first" over a Poké Ball | The "Going second" version has not been seen |
| Opening placement | U3 | On the board. Pill: "Please put a Basic Pokémon in the Active Spot." Only Basic Pokémon in the hand glow. A label states who goes first. The opponent's Active is already down, face-down | See setup rules below |
| Menu | U4 | A sheet over the lower left: Concede (red outline), Settings, Battle Log | The confirmation for Concede and the contents of Settings have not been seen |
| Game over | S | Full screen: result, Battle Log, Card of the Game, a table of turn order, turns, both players' points and damage done, "Tap to Proceed" | Card of the Game and damage done are not engine data; later |
| Battle start | T | A sheet: mode, opponent card back with an "AI" tag, deck, Battle!, close, Auto | Mine, adapted: Human, Heuristic or MCTS opponent; deck validation; no rewards |

### Markers

**Decided.** A round marker sits on the right edge of an Active under its HP number: an orange triangle in a white circle for a buff or debuff, a purple drop for Poison, a yellow cell for Paralysis. Several stack downward, buff first. A Tool is the chip outside the left edge, as before. Bench Pokémon cannot have status conditions, so a Bench Pokémon shows only a buff or debuff marker, inside the card's right corner (the gap between Bench slots is too narrow for an outside marker next to a Tool tab). A larger marker at the left edge above the menu means an effect on the whole player, such as a Supporter that lasts the turn. Tapping or hovering a marker should say what it is and where it comes from, and every marker has a text equivalent. Icons for Sleep, Burn and Confusion are placeholders.

### Setup

**Decided.** After the Active is placed, the player and the AI may add Basic Pokémon to the Bench before turn 1. The real game shows no screen or prompt for it: the Bench slots simply accept Basic Pokémon from the hand. The opposing placements stay hidden until the engine reveals them. How a player says they are finished, and what the reveal looks like, are not yet known (section 14).

### Deferred

The Auto toggle; a second glow colour; timers and clocks beyond placeholders; Card of the Game and damage done; ranked, rewards, avatars and badges; and the playmat backgrounds. The icon strips along the screen edges in one screenshot belong to that playmat and carry no gameplay.

### Engine facts to check

Current event gaps and proposed information are inventoried in [battlefield feedback](battlefield-feedback.md), pending Engine review. Retreat is currently one action with destination/payment rather than the separate pending choice assumed by the reference inventory. Concede is separately in flight. Future Energy is implemented in the supplied root patch, not yet integrated here; it projects public Preview and requires preview-enabled fixtures. Expanded animation events do not block this nonanimated slice.

## 14. Open questions after the second wireframe round

1. Parked cancellation is resolved in the shared table; no product answer remains pending for this behavior.
2. Retreat: does the Energy-discard screen come before or after the Bench pick?
3. Setup: how does a player finish placing Bench Pokémon, and what does the reveal look like?
4. Menu: what does the Concede confirmation show, and what does Settings hold?
5. What does the "Going second" screen look like?
6. Sleep/Burn/Confusion images exist in assets-and-fonts; map supplied resources rather than requesting new art.
7. Is there an eye button while waiting for the opponent?
8. Initial watchdog value is 3 seconds per the shared table; verify timeout/recovery behavior in implementation.
9. Deck preview and rematch defaults for battle start and game over.
