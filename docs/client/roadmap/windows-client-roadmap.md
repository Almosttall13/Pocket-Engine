# Pocket Engine — Windows Client Roadmap (Third Draft)

> **Historical.** This roadmap describes the WinForms client, retired on 2026-12-09. Its source and commands remain in git history; the current client is under `clients/` ([client README](../../../clients/README.md)).

**Migration disposition — 2026-12-04:** [The cross-platform roadmap](cross-platform-client-roadmap.md) now governs Avalonia work under D19/D20. This document's P0-P6 table and WinForms evidence retain legacy scope; replacing WinForms/new UI hosts and graphics dependencies are authorized for the migration. Screen-reader/announcement/full-keyboard accessibility work is deferred, while ordinary safe Back/focus/input/privacy remains required. Do not credit legacy GDI/UIA results to the new renderer or demand old full-game parity before the owner's prepared-turn retirement gate.

**Active phase exits:** use the cross-platform roadmap's A0–A5 success criteria. A0–A4 are Done as of 2026-12-05: native Windows/Android turns, shared input edge cases, bounded resource/fault/pressure checks and functional lifecycle pass. A5 is Done by owner sign-off on 2026-12-12; the Windows 10 reference VM measurements and the other deferred follow-ups are listed in the cross-platform roadmap's [A5 owner sign-off](cross-platform-client-roadmap.md#a5-owner-sign-off--2026-12-12). P0–P6 below retain historical status for the existing contract coverage check.


**Status:** Approved working roadmap, 2026-11-17, with subsequent D3/D4/ownership decisions and D6's provisional budget/degradation policy accepted 2026-11-18. Supersedes earlier playable-client roadmaps (see §3). Approval does not mark phases complete: reference-machine/manual evidence and later-phase implementation remain unfinished in the [decision register](../architecture/decision-register.md).
**Principle:** The engine owns rules and offers; the application orchestrates the match; presentation describes what a viewer may see; Windows renders and forwards intent.

## 1. Purpose and success

1. A comfortable, readable, playable game.
2. A **reliable manual validation environment for engine development** (an explicit goal; it earns its own priority, see D17).
3. A reference consumer of the application and presentation layers.
4. A foundation that does not rule out a second client, without building one.

Success: a full match is playable by keyboard and mouse; the client constructs no actions and holds no rules; hidden information never reaches a player-facing surface; close, replace and hand-off are deterministic and tested; the application and presentation layers run in a portable test with no WinForms.

## 2. Principles

- Improve boundaries before adding frameworks; keep the zero-package build and the hand-rolled runner unless a concrete need is reviewed.
- Move first, then extend: relocating code is cheaper and safer than extending code in the wrong place.
- Specify the system that exists plus its next step. Remote, archival and mobile concerns stay gated.
- Every requirement has a verification path ([verification.md](../architecture/verification.md)).
- Deterministic quantities gate; wall-clock timings report (contract 8 §8).

## 3. Starting point and documentation

[review-status.md](../architecture/review-status.md) records which first-draft findings are confirmed by reading the code, so Phase 0 does not re-derive them. Documentation hygiene tasks:

| Document | Treatment |
|---|---|
| `playable-client-stabilization-roadmap.md` | Says phases 1–5 implemented, hosted CI pending: confirm the hosted CI run, then mark complete |
| `playable-client-roadmap.md`, `…-battlefield-roadmap.md`, `…-battlefield-ux-roadmap.md` | Add status and disposition lines (done / carried to this roadmap / superseded); keep the measurement history |
| Root and `docs/README.md` | Link this index; fix ruleset text (they list v1/v2; the client runs v3) |
| Docs link check | Add to `DocsTests`: every relative link in the client docs resolves |
| Existing docs tests | Phase 0: migrate old document paths, recurse into the reorganized folders, and update README/index assertions. Review run: 3 passed, 8 failed out of 11 docs tests; retain the existing checks rather than weakening them |

## 4. Phases

### Phase status (read by the coverage check)

| Phase | Status |
|---|---|
| P0 | Done |
| P1a | Done |
| P1b | Done |
| P2a | Done |
| P2b | Done |
| P3 | Done |
| P4 | Not started |
| P5 | Not started |
| P6 | Not started |

Allowed values: Not started, Started, Done. A `[next Pn]` requirement becomes mandatory for coverage when its phase is Started (verification.md).

### Phase 0 — Quick fixes, spikes, measurement and decisions (short)

- **Quick fixes with no dependencies:**
  - R11 / LIF-7: reduce-motion default from the client-area animation setting (`SPI_GETCLIENTAREAANIMATION`), not the menu-animation flag.
  - R9: `OnClosing` without an uncaught async-void path.
  - R4: visible feedback when input is refused while busy.
  - LIF-4: unhandled-exception handlers.
  - Docs drift and existing docs-test repairs above.
- **Instrumentation (LIF-14, LIF-16):** stage-level timings, including a separate projection timer. **Define Tier B before recording anything** (machine class, OS, CPU, RAM, display scale), then record Tier A (the existing two-CPU Windows 10 setup) and Tier B with metadata.
- **Time-boxed spikes:**
  1. **D16 agent API.** Prototype `Prepare` / `DecideAsync` against `MctsAgent`. Deliver a working prototype or a documented blocker, and replace the E7 size estimate.
  2. **Interim close latency.** Measure close-during-MCTS today, then try detaching the in-flight decision (SES-13 interim policy). `TimeBudget` is not a hard end-to-end bound: sample preparation precedes timed search and checks occur between iterations. Measure preparation, individual iterations, window close time, process exit time, escaped exceptions, and CPU/memory release. Detached work retains its resources until completion and has an observed cleanup path.
  3. **D18 fault capture.** Validate the accepted journal-first direction: successful action prefix equals the engine recorder, with a separately identified failing submission and outcome. The engine appends to its recorder only after successful resolution/invariant checks, so exporting it alone cannot reproduce the failing action. Use E8 only if the spike establishes a journal blocker.
  4. **Verification bootstrap.** Use the existing `docs/client/architecture/` layout and its manual-check/exception templates; implement the coverage check, run it once and write the adoption baseline (verification.md rule 5).

**Bootstrap progress (2026-11-17):** docs-test repair and verification bootstrap complete. JSON example consumers migrated to `docs/cards/examples/`; documentation index and client file-link checks added; contract coverage check and one-time adoption baseline implemented. Release solution build: zero warnings/errors; portable suite: 2,172 passed, zero failures. P0 remains Started: quick fixes, instrumentation, hardware measurements and D16/D18 spikes are not completed by this task. Their four P0 coverage requirements have explicit temporary exceptions, which must be removed before P0 can be Done.

**Quick-fix progress (2026-11-17):** R4 busy feedback, R9 guarded asynchronous close, LIF-4 process error handling and the LIF-7 native preference/override integration are implemented. Focused Windows checks and existing lifecycle workflows pass; LIF-4's temporary exception is retired. LIF-7 still needs a real-machine Animation effects off/on acceptance check. Instrumentation, measurements and D16/D18 spikes remain open; P0 stays Started. The default Windows suite is blocked at missing supplied `C1:C1-008` WebP artwork; do not treat the focused run as a complete Windows-suite pass.

**Instrumentation progress (2026-11-17):** corrected 28 WebP manifest paths to existing files; the full Windows suite passed after correction. Initial opt-in stage instrumentation and a two-CPU Tier A baseline are recorded in [performance-baselines.md](../architecture/performance-baselines.md). LIF-16's exception is retired; recording parity and zero disabled-scope allocations are tested. LIF-14 remains open for caller-owned image accounting and further hardware measurements. The user's 4 GiB/1366×768 machine is the low-memory hardware goal; its Windows 8 OS is outside the current .NET 8 supported-OS matrix. Other-machine runs and close-during-MCTS, D16 and D18 investigations remain open. P0 remains Started; D6's total image budget is not yet selected.
**D16 progress (2026-11-17):** both supplied root patches integrated; a working MCTS `Prepare`/`DecideAsync` prototype and initial measurements are complete. The [spike report](../architecture/d16-cancellable-agent-spike.md) records ownership, cancellation, determinism, legacy-close observations and an updated E7 estimate. Production session integration remains P2b; D18, remaining image accounting/hardware and manual acceptance work keep P0 Started. The user will upgrade the 4 GiB machine to Windows 10; Windows 8 compatibility is no longer a planned task. Actual post-upgrade OS/build and measurements remain pending.

**D18 progress (2026-11-17):** the opt-in session-side journal and fault-reproduction spike are reported in [the D18 report](../architecture/d18-fault-capture-spike.md). It captures the actual driver submission across human/AI setup, actions and pending choices; successful prefixes match recordings, and failed submissions remain separate and exportable after an engine fault. No journal blocker was found, so E8 is not needed. Production journal/token/outcome and `.pocketdiag` integration remain P2a. P0 remains Started with its other outstanding work.

**Interim-close progress (2026-11-17):** an opt-in detach/cleanup prototype and isolated Windows process harness are documented in [the close-latency report](../architecture/close-latency-spike.md). It separates window close, process exit and observed resource cleanup, with controlled ownership/fault/late-publication tests. Detachment stays disabled in production; real cancellation and final bounded close remain P2b. P0 remains Started pending the remaining measurements, manual acceptance and decision closeout.

**Image-accounting progress (2026-11-17):** owned image handles now track caller release through tiles, previews and enlarged views. Cache/caller/in-flight pixel accounting, active/queued work, evictions and simultaneous peaks are recorded in [the accounting report](../architecture/image-memory-accounting.md). The aggregate ceiling proposed for D6 is 64 MiB, retaining the 16 MiB cache cap inside it; it is not yet accepted or enforced. LIF-14 remains open for other-machine measurements. P0 remains Started pending reference/DPI runs, manual acceptance and decision closeout.

- **Decision review.** The user confirmed Codex for engineering/verification and User for product/release decisions and C1 coordination. D6's provisional shared 64 MiB target and degradation policy are now accepted. D3's policy/deferrals, D4's statement and the spikes are recorded; C1 individual reviewer assignments are content-integration tasks, not P0 gates. See the [ownership review](../architecture/decision-register.md#ownership-and-decision-review--2026-11-18).

**Reference-package progress (2026-11-18):** an internal x64 Windows ZIP with bundled runtime, automatic hardware/DPI inventory, verified payloads, All/Profile launchers and separate manual evidence is prepared and locally validated from a clean extraction. See [the package guide](../architecture/reference-test-package.md). The user's other-machine/DPI measurements and reduced-motion observations remain pending; P0 stays Started.
**D4 progress (2026-11-18):** product direction and the [player-facing statement](../client-match-files.md#compatibility-across-updates) are recorded, including subsequent approval of match-scoped gameplay identity and presentation/localization separation. There is no cross-release persistence guarantee or deliberate release-number invalidation. The current full-catalog checks remain until the versioned replacement is implemented. Codex owns policy/docs; dependency identity, retention, producer metadata and stable messages remain implementation work. P0 remains Started with its other outstanding work.

**D3 progress (2026-11-18):** `es` only with required English fallback, app-wide presentation selection and a language-agnostic engine/future gameplay protocol are accepted. C1 Spanish content is a parallel team effort; the legacy A1 coverage audit is explicitly deferred. Initial prompt/option migration is limited to the released C1 batch and shared dependencies; later languages await the first Spanish batch review. These content tasks do not block P0 or localization plumbing. See [D3's accepted scope](../architecture/decision-register.md#d3-scope-and-language-boundary-accepted--2026-11-18). No translation audit or language implementation is claimed complete.

**Ownership review (2026-11-18):** all roadmap engineering/verification is assigned to Codex; product/release approvals, hardware/manual test operation and C1 team coordination are assigned to User. Deferrals now have accountable owners and review checkpoints. D6 is not silently accepted; P0 remains Started pending the reference/manual evidence, budget disposition and final verification. Existing exception deadlines remain unchanged.

**D6 acceptance (2026-11-18):** User accepted all six recommendations: one shared client artwork target of 64 MiB accounted pixels/reservations with the 16 MiB cache inside it; the same initial target across machines; pre-allocation reservation and pressure handling without invalidating live caller ownership; graceful artwork degradation while preserving text/accessibility/input; the current source-pixel and serialized-decoder limits; P0 target selection versus P4 enforcement/pressure/DPI-bucket validation. The product decision is recorded, not an enforced or validated bound. P0 remains Started pending hardware/manual evidence and final exit checks.

**Reference review (2026-11-19):** [Returned measurements](../architecture/performance-baselines.md#returned-reference-results--reviewed-2026-11-19) cover Windows 11 and upgraded low-memory Windows 10: ten completed profiles and successful All runs on both. User reports system-motion preference propagation without a perceived visual difference. Scoped MC-11/MC-12 retire LIF-7/LIF-14; broad manual templates remain incomplete. Retain D6's provisional 64 MiB target. P0 stays Started pending final verification/disposition, including investigation of two earlier low-memory MCTS watchdog failures and initial Win11 GDI growth. The third Windows 10 comparison is optional for this baseline.

**Finding investigation (2026-11-20):** [Local diagnostics and verification](../architecture/performance-baselines.md#follow-up-investigation--2026-11-20) did not reproduce either reference finding on the single-display development host. The complete portable suite passed 2,241 tests; Release builds, normal Windows workflows and complete profile passed. A validated follow-up ZIP adds targeted GDI/MCTS reports and scale-input repair. User's original Win11 display scales are unknown; connected/disconnected Win11 and normal-scale low-memory diagnostic runs remain needed. P0 stays Started pending those findings' disposition; no production search/lifecycle fix or no-leak verdict is claimed.

**Engineering exit (2026-11-21):** [Returned follow-up evidence and disposition](../architecture/performance-baselines.md#reference-follow-up-disposition-and-p0-exit--2026-11-21) complete P0. Mixed-DPI GDI growth is reproduced and falls back to a plateau after collection, with collectible dialogs; P4 retains natural-cleanup/native-pressure testing. The low-memory fixture completes with an 18.86-second End turn wait, reproducing the ten-second watchdog overrun; P2b retains responsiveness/cancellation/lock-scope work. Neither finding is silently fixed or relabeled as a normal-suite timing pass. Current source snapshot matches the build with 2,241 passing portable tests; returned Win11 All, native workflows/profile and scoped evidence pass. All P0 exceptions are retired, decisions/owners recorded, and adoption deadlines unchanged. P0 is Done; later phases remain Not started.

- **Exit:** measurements recorded with Tier B defined; spikes reported; every decision above accepted, rejected or deferred with a date and a named owner; adoption baseline written.
- **Coverage required at exit:** LIF-4, LIF-7, LIF-14, LIF-16

### Phase 1a — Move (small to medium)

- Move `MatchController`, the intents and the interaction state out of `PocketEngine.Client` into `PocketEngine.App`, preserving player-visible behaviour (APP-6). Keep the relocation and the threading change in separate reviewable changes: establish APP-8's serialized-context guarantee after the move, within this phase.
- Portable host test that plays a scripted match through the controller.
- Declare the per-`ChoiceKind`/`DecisionKind` treatment table in App with portable enum-coverage tests (OFR-13). Existing renderers stay in place; dedicated UX improvements remain in Phase 5.
- **Progress (2026-11-21):** controller and portable detach helper relocated into App, with the mechanical relocation separately verified before context changes. Public commands dispatch through a captured serialized owner context; state writes/events verify affinity. Intents were already in App, while full view-local selection/draft extraction remains P3. The scripted portable host covers offered intents, choices, publication, completion, save/resume/replay; additional checks cover delayed worker completion, busy rejection, close/drain, command faults, invalid contexts and exact enum treatments. Zero-warning Release builds, all 2,248 portable tests, the final Windows workflow suite and nine close-spike observations passed. Two existing save/replay fixtures were pinned to the established deck pool after newly added decks invalidated their checkpoint/completion assumptions; assertions were retained/strengthened, and no deck or engine content changed. The existing Ubuntu CI job includes the portable host tests. User explicitly chose to leave Linux execution pending there; P1a remains Started until that sole remaining exit check is observed. Local logs/snapshots are under `TestResults/phase1a/`.
- **Exit:** every existing Windows workflow still passes; the portable host test runs on Linux.
- **Completed (2026-11-21):** [PR #10](https://github.com/Almosttall13/Pocket-Engine/pull/10) merged as `b2da98c9c731debe24fb0cd8d37034de5226e671`. [CI run #60](https://github.com/Almosttall13/Pocket-Engine/actions/runs/44931669818) passed on Ubuntu and Windows for head `84d0d9e35676c59f289d30091b94991053c011c5`. Ubuntu logs explicitly show all seven APP-6/APP-8/OFR-13 host checks passing, 2,431 portable passes, zero failures, and the 1,000-game invariant sweep. Windows client integration also passed. The deferred Linux exit check is satisfied; P1a is Done. P1b and later phases remain Not started; existing adoption-exception deadlines are unchanged.
- **Coverage required at exit:** APP-6, APP-8, OFR-13

### Phase 1b — Presentation assembly and typed values (medium)

- Create `PocketEngine.Presentation`; move DTOs and intents; add the project-reference check and the shrinking-allow-list source check (APP-1 to APP-4).
- Typed semantic values replace strings (PRS-7, PRS-8); `ActionRole` replaces the boolean flags.
- L0 text: `MessageRef` and one English resolver in App for app-authored strings (PRS-9, PRS-12). Culture is an explicit input.
- **Progress (2026-11-21):** DTOs, intents, semantic enums, allocation metadata and `ChoiceAnswer` now live in the .NET-only `PocketEngine.Presentation` assembly. App explicitly maps engine values/responses; Client uses `ActionRole` and presentation-owned choice metadata. App narration, descriptions, action labels and controller messages use typed `MessageRef` arguments and one English resolver with explicit culture. History exposes `PresentedEvent` using the engine's zero-based event sequence and the local publication revision; P2a session identity/token work is not included. Six portable checks cover the assembly/API boundary, shrinking namespace allow-list, response fidelity, templates, culture independence and redacted event identity. Release solution/native-test builds pass without warnings/errors. Final verification: all 2,437 portable tests passed with zero failures, including the six new boundary/message checks; the complete Windows choice/lifecycle/match/save/resume/replay workflows passed. Hosted CI is still required for exit. Catalogs, language selection and translated content remain P4/content work. Evidence: `TestResults/phase1b/`. Adoption-exception dates are unchanged.
- **Exit:** APP-1 to APP-3 pass in CI; the allow-list of Client files using engine namespaces has not grown.
- **Verification closeout (2026-11-21):** [CI #66](https://github.com/Almosttall13/Pocket-Engine/actions/runs/44960374737) passed Ubuntu and Windows for `1d76bc193f2efb607fecb1c2fe0f04deb62c6cab`, including the Windows integration job. The assembly/allow-list checks pass in CI; P1b's exit criteria are satisfied. [PR #12](https://github.com/Almosttall13/Pocket-Engine/pull/12) contains the implementation; this evidence does not claim a merge.
- **Coverage required at exit:** APP-2, PRS-1, PRS-7, PRS-8, PRS-9, PRS-12

### Phase 2a — Session identity and faults (medium, App only)

- **Formal engineering exit — 2026-11-25:** Done after User-authorized review of merged `main` commit `0e226aa40d643390ae906bf53e43b62e2fc9ea38`. Value-based admission, typed faults, atomic projection recovery, production diagnostic journal and identity-based replacement satisfy the exit criteria; accepted final P2b shutdown evidence supersedes the interim close policy. [Merged Windows/Ubuntu CI](https://github.com/Almosttall13/Pocket-Engine/actions/runs/45668105672) passed, including native client workflows. No active exception remains. See the [criterion-by-criterion review](../architecture/phase2a-exit-review.md). Earlier Started/CI-pending entries below are historical milestones; packaged diagnostic export remains P6.

- `SessionId`, `DecisionToken`, revisions and view generations (SES-1 to SES-3, SES-14, SES-16, SES-20); remove `ReferenceEquals` staleness.
- Typed results and fault classification replacing the catch-all (SES-21 to SES-23); projection failure publishes nothing partial (SES-18, PRS-17).
- Session-side journal per D18 (SES-24; E8 only if the spike establishes a blocker), with the successful prefix and failing submission preserved, so an engine-faulted match can be exported.
- Match replacement ordering by identity (LIF-8).
- Interim close policy from the Phase 0 spike (SES-13 interim paragraph).
- **Identity/token slice (2026-11-21):** implemented and locally verified. Sessions allocate a process-local opaque identity, distinct from game IDs, seed and recording identity. Each human decision carries `DecisionToken(SessionId, DecisionId, ViewerId)` through App and Presentation; submission requires that token and rejects foreign, stale, wrong-viewer and consumed values under the command lock. Restoring creates a fresh session identity. Controller/view staleness uses token values, and App resolves current offers after token validation. Runtime identities are not added to match files or engine recordings. Publication revisions/view generations, typed outcomes/faults, production journal and interim lifecycle policy remain subsequent P2a slices. Explicit temporary P2a coverage exceptions record those unfinished requirements; the adoption baseline is unchanged and all temporary P2a exceptions must retire before phase exit. Release solution and Windows test-project builds passed with zero warnings/errors; all 2,443 portable tests and complete Windows workflows passed, including copied-token draft preservation and old-session response rejection. All 62 focused checks passed. Evidence is under `TestResults/phase2a-tokens/`; User subsequently reported green CI for token commit `ada60e3`; P2a is not Done.
- **Exit:** stale tokens are rejected by value; an engine-faulted session is readable, not advanceable and exports its journal; replacement invalidates by identity; the interim close bound is gated.
- **Publication/generation slice (2026-11-21):** implemented and locally verified. Session revisions now accompany atomic seat reads and projected publications, including session/viewer identity, token and cursor; they advance with driver steps/admitted submissions under the session lock, not redraws or queries. Live/replay forms apply an owner-thread gate for current session/viewer/generation and newer revisions. Controller callbacks reject old scopes and older reads before touching history/cursors; obsolete replacement candidates are retired. Hand-off, replacement, replay restart and disposal invalidate pending art and other view completions, including same-key art and cancellation-ignoring providers. Eight portable publication/controller checks and a native artwork-generation check were added. SES-14/SES-16/SES-20 temporary exceptions are retired; nine P2a exceptions and all 45 adoption-baseline entries retain their deadlines. Final verification: all 2,451 portable tests and all 74 focused checks passed, zero failures; complete Windows workflows and the native artwork-generation checks passed; both Release builds have zero warnings/errors. Evidence: `TestResults/phase2a-publications/`. User reported green CI for the preceding token commit `ada60e3`; no CI result is claimed for this uncommitted slice. Typed outcomes/faults, atomic projection-failure handling, production journal and interim close/replacement integration remain; P2a stays Started.
- **Coverage required at exit:** LIF-8, PRS-17, SES-1, SES-2, SES-3, SES-4, SES-14, SES-16, SES-18, SES-20, SES-21, SES-22, SES-23, SES-24, SES-26
- **Outcome/projection slice (2026-11-21):** implemented and locally verified. The session interface now requires typed results; fault evidence is classified under the command lock, with state/token/retry guarantees and safe correlated messages. Agent failures before submission are retryable only on explicit recovery; engine faults and ambiguous submissions disable mutation while preserving reads. Projection stages history, cursor and model atomically; failure retains only a same-viewer last-good snapshot marked stale, with gameplay disabled. Retry view reads fresh state without resubmitting or advancing. Ten portable fault/recovery checks and two native recovery checks were added; known deck/file validation keeps actionable feedback and the current match. Retired PRS-17/SES-4/SES-18/SES-21/SES-22/SES-23/SES-26 exceptions. The two remaining P2a exceptions are SES-24's production journal and LIF-8/interim close/replacement integration; the 45 adoption entries/deadlines are unchanged. Final verification: all 2,461 portable tests and 84 focused checks passed, zero failures; complete Windows workflows, including both new recovery checks, passed; both Release builds have zero warnings/errors. Evidence: `TestResults/phase2a-outcomes/`. P2a stays Started; CI/commit/push are intentionally deferred at User's request.

- **Journal/interim lifecycle slice (2026-11-21):** every production live/restored session journals submissions before engine application, with an owned origin, faithful successful prefix, separate failing action/admission certainty, actual session/decision tokens, revision and safe classified correlated outcome. Explicit local `ISessionDiagnostics` capture works after engine/ambiguous faults and is separate from player reads and resumable files; packaged `.pocketdiag` export remains P6. Production lifetime ownership now covers installed sessions, replacement and late candidate construction without waiting for UI continuations; raw work retains resources until observed disposal. At most two sessions are owned/preparing per controller and further preparation is refused while retirement drains. The close path invalidates/hides its view and disposes owned controls/images without an empty-board redraw. SES-24 and LIF-8 exceptions are retired; all 45 adoption entries/deadlines are unchanged. Nine isolated close processes passed: six detach samples closed in 63.5–96.9 ms against the 250 ms named-reference window gate; drain remained 8.50–12.75 s and immediate process exit did not complete managed cleanup. Full verification results are recorded in the architecture change log and `TestResults/phase2a-journal-lifecycle/`. P2a stays Started pending hosted CI/exit review; real-machine MC-10 remains open and final cancellation-first shutdown is P2b. No commit/push/CI run is initiated here.
- **Verification follow-up (2026-11-23):** current-tree Release builds have zero warnings/errors; all 69 focused client/contract checks and complete Windows workflows pass. The broad run passed 2,476/2,477, with one independently reproducible AI/simulation MCTS legacy-compatibility failure (honey-gather mirror expected 25 turns/2–3 points, actual 19 turns/1–3 points). The final late-factory test is included in focused verification; current catalog size is 2,478. The shared-tree AI/simulation work is preserved. Evidence: `TestResults/phase2a-journal-lifecycle/final-2026-11-23/`. Resolve that regression before branch-wide CI/exit review; P2a stays Started and no commit/push/CI launch is initiated.
- **Compatibility repair verified (2026-11-23):** the apparent MCTS regression was an imported fixture mismatch. An isolated build of archived pre-prior source and data at `ada60e311407651ec45cbb7cb4a09af6a9856788` matches the current implementation for all 12 games and discrete decision fingerprints. Corrected three expected rows from that historical output and strengthened the fixture with derived seeds, decision counts and SHA-256 decision fingerprints; no production search behaviour was changed. All 2,478 portable tests and 11 focused MCTS/scorer checks now pass; Release build has zero warnings/errors. Evidence: `TestResults/mcts-compatibility-fix/`; baseline provenance is recorded in `docs/simulation/simulation-baselines.md`. This clears the earlier MCTS test blocker. P2a stays Started pending hosted CI/exit review; MC-10 remains open. No commit/push/CI launch is made here.
### Phase 2b — Agents and lock scope (large, engine and app)

- **Formal engineering exit — 2026-11-25:** Done, authorized by User after the adoption and reference-evidence reviews. Implementation commit `400ccf6513ae2e9735c100d3eccb19159e3b8513` passed [Ubuntu and Windows CI](https://github.com/Almosttall13/Pocket-Engine/actions/runs/45656865476), including full Windows client integration. MC-10/MC-13 record scoped physical-reference shutdown/read acceptance; the current development shutdown matrix passes all 20 cases. All 45 adoption rows have reviewed dispositions: 41 current obligations verified, four corrected to their already-approved P3/P4/P6 phases with activation tests. No active exception remains. Earlier Started entries below are historical milestones. PR integration with newer `main` and release approval are separate from this recorded engineering exit.

- **Production-loop slice (2026-11-23):** shared `ITwoPhaseAgent`/owned prepared-decision port now serves native MCTS and snapshot-only cheap-agent adapters. The live session owns the loop; `GameDriver` remains unchanged for synchronous tools/simulation. A serialized mutation queue dispatches preparation/admission off the caller UI thread and releases the engine gate while thinking. Revalidation checks session/decision/viewer, revision, issued offer and engine admission before journaled application. Reads and captures can inspect the stable thinking state; caller read cancellation does not cancel the agent. Shutdown/replacement cancel before joining/disposal, with typed reasons; time-budget expiry is distinct. Controlled noncooperative workers remain owned until actual completion. Heuristic/default-MCTS/prior-MCTS recordings match the synchronous driver, including engine RNG. The controller retains interim retirement: bounded cancel/join UI/process integration, named-reference read/close measurements and the low-memory reference run remain subsequent P2b work. Temporary measurement/lifecycle exceptions are due December 1 or P2b exit; the 45 adoption entries/deadlines are unchanged. P2a hosted-CI/exit review remains separate.

- Two-phase cancellable agents (OFR-11, OFR-12, E7) and the session-owned loop; lock scope per SES-8 and SES-9.
- Bounded reads and fairness (SES-10, SES-11); cancellation reasons (SES-12); close-during-MCTS bounded without relying on the interim policy (SES-13, LIF-9).
- Codex retains the P0 low-memory reference fixture: its default-search End turn wait measured 18.86 s, beyond the normal ten-second watchdog. Verify cancellation/read/input responsiveness on that hardware and distinguish functional watchdog policy from performance acceptance; the diagnostic pass does not count as a normal-suite timing pass. See the P0 exit report.
- **Slice verification (2026-11-23):** all 2,496 portable tests and 42 focused checks pass; Release solution/native-test builds have zero warnings/errors; complete Windows workflows pass. The updated D16 follow-up passes ten normal parity and ten cancellation/read samples; one production-session observation measured a 0.0343 ms read during actual MCTS and 14.0264 ms cancellation-to-join on the two-CPU development reference. These are reports, not gate acceptance. Evidence: `TestResults/phase2b/`. This slice remains uncommitted; P2b is Started with LIF-9/SES-10/SES-13 unfinished and the adoption baseline unchanged.
- **Exit:** reads during a slow agent are bounded; no starvation either way; close within the measured bound with a cancelling agent.
- **Bounded close follow-up (2026-11-24):** implemented cancellation-first asynchronous controller join, shared repeated-close completion, explicit timeout ownership and lifecycle notifications without polling. Complete Windows workflows and development-reference MCTS close checks pass; six fresh-process samples read in 0.258–0.840 ms and close in 36.335–115.506 ms with worker/resources joined before every window close. The existing 250 ms development window gate is retained; a conservative 50 ms read gate now detects lock regressions. Reference package mode records native CPU/DPI and raw results. Physical low-memory/Win11 results and cold/fault timing acceptance remain pending; LIF-9/SES-10/SES-13 exceptions and phase status remain open. See [bounded shutdown evidence](../architecture/phase2b-bounded-shutdown.md).
- **Physical reference review (2026-11-24):** all three samples on each returned machine pass the reviewed 50 ms read / 250 ms healthy-window thresholds, with cleanup joined before close and no worker errors. Low-memory Win10: reads 0.671–0.851 ms, close 101.396–111.358 ms; Win11: reads 0.479–1.547 ms, close 69.322–102.039 ms. SES-10 is accepted via MC-13 and its exception is retired. LIF-9/SES-13 cold/fault timing and full shutdown/service-order acceptance remain; Phase 2b stays Started. See the linked bounded shutdown evidence for archive hashes and scope.
- **Runs in parallel with Phases 3 and 4.** It blocks no earlier phase. It must land before the release checklist is run, and the interim policy covers shutdown until then.
- **Process/cold-fault follow-up (2026-11-24):** production now owns ordered match → artwork/service join → settings checkpoint → diagnostics → window shutdown. Correlated failure capture is non-modal and explicit; completion/fault/deferred results remain distinct. The development 20-sample fresh-process matrix passes unchanged timing thresholds after fixing duplicate critical-path error formatting and cleanup thread-pool contention; earlier failures are preserved. Added default Windows functional checks and a no-SDK `Run-Shutdown.cmd` reference runner. Physical-reference cold/fault matrix review, hosted CI and exit review remain; LIF-9/SES-13 and P2b stay open. See the bounded shutdown evidence for measurement scope; OS-cache-cold operation and preference persistence are not claimed.
- **Coverage required at exit:** LIF-9, OFR-11, OFR-12, SES-8, SES-9, SES-10, SES-11, SES-12, SES-13
- **Adoption completion (2026-11-25):** all 45 rows are dispositioned: 41 current obligations verified, four corrected to their approved P3/P4/P6 scope with phase-entry regression checks. No active exception remains. Source fixes cover history deduplication, malformed schemas and provider cancellation/owned native drain; new portable/native checks enforce the remaining boundaries. See [the per-ID review](../architecture/phase2b-adoption-review.md). Phase 2b remains Started for exact-commit hosted CI and exit review; no new physical timing run is claimed.
- **Shutdown acceptance review (2026-11-25):** both returned 20-case matrices pass verified package/machine identity, exact child/aggregate records, stage ordering, classifications and zero ownership endpoints. Accepted unchanged non-timeout 250 ms window / 1000 ms test-process bounds and controlled deferred 750/1500 ms bounds on the recorded Win10/Win11 configurations. MC-10 is complete for this scoped evidence review; LIF-9/SES-13 exceptions are retired. No temporary P2b implementation/measurement exception remains. The 45 adoption-baseline entries, hosted CI and phase-exit review remain; P2b stays Started. See the bounded shutdown evidence for raw hashes, margins and limits.

### Phase 3 — Offers and the interaction model (after 2a)

- **Offer/boundary slice — 2026-11-25:** Started. The Client engine-namespace allow-list is empty outside `Program.cs`; App content/replay/metrics adapters preserve existing hosts and instrumentation. Canonical `ActionId`s replace action indexes in Presentation, click/key/drop routes and session offer resolution, scoped by the current decision token. Tools are offered per admitted own target; projected `ToolTargets` and `AttachToolIntent` are removed, closing T1–T3. E3/E5 response validation, typed response-only session admission and the full interaction model remain subsequent slices. Explicit staged verification exceptions are due December 1 or before P3 exit; none is an adoption-baseline extension. P3 remains Started until all assigned behavior and exit checks are verified.
- **Slice verification — 2026-11-25:** all 2,684 portable checks pass, including the 1,000-game invariant sweep with fixture updates disabled; complete Windows workflows pass for Human/Heuristic/MCTS, supported choices, save/resume/replay and lifecycle cases. Native Release build has zero warnings/errors. Updated Tool-dependent golden/search fixtures were independently reproduced from the historical pre-prior engine plus only E1's offer/admission edits; see [baseline provenance](../../simulation/simulation-baselines.md#targeted-tool-offer-fixture-revision-phase-3-2026-11-25). Local evidence is under `TestResults/phase3/`; no hosted CI or new physical timing run is claimed. APP-4, OFR-2/OFR-3 and INT-2 are verified; 14 staged requirements remain, and Phase 3 stays Started. Next: E3/E5 response dry runs/typed refusals, then typed response submission and InteractionModel extraction.

- **Response/model slice — 2026-11-26:** E3/E5 implemented with pure viewer/token-scoped dry runs, Incomplete/Illegal/Ok data and localizable typed arguments; legacy engine prose remains diagnostic only. Public player session submission accepts IDs or typed responses; raw-action compatibility is internal to tests/spikes. App InteractionModel owns selection, Bench/Energy targeting, drafts and validation generations. Explicit transitions prevent duplicate submissions, preserve refused drafts and discard stale results; views restore model state during rendering. Editors no longer decide legality or completeness. T4–T6 are closed and all 14 staged P3 exceptions retired after assertion review and complete native workflows, including actual re-render retention and full Human/Heuristic/MCTS completion/save/resume/replay. All 2,694 portable checks pass, including the 1,000-game invariant sweep with golden updates disabled. Hosted CI and formal P3 exit remain pending; P3 stays Started.

- **Formal exit review — 2026-11-26:** [Review recorded](../architecture/phase3-exit-review.md). Architectural exit criteria and 17 of 18 assigned requirements are verified locally. INT-7 draft retention passes, but affected-field validation/refusal feedback is missing; restored its original staged exception (December 1 or P3 exit, unchanged). The earlier all-rows-retired checkpoint is superseded. P3 stays Started until this implementation/verification gap is closed. Hosted CI is unavailable and deferred; existing Windows/local portable evidence does not establish a new Ubuntu run. No release approval or P4 start is implied.

- **Remediation / local engineering exit — 2026-11-26:** [Re-review complete](../architecture/phase3-exit-review.md). INT-7 now identifies affected Active/Bench/choice fields using engine-derived typed data, with category text and draft-preserving indications; correction, cancel, acceptance, stale and handoff clear text and accessibility descriptions. Portable routing/template/JSON checks and all 67 Windows workflow checkpoints pass, including all eight supported choice kinds and complete Human/Heuristic/MCTS matches. All 18 assigned requirements and T1–T6 are verified; no staged exception remains. Mark P3 Done as a local engineering milestone. Hosted Ubuntu/Windows CI is unavailable/deferred for the eventual scoped commit; no new Linux or hosted pass, release approval or P4 start is claimed.

- **Repeated exit review — 2026-11-26:** [P3-EXIT-2 reproduced](../architecture/phase3-exit-review.md#repeated-exit-review--2026-11-26). Canceling a live choice clears the model, but rendering the same token rehydrates the old widget answer and can enable submission. The new native regression fails; this supersedes the preceding local Done checkpoint. INT-7/INT-8 are partial, T6's model/view integration remains incomplete, and P3 returns to Started. Restored only those two original staged rows, with unchanged December 1/P3-exit deadlines. Affected-field feedback itself remains implemented. Hosted CI stays unavailable/deferred; P4 stays Not started.

- **P3-EXIT-2 repair verified — 2026-11-26:** App now distinguishes cancellation from an uninitialized draft. Its token-scoped marker survives same-token rendering and suspended validation; explicit edits or new decisions restart drafts. Controller owns render refresh; views silently clear canceled controls and suppress rendering-induced edit events. The retained live-window regression passes, with expanded opening/action/all-choice cancellation and explicit-restart checks. All 67 native checkpoints and 84 focused portable checks pass; Release builds are clean. Retired INT-7/INT-8's restored implementation exceptions without deadline changes. P3 remains Started pending formal exit re-review; hosted CI remains unavailable/deferred and P4 remains Not started. Evidence: TestResults/phase3-cancel-render/.

- **Formal review after cancellation repair — 2026-11-26:** [P3-EXIT-3 reproduced](../architecture/phase3-exit-review.md#formal-review-after-cancellation-repair--2026-11-26). Cancellation protection is confirmed, but clearing an action selection leaves an explicit empty draft that same-token rendering can replace with the first widget offer and validate. A new native regression fails. INT-7/P3-EXIT-2 remain resolved; INT-8 and T6 integration are partial. Restore only INT-8's original staged exception, due December 1 or P3 exit unchanged. P3 stays Started; hosted CI remains unavailable/deferred and P4 Not started.

- **P3-EXIT-3 repair verified — 2026-11-26:** App now owns an explicit Uninitialized/Edited/Cancelled draft lifecycle. Edited may contain a null payload; render refresh preserves it instead of consuming a default. Widgets reflect empty state without selecting the first offer, while new tokens initialize normally and deliberate edits/reset restart drafting. Retained native failure now passes, including validation recovery; a portable real-controller test proves a supplied valid fallback is ignored after an empty edit. All 67 native workflow checkpoints and initial focused portable checks pass; final docs/coverage evidence is under TestResults/phase3-empty-draft/. INT-8 implementation exception retired without extending its original deadline. P3 remains Started pending formal exit re-review; CI unavailable/deferred, P4 Not started.

- **Formal exit re-review complete — 2026-11-26:** [Final disposition](../architecture/phase3-exit-review.md#final-formal-exit-re-review--2026-11-26). All 18 assigned requirements and T1–T6 are verified; P3-EXIT-1/2/3 are resolved and no implementation exception remains. Review confirmed all 444 source/project/fixture/workflow hashes and all four saved evidence hashes match the successful repair snapshot. Draft lifecycle preserves nonempty, explicit-empty and canceled state across same-token renders/recovery, while new decisions initialize and deliberate edits restart normally. Accepted the exact-source 67-checkpoint native suite; all 85 fresh focused portable/architecture/coverage checks pass under P3 Done. Both Release builds and whitespace are clean; coverage has zero uncovered active rows and no exceptions. Record P3 Done as a local engineering milestone. Hosted CI remains unavailable/deferred for the eventual scoped commit; no new Ubuntu/hosted run, release approval, broad manual acceptance or P4 start is claimed.

- E1 (Tool offers), interim `ActionId` (unique within the token), E3 (response dry runs), E5 (typed refusal arguments). Close T1 to T6.
- `InteractionModel` in App with an explicit transition table (INT-6); a refusal keeps the draft while the token is unchanged (INT-7).
- `ChoiceEditor` and `DecisionPanel` stop deciding submittability; they show dry-run guidance. The Client engine-namespace allow-list reaches zero (APP-4).
- **Exit:** no client-built action or position-based intent; `MatchForm` holds no semantic selection or targeting state; rendering does not reset semantic state (INT-8); engine and app parity tests pass.
- **Coverage required at exit:** APP-4, INT-1, INT-2, INT-3, INT-4, INT-6, INT-7, INT-8, INT-9, INT-10, INT-11, OFR-2, OFR-3, OFR-5, OFR-6, OFR-8, PRS-4, SES-6

### Phase 4 — Views, battlefield UX and image lifecycle (after 3)

- Extract `BattlefieldView`, `DecisionDrawer`, `MatchInformation` onto the model and publications.
- Assign UI Automation `AutomationId`s as views are extracted (INT-17); migrate tests off `Name` lookups at the same time (R15).
- Layout: larger battlefield, prominent Active, compact Bench, readable hand, consistent targeting highlights derived from offers, per-monitor DPI with bucketed artwork. Layout is tested with the longest supported text, not only English.
- Image contract work (IMG-3 to IMG-13) runs in parallel once the provider API is agreed. D3 approves L1 catalog/fallback plumbing here; English fills missing translations. Exact locales and translation batches, probably Spanish C1 first, are scheduled separately from the plumbing.
- Codex retains the P0 mixed-DPI inspection case (144-DPI owner/96-DPI dialog): verify repeated inspection, natural disposal/cleanup and process/native-memory pressure. Post-collection GDI counts plateau in the reference batches; no production forced-collection workaround or exact native-memory bound is assumed. Native overhead is separate from the 64 MiB accounted-pixel target.
- First-time-player playtest: find and inspect a card, attach Energy, attack, resolve a choice, end the turn; record completion, time, errors and help given. Use it to decide D12 ("All moves").
- **Exit:** playtest tasks completed without developer panels; layout holds at 100/125/150/200% and the minimum size; no hidden-information leak; IMG gates green.
- **Coverage required at exit:** IMG-3, IMG-6, IMG-7, IMG-8, IMG-9, IMG-10, IMG-11, IMG-12, IMG-13, INT-12, INT-17, OFR-7, PRS-11

### Phase 5 — Legacy decision UX and developer lens (accessibility deferred by D20)

- Improve decision primitives and per-kind UX using the App treatment table (INT-15, OFR-13). Full keyboard-only completion is deferred under D20; safe local Back/Escape and explicit enabled controls remain required.
- PRS-13 announcements/UIA, screen-reader full-match and formal accessibility walkthroughs are deferred by D20. Preserve safe focus, readable states and ordinary cancellation; the legacy IDs remain defined for historical verification.
- Developer lens as a separate capability (LIF-13, OFR-10, PRS-5). Under accepted D17, complete the polished internal milestone before comprehensive developer panels; preserve the capability/privacy boundary throughout. Minimum diagnostics accompany the shared foundations (§5).
- **Exit:** applicable decision UX, ordinary focus/cancellation/state-clarity and developer-capability checks pass. Formal accessibility/announcements/full-keyboard acceptance is deferred by D20. The final release checklist (§7) runs after P2b, P5 and P6; the interim shutdown policy does not replace P2b at release.
- **Coverage required at exit:** INT-13, INT-14, INT-16, LIF-13, OFR-10, PRS-5, PRS-13

### Phase 6 — Persistence hardening and diagnostics (after 2a; can start earlier)

- File limits and search-option bounds (MFL-3, MFL-4), ruleset registry (MFL-10), flush on save (MFL-9), stable compatibility codes (MFL-12).
- D4's versioned match-scoped gameplay dependency identity, producer-build metadata and legacy-format handling. Include both decks and transitive generated/rental dependencies, with deterministic lookup bindings; unrelated catalog changes and proven presentation-only translations must not invalidate new-format matches. Review the field boundary before broad localized-card rollout; current strict formats are not reinterpreted.
- Settings persistence (LIF-5), staged startup (LIF-1, LIF-2), diagnostic bundle (LIF-11).
- Cosmetic transitions that honour reduced motion.
- **Exit:** compatibility fixtures and fuzz cases pass; bundle bounded and labelled.
- **Coverage required at exit:** LIF-1, LIF-2, LIF-5, LIF-11, MFL-3, MFL-4, MFL-6, MFL-9, MFL-10, MFL-12

### Gated work (do not start without the named decision)

| Work | Gate |
|---|---|
| Further translation batches and broad engine-prompt data migration | D3 approves `es` C1 coverage, English fallback and initial released-C1/shared-dependency prompt scope. C1 inventory/review is delegated content work; later languages and broader prompt migration require their own batches. L0/catalog plumbing proceeds independently; regional variants are excluded |
| Archival replay, viewer reveal policy | D4 and D8 with a stated user need |
| Event retention, delivery guarantees, wire contract, second client | A real second consumer with an owner (D1) |
| Packaging, installer, updater | D5 |

## 5. Dependency and parallelism

```
Phase 0 → 1a → 1b → 2a → 3 → 4 → 5
                     ↘ 2b (E7, engine; parallel with 3 and 4)
                     ↘ 6  (persistence/diagnostics; may start after 2a)
Final release checklist requires 2b + 5 + 6
        image lifecycle (parallel from Phase 4)
        Phase 6 file hardening may start after 2a
```

- The D16 spike runs in Phase 0, so E7 can start with Phase 1a and be ready for 2b.
- E1 and E3 may start during Phase 2a; they are not blocked on the session.
- Phases 3 and 4 depend on session identity (2a), not on agent scheduling (2b).
- Catalog/fallback plumbing is approved; broad engine-prompt data migration awaits specified batches.

### D17 accepted: polish with minimum diagnostics (2026-11-17)

Shared foundations (P1a–P3), safe fault capture and cancellation are required whichever audience leads. Add only diagnostics that support current work: correlated operation/refusal information, existing history/replay, and timings. Preserve the separate developer capability boundary; do not put private data into player-facing DTOs.

Then prioritize the battlefield, decision UX, keyboard/accessibility and incremental localization. A polished internal milestone can be evaluated after those workflows and P2b pass; final release still needs P6 and the full checklist. A comprehensive developer lens (full-state, RNG and continuation inspectors and richer search views) follows the polish milestone unless a specific bug justifies pulling one tool forward. Diagnostic capture foundations in P2a are distinct from the packaged `.pocketdiag` exporter in P6.

Planning estimate only, assuming one experienced developer works sequentially after the shared foundations: minimal diagnostic surfacing adds roughly 2–4 focused engineer-days; putting a comprehensive read-only developer lens first could defer polish by roughly 1–2 engineer-weeks, excluding the shared foundations and P6 bundle work. These are alternatives, not additive estimates or delivery commitments. Replace them after scope and capacity are known.

Immediate benefit: capture a reproducible failure and distinguish engine, projection and UI problems without repeatedly reconstructing the match by hand. For a future mobile client, most reuse comes from the portable controller, presentation, interaction model, localization and contract tests. Reproduction artifacts and diagnostics help compare clients; WinForms developer panels are not portable UI and do not choose a mobile framework or transport.

### Sizing, ownership and capacity

Sizes remain planning estimates. The user confirmed the accountable ownership below on 2026-11-18; Codex covers engine, App, presentation and Windows engineering/verification. User owns product/release approvals and operates the reference-machine/manual checks. Contract-domain/team labels are not additional unassigned leads.

| Phase | Size | Accountable owner | Needs |
|---|---|---|---|
| P0 | S | Codex (engineering/evidence); User (hardware/manual operation and product decisions) | D2, D3, D4, D5, D6, D7, D14, D16, D17, D18 |
| P1a | S–M | Codex | D7 |
| P1b | M | Codex | D14 |
| P2a | M | Codex | P1b; D18 |
| P2b | L | Codex | D16 spike; E7 |
| P3 | M–L | Codex | 2a; E1, E3, E5 |
| P4 | L | Codex; User for language/content and D12 choices | 3; C1 team/review coordinated by User |
| P5 | M–L | Codex; User for product acceptance | 4; D17 |
| P6 | M | Codex; User for distribution/release acceptance | 2a; D4/D5 |

Working capacity assumption: one sequential Codex engineering/verification stream; the separate C1 content team proceeds in parallel under User coordination. No available hours or calendar commitments were supplied, so the order remains a sequence, not a schedule. Revisit if staffing or concurrency changes; owner assignment does not commit to the effort estimates as delivery dates.

## 6. Quality targets and gates

| Area | Recorded baseline | Target | Kind |
|---|---:|---:|---|
| GDI objects across repeated cycles | 34 → 34 | no growth | **Gate** |
| Artwork accounted pixels/reservations | 38.80 MiB simultaneous retention-stress peak; existing cache cap 16 MiB; see accounting report | accepted provisional shared target 64 MiB, cache inside it; initial reference evidence recorded; P4 validation remains | P4 enforcement gate; current total is measured, not bounded |
| Process peak private bytes | ≈ 44–53 MiB | ≤ 1.5× verified baseline (the 250 MiB ceiling is dropped as irrelevant at this size) | Gate (ratchet) |
| Hidden-information leaks | — | none | **Gate** |
| Architecture rules (APP-1 to APP-4), token rules, dispose rules | — | pass | **Gate** |
| Board refresh/selection p95 | 8.4 ms | ≤ 16 ms | Report; gate on stable hardware |
| UI dispatch p95 | 56 ms | ≤ 50 ms | Report |
| Message-loop gap p95 / max | 137–442 ms max | ≤ 100 / ≤ 250 ms | Report |
| Trainer-selection render | 52–58 ms | ≤ 50 ms | Report |
| Close during AI decision | unmeasured | documented bound | Gate once measured |
| Projection latency, input-to-update | not recorded | baseline, then target | Report |
| Keyboard, DPI, high contrast, screen reader | — | pass | Release checklist |

Report p50/p95/p99 where samples allow; separate cold from warm; keep hardware metadata with every number.

## 7. Release checklist

Run and review this checklist at the post-P2b, P5 and P6 checkpoints. Record completed checks with their evidence and scope; checks awaiting later-phase features remain explicitly pending, with no completion or manual coverage credit. Pending items remain required before release approval, and phase-specific exit gates remain unchanged. Individual checks may run earlier for feedback. Public distribution additionally requires the D5 licensing or replacement-art condition; internal polish testing is not public distribution.

**Post-P2b checkpoint — 2026-11-25:** [Every item is dispositioned](../architecture/post-phase2b-release-review.md). Merged CI, current automated architecture/session/privacy checks and scoped reference shutdown/read acceptance pass. MC-1 through MC-9 remain incomplete; future interaction, layout, accessibility, file-format and packaged diagnostic-export work stays assigned to P3–P6. This review completes the checkpoint, not the release checklist or product/release approval.

- Full match: setup, attach Energy, play a Trainer, evolve, retreat and attack, every supported decision shape, end turn, result.
- First-time-player tasks (Phase 4).
- Keyboard-only full match; shortcut map; Escape layering; focus restoration.
- Screen-reader full match and announcement prioritization.
- High contrast; reduced motion; no colour-only cues.
- DPI 100/125/150/200%, monitor change, minimum size, crowded hand.
- Hot-seat hand-off and hidden-information check across screen, history, accessibility tree, tooltips, clipboard and diagnostics.
- Replay seek and match replacement during pending artwork and async work.
- Save, resume and replay against fixtures; clear message for unsupported files.
- Shutdown during MCTS within the bound.
- CI, architecture checks and diagnostic export checks pass.

## 8. Engine-side work in scope

E1, E3, E4, E5, E7 (contract 2 §8), and E8 (diagnostic export retaining the failing submission) only if the D18 journal-first spike establishes a blocker. Not authorized here: a rules rewrite, card-coverage expansion, AI strength changes, or broad engine-prompt data migration without specified batches. D3's localization plumbing and fallback are approved.

## 9. Out of scope

Replacing WinForms; MVVM, mediator or plugin frameworks; moving legality into the client; online play; a second client; replacing the artwork pipeline; arbitrary state editing in the developer lens.
