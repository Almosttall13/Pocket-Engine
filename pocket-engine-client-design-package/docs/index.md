# Client battlefield design: index and status

Updated 2026-12-05 after A4 input/resource/lifecycle verification. Working documents for the Pocket-Engine client (mobile first, data driven, cross-platform). A0–A4 engineering exits are recorded; A5 reference and owner acceptance remain pending.

## Documents

- [Active roadmap and A0–A5 success criteria](../../docs/client/roadmap/cross-platform-client-roadmap.md): phase exits, current evidence, reference targets and retirement decision.
- [First playable scope](First%20playable%20scope.md): required prepared-turn flow on Windows and Android, including future Energy.
- [Shared interaction table](interaction-table.md): single authority for timing, input arbitration, draft/commit/cancel, gating and lifecycle behavior.
- [Rendering boundary and cache contract](rendering-and-cache-contract.md): typed projection, pixel sizing, text overlays, reservations, leases and graceful pressure behavior.
- [Assets and fonts](assets-and-fonts.md): inventoried frame/icon inputs, font roles/resources and Android 12 reference device.
- [Card composition](Card%20composition%20spec.md): tier contents and fit rules.
- [Battlefield scene](Battlefield%20scene%20spec%20positioning%20and%20interaction%20%28Phase%204%29.md): spatial relationships and later state inventory.
- [Client vision](Client%20vision%20Pocket-Engine%20client%20%28mobile-first%2C%20data-driven%29.md): product direction and dated rationale.
- [Acceptance protocol](Client%20stack%20spike%20protocol.md): active first-playable measurement procedure plus explicitly historical candidate comparison.
- [Stack decision](decision-record-client-stack.md): D19 and the D20 accessibility-scope consequence.
- [Feedback handoff draft](battlefield-feedback.md): proposed expanded-event information for Engine/App review; not an approved engine API.
- [Wireframes](../wireframes/png): 28 PNG boards and [source export](../wireframes/source/canvas.json). Original board: https://claude.ai/artifact/6uEe6QaZtf7hf52oeFEHca.
- [Corrected Phase 4 draft](phase4-acceptance.corrected.md): legacy protocol/history; not a wholesale replacement for current Avalonia acceptance.

## Precedence

Owner decisions and first-playable scope govern scope; the active roadmap assigns phase exits and measurement targets. Shared interaction, rendering/cache and assets/fonts documents govern their respective implementation behavior over earlier prose and static wireframe annotations. Card composition governs tiers; the scene spec governs spatial relationships; client vision supplies rationale. The spike protocol supplies the active measurement procedure, constrained by the first-playable scope and roadmap. Dated WinForms acceptance/history does not impose deferred features on this slice. Existing engine authority, viewer privacy, token validation and resource ownership remain in force.

## Decided

- Stack (2026-12-03): Avalonia with SkiaSharp custom rendering for the board and card visuals. No spike was run. iOS is deferred (no Mac); accessibility is out of scope for now.
- Portrait stage, width driven, capped at 3:4, with panels that dock or become drawers. The opponent half is the player half rotated 180 degrees. Tool tabs stay on the screen's left for both players.
- Deck and discard are rotational: player on the right (deck above discard), opponent on the left (discard above deck). The Stadium zone is rotational too.
- Layout comes from the ruleset (points target, Bench slots, hand size); nothing is fixed at 3, 20 or 10.
- Input is blocked, not buffered, until the displayed state reaches the engine's truth, with a watchdog. Menu and inspection stay available.
- Concede has the recorded queued policy but implementation is separately in flight and outside this slice; integrate its final Engine contract later.
- Board-tier card: name and HP in the frame, attached Energy straddling the bottom edge, Tools in a tab outside the left edge.
- Buff and debuff markers sit under HP on an Active and inside the corner on a Bench Pokémon. Bench Pokémon cannot have status conditions. A larger marker above the menu is a player-wide effect.
- First playable: one prepared turn on Windows/Android, public future-Energy preview required, no animations, one glow colour, no Auto toggle, no timers beyond placeholders.
- Renderer consumes App-projected Presentation data, not engine CardView/JSON. Static rasters and logical-size text are cached separately under one reserved artwork ledger.
- Reference phone: Moto G Power (2022), Android 12. Solid-color frames initially; supplied icons; Gill Sans Nova Heavy/Book for Latin text and Futura Heavy for numeric runs.
- After the Active is placed in setup, both players may add Bench Pokémon before turn 1, with no separate prompt.

