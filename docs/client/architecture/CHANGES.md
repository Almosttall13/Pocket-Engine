# Client Architecture Changes

## 2026-11-21 — Ubuntu CI simulation fixture path repair

- Fixed `SimulationRunTests` reconstructing a deck filename from its logical `DeckId`. The Charizard deck ID is `Charizard-Fuecoco-ex`, while its file is `charizard-fuecoco-ex.json`; Windows accepted that case mismatch and Ubuntu did not. Retain the exact sorted source paths used to load the fixture catalog and reload the mutation copy from its corresponding path. IDs, deck content, manifest identity checks and shared-fixture isolation remain unchanged.
- Searched for other filename reconstruction from loaded deck IDs; no additional occurrences were found. All 15 simulation-run checks passed locally on Windows. Ubuntu CI must rerun to confirm the Linux fix; P1a's exit status remains Started pending that result. No full-suite or Linux pass is claimed for this repair.

## 2026-11-21 — Local artifact cleanup before PR preparation

- Removed 6,606 manifest-verified generated files (994.59 MiB): duplicate runtime/app/data payloads and launchers from five P0 build/validation extractions. Preserved package manifests, all validation/result evidence, and all three original ZIPs with unchanged SHA256 values. Extraction folders are now metadata/evidence snapshots; extract a retained ZIP to run a package again.
- Moved both returned follow-up result folders and their original ZIPs from the repository root to ignored `TestResults/reference-evidence/`, verifying content hashes before/after. Removed the extra root `Results` only after verifying every file against the preserved Win11 copy. Updated evidence locations and the review summary; original capture labels and raw files remain unchanged.
- Removed four empty local log files and the obsolete extraction-path pointer. Kept P1a's before/moved snapshots, initial failures, final regression logs, spike measurements, source prototypes and regression checks. No runtime/test code, supplied deck/card work, issued ZIP contents, phase status or verification deadline changed. Cleanup audit: `TestResults/cleanup-phase0-phase1a.json`. All 22 focused docs/architecture/coverage checks passed; retained bundle and reviewed evidence hashes were reverified after cleanup.

## 2026-11-21 — P1a controller relocation and serialized host context

- Moved `MatchController` and the portable opt-in `DetachedMatchSession` helper into App; intents were already in App. Controller-owned decision/refusal/history/busy/lifecycle state now stays with orchestration. Existing view-local selection/drafts remain the P3 InteractionModel work. No assembly was added and Engine code is unchanged.
- Kept the mechanical relocation separately reviewable through before/moved snapshots and a full native Windows pass before threading changes. Added a separate dispatch partial and `ControllerExecutionContext`: construct on a serialized thread-affine host context, reject missing/plain contexts, dispatch public async commands from any thread, and guard owned state writes/notification affinity. State observations belong on that context. UI composition installs its context before creating the controller; portable tests own a dedicated queued thread. Only test assemblies receive App internal access.
- Added a real portable controller host covering offered setup/actions/choices, publications, full match completion, save/resume and replay verification; affinity, delayed worker completion, busy rejection, close/drain, invalid-context and command-fault checks. Added immutable, explicitly declared decision/choice treatments with exact enum coverage (APP-6/APP-8/OFR-13); existing renderers are preserved.
- The close-spike validation exposed a test-startup deadlock from installing a UI context before the parent's blocking async ownership checks. Scoped explicit test context installation to the controller-owning child; corrected run passed controlled ownership/fault checks and all nine observations. Original measurements are retained in `TestResults/phase1a/close-spike-before.json`; new results/logs are separately copied under `TestResults/phase1a/`.
- Recorded D2's accepted engine-authority ADR, updated D7's implementation status, the six-file Client engine-namespace baseline and threading documentation. P1a is Started; P0 remains Done. User explicitly chose to leave Linux execution pending for the existing Ubuntu CI job; no Linux pass or phase exit is claimed and no exception/baseline was expanded. Builds passed without warnings/errors; 29 focused host/docs/architecture/coverage checks passed. Final verification: **2,248 portable tests passed**, zero failures; final Windows workflow suite passed; close-spike controlled checks and nine observations passed. Source/test logs are under `TestResults/phase1a/` (`portable-tests-final.txt`, `final-windows.txt`, `close-spike-retry.txt`). Linux execution is the sole remaining P1a exit check, pending Ubuntu CI as explicitly selected by User.
- The first full portable run completed 2,248 tests with two pre-existing fixture failures: the expanded deck directory changed seeded replay pairing/checkpoint reachability, and a save/load pairing exceeded the assumed complete-game step cap. Compared with the issued P0 package, six new deck files are present; none was edited. Pinned the two replay/save helpers to the existing `TestData.LoadBaselineDecks` pool, retained the action-40 checkpoint and continuation/event/RNG equality checks, and asserted that the baseline continuation game finishes before its cap. No engine/card/deck code changed. All 25 focused save/replay/controller checks passed after repair; the original failing run and isolated reproduction remain under `TestResults/phase1a/`.

