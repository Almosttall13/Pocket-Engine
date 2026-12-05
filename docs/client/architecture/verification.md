# Verification: Requirement IDs and the Check That Enforces Them

**Migration disposition — 2026-12-04:** retain legacy IDs/results as dated scope. D19/D20 move new client acceptance to the [Windows/Android roadmap](../roadmap/cross-platform-client-roadmap.md); UIA/Narrator/full-keyboard and CJK walkthroughs are not first-slice gates. Portable authority/privacy/resource invariants remain; new target checks require their own executed evidence. Never mark an old manual row completed merely because its feature is deferred.

The active roadmap defines A0–A5 success criteria and required evidence. These are separate from the P0–P6 statuses consumed by the legacy coverage checker below. Do not rename that table or mark legacy IDs/manual rows passed to represent Avalonia progress. For a new phase exit, review its executed tests, target walkthroughs and artifacts together; coverage-name presence alone is insufficient. A1's Android setup-screen launch/resume proves host behavior, while live-session lifecycle remains A4 and reference performance/CI/owner acceptance remains A5.


The second draft proposed a hand-maintained matrix. A hand-written table drifts. This repository already solves the same problem for docs (`DocsTests` checks that facts a page repeats still match the code), so use the same pattern.

## Rules

1. Every normative requirement in the contracts has an ID: `APP-n`, `OFR-n`, `SES-n`, `INT-n`, `PRS-n`, `IMG-n`, `MFL-n`, `LIF-n`.
2. **Tags.**
   - `[now]`: true of the code today. A requirement that is not true today is mis-tagged and is re-tagged `[next Pn]` by a reviewed edit to the contract (the revision 2 audit corrected INT-8, SES-20, LIF-8 and PRS-4).
   - `[next Pn]`: to be made true in roadmap phase `Pn` (`P0`, `P1a`, `P1b`, `P2a`, `P2b`, `P3`, `P4`, `P5`, `P6`). It may name engine or localization work after a comma, for example `[next P3, E1]`.
   - `[gated <decision>]`: applies only after the named decision is accepted.
3. A requirement is **covered** if one of these is true:
   - **Automated:** a test name or its group contains the ID (for example `[session] SES-3 stale token rejected without mutation`). The repo's runner already lists tests as `[group] name`.
   - **Manual:** the ID appears in `docs/client/architecture/manual-checks.md` with owner, environment, steps, expected result and evidence location.
   - **Exception:** the ID appears in `docs/client/architecture/verification-exceptions.md` with a rationale, an owner and a review date.
4. **When coverage is mandatory.** `[gated]` is exempt until its gate decision is accepted. A `[next Pn]` requirement becomes mandatory when phase `Pn` is `Started` in the roadmap's phase status table, and a phase cannot be marked `Done` while a requirement tagged for it is uncovered.
5. **Adoption baseline.** The first time the check is adopted, an explicit one-time generation command writes every uncovered `[now]` ID to `verification-exceptions.md` with the reason "adoption baseline", a named owner and a review date no later than the end of Phase 2b. Normal test runs never write or expand this list. The checker enforces the review date and rejects remaining adoption exceptions when P2b is Done. New uncovered IDs and expired exceptions fail. Temporary exceptions for unfinished P0 implementation are explicit separate rows and must be retired before P0 is Done.
6. **Re-tagging.** Moving a requirement between tags is an edit to the contract, reviewed like any other, and is recorded in [CHANGES.md](CHANGES.md).

Staged implementation exceptions use the reason prefix `Pn implementation pending`, a named owner and a concrete review date. They must retire before that phase is Done, even if their review date is later; the coverage checker enforces this for every roadmap phase. They cannot reopen or regenerate the retired adoption baseline. P3's initial INT-7 affected-field gap was repaired, but repeated review found canceled drafts can return during rendering. INT-7/INT-8's restored original exceptions were retired only after the retained cancellation/render regression and expanded native checks passed. Formal re-review then found P3-EXIT-3: INT-8's restored original exception was retired after the explicit lifecycle repair and retained native/controller regression checks passed. Final formal re-review verifies all assigned P3 requirements; P3 is Done on local evidence and hosted CI is unavailable/deferred. Passing narrower tests or catalog names alone does not establish the whole invariant.

## The check (`ClientContractCoverageTests`)

A portable test that:

