# D19: Client stack (Avalonia with SkiaSharp custom rendering)

Register ID: D19 (proposed by reading the register on 2026-12-03; D2 to D18 are used and nothing at D19 or above exists in `docs/client`). Owner: User (product and release); Codex (engineering). Status: Accepted 2026-12-03 by the User; not yet entered in `docs/client/architecture/decision-register.md`. Due: first playable. Evidence: none yet; see the acceptance checks below. Replacing WinForms is a stated non-goal of `docs/client/roadmap/windows-client-roadmap.md`, so this record is required before work starts.

## Context

The Windows client draws with WinForms and GDI+, which run only on Windows. The product is mobile first, initially proving Windows and Android; Linux is a later client target and iOS is deferred. Portable controller/presentation layers are reused (D7, D14), with targeted metadata/adapter extensions. App projects card information into Presentation; Scene does not consume engine CardView or JSON directly. Controlled fonts and layout rules target consistent appearance with explicit raster tolerance, not exact platform pixel identity.

## Options considered

Keep WinForms and add a separate mobile view; an own scene on SkiaSharp with a thin host per platform; Avalonia; Godot 4 with C#; Unity; Flutter or web. The trade-offs are in the client vision doc, section 14.

## Decision

Avalonia with SkiaSharp custom rendering for the board and the card visuals, decided by the owner on 2026-12-03. Avalonia supplies the window, panels, menus, dialogs, text input and platform hosts. The board and cards are drawn on a SkiaSharp canvas.

No spike was run. The owner is confident the stack meets the use case. The stack spike protocol is kept as the plan for the acceptance checks on the first playable.

## Consequences

- Replace the view and platform hosts while preserving engine authority and portable layering. Extend App/Presentation with typed rendering metadata. Required future-Energy support comes from the separately supplied energy-preview.patch, not a new Scene rules implementation.
- WinForms stays in place and the two run side by side. Retirement rule (User, 2026-12-03): when the Avalonia first playable passes its acceptance checks, WinForms is retired.
- iOS is deferred: no Mac is available to build or sign. This first slice gates Windows and Android; Linux remains later.
- Accessibility is out of scope for now. A custom-drawn board has no free UI Automation or TalkBack tree. On 2026-12-03 the User also dropped accessibility from Phase 5. Companion decision D20 (proposed ID): remove the accessibility obligations from Phase 5. The roadmap and manual checks (INT-13, INT-14, INT-16, PRS-13 in `docs/client/roadmap/windows-client-roadmap.md` and `manual-checks.md`) still list them and need editing by the team; this record does not edit them.
- The decision is unmeasured. Check the first playable on Moto G Power (2022), Android 12, a Windows 10 VM capped at 4 GB and a 2 GB emulator. A RAM-capped emulator does not establish floor-phone GPU performance. If a check fails, review the evidence rather than silently changing a target.
- Shared gestures, cache mechanics and typography are specified in [the interaction table](interaction-table.md), [rendering/cache contract](rendering-and-cache-contract.md) and [asset inventory](assets-and-fonts.md). Solid-color frames initially; use supplied icons, Gill Sans Nova Heavy/Book and Futura Heavy, subject to actual font-resource availability.

## Acceptance checks (waiting for team acceptance or objection)

The thresholds from the spike protocol now apply to the first playable (`first-playable-scope`): 33 ms median and 50 ms 95th percentile frame time while dragging; cold start 4 s on phones and 3 s on Windows; 16 MiB phone and 64 MiB Windows artwork limits; 5 minutes on a 2 GB emulator; text checks; clean CI builds. The User finds them good and is waiting for the team to accept or object.

## To verify before relying on it

- The current Android and iOS support and the renderer in the Avalonia version chosen. The 2026-11-29 comparison noted that version 12 rebuilt its renderer.
- Footprint on a 2 GB phone, which is unmeasured.
- How the existing accounted-artwork limit (D6, 64 MiB on Windows, 16 MiB proposed for phones) is enforced in the new view.

**2026-12-04 status:** Energy Preview is merged at 8dc56f5 / PR #40; use pocket-v4 and the Presentation Preview field. Concede and expanded events are separately owned work, not verified here. Names use Gill Sans Nova Heavy, prose Book and HP/damage Futura Heavy; supplied font archives are owner-authorized for bundling. CJK is deferred. Process-loss fixture restart and the normal-art versus pressure-fallback rule are approved. First-playable scope and the asset inventory take precedence over historical statements above.