## 2026-11-21 — Reference findings disposed; P0 engineering exit

- Reviewed three completed diagnostics (Win11 single/mixed-DPI dual display and low-memory Win10) plus an additional successful Win11 All run. Verified package/content identity, native success, completed reports, observer counters and zero ownership endpoints. Counted the duplicate root All folder once; preserved raw evidence and unfilled manual notes.
- Reproduced mixed-DPI GDI growth with 144-DPI owner/96-DPI dialog: batch counts 122/120/120 return to 52/50/50 after diagnostic collection. All 210 measured dialogs across the diagnostics are collectible. Closed P0 investigation with bounded observed post-collection behavior, retaining natural cleanup/native-pressure testing under Codex in P4; no production GC workaround or blanket no-leak claim.
- Reproduced the low-memory MCTS End turn wait at 18.86 s, returning to turn 3 and completing the fixture. This explains a ten-second watchdog overrun, not a demonstrated deadlock. Retained Codex's P2b responsiveness/cancellation/read/lock-scope work and reference fixture; did not alter search defaults/watchdog or convert diagnostic completion into a normal-suite pass.
- Marked only P0 Done after exit review; later phases remain Not started. Current source/config snapshot matches the tested package: reused zero-warning builds and 2,241 portable passes, local native/package verification and returned Win11 All. The existing 45 adoption exceptions retain their dates/phase deadlines; incomplete broad manual checks remain uncredited. Product/release approval remains with User. The focused docs/architecture/coverage checks passed 22/22 after P0 was marked Done, with 131 requirements and zero uncovered active requirements.

## 2026-11-20 — GDI/MCTS investigation and local exit verification

- Added opt-in GDI inspection diagnostics: per-location owner/dialog DPI and bounds, three batches of ten inspections, before/after collection counts, collectible dialog checks and zero tracked ownership after disposal. Local one-display/96-DPI runs did not reproduce the original Win11 growth; User cannot recall its display scaling, so targeted connected/disconnected reference runs remain necessary. Collection is diagnostic only, not a production fix.
- Added a report for the exact normal four-turn MCTS fixture, retaining default search settings and using the existing profiling wait. It records each fixture wait and ten-second exceedance, stage timings and cleanup. Local EndTurnAction wait peaked at 4.48 s, individual decisions at 1.26 s; the low-memory failure remains open for reference evidence. Normal watchdog and production code are unchanged.
- Added package Diagnostics mode with explicit report-only scope and a launcher; fixed percent/observed scale input. Validated a fresh ZIP/clean extraction through real PowerShell 5.1, normal Windows workflows, complete profile, both diagnostics and deliberate failure cases. Preserved an intervening disk-full inventory failure; removed only this task's redundant staging copy before retrying successfully.
- Release builds passed with zero warnings/errors; full portable suite passed 2,241/2,241. Updated the decision-register closeout to reflect completed reference/manual evidence and retired exceptions. P0 remains Started for disposition of the two reference findings; no phase, product policy, baseline exception deadline or production integration was advanced.

## 2026-11-19 — Returned reference evidence reviewed

