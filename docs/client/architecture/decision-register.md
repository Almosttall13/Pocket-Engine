# Decision Register (Third Draft)

**Roadmap approval:** The user approved the working roadmap on 2026-11-17 and its subsequent D3/D4/ownership decisions. On 2026-11-18 the user accepted D6's provisional 64 MiB shared artwork target and graceful-degradation policy. Approval establishes direction, not implementation or verification. Initial reference-machine/manual evidence was reviewed on 2026-11-19; the GDI/MCTS follow-up was reviewed on 2026-11-21 and P0 engineering exit recorded. As of 2026-11-25, P2a and P2b engineering exits are complete on merged main: D18's production journal and D16's production cancellable-agent integration are verified. Natural image cleanup/DPI follow-up and budget enforcement remain P4; packaged diagnostics remain P6. See the [P2a exit review](phase2a-exit-review.md) and [post-P2b release review](post-phase2b-release-review.md).

**Rule:** a decision has an owner, a due phase, a status and evidence. "Recommended" is not "accepted". Only decisions that change what gets built are live; the rest are closed or deferred with a reason.

**Statuses:** Proposed → Accepted → Implementing → Verified. Also: Deferred, Superseded, Closed (answered by the code or by another decision).

**Confirmed ownership (2026-11-18):** The user selected “Codex engineering; me product/release.” Codex owns engineering implementation, technical documentation and verification evidence across the roadmap. The user owns product/release approvals, licensing/replacement-art decisions and coordination of the separate C1 translation team. “User” below identifies that confirmed decision-maker in this chat; no personal name is invented. Contract headers may still name technical domains/teams; this register and the roadmap identify the accountable owners. The user will nominate C1 translation/glossary reviewers before content integration; that deferred assignment is not a P0 gate.

## Live decisions

| ID | Decision | Recommendation | Status | Owner | Due |
|---|---|---|---|---|---|
| D2 | Engine owns authoritative game state and legality; client views and interacts through engine offers/specs | Adopt contract 2 §1; canonical offers need not enumerate every response or payment variant | Accepted 2026-11-17; ADR recorded 2026-11-21 below | Codex | ADR complete; implementation boundary checked through P1a and later phases |
| D3 | Incremental localization with English fallback | Canonical language `es`, no regional variants; `en` fallback. C1 Spanish content delegated to another team; legacy A1 audit explicitly deferred. App-wide selection/rendering; engine and future gameplay protocol remain language-agnostic | Accepted foundation 2026-11-17; scope/boundary and audit deferral confirmed 2026-11-18 | Codex (engineering); User (content coordination/acceptance) | P0 policy recorded; L0 P1b, catalogs/fallback P4; C1 review/inventory at content integration, not a P0 gate |
| D4 | Compatibility policy for resume and replay | Verify match-scoped gameplay dependencies rather than the full card catalog; separate proven presentation/localization fields. No cross-release persistence promise or deliberate release-number invalidation. Retain identifiable internal bundles; preserve file/live match on failed open | Accepted direction, including identity refinement, 2026-11-18; statement recorded; current full-catalog implementation remains until versioned replacement | Codex (engineering/retention tooling); User (release approval) | P0 policy complete; versioned identity/producer metadata/stable errors P6 (can start earlier); identity review before broad localized-card rollout |
| D5 | Distribution, data directories, art/IP position | Official artwork with attribution is an internal stand-in. No public release with it without official licensing; commission replacement art if licensing cannot be procured. Final installer/data-directory choice remains deferred; the internal test ZIP is not that choice | Art policy accepted 2026-11-17; packaging deferral reviewed 2026-11-18 | User (art/product/release); Codex (packaging engineering) | Packaging/data-directory review at P6 entry; licensing or replacement before public distribution |
| D6 | Image memory budget | One shared client artwork target of 64 MiB accounted pixels/reservations, including the 16 MiB cache. Reserve before allocation, degrade/defer art under pressure, preserve gameplay text/input and caller ownership. Keep four-million-source-pixel limit and one decoder | Accepted provisional target and policy 2026-11-18; accounting implemented; initial reference evidence reviewed 2026-11-19; pressure/future-DPI validation and enforcement remain P4 | Codex (analysis/enforcement); User (product acceptance/revisions) | Reference/DPI evidence informs P0 validation; enforcement/pressure and DPI-bucket tests P4 |
| D7 | Interaction model and controller live in `PocketEngine.App` | Controller/owned state relocated in P1a; intents reside in Presentation after P1b; P3 App InteractionModel now owns draft, selection and targeting | Accepted 2026-11-17; controller P1a verified by merged PR #10/green CI; Verified locally 2026-11-26: final formal P3 exit review closes App ownership, field feedback and all draft lifecycle regressions; hosted CI unavailable/deferred | Codex | P3 engineering complete locally; hosted validation of scoped commit deferred |
| D12 | "All moves" availability | Keep the existing behavior until playtest evidence supports a product choice | Proposed; review scheduled, not a P0 acceptance claim | User (product choice); Codex (evidence/implementation) | P4 playtest; not a P0 gate |
| D14 | Assembly boundaries | Add `PocketEngine.Presentation` only; no other new assemblies | Verified 2026-11-21; local suites and Ubuntu/Windows CI #66 passed for PR #12 | Codex | Phase 1b complete |
| D16 | Two-phase cancellable agent API shape (`Prepare`/`DecideAsync`) | Production session owns the two-phase agent loop, prepares under the engine gate, searches outside it and revalidates before admission; keep `IAgent` for tools/tests | Verified 2026-11-25: merged Windows/Ubuntu CI, parity/concurrency checks and scoped MC-10/MC-13 reference acceptance; see release review below | Codex | P0 spike and P2b integration complete; extend regression checks when services change |
| D17 | Audience priority: engine-validation tool versus player-facing game | Prioritize polish after shared foundations, with minimal diagnostics alongside them. Defer a comprehensive developer lens until after the polished internal milestone; see roadmap §5 | Accepted 2026-11-17 | User (priority/approval); Codex (implementation) | Apply throughout implementation; revisit at polished internal milestone |
| D18 | Fault capture source when the engine has faulted | Production session journal preserves the owned origin, faithful successful prefix and separate failing submission/outcome through explicit diagnostic capture. No E8 blocker found | Verified 2026-11-25: production human/AI/restored/fault capture and isolation checks pass in merged CI; see [P2a exit review](phase2a-exit-review.md) | Codex | P0 spike and P2a capture complete; packaged `.pocketdiag` export remains P6 |

