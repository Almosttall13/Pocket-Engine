# Playable Client: Reusable Battlefield Milestone

> **Historical.** This roadmap describes the WinForms client, retired on 2026-12-09. Its source and commands remain in git history; the current client is under `clients/` ([client README](../clients/README.md)).

The [Battlefield UX follow-up roadmap](playable-client-battlefield-ux-roadmap.md) covers the next Windows desktop iteration.

## Goal

Make a complete match easier to read and play by building the battlefield from reusable presentation components. Improve contextual gameplay, decision UX, and match presentation while keeping the rules engine authoritative, the local host responsible for session boundaries, and the presentation independent of networking.

This milestone builds on the complete local match, choice, save/resume, replay, and hot-seat flows in [the Playable Client roadmap](playable-client-roadmap.md) and [the stabilization roadmap](playable-client-stabilization-roadmap.md). It does not expand engine rules or add online play.

## Objectives

1. **Contextual gameplay:** make available interactions natural to discover and operate from the battlefield and hand.
2. **Decision UX:** make required choices, constraints, progress, and consequences clear while preserving the engine's decision contract.
3. **Match presentation:** provide clear turn transitions and match completion, plus useful card inspection and lightweight feedback for important events.

## Architectural decisions

### 1. UI framework and portability

Keep WinForms as the Windows desktop shell for this milestone. It is a good fit for the existing dependency-free desktop client and keeps delivery focused. Android is the next platform target, followed by iOS. WinForms itself is Windows-only, so it cannot be the mobile UI; it need not become an obstacle to reusing the game-facing presentation logic.

Keep the reusable boundary below the controls:

- Move presentation decisions into ordinary .NET types that consume seat-scoped `GameView`, projected events, and decision data and produce presentation models/commands.
- Keep WinForms controls, input capture, and device-specific drawing in `PocketEngine.Client`.
- Keep the session contract in `PocketEngine.App` (or a small shared application contract if another client needs it). The view layer calls a session interface; it does not reference `RulesEngine`, full-table state, agents, or transport implementations.
- Avoid putting WinForms types into shared presentation or session contracts. A future mobile or other client can implement its own view and controls over those contracts.

Do not introduce a second UI framework or a mobile project in this milestone. Keep shared presentation models, session contracts, and game-facing logic platform-agnostic so Android can be the first mobile port and iOS can follow. Native UI layout, input, accessibility, and rendering still need platform-specific implementations; portability does not mean sharing every control.

### 2. Rendering

Build the battlefield as composed controls with clear responsibilities: player area, active and bench slots, hand, card inspector, decision area, event/status banner, and match result. Reusable controls should receive immutable presentation data and raise intent (select, inspect, submit, dismiss); they should not read the engine or infer legality.

Start with standard WinForms controls for lists, text, focus, keyboard navigation, and accessibility. Use a custom-painted surface only for the board region if measurements show that many child controls or frequent updates are a bottleneck. Keep drawing deterministic from the latest presentation model, invalidate only affected regions, and avoid a per-frame redraw loop for a mostly static card game.

The authoritative board is always reconstructed from the latest viewer-specific `GameView`. Events may trigger short cues, but the cue layer must reconcile to the next snapshot and must never become a second board state.

### 3. Card artwork and low-end performance

All card definitions and the full card-art library should be available locally so players can build decks from any produced card and play offline. At 3,879 cards averaging about 70 kB after reducing the color space to an adaptive 32-color palette, the full-resolution art library is approximately **271.5 MB** (about **259 MiB**) before metadata, file-system overhead, or other art assets. Treat this as an estimate; validate the average against the actual source images and encoding pipeline.

- Keep the complete compressed source art library on disk; do not eagerly decode it or retain a bitmap for every card. Download or install the art library separately from the executable if needed, while preserving an offline-complete library after acquisition.
- Decode artwork only when a card is shown or inspected. Generate appropriately sized thumbnails locally when the source does not provide them; use the full-resolution source for detailed inspection. Decode and scale off the UI thread, then marshal the completed bitmap to the UI thread for display.
- Keep canonical source images in a stable on-disk library keyed by card/art identity. Any derived thumbnails or variants may use a bounded least-recently-used disk cache. Do not persist decoded bitmaps as the cache format.
- Keep a small in-memory LRU of decoded images and dispose evicted GDI+ resources. Never retain a bitmap for every card definition.
- Limit concurrent decoding and image processing. Cancel work for cards that leave the visible set where practical, and avoid repeated decode work during ordinary refreshes.
- Use compact source encodings and image sizes selected for actual display dimensions. Preserve attribution with the corresponding card-art metadata or a bundled credits manifest.