- Recorded ten completed profiles and successful All runs on Windows 11 and low-memory Windows 10, actual hardware/DPI, package identity, archive checksums and disposal endpoints. Retained two scale-input failures and two low-memory MCTS watchdog failures; flagged initial Win11 GDI growth despite stable later profiles.
- Retained D6's provisional 64 MiB artwork target. Current fixed image sizes do not validate future DPI buckets or enforce the budget.
- Added scoped MC-11/MC-12 evidence and retired LIF-7/LIF-14 exceptions. User observed system preference changes but no perceived behavior change; documented the brief cue implementation. Broad manual templates and the 45 adoption exceptions remain unchanged.
- P0 remains Started for final verification/disposition and investigation of the findings. No runtime code, issued package or other phase status changed. Focused documentation, architecture and coverage verification: 22 passed, zero failures; 131 contract requirements, zero uncovered active requirements (45 adoption exceptions retained).

## 2026-11-18 — D6 provisional target and graceful degradation accepted

- Recorded the user's explicit approval of all six recommendations and graceful artwork degradation: a shared client artwork target of 64 MiB accounted pixels/reservations, with the existing 16 MiB cache inside it, initially the same across machines. Native/other process overhead is outside that accounting target.
- Accepted reservation before allocation, eligible-cache eviction, owner-controlled release and deferred/reduced-detail/placeholder artwork with an observable unavailable result. Never dispose live consumer images or silently oversubscribe; preserve card names/rules text, accessibility and responsive input. Retain the four-million-source-pixel limit and serialized decoder.
- Closed the pending P0 product choice as an accepted provisional policy. Reference/DPI evidence and native/runtime headroom remain validation work; shared-budget enforcement, pressure/cancellation/cleanup and future DPI buckets remain P4 implementation/tests. P0 stays Started and existing exceptions/deadlines remain.
- Updated the register, roadmap and accounting contract/report. No runtime cap, cache constant, renderer or file in the already issued test package changed.

## 2026-11-18 — Ownership and decision-register review

- Applied the user's explicit “Codex engineering; me product/release” selection to the live register, P0 review and all roadmap phases. Codex owns engineering/docs/verification; User owns product/release decisions, reference/manual test operation and C1 content-team coordination. No individual translator or reviewer was invented; User nominates them at content integration.
- Recorded owners and review checkpoints for packaging/data directories, All moves, mobile/archival/localized-art scope and deferred translation work. Existing deferrals stay deferred; D12 stays proposed for its P4 review. D6's 64 MiB ceiling remains proposed pending evidence and a User decision.
- Replaced the unspecified capacity row with a stated working assumption of one sequential engineering stream plus parallel C1 content, without calendar commitments. Existing accepted scope can proceed without repetitive approvals; new product/release choices remain User decisions.
- Kept P0 Started and every other phase Not started. Exception deadlines remain 2026-12-01 or the earlier phase deadline; no baseline was regenerated, exception retired or manual coverage credited. Remaining closeout is reference/manual evidence, D6 disposition and final verification.

## 2026-11-18 — D3 language/content decisions and audit deferral

- Recorded the user's acceptance of `es` without regional variants and English fallback; C1-first content; limited C1/shared-dependency prompt migration; app-wide selection; terminology/review/validation; later-language deferral. C1 Spanish coverage is delegated to another team. The small legacy A1 coverage audit is explicitly deferred and is not a P0 dependency; no audit counts or translation completeness are inferred.
- Made the language boundary explicit: local App/presentation text uses semantic IDs/keys and typed arguments; engine gameplay and future protocol messages do not depend on a player's selected language. Language changes must leave authoritative state, RNG, tokens, legality, canonical actions and recordings unchanged. This does not start networking work or alter engine dependencies.
- Kept individual C1 reviewer/glossary ownership and card inventory as content-integration tasks. Required English templates, no completed-Spanish credit for fallback and D4's display/gameplay identity separation remain. P0's policy work and subsequent resolver/catalog plumbing can proceed independently of translation delivery.

## 2026-11-18 — D4 match-scoped identity accepted

- Recorded the user's follow-up approval of item 5: replace full-catalog card identity with versioned match-scoped gameplay dependencies and separate proven presentation/localization-only fields. This supersedes the earlier unselected proposal.
- Defined the boundary as both starting decks plus transitive generated/rental definitions and deterministic lookup bindings. Current name-based card creation means a newly added print can affect a dependency even if it was absent from the decks; future compatibility must detect that rebinding. Names used by rules are not blanket cosmetic exclusions.
- Added P6 implementation/acceptance work for a versioned identity representation, legacy semantics, unrelated-catalog/translation compatibility and changed/missing dependency rejection. Rules/RNG and replay verification remain. No engine hashes, file formats, fixtures or migrations changed in this documentation task.

