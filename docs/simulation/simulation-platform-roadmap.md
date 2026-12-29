# Simulation Platform and AI Roadmap

*Status: **scope approved** (decisions below recorded 2026-11-10); no phase started. Written 2026-11-10 against `main` + `codex/playable-client-phase-3` (commit `60aa89b`). Nothing in this page is built; "today" below describes the code as read.*

## Goal

Turn the existing search player and arena into a **simulation platform** that can (1) run many agents and decks against each other reproducibly, (2) show *why* the search plays what it plays, and (3) measure, with stated confidence, whether a change to the AI or to a deck made things better. On top of that platform, improve the search player's decision quality and add deck-aware evaluation.

The platform and the AI work are one milestone because the second cannot be done honestly without the first: a settings change needs several hundred games to show (`agents-and-replay.md`), and today there is no way to run, resume, aggregate or compare that many games.

This work stays inside the existing contracts: the engine is the only authority on legality, agents see only a `GameView`, searches see only a `Determinizer`'s samples, and the repo keeps **zero third-party packages**.

## What exists today (as read from the code)

| Piece | State |
|---|---|
| `MctsSearch` (167 lines) | UCT over a transposition table. A new edge is picked **uniformly at random** among untried legal actions; once all are tried, UCB1 with no prior. Values on edges for whoever chose the action. |
| `MctsAgent` (95 lines) | Samples `Determinizations` (8) games, one tree each, adds root counts, plays the most visited action. Opening placement is `HeuristicAgent`'s (`basics[0]` as Active). |
| Rollouts | `HeuristicAgent` for both sides; pending choices are answered **uniformly at random**. Cut at `RolloutDepth` (40) decisions, then judged by `MctsEvaluation`. |
| `MctsEvaluation` (38 lines) | `sigmoid(2.5·pointsLead + 1.0·(HP diff)/300 + 0.04·(Energy count diff))`. No notion of knock-out value (ex = 2 points, Mega ex = 3), attack readiness, Weakness, Bench development, hand, or status. |
| `ActionGenerator` | `candidates ∩ Admit`. Names no choice-bearing variants; one canonical Retreat payment; `select` answers are the single picks plus the *first units in candidate order* at the minimum and maximum; `order` offers the given order and its reverse; `distribute` offers one fill-in-order allocation. |
| `MctsArena` / `arena` CLI | Challenger vs one opponent over paired games (same seed, seats swapped), Wilson interval. Prints one line. No per-game record, no resume, no per-deck or per-matchup breakdown. |
| Decks | 6 pre-constructed C1 decks in `data/decks/` (20 cards each). |
| Measured | Default MCTS (200 iterations, heuristic rollouts) scores about 59-66% vs `HeuristicAgent` over 50-100 games (interval ±10-13 points). Doubling to 400 iterations did not measurably help; the transposition table did not measurably help. |

### Findings that shape the plan

1. **The arena plays 3 of the 15 possible deck pairings.** Game `k` uses decks `s mod 6` and `(5s+1) mod 6`, which for 6 decks is always one of three fixed pairs, in both orders, and never a mirror match. Every number in `agents-and-replay.md` is therefore a result over three matchups. The tournament runner must schedule matchups explicitly.
2. **Each tree gets about 25 iterations** (200 iterations ÷ 8 determinizations), and the first iterations of every tree are spent giving each root action its first, random expansion (an expansion ends the descent). With roughly 10 or more legal actions at a typical root, a large share of the budget is "try everything once", and the tree is barely deeper than one move. This would explain why doubling iterations did not help. **This is a hypothesis; Phase 1 telemetry exists to confirm or kill it before any search change is made.**
3. **The search is not told what the heuristic already knows.** The same priority list that makes rollouts good is not used to order or weight the tree.
4. **Pending choices are answered at random in rollouts and canonically in the tree.** "Which Energy to discard", "which cards to take" and "which Pokémon to heal" are decided by candidate order or a coin.
5. **The evaluation cannot see what wins games**: that a Pokémon is worth 2-3 points when knocked out, that an attacker is one Energy from attacking, or that the opponent's Active can knock out mine next turn.
6. **Games are slow** (about 8 s per 200-iteration game on 2 cores; 100 games took 14 minutes). Strength experiments need early stopping and cheap proxies, not just more machines.

## Scope

**In:** the simulation platform, MCTS search/evaluation/priors/action enumeration, archetype data and archetype-aware evaluation, deck evaluation from tournament results, CLI commands, tests, docs, CI wiring, difficulty presets as data.