Before making a renderer more complex, profile startup, scrolling, card switching, memory use, and GDI handle use with artwork disabled and with the cache warm/cold. Set explicit budgets for decoded memory, disk cache, and concurrent work; tune them on an older Windows device or a constrained VM.

The client contract should accept an art-provider implementation so local files or a future service can supply the same image variants without changing gameplay controls. The supplied full-resolution art includes attribution; retain that attribution through packaging, cache generation, and any future art-provider implementation.

### 3a. Custom visual assets

Start with one battlefield background and a few small, representative context sprites for effects such as damage, Energy, and status. Add more backgrounds or effect illustrations only when the battlefield layout and event cues establish a demonstrated need. Keep these assets independent from card art, and reuse them across controls where appropriate.

### 3b. Staged card-art rollout

The full image library may not be ready at milestone kickoff. Start implementation with artwork for every card in the current shipped test decks, plus a text/card-frame fallback for any card whose image is not yet available. This is enough to build the artwork loading and presentation path while supporting the decks used in early play-throughs.

If the current test decks do not cover enough variety to exercise browsing, image sizing, and cache eviction, add a representative sample of roughly 50–100 distinct cards across card types and art dimensions. Treat that as a useful test set, not a release requirement. Expand the local art library incrementally toward full coverage; the eventual product goal remains that all card art is available offline.

For this milestone, verify offline artwork for the shipped decks and a usable fallback for other cards. The rest of the library can roll out in stages.

### 4. Lightweight cosmetic animation

Treat animation as optional decoration over authoritative snapshots and events. Use a small set of short transitions (card movement cue, damage/point cue, turn banner, result reveal) rather than a general animation engine. Animate presentation values only; do not animate by mutating game state.

Use a UI timer only while an animation is active, cap simultaneous effects, and settle to the latest snapshot when an animation completes, is interrupted, or the window is inactive. Provide a way to disable/reduce motion and ensure input does not wait for cosmetic playback. No animation may delay a legal response or hide a decision.

### 5. Networking and host boundaries

Keep networking out of the presentation layer. Define operations in terms of session actions such as read viewer update, submit response for request ID, advance, and dispose. The existing local host implements this contract first. A future transport can implement the same contract and serialize versioned viewer-scoped snapshots/events and action DTOs.

The host remains the boundary that owns the engine, agents, event subscriptions, command ordering, and request identity. Every read is authorized for one seat and returns only that seat's `GameView` and projected events. Every submission includes the authenticated seat and current request identity; the host validates the seat/request and the engine decides admission. Never serialize a host-only full-table view to a client. Transport authentication, reconnect, timeouts, and wire compatibility belong to a future networking milestone, not to controls or view models.

## Delivery phases

### A. Presentation and session contracts

- Inventory which current WinForms code mixes display, state projection, input, and session progression.
- Define immutable, platform-neutral presentation models for battlefield, hand, card inspection, pending decision, turn state, event cues, and result. Keep these as data models rather than UI controls.
- Keep rendering controls and presentation view models independent of `RulesEngine`: they consume presentation models and emit user intent, and do not reference or call the engine. A boundary projection adapter may consume the current viewer's `GameView` and projected events and map them into those models.
- Use `CardPresentation` for card identity, name, artwork reference, and visible card details. Keep transient selection/focus state in the UI interaction layer rather than in the immutable card model.
- Use `PokemonSlotPresentation` for an Active or numbered Bench position and its visible Pokémon. Compose these into a reusable `PlayerBoardPresentation` for either seat, plus an `EnergyZonePresentation` and a viewer-scoped `HandPresentation`.
- Populate opponent board presentation from only the opponent information visible in the current viewer's `GameView`; omit hidden fields from the presentation model instead of including them behind visibility flags. Prefer one `PlayerBoardPresentation` shape for both seats unless implementation demonstrates a concrete need for a distinct opponent-only model.
- Define the smallest async session interface needed by a presentation controller; adapt the current local session without changing its privacy or legality guarantees.
- Document that presentation commands express player intent and that the engine/host can refuse stale or illegal requests.

