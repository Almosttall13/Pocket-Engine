# Manual Checks (template)

**Status:** Broad checks remain templates; MC-11/MC-12 contain scoped Phase 0 evidence reviewed 2026-11-19. The coverage check reads this table and credits a row only when owner, environment, steps, expected result and evidence location are all filled in. Rows with `TBD`, `TODO`, `Unassigned`, `Pending` or empty fields do not count.

Each check needs an owner, an environment, steps, an expected result and an evidence location. Until those are filled in, a row does not count as coverage.

| Check | Requirement IDs | Owner | Environment | Steps | Expected result | Evidence location |
|---|---|---|---|---|---|---|
| MC-1 Full match: setup, attach Energy, play a Trainer, evolve, retreat, attack, every supported decision shape, end turn, result | INT-1, INT-16 | TBD | TBD | Roadmap §7 | Match completes with no developer panels | TBD |
| MC-2 First-time-player tasks: find and inspect a card, attach Energy, attack, resolve a choice, end the turn | INT-10, INT-12 | TBD | TBD | Roadmap Phase 4 | Completion, time, errors and help given recorded | TBD |
| MC-3 Keyboard-only full match; shortcut map; Escape layering; focus restoration | INT-13, INT-14, INT-16 | TBD | TBD | Roadmap §7 | Every action and decision reachable; Escape never submits | TBD |
| MC-4 Screen-reader full match and announcement prioritization | PRS-13, INT-17 | TBD | TBD | Roadmap §7 | Key events announced; opponent turns summarized | TBD |
| MC-5 High contrast, reduced motion, no colour-only cues | INT-16, LIF-7 | TBD | TBD | Roadmap §7 | States distinguishable; reduce-motion follows the system setting | TBD |
| MC-6 DPI 100/125/150/200%, monitor change, minimum size, crowded hand | IMG-9 | TBD | TBD | Roadmap §7 | Layout holds; artwork sharp at each scale | TBD |
| MC-7 Hot-seat hand-off and hidden-information check across screen, history, accessibility tree, tooltips, clipboard and diagnostics | PRS-15, PRS-16 | TBD | TBD | Roadmap §7 | No hidden identity on any surface before or after hand-off | TBD |
| MC-8 Replay seek and match replacement during pending artwork and async work | SES-20, IMG-14 | TBD | TBD | Roadmap §7 | No stale image or state appears | TBD |
| MC-9 Save, resume and replay against fixtures; clear message for unsupported files | MFL-12 | TBD | TBD | Roadmap §7 | Each failure names its cause | TBD |
| MC-10 Shutdown during an MCTS decision | SES-13, LIF-9 | TBD | TBD | Roadmap §7 | Window and process close within the measured bound | TBD |
| MC-11 System animation preference propagation | LIF-7 | User (operation); Codex (review) | Windows 11 i7-1265U/build 26200 and low-memory Windows 10 A8-6410/build 19045 | User reports performing package manual test on both machines and observing in-app settings change with system preference | In-app preference follows system; automated All checks supplement override/reset and cue suppression | [User report and scope](performance-baselines.md#reduced-motion-manual-evidence-lif-7), reviewed 2026-11-19; no perceived visual difference reported |
| MC-12 Reference profiling and evidence review | LIF-14 | User (operation); Codex (review) | Same two machines as MC-11; issued package with bundled .NET 8.0.30 | Run All/Profile; review hardware, stage series, completion, observer failures and owned-image endpoints | Stage timings and simultaneous ownership accounting recorded with configuration; failed attempts retained | [Returned results and run IDs](performance-baselines.md#returned-reference-results--reviewed-2026-11-19), ten completed profiles and four failed attempts reviewed 2026-11-19 |

MC-11/MC-12 are scoped completed evidence. Broad MC-5 and other templates remain incomplete. Rows are added as manual-only requirements are identified. Where a check can be automated, prefer an automated test and remove the row.
