# Pocket-Engine client: design package for team review (2026-12-03)

## Read these first

The five source documents are now exported locally; no Claude account is required for implementation review. Start with [the design index](docs/index.md), which defines precedence and current integration status.

1. [First playable scope](docs/First%20playable%20scope.md)
2. [Shared interaction table](docs/interaction-table.md)
3. [Rendering boundary and cache contract](docs/rendering-and-cache-contract.md)
4. [Assets, fonts and reference device](docs/assets-and-fonts.md)
5. [Card composition](docs/Card%20composition%20spec.md)
6. [Battlefield scene](docs/Battlefield%20scene%20spec%20positioning%20and%20interaction%20%28Phase%204%29.md)
7. [Client vision](docs/Client%20vision%20Pocket-Engine%20client%20%28mobile-first%2C%20data-driven%29.md)
8. [Acceptance protocol](docs/Client%20stack%20spike%20protocol.md)

Original interactive wireframe board: https://claude.ai/artifact/6uEe6QaZtf7hf52oeFEHca. The local PNGs are the inspectable reference; the exported HTML references an absent support.js and is not a certified runnable prototype.

## In this zip
- `docs/decision-record-client-stack.md`: D19 (proposed ID), Avalonia + SkiaSharp; WinForms retired when the first playable passes.
- `docs/phase4-acceptance.corrected.md`, `docs/index.md`: corrected Phase 4 acceptance and the design index.
- `wireframes/png/`: one image per board (28). `wireframes/source/`: the `.dc.html` sources and `canvas.json`.

## Team asks
- Performance thresholds remain provisional until their recorded disposition and reference measurements; this update does not claim a pass.
- First slice requires both public future-Energy previews, merged in main at 8dc56f5 / PR #40. Use pocket-v4; the root patch is historical and must not be reapplied.
- Moto G Power (2022) runs Android 12. Solid-color frames are approved; supplied icons will be mapped. Gill Sans Nova Heavy/Book and Futura Heavy are selected; exact files are supplied and owner-authorized for bundling; names use Heavy, descriptions/rules Book, and numeric values Futura Heavy.
- Shared gestures and cache mechanics are now specified. Concede remains separately in flight; [expanded events](docs/battlefield-feedback.md) are a draft for Engine review, not new implementation assigned by this packet.
- Setup UI/Begin Match is later work; it is not a new approval request or a first-slice prerequisite.

2026-12-04: CJK is deferred; process-loss fixture restart and separate normal-art/pressure-fallback acceptance are approved. See the updated design index.
