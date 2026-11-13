# The simulation platform

The library `src/PocketEngine.Simulation` and the `tournament` command: who plays (agent specs), what is played (schedules) and how a game is reproduced from its plan. The plan for the whole platform and what is still to come is `docs/simulation-platform-roadmap.md`; how a strength claim is made and the baseline numbers are `docs/simulation-baselines.md`.

*Built so far (Phase 1, steps 1-3): agent specs, schedules, game seeds, a game player, runs (records, manifest, resume), reports (scores, ratings, tables), the sequential comparison and `tournament agents|plan|run|resume|status|report|compare`. Not built yet: search telemetry (step 4).*

The library references the engine; the engine does not reference it. It holds no rules: a game is played by `MctsArena.PlayGame`, the same code the arena uses.

## Agent specs

An agent spec is a named, reproducible description of who plays, one JSON file per agent in `data/ai/agents/`, with the file name equal to the id:

```json
{
  "id": "mcts-200",
  "kind": "mcts",
  "description": "free text, not part of the behaviour",
  "mcts": { "iterations": 200, "determinizations": 8, "depth": 40, "rollout": "heuristic", "exploration": 1.0 }
}
```

| Field | Meaning |
|---|---|
| `id` | 1-64 characters: lower-case letters, digits, `.`, `-`, `_`, starting with a letter or digit. It appears in matchup ids (`a\|b\|deck\|deck`), so `\|` and spaces are refused |
| `kind` | `heuristic` (HeuristicAgent), `uniform` (UniformRandomAgent) or `mcts` (the search player) |
| `mcts` | only for `mcts`, and optional there: every setting not written is the arena's default, so `{"kind":"mcts"}` is `arena --challenger mcts` |
| `mcts.iterations` | 1 to 1,000,000 |
| `mcts.determinizations` | 1 to `iterations`: each sample gets `iterations / determinizations` |
| `mcts.depth` | rollout depth, 1 to 1000 |
| `mcts.rollout` | `heuristic` or `uniform` |
| `mcts.exploration` | above 0, at most 100 |

Reading is strict: an unknown member, an unknown kind or rollout, a number where a word belongs, settings on an agent that does not search, an out-of-range value or a trailing comma is an error that names the file. **Threads and a wall-clock budget are deliberately not settings**: an agent in a run must be reproducible exactly, and a time budget is not.

`BehaviorHash` is the SHA-256 of the canonical behaviour: `{"kind":...,"mcts":{...}}` with every setting written, in a fixed order, so the id, the description, the order of keys and a spec that spells out the defaults all hash the same as one that leaves them out. A run records the hash with each agent, and a later step refuses to continue a run under an agent whose hash has changed.

