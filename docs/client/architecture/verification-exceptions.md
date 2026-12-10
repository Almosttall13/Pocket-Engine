# Verification Exceptions

**Status:** No active exceptions. The ten opened on 2026-12-09 when the WinForms client was retired were closed on 2026-12-10 (see below). Before that: no active implementation exceptions. P3-EXIT-3's explicit-empty initialization defect was repaired and locally verified on 2026-11-26. INT-8's restored original row is retired after the retained native regression, real controller fallback/recovery tests and expanded choice checks pass. Final formal re-review records P3 Done on local engineering evidence. Hosted CI remains unavailable/deferred; no deadline extension, baseline regeneration or release approval is claimed.

An exception is a recorded decision not to cover a requirement yet. It needs a reason, a named owner and a review date. An expired exception fails the check.

| Requirement ID | Reason | Owner | Review by | Added |
|---|---|---|---|---|

*(none yet)*

<!-- adoption-baseline:generated -->

## WinForms exceptions closed — 2026-12-10

All ten rows opened at the WinForms retirement are removed, before their 2027-01-31 review date. Eight requirements are checked again against the shipping cross-platform client by `ContractChecks` in `clients/PocketEngine.Client.Smoke`, which runs in the client-acceptance workflow and prints the names in `ContractCatalog`; the portable coverage check links that catalog and credits its IDs, and a portable test requires each catalog name to be printed by exactly one passing check:

- IMG-1, IMG-2, IMG-15: `ArtworkCache` single ownership, counted leases through eviction and shutdown, and shutdown with queued and running decodes.
- IMG-4: `LeasedArtwork` releases its lease on replacement and detach; no shipping source gives an `Image` or `ImageBrush` a raster.
- IMG-5: completions are assigned on the UI thread only while attached, current and authorized; revoked, detached and replaced requests are released unshown.
- LIF-3: a live match with every card's art missing or damaged keeps names, rules and actions. Damaged headers (`InvalidDataException`) now count as missing art instead of a transient worker failure.
- INT-15, OFR-14: unknown or malformed choices show a notice, draft and submit nothing, and leave the board inspectable. Adding this found and fixed a crash: inspecting any card while a malformed choice was pending threw.
- LIF-4: new `ClientErrors` reporter, installed by `App` for every host, with a safe table notice and a 64-record in-memory ring.

IMG-2 was reworded for counted leases (contract 6), and PRS-16 is gated on the new proposed decision D21 (hot-seat), since the client has no hand-off yet. Both changes await the owner's confirmation in the pull request that makes them. Coverage-name presence is still not acceptance: CI must run the client suite green.

## WinForms client retired — 2026-12-09

The owner retired the WinForms client (`src/PocketEngine.Client`, its native workflow runner `src/PocketEngine.Client.Tests` and the Windows reference-test package). Its source remains in git history. The cross-platform client under `clients/` is now the only client. The ten requirements above were covered only by the native checks whose names lived in the shared `QuickFixCatalog`, so the portable coverage checker no longer credits them. They are recorded here rather than silently dropped. Each needs a portable test, a cross-platform client check wired into coverage, or a contract change saying it no longer applies (IMG-4 names a WinForms control) before its review date. Portable architecture checks that scanned the WinForms sources now scan the shipping cross-platform client (shared Scene, Desktop and Android hosts) instead.

## Final formal exit re-review — 2026-11-26

