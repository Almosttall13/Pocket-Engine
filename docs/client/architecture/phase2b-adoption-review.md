# Phase 2b adoption-exception review

Review date: 2026-11-25. Codex owns engineering verification. This is a first remediation slice: 15 of the original 45 rows have concrete evidence; 30 retain their original December 1 or earlier phase-exit deadline. Phase 2b remains Started. No requirement was retagged and no review date was extended.

Existing tests received requirement IDs only after their assertions were inspected. New failure-path and query-purity checks close actual verification gaps. The table distinguishes verified coverage from open verification; an open row does not itself prove an implementation defect.

| Requirement | Disposition | Evidence or remaining work |
|---|---|---|
| APP-10 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| APP-11 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| APP-5 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| APP-7 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| APP-9 | Retired in this slice | AppArchitectureTests plus PresentationBoundaryTests: project/source UI exclusions and platform-neutral assembly checks. |
| IMG-1 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| IMG-14 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| IMG-15 | Open | Implementation concern: provider joins accepted decodes but does not cancel their underlying native work. Review the precise cancellation/cache-retirement guarantee before claiming coverage. |
| IMG-2 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| IMG-4 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| IMG-5 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| INT-1 | Open | Implementation concern: current client still has raw-action routing; unified modality intents belong to the planned Phase 3 work. Requires an explicit contract/scope review, not a coverage-only rename. |
| INT-15 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| INT-3 | Open | Implementation concern: advisory client validation still exists before Phase 3 engine response dry runs. Inspect completion/legality boundaries and add negative tests. |
| INT-5 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| LIF-10 | Retired in this slice | SessionLifetimeTests: raw operation/disposal failures, throwing reporters and exactly-once disposal; MC-10 reference shutdown review. |
| LIF-12 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| LIF-15 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| LIF-3 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| LIF-6 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| MFL-1 | Retired in this slice | LocalMatchFileTests version-one fixture: resume by recording and compare live/replay views. |
| MFL-11 | Retired in this slice | LocalMatchFileTests compatibility/divergence: engine identity and replay verification gates; no release-number gate. |
| MFL-13 | Retired in this slice | LocalMatchFileTests version/schema rejection matrix. |
| MFL-14 | Retired in this slice | LocalMatchFileTests version-one fixture and compatibility/divergence tests: verified recording, read-only replay views. |
| MFL-2 | Retired in this slice | LocalMatchFileTests malformed-recording cases: reject hostile shapes, missing data and invalid identities on restore and replay. |
| MFL-5 | Retired in this slice | ActionJsonAndReplayTests malformed-action matrix: explicit wire discriminators and rejected unknown types/fields. |
| MFL-7 | Retired in this slice | LocalMatchFileTests envelope/recording matrices: invalid enums, bounds, duplicate player identities and malformed deck data. |
| MFL-8 | Retired in this slice | New AtomicWrites test: overwrite, failed move, preserved prior data/live recording and temporary-file cleanup. |
| OFR-1 | Retired in this slice | BoundaryAndHiddenInformationTests canonical generator/admission two-way seeded sweep; Tool exception remains explicitly documented. |
| OFR-14 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| OFR-4 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| OFR-9 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| PRS-10 | Open | Implementation concern: whole-database compatibility hashes still include display fields; accepted D4 dependency-identity migration is not implemented. Resolve the current-tag conflict explicitly. |
| PRS-14 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| PRS-15 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| PRS-16 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| PRS-2 | Retired in this slice | BattlefieldPresentationTests: reject unredacted/wrong-viewer inputs and exclude the other seat request. |
| PRS-3 | Retired in this slice | PresentationBoundaryTests culture projection: deterministic repeated projection and unchanged snapshot/recording. |
| PRS-6 | Retired in this slice | BattlefieldPresentationTests: anonymous opponent hand counts and hidden pending choices. |
| SES-15 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| SES-17 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| SES-19 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| SES-25 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |
| SES-5 | Retired in this slice | New SessionIdentityTests query-purity check: repeated views/events/cursors/tokens and complete recording/RNG identity remain unchanged. |
| SES-7 | Open | Open verification: inspect the complete invariant and existing assertions; add missing checks or record a justified roadmap/contract correction. No coverage credit granted here. |

## Exit review

Shutdown/read reference acceptance is complete through MC-10/MC-13. The adoption baseline still prevents Phase 2b completion. Hosted CI validates this checkpoint with the remaining dated exceptions; a green run does not retire them or authorize marking the phase Done. Remaining work includes the 30-row review, implementation/contract conflict resolution and final exact-commit CI/exit review.

Local and hosted results are recorded in the architecture change log. Preserve incomplete manual templates and historical failed measurements; do not regenerate the baseline or change its reason to bypass the Phase 2b completion guard.
