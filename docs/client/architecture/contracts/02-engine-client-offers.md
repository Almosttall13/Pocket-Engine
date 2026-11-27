# 2. Engine–Client Offers and Responses Contract

**Status:** Approved working baseline, 2026-11-17; implementation and remaining decisions stay phased
**Owner:** Engine team; application team is a required reviewer
**Consumers:** Windows client, CLI, agents, replay tooling
**Related:** Session (3), Interaction (4), Presentation (5)

## 1. Governing rule

The engine decides what is legal. A consumer **selects an offered action** or **composes a response to an engine-specified request**, and the engine validates it. The consumer never builds an action from card metadata and never decides legality.

Two things the second draft blurred:

- **Actions** are engine offers (`GenerateLegalActions`). The consumer picks one.
- **Responses** (`SubmitChoiceAction` with a `ChoiceResponse`, opening placement, and the `ChoiceData` an action may carry) are composed by the consumer against a spec the engine publishes (`PendingChoiceView`: kind, candidates, min/max, `Cardinality`). The engine's own agent contract already works this way: the generator does not enumerate multi-select combinations, and a caller "can always construct a ChoiceResponse directly". The rule is therefore *validity is the engine's call*, not *the consumer never creates a response object*.

## 2. Vocabulary

| Term | Meaning |
|---|---|
| Decision state | The engine is waiting for a seat: setup, pending choice, or an action turn |
| Offer | One legal action in an action turn |
| Request / spec | A pending choice or setup request with its constraints |
| Response | The consumer's typed answer to a request |
| Dry run | Side-effect-free validation of an action or draft response |
| Refusal | Structured rejection with a stable code |

## 3. Offers

**OFR-1 [now]** Every generated offer is admitted, and the canonical offers supported by the generator are complete and duplicate-free for the current decision. Completeness is over documented offer families and their canonical variants, not every concrete admissible action payload. Retreat uses one canonical Energy payment per destination; choice-bearing variants and combinatorial responses are composed against an engine spec rather than fully enumerated. Setup remains a typed response. Tests verify offer/admission parity and each family's documented coverage. Tool offers include one admitted (Tool, own Pokémon) pair each under OFR-3; this wording does not authorize client-side legality.
**OFR-2 [next P3]** An offer has an opaque, deterministic `ActionId`, not a list index. The same logical state, viewer and engine version produce the same IDs. It is not a persistence identity.
**OFR-3 [next P3, E1]** Tool attachment is offered once per eligible (Tool, Pokémon) pair, as retreat already is per bench card. This retires `AttachToolIntent` and the projector's `ToolTargets` (which duplicates `toolsPerPokemon` logic).
**OFR-4 [now]** Offer enumeration, dry runs and why-not queries do not mutate state, consume randomness or emit events.
**OFR-5 [next P3]** Combinatorial targets use one offer followed by a pending choice. Do not enumerate Cartesian products.

**Interim ActionId.** Until the engine owns IDs, `App` MAY derive an `ActionId` from the canonical `ActionJson` form of the action, unique within the decision's `DecisionToken` (SES-2). The token already scopes the ID to one decision, so no state fingerprint is needed. Intents carry the `ActionId`; the session resolves it back to the offer it issued. This removes position-based identity (T3) without waiting on an engine change, and is replaced by an engine-issued value later without client change.

P3 first slice (2026-11-25): `ActionIdentity` hashes the canonical engine action JSON with SHA-256; `ActionId` is an opaque Presentation value and never a persistence identity. Player click/key/drop intents carry that value. The production session resolves it against its retained issued decision under the command gate and revalidates the decision token before admission. Reads copy decision/action collections so callers cannot rewrite the issued set. The detached lifetime adapter retains ownership of the complete offer submission. Tool enumeration expands only single targets; admission handles ownership/capacity, and the projector copies the offered target rather than computing Tool slots. Untargeted legacy Tool submissions remain admitted under existing engine semantics for tools/recordings; they are no longer the client offer route. The 2026-11-26 response/model slice adds E3/E5 and removes raw-action submission from the public player session API.

## 4. Dry runs and why-not

The engine already provides `WouldAdmit(action, out reason)` and `TryPerformAction`, so action dry runs exist as strings.

**OFR-6 [next P3, E3]** Add a dry run for every response kind, including opening placement and `ChoiceResponse` drafts, that returns `Incomplete`, `Illegal` or `Ok`, plus a stable code and typed arguments. It does not advance randomness or mutate state. This replaces the client's own cardinality and allocation checks (`ChoiceEditor` bounds checks and `Multisets.NormalizeAllocation`), which are the larger duplication of engine rules in the client.
**OFR-7 [next P4, E4]** A why-not query for an action kind or card explains unavailability with a reason code and typed arguments. It is viewer-scoped. The CLI already shows `WouldAdmit` reasons; this makes them structured.
**OFR-8 [next P3, E5]** Refusals carry a stable code (the golden refusal log already pins codes), a category (`Incomplete` or `Illegal`) and typed arguments, and contain no localized text. English message text MAY remain in the engine as a diagnostic string; the client does not parse it.

E3/E5 implementation (2026-11-26): `RulesEngine.DryRun(viewer, draft)` uses admission without applying effects. `ChoiceResolver.DryRun` and opening admission classify missing/underfilled answers as Incomplete and invalid candidates, overflow, duplicate IDs or unsatisfiable allocation constraints as Illegal. `ActionValidation` contains only status, stable code and immutable typed arguments. Legacy `Refusal.Message`/`ToString()` remain diagnostic compatibility text; App consumes `Refusal.Validation`, never parses prose, and maps unknown codes to generic localizable guidance while retaining protocol data. Existing diagnostic golden strings/codes are preserved. Final submission runs admission again under the session gate. One multi-target offer followed by a bounded pending choice is covered without enumerating target products.