Shipped specs: `heuristic`, `uniform`, `mcts-200` (the arena's default search player) and `mcts-50` (a cheap proxy for experiments that need many games; confirmed at `mcts-200` before a claim is made).

## Schedules

A **matchup** is two agents and two decks: `Matchup(agentA, agentB, deckA, deckB)`, id `agentA|agentB|deckA|deckB`. A **pair** is one seed played twice with the seats swapped: in game 0 agent A has seat A, in game 1 it has seat B, and the decks stay with the seats, so each agent pilots each deck. (Who moves first is decided by the seed, so it is the same player id in both games of a pair.) A **schedule** is a list of matchups, a number of pairs for each and a master seed.

| Builder | Plays |
|---|---|
| `Schedule.RoundRobin(agents, decks, deckPairs, pairs, seed)` | every pair of the agents (in list order) against each other over the deck pairs |
| `Schedule.Gauntlet(challenger, field, decks, deckPairs, pairs, seed)` | one agent against each of a field |
| `new Schedule(matchups, pairs, seed)` | exactly the matchups given |

`DeckPairs.Unordered` (the default) plays each pair of decks once, mirrors included: 21 for the six shipped decks. A pair of games already gives each agent each deck of the pair, so nothing is lost by not also playing it the other way round. `DeckPairs.Ordered` plays all 36, as `arena --matchups all` does, at twice the games for the same coverage; use it to compare with an arena run.

A schedule refuses what cannot be played: no matchups, fewer than one pair, an agent against itself (give a copy its own spec id), a matchup listed twice, a duplicate agent or deck.

`Schedule.Games()` lists the games in a fixed order: matchups in order, then pairs, then the two games of a pair. Each `PlannedGame` carries its seed, seats and decks and an id (`matchupId#pair.game`).

## Game seeds

`SeedDerivation.GameSeed(master, matchupId, pair)` is the first eight bytes of SHA-256 of `pocket-sim/1|master|matchupId|pair`, read as a little-endian integer and cut to 53 bits (so it survives JSON read by tools that use doubles). A game's seed depends on those three things only, so **adding, removing or reordering matchups never changes another matchup's games**, and a different master seed changes all of them. The leading `1` is the version of the derivation: changing it changes every game of every run, so it is part of the format. `ScheduleTests` pins four seeds computed independently of the C# code.

These seeds are not the arena's (`seed * 7919 + pair`): a tournament result and an arena result are not the same games, even for the same agents.

## Playing a planned game

`GamePlayer` holds the agent specs, the decks, the ruleset and the card database (all read-only, so one player serves many threads) and plays a `PlannedGame` through `MctsArena.PlayGame`, returning a `GameResult`: the game, a `GameOutcome` (status, winning seat, turn reached, win reason) and the winning **agent id** (null for a draw or an unfinished game). `Missing(schedule)` lists the agents and decks a schedule needs that the player does not have. A test checks that a planned game ends as the arena's game with the same seed does.

## Runs

A run is a schedule played into a directory (default `sim-results/<date-time>/`, git-ignored; choose it with `--out`):

| File | What it is |
|---|---|
| `manifest.json` | written once, atomically, when the run starts: the matchups, pairs and master seed, and what the games depend on (below) |
| `games.jsonl` | one line per finished game, appended as each game ends and flushed to disk. Records are in the order games finished, not schedule order; the `id` says which game each is |
| `run.lock` | present while a run is being played; see "Two runs at once" |

**A game record** (`GameRecord`) holds the planned game's fields (`id`, `matchup`, `pair`, `game`, `seed`, `seatA`, `seatB`, `deckA`, `deckB`), how it ended (`status`: `finished`, `stepLimit` - a draw - or `error`; `winnerSeat`, `winner` as an agent id, `turns`, `reason` as the engine's enum name such as `Points`), how it was played (`firstSeat`: which seat moved first; `pointsA`, `pointsB`: the points each seat ended with) and `elapsedMs`. The last three groups are optional on reading, so a run written before they were kept still reads and reports (it says it cannot tell who moved first). Absent values are left out. Reading is strict, like a spec. Everything except `elapsedMs` is a function of the schedule and the build: two runs of one schedule have equal records apart from timing.

**The manifest** pins everything a game depends on: each agent's behaviour hash and canonical behaviour, each deck's content hash, the ruleset and card-database identities (the same ones a save checks), the random-number generator, the step limit, the seed derivation and the matchup list itself (so resuming does not re-run a builder). Its `fingerprint` is a SHA-256 of all of it except the date and the description; a manifest whose content no longer matches its fingerprint (edited by hand) is refused.

**Resuming.** `tournament resume <dir>` reads the manifest, recomputes it from the current checkout and refuses, naming every difference, if an agent's behaviour, a deck, the ruleset, the cards, the generator or the seed derivation changed. Nothing is written when it refuses. Otherwise it checks the records it holds against the schedule (a record for a game that is not in the schedule, two records for one game, or a record whose seed, seats or decks differ from the planned game of that id is refused: the run is damaged, not interrupted), and plays the games that have no record, in schedule order.

