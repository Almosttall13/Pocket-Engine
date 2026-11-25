# Verification Exceptions

**Status:** Active, 2026-11-17. The coverage check reads these explicit exceptions until their review date. An exception records a verification gap; it is not evidence that the implementation satisfies the requirement.

An exception is a recorded decision not to cover a requirement yet. It needs a reason, a named owner and a review date. An expired exception fails the check.

| Requirement ID | Reason | Owner | Review by | Added |
|---|---|---|---|---|
| APP-10 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| APP-11 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| APP-5 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| APP-7 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| IMG-1 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| IMG-14 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| IMG-15 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| IMG-2 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| IMG-4 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| IMG-5 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| INT-1 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| INT-15 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| INT-3 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| INT-5 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| LIF-12 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| LIF-15 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| LIF-3 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| LIF-6 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| OFR-14 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| OFR-4 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| OFR-9 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-10 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-14 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-15 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-16 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-15 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-17 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-19 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-25 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-7 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |

<!-- adoption-baseline:generated -->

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
