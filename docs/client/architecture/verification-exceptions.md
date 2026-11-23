# Verification Exceptions

**Status:** Active, 2026-11-17. The coverage check reads these explicit exceptions until their review date. An exception records a verification gap; it is not evidence that the implementation satisfies the requirement.

An exception is a recorded decision not to cover a requirement yet. It needs a reason, a named owner and a review date. An expired exception fails the check.

| Requirement ID | Reason | Owner | Review by | Added |
|---|---|---|---|---|
| APP-10 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| APP-11 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| APP-5 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| APP-7 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| APP-9 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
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
| LIF-10 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| LIF-12 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| LIF-15 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| LIF-3 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| LIF-6 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| MFL-1 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| MFL-11 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| MFL-13 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| MFL-14 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| MFL-2 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| MFL-5 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| MFL-7 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| MFL-8 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| OFR-1 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| OFR-14 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| OFR-4 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| OFR-9 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-10 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-14 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-15 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-16 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-2 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-3 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| PRS-6 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-15 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-17 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-19 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-25 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-5 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |
| SES-7 | adoption baseline | Codex (bootstrap) | 2026-12-01 | 2026-11-17 |

<!-- adoption-baseline:generated -->

## Adoption baseline

Ownership review, 2026-11-18: the user confirmed Codex owns engineering/verification. Codex continues to own exception review/remediation; User operates reference-machine/manual checks and supplies evidence. No exception is retired or extended by that assignment, and no manual template receives completion credit. The existing review-by dates and earlier phase deadlines remain in force.

When the coverage check is first enabled (Phase 0, verification.md rule 5), run it once. Every `[now]` ID that is uncovered is added to the table above with the reason `adoption baseline`, a named owner, and a review date no later than the end of Phase 2b. After that, the check fails only on new uncovered IDs and on expired exceptions.

The baseline list was produced by the explicit one-time generator on 2026-11-17: **45** uncovered `[now]` requirements. APP-1 and APP-3 have actual portable architecture tests and are absent from the baseline. No incomplete manual-check template was credited. Codex owns review of these bootstrap exceptions until named implementation owners are assigned; this does not assign a human owner without their agreement.

Review is due on **2026-12-01 or before P2b completes, whichever comes first**. The check also refuses to finish P0 while its implementation-pending exceptions remain. Four such rows were added explicitly when P0 started; they are not part of the generated adoption baseline. LIF-4 was retired after the focused Windows checks passed and their shared name catalog was connected to the portable coverage checker. LIF-16 was retired after the portable switch/allocation and recording-parity checks passed. LIF-7 and LIF-14 were retired on 2026-11-19 after review of the returned reference results and scoped system-motion report (MC-11/MC-12). No P0 implementation exception remains. P0 engineering exit was recorded on 2026-11-21 after reference findings were disposed with explicit P2b/P4 follow-up; the 45 adoption rows remain unchanged. New requirements are never added to the baseline automatically, and expired exceptions fail even if a test has since made them redundant (remove the exception).

P2a journal/lifecycle follow-up, 2026-11-21: retired SES-24 and LIF-8 after production integration and portable/native checks. No temporary P2a implementation exception remains. The 45 adoption-baseline entries and their dates are unchanged; hosted CI and real-machine/manual evidence are separate gates.
