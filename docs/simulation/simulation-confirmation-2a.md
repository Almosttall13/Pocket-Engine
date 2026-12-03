# Phase 2a confirmation: heuristic priors and heuristic choice answers

Results of the confirmation run that [the baselines page](simulation-baselines.md) asks for, measured on the maintainer's machine (the build sandbox was too slow). The candidate is `mcts-200-prior-choices` (`prior: heuristic`, `rolloutChoices: heuristic`, 200 iterations over 8 determinizations); the baseline is `mcts-200`. **The candidate meets every part of the acceptance bar for changing a default**, over the six original decks.

## What was run

Machine: Intel Core i5-6600K (4 logical processors), 4 games at a time, .NET SDK 8.0.424. Built from the repository head `ada60e3` with the Phase 2a patch applied by hand (its five rejected hunks in `MctsAgent`, `MctsOptions` and `MctsSearch` were merged without disturbing the `SearchControl` cancellation and metrics support already there); the binaries did not change between the start of the run and its resume. Both runs used the six original decks, named explicitly (the repository now has 13, so the default deck list would have played 1,820 games):

```
tournament run --gauntlet mcts-200-prior-choices --agents mcts-200 --pairs 10 --seed 1 --decks honey-gather,mega-greninja-ex,mega-mewtwo-x-ex,mega-tyranitar-ex,pikachu-ex,rabbit-jumping --games-parallel 4 --search-log --out sim-results/confirm-prior-choices
tournament run --gauntlet mcts-200-prior-choices --agents heuristic --pairs 5 --seed 1 --decks (the same six) --games-parallel 4 --search-log --out sim-results/prior-choices-vs-heuristic
```

Both were stopped and resumed once. 420 games (21 deck pairs x 10 pairs x 2) in the first run, 210 (21 x 5 x 2) in the second; every game recorded once, every pair complete, no game threw, no game hit the step limit, no failed search iteration.

## The acceptance bar

| Check | Result | Passes |
|---|---|---|
| at least 400 games over the field | 420 games, all 21 pairings of the six decks, mirrors included | yes |
| strength at equal iterations: lower bound of the 95% interval above 50% | 62.6% (260-154-6), 95% interval 57.9 to 67.1 | yes |
| rating | +45 (31 to 59) against -45 (-59 to -31): the intervals are separate | yes |
| time per decision at most 1.5x | 1,661.5 ms against 1,581.5 ms: **1.05x** | yes |
| failed search iterations | 0 for both agents | yes |
| engine faults | none | yes |
| who moves first | 47.6% (42.9 to 52.4) over 420 games (197-217-6): consistent with an even toss | yes |

Because the time ratio is below 1.5, the equal-wall-clock run with `mcts-130-prior-choices` was not needed.

## Against the heuristic (the milestone's target is at least 75%)

`mcts-200-prior-choices` scored **165-44-1 over 210 games: 78.8%** (95% interval 72.8 to 83.8), rating +113 (92 to 137). The point estimate meets the target; the lower bound is below 75%, so it is met on the estimate and not established at 95%. `mcts-200` had scored 67.4% (55.9 to 77.1) over 72 games and 64.0% over the old three-matchup arena, on different games; the head-to-head above is the controlled comparison.

With each deck (about 35 games per row: where to look, not a result):

| Deck the candidate piloted | Against `mcts-200` (70 games) | Against the heuristic (35 games) |
|---|---|---|
| `honey-gather` | 38.6% (baseline with it: 10.0%) | 42.9% (15-20) |
| `mega-greninja-ex` | 71.4% (baseline: 55.7%) | 85.7% |
| `mega-mewtwo-x-ex` | 58.6% (baseline: 36.4%) | 88.6% |
| `mega-tyranitar-ex` | 63.6% (baseline: 33.6%) | 84.3% |
| `pikachu-ex` | 67.1% (baseline: 44.3%) | 88.6% |
| `rabbit-jumping` | 76.4% (baseline: 44.3%) | 82.9% |

## What the search did differently

Over the 420-game run (every decision either agent made; see [the baselines page](simulation-baselines.md), "What the prior does to the shape of the search", for the 12-game version):

| Measure | `mcts-200` | `mcts-200-prior-choices` |
|---|---|---|
| searched decisions (forced) | 12,507 (595) | 14,321 (360) |
| legal actions per searched decision | 5.8 | 6.4 |
| root actions tried at least once | 100% | 66.7% |
| iterations spent on a root action's first visit | 23.0% | 16.9% |
| expansion depth, mean / deepest | 0.93 / 6 | 1.59 / 12 |
| positions per tree / routes that met | 9.9 / 0.5% | 13.2 / 3.1% |
| rollout length / cut off at the depth limit | 26.3 / 29.8% | 25.3 / 27.6% |
| chosen action's share of visits | 25.9% | 50.1% |
| trees whose favourite was the chosen action | 49.4% | 83.5% |
| prior of the chosen action / entropy of the prior | - | 44.2% / 0.75 |
| time per decision / per iteration | 1,581.5 ms / 7,893 µs | 1,661.5 ms / 8,293 µs |
| where the time goes (rollout / tree) | 90.1% / 9.0% | 86.5% / 12.6% |

## Things this run corrected or added

- **The cost of the prior is 1.05x per decision, not 1.56x.** The 1.56x came from a 12-game comparison of different games (the prior's games reached different positions), and the longer rollouts it showed did not hold up: over 420 games the candidate's rollouts are shorter (25.3 against 26.3). The 128-iteration spec `mcts-130-prior-choices` was for an equal-time check that is not needed.
- **Total search time per game is about 1.2x.** The candidate makes about 14% more searched decisions per game (34.1 against 29.8): it takes more actions in a turn. The bar is per decision, which it meets; the extra is worth knowing when budgeting games.
- **Mirror matches isolate the agent.** With the same deck on both sides, the candidate's six mirror cells (20 games each) score 82.5, 60, 60, 72.5, 75 and 80%: **71.7% over 120 games**, the cleanest estimate of the strength difference.
- **Honey Gather is the weak deck for everyone.** It is the only deck the candidate scores below 50% with (38.6% against `mcts-200`, 42.9% against the heuristic), although it improved from the baseline's 10.0%; and the heuristic wins 1 of 35 games with it. Whether the deck or its card implementation is the cause is a question for the Phase 3 deck report, not something this run can say.
- **Scope.** The result is for the six original decks. The repository now has 13; the other seven were not played.

## Caveats

- The intervals are Wilson intervals over games and treat them as independent; the two games of a pair share a seed, so they are slightly wider than they need to be.
- Times are wall time on a 4-core machine playing 4 games at once. The ratio between the two agents is meaningful (both ran under the same conditions); the absolute milliseconds are this machine's.
- The maintainer's pre-checks passed 2,476 of 2,477 tests. The one failure was the 12-game pinned fixture of `MctsPriorTests`, which pins games from the build before priors existed and so depends on the card and deck data of that day; with the current data, patched and unpatched sources produced identical outcomes in all 12 games, so it is a stale fixture, not a behaviour change. `tools/ci.sh` was not run on that checkout.

## Reproducing it

The commands above, plus `tournament report <dir>`, reproduce the tables; the manifest in each run directory pins the agents, decks, rules and cards the games were played with. Patch checksum recorded with the run: `E3560A4B1675B4A3CFE4831E48562CF7A7DE41FA9A3E86C05DA870EE2A51FE85`.
