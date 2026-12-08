# Client stack spike protocol

Dec 2, 2026 · @JOHN EGBERT

**Status, updated 2026-12-04: comparative spike not run.** The owner chose Avalonia with SkiaSharp custom rendering. The [active roadmap](../../docs/client/roadmap/cross-platform-client-roadmap.md) now centralizes A0–A5 success criteria and working acceptance targets; sections 3 to 5 supply the constrained scene/measurement procedure. The phone artwork cap remains provisional and any target change needs recorded owner disposition. Candidate comparison, automatic candidate rejection and ordering in sections 2/6 are historical; a failed client check is recorded and investigated, not automatic authorization to switch stacks.

**Current authority:** [first-playable scope](First%20playable%20scope.md) defines the prepared turn, including required public future Energy and the owner's retirement rule. [Shared interactions](interaction-table.md), [rendering/cache](rendering-and-cache-contract.md) and [assets/fonts](assets-and-fonts.md) supersede conflicting early recommendations. Windows and Android gate this slice; Linux is later. No competing-stack spike, old manual-parity gate or expanded-event implementation is added by retaining historical sections.

## 1. Purpose

Original purpose: compare candidate stacks using the same scene. The active use is acceptance of the chosen Avalonia stack, measuring drawing, input, packaging and memory. Portable engine/App boundaries remain; required preview and typed rendering projection extensions are integrated separately and validated as part of the prepared flow. The old candidate-specific effort comparison is historical.

- **Output:** a results table per candidate and one decision record, as the repo's decision register requires. Replacing WinForms is a stated non-goal of the Windows roadmap, so adopting a new stack needs that record.
- **Not an output:** spike code. Nothing from a spike merges into the client.
- **Status words:** *proposed* in the historical tables records the original recommendation. The current roadmap states the working success targets and pending evidence; documenting or measuring them does not create an approval or acceptance pass.

## 2. Candidates

Three stacks get a spike; the rest stay on paper unless those fail. Before day 1, check each stack's current Android, iOS, Windows and Linux support against its official documentation and record the date. My notes on those platforms may be stale, and Godot's C# export to Android and iOS was Experimental in 4.2.

| Candidate | Spike? | What it builds | Why |
| --- | --- | --- | --- |
| WinForms with GDI+ (today) | Baseline only | Nothing new. Run the same gates on the existing client | Gives the numbers the others are compared with. Windows only, so a second view would be needed for phones |
| SkiaSharp scene with a thin host | Yes | The scene drawn by our own code on SkiaSharp, with a host per platform | Closest to the hand-rolled approach and the card design. Hosts, input and text layout are ours to write |
| Avalonia | Yes | The same scene on Avalonia's canvas, with its windowing and input | Fewer hosts and non-board screens to write. Check its iOS and Android status first |
| Godot 4 with C# | Only if its Android C# export is still supported | The scene as Godot nodes | Worth it only if animation and foil shaders become a priority |
| Unity | Paper only | None | Heavy for a 2D card scene. Spike only if all of the above fail |
| Flutter or web | Paper only | None | The engine is C#, so a bridge (JSON over a channel) would be needed. Spike only if all C# options fail |

## 3. The spike scene

Every candidate builds the same scene from the same inputs, so differences come from the stack. The scene is the S1 wireframes, not a new design.

**Inputs (shared, built once)**

- App-projected, viewer-authorized Presentation fixtures, plus prepared .pocketmatch recordings regenerated through real actions under preview-enabled pocket-v4 using the merged preview implementation at 8dc56f5. Do not give engine GameView/JSON directly to Scene. Stress gallery: 8 points, 6 Bench slots, 15-card hand and 4 Tools, using synthetic presentation data rather than an unsupported engine ruleset.
- A pinned manifest of existing real images (616x384), plus missing/denied-art cases. The old 60-image sample is historical; record the exact asset revision/count for each run.
- Cards composed at runtime: Board tier (745 x 635 frame without attack rows), Mini tier for the hand, and one Full tier (745 x 1040) for inspection.
- Strings in English and Spanish, each also at 1.5x text scale. CJK is deferred by owner decision 2026-12-04.

**What each spike must do**

1. Board A: portrait stage, centred, with docking panels on a wide window and drawers on a narrow one, at 360 x 640 and 360 x 780.
2. Tap or click an Active to open card rows (board C1).
3. Drag a hand card onto a glowing slot, and release off a target so it parks (C2, C3). Glow comes from the fixture's offers, not from client rules.
4. Use the shared 300 ms touch hold/desktop hover and two-hold hand rule to inspect Full (B).
5. A pick tray with numbered slots (G2) and the eye button that hides overlays.
6. A Bench of 5 with Tool tabs and Energy on the card edge (F), and a hand of 10.
7. One scripted 10-second drag path, for frame timing.

**Rules**

- Release builds only, same fixtures, same art, airplane mode.
- No animation beyond the scripted drag and no custom shaders.
- Count only the code for scene, input and host. Controller and presentation code is shared.
- A candidate stops at the first failed hard gate on its first device, with the result recorded.

## 4. Gates