**Out:** rules changes, new cards, nested continuations, learned neural evaluators or any ML dependency, opponent-deck inference from hidden information (see decision 7), UI work in `PocketEngine.Client` (only a preset name is exposed to the host), network play.

## Contracts this milestone must not break

- `golden/event-log.txt` and `golden/refusal-log.txt` stay **byte-identical** (`HeuristicAgent` decisions and `GenerateLegalActions` default output are part of them). Any new behaviour is opt-in; any intended golden change is a separate, reviewed commit.
- `NonInterferenceTests`, `DeterminizerTests`: nothing the search or an archetype reads may depend on hidden cards.
- Determinism: same game, seed and iteration budget give the same decision on any thread count (`MctsTests`). A tournament result is reproducible from its manifest.
- `ParallelSafetyTests`: one engine per thread; shared state is read-only.
- No new `GameState` fields (save format and fingerprint untouched). AI state lives in the agent.
- `Directory.Build.props`: warnings are errors; no packages; `tools/ci.sh` stays the gate and stays within the 30-minute CI timeout. Strength runs are **not** in the gate.

## Phases

Sizes: **S** under half a day, **M** about a day, **L** several days. Each phase is one pull request (see "Delivery").

### Phase 0: Baseline and measurement protocol (S-M) - **done** (see `simulation-baselines.md`)

- Reproduce the current numbers on this checkout with fixed seeds and record them (agent settings, seeds, games, score, interval, wall time) in `docs/simulation-baselines.md` so every later claim is relative to a committed baseline.
- Add the missing **matchup coverage** to `MctsArena` in a backwards-compatible way (an explicit matchup list; the old seed-derived pairing stays the default so existing tests and numbers do not move).
- Write the **measurement protocol** into the doc: pair design, minimum games per claim, interval reporting, what counts as an improvement.

**Exit:** a committed baseline table; a one-command reproduction; the pairing finding verified by a test. *Met: `arena --matchups all`, `ArenaMatchupTests`, `docs/simulation-baselines.md`. Baselines were measured on 1 core with 72-100 games per run, so the search-player numbers are exploratory (±11 points); Phase 1 makes the 400-game version cheap to run.*

### Phase 1: Simulation platform (L) - **done** (agent specs, schedules and seeds; runs with records, manifest and resume; reports with ratings; the sequential comparison; search telemetry; `tournament agents|plan|run|resume|status|report|compare`; see `simulation-platform.md`)

A new library **`src/PocketEngine.Simulation`** (references the engine; the engine does not reference it), mirroring the `App` / `Client` split. `MctsArena` stays as a thin wrapper so existing callers and tests keep working. See decision 1.

1. **Agent specs as data.** `AgentSpec` (`id`, `kind`: heuristic / uniform / mcts, `MctsOptions` values, optional evaluator and preset name), loaded from JSON in `data/ai/agents/`. A game's agents are built from specs, so a result names exactly what played.
2. **Schedules.** Round robin over decks, gauntlet (one agent against a field), and an explicit list of matchups. Every matchup is played as **paired games** (same seed, seats swapped), keeping the existing variance reduction. Seeds are derived from `(masterSeed, matchupId, pairIndex)`, so adding a matchup never changes another's games.
3. **Per-game records.** One JSON line per game: seeds, decks, seats, first player, winner, reason (`points`, `no_pokemon`, `turn_limit`, ...), turns, steps, final points, elapsed, and per-seat search totals. Written append-only to `sim-results/<run-id>/games.jsonl` (git-ignored).
4. **Resume and manifest.** A run is `manifest.json` (agent specs, decks, schedule, seeds, and the `SaveCompatibility` hashes of ruleset and card database) plus the games file. Re-running with the same manifest skips finished games and refuses a manifest whose hashes differ from the current build.
5. **Aggregation.** Score and Wilson interval per matchup and overall; a deck-vs-deck win matrix; agent ratings by Bradley-Terry (more stable than Elo for a fixed set, no ordering effects); first-player advantage; draw and turn-limit rate; game-length distribution. Output as markdown, CSV and JSON, written by hand (no packages).
6. **Sequential comparison.** An A/B mode for "is configuration B better than A?" using a sequential probability ratio test over paired results, so a clear win or a clear regression stops early. Fixed-sample mode remains for reports.
7. **Replay of a recorded game.** Option to keep `RecordedGame` for games that hit the step limit, faulted, or were extreme (very long, or won on the last turn), so any surprising result can be replayed (`GameReplay`) and inspected.
8. **CLI.** `tournament` (run), `tournament --resume <dir>`, `tournament report <dir>`, `compare <specA> <specB>`; `arena` keeps working.
9. **Search telemetry** (also used by Phase 2): extend `MctsSearchReport` (additive) with per-decision legal count, root visit distribution and entropy, value spread, tree depth reached, share of iterations spent on first expansions, rollout length and cutoff rate, evaluation-vs-terminal share, `Failed`, time split (sampling / tree / rollout / evaluation). A `--search-log` option writes one line per decision.

