# Milestone 10: a stronger computer opponent

**Status:** Started. Accepted by the owner on 2026-12-28, with the six decisions below.
**Builds on:** [the simulation platform and AI roadmap](../../simulation/simulation-platform-roadmap.md), Phases 0 to 2a. This milestone does the rest of its Phase 2 (2b to 2f) and gives the result to the player. Its Phase 3, plans for each deck, is not part of it.

## Goal

New match offers Easy, Normal and Hard, and Hard wins at least 80% of its games against the opponent of today. It thinks quickly enough to be pleasant on the Moto G, and it never sees the player's hand or the order of either deck.

## Starting point

As read in the code on main at `e1d99a4`:

| Today | Where |
| --- | --- |
| Every match is against the simple rule-based player | `PreparedMatchCatalog.StartAsync` |
| It answers card questions at random, such as which Pokémon to promote | `HeuristicAgent.DecidePendingChoice` |
| Both AIs open with the first Basic in hand | `HeuristicAgent.DecideSetup` |
| The search AI judges an unfinished game by points, HP and Energy only | `MctsEvaluation` |
| A match can already run the search AI in the background and stop it safely | `LocalGameSession` |

The first Hard is `mcts-200-prior-choices`. It won 62.6% of 420 games against `mcts-200` and 78.8% of 210 against the rule-based player, on six decks ([confirmation](../../simulation/simulation-confirmation-2a.md)).

## Phase status

| Phase | Result | Size | Status |
| --- | --- | --- | --- |
| C0 Fair test | 12 decks for tuning and 6 kept aside, under `pocket-v4`, the rules the game uses; the baseline | Small | Done |
| C1 Levels | Easy, Normal and Hard in New match | Small | Started |
| C2 Faster thinking | The same decisions in less time, on more than one core | Medium | Started |
| C3 Better judgment | Attackers that are nearly ready, Knock Outs worth more points, threats to the Active Pokémon | Medium | Not started |
| C4 Better choices | More options for choices such as which Energy to discard; a sensible opening | Medium | Not started |
| C5 Tuning | Simulated games against looking further ahead; final settings for each level | Small | Not started |
| C6 Exit review | Every target below measured, and a playtest | Small | Not started |

C0 comes first. C1 and C2 can run side by side. C3 to C5 go in order, because each is measured against the one before. If the milestone has to shrink, C5 goes first.

### Success criteria

- **C0:** one command repeats the baseline, and its results are recorded for all 18 decks.
- **C1:** each level plays a full match on Windows and the Android emulator. New match remembers the level. Leaving or conceding while the AI thinks works at once.
- **C2:** every decision is the same as before, checked with `tools/compare-runs`, and the time saved is recorded.
- **C3, C4 and C5:** each change that is kept passes the strength test. One that doesn't is recorded and left off.
- **C6:** every exit target has a measured result.

**The strength test:** at least 400 games against the version before, with the low end of the 95% range above 50%, at most 1.5 times the time per decision, and no failed searches.

## Rules

- **No cheating.** At every level the AI gets only what a player in its seat could know.
- **Levels are data.** Each is a settings file.
- **Easy stays as it is.** The rule-based player does not change, so recorded matches and goldens stay valid.
- **The table never freezes.** The menu and card reading stay open while the AI thinks.
- **No rule changes and no new packages.**

**Out of scope:** a plan for each deck, guessing the opponent's deck, machine learning, hints for the player, LAN play and iPhone.

## Exit targets

| Measure | Now | Target |
| --- | --- | --- |
| Hard against Easy, at least 400 games on the tuning decks | 79.4% | At least 80% |
| The same on the decks kept aside | 81.3% | At least 75% |
| Final Hard against the first Hard, at least 400 games | – | Low end of the 95% range above 50% |
| Normal against Easy | Not measured | 60 to 70% |
| Hard's thinking time on the Moto G Power | Not measured | 3 s or less for 95% of decisions |
| Startup on the Moto G Power | Milestone 9's final result | No worse beyond normal variation |
| Owner playtest | – | One match at each level on the phone and on Windows |

## Running the test games

`data/ai/deck-sets.json` names the two sets of decks. Nothing is tuned on `held-out`.

- **On GitHub:** put the runs in `tools/ai-test/request.json` and push. The `ai-strength` workflow splits each run over six machines and joins the parts. Its report is on the run's page and in the `results` artifact.
- **On one machine:** `dotnet run -c Release --project src/PocketEngine.Cli -- tournament run --gauntlet mcts-200-prior-choices --agents heuristic --deck-set tuning --pairs 3 --seed 10 --ruleset pocket-v4`, then `tournament report <dir>`. The games are the same.

- **The same games again:** `"sameAs"` in the request, with the id of an earlier workflow run, also checks that runs of the same name hold the same games, decision for decision.

## Baseline (C0)

`mcts-200-prior-choices`, the first Hard, against the rule-based player under `pocket-v4`, seed 10. Played on GitHub's machines on 2026-12-28 (workflow run 52364080924, 12 machines, 23 minutes).

| Decks | Games | Won, lost, drawn | Score (95% range) |
| --- | --- | --- | --- |
| `tuning` (12) | 468 | 369-94-5 | 79.4% (75.5–82.8) |
| `held-out` (6) | 420 | 334-71-15 | 81.3% (77.3–84.7) |

A draw counts as half a win. The first Hard is close to its target on the tuning decks and above it on the others.

## Owner decisions

Accepted with the plan on 2026-12-28. Each can be changed later.

| # | Question | Decision |
| --- | --- | --- |
| 1 | What are the levels? | Easy is the opponent of today, Hard is the best AI, and Normal is the same AI thinking less |
| 2 | Which level does New match start on? | Normal, then whatever was picked last |
| 3 | How long may Hard think? | Up to 3 seconds a decision on the Moto G |
| 4 | Where do test games run? | On GitHub's machines, with the owner's PC for Windows checks |
| 5 | Does Match history show the level? | Yes |
| 6 | Should the AI learn a plan for each deck? | Not in this milestone. Decide after C6 |
