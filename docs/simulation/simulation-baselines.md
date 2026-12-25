# Simulation baselines and measurement protocol

Phase 0 of `docs/simulation-platform-roadmap.md`. This page says **how a strength claim about an agent is made** and records the **baseline numbers every later change is compared with**. Nothing here changes behaviour: the numbers are from the arena as it is, and the only code change in Phase 0 is that the arena can now play every deck pairing and report every game (`MctsArena.PlayMatchups`, `arena --matchups all`).

## What the old arena measured

`MctsArena.Play` (and `arena` without `--matchups`) picks the two decks of game pair `s` as `s mod n` and `(5s + 1) mod n`. With the original six decks this reaches **three** unordered pairs out of 15 and no mirrors (`ArenaMatchupTests` pins the original pool). The "First measurements" in `agents-and-replay.md` use those three matchups. Reproduce the published runs from the baseline checkout so the deck pool and rules match.

A field-wide result needs every deck against every deck. `arena --matchups all` plays every ordered pairing (mirrors included) `--pairs` times, with each seed played twice and the challenger in each seat. The baseline pool had 36 ordered pairings. The seven-deck pool with Blastoise & Lapras has 49.

## Measurement protocol

1. **Paired games.** A pair is one seed (so one coin flip, one set of shuffles) and one deck pairing, played twice with the seats swapped. This removes most of the luck of the deal. The intervals below treat the games as independent, which slightly overstates the uncertainty of a pair-balanced result; do not rely on that to claim more than the interval says.
2. **Cover the field.** A claim about strength uses `--matchups all`. A run that uses `--matchups legacy` says so, and is only compared with other legacy runs.
3. **Equal conditions.** Compare two configurations with the same seeds, decks, ruleset (`pocket-v2`, the 30-turn ruleset the CLI plays) and step limit. A change that spends more search time must also be compared at **equal wall-clock** (`TimeBudget` is not reproducible, so report the iterations it reached).
4. **Sample size decides the wording.** The 95% interval (Wilson) of a score near 50% is about:

| Games | Half-width |
|---|---|
| 72 (one pair of games per matchup) | ±11 points |
| 100 | ±10 |
| 400 | ±5 |
| 1,000 | ±3 |

   - *Exploratory* (under 200 games): say what was seen and that it is not a result. Good for finding where to look.
   - *Supported* (at least 400 games over the full field): the lower bound of the interval is above 50% for "better", or the interval is inside ±5 points of 50% for "no measurable difference".
   - *Adopted as a default* additionally needs the acceptance bar in `simulation-platform-roadmap.md` (Phase 2).
5. **Per-deck and per-seat numbers are diagnostics, not results.** Splitting 72 games six ways leaves 12 per deck (an interval of about ±25 points). They show where to look next.
6. **Report enough to repeat it:** commit, ruleset, agent settings (all of `--iterations`, `--determinizations`, `--depth`, `--rollout`, `--exploration`), `--matchups`, `--pairs`, `--seed`, games as W-L-D (draws include games that hit the step limit; the count is shown separately), score with interval, wall time and the number of cores. An unfinished game is a draw.
7. **Say "no measurable change" when that is the result.** A change that does not clear the bar stays behind its option flag.
8. **A sequential comparison is a way to decide, not to measure.** `tournament compare` stops as soon as the evidence is enough either way, which saves games, and its answer (accepted, rejected, undecided) is what a quick experiment needs. The score at the stopping point is biased towards whatever made it stop: confirm a default change with a fixed sample over the full field as in point 4 (`docs/simulation-platform.md`, "Sequential comparison").

## Baselines

Measured on this checkout (Phase 0 code on commit `400ca59`), **1 core** (`nproc` = 1; the games run one at a time, so a time is per game on one core: about 16 s for the default search), `pocket-v2`, `--max-steps 1500`, seed 1. The per-game records of the full-field runs are reproduced by the commands; they are not committed.

### The search player against `HeuristicAgent`

Default search: `--iterations 200 --determinizations 8 --depth 40 --rollout heuristic --exploration 1.0`.

| Run | Games | W-L-D | Score (95%) | Time |
|---|---|---|---|---|
| Full field: 36 matchups x 1 pair | 72 | 48-23-1 | **67.4%** (55.9-77.1) | 1,148 s |
| Legacy pairing, 50 pairs | 100 | 64-36-0 | 64.0% (54.2-72.7) | 1,227 s |

