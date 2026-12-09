# Playable Client Battlefield UX Follow-up

> **Historical.** This roadmap describes the WinForms client, retired on 2026-12-09. Its source and commands remain in git history; the current client is under `clients/` ([client README](../clients/README.md)).

## Goal and scope

Make a complete match comfortable to play in the Windows client. A player should be able to read the board, discover and take actions, resolve decisions, and follow the match using the visual battlefield and normal gameplay controls. The [Reusable Battlefield milestone](playable-client-battlefield-roadmap.md) provides the session boundary, presentation models, artwork pipeline, and performance baseline.

The supplied mockup illustrates a larger battlefield and a visual hand. Use it as a starting point for layout exploration. Use viewer-scoped snapshots, decision requests, and card definitions for displayed content and state.

Excluded from this iteration are new engine mechanics, new card coverage, AI algorithm changes, online multiplayer, and mobile clients.

## 1. Visual hand and battlefield layout

- Replace the text hand with a horizontal strip of card tiles. Each tile shows artwork, a readable name rendered by the client, a selected state, and a cue when the current request offers an action from that card. Use the existing artwork provider, bounded decoding and cache, and a named fallback tile for unavailable art. Preserve identity by card instance so duplicate cards can be selected independently.
- Preview a card on hover or keyboard focus. Keep preview separate from committed selection. Preserve arrow navigation, existing area shortcuts where applicable, and a click and keyboard path for any supported drag action. Give each tile an accessible name and expose selection and available actions without relying on color.
- Replace the fixed three-column split with a board-led layout and a dedicated hand strip. Show contextual actions near the board and open the decision pane when a response is required. Keep inspection and full history reachable on demand, with a recent event summary in the default view. At minimum size, allow the hand and decision content to scroll and keep the board, turn owner, and decision controls usable.

**Exit** — A player can find a named card, inspect it, and discover and take its offered action with either pointer or keyboard. A crowded board and hand remain legible at the supported minimum window size.

## 2. Battlefield hierarchy and targeting

- Give Active Pokémon more visual weight than Bench Pokémon. Increase the prominence of HP, points, and the current turn owner and phase. Use consistent spacing and reserve strong outlines for interaction states. Show the viewer and turn owner separately when they differ.
- Give keyboard focus, committed selection, available action sources, and valid targets distinct cues that work without color. Highlight targets for the selected action or current decision, including an eligible empty slot. Recompute highlights when the request changes and clear transient state at handoff, match replacement, or replay seek. Keep the existing host admission path for every input method.
- Use typed Energy and condition icons with accessible text. Show up to five individual attached Energy icons and use counts by type above five. Show attack costs beside attack names and preserve distinctions such as Colorless costs. Derive action availability from the current request and display effective costs when the presentation data supplies them.

**Exit** — Players can tell which card is selected, where it can act, whose turn it is, and how much HP, damage, and Energy a Pokémon has. The same cues work during ordinary actions and pending choices.

## 3. AI turn responsiveness

Start profiling alongside the first layout work. Extend the existing Windows battlefield profile and reuse its seeded scenarios, UI timer, and posted-dispatch probe. The documented two-CPU run recorded a 305 ms timer gap and a 72 ms maximum posted dispatch delay in the Heuristic workflow. Those peaks occurred at different decisions, so record them separately.

- Reproduce the Trainer choice and the advance after submitting a choice. Compare Heuristic, MCTS, and hot-seat runs on the same machine. Run with cold and warm artwork caches and retain a before-and-after trace for the same scripted interactions.
- Time the host advance and the UI work separately. Capture view projection, layout and painting, choice construction, artwork completion, and any UI thread waits. Check that the thinking cue can paint promptly and that window input remains responsive during a long decision. Fix the largest confirmed UI or session orchestration bottleneck first.
- Report p95 and maximum posted dispatch delay, maximum timer gap, and the workflow step at each spike. Use the existing 250 MiB peak private-bytes target and track GDI handles across repeated matches and inspector use. Use the same reference setup for comparisons and record the machine and workload.

**Exit** — The remaining spikes have a measured cause or a documented reproduction with timing evidence. The team reviews before-and-after traces for the targeted scenario and checks for regressions in the other play modes.

### Development measurements

On the Windows 10 development machine restricted to two logical CPUs, the seeded Heuristic profile before the UX changes recorded a 215 ms timer gap after a choice submission, 104 ms maximum posted dispatch at match opening, and 43.3 MiB peak sampled private memory. The focused follow-up recorded a 137 ms timer gap while playing a Trainer, 56.4 ms p95 and 95 ms maximum posted dispatch, and 47.7 MiB peak sampled private memory. Trainer selection renders still took 52–58 ms in that run. The largest gaps occurred at different workflow steps, so these runs show the range observed on this machine.

The all-mode follow-up profile completed live play, checkpoint restore, and visual replay in all modes. Peak sampled private memory was 52.7 MiB, with 66 peak GDI objects. The board stress scenario measured 8.7 ms p95 for 100 refresh and selection pairs. The GDI count held at 36 across ten repeated full-art inspector cycles. Physical-display DPI and keyboard-only walkthroughs remain release checks.

## 4. Match history and replay

- Extend `MatchHistory` to provide compact rows from projected events. Start with Energy attachment, Pokémon played, attack, damage, knockout, and points scored. Pair icons with short readable labels and keep chronological order. Keep the recent summary close to the board and make the complete history easy to open by keyboard.
- Reuse the same battlefield, hand, inspector, and history rendering in replay. Replay supplies its own viewer-scoped snapshots and events and exposes playback commands. Keep position, step, play/pause, restart, and final outcome easy to find. Verify restart and step behavior, clearing of old cues, and agreement with the recorded outcome.

## 5. Release checks

Extend the existing Windows and projection suites and cover the following in the release walkthrough:

| Area | Check |
| --- | --- |
| Hidden information | Assert that unrevealed cards and identities are absent from live and replay presentation, event rows, inspector, and accessibility output. Exercise setup, hot-seat handoff, and a choice for the other seat. Verify that delayed artwork from the prior view cannot reappear after handoff. |
| Disposal and cancellation | Use controlled completions to exercise close, replacement, and handoff while artwork or session work is pending. Check that stale completions cannot update the new view, and that images and sessions are released. |
| Released artwork | Validate every shipped artwork manifest key against the release card database. Check that each referenced file exists and decodes and that the displayed credit matches the approved attribution source. Exercise the fallback for a database card with no released image. |
| DPI, accessibility, and minimum size | Exercise the supported minimum size at 100%, 125%, 150%, and 200% scaling on a display that can accommodate the window. Check large hands, full Benches, long names, and choice prompts. Verify keyboard-only play, visible focus, accessible names and states, and cues that remain distinguishable without color. |
| End-to-end play | Finish a match in each local mode, resolve a pending choice, save and resume, and replay the outcome. Include a keyboard-only walkthrough with the optional history and inspector panes closed during normal play. |

For the Windows DPI walkthrough, set the display scale in Windows Settings and relaunch the client for each run. Resize to the minimum size and use F2 and Left/Right to move through a crowded hand, F3 to focus the board, F4 for card actions, and F5 for the current decision. Use F6 and F7 to toggle card details and history. Check the same sequence with a high-contrast theme and confirm that the target label and dashed outline are still distinguishable from selection and keyboard focus.

## Milestone exit

A player can comfortably understand the board, discover available interactions, resolve decisions, and follow a complete match without relying on text-based debugging panels. Review the visual hand and targeting walkthrough, the replay and privacy checks, and the responsiveness evidence together at sign-off.