**Exit:** a 6-deck round robin runs on 2 threads, is killed and resumed to the same result as an uninterrupted run, is identical on 1 and 4 threads, and reports a matrix, ratings and intervals. Telemetry answers finding 2 with numbers. *Met: a 6-deck, 840-game round robin stopped and resumed in chunks on 1, 2 and 1 threads gave a byte-identical report to one run on 4 threads; a run of search players killed with `kill -9` and resumed gave the same records as an uninterrupted one; the telemetry confirms finding 2 (22.7% of the default search's budget goes to first visits at the root, and its trees are 0.91 actions deep on average): `simulation-baselines.md`.*

*Tests:* resume equivalence; thread-count independence; manifest mismatch refusal; schedule/seed stability when a matchup is added; aggregation against hand-computed fixtures; SPRT stopping on synthetic win rates; JSONL round trip; a tiny real tournament (4 games) in the normal suite.

### Phase 2: MCTS decision quality (L, experiment-driven)

**The rest of this phase (2b to 2f) continues in [Milestone 10](../client/roadmap/milestone-10-stronger-opponent.md), which also gives the result to the player.**

Order matters: each step is measured against the Phase 0 baseline with Phase 1's tools before the next starts. Defaults change only when a step passes the acceptance bar below; until then new behaviour is behind `MctsOptions` flags.

**2a. Action scoring and priors (M) - done and confirmed, behind flags (`simulation-confirmation-2a.md`: `mcts-200-prior-choices` scores 62.6%, 95% interval 57.9 to 67.1, over 420 games against `mcts-200`, at 1.05x the time per decision; 78.8% against the heuristic over 210). Making it the default is the maintainers' choice and is not done.**
- Extract `HeuristicAgent`'s priority list into a reusable `ActionScorer` (action + view → score and reason). `HeuristicAgent` keeps its exact decisions (goldens prove it); the scorer is a second consumer.
- Use the scores as **priors**: expand untried actions best-first instead of at random, and add a prior term to selection (PUCT-style), with first-play urgency so the root does not burn the budget on obviously poor actions. End-turn gets a low prior while useful actions remain.
- Use the same scorer for rollouts and for answering pending choices in rollouts instead of random.
- Flags: `Prior` (off / heuristic), `PriorWeight`, `FirstPlayUrgency`.

**2b. Legal-action enumeration (M).** First measure, then widen only where it pays.
- Audit how often a decision is decided by candidate order (multi-pick `select`, Energy to discard, Retreat payment, Trainer targets, `order`). Telemetry from Phase 1 gives the counts per card family.
- Add an opt-in `GenerateLegalActions(playerId, ActionDetail.Expanded)` that offers more answers for the families the audit flags (for example one answer per Energy type to discard, per target for single-target Trainers, a few distinct picks for multi-pick searches), capped at *K* by prior. The default call returns exactly what it returns now.
- The existing parity sweep (every generated action admitted; every admitted candidate generated) is extended to the expanded mode.

**2c. Evaluation (L).**
- Replace `MctsEvaluation` with an `IPositionEvaluator` and keep the current function as `LegacyEvaluator` (the baseline stays reproducible).
- New features, all computable from the searching player's own view of a sampled game: knock-out value at risk and on offer (`knockoutPoints`), points needed, remaining HP of Active and Bench separately, **attack readiness** (Energy that matches the cost, Energy still missing for the best attack, turns to attack), **threat** (can the opponent's Active knock out mine next turn, including Weakness), Bench development (evolution progress, Basics in play), hand size and playable Supporters, Special Conditions on either Active, and a Weakness matchup term.
- Weights live in `data/ai/evaluation/*.json` and are tuned **offline**: Phase 1 generates (position features, final outcome) pairs from self-play, and a small logistic fit (a C# tool in `tools/`, no packages) produces the weights. The fit is committed as data with its settings; the dataset is not.
- Also decide the rollout cutoff: end of the opponent's next turn is a more natural boundary than 40 decisions.

**2d. Search structure experiments (M).** Run as a measured grid, not as assumptions: determinizations vs iterations per tree (8×25 vs 4×50 vs 2×100), a shared tree across determinizations, tree reuse within a turn, exploration constant, rollout depth. Keep whatever wins; document what did not.

**2e. Opening placement (S).** Replace `basics[0]` as Active with an informed choice (Basic with the best attack readiness / evolution potential, Bench order). Archetype data refines it in Phase 3.

**2f. Difficulty presets (S).** `data/ai/agents/easy|medium|hard.json` as sets of `MctsOptions`, so the client host can offer them by name.

**Acceptance bar for changing a default** (decision 4): over at least 400 games across the full round robin, the new configuration scores above 50% against the current default at **equal iterations** with the lower bound of its 95% interval above 50%, does not lose at **equal wall-clock** (decision time at default within 1.5× of today), and shows no increase in `Failed` iterations or engine faults. Target for the milestone: at least 75% against `HeuristicAgent` (about 59-66% today).

**Exit:** each accepted change has a committed before/after table; telemetry confirms the budget is no longer mostly spent on first expansions; the legal-action audit is documented.

### Phase 3: Deck archetypes and deck-based evaluation (M-L)

"Deck-based evaluation" is read here in **both** senses (decision 2): evaluation that is aware of the deck being played, and evaluation *of* decks from simulation results.

**3a. Archetype data (M).** `data/archetypes/<id>.json` (with `schemas/archetype.schema.json`): `id`, `deckIds`, a role (aggro, setup, stall, ...), key attackers and evolution lines (by card name and attack), the Energy plan, preferred opening Actives and Bench order, items that matter (for example a count of Sweet Honey), and optional evaluation weight overrides. Validated at load against the card database and deck files; a test fails for an unknown card, deck, or attack. The 6 existing decks each get an archetype.

**3b. Archetype-aware evaluation and opening (M).** `ArchetypeEvaluator` wraps the base evaluator: it adds the archetype's own terms (progress along its evolution lines, readiness of its key attackers, its setup pieces) and weight overrides. It reads only the searching player's own archetype, which is known from its own deck. Archetype-guided opening and priors plug into 2e and 2a.

**3c. Deck evaluation from tournaments (M).** A `deck-report` over a round robin: matchup matrix per agent strength, deck rating (Bradley-Terry), game-length and turn-to-first-attack distributions, opening-hand health (a Basic in the opening hand, Energy-type fit), and per-card statistics from the game records (win rate when in the opening hand or played, with intervals and sample sizes). Output includes plain warnings (for example, a deck that rarely attacks before turn 4).

**3d. Validation (S).** Archetype-aware vs plain evaluation over the full round robin, same acceptance bar as Phase 2. An archetype that does not help is reported, not shipped as a default.

**Exit:** archetypes load and validate; the archetype evaluator passes or honestly fails the bar; `deck-report` produces the matrix and card statistics from one tournament directory.

### Phase 4: Gates, docs and client hook (S-M)

- `docs/simulation-platform.md` (the contract page: manifest, records, schedules, ratings, protocol, flags) and updates to `agents-and-replay.md` (new first-measurements table, pointer here); README layout and the docs list gain the new project and pages (`DocsTests` fails otherwise).
- CI: the normal gate adds only fast checks (tiny tournament, resume and thread independence, schema and archetype validation). A separate **scheduled workflow** runs a small strength regression (default config vs the committed baseline, fixed seeds) and uploads the report as an artifact; it reports, it does not gate.
- Client hook: expose the difficulty presets by name to `LocalGameSession` seat configuration, coordinated with the client roadmap's Phase 4 (no UI work here).
- Close-out: the exit-criteria checklist below is ticked in the final commit, as Milestone 3 did.

## Exit criteria

1. [ ] `tools/ci.sh` is green on Linux and Windows; goldens byte-identical.
2. [x] Baselines for the current agents are committed and reproducible (Phase 0).
3. [x] A full deck round robin runs, resumes and reproduces on any thread count (Phase 1).
4. [x] Search telemetry is available per decision and documented (Phase 1).
5. [ ] Priors, expanded enumeration and the new evaluator each have a measured before/after table; each is either the default (bar met) or documented as not adopted.
6. [ ] Archetypes exist for every shipped deck and validate at load.
7. [ ] `deck-report` produces matrix, ratings and per-card statistics.
8. [ ] Difficulty presets exist as data and the client host can name them.
9. [ ] Docs match the code (`DocsTests`); no new package dependency.

## Risks

| Risk | Mitigation |
|---|---|
| Strength gains too small to detect with affordable games | Paired seeds, SPRT early stopping, cheap-setting proxies for iteration, a full-size confirmation only for default changes. Say "no measurable change" when that is the result. |
| Refactoring `HeuristicAgent` into a scorer changes a golden | Scorer is extracted behind identical output; goldens run on every commit of that step. |
| Expanded action lists make the tree wider and worse | Opt-in, capped by prior, measured against the baseline before adoption. |
| Evaluator overfits six decks | Weights fitted on self-play from all matchups, validated on held-out seeds and on decks not used for the fit where possible. |
| Archetype data goes stale as cards change | Load-time validation against the card database; a test per archetype. |
| Long runs lost to a crash or a closed laptop | Append-only game log and resume. |
| Overlap with client work (README, docs list, `Program.cs`, host seat config) | Small PRs, new code in its own project, README/doc edits kept to a line each; rebase on the client branch before each PR. |

## Decisions

| # | Decision | Outcome |
|---|---|---|
| 1 | Project placement | **Decided:** new `src/PocketEngine.Simulation` library for runner, records and reports. Search, evaluation and priors stay in `PocketEngine/Ai/Mcts/`. |
| 2 | Meaning of "deck-based evaluation" | **Decided:** both (archetype-aware position evaluation, and deck evaluation from simulation results). |
| 3 | Base branch | **Decided:** branch from `main`. `codex/playable-client-phase-3` does not touch the areas this milestone changes. |
| 4 | Acceptance bar for changing a default | **Decided:** as proposed in Phase 2 (at least 400 games over the full round robin, lower 95% bound above 50% at equal iterations, no loss at equal wall-clock, no rise in failed iterations; milestone target of at least 75% against `HeuristicAgent`). |
| 5 | Where long simulations run | **Recommendation below; awaiting confirmation.** |
| 6 | Delivery | **Decided:** `git format-patch` series per phase plus PR text (see below). |
| 7 | Opponent modelling | Proceeding with the proposal: the determinizer keeps the known-deck-list assumption; archetypes are not used to infer a hidden opponent deck in this milestone. |
| 8 | Number of decks | Proceeding with the six existing decks; archetype and card statistics are reported with their sample sizes so thin data is visible. Tell me if more decks are coming. |
| 9 | Weight fitting language | Proceeding with C#-only tooling for the evaluator fit. |

### Decision 5: where long simulations run

Rough cost, from the measured 100 games in 14 minutes at the default 200 iterations on 2 cores: a 400-game confirmation run is about an hour on 2 cores and about 15 minutes on 8. Games parallelise cleanly (one engine per thread), and Phase 1 adds resume, so a run can be stopped and continued.

| Option | Good | Bad |
|---|---|---|
| A. Local machine only | Fastest feedback and as many cores as you own; no setup; no cost | Manual; results are not recorded anywhere unless someone commits the summary; depends on one person's machine being free |
| B. Scheduled GitHub Actions workflow | Automatic, shared, leaves a report artifact on every run; catches regressions nobody was looking for | Few cores per hosted runner, so only small samples fit (tens of games, not hundreds); long jobs are slow and noisy; the existing 30-minute job cap is for the gate and a separate workflow would need its own |
| C. Self-hosted runner or rented multi-core VM | Hundreds of games in minutes; can run the full confirmation on demand | Setup, upkeep and cost; credentials and security of a self-hosted runner on a repo that takes pull requests |

**Recommendation: A plus B, and decide on C only if it hurts.**
- Day-to-day experiments and every default-changing *confirmation run* happen locally (A), using the Phase 1 manifest. The confirmation's manifest and summary table are committed in the PR (the per-game log is not), so the claim can be reproduced and checked by anyone.
- A small scheduled workflow (B) runs a fixed-seed regression (current default against the committed baseline, a few dozen games, report only, never a gate) so a regression is noticed even when nobody is measuring.
- Revisit C if confirmation runs regularly take more than about three hours on the machines you have.

## Delivery and syncing with GitHub

- Remote: `origin` = `Almosttall13/Pocket-Engine`. Work is on branches named `claude/sim-<phase>-<topic>`, cut from `main` (decision 3).
- **One pull request per phase**, and for Phases 1-3 one per numbered step where a step is independently mergeable. Each PR contains code, tests, the doc change and README line, and the measured table when it changes behaviour.
- Each PR description has: what changed, how it was verified (`tools/ci.sh` output, the exact `tournament` commands and seeds), the numbers, and what was not done.
- This page is the status tracker: the exit-criteria boxes and a short "status" line per phase are updated in the PR that completes them.
- **Mechanics from this environment:** I can build, test and commit in a checkout of the uploaded zip, but I have no GitHub credentials. Each phase is handed over as `git format-patch` files on a named branch (apply with `git am`), plus the PR text. If you prefer, add a deploy token or fork access and I can push branches directly.
- The stray untracked `output_test_Nov10.txt` at the repo root is not part of any commit; consider adding it to `.gitignore`.