## Engine integration status

- Concede: separately in flight; do not duplicate.
- Future Energy: merged in origin/main 8dc56f5 / PR #40 (implementation 66574dc). Use pocket-v4 and EnergyZonePresentation.Preview; do not reapply energy-preview.patch. Real-action v4 fixtures and both displayed previews are verified through the prepared turn.
- Expanded events: proposed inventory in battlefield-feedback.md, requiring Engine review before assignment. Not a blocker for nonanimated snapshot presentation.

## Open questions

Settled: exact font roles/bundling permission, Android process-loss fixture restart, normal-art versus pressure-fallback acceptance and CJK deferral. A0–A4 pass their engineering exits. Shared input edge cases, bounded resource/fault/pressure checks and functional lifecycle pass. Native Windows/Android complete the turn; the phone preserves a selected choice across recreation and cancels an Energy draft on screen lock. Ordinary/verification APK identities are separate. Native Android gallery, denied-art gameplay and five-minute pinned-raster survival/renewal now pass on both references. Startup, final ordinary-candidate reference measurements, Windows VM, exact-revision hosted CI and owner acceptance remain open. Concede/expanded events remain separate Engine workstreams; check their final revision before later integration.

## Implementation and evidence still pending

Cold startup remains above target. The catalog/layout five-launch comparison records 10,722 ms on the phone and 12,474 ms on the emulator, versus unchanged `b960a78` APKs at 11,450/13,022 ms. Both fail 4 seconds and remain above 5 seconds. Full parsing/validation, exact save bytes, compatibility/replay verification, both previews and explicit Start remain required. `StartupCatalogLayout` retains that source/APK scope; established-baseline drag and normal-art memory observations do not transfer to later builds.

`NativeResourceWorkloads` now records final runtime source `1b6a4740d53293287e3d5d3ac0c6c10d62afed68e56468fe53c756739370490f`: all four locale/text-scale gallery cases pass on both Android references, along with separate 1 KiB denied-art Energy/End Turn gameplay. Pinned artwork pressure lasts 303.3 seconds/54 cycles on the phone and 305.0 seconds/57 cycles on the 2 GiB emulator. Peaks remain below 16 MiB; the same denied Full renews after internal pin release, and all mode teardowns reach zero. Ordinary APKs omit the probe and pass separate Energy/Home/resume checks. Gated regressions establish repairs for abandoned decode coalescing, renewal self-cancellation and decoded-entry eviction before lease delivery. Failed attempts remain recorded. This is artwork-budget pressure, not OS-wide LMK simulation or ordinary five-run timing/frame acceptance. Windows reference observations, final ordinary-candidate performance, exact-commit hosted CI and owner acceptance remain separate gates. See the roadmap and [A5 evidence](../../clients/a5-evidence.json); A5 remains Started and WinForms remains available.

## Approved 2026-12-04 decisions

Pokémon/attack/ability names use normal-width Gill Sans Nova Heavy; descriptions/rules/explanations use Book; HP/damage use Futura Heavy. Font bundling is owner-confirmed. CJK is outside first playable. Android process-loss may explicitly restart the fixture. Normal art acceptance requires visible registered art; deliberate pressure permits frame/text fallback. Clean-main integration, immediate Android bootstrap, v4 fixtures, early readability and ownership checks, and governing-doc reconciliation are authorized engineering work.

## Engineering checkpoint — 2026-12-05

Both Release builds, exact-font/gallery checks and v4 fixtures pass locally; 61 focused portable checks pass. Headless tests cover gameplay, interaction edges, artwork scheduling/ownership/faults/pressure and bounded text-cache reuse. Windows and Android gameplay and functional phone lifecycle pass. Follow [the development guide](../../clients/README.md), [historical A4 scene evidence](../../clients/scene-evidence.json) and [A5 measurements](../../clients/a5-evidence.json). A0–A4 are Done; A5 is Started. WinForms is not retired.
