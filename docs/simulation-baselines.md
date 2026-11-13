# Simulation baselines and measurement protocol

Phase 0 of `docs/simulation-platform-roadmap.md`. This page says **how a strength claim about an agent is made** and records the **baseline numbers every later change is compared with**. Nothing here changes behaviour: the numbers are from the arena as it is, and the only code change in Phase 0 is that the arena can now play every deck pairing and report every game (`MctsArena.PlayMatchups`, `arena --matchups all`).

## What the old arena measured

`MctsArena.Play` (and `arena` without `--matchups`) picks the two decks of game pair `s` as `s mod n` and `(5s + 1) mod n`. For the six shipped decks that depends on `s mod 6` alone and is always one of **three** unordered pairs, never a mirror match: 3 of the 15 pairs of different decks, and none of the 6 mirrors (`ArenaMatchupTests` pins it). Any number from `agents-and-replay.md` ("First measurements") is a result over those three matchups. It stays available as `--matchups legacy` so old numbers can be compared, and nothing about it changed: its results on fixed seeds were checked against the arena from before this change.

A field-wide result needs every deck against every deck: `arena --matchups all` plays all 36 ordered pairings (mirrors included) `--pairs` times each, each pair being one seed played twice with the challenger in each seat.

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

## Limits of these baselines

- 72 games is **exploratory**: the interval (55.9-77.1) contains the 64.0% measured over the three legacy matchups above and the 59-66% in `agents-and-replay.md`. The runs do not disagree; none of them is precise. Phase 1 adds the runner that makes 400-game runs cheap to resume and compare.
- One seed, one machine. The single core makes the time column slow compared with the 2-core figures in `agents-and-replay.md` (about half the speed, as expected); only the score is comparable.
- The deck set is the six C1 pre-constructed decks.