## D2 ADR — authoritative engine boundary (2026-11-21)

Owner: Codex. Approver: User's accepted D2 direction on 2026-11-17. Status: accepted, recorded during P1a; no superseding decision.

Context/options: the client could duplicate gameplay state/legality, or serve as a presentation/input adapter to the authoritative engine through App. The approved choice is the latter. The engine constructs canonical offers/specs and remains the authority on admission, outcomes, events and RNG; App translates displayed intents and delegates through `IMatchSession`. Canonical offers need not enumerate every response/payment variant. Moving a controller does not grant it authority to decide rules.

Consequences, updated 2026-11-26: `MatchController`, its owned decision/refusal/history/busy/lifecycle state and orchestration live in App; Windows owns controls, dialogs, artwork and composition. Intents reside in Presentation after P1b. P3 now extracts source/Bench selection, Energy targeting, draft and validation state into App InteractionModel. No engine-to-App/Client reference or UI dependency in App is introduced; D14's Presentation assembly is the only approved added assembly. Controller notifications use a captured owner context; production engine/session locking and cancellable agents are verified through P2b.

Verification: APP-1/APP-3 project/source checks; the APP-6 portable controller host starts a real session, reads presentation, submits offered intents/choices, observes publications and completes save/resume/replay. Existing Windows workflows verify the adapter after relocation and context enforcement. APP-8 and OFR-13 checks cover owner-context execution and explicit enum treatments. On 2026-11-21 [CI #60](https://github.com/Almosttall13/Pocket-Engine/actions/runs/44931669818) passed Ubuntu and Windows, including all seven controller-host checks on Ubuntu; [PR #10](https://github.com/Almosttall13/Pocket-Engine/pull/10) is merged. Linux verification is complete and P1a is Done. Affected contracts: application architecture, engine-client offers and interaction; tasks: P1a relocation/context/host tests and P1b assembly split complete; P3 interaction extraction and removal of transitional Client engine references are implemented locally; P3-EXIT-2 is repaired and verified, but P3-EXIT-3 explicit-empty initialization is repaired and locally verified; final formal P3 engineering exit is complete locally; hosted validation remains unavailable/deferred.

## Phase 0 decision review

P1b implementation update (2026-11-21; verification status refreshed 2026-11-25): D14's single Presentation assembly owns DTOs, intents, semantic values and messages, with no engine or Windows dependency. D3's L0 foundation uses one English resolver in App, explicit culture and typed message arguments; tests check culture-independent state/recordings and viewer-safe messages. This is English-only UI-template plumbing, with catalogs and app-wide language selection still assigned to P4; card-text content work proceeds separately. D7's intents reside in Presentation; P3 now implements full App selection/draft ownership (2026-11-26 local review). P1b hosted CI subsequently passed and P1b is Done; merged-main CI reconfirms the boundaries.

The approvals below are from the user's responses on 2026-11-17/18, including explicit confirmation of the ownership split on 2026-11-18. Ownership confirmation does not approve a still-proposed decision or turn implementation plans into verified behavior. Decisions awaiting evidence or user selection stay open.

| Decision | Outcome | Named owner | Date |
|---|---|---|---|
| D2 Engine constructs actions | Accepted | Codex | 2026-11-17 |
| D3 Localization plumbing and incremental rollout | `es` only, `en` fallback; C1 first; locale-independent engine/protocol; A1 audit deferred to future need | Codex (engineering); User (C1 coordination/reviewer nomination) | 2026-11-18 |
| D7 Controller and interaction model in App | Accepted | Codex | 2026-11-17 |
| D14 `PocketEngine.Presentation` assembly | Accepted | Codex | 2026-11-17 |
| D16 Agent API shape | Accepted; working prototype and initial measurements complete; live integration P2b | Codex (spike) | 2026-11-17 |
| D17 Audience priority | Accepted: polish first after shared foundations; minimum diagnostics alongside them | User (priority); Codex (execution) | 2026-11-17 |
| D18 Fault capture source | Journal first validated; no E8 needed; production integration P2a | Codex (spike) | 2026-11-17 |
| D4 Compatibility policy and player-facing statement | Accepted direction; statement recorded in client-match-files.md; no long-term/cross-release guarantee | Codex (policy/docs) | 2026-11-18 |
| D5 Art and IP position | Internal stand-ins; licensing or replacement before public distribution; final packaging deferred to P6 review | User (product/release); Codex (engineering) | 2026-11-17 |
| D6 Total image budget | Accepted provisional shared 64 MiB target, 16 MiB cache inside it and graceful degradation; hardware validation and P4 enforcement remain | Codex (engineering); User (product acceptance) | 2026-11-18 |

## Acceptance context and consequences (2026-11-17)

Approver: the user in this chat. This dated approval record claimed no implementation verification at acceptance. Subsequent verification is recorded in the current live table and the exit review below.

| Decision | Context and alternatives | Rationale and consequences | Contracts, tasks and verification |
|---|---|---|---|
| D2 | Rules and authoritative state in the engine versus client-owned interpretation | One source of truth; client selects offers and composes responses validated by the engine | Contracts 1/2/4; close T1–T6 in P3; offer/admission and response-validation tests |
| D3 | Incremental localization versus waiting for complete language coverage | `es` only with `en` fallback; C1 content is a parallel delegated stream. The user explicitly deferred the small legacy A1 Spanish audit. Translation completeness does not block plumbing or P0 | Contract 5; L0 P1b, catalogs/fallback P4; migrate prompts/options used by the initial released C1 batch and shared dependencies first. Broad data migration and later languages remain deferred |
| D5 | License official artwork versus commission replacements | Current attributed art is an internal stand-in, not the public distribution plan | Contract 8/distribution; verify license or replace art before public distribution; installer/data-directory decisions remain deferred |
| D7/D14 | Portable controller and independent Presentation assembly versus continuing in WinForms | Shared orchestration and DTOs can be tested without Windows; no additional framework or assembly split | Contracts 1/4/5; P1a/P1b; portable workflow, project-reference and API checks |
| D16 | Cancellable preparation/decision split versus holding the lock through synchronous search | Keep live-engine access in preparation and search outside the lock; retain existing agent interfaces for tools/tests | Contracts 2/3; P0 spike and P2b; preparation latency, cancellation, determinism, bounded read and shutdown tests |
| D17 | Comprehensive developer tooling first versus polish with minimum diagnostics | Prioritize polish after shared foundations; retain correlated failures, refusal details, timings and reproducible fault capture alongside current work. Rich developer panels follow the polished internal milestone unless a concrete debugging need justifies pulling one forward | Contracts 5/8; P4/P5 polish, P2a capture foundation and P6 bundle; portable workflows, player privacy and release gates remain required. Effort estimates are provisional, not a schedule |
| D18 | Session journal versus engine diagnostic export | Start without an engine export change. Preserve the successful prefix and failing submission separately; ordinary recording excludes failed resolution | Contracts 2/3/7/8; P0 spike and P2a; healthy recording parity and injected-fault reproduction |

## D3 scope and language boundary accepted — 2026-11-18

Approver: the user in this chat. Codex owns engineering and this policy/documentation record under the confirmed ownership model. The user coordinates another team's C1 Spanish content work and will nominate its reviewers; no individual translator/reviewer is inferred from that team assignment.

- Initial language catalogs use `en` and `es`. Regional variants/overrides are excluded. An OS culture such as `es-MX` may select the base supported language `es`; it does not select a separate regional catalog. Missing Spanish entries fall back to English, never an arbitrary available language. English templates remain required.
- C1 is the next Spanish content focus. Client integration initially targets released C1 display text; the content team can manage the broader C1 inventory independently. Core UI translations are a separate batch; neither full Spanish coverage nor another card set is a prerequisite for the plumbing.
- Engine prompt/option migration starts with text used by that initial C1 batch and shared dependencies. Legacy English remains usable elsewhere. This does not authorize card promotion, new rules behavior or an indiscriminate database-wide effect-data rewrite.
- One app-wide language selector initially uses a supported system language or English. Selection is presentation configuration. The App/presentation layer renders locally from stable semantic IDs/keys and typed arguments; the engine does not select a culture or use translated labels for gameplay. Future gameplay network messages carry semantic values, not the sender's selected language or rendered UI text. Players using different languages can execute the same match independently of each other's selection. Networking itself remains gated.
- Display names/translations remain separate from gameplay identity per D4. Existing English engine diagnostic/fallback strings can remain during migration, but are not parsed as protocol IDs or used to derive localized actions. Changing language must not change state, RNG, tokens, legality, canonical actions or recordings. Engine-owned semantic prompt data maps to presentation messages without adding a Presentation dependency to Engine.
- Terminology/glossary agreement, placeholder/fallback/layout validation and review of gameplay meaning are accepted. English fallback does not count as completed Spanish translation. The content team's individual reviewer/glossary owner must be identified at C1 integration, before translated content is accepted; the lack of that name does not block P0's policy work.
- Japanese (`ja`), Italian (`it`) and German (`de`) content batches are deferred for review after the first Spanish C1 batch review. No order or regional variants are selected. Pseudo-localization/long-text/CJK layout checks belong to P4 independently of translation completion.
- The legacy Spanish coverage audit is explicitly deferred on 2026-11-18 at the user's request. Existing A1 coverage is described by the user as very small; no new audit/count or completeness claim is made. Revisit only when that content is scheduled for integration. This audit and the C1 translation team's delivery are not Phase 0 exit requirements.

Phase 0 still requires reference-machine measurements, manual motion evidence, validation/review against the accepted provisional D6 target and final verification. Engineering/product accountability is assigned. Accepted architecture and explicit content deferrals allow those tasks, P1b's English resolver and P4's catalogs/fallback to proceed without waiting for translations. No localization plumbing is claimed implemented by this decision record.

## D4 acceptance and stability clarification — 2026-11-18

Approver: the user in this chat, accepting no expectation of cross-release resume or years-long replay preservation, retaining identifiable internal engine/data bundles and future producing-build information, deferring automatic migration until there is a tested specific migration, and preserving the file/current match with accurate failure guidance. Codex owns policy/docs and engineering implementation; the user owns release approval.

Engine ownership and deterministic replay remain the model. With matching formats, data/RNG identities and unchanged relevant engine behavior, existing recordings should reconstruct consistently. Compatibility checks compare declared identities; they do not drift merely because a new client release exists. UI-only/external-art updates need not invalidate a recording. The release number is not a rejection gate and this decision does not introduce one.

Two separate mechanisms explain possible failures: an identity check rejects changed inputs, and replay verification detects behavior/outcome divergence even when identities match. A behavior-changing bug fix does not need to be a major engine rewrite to affect a recorded sequence. The current card identity hashes the whole loaded definition database, so adding an unused card or localized card text can change that identity without an engine change. This broader-than-gameplay strictness is a current implementation fact, not client-owned game logic.

The [player-facing statement](../client-match-files.md#compatibility-across-updates) records the agreed expectation. No forced invalidation, automatic conversion, verification bypass or promise of recovery is adopted. Retain exact released engine/data bundles with identifying manifests internally; the newly prepared reference package is one concrete identifiable artifact, not yet a general release-retention service. Add producing-build metadata and stable localized failure categories in P6, with compatibility fixtures and failure-preserves-file/live-session tests. No implementation completion is inferred from policy approval.

Follow-up acceptance on 2026-11-18: the user also approved item 5 and specifically selected match-scoped card identity instead of full-database identity. The target is the gameplay definitions relevant to the match, with proven presentation/localization-only fields separated. This supersedes the earlier unselected-proposal status; the engine's existing hash implementation is not changed by this policy update. Archival replay remains gated on a future explicit need; it is not a current product promise.

### Approved identity boundary and implementation acceptance

- Include every definition in both starting decks, including cards not yet drawn/played, plus the transitive definitions that their effects can create or otherwise introduce (for example rental cards). Resume must preserve future legal play, not just actions already seen.
- Capture deterministic dependency resolution as well as card content. Current `CreateCard` resolves a name to the first matching key; adding another print must not silently rebind that lookup. Any catalog-wide lookup that cannot be bounded needs an explicit supported strategy rather than silently omitting dependencies.
- New-format compatibility gates use relevant stable card keys/gameplay hashes, not the full catalog/set-list identity. Full-catalog IDs/hashes can remain provenance; they must not continue to reject genuinely unrelated additions under the new scoped policy.
- Exclude only fields proven not to affect gameplay. Display/localization changes must not invalidate a match solely for presentation, but names currently used by rules, filters or lookup are not automatically cosmetic. Define the canonical gameplay projection and identity algorithm version explicitly.
- Version the new representation. Existing recordings keep their old full-database semantics or receive a clear unsupported-version result; never reinterpret an existing hash, bypass verification or silently migrate a file. Rules/RNG and replay outcome checks remain.
- Required regression cases: unrelated card/set additions or changes accepted; presentation-only translations accepted; changed/missing starting or generated dependencies rejected; name-based rebinding detected; all starting-deck definitions covered before drawing them; deterministic ordering; legacy-format handling and replay parity.

Codex's engine/App implementation belongs with P6 compatibility work (which can start earlier); review the gameplay/presentation field boundary before broad localized-card rollout. D3 catalog/fallback plumbing is unaffected. The file-format, hash and fixture implementation is future work, not a completed Phase 0 engine change.

## D6 accepted target and pressure policy — 2026-11-18

Approver: the user in this chat accepted all six D6 recommendations and explicitly accepted graceful artwork degradation to preserve the low-memory target. [Owned-image accounting](image-memory-accounting.md) measures cache, caller pixels and in-flight reservations together. The four-GiB-class Windows 10 and Windows 11 scale results were reviewed on 2026-11-19; see [reference evidence](performance-baselines.md#returned-reference-results--reviewed-2026-11-19). Retain 64 MiB provisionally. Earlier MCTS watchdog failures and initial Win11 GDI growth remain final-review findings. This is not evidence of an enforced bound or complete P4 validation.

`LocalCardArtwork.DecodedCacheLimit` currently caps cached decoded bitmaps at **16 MiB**. Caller-owned clones and in-flight decoding/scaling are now counted but are not constrained by that cap, so there is **no enforced total image-memory budget today**. Compressed artwork, native codec/graphics overhead and process private bytes are separate measurements.

Older battlefield planning proposed a 64 MiB decoded cache and about 128 MiB for visual assets overall; those were provisional targets, not the implemented limits. They do not replace the current 16 MiB cap.

Accepted decisions:

1. One shared **64 MiB target for accounted artwork pixels/reservations per client instance**, across the live match, replays, inspectors and any retiring providers/work. The **16 MiB cache cap is inside it**, not additional. Native codec/graphics overhead and non-artwork application memory are separate process-level measurements.
2. Start with the same target on all supported machines; do not automatically allocate more because a machine has more RAM. Revisit using reference evidence; any changed product target needs a recorded revision.
3. Reserve full required source/destination/clone capacity before allocating. Evict eligible LRU cache entries first; let consumers release images they no longer need; defer nonessential work or return an observable budget-unavailable result if it still cannot fit. A provider never disposes another consumer's live image or silently oversubscribes the ceiling.
4. Graceful artwork degradation is explicitly accepted. Prioritize visible artwork over speculative loads; lower-resolution/text placeholders or reduced-detail enlarged previews are acceptable. Card names/rules text, accessible decisions and input responsiveness remain available. Artwork pressure is a presentation limitation, not a match/engine failure.
5. Retain the four-million-source-pixel limit and serialized decoder. The maximum source-plus-destination reservation can consume 45.78 MiB; not every combination of retained callers and a new large source must be admitted. Do not automatically raise the target to make a request fit.
6. P0 chooses the provisional target/policy and integrates hardware evidence. P4 implements atomic shared-budget enforcement and proves pressure/cancellation/cleanup behavior. Current requests have fixed sizes; future device-pixel bucket selection needs additional high-DPI budget tests. Native/runtime headroom and the four-GiB reference remain validation work.

Codex owns implementation and evidence; User owns product acceptance and any target revision. No cache constant, runtime limit, renderer behavior or image-request limit changes in this documentation task. No renewed approval is needed to implement the accepted policy within its roadmap phase.

## Ownership and decision review — 2026-11-18

The ownership gap is resolved by the user's explicit engineering/product split. Engineering work already authorized by the roadmap can continue without repeatedly requesting the same product approval. New product/release choices remain the user's responsibility. No engineering calendar, staffing allocation or deadline commitment is inferred from ownership.

Working capacity assumption: one sequential Codex engineering/verification workstream, with the separate C1 content team running in parallel under user coordination. Review that assumption if actual staffing/concurrency changes. Existing sizes and effort ranges remain estimates, not dates.

| Item | Recorded disposition | Accountable owner | Review checkpoint |
|---|---|---|---|
| D6 aggregate image budget | Accepted provisional shared 64 MiB target and degradation policy; not an enforced guarantee | Codex implements/analyzes; User accepts/revises product target | Integrate reference/DPI results for P0; prove shared enforcement/pressure and DPI buckets in P4 |
| D5 final installer/data-directory design | Existing deferral retained; internal test ZIP does not choose the final distribution model | User decides; Codex implements | P6 entry and before external distribution |
| D5 art licensing/replacement | Accepted internal-stand-in policy retained | User | Before public distribution; no release with unlicensed stand-in art |
| D12 All moves | Proposal retained; no new product decision made in this review | User, supported by Codex evidence | P4 playtest |
| D1 mobile technology / second client | Existing deferral retained | User authorizes need; Codex evaluates engineering | When a real second client is requested |
| D8 archival replay / post-game reveal | Existing deferral retained; no longevity promise | User | When a concrete archival/sharing/reveal need is proposed |
| D15 language-specific artwork | Existing deferral retained; C1 text work does not activate it | User | When localized artwork is available and proposed for integration |
| D3 legacy A1 Spanish audit | User's explicit deferral retained | User schedules; Codex audits only when requested | When that content is scheduled for integration |
| D3 C1 inventory, glossary and individual translation reviewers | Parallel content task; not a P0 gate | User coordinates/nominates the separate team/reviewers | Before accepting the first C1 Spanish batch |
| D3 later `ja` / `it` / `de` batches | Deferred; order not selected | User prioritizes; Codex integrates | After the first Spanish C1 batch review |
| D9/D10/D11/D13 settled technical boundaries | Closed dispositions below retained; no new implementation claimed | Codex | Recheck relevant boundaries during P2a/P2b and reopen explicitly if requirements change |

Review result, updated after D6 approval: all P0 product directions have approval evidence or explicit deferral and accountable owners. D6's provisional target/policy is accepted and initial reference evidence integrated; P4 pressure/future-DPI validation and enforcement remain. D12 and future-scope deferrals do not block P0. Production implementation still follows its assigned phase. No phase is advanced or marked Done by policy acceptance.

P0 engineering exit, recorded 2026-11-21 (product/release acceptance remains with User):

1. Reference-machine/DPI and scoped system-motion evidence were reviewed on 2026-11-19. LIF-7/LIF-14 exceptions are retired; broad manual templates remain incomplete. Initial results support retaining the accepted provisional 64 MiB target, with no new product revision proposed. P4 enforcement and pressure/future-DPI-bucket validation remain separate.
2. Returned reference diagnostics reproduce collection-sensitive mixed-DPI GDI growth with collectible dialogs and an 18.86-second low-memory MCTS End turn wait. Codex closes the P0 investigations, retaining natural cleanup/native-pressure verification in P4 and responsiveness/cancellation/read/lock-scope work in P2b. Diagnostic completion does not erase the original failures, establish a blanket no-leak guarantee or accept that latency as a player-facing target. See [exit evidence](performance-baselines.md#reference-follow-up-disposition-and-p0-exit--2026-11-21).
3. Current source/config snapshot matches the previously verified build (2,241 portable passes, zero-warning Release builds, Windows All/profile and package checks); the additional returned Win11 All passed. Record P0 Done with the focused docs/architecture/coverage check after that transition. Later phases remain Not started. User retains product/release acceptance; the third comparison machine is optional for this initial baseline.

The 45 adoption-baseline exceptions remain verification gaps, not implementation credit. No P0 implementation exception remains. Codex owns their review/remediation. Their **2026-12-01 or earlier phase deadline** remains unchanged; this ownership review neither extends exceptions nor regenerates a baseline. Review at phase entry and before the existing deadline. Unfinished manual templates remain uncredited.

## P2a/P2b implementation and release review — 2026-11-25

User authorized review of the merged implementation and evidence. P2a is now Done alongside P2b. [Merged-main CI](https://github.com/Almosttall13/Pocket-Engine/actions/runs/45668105672) passed Ubuntu and Windows, including native client integration, for `0e226aa40d643390ae906bf53e43b62e2fc9ea38`. D16's production agent/session split and D18's production journal are Verified for their assigned scope; packaged diagnostic export remains P6. The [P2a review](phase2a-exit-review.md) maps every exit requirement to implementation/assertions and explains the final shutdown evidence that supersedes the interim policy.

The earlier dated P0/P1/P2 milestones retain their original status/evidence context. Their statements that 45 adoption exceptions remain, hosted CI is pending or production integration is future work are historical: no active exception remains as of this review. Four obligations remain explicitly scheduled for P3/P4/P6, with phase-entry enforcement rather than implementation credit. The [post-P2b checklist review](post-phase2b-release-review.md) records incomplete manual checks and future release work. No new product decision is required before P3; D12 remains due at the P4 playtest, and D5 packaging/art decisions remain due at P6/before public distribution. Product/release approval stays with User.

## Closed or deferred

| ID | Was | Disposition |
|---|---|---|
| D1 | Future mobile technology | **Deferred** and removed from the roadmap; revisit only with a real second client |
| D8 | Post-game replay reveal | **Deferred** with archival replay (MFL-15) |
| D9 | State publication model | **Closed:** the code already reads snapshot and events together; contract 3 §8 adopts that |
| D10 | Engine fault guarantees | **Closed:** engine faults are read-only/terminal by design (`EngineFault`) |
| D11 | Event delivery semantics | **Closed:** cursor is the engine sequence number; delivery guarantees gated on a remote consumer |
| D13 | Presentation serialization scope | **Closed:** serializable for tests and diagnostics; not a save format |
| D15 | Culture-specific artwork | **Deferred** until localized art exists |

## Required fields on acceptance

Identifier, date, owner and approvers, context, options, selected option, rationale, consequences, affected contracts, tasks, verification evidence, superseded-by.