**Exit:** presentation projection can be exercised from supplied viewer-scoped seat updates without constructing a form or engine. The projection accepts viewer-specific `GameView` and projected events only; it has no access to a host-only full-table view.

The live window previously used engine views to format board rows and choices, and its decision panel constructed player actions. Replay also read the view directly. `PocketEngine.App.Presentation` now projects seat updates into immutable battlefield, card, choice, and event models for both windows. `IMatchSession` covers the running match operations. Local startup, restore, and replay use the existing application adapters.

The decision controls emit an action index, opening placement draft, or choice response against the displayed request. The controller binds the intent to the current request and resolves action indexes against the host's original list. The host checks the seat and request ID, and the engine admits or refuses the response. Action indexes are scoped to the displayed request and must not be reused after handoff or match replacement.

### B. Reusable battlefield and contextual gameplay

- Compose reusable player/slot/card/hand controls around the presentation models.
- Add visual card selection and clear selection/focus indicators for hand cards, Pokémon, and board slots.
- Support drag-and-drop for interactions where it improves clarity (for example, playing a hand card onto a valid board target). Treat it as an alternate way to express the same intent as click/tap selection, and retain a usable non-drag path.
- Make selectable cards and slots reflect only engine-provided legal actions and active decision candidates.
- Give each action a contextual label and target cue where the engine's action data supports it; keep a full legal-action list available as a predictable fallback.
- Show attack options with their Energy costs, using engine-provided legal actions and card definitions; do not independently calculate whether an attack is legal.
- Add discoverable keyboard shortcuts and keyboard navigation for common board actions and selection. Shortcuts must invoke the same commands and admission path as pointer input.
- Keep focus, keyboard operation, and hot-seat clearing behavior consistent with the existing client.

**Exit:** the user can discover and submit ordinary turn actions from the battlefield using clear visual selection, pointer or keyboard input, and optional drag-and-drop, without the view constructing or approving actions on its own.

Select a card or slot to inspect it and see its available actions. The battlefield marks offered action sources, targets, and visible choice candidates. F2 focuses the hand, F3 your board, F4 card actions, and F5 the current decision or full action list. Enter on a selected card opens its actions or focuses its choice input. Enter in the card actions list submits its selected action.

Drag a hand card onto a board target when the current request offers that interaction. A Basic Pokémon can be dropped on the next open Bench slot, and an Evolution can be dropped on a Pokémon the request names as a target. If several offered actions match a drop, select the intended one in Card actions.

### C. Decision UX

- Improve labels and instructions for each supported choice kind using candidate/card labels, minimum/maximum counts, optionality, and allocation totals supplied by the decision.
- Improve allocation controls for distribute choices with per-candidate adjustment, visible bounds, and a running total/remaining amount.
- Make partial progress and incomplete answers visible before submission; preserve a correctable draft after an engine refusal.
- Keep choice IDs, candidate IDs, and option values unchanged when constructing the response.
- Clearly distinguish an active decision from an informational event and handle stale decisions by refreshing from the host.
- Add contextual confirmation prompts for consequential actions where they help prevent mistakes (for example, ending a turn or committing an irreversible selection). Keep prompts limited to those cases and keyboard accessible; confirmation must not replace engine admission.
- Support keyboard navigation and shortcuts for choice candidates, allocation adjustment, submit, and draft cancellation/clearing where the decision supports it.

**Exit:** all supported decision kinds remain generic and engine-admitted, with clear guidance, useful allocation controls, accessible confirmation where appropriate, keyboard operation, and recoverable refusal behavior.

Choices show their bounds, allocation progress, and the available targets. Within the decision panel, Ctrl+Enter submits an answer, Ctrl+Backspace resets the draft, and Ctrl+Up/Down moves an item in an ordering choice. End turn asks for confirmation before submitting the offered action.

### D. Match presentation

