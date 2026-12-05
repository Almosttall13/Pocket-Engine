# First playable scope

Dec 3, 2026 · @JOHN EGBERT. Decisions and phase exits reconciled 2026-12-04. This document defines milestone scope; the [active roadmap](../../docs/client/roadmap/cross-platform-client-roadmap.md) defines A0–A5 success criteria, status and measurement targets. [Shared interactions](interaction-table.md), [rendering/cache](rendering-and-cache-contract.md) and [assets/fonts](assets-and-fonts.md) define implementation behavior.

## Goal

Prove the new stack (Avalonia plus SkiaSharp custom rendering) with one playable turn, end to end, on Windows and Android, using the real engine. If it passes, WinForms is retired.

**The one flow.**

1. Launch into a deterministic, prepared match.
2. Show both boards, your hand, HP, current Energy, both players' public future-Energy previews and turn status.
3. Inspect a card and select a legal action.
4. Select a target and resolve a representative pending choice.
5. Apply the action through the real engine and update the board.
6. End the turn and watch the opponent respond.
7. Run that flow on Windows and on Android.

## In scope and out of scope

**In scope**

- Real artwork, composed cards (Board, Full and Mini tiers) and the portrait stage, initially with simple solid-color frames.
- Gill Sans Nova Heavy for Pokémon, attack and ability names; Book for attack/ability descriptions, rules and explanatory text. Futura Heavy for HP/damage and other numeric values. Use the exact bundled faces in the asset inventory.
- Current Energy and public future-Energy preview from the integrated Engine patch, shown for both players. This is a required slice feature.
- Targeting with the parked-card rule: a backdrop tap cancels an unsubmitted draft, as defined in the shared table. It cannot undo an engine-accepted action or cancel a required pending choice.
- One representative pending choice. Use a prepared list-pick fixture as the initial engineering default, avoiding an accidental knockout-sequence dependency.
- End Turn, and the opponent's turn shown as a waiting state.
- Timers as placeholders only.

**Out of scope**

- Animations beyond a simple state change, and the Auto toggle.
- Real timers, Card of the Game and rewards.
- iOS (no Mac), accessibility, CJK support/acceptance checks, and a second glow colour. First-playable text checks cover English and Spanish, including accents and punctuation.
- Concede, setup UI and Begin Match, retreat UI, evolution UI and the knock-out sequence. They are designed but come after this slice. Prepare fixtures that do not require these omitted routes; loading a fixture may internally replay setup/actions.
- Expanded animation events, full-game/save/replay UI parity, automatic durable recovery after Android process loss, and online artwork delivery. Background/resume behavior is still required by the shared interaction table.

## Done means

Complete the roadmap's A0–A5 exits, including the following working acceptance targets and the active spike protocol's measurement procedure. No new approval or runtime pass is inferred here. Record any owner-approved target revision explicitly; the Android artwork cap remains provisional for validation.

- Frame time while dragging: median 33 ms or better, 95th percentile 50 ms or better.
- Cold start: median of five launches, 4 s on Android references and 3 s on Windows, to the first usable authorized board with text, targets, public previews and input ready.
- Artwork: 16 MiB on phones (provisional), 64 MiB on Windows, as accounted artwork pixels.
- 5 minutes of play on a 2 GB emulator without being killed.
- Text checks pass at 360x640 dp and at 1.5x text scale.
- Clean CI builds for both targets.
- Platforms: Windows 10 VM capped at 4 GB, the Moto G Power (2022) running Android 12, and a 2 GB Android emulator. Linux is a later client target, not this slice's acceptance platform.
- Preview fixtures use merged `pocket-v4` / `turn.energyPreview` and the integrated `EnergyZonePresentation.Preview` contract. Replay/production restore and both public-preview checks pass locally; the composed UI must still display and update them correctly before feature acceptance.

**Then:** the WinForms client is retired under the owner's explicit rule. This is a deliberate reduction from the existing full-match client to the accepted prepared-turn workflow, not a full-feature-parity claim. Retain historical source/evidence for reference. Reuse controller and presentation layers, extending their typed rendering metadata and platform adapters where required; Scene does not consume engine types directly.

## Dependencies, risks and what is decided

**Dependencies**

- Avalonia 12.2.1 Android host/renderer bootstrap passes on the Android 12 reference phone. Verify the actual playable scene, lifecycle and 2 GB emulator footprint under A3–A5; bootstrap success alone does not close those checks.
- Prepared fixtures: card/Energy, attack and choice recordings were regenerated through real actions under `pocket-v4` and validated in A2. Preserve this generator/manifest workflow; do not relabel or hand-edit an old v3 recording and assume its rules/RNG/checkpoint remain valid.
- Energy Preview is merged on origin/main: merge 8dc56f5 (PR #40), implementation 66574dc. Use pocket-v4 and EnergyZonePresentation.Preview. The root patch is historical input; do not reapply it. The clean integration baseline is this merged revision.
- Concede is separately in flight and does not block this slice. Expanded events require definition/review in [the feedback handoff draft](battlefield-feedback.md); final snapshots and existing ordered viewer-filtered events suffice for the nonanimated slice.
- Font archives are supplied and owner-authorized for bundling. Package only the chosen Heavy, Book and Futura Heavy faces; map glyph resources explicitly. Existing frame/icon inputs are inventoried in assets-and-fonts.

**Risks**

- No comparative spike was run. The Android font/platform bootstrap now passes, but the playable-board performance targets remain unverified; a single untrimmed bootstrap cold launch took 5,630 ms, above the 4-second target.
- The phone art cap is provisional.
- Android input and lifecycle are the likeliest surprises.

**Already decided**

- Stack: Avalonia plus SkiaSharp, with iOS deferred and accessibility dropped from Phase 5.
- Layering: engine, App semantics, Scene, thin platform shell.
- Input is blocked, not buffered, until the displayed state catches up.

## Phase completion checkpoint — 2026-12-04

A0–A4 are Done as of 2026-12-05. Real-controller gameplay supports targeted actions, list choices, End Turn and the Heuristic response on Windows/Android. Input edge cases, bounded artwork/text caches, injected faults/pressure and teardown checks pass. The phone verifies selected-choice recreation, screen-lock draft cancellation and explicit Start after simulated process loss. Physical and headless observations remain separately identified in scene evidence. A5 reference performance, emulator pressure survival, hosted CI and owner acceptance remain pending. Old WinForms P0–P6 results retain historical scope.

## Approved acceptance clarification — 2026-12-04

Normal prepared-match checks must load the registered artwork of visible cards. Deliberate memory-pressure checks may use solid-frame/text fallbacks; a permanently text-only scene cannot pass normal artwork acceptance. Restarting the prepared fixture after Android process termination is explicitly accepted; background/resume still resynchronizes before input. CJK is deferred. These decisions do not establish runtime or performance passes.