For current Avalonia acceptance, a failed check stays open for investigation and correction or a recorded owner scope/target revision. Recorded-only measures do not pass or fail. The table retains original source/proposal annotations; use the active roadmap's A5 matrix for current endpoints and success criteria. Automatic candidate rejection belonged to the historical comparison.

| Measure | Type | Threshold | Source |
| --- | --- | --- | --- |
| Frame time during the scripted drag, Moto G Power and the 2 GB emulator | Hard | Median 33 ms or less (30 fps); 95th percentile 50 ms or less | Vision doc; 95th percentile proposed |
| Same drag on the Windows 10 VM (4 GB) | Hard | Same as above | Proposed |
| Cold start to the first usable authorized board (text, targets and required preview ready; art may use documented fallback) | Hard | 4 s or less on phones, 3 s or less on Windows | Engineering endpoint clarification; original numbers proposed |
| Accounted artwork pixels/reservations with a target-size 40-Board-plus-one-Full synthetic gallery | Hard | 16 MiB or less on phones, 64 MiB or less on Windows; record physical buckets and fallback/eviction per cache contract, not 40 native-size source textures | Vision doc, D6 and rendering/cache contract |
| App survives on the 2 GB emulator after 5 minutes of the scripted session | Hard | No kill, no memory-pressure restart | Proposed |
| Text: English and Spanish, at 1x and 1.5x | Hard | No clipped labels, no missing glyphs; you judge from screenshots | Proposed |
| Clean CI build of each target from a fresh checkout | Hard | Yes or no | Vision doc |
| Process memory, idle and in a match | Recorded | Compare with the WinForms baseline of 52.8 to 57.7 MiB private | Repo performance baselines |
| Package size | Recorded | None | Vision doc |
| Effort in working days to get drag, press-and-hold and a drawer working | Recorded | Each spike is time-boxed at 5 days | Vision doc; box proposed |
| iOS: can it build and sign | Recorded | Paper unless a Mac is available | Decided 2026-12-02: no Mac, so iOS stays on paper |

## 5. Devices and how to measure

**Devices.** Moto G Power (2022), owner-confirmed Android 12; the draft lists Helio G37, 4 GB and 720x1600. Record actual OS build, ABI, density and font scale. Also run an emulator capped at 2 GB, recognizing it does not certify a physical floor phone's GPU/thermal performance. Windows uses the Windows 10 VM capped at 4 GB/2 vCPUs. Linux client validation is later work.

**Method.** The same on every device and stack.

- **Frame time:** log every frame during the scripted 10-second drag, five runs. Drop the first run as warm-up. Report the median and 95th percentile of the other four.
- **Cold start:** force-stop the app, then record process start to the first usable authorized board as defined in section 4, five runs, median; record cache state and storage/art conditions.
- **Memory:** on Android, `dumpsys meminfo` after 60 seconds idle and after the 5-minute session. On Windows, private bytes. Artwork pixels come from the same accounting the repo's image ledger uses (decision D6).
- **Text:** screenshots at 1x and 1.5x for English/Spanish, including long descriptions and accented names.
- **Effort:** a log of working days per item in section 3, including days lost to tooling.
- **Record with each run:** build hash, device, OS version, fixture name and whether the device was charging.

Use one results table per candidate with a row per gate in section 4, so the three can sit side by side.

## 6. Order, outputs and the decision

1. **Verify platform support** (half a day). Check each candidate against its official documentation and record the dates.
2. **Shared inputs** (1 to 2 days). Build the fixtures, the art set, the results template and the scripted drag path once.
3. **Baseline.** Run the section 4 gates on the existing WinForms client.
4. **SkiaSharp spike** (5 working days).
5. **Avalonia spike** (5 working days).
6. **Godot spike** (3 working days), only if its Android C# export is still supported.
7. **Fill the results tables** and write the decision record: context, options, results, decision, consequences.

**Choosing.** Drop any candidate that fails a hard gate. If more than one passes, rank by the recorded measures: effort in days first, then package size. You make the call. If none passes, the fallback is to keep WinForms and add a separate mobile view.

**Historical after-decision proposal, superseded:** the owner chose retirement after first-playable slice acceptance, not full legacy manual parity. Preserve the earlier proposal as history only.

**Current responsibilities.** Codex owns implementation, harnesses and evidence review and can run connected-device checks through available authorized tooling. User owns physical setup, device authorization and product/release decisions. Android ADB bootstrap checks were executed on 2026-12-04; VM/emulator acceptance remains pending. The original comparative-spike staffing/time-box questions below are history, not new prerequisites to implementation.

**Historical questions before the proposed comparative spike**

1. Approve or change the proposed thresholds in section 4.
2. Is a Mac available for an iOS build? No (2026-12-02). iOS is judged on paper only.
3. Who builds each spike, and is a 5-day time box realistic? To be determined.

## Owner acceptance update — 2026-12-04

Normal fixture runs show registered visible art; pressure runs verify allowed fallbacks separately. First playable may restart the prepared fixture after Android process termination. Screen lock/background/resume must still avoid stale input and synchronize the surviving session. The owner authorizes font bundling; CJK is removed from this milestone. All numerical performance targets remain unmeasured until the reference runs.