- Add turn/phase transition banners driven by state changes and projected events.
- Add a result presentation for win/draw and reason, with a clear path to history and replay.
- Improve card inspection and provide appropriate thumbnail/full-size presentation from the local art library.
- Add a small set of interruptible cosmetic cues for important events.
- Add a small set of custom battlefield backgrounds and effect illustrations.
- Show a non-blocking AI thinking indicator while an AI decision is in progress, and clear it when progress reaches a decision boundary, completion, or failure.
- Improve save/resume feedback with clear progress and success/failure messages, and make it apparent when the current match is at a saveable decision point.
- Improve replay presentation with visible playback position and state, plus clear step, play/pause, restart, and completion controls.

**Exit:** a complete match has clear transitions, readable results, inspectable cards, event cues that reconcile to authoritative snapshots, visible AI/save/resume progress, and understandable replay controls and position.

### E. Performance and boundary gate

- Exercise the battlefield with large hands/board updates and repeated card selection.
- Measure warm/cold artwork loading and resource bounds on constrained hardware.
- Verify offline/failure fallbacks, reduced motion, and input responsiveness during asset work and animation.
- Verify every session read remains seat-scoped and every submission flows through the host and engine.
- Measure the Windows client process's peak private bytes over representative complete-match and artwork-loading workflows; use the total process target below, including managed and native allocations.

Use these provisional budgets as starting targets, then validate them on the oldest supported Windows desktop hardware:

| Resource | Starter budget |
| --- | ---: |
| Full compressed card-art library | About 272 MB at current estimated full coverage; canonical library, not an evictable cache |
| Derived thumbnails and variants on disk | 100 MB LRU cache |
| Decoded card artwork in memory | 64 MiB LRU cache |
| Temporary image decoding and scaling | 32 MiB maximum in flight |
| Custom backgrounds and effect art in memory | 16 MiB |
| Cosmetic animation assets and transient surfaces | 16 MiB |
| Image and visual asset runtime memory | About 128 MiB maximum across decoded cache, temporary work, background/effect art, and animation assets |
| Whole client process memory | 250 MiB peak private-bytes target during representative match and image-loading workflows |

These are initial targets, not measured guarantees. The 250 MiB process target includes the runtime, game/session data, controls, artwork, and native allocations; the 128 MiB image/visual-asset budget is a sub-budget, not additional memory. Compressed image size does not predict decoded memory: for example, a 744 × 1039 image decoded to 32-bit pixels uses about 3 MiB. Decode only visible/inspected cards and measure actual dimensions, concurrent work, cache eviction, and peak process private bytes before freezing budgets. Revisit the measurement method and budget for Android and iOS in their platform milestones.

**Exit:** the complete local match remains responsive within documented memory/cache budgets, rendering controls and presentation view models do not depend on `RulesEngine`, and presentation components have no networking dependency.

#### Windows battlefield profile

Run the opt-in profile from the checkout with the supplied art library in `data/images`.

```powershell
dotnet run -c Release --project src/PocketEngine.Client.Tests -- --battlefield-profile
```

Append `Heuristic`, `Human`, or `Mcts` to profile a single full match and skip the standalone artwork workloads.

The profile drives the production WinForms controls and local session host inside a dedicated test process. It samples process private bytes every 10 ms and uses a 15 ms WinForms timer to track message-loop gaps. A worker also posts one outstanding callback to the UI thread and measures how long it waits for dispatch. The report labels the workflow activity at each maximum and reports rendering calls that take at least 50 ms. Windows supplies the GDI object counts and high-water mark. Cold artwork timings begin with an empty decoded cache and may benefit from the OS file cache. [Windows GDI resource counters](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getguiresources)

The workflow decodes all 52 supplied PNGs, exercises LRU eviction, refreshes a synthetic full Bench while cycling through a ten-card opening hand, opens and closes the full-size inspector repeatedly, and plays, saves, resumes, and replays a complete match in each mode using the shipped turn limit. The regular Windows suite checks missing and damaged artwork, obsolete previews, hot-seat handoff, and reduced motion during live input. Host tests cover seat-specific views, stale and wrong-seat responses, engine refusals, and replay equivalence.

The development baseline ran on Windows 10 build 19045 on a Core i5-6600K with the profile restricted to two logical CPUs.