**Interruption is safe.** A record is complete once its line ends in a newline. If the machine stops in the middle of a line, that partial line is not a record: the resume cuts it off and plays that game again (games are reproducible). A line that ends properly but is not a valid record is damage and is refused with its line number. Ctrl-C stops after the games in progress, which are recorded; a second Ctrl-C quits at once. `--limit n` plays at most n games and stops, for running a long schedule in chunks. Killing the process outright (`kill -9`) in the middle of a run of search players and resuming it produces the same records as an uninterrupted run, on any number of threads (checked by hand, and the same property is tested).

**Games that throw.** A game whose play throws (an engine fault, say) is recorded with `status: error` and the exception, and the run goes on. A resume does not replay it, since it would fail the same way; `status` lists the first few, and the exit code is 2.

**Two runs at once.** `run.lock` is held exclusively by whoever is writing to the run (a lock file, because file sharing flags are only advisory on Linux); a second `run` or `resume` in the same directory is refused. Reading is not affected: `status` works on a run that is being played. A lock left by a killed process is not held by anyone and does not block the resume.

**Threads.** `--games-parallel n` plays n games at once, each on its own engine over the shared read-only cards and rules. The result does not depend on n.

## Reports

`tournament report <dir>` (and `RunReport.Build` / `ReportWriter`) turns a run's records into tables. It uses the manifest and the records only: no clock, no randomness that is not fixed by the run (the resampling below is seeded from the run's fingerprint), so the same run gives the same report byte for byte, whatever number of threads played it (tested). A game that threw is counted and left out of every number; a step-limit game is a draw.

| Section | What it holds |
|---|---|
| Agents | per agent over every game it played: games, W-L-D, score with its 95% Wilson interval (the arena's formula; a draw is half a win), and a **rating** with an interval |
| Agent against agent | the first agent's W-L-D and score against the second, and the mean and median game length |
| Each agent with each deck | the agent's score with each deck it piloted (a lead for Phase 3's deck report, not a result: it is a few games per row) |
| Decks | for each agent pair, a grid of deck against deck: the row deck's score as played by the first agent, with the number of games |
| Who moves first | the score of whoever moved first (a draw is half), with its interval |
| How games ended | by win reason, draws by their reason, step limits |
| Game length | mean, median, 10th and 90th percentile, extremes, and a histogram in steps of five turns |

**Ratings** are Bradley-Terry strengths: each game gives one point split between the two agents (a win 1-0, a draw half each), and agent i beats j with probability g_i / (g_i + g_j). The fit is the maximum-likelihood one, in rating points (400 x log10 g: a difference of 400 is 10 to 1 odds), averaging 0, or 0 for the agent named by `--anchor`. Each pair of agents that met gets one pseudo-game (half a point each) so an agent that never lost still has a finite rating; with hundreds of games it moves nothing worth reading. The interval is a percentile interval over `--bootstrap` resamples (default 200) of **whole pairs of games**, which respects that the two games of a pair are not independent; the resampling uses a fixed generator (SplitMix64, `System.Random` does not promise the same numbers across .NET versions). Ratings are only defined when every agent is connected to the others through games; otherwise the report says the agents form groups that never met and shows scores only. A score is only comparable between agents that played the same field (in a gauntlet they did not); a rating is meant to be. The fit is checked against an independent implementation.

**Output.** The markdown is printed; `report.md`, `report.json` and CSV files (`agents`, `agent-pairs`, `agent-decks`, `deck-matrices`, `endings`, `turns`) are written to `<run>/report/` (`--out` to change, `--no-files` to skip). Numbers are written in the invariant culture, so a report reads the same on every machine.

## Sequential comparison

"Is this agent better than that one?" answered with as few games as the evidence allows, instead of a number of games chosen in advance: `tournament compare <baseline> <candidate>`.

**A round** is one pair of games (both seats, one seed) of every unordered deck pair (21 matchups for six decks, so 42 games), so the deck mix is the same at every look. The unit of evidence is the pair: its score for the candidate is the mean of its two games.

