# Phase 2b adoption-exception review

Review date: 2026-11-25. All 45 adoption rows now have explicit dispositions: 41 current obligations have enforcing evidence; four conflicting current tags are corrected to their already-approved P3/P4/P6 delivery phases. Those four remain unimplemented and receive no coverage credit. No exception deadline was extended. Phase 2b is Done following exact-commit CI and the User-authorized formal engineering exit.

Existing tests received requirement IDs only after their assertions were inspected. New failure-path and query-purity checks close actual verification gaps. The table distinguishes verified coverage from open verification; an open row does not itself prove an implementation defect.

| Requirement | Disposition | Evidence or remaining work |
|---|---|---|
| APP-10 | Verified in second slice | SessionLifetimeTests + publication gates: retire raw work before disposal and reject stale scopes. |
| APP-11 | Verified in second slice | SessionLifetimeTests: repeated stop/retirement/drain disposes once, including faults. |
| APP-5 | Verified in second slice | AdoptionArchitectureTests: only the internal session journal applies live actions. |
| APP-7 | Verified in second slice | AdoptionArchitectureTests: reviewed interface inventory and no DI/MVVM packages. |
| APP-9 | Retired in this slice | AppArchitectureTests plus PresentationBoundaryTests: project/source UI exclusions and platform-neutral assembly checks. |
| IMG-1 | Verified in second slice | Shared native Artwork catalog: caller accounting, failed clones, previews and disposal ownership. |
| IMG-14 | Scheduled P4; not implemented/credited | Full cancellation of requests on every surface/seek is Phase 4 image lifecycle work. Current SES-20/PRS-16 stale-generation/privacy protections stay mandatory and verified. |
| IMG-15 | Verified in second slice | Implemented linked provider cancellation and shared cache cleanup after drain; native queued/active/cached-work regression. |
| IMG-2 | Verified in second slice | Shared native Artwork catalog: detached clones survive cache eviction and provider disposal. |
| IMG-4 | Verified in second slice | Shared native Artwork catalog: preview replacement/clear release prior owned handles. |
| IMG-5 | Verified in second slice | Shared native Artwork catalog and generation checks: stale completions are disposed before control assignment. |
| INT-1 | Scheduled P3; not implemented/credited | Unified modality intents require T1/T3/T4/T6 closure, explicitly planned for Phase 3. Current routes still submit through session admission; no claim of unified intents. |
| INT-15 | Verified in second slice | Shared native Unsupported catalog: unknown kinds and malformed cardinality/IDs/options produce no response. |
| INT-3 | Scheduled P3; not implemented/credited | Engine response dry runs are E3/OFR-6 Phase 3 work. Existing final engine admission remains mandatory; advisory client checks do not prove dry-run completion. |
| INT-5 | Verified in second slice | AdoptionArchitectureTests: platform-neutral models contain no focus/hover/pointer/animation state. |
| LIF-10 | Retired in this slice | SessionLifetimeTests: raw operation/disposal failures, throwing reporters and exactly-once disposal; MC-10 reference shutdown review. |
| LIF-12 | Verified in second slice | AdoptionArchitectureTests plus retention policy: no transports/packages and no disk logger in the reporter. |
| LIF-15 | Verified in second slice | Production profile now uses tested MetricQuantiles; MC-12 records cold/warm hardware and end-to-end evidence. |
| LIF-3 | Verified in second slice | Shared native MissingArt catalog: absent/malformed artwork leaves playable rules and text intact. |
| LIF-6 | Verified in second slice | Shared native Preferences catalog compares complete saves before/after UI preferences; culture projection preserves recording. |
| MFL-1 | Retired in this slice | LocalMatchFileTests version-one fixture: resume by recording and compare live/replay views. |
| MFL-11 | Retired in this slice | LocalMatchFileTests compatibility/divergence: engine identity and replay verification gates; no release-number gate. |
| MFL-13 | Retired in this slice | LocalMatchFileTests version/schema rejection matrix. |
| MFL-14 | Retired in this slice | LocalMatchFileTests version-one fixture and compatibility/divergence tests: verified recording, read-only replay views. |
| MFL-2 | Retired in this slice | LocalMatchFileTests malformed-recording cases: reject hostile shapes, missing data and invalid identities on restore and replay. |
| MFL-5 | Retired in this slice | ActionJsonAndReplayTests malformed-action matrix: explicit wire discriminators and rejected unknown types/fields. |
| MFL-7 | Retired in this slice | LocalMatchFileTests envelope/recording matrices: invalid enums, bounds, duplicate player identities and malformed deck data. |
| MFL-8 | Retired in this slice | New AtomicWrites test: overwrite, failed move, preserved prior data/live recording and temporary-file cleanup. |
| OFR-1 | Retired in this slice | BoundaryAndHiddenInformationTests canonical generator/admission two-way seeded sweep; Tool exception remains explicitly documented. |
| OFR-14 | Verified in second slice | Shared native Unsupported catalog: safe structural rejection retains the containing view and provides no speculative answer. |
| OFR-4 | Verified in second slice | New LegalityTests: repeated views/offers/admission/refusal preserve saved state/RNG and event count. |
| OFR-9 | Verified in second slice | NonInterferenceTests seeded hidden-hand/deck permutations compare viewer offers, views and projected events. |
| PRS-10 | Scheduled P6; not implemented/credited | Accepted D4 migration is explicitly Phase 6. Current whole-database hash includes display fields, as MFL-11 documents; current formats are not silently reinterpreted. |
| PRS-14 | Verified in second slice | New PublicationTests: contradictory history cannot change snapshot-derived state. |
| PRS-15 | Verified in second slice | Redacted event serialization, engine non-interference, ordinary-client diagnostic/export boundary guards; trusted files remain MFL-2. |
| PRS-16 | Verified in second slice | Shared native Handoff catalog checks hand/history/accessibility/inspector clearing and late private preview disposal. |
| PRS-2 | Retired in this slice | BattlefieldPresentationTests: reject unredacted/wrong-viewer inputs and exclude the other seat request. |
| PRS-3 | Retired in this slice | PresentationBoundaryTests culture projection: deterministic repeated projection and unchanged snapshot/recording. |
| PRS-6 | Retired in this slice | BattlefieldPresentationTests: anonymous opponent hand counts and hidden pending choices. |
| SES-15 | Verified in second slice | New competing read/setup test ties snapshot readiness to the same full event prefix. |
| SES-17 | Verified in second slice | Implemented history sequence deduplication including forks; negative/over-end read cursors are refused. |
| SES-19 | Verified in second slice | New contradictory-history test: snapshot turn remains authoritative. |
| SES-25 | Verified in second slice | Ambiguous-submission and controller recovery tests prove zero automatic resubmissions and one explicit recovery operation. |
| SES-5 | Retired in this slice | New SessionIdentityTests query-purity check: repeated views/events/cursors/tokens and complete recording/RNG identity remain unchanged. |
| SES-7 | Verified in second slice | New detached-collection mutation test preserves engine recording and subsequent snapshots. |