| Artwork and interaction workload | Measurement |
| --- | ---: |
| First eight full-size loads, empty decoded cache | 5.4 ms p50 / 17.1 ms p95 |
| Same eight full-size loads, warm decoded cache | 0.1 ms p50 / 1.7 ms p95 |
| All 52 full-size loads | 5.9 ms p50 / 8.9 ms p95 |
| Decoded LRU after all 52 loads | 15.34 MiB / 17 entries |
| 100 board refresh and selection pairs | 8.4 ms p95 / 9.9 ms max |
| GDI objects across ten further inspector open/close cycles | 34 → 34 |

| Complete workflow | Peak sampled private bytes | Longest UI timer gap during live play and checkpoint restore |
| --- | ---: | ---: |
| Two humans | 45.1 MiB | 167 ms |
| Heuristic AI | 47.3 MiB | 410 ms |
| MCTS AI | 49.8 MiB | 173 ms |

The initial process-wide sampled peak was 49.8 MiB against the 250 MiB target. The decoded cache is limited to 16 MiB and uses one decode worker. Scaled images are cached in memory.

A focused Heuristic run before layout batching measured a 442 ms timer gap, a 94 ms maximum posted dispatch delay, and choice renders up to 100 ms. The timer gap and dispatch maxima occurred at different decisions. The client now batches match and decision layout changes and constructs selection rows before attaching them to the scrolling panel.

| Follow-up on the same two-CPU configuration | Peak sampled private bytes | Longest UI timer gap during play and checkpoint restore | Longest posted dispatch during play and checkpoint restore |
| --- | ---: | ---: | ---: |
| Two humans | 45.6 MiB | 177 ms | 93 ms |
| Heuristic AI | 48.7 MiB | 305 ms | 72 ms |
| MCTS AI | 51.6 MiB | 148 ms | 65 ms |

In the follow-up, the Heuristic timer gap occurred while advancing after a choice response. The longest posted delay occurred after playing a Trainer that opened a choice. Board refresh and card selection remained at 8.4 ms p95, with 13 ms maximum posted dispatch during that stress test. GDI counts held at 34 across ten further inspector cycles and peaked at 46 across the run.

This baseline covers the staged art library and the available development machine. The profile can be rerun on the oldest supported desktop once that configuration is identified.

## Acceptance criteria

1. A full match still completes in the existing local modes, including hot-seat privacy, save/resume, and replay.
2. Reusable battlefield and decision components consume presentation data and emit intent without owning game rules.
3. Legal actions and choice candidates come from the current engine request; stale or refused responses follow the existing recovery path.
4. Turn cues and results are driven by snapshots/events and cannot change game state.
5. At full rollout, the compressed card-art library is available offline on disk (estimated at about 271.5 MB for 3,879 images averaging 70 kB). Early development can use test-deck art plus fallback art; only needed images are decoded, and decoded memory and derived-variant caches stay within measured budgets.
6. Animation is cosmetic, interruptible, optional, and never blocks decision input.
7. Presentation and session contracts contain no WinForms controls or networking assumptions.
8. Rendering controls and presentation view models do not reference `RulesEngine`; a projection adapter maps viewer-scoped engine data into presentation models.
9. The local host remains responsible for seat authorization, request identity, command ordering, and viewer-specific redaction.
10. Players can visually identify every Pokémon in play by name and artwork when available.
11. Attached Energy, damage, and status conditions are visible for each Pokémon.
12. Card artwork and descriptions are available through inspection, with a usable fallback when artwork is unavailable.
13. Opponent hidden information is absent from the presentation model; it is not merely concealed by the UI.

## Kickoff decisions recorded

1. **Artwork availability:** full-resolution card images can be provided with attribution. The compressed full library should be available locally for offline deck building and play; decode images only as needed.
2. **Artwork size estimate:** 3,879 images averaging about 70 kB would occupy about 271.5 MB (259 MiB), excluding metadata and non-card art.
3. **Visual direction:** start with art for the current test decks, a fallback card frame, one battlefield background, and a few representative effect/context sprites. Add roughly 50–100 varied card images only if the test decks do not adequately exercise artwork and cache behavior; expand coverage incrementally.
4. **Platform order:** retain WinForms for the current desktop client, target Android next, then iOS, and keep shared presentation/session logic as platform-neutral as practical.
5. **Performance validation:** use the provisional budgets in Phase E as starting targets, then verify or adjust them on low-end hardware. The canonical compressed full-art library is not subject to the derived-cache eviction budget.