[Formal re-review](phase3-exit-review.md#final-formal-exit-re-review--2026-11-26) verifies all 18 assigned requirements and T1–T6 after confirming exact source/evidence identity. P3-EXIT-1/2/3 are resolved with retained passing regressions; no implementation exception is restored or extended. P3 is Done locally. Hosted CI remains unavailable/deferred for the eventual scoped commit, with no new Linux/hosted pass, release approval or manual-template credit claimed.

## Explicit-empty initialization repair verified — 2026-11-26

P3-EXIT-3 is repaired with an App-owned DraftLifecycle (Uninitialized, Edited, Cancelled) independent of nullable payload. Only Uninitialized may consume an initial widget default. An Edited null remains authoritative through renders and validation suspension; cancellation remains protected. Views project empty state silently and do not select the first offer for an initialized draft. The retained live regression now passes, with explicit-empty/render/restart checks for every supported choice kind. A real portable controller test supplies a valid fallback deliberately and asserts it is ignored after an empty edit, including recovery, cancel-then-empty and new-token initialization. Complete Windows workflows pass all 67 checkpoints; 36 initial focused portable checks pass, with final docs/exit checks recorded in TestResults/phase3-empty-draft/. Retire only the restored INT-8 implementation row with unchanged original deadline. P3 stays Started pending formal exit re-review; hosted CI remains unavailable/deferred.

## Formal review after cancellation repair — 2026-11-26

Historical finding (repaired above): [formal review](phase3-exit-review.md#formal-review-after-cancellation-repair--2026-11-26) confirmed the cancellation marker/field-feedback repairs, but adds P3-EXIT-3. Clearing the action ListBox creates an explicit null/incomplete model draft; a same-token render chooses the first widget offer and RefreshDraftAsync treats null as uninitialized, validating the default as new input. The retained native regression fails. Restore only INT-8's original staged row with unchanged deadline; INT-7 stays retired. T6 integration remains partial for explicit empty state, so P3 cannot exit. Passing narrower test names/catalog coverage do not override the failed native assertion or this completion-blocking row. No production fix is made in this review.

## Cancellation/render repair verified — 2026-11-26

P3-EXIT-2 is repaired. App InteractionModel retains a token-scoped IsDraftCancelled marker; same-token publications and suspended validation preserve it, explicit edits/new decisions clear it, and late validation cannot revive canceled work. Controller RefreshDraftAsync owns render bootstrap/revalidation and refuses it while canceled. Native views silently clear canceled widgets and suppress edit events throughout ShowUpdate, while explicit reset of an empty editor still starts a new draft. The retained live-window regression passes after repeated frame rebuilds and suspended validation. Opening placement, action offers and every supported choice editor verify cancellation/re-render and explicit restart. Native workflows: 67 passing checkpoints, including Human/Heuristic/MCTS completion/save/resume/replay. Focused portable checks: 84 pass from the 2,696-test catalog. Both staged rows are retired without changing their original deadlines. P3 stays Started for the next formal exit review; CI remains unavailable/deferred. Evidence: TestResults/phase3-cancel-render/.

## Repeated Phase 3 exit review — 2026-11-26

Historical finding (repaired above): [repeated review](phase3-exit-review.md#repeated-exit-review--2026-11-26) found P3-EXIT-2: after InteractionModel.Cancel clears the draft, MatchForm's render path falls back to DecisionPanel.CurrentDraft and validates the old widget answer. The new live-window regression fails after a deliberate same-frame rebuild. INT-7 cancellation and INT-8 render purity are partial; restore their original staged exceptions without deadline changes. Existing narrower test names can still reference these IDs, so catalog coverage alone is insufficient: the failing native assertion and these completion-blocking exceptions govern exit. A zero-uncovered report is not a passing native suite or a completion claim. No production fix is made by this review.

## Phase 3 affected-field remediation and exit — 2026-11-26

Historical checkpoint (superseded for overall exit by P3-EXIT-2 above): [exit re-review](phase3-exit-review.md) resolved P3-EXIT-1. Engine-derived validation codes map in App to immutable ResponseField data; native views display category-specific bordered text next to affected Active/Bench/choice controls, without deciding legality. FieldFeedbackChecks verifies real engine validation data, full draft/visible-control retention for both categories, field reassignment, correction/cancel/accept/stale/handoff clearing and cleared accessibility descriptions. All eight supported choice kinds verify indication/correction through their native routes. The shared QuickFixCatalog credits INT-7 only when those native assertions execute successfully. ResponseValidationTests verifies routing, unknown-code fallback, JSON and localizable category text. Complete Windows suite: 67 passing checkpoints. The original row is retired without extending its deadline or weakening INT-7. P3 is Done as a local engineering milestone; hosted CI remains a separate deferred operational follow-up before claiming hosted validation of a scoped commit.

## Phase 3 formal exit review — 2026-11-26

Historical first disposition (superseded by the remediation above): [criterion review](phase3-exit-review.md) verified the architectural exit criteria and 17 of 18 assigned requirements; INT-7 was partial. DecisionPanel renders a general MessageRef but does not identify affected controls from validation data. Restored the single original staged row with unchanged owner/deadline; the adoption baseline is not regenerated. Removed INT-7 from the draft-retention test's name because its assertions establish only that part of the contract. Coverage names must not overstate assertion coverage. Completion remains blocked by the existing staged-exception guard. Hosted CI is a separate deferred verification follow-up, not a claimed pass or a new blanket exception.

## Phase 3 staged implementation — 2026-11-25

Historical entry: the initial offer/boundary slice implemented APP-4, OFR-2/OFR-3 and INT-2. Fourteen staged rows covered the remaining active P3 obligations with review due December 1 or P3 exit. The coverage checker rejects any `Pn implementation pending` exception when its owning phase is Done, even before its review date.

Retirement review, 2026-11-26: `ResponseValidationTests` enforce OFR-5/OFR-6/OFR-8 and SES-6 through real engine/session queries, admission agreement, state/RNG/event purity, all eight response kinds, typed data and the public API boundary. `InteractionModelTests` enforce INT-1/INT-3/INT-4/INT-6/INT-7/INT-8/INT-9/INT-10/INT-11 and PRS-4 through transition/token/generation checks, incomplete/illegal draft retention, issued-ID correlation, duplicate-input guards, uncertain-failure blocking and engine-controlled submission. Native workflows additionally verify click/key/drop routes, actual re-render retention of source/Energy targeting, correction, stale decisions, handoff privacy and complete Human/Heuristic/MCTS save/resume/replay. All 14 staged rows are retired without changing their deadlines or reasons. Evidence: `TestResults/phase3/typed-interaction-focused.txt` and `interaction-windows-final.txt`. No manual template receives credit; hosted CI and formal P3 exit remain pending.

## Adoption baseline

Ownership review, 2026-11-18: the user confirmed Codex owns engineering/verification. Codex continues to own exception review/remediation; User operates reference-machine/manual checks and supplies evidence. No exception is retired or extended by that assignment, and no manual template receives completion credit. The existing review-by dates and earlier phase deadlines remain in force.

When the coverage check is first enabled (Phase 0, verification.md rule 5), run it once. Every `[now]` ID that is uncovered is added to the table above with the reason `adoption baseline`, a named owner, and a review date no later than the end of Phase 2b. After that, the check fails only on new uncovered IDs and on expired exceptions.

The baseline list was produced by the explicit one-time generator on 2026-11-17: **45** uncovered `[now]` requirements. APP-1 and APP-3 have actual portable architecture tests and are absent from the baseline. No incomplete manual-check template was credited. Codex owns review of these bootstrap exceptions until named implementation owners are assigned; this does not assign a human owner without their agreement.

Review is due on **2026-12-01 or before P2b completes, whichever comes first**. The check also refuses to finish P0 while its implementation-pending exceptions remain. Four such rows were added explicitly when P0 started; they are not part of the generated adoption baseline. LIF-4 was retired after the focused Windows checks passed and their shared name catalog was connected to the portable coverage checker. LIF-16 was retired after the portable switch/allocation and recording-parity checks passed. LIF-7 and LIF-14 were retired on 2026-11-19 after review of the returned reference results and scoped system-motion report (MC-11/MC-12). No P0 implementation exception remains. P0 engineering exit was recorded on 2026-11-21 after reference findings were disposed with explicit P2b/P4 follow-up; the 45 adoption rows remain unchanged. New requirements are never added to the baseline automatically, and expired exceptions fail even if a test has since made them redundant (remove the exception).

P2a journal/lifecycle follow-up, 2026-11-21: retired SES-24 and LIF-8 after production integration and portable/native checks. No temporary P2a implementation exception remains. The 45 adoption-baseline entries and their dates are unchanged; hosted CI and real-machine/manual evidence are separate gates.

P2b production-loop slice, 2026-11-23: three staged exceptions (LIF-9, SES-10, SES-13) cover the still-unimplemented bounded controller join and still-unaccepted timing gates. Concurrent-read/fairness and session cancellation tests are functional coverage, not measured UI/process release acceptance. Review is due 2026-12-01 or before P2b exit, whichever is earlier. The adoption baseline remains 45 entries with unchanged dates.

P2b physical reference review, 2026-11-24: SES-10 is accepted through MC-13's verified six-sample named-hardware evidence and portable stable-snapshot/concurrency coverage; its exception is retired. Healthy cancellation/join and window-close samples pass on both machines. LIF-9 and SES-13 remain for full process/service-order and cold/fault timing acceptance, due December 1 or P2b exit. All 45 adoption-baseline entries and dates are unchanged. Broad MC-10 and unfilled manual templates receive no credit.

P2b shutdown reference review, 2026-11-25: all 40 returned cold/fault/process cases satisfy the reviewed timing, ordering, failure classification and ownership assertions. Completed scoped MC-10 evidence review and retired LIF-9/SES-13. No temporary P2b implementation/measurement exception remains. The 45 adoption-baseline entries and deadlines are unchanged; adoption remediation, hosted CI and phase-exit review remain. OS caches and future settings/services are outside this finite fixture acceptance.

Adoption remediation, 2026-11-25: retired 15 rows after assertion review and new atomic-write/query-purity checks. Thirty original rows retain their original reasons and dates. See [the itemized review](phase2b-adoption-review.md). No tags or deadlines changed; Phase 2b remains Started.

Adoption completion review, 2026-11-25: all remaining 30 rows are dispositioned. Twenty-six current requirements gain actual enforcing checks/implementation fixes; four erroneous current tags move to their approved P3/P4/P6 phases with explicit rationale and phase-entry regression tests. No deadline or exception reason was changed to bypass the P2b guard. No active exception remains. See [the full review](phase2b-adoption-review.md). Phase 2b remains Started pending exact-commit CI/exit review.