## Exit review

Shutdown/read reference acceptance is complete through MC-10/MC-13. The adoption baseline is fully dispositioned and has no remaining exception rows. A repository-level regression test checks that P2b satisfies coverage with no baseline, and that starting each corrected future phase fails until the scheduled requirements are actually verified. [Hosted CI](https://github.com/Almosttall13/Pocket-Engine/actions/runs/45656865476) passed Ubuntu and Windows, including native client workflows, for implementation commit `400ccf6513ae2e9735c100d3eccb19159e3b8513`. The User authorized the formal exit on 2026-11-25; the roadmap now records P2b Done. This exit record changes documentation only. CI for its recording commit and the PR merge result is reported separately; prior evidence is not attributed to a different revision.

Local and hosted results are recorded in the architecture change log. Preserve incomplete manual templates and historical failed measurements; do not regenerate the baseline or change its reason to bypass the Phase 2b completion guard.


## Scope correction review

These four corrections reconcile documented transitional code with the approved roadmap, rather than marking missing behavior complete. INT-1/INT-3 activate with P3; IMG-14 with P4; PRS-10 with P6/D4. Existing session admission, snapshot privacy, handoff clearing and stale-generation rejection stay current obligations. Native codecs are not forcibly abortable: IMG-15 now states cooperative cancellation plus owned drain for in-flight native work, which is implemented and tested. PRS-15 distinguishes ordinary redacted presentation surfaces from deliberately unredacted executable files/explicit diagnostic capabilities already governed by MFL-2 and SES-24.
