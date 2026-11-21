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

## Limits of these baselines

- 72 games is **exploratory**: the interval (55.9-77.1) contains the 64.0% measured over the three legacy matchups above and the 59-66% in `agents-and-replay.md`. The runs do not disagree; none of them is precise. Phase 1 adds the runner that makes 400-game runs cheap to resume and compare.
- One seed, one machine. The single core makes the time column slow compared with the 2-core figures in `agents-and-replay.md` (about half the speed, as expected); only the score is comparable.
- The deck set is the six C1 pre-constructed decks.