- Extracts all IDs and tags from `docs/client/architecture/contracts/*.md` (pattern `\*\*((APP|OFR|SES|INT|PRS|IMG|MFL|LIF)-\d+) \[(now|next P\d[ab]?(, [^\]]+)?|gated[^\]]*)\]\*\*` at the start of a requirement line).
- Reads the phase status table from the roadmap.
- Collects IDs referenced in test names (the runner's `--list` output), `manual-checks.md` and `verification-exceptions.md`.
- Fails for: a `[now]` ID that is uncovered and has no exception; a `[next Pn]` ID uncovered while `Pn` is `Started`; a phase marked `Done` with uncovered IDs; an exception past its review date; a duplicated ID; and an ID referenced by a test but not defined in a contract (a typo or a deleted requirement).
- Warns on an exception for an ID that is now covered.

Do not mark a requirement covered because a similar test exists; the test must exercise the stated invariant. Reviewers check that during review of the test, not in the matrix.

## Running the check and adoption

Run the portable verification groups from the repository root:

```text
dotnet run -c Release --project src/PocketEngine.Tests -- --filter "[docs]" --filter "[app-architecture]" --filter "[client-contract-coverage]"
```

Automated coverage uses `TestRunner.RegisteredNames`, the same complete portable name catalog printed by `--list`, regardless of the current test filter, plus the shared Windows `QuickFixCatalog.Names`. The catalog is linked as platform-neutral source into the portable runner and supplies the exact names executed by the Windows workflow suite; CI must run both suites. It is not a source-code substring scan or a second manually maintained list of test names. The shared catalog also names the full-suite ownership/provider-cancellation, handoff, optional-artwork, unsupported-schema and preference-purity checks. Each name is emitted only after its assertions execute. Other Windows checks remain uncredited until explicitly cataloged or mapped to completed evidence. Manual rows count only with all required fields filled in; template rows are reported as warnings. Gate decisions are read from the live and closed/deferred tables in `decision-register.md`, and every named decision in a multi-decision gate must be accepted.

Focused Windows checks (run on Windows): `dotnet run -c Release --project src/PocketEngine.Client.Tests -- --quick-fixes`. This includes the four new quick-fix checks and the existing lifecycle workflows. The default Windows suite includes these checks as well. LIF-7 combines these automated checks with the real-machine preference report in MC-11; fake notifications alone do not replace manual evidence. Broad MC-5 remains incomplete.

The initial baseline was generated on 2026-11-17 with owner `Codex (bootstrap)` and review date `2026-12-01`. This PowerShell command documents the one-time operation; it intentionally fails if the generated baseline already exists:

```powershell
$env:POCKET_UPDATE_CLIENT_BASELINE = '1'
$env:POCKET_CLIENT_BASELINE_OWNER = 'Codex (bootstrap)'
$env:POCKET_CLIENT_BASELINE_REVIEW_BY = '2026-12-01'
try {
    dotnet run -c Release --project src/PocketEngine.Tests -- --filter 'client contracts have real coverage'
} finally {
    Remove-Item Env:POCKET_UPDATE_CLIENT_BASELINE, Env:POCKET_CLIENT_BASELINE_OWNER, Env:POCKET_CLIENT_BASELINE_REVIEW_BY
}
```

As tests or actual manual evidence are added, remove the corresponding exception in a reviewed edit. A warning identifies redundant exceptions; expiration remains an error. Do not regenerate the baseline to accommodate new requirements.

Exception dates use the UTC calendar so the same checkout has consistent results on Windows and Linux CI. A review date is inclusive; an exception fails the following day, or at its enforced phase-completion deadline if earlier.

## Priority set for Phases 0 to 2b

To keep early effort on the requirements that unblock the rest, the priority set is the `[next]` requirements tagged P0, P1a, P1b, P2a and P2b (listed under each phase in the roadmap), plus these nine `[now]` requirements that later work depends on: APP-1, APP-3, APP-5, OFR-1, OFR-9, PRS-2, PRS-16, SES-5, SES-15. The other requirements are tied to Phases 3 to 6 or covered through the adoption baseline. Derive counts from the contracts rather than maintaining duplicate totals here.

## Where tests live

| Concern | Location | Runs on |
|---|---|---|
| Engine offers, dry runs, agents, faults | `PocketEngine.Tests` | Linux and Windows |
| Session, controller, interaction model, projection, match files, architecture rules, coverage check | `PocketEngine.Tests` (new groups `app-*`) | Linux and Windows |
| Rendering, UI Automation, DPI, image ownership, focus, workflows | `PocketEngine.Client.Tests` | Windows |
| Performance profile | `PocketEngine.Client.Tests --battlefield-profile` | Named Windows hardware |
| Manual acceptance | `manual-checks.md` | Supported Windows configurations |

Put portable tests in the existing runner instead of a new project; it already discovers `...Tests` classes by reflection.

## Starter mapping (to be completed with real test names)

| Requirement | Intended verification |
|---|---|
| APP-1 to APP-3 | AppArchitectureTests project/source checks; PresentationBoundaryTests assembly references, project references and exported property types |
| APP-4 | PresentationBoundaryTests shrinking Client file/namespace allow-list, including Util instrumentation; allowances removed automatically when P3 starts |
| APP-6 | Portable host test playing a scripted match |
| APP-8 | ControllerHostTests: worker/delayed completion affinity, busy/close interleaving, command-fault recovery and invalid host contexts |
| OFR-13 | ControllerHostTests: exact enum/table coverage for immutable App DecisionTreatments |
| OFR-1 | Existing generator/admission parity (`GameDriver` strictness plus a fixture sweep) |
| OFR-5, OFR-6, OFR-8 | ResponseValidationTests: bounded combinatorial offer/choice fixture, all eight choice kinds, opening state/RNG/event purity, admission agreement and culture-independent typed data |
| OFR-11, OFR-12 | PreparedAgentPortTests and MctsPreparedTests: detached input, owner/epoch/single-use/disposal checks and cancellation/deadlines. SessionConcurrencyTests: real production MCTS iteration, concurrent private reads and cancellation without submission. SessionDriverParityTests: session-owned live loop matches the synchronous driver |
| SES-1, SES-2, SES-3 | SessionIdentityTests: concurrent unique allocation, fresh restore identity, token JSON/value equality, decision/viewer transitions, stale/foreign/wrong-viewer/default/consumed rejection without state/event/recording mutation, concurrent duplicate admission; ControllerHostTests: copied tokens/current offers and replacement collision; native choice routes preserve drafts for copied equal tokens |
| SES-8, SES-9, SES-11, SES-12 | SessionConcurrencyTests: reads/captures during a held agent, read/mutation streams in both directions, distinct close/replacement/budget/read reasons, late noncooperative proposal rejection, joined resource ownership and admitted-action no-rollback. SessionDriverParityTests: heuristic/default/prior-MCTS recording and RNG parity. Functional watchdogs do not establish SES-10 timing acceptance |
| SES-13 | Close during MCTS within bound |
| SES-14, SES-16, SES-20 | PublicationTests: session revisions/cursors, duplicate/out-of-order/foreign/viewer/generation/token rejection and owner-thread enforcement; ControllerHostTests: delayed reads within a scope/across replacement, obsolete candidate preparation and close invalidation; native PublicationWindowChecks: cancellation-ignoring artwork, same-key replacement, replay-generation and disposal release |
| SES-24 | SubmissionJournalTests: production human/Heuristic/MCTS parity, restored prefix, setup/pending-choice/resolution/invariant faults, exact token/outcome capture, repeated diagnostic export and isolation from match/replay files |
| LIF-8, LIF-10 | SessionLifetimeTests: held raw work, admission cap, late candidate construction, idempotent disposal, typed/disposal/reporter faults; ControllerHostTests: replacement during held read and close during preparation; default Windows lifecycle/detached checks cover private-view invalidation and observed cleanup |
| SES-4, SES-21, SES-22, SES-23, SES-26 | SessionOutcomeTests: mandatory typed interface, Closing/Disposed, incomplete/stale/illegal refusals, safe pre-submission agent error/cancel/timeout, actual engine fault, ambiguous submission and invalid read cases; ControllerHostTests: explicit agent recovery and safe correlated messages; native OutcomeWindowChecks: retry/save/input behavior |
| SES-18, PRS-17 | ControllerHostTests: failed initial projection, staged history/cursor rollback, explicit read-only recovery, handoff privacy; native OutcomeWindowChecks: visible stale label, disabled gameplay and recovery without engine advance |
| INT-1, INT-3, INT-4, INT-6 to INT-11, PRS-4 | InteractionModelTests: token/generation transitions, ignored-input guidance, duplicate guards, engine-controlled availability, refusal retention and rendering ownership; native MatchWindowChecks exercise click/key/drop, re-render retention and stale/handoff clearing |
| SES-6 | ResponseValidationTests: no public raw-action submission, pure token-scoped validation and final typed response revalidation |
| INT-17 | Workflow tests locate controls by `AutomationId` |
| PRS-1 | PresentationBoundaryTests engine-free, platform-neutral assembly/API check |
| PRS-7, PRS-8 | PresentationBoundaryTests explicit enum mappings, replacement of action flags and response round-trip preserving IDs, order, quantities and malformed fields for engine admission |
| PRS-9, PRS-12 | PresentationBoundaryTests English template argument validation, message JSON round-trip, explicit/ambient culture independence, redacted history and engine sequence/publication revision identity |
| PRS-15 | Leakage tests across surfaces; P1b message serialization adds a redacted-history regression check, not complete surface coverage |
| IMG-3, IMG-5, IMG-11 | Disposal count; stale completion; stress test |
| MFL-3, MFL-4 | Oversize and out-of-range file fixtures |
| LIF-9 | Shutdown order and bound |