**The test** is a sequential probability ratio test over pairs. With N pairs of mean score m and variance v, the log-likelihood ratio of H1 (mean mu1) against H0 (mean mu0) is N (mu1 - mu0) (m - (mu0 + mu1) / 2) / v (the normal approximation engine-testing frameworks use for pairs of games; a variance floor of 0.001 stops a run of identical pairs dividing by zero). It accepts H1 at or above ln((1 - beta) / alpha), H0 at or below ln(beta / (1 - alpha)), and otherwise plays another round, up to `--max-rounds`. It looks only after a complete round and only from `--min-rounds` on.

| `--test` | H0 | H1 | Accepting H1 means |
|---|---|---|---|
| `better` (default) | the candidate scores 50% | it scores 50% + margin | it is better by about the margin |
| `not-worse` | it scores 50% - margin | it scores 50% | it is not worse than the baseline by more than about the margin |

Defaults: margin 0.05 (five points), alpha = beta = 0.05, 2 to 20 rounds. **Behaviour** (simulated pairs of independent games, 21 pairs a round, up to 30 rounds, 1,000 runs per row; the unit test runs a smaller version): a candidate that is only equal is wrongly accepted about 3.5% of the time (nominal 5%) and correctly rejected about 90% of the time; one that is five points better is accepted about 88% of the time, after 14 rounds on average (about 590 games for six decks); one that is ten points better is accepted in about 5 rounds. So a five-point question costs a few hundred to a thousand search games: plan for it (`--decks` shrinks a round, and `mcts-50` is a cheaper proxy that is confirmed at `mcts-200` before a claim).

**It runs as an ordinary run** in its directory (a `comparison.json` with the settings, then `manifest.json` and `games.jsonl` as always), so it can be stopped with Ctrl-C and continued by repeating the command with the same `--out`. A directory keeps its comparison: other settings (baseline, candidate, decks, seed, or any parameter of the test) are refused, because changing a sequential test part way invalidates it. Resuming first reads the games already there and takes the decision they give (the first look that crossed a bound), so a run killed after it had decided gives the same answer, and no game of a later round is started once the test has decided. A game that threw stops an undecided comparison (it needs every game of a round); it does not undo a decision already reached. `comparison-result.json` holds the decision, the rounds used, the candidate's tally and mean pair score with a 95% interval that accounts for the pairing, and every look.

**Read the estimate as a lead.** Stopping because the score looks good makes it look better than it is. To report a number, play a fixed sample (`tournament run`, then `report`).

## The command

```
dotnet run -c Release --project src/PocketEngine.Cli -- tournament agents
dotnet run -c Release --project src/PocketEngine.Cli -- tournament plan --agents mcts-200,heuristic,uniform --pairs 4
dotnet run -c Release --project src/PocketEngine.Cli -- tournament run --gauntlet mcts-50 --agents heuristic --pairs 3 --out sim-results/try1
dotnet run -c Release --project src/PocketEngine.Cli -- tournament resume sim-results/try1
dotnet run -c Release --project src/PocketEngine.Cli -- tournament status sim-results/try1
dotnet run -c Release --project src/PocketEngine.Cli -- tournament report sim-results/try1
dotnet run -c Release --project src/PocketEngine.Cli -- tournament compare heuristic mcts-50 --out sim-results/cmp1
```

`agents` lists the specs with their behaviour hash; `plan` prints the matchup and game counts and the first games with their seeds, and refuses (exit code 1) a schedule that names an agent or deck that does not exist; `run` and `resume` play (a progress line every few seconds, with an estimate of the time left); `status` shows the manifest summary, games done, errors and each agent's wins, losses and draws; `report` and `compare` are described above. Exit codes: 0 done; 1 refused (bad arguments, an incompatible or damaged run, a directory that already holds a run, a comparison with other settings); 2 done but some games threw; 3 stopped before the end (Ctrl-C or `--limit`). For `compare`: 0 the test accepted the candidate, 4 it rejected it, 5 undecided after the last round. `tournament --help` lists the options.