```
dotnet run -c Release --project src/PocketEngine.Cli -- arena --challenger mcts --opponent heuristic --pairs 1 --matchups all --seed 1
dotnet run -c Release --project src/PocketEngine.Cli -- arena --challenger mcts --opponent heuristic --pairs 50 --seed 1
```

Full-field breakdown (diagnostic, 12 games per row):

| Deck the search played | W-L-D | Score |
|---|---|---|
| honey-gather | 3-9-0 | 25% |
| rabbit-jumping | 5-6-1 | 46% |
| mega-tyranitar-ex | 9-3-0 | 75% |
| mega-greninja-ex | 10-2-0 | 83% |
| mega-mewtwo-x-ex | 10-2-0 | 83% |
| pikachu-ex | 11-1-0 | 92% |

Seats: the challenger as seat A 25-10-1, as seat B 23-13-0 (36 games each; no difference worth reading). Games ended by points 65, no Pokémon to promote 6, turn limit 1; mean 14.2 turns. The search player's two weakest decks, Honey Gather and Rabbit Jumping, are the ones the heuristic opponent beats it with; with 12 games each this is a lead for Phase 1's telemetry, not a finding.

### The heuristic against uniform random play (a floor and a fast regression check)

| Run | Games | W-L-D | Score (95%) | Time |
|---|---|---|---|---|
| Full field: 36 matchups x 25 pairs | 1,800 | 1449-74-277 | **88.2%** (86.6-89.6) | 22 s |
| Legacy pairing, 50 pairs | 100 | 77-6-17 | 85.5% (77.3-91.1) | 2 s |

```
dotnet run -c Release --project src/PocketEngine.Cli -- arena --challenger heuristic --opponent uniform --pairs 25 --matchups all --seed 1
dotnet run -c Release --project src/PocketEngine.Cli -- arena --challenger heuristic --opponent uniform --pairs 50 --seed 1
```

By the deck the heuristic played (1,800 games, 300 per deck): mega-greninja-ex 99%, pikachu-ex 99%, rabbit-jumping 98%, mega-mewtwo-x-ex 88%, mega-tyranitar-ex 81%, honey-gather 65%. Honey Gather is the deck that wins least when played by the heuristic too (it also scores the most draws, 139 of 300), so part of its weakness is in the deck or in how a priority list plays it, not only in the search.

### How the default search player spends its budget (search telemetry)

Twelve games of `mcts-200` against the heuristic over three decks (Pikachu ex, Honey Gather, Rabbit Jumping: 6 matchups x 1 pair x 2 games), with `--search-log`. 520 decisions of the search player, 498 of them searched and 22 forced (a single legal answer); 78 of the searched ones (15.7%) were answers to pending choices (58 `Select`, 18 `Instance`, 2 `Attack`).

```
dotnet run -c Release --project src/PocketEngine.Cli -- tournament run --gauntlet mcts-200 --agents heuristic --decks pikachu-ex,honey-gather,rabbit-jumping --pairs 1 --games-parallel 1 --search-log --out sim-results/telemetry
dotnet run -c Release --project src/PocketEngine.Cli -- tournament report sim-results/telemetry
```

| Measure | Value |
|---|---|
| legal actions per searched decision | 5.7 |
| iterations per tree (200 over 8 determinizations) | 25.0 |
| root actions tried at least once | 100% |
| **iterations spent on a root action's first visit** | **22.7%** |
| iterations that ended by adding a node | 98.0% (2.0% reached a finished game inside the tree) |
| expansion depth, mean / deepest path | 0.91 / 5 actions |
| positions per tree after 25 iterations | 9.9 |
| routes that met at one position (transposition) | 0.4% of iterations |
| rollout length | 22.3 decisions; 25.3% cut off at the depth limit, the rest played to the end of the game |
| chosen action's share of the root visits | 26.7% (an even spread over 5.7 actions would be 17.5%) |
| visit entropy | 0.99 (1 is an even spread) |
| trees whose own favourite was the chosen action | 53.4% |
| value gap between the best and the second best root action | 0.035 |
| time per decision | 332 ms (1,656 µs per iteration) |
| where the time goes | rollouts 84.6%, the tree 13.5%, copying the game 1.5%, sampling 0.3%, evaluation 0.0% |
| iterations that failed | 0 |