## 2026-11-18 — D4 compatibility expectations and statement

- Recorded the user's acceptance of no cross-release unfinished-game or years-long replay guarantee, identifiable internal engine/data bundles and future producing-build metadata, deferred specific tested migrations, and preservation of the original file/current match with accurate failure guidance.
- Clarified that deterministic engine ownership should preserve recordings when relevant behavior and declared inputs remain unchanged. No new release-number gate or deliberate invalidation is introduced. Identity mismatch and verified replay divergence are separate mechanisms; a broad card-definition hash can change without engine work.
- Published the [player-facing compatibility statement](../client-match-files.md#compatibility-across-updates). D4's P0 policy/statement is recorded; a general retention process, producer metadata and stable localized messages remain implementation work. Gameplay-only identity refinement remains an unselected proposal, not an approved hash change.

## 2026-11-18 — Portable Windows reference-test package

- Added a reproducible builder for an internal x64 ZIP containing published Release checks/manual client, an app-local .NET 8.0.30 core/Desktop runtime and notices, curated JSON content and referenced artwork. Target machines need no SDK/runtime installation or network access. Unrelated editor media and installed SDK/runtime versions are excluded.
- Added PowerShell 5.1 runner and one-click All/Profile/manual-client launchers. Payload hashes, package/source identities and dirty-tree state are recorded; inventory captures machine/runtime/DPI data and removes the development two-CPU overrides from child processes. Every process retains real exit/timeout status and logs, and every finalized run produces a small results ZIP.
- Added a profile Completed marker so partial JSON cannot be mistaken for a pass. Package validation also requires all three complete workflow ownership endpoints at zero. Manual evidence stays explicitly not performed until the operator supplies it; no automatic upload or system-setting change is introduced.
- Verified a clean extraction with spaces in its path: bundled-runtime inventory and full native checks/profile passed under PowerShell 5.1. Wrong scale, modified payload and a forced timeout failed for the intended causes and preserved archives. Corrected a PowerShell 5.1 parse issue caught by the first extraction. Details and reproduction are in [the package guide](reference-test-package.md).
- P0 remains Started: the package is ready for the user's reference machines, not evidence that those machines or additional scales have been tested.

## 2026-11-17 — Owned-image and in-flight memory accounting

- Changed the internal artwork API to return owned handles. Tiles, preview/status images and enlarged inspectors retain/dispose handles; PictureBox/Graphics only borrow their bitmaps. A handle releases its caller-byte charge once, including stale completions, and retains only an independent ledger after provider disposal.
- Added current and simultaneous peak cache/caller/in-flight pixel counters, image/entry counts, complete active/queued request counts and LRU evictions. Reserve before source decode/destination/clone allocation; transfer charges without double counting; preserve live caller/worker charges through provider disposal. Evict before miss-clone allocation.
- Added six default Windows accounting checks covering eviction with retained callers, shutdown, queued cancellation, held decode, allocation/decode/fallback failures, throwing metrics, stale preview release and maximum/oversized sources. Extended opt-in profile JSON to schema 2 with ownership endpoints/high-water marks, 24 retained copies and drained-workflow assertions. Profile-only waits allow 60 seconds; normal checks retain 10 seconds. An initial incomplete profile is preserved separately.
- Recorded the [Tier A accounting report](image-memory-accounting.md): sequential full-set peak 18.05 MiB, retained-copy stress 38.80 MiB, crowded hand/inspectors 10.59 MiB; every completed workflow returned caller/in-flight/work counts to zero and provider disposal cleared cache bytes. Process private peak 54.08 MiB; GDI peak 74; no observer failures.
- Proposed a 64 MiB aggregate accounted-pixel/reservation ceiling with the existing 16 MiB cache inside it. It is not yet accepted or enforced; native codec/graphics overhead is outside the ledger. Low-memory/DPI runs and pressure behavior remain before D6 closeout. LIF-14's exception now records other-machine measurements as remaining; P0 stays Started.

Validation: focused accounting checks, all complete profiled workflows and the normal full Windows suite passed; Release Windows-test and solution builds had zero warnings/errors. Local evidence: `TestResults/image-memory/`.

## 2026-11-17 — Interim close-latency spike

- Added an internal opt-in detached session owner and controller hooks. Retirement rejects new work, observes raw-operation failures without the UI context, joins active tasks and disposes once. `Retire` permits detaching; `DisposeAsync` still joins cleanup. Production close retains its wait-for-active-work behavior.
- Added controlled resource-ownership/repeated-retirement/fault tests and a UI test that keeps the message loop alive through an old completion and independent replacement. Late completion publishes nothing; retired resources are not disposed while in use.
- Added optional MCTS preparation and individual-iteration metrics, propagated through local search agents. Added deterministic action/non-timing-telemetry parity checks, including a throwing observer.
- Measured three cold child processes per wait/detach-drain/detach-exit mode on the two-CPU development host. Median window close: 7,509.7 / 38.1 / 21.3 ms respectively. Detach/drain cleanup still took a median 8,705.3 ms; immediate-exit cases did not join managed cleanup. Six joined cases released collectible retired sessions; nine measured games had no observed or escaped errors. See [the report](close-latency-spike.md) for metadata, endpoint CPU/memory observations and scope limits.
- Recommend keeping detachment opt-in and using D16's cancellable-agent/session migration for the final policy. P0's interim-close investigation is reported; P0 remains Started. No MC-10, SES-13 or LIF-9 completion is claimed.

Validation: zero-warning/error Release solution and Windows-test builds; 82 focused portable checks and the full Windows workflow suite passed. The explicit spike passed controlled ownership/UI tests and nine child-process measurements. A full portable-suite rerun is not claimed. Local evidence: `TestResults/close-latency-spike/`.

## 2026-11-17 — D18 journal-first fault-capture spike

- Added an internal opt-in App journal at the driver's actual submission boundary, covering human/AI setup, actions, pending choices and driver-created EndTurn fallbacks. Normal drivers and sessions retain their existing path unless the spike is explicitly enabled.
- Capture a healthy origin recording once, then own wire copies of successful actions and correlation data. Preserve a failed/in-flight action separately with refusal/fault/uncertain classification; exporting these copies after fault reads no engine state. Restored origins retain their prior recording prefix without duplication.
- Verified complete Human/Heuristic/MCTS games against engine recordings and replay saves, plus injected resolution/invariant faults, opening and pending-choice failures, refusal/stale/foreign requests, isolation and cancellation before submission.
- Reported [D18 feasibility and remaining production work](d18-fault-capture-spike.md). No journal blocker was found; E8 is not needed. Normal engine export restrictions remain. Authoritative tokens, typed outcomes, read-only fault behavior and the bounded, privacy-confirmed `.pocketdiag` export remain P2a work. The prototype is internal, in-memory and unbounded; no disk logging, telemetry or export UI was added.
- Marked D18's P0 spike reported with Codex as spike owner. P0 remains Started; no SES-24 completion or production diagnostic coverage is claimed.

Validation: 15 D18 tests and 93 related portable checks passed (108 total, zero failures); the full Windows workflow suite passed. Release solution and Windows-test builds passed with zero warnings/errors. After report updates, 22 documentation/architecture/coverage checks passed again. This turn used focused portable regression coverage; no new full portable-suite pass is claimed. Local evidence: `TestResults/d18-spike/`.

## 2026-11-17 — Root patches and D16 cancellable-agent spike

- Applied both supplied root patches, remapping documentation hunks to the reorganized folders and merging 19 reference-card entries without replacing current metadata. Search telemetry and wave-one item/tool fixtures are included; original patches remain intact.
- Added the MCTS two-phase prototype: copy offers and prepare forked engines under the host gate, then search only those forks on a cancellable worker. Single-use handles release trees before completion; cancellation/deadlines preserve the live state, publish no partial report and do not consume the next search seed. The synchronous agent and production session paths remain in use.
- Added parity, pending-choice/setup/forced-offer, live-source isolation, cancellation/retry, deadline and handle-lifetime tests, plus an explicit opt-in measurement harness. Recorded preparation/read/cancellation and actual legacy-session close observations in [the D16 report](d16-cancellable-agent-spike.md). Replaced E7's provisional estimate with 9–16 engineer-days for hardening and production integration, excluding P2a and other roadmap work.
- Recorded the user's plan to upgrade the 4 GiB machine to Windows 10. No Windows 8 port is planned; the upgrade and other-machine measurements have not been performed here.
- D16's P0 spike is complete. Production cancellation and bounded session reads/close remain P2b; P0 stays Started with its other outstanding work.

Validation: all 2,225 portable tests and the full Windows workflow suite passed. All 678 regenerated card files match; the mutation-tool self-test passed. The initial 55 patch-focused checks and all seven D16 checks passed. All ten measured searches matched legacy actions and non-timing telemetry; all ten cancellation samples preserved live state and released prepared trees. Local logs and measurement JSON are under `TestResults/d16-spike/`; details are in the spike report.

## 2026-11-17 — Artwork manifest paths and initial stage baseline

- Corrected 28 manifest WebP paths to their existing `webp/c1/` files, preserving artwork and attribution. The full Windows workflow suite then passed, including artwork checks and complete Human/Heuristic/MCTS play, save, resume and replay.
- Added optional diagnostics for lock wait, seat snapshots/events, AI decision time, live driver application, presentation/history projection, controller commands/shutdown, UI layout/card paint and artwork queue/lookup/decode. Disabled timing scopes do not allocate or read the clock; the session lock helper retains its direct wait fast path when diagnostics are disabled. No session scheduling or legality behavior was changed.
- Added portable allocation/switch and recording-parity checks, including a throwing observer. Retired the LIF-16 exception; LIF-7 and LIF-14 remain open. LIF-14 still lacks caller-owned image accounting and other-machine measurements.
- Extended the opt-in Windows profile with captured CPU/RAM/DPI/affinity/runtime/content metadata, scenario-level percentiles and explicit JSON output. First 8192 stage observations per series are retained; sample counts and maxima remain visible. Added an explicitly synthetic offscreen paint scenario.
- Recorded the two-CPU development baseline in `performance-baselines.md`: 52.80 MiB peak sampled private memory, 0.14–0.58 ms live projection p95 and 35–46 ms render/layout p95. MCTS decision p95 was 1.23 seconds; this run does not measure close during search or establish D6's total image budget.
- Replaced the proposed modern-machine minimum with the user's low-end hardware intent and supplied comparison-machine matrix. The 4 GiB Windows 8 candidate has an OS/runtime compatibility issue for the current .NET 8 target; no other machine is claimed measured.

Validation: clean Release solution and Windows-test builds; full Windows workflows passed after the manifest fix and with instrumentation hooks present; all 2,174 portable tests passed. Local evidence is under `TestResults/phase0-instrumentation/` (profile JSON/log and Windows/portable test logs).

## 2026-11-17 — Client quick fixes and focused Windows checks

- R4: busy/closing commands give visible feedback without executing or queuing; transient busy feedback clears when the current command ends.
- R9: form closing uses one tracked, guarded async operation; cleanup and reporting failures cannot escape the event handler, and repeated close requests share the operation. The existing wait-for-active-work behavior remains pending P2b.
- LIF-4: process-owned UI/task/runtime handlers retain correlated full exceptions in a 64-record memory ring and diagnostic Trace output; player notifications have safe reference IDs and marshal to the UI context. No disk logging or telemetry is configured. Tests exercise the UI event hook, an actually unobserved faulted task, redaction, correlation, retention and disposal.
- LIF-7: read `SPI_GETCLIENTAREAANIMATION`, follow preference updates on the UI thread, prefer reduced motion if the API fails, distinguish explicit app overrides and allow returning to the system default. Fake notification/override checks and native-default comparison pass; the real-machine Animation effects off/on acceptance remains open.
- Added a focused `--quick-fixes` Windows mode including existing lifecycle workflows. Its shared platform-neutral name catalog also feeds contract coverage, retiring the LIF-4 exception without introducing a Windows dependency in the portable runner. Three P0 exceptions remain.

Validation: Windows 10 build 19045; focused quick-fix/lifecycle run passed all 10 reported workflows; Windows projects built with zero warnings/errors; 22 portable docs/architecture/coverage checks passed. Local focused output: `TestResults/phase0-quick-fixes/windows-quick-fixes.txt`. The default Windows suite reached the new checks and then failed at the existing supplied-artwork assertion for missing `C1:C1-008` WebP art; it is not a full-suite pass. No artwork or test assertion was altered to bypass that failure.

## 2026-11-17 — Docs-test repair and verification bootstrap

- Repaired tests and fixture consumers for reorganized engine/card/example paths, and made Markdown content scans recursive while preserving existing semantic assertions.
- Replaced the duplicated docs README with a documentation index and updated root README links. Tests require the root README to link the index, the index to link every nested Markdown page, and client/index/root relative file links to resolve.
- Added portable contract coverage validation using the runner's registered test names, phase status table, decision gates and complete manual-check/exception rows. Regression cases cover phase activation, multi-decision gates, incomplete templates, expired/duplicate exceptions, malformed/undefined IDs, and one-time baseline generation.
- Added actual APP-1 and APP-3 architecture checks. Generated 45 uncovered-current-requirement exceptions once, owned by Codex for bootstrap review, due 2026-12-01 or P2b completion, whichever comes first. Windows/manual coverage has not been inferred from similar existing tests.
- Marked P0 Started and recorded four separate temporary exceptions for its unfinished implementation requirements. These prevent the bootstrap from claiming the rest of P0 is complete; the checker rejects P0 Done while those pending exceptions remain.

Validation on the local Windows checkout: Release solution build succeeded with zero warnings/errors; all 2,172 portable tests passed, including the 12 docs checks, eight coverage/bootstrap checks and two architecture checks. Full output is retained locally at `TestResults/docs-bootstrap/portable-tests.txt` (ignored build/test evidence). Existing runner discovery includes the new checks in normal CI without another project or dependency.

## 2026-11-17 — D3 and D17 proposals accepted

- Recorded the user's explicit acceptance of incremental localization with English fallback (D3) and polish first after shared foundations, with minimum diagnostics alongside them (D17).
- Marked D17 accepted in the decision register and roadmap. Comprehensive developer panels follow the polished internal milestone unless a concrete debugging need justifies pulling one forward; capability/privacy boundaries and final release gates still apply.
- Exact translation locales/batches, D6's numeric total, implementation-owner assignments and spike evidence remain open. No phase completion or delivery date is implied.

Evidence: the user's subsequent message in this chat, "I agree with your proposals for D3 and D17."

## 2026-11-17 — Roadmap approval and review follow-up

- Recorded user approval of the working roadmap and D2, D3 localization plumbing/incremental rollout, D5 art policy, D7, D14, D16 and D18 directions. D6's numeric total and D17 priority remain open. Approval is not implementation evidence; named implementation owners remain unassigned.
- Added existing docs-test repair to P0 and corrected roadmap/verification references to the reorganized architecture folder.
- Clarified P1a relocation versus threading work, and separated phase acceptance from the final release checklist, which requires P2b, P5 and P6.
- Re-tagged OFR-13 from `[now]` to `[next P1a]`: enum coverage in Windows tests exists, but the required App treatment table and portable test do not. P5 retains UX refinement.
- Re-tagged PRS-11 from `[gated D3 languages]` to `[next P4]` and scoped it to approved catalog/fallback plumbing. Full translations and broad engine-prompt data migration remain separate content batches; English fallback is required.
- Clarified OFR-1 completeness over documented canonical offers, not all concrete response/payment variants; Tool targeting remains the explicit P3 exception.
- Clarified SES-24 journal-first capture of a successful prefix plus separate failing submission/outcome. The ordinary engine recorder appends only after successful resolution/invariant checks.
- Clarified that MCTS `TimeBudget` is a soft search budget, and that detached work retains required resources until observed completion/cleanup. Final release still requires P2b.
- Added a proposed D17 polish-first sequence and explicitly provisional effort estimates; this priority recommendation has not been accepted by the user.

Evidence: user approval and responses in this chat on 2026-11-17; code review of `CardArtwork`, `RulesEngine.PerformActionNow`, `MctsAgent` and `MctsSearch`; previous targeted docs run (3 passed, 8 failed). No client implementation or completed phase is claimed by these documentation changes.