## 5. Viewer scope

**OFR-9 [now]** Views, offers, specs, dry-run results and refusals are generated for a named viewer (`ViewFor`, `GenerateLegalActions(playerId)`) and MUST NOT carry hidden identities or counts the viewer may not know. Consumers are not expected to redact engine output.
**OFR-10 [next P5]** Developer inspection (full state, RNG position) is a separate API, not reachable through the player-facing session interface.

## 6. Agent API (new)

The second draft said agents "return proposals" and need "cancellation or a time budget". The code shows the actual constraint:

- `GameDriver.StepAsync` already decides before it mutates, so a cancelled or failed agent leaves the game untouched.
- But `IAgent` is synchronous; `AsAsync` completes inline, so no cancellation token reaches `MctsAgent`.
- `MctsAgent` samples the live engine through `Determinizer.Sample` inside `DecideAction`, and `RulesEngine` deliberately throws when read from another thread while it changes.

**OFR-11 [next P2b, E7]** Provide a two-phase, cancellable agent API:

1. `Prepare(snapshot)`: runs under the session lock; takes the legal list and whatever it needs from the engine (for MCTS, the forked samples, which `MctsAgent` already draws on one thread first).
2. `DecideAsync(prepared, CancellationToken)`: runs outside the lock on the prepared data only. Honours the token and `MctsOptions.TimeBudget`. Never touches the live engine.
3. The session then re-validates the decision token and applies the result under the lock.

Implementation follow-up (2026-11-23): `ITwoPhaseAgent`/`IPreparedAgentDecision` now expose the shared owned-input port. `MctsAgent` implements it natively; `AsTwoPhase` adapts bounded cheap agents constructed without a live action generator, using detached snapshot/offer copies. The production session performs prepare/decide/revalidate/apply itself; `GameDriver` retains its synchronous/async compatibility paths. Owned-handle, cancellation, source-state isolation and exact driver-recording parity tests cover this migration. Full reference-hardware and bounded UI shutdown acceptance remain P2b work.

**Spike first.** D16 (the API shape) is prototyped against `MctsAgent` in Phase 0, before this requirement is fixed. The prototype replaces the size estimate for E7.

**OFR-12 [next P2b]** The session, not `GameDriver`, owns the turn loop for live play. `GameDriver` remains the loop for tests, the CLI and simulation. Sharing the decide-then-apply order keeps replay determinism.

## 7. Decision coverage

Second draft required a published, versioned "decision catalog" (E6). That is a second source of truth with one consumer.

**OFR-13 [next P1a]** Instead: client handling is declared per `ChoiceKind` and per `DecisionKind` in a table in `App`, and a test fails if an enum member has no declared treatment (dedicated renderer, generic renderer, or safe-unsupported). The existing client test already iterates `Enum.GetValues<ChoiceKind>()`; P1a establishes the App table and portable coverage test without replacing renderers. Phase 5 improves their UX. Publish a machine-readable catalog only when a second non-.NET consumer exists **[gated]**.
**OFR-14 [now]** An unknown or malformed request is never submitted speculatively. The client disables interaction for it, says so, and keeps the session inspectable.

P1a declares all current members explicitly in `PocketEngine.App.DecisionTreatments`: Setup and Action have dedicated treatments; PendingChoice uses the generic ChoiceEditor dispatch; all eight current ChoiceKinds declare their existing generic primitives. The tables are immutable, do not derive entries automatically from enum values, and the portable OFR-13 test compares exact enum/table sets and requires a treatment/renderer description. Adding an enum member therefore requires a deliberate declaration. Existing Windows renderers and per-kind workflow checks are preserved; there is no new wire catalog or P5 UX replacement.

## 8. Engine work, sized

| ID | Work | Size (estimate) | Needed by |
|---|---|---|---|
| E1 | Per-target Tool offers | Small; generator already expands retreat | Phase 3 |
| E2 | Engine-owned `ActionId` | Small–medium; interim App bridge exists | After Phase 3 |
| E3 | Response dry runs, incomplete/illegal | Medium | Phase 3 |
| E4 | Structured why-not | Small–medium | Phase 4 |
| E5 | Typed refusal arguments | Small if codes exist | Phase 3 |
| E7 | Two-phase cancellable agents | P0 MCTS prototype validated. Remaining engine/API hardening 2–4 engineer-days; session/read migration 4–7 and Windows lifecycle coverage 3–5 more (P2b total 9–16). See [D16 spike report](../d16-cancellable-agent-spike.md); estimates exclude P2a | Phase 2b |
| E8 | Read-only diagnostic export allowed on a faulted engine, retaining successful prefix plus separately identified failing submission | Not needed by the validated [D18 journal-first design](../d18-fault-capture-spike.md). Conditional fallback only if a later journal blocker is established; exporting the existing recorder alone loses the failing action | Conditional; no current implementation work |
| L1 | Localizable prompts/option labels in effect data | Large; touches card data | Broad migration gated on specified D3 content batches; catalog/fallback plumbing is approved |

Sizes are estimates for planning, to be replaced by the engine team's.

## 9. Required tests

Engine: offer determinism, completeness against admission, purity, viewer visibility, dry-run purity and the incomplete/illegal split, refusal immutability, agent cancellation leaves the game unchanged.
Client/app: parity between the client's offered set and `GenerateLegalActions` for fixtures, no client use of engine action construction (APP-4), declared treatment for every `ChoiceKind`.

## 10. Open items

Whether opening placement becomes an offer or stays a typed response (keep current semantics until the engine team decides). Exact limits on offer counts, from measured card cases.