**What it says about the search** (the numbers are counts from one run, so they do not depend on the machine; the times do, and are from the 1-core box above):

- **The hypothesis in the roadmap is confirmed.** With 25 iterations a tree and 5.7 root actions, 22.7% of the budget is the first visit of each root action, exactly the 5.7 / 25 the arithmetic predicts. The share grows with the number of legal actions: 8% of the budget at 2 legal actions, 20% at 5, 32% at 8 and about 50% at 12 or more (from the log). No decision had as many legal actions as iterations per tree, so every root action always got its first visit.
- **The trees are almost one move deep.** 98% of iterations end by adding a node, the mean node is added at depth 0.91, and a tree has about 10 positions after 25 iterations: each tree is close to a flat comparison of the root actions with about four playouts each (25 / 5.7), and the eight trees together give about 35 playouts to each action. Routes to a position almost never meet (0.4%), so the transposition table has almost nothing to merge at this budget, which fits the earlier measurement in which it did not measurably help.
- **The preference is weak.** Visits are spread almost evenly (entropy 0.99), the chosen action has 26.7% of them, the best and second best root actions differ by 0.035 in mean value, and in only about half of the decisions does a tree's own favourite match the chosen action. The search is picking among close, noisy estimates.
- **Rollouts are where the time goes** (84.6%), at 22 decisions each, and a quarter of them are cut off and judged by an evaluation function that costs nothing (0.0% of the time) but knows little.

These are the numbers Phase 2 is aimed at: priors and first-play urgency attack the first-visit share; fewer, deeper trees (for example 2 x 100 instead of 8 x 25) attack the one-move depth; cheaper or better rollouts and a better evaluation attack the 85% and the cut-off 25%. 12 games over three decks is exploratory for how the *results* change with any of them; for the shape of the search itself it is 498 decisions.

## Phase 2a: heuristic priors and heuristic choice answers

Two options of the search player, both **off by default** (a search that leaves them off takes the code paths it always took: the same 12 search games were played with the build before the change and the build after it and came out identical, and the golden logs are unchanged). Settings and the scorer behind them: `docs/simulation-platform.md`, "Priors and choice answers".

- `prior: heuristic`: the heuristic's preferences (`ActionScorer`) become a probability for each legal action, and selection is PUCT instead of "try every action once in random order, then UCB1": the actions the heuristic likes are tried first and more often, and an action it does not like may not be tried at all in a small budget.
- `rolloutChoices: heuristic`: a rollout answers the questions an effect asks (which Pokemon to promote, which opposing Pokemon to target, a triggered ability's offer, which attack to copy) by the scorer where it can tell the answers apart, at random where it cannot.

Agent specs: `mcts-200-prior`, `mcts-200-choices` and `mcts-200-prior-choices`.

### What the prior does to the shape of the search

12 games each of `mcts-200` and `mcts-200-prior` against the heuristic over three decks (Pikachu ex, Honey Gather, Rabbit Jumping), search log on. They are different games (the players decide differently), so this is the shape, not a controlled comparison.

| Measure | `mcts-200` | `mcts-200-prior` |
|---|---|---|
| legal actions per searched decision | 5.7 | 6.4 |
| root actions tried at least once | 100% | 65.5% |
| iterations spent on a root action's first visit | 22.7% | 16.7% |
| expansion depth, mean / deepest | 0.91 / 5 | 1.60 / 10 |
| positions per tree after 25 iterations | 9.9 | 13.6 |
| routes that met at one position | 0.4% | 3.6% |
| chosen action's share of the root visits | 26.7% | 49.5% |
| visit entropy | 0.99 | 0.66 |
| trees whose own favourite was the chosen action | 53.4% | 79.3% |
| prior of the chosen action / entropy of the prior | - | 44.1% / 0.75 |
| rollout length / cut off | 22.3 / 25.3% | 27.5 / 39.8% |
| time per decision / per iteration | 332 ms / 1,656 µs | 518 ms / 2,584 µs (1.56x here; **1.05x over 420 games**, see below) |

The prior does what it is for: a third of the root actions are never tried, the tree goes deeper, the visits concentrate, and the trees agree with each other far more. **The time per decision looked like 1.56 times in these 12 games, and that was wrong**: the two sets of games reached different positions (the prior's games were shorter and its decisions later in the game), so the comparison was not like with like. Over 420 games played by the two agents against each other, under the same conditions, the ratio is **1.05** (1,661.5 ms against 1,581.5 ms per decision), with shorter rollouts for the prior (25.3 against 26.3 turns); the total search time per game is about 1.2 times, because the prior's player takes more actions per game. See "The confirmation" below and `simulation-confirmation-2a.md`.

### Head-to-head with the sequential test (a lead, not the result)

`tournament compare`, three decks (Pikachu ex, Honey Gather, Rabbit Jumping), margin 0.1 (accept H1 = the candidate scores about 60% or more), alpha = beta = 0.05, rounds of 12 games. The estimate where the test stops is biased towards what made it stop.

| Candidate against | Budget | Decision | Candidate's W-L-D | Mean pair score (95%) |
|---|---|---|---|---|
| `p-prior` / `p-base` | 50 iterations (4 x 12) | accepted after 6 rounds | 46-26-0 | 63.9% (53.8-73.9) |
| `p-choices` / `p-base` | 50 iterations | rejected after 3 rounds | 16-17-3 | 48.6% (40.2-57.0) |
| `p-prior-choices` / `p-base` | 50 iterations | accepted after 3 rounds | 25-11-0 | 69.4% (57.9-81.0) |
| **`mcts-200-prior-choices` / `mcts-200`** | **200 iterations (8 x 25)** | **accepted after 3 rounds** | **26-10-0** | **72.2% (60.4-84.0)** |

(`p-base` and the other `p-` agents are `mcts-50`-sized proxies defined in a scratch directory for the experiment, not shipped.) What this says: the prior is the part that matters; heuristic choice answers alone do nothing, but together with the prior they add (deeper trees reach more choice points; this is a reading of the numbers, not something that was tested). The result at the real budget was 36 games over three decks, a strong lead that the 420-game confirmation below turned into the result the bar needs. A comparison of `mcts-200-prior` alone at 200 iterations was started and not finished, so how much of the gain comes from the choice answers at the full budget is not known.

### The confirmation

The bar for changing a default (`simulation-platform-roadmap.md`, Phase 2): at least 400 games over the field; the candidate scores above 50% against the current default at equal iterations with the **lower bound of its 95% interval above 50%**; it does not lose at equal wall-clock (time per decision within 1.5x of today); no increase in failed iterations or engine faults.

**It was run and `mcts-200-prior-choices` meets every part** (420 games over the six original decks; full report and analysis in `simulation-confirmation-2a.md`):

| Check | Result |
|---|---|
| strength against `mcts-200`, 420 games | **62.6%** (260-154-6), 95% interval 57.9 to 67.1; rating +45 against -45 |
| time per decision | 1,661.5 ms against 1,581.5 ms: 1.05x |
| failed iterations, engine faults | none |
| against the heuristic, 210 games | 78.8% (165-44-1), 95% interval 72.8 to 83.8; the milestone's target of 75% is met on the estimate and not established at 95% |

The result is for the six original decks; the repository has since grown to 13, and the other seven were not played. The options remain **off by default** until the maintainers choose how to adopt them (the choices are listed in the Phase 2a section of the roadmap).

**How to repeat it** (about 420 x 40 s divided by the number of cores: 35 minutes on 8). Name the decks: without `--decks` the plan covers every deck in `data/decks`, which is far more games than this.

```
dotnet run -c Release --project src/PocketEngine.Cli -- tournament plan --gauntlet mcts-200-prior-choices --agents mcts-200 --pairs 10 --seed 1 --decks honey-gather,mega-greninja-ex,mega-mewtwo-x-ex,mega-tyranitar-ex,pikachu-ex,rabbit-jumping
dotnet run -c Release --project src/PocketEngine.Cli -- tournament run --gauntlet mcts-200-prior-choices --agents mcts-200 --pairs 10 --seed 1 --decks honey-gather,mega-greninja-ex,mega-mewtwo-x-ex,mega-tyranitar-ex,pikachu-ex,rabbit-jumping --games-parallel 8 --search-log --out sim-results/confirm-prior-choices
dotnet run -c Release --project src/PocketEngine.Cli -- tournament report sim-results/confirm-prior-choices
```

The plan must say `21 matchups x 10 pairs x 2 = 420 games`. A run can be stopped at any time and continued with `tournament resume <dir>` (and `--search-log`).

**Reading the report** for a future candidate against a default:

| Check | Where | Passes when |
|---|---|---|
| the run is whole | the line under the title | every game recorded, none threw, few or no step-limit games |
| **strength** | "Agent against agent" (agent A is the candidate) | the **lower end of A's 95% interval is above 50%** |
| the rating agrees | "Agents" | the candidate rates above the default, with intervals that do not overlap |
| it is not one deck | the deck grids | no deck where the candidate is far worse (each cell is a few games: a warning, not a result) |
| no more failed iterations | "How the search agents searched", the third table (`failed`) | 0 for both |
| **time per decision** | the last table (`decision (ms)`) | the candidate is at most 1.5x the default; if it is above, repeat with a candidate whose budget is cut to match |
| fairness | "Who moves first" | close to 50% |

| Outcome | What it means | Next |
|---|---|---|
| lower bound above 50% and time ratio at most 1.5 | meets the whole bar | adopt |
| lower bound above 50%, time ratio above 1.5 | better per iteration, not shown per second | cut the cost, or repeat at a matched budget |
| the interval includes 50% | not enough games, or no difference | run another with a different `--seed` and add the tallies by hand, or start again with more pairs (a run directory cannot be extended) |
| the interval is entirely below 50% | worse | do not adopt |

## Limits of these baselines

- 72 games is **exploratory**: the interval (55.9-77.1) contains the 64.0% measured over the three legacy matchups above and the 59-66% in `agents-and-replay.md`. The runs do not disagree; none of them is precise. Phase 1 adds the runner that makes 400-game runs cheap to resume and compare.
- One seed, one machine. The single core makes the time column slow compared with the 2-core figures in `agents-and-replay.md` (about half the speed, as expected); only the score is comparable.
- The deck set is the six C1 pre-constructed decks.
## Default-search compatibility fixture provenance (2026-11-23)

The dated provenance sections below describe earlier fixture revisions. The Phase 2a confirmation patch retires the 12-game compatibility test; statements below about that fixture being pinned describe its historical state and are retained as reproduction evidence.

The imported `MctsPriorTests` fixture had three expected rows that could not be reproduced by this repository's pre-prior implementation. In particular, its honey-gather mirror expected 25 turns/2–3 points; both the archived pre-prior build and the current build produce 19 turns/1–3 points. This was a fixture-baseline mismatch, not demonstrated search-behaviour drift. No production MCTS or heuristic behaviour was changed to resolve it.

The corrected rows retain their original winners:

| Game (pair/seat suffix) | Imported expectation | Archived pre-prior and current result |
|---|---|---|
| honey-gather / honey-gather `#0.0` | 25 turns, points 2–3 | 19 turns, points 1–3 |
| honey-gather / honey-gather `#0.1` | 30 turns, points 0–0 | 30 turns, points 0–1 |
| honey-gather / rabbit-jumping `#0.1` | 27 turns, points 2–3 | 29 turns, points 2–3 |
The corrected fixture was generated independently from **source and data archived at commit `ada60e311407651ec45cbb7cb4a09af6a9856788`**, which has neither `ActionScorer` nor prior/heuristic-choice options. Its conditions are:

- Gauntlet `mcts-tiny` vs `heuristic`; unordered deck pairings of `pikachu-ex`, `honey-gather`, `rabbit-jumping`; one pair per matchup; master seed 9.
- Pocket v2, max 1,500 steps; all card data, including review-needed/work-in-progress, matching the test's `TestData.All`.
- Search: 16 iterations, four determinizations, depth 12, one thread, heuristic rollouts and the historical default RNG/agent seed derivation.

The archived and current runs matched all 12 outcomes and all 12 SHA-256 decision fingerprints. The fixture now pins each game ID, derived seed, winner, turn, points, first seat, search-decision count and fingerprint. `DecisionFingerprint` in `MctsPriorTests` defines the exact JSON fields, ordering and LF separators: chosen actions, legal counts, discrete search counters and top-root actions/visits. Timings, floating-point values and new telemetry fields are excluded. There is no automatic fixture-update switch: any future replacement must be justified against an independently built historical source/data version, rather than generated from the implementation under test.

Local reproduction evidence is under `TestResults/mcts-compatibility-fix/`: archived source/data, the standalone `Probe.cs` and project files, and `baseline-games.jsonl`/`current-games.jsonl`. To reproduce independently, use `git archive` at the pinned commit for `src/PocketEngine`, `src/PocketEngine.Simulation`, build configuration and `data/cards`, `data/decks`, `data/rulesets`, `data/vocabulary`; build those projects in an isolated directory and replay the schedule above with `GamePlayer.Play(searchLog: true)`. Apply the test's fingerprint function to each game's search log before comparing with the current build.

Verification: all 11 focused MCTS/scorer checks and all 2,478 portable tests passed after the fixture correction; Release solution build passed with zero warnings/errors. This repairs the compatibility fixture and makes no new AI-strength or default-adoption claim.

## Targeted Tool offer fixture revision (Phase 3, 2026-11-25)

Approved engine work E1 changes Tool enumeration from one untargeted action to one admitted `(Tool, own Pokémon)` action per target. Targeted actions do not need the former separate Tool-target choice. This changes candidate counts, random-action selection, search branches and some event transcripts. It is an intentional offer-representation change, not evidence of greater AI strength. No search policy, scorer, iteration count or strength parameter was changed. Reproduce older published measurements from their original checkout; do not compare them as if the candidate sets were identical.

The replacement fixtures were independently reproduced from the pre-prior source/data at `ada60e311407651ec45cbb7cb4a09af6a9856788`, with only these engine edits applied:

- `Engine/ActionGenerator.cs`: enumerate the hand Tool against each own board Pokémon, retaining engine admission as the filter.
- `Engine/TrainerResolver.cs`: reject explicit Tool targets outside the owner's board or at the ruleset's Tool capacity. Untargeted legacy submissions retain their existing semantics.

A source-tree comparison confirms these are the only changed engine source files in the historical build. The independent build contains neither the newer scorer nor prior modes. It and the current build match all 12 game outcomes, decision counts and fingerprints under the preceding gauntlet protocol. Four transcripts change relative to the old fixture: Pikachu / Honey Gather `#0.0`, Pikachu mirror `#0.0` and `#0.1`, and Pikachu / Rabbit Jumping `#0.0`. The other eight are unchanged. `MctsPriorTests` now pins the independently reproduced values. Original expectations remain in the historical commit and the retained local comparison output.

The same controlled comparison verifies the legacy arena's six-pair heuristic-versus-uniform fixture (400 steps, pocket-v2): master seed 3 changes from 7 wins / 4 losses / 1 draw to **6 / 3 / 3**; seed 7 remains **9 / 1 / 2**. These are candidate-set compatibility fixtures, not field-wide strength measurements.

The event/refusal fixtures use their existing 24 seeds, baseline deck order, pocket-v1 rules, shared engine/agent RNG and periodic random-action interjection. A separate historical probe reproduces every updated event line and every expanded refusal line, including legend expansion. LF-normalized UTF-8 hashes, including the final newline:

| Fixture | Lines | SHA-256 |
|---|---:|---|
| Full event log | 5,387 | `74cea21ae0add3b08c528c0f6ddeed2d8d3ef001bd476cbd2f078cbc7a1fca05` |
| Expanded refusal log | 145,047 | `f3c6b4c8495fa0a095e442c2a2bd9c8f68a5b8d8956583f2dbeb3b7d64b61f63` |

The packed refusal golden retains its legend format. Fixture generation was explicitly enabled only for these two reviewed golden tests; ordinary runs must verify without updating. Event names and payload formats were not revised. Earlier failed comparisons and original goldens remain preserved; no automatic fixture replacement is introduced.

Reproduction artifacts are under `TestResults/phase3/`: `historical-offer-probe/`, `current-offer-probe/`, `Probe.cs`, both probe outputs, `verified-offer-fixtures.jsonl`, `historical-goldens/` and `baseline-verification.json`. To rebuild elsewhere, archive the same source/data/build configuration as the previous provenance section, apply just the two E1 edits, and execute the unchanged gauntlet and arena schedules. For the event/refusal comparison, use `EventGoldenTests.PlayGame`'s seed/interjection protocol and `RefusalTests.Hostile` plus `ExtractionParityTests.Probe`; compare expanded lines rather than packed legend indices. Original pre-E1 fixtures are retained at merged commit `0e226aa40d643390ae906bf53e43b62e2fc9ea38`.

## Per-slot Bench offer fixture revision (2026-12-09)

The Bench became numbered slots that keep their place (`BenchSlots`, save version 5). Two engine changes move the seeded fixtures; neither is a change of AI strength, and no search policy, scorer, iteration count or strength parameter changed.

- **Offers.** `ActionGenerator` names one `PlayBasicPokemonAction` (and one Fossil `PlayTrainerAction`) for each empty Bench slot instead of one per card. The uniform-random agent picks from the longer list, so its games differ. The heuristic agent takes the first of equals, which is the first empty slot, as before. The MCTS agent and its search keep only the first offered slot of each placement (`MctsSearch.FirstBenchSlotOnly`), so their candidate sets are the ones they had: the `MctsPriorTests` decision fingerprints did not change.
- **Retreat.** A retreat or switch now trades places: the Pokemon leaving the Active Spot takes the incoming Pokemon's slot instead of going to the end of the Bench. Anything listed in Bench order afterwards (a choice's candidates, the Bench in the event log) can come out in another order.

The legacy arena's six-pair heuristic-versus-uniform fixture (400 steps, pocket-v2) changes from 6 / 3 / 3 to **9 / 1 / 2** at master seed 3 and from 9 / 1 / 2 to **10 / 0 / 2** at seed 7. The event and refusal goldens were regenerated from this implementation with `POCKET_UPDATE_GOLDEN=1` (no independent historical build this time; the first difference of each was read off the diff: an event log choice listing the Bench in its new order after a retreat, and the refusal log probing the longer per-slot offer list). Hashes are of the files as committed:

| Fixture | Lines | SHA-256 |
|---|---:|---|
| Full event log | 5,020 | `85f1f43785492a0baad4d197abc346540b2e2814f7ab1b421b165b731c46b5b1` |
| Full event log, pocket-v4 | 5,769 | `32f636fbe0d2b226d8c55a5c4da37b838a9fa696bf28a13aacca15cdc62bf6af` |
| Refusal golden file (packed, legend included) | 138,047 | `413a003856f8f4f8c87a5bc4ce2f0507b9711f5dcedb090665763464fc98c1bf` |

The client match fixtures (`data/client-fixtures`, including the Bench-5 table contract) and `src/PocketEngine.Tests/Fixtures/version-one.pocketmatch` were regenerated for save version 5 with `tools/PrepareClientFixtures` and the test's own fixture builder.

## Suicune ex fixture revision (2026-12-25)

Suicune ex (A4a-020) drew a card at the end of the opponent's turn as well as its owner's; its Reaction now has `eventTurn: own`. The Mega Greninja ex baseline deck plays it, so the seeded games that use that deck change. No search policy, scorer or strength parameter changed. With only that card file put back, the arena fixture and both event goldens match their old values, so nothing else in the change moves them (Zeraora A3a-021, corrected the same way, is in no baseline deck).

The legacy arena's six-pair heuristic-versus-uniform fixture (400 steps, pocket-v2) changes from 9 / 1 / 2 to **9 / 0 / 3** at master seed 3 and stays **10 / 0 / 2** at seed 7. The goldens were regenerated with `POCKET_UPDATE_GOLDEN=1`; the first difference of each event log is the `ReactionTriggered` at the end of the opponent's turn that no longer happens. Hashes are of the files as committed:

| Fixture | Lines | SHA-256 |
|---|---:|---|
| Full event log | 4,885 | `ec1f8e69d154e6501735bb8f423f44514a73bdfb307ade0a4fbe5d94234a3262` |
| Full event log, pocket-v4 | 5,821 | `72fa07d7c0f7bf28ff60dc212f1822aa353d4014a4d1c7adf4e7081445e33583` |
| Refusal golden file (packed, legend included) | 133,307 | `ca5a2a3c592453e96df1c5e423566eaf5b89ef152b99cf0a95b28f2a73daae84` |
