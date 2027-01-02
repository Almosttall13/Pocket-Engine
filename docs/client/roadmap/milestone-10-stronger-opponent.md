# Milestone 10: a stronger computer opponent

**Status:** Done on 2026-12-28. Accepted by the owner the same day, with the six decisions below.
**Builds on:** [the simulation platform and AI roadmap](../../simulation/simulation-platform-roadmap.md), Phases 0 to 2a. This milestone does the rest of its Phase 2 (2b to 2f) and gives the result to the player. Its Phase 3, plans for each deck, is not part of it.
**Next:** [Milestone 11: LAN play](milestone-11-lan-play.md).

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
| C1 Levels | Easy, Normal and Hard in New match | Small | Done |
| C2 Faster thinking | The same decisions in less time, on more than one core | Medium | Done |
| C3 Better judgment | Attackers that are nearly ready, Knock Outs worth more points, threats to the Active Pokémon | Medium | Done: better habits kept, the new judgment left off |
| C4 Better choices | More options for choices such as which Energy to discard; a sensible opening | Medium | Done: nothing passed, so nothing kept |
| C5 Tuning | Simulated games against looking further ahead; final settings for each level | Small | Done |
| C6 Exit review | Every target below measured, and a playtest | Small | Done |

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
| Hard against Easy, at least 400 games on the tuning decks | 80.3% (77.7–82.8) | At least 80% |
| The same on the decks kept aside | 83.9% (80.1–87.1) | At least 75% |
| Final Hard against the first Hard, at least 400 games | 56.4% (51.9–60.8) | Low end of the 95% range above 50% |
| Normal against Easy | 64.3% | 60 to 70% |
| Hard's thinking time on the Moto G Power | 2.5 s | 3 s or less for 95% of decisions |
| Startup on the Moto G Power | 4.55 s, against 4.49 s for the Milestone 9 build in the same sitting (medians of 16 launches each); the difference is within the spread between launches | No worse beyond normal variation |
| Owner playtest | Passed on 2026-12-28 | One match at each level on the phone and on Windows |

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

## Faster thinking (C2)

The search finishes a decision in about a third of the time: two whole games took 32 seconds before and 9 to 12 seconds after, on one machine. All 888 baseline games were played again with the faster search (workflow run 52374992225) and `tools/compare-runs` found every one identical, decision for decision.

A second step came with C3: a playout asks the engine only about the action it likes best, and about the next one only when that is refused, instead of checking every action first. It saves about another fifth of the time. In six whole games every decision and every count of the search was the same as before, apart from the count of actions a playout picks from, which now includes some the engine would refuse.

## Strength tests

All on the tuning decks, 468 games each, on GitHub's machines on 2026-12-28 (workflow run 52374992225, except as noted). Each change was tried alone against the first Hard.

| Change | Won, lost, drawn | Score (95% range) | Result |
| --- | --- | --- | --- |
| C3: a judgment that sees Knock Outs coming and what they are worth (`mcts-200-board-40`) | 229-235-4 | 49.4% (44.9–53.9) | Left off |
| C4: the opening Active Pokémon tried out in 400 playouts (`mcts-200-open`) | 231-234-3 | 49.7% (45.2–54.2) | Left off |
| C4: more answers for choices of several things (`mcts-200-wide`) | 236-232-0 | 50.4% (45.9–54.9) | Left off |
| C3: better habits in the playouts only (`mcts-200-tactical-playouts`) | 233-231-4 | 50.2% (45.7–54.7) | Left off |
| C3: better habits in the playouts and the first guesses (`mcts-200-tactical`) | 268-200-0 | **57.3% (52.7–61.7)** | **Kept: the new Hard** |

The last two are from workflow run 52388281759. The kept change takes about 1.1 times as long for each decision, with no failed searches. The new Hard against Easy: 80.8% (77.0–84.1) over 468 games on the tuning decks, and 81.5% (77.6–85.0) over 420 on the decks kept aside.

The weights of the C3 judgment came from a small statistical fit to 3,000 simulated games, rounded by hand. That is tuning a few numbers, not machine learning, which stays out of scope.

Thinking less, against Easy:

| Tries for each decision | Won, lost, drawn | Score (95% range) |
| --- | --- | --- |
| 16 (`mcts-16-prior-choices`) | 318-149-1 | 68.1% (63.7–72.1) |
| 40 (`mcts-40-prior-choices`) | 341-120-7 | 73.6% (69.4–77.4) |
| 200 (`mcts-200-prior-choices`, the first Hard) | 369-94-5 | 79.4% (75.5–82.8) |

These are with the first Hard's settings. Normal now has the better habits too, and 8 tries: see the final settings below.

**A crash these games found:** the search takes two boards that differ only in which Bench slot is empty for one position, but playing a Basic names the slot. In 4 of about 150 games with 800 tries a decision, that stopped the game. It is fixed, and a test plays such a game.

**Better habits (C3).** `tactical` is a second rule-based player: it puts Energy where it completes an attack, retreats when that gains something, takes Knock Outs first and holds Trainer cards that would be wasted. Without thinking ahead it scores 63.3% (61.9–64.6) against Easy over 4,680 games. The search can use its habits in its playouts and first guesses (`mcts-200-tactical`) or in its playouts only (`mcts-200-tactical-playouts`). Easy does not change.

**Final settings (C5).** Workflow run 52391707323, 468 games each on the tuning decks. The first three are against `mcts-200-tactical`.

| Change | Won, lost, drawn | Score (95% range) | Time per decision | Result |
| --- | --- | --- | --- | --- |
| Playouts half as long (`mcts-200-tactical-short`) | 237-229-2 | 50.9% (46.3–55.4) | 0.72 times | Kept, for the time |
| First guesses trusted twice as much (`mcts-200-tactical-firm`) | 235-232-1 | 50.3% (45.8–54.8) | The same | Left off |
| Better habits in the first guesses only (`mcts-200-tactical-guess`) | 212-254-2 | 45.5% (41.1–50.0) | 0.92 times | Left off |
| 16 tries, against Easy (`mcts-16-tactical`) | 331-133-4 | 71.2% (66.9–75.1) | | Too strong for Normal |
| 8 tries, against Easy (`mcts-8-tactical`) | 300-162-6 | 64.7% (60.3–68.9) | | Kept for Normal |

Shorter playouts do not pass the strength test: they are not stronger. They are kept because Hard has to fit in 3 seconds on the phone, and the games show no loss of strength for 28% less time. Those settings were then measured again (workflow run 52395894284):

| Player | Against | Decks | Won, lost, drawn | Score (95% range) |
| --- | --- | --- | --- | --- |
| `mcts-200-tactical-short` | The first Hard | `tuning` | 257-209-2 | 55.1% (50.6–59.6) |
| `mcts-200-tactical-short` | Easy | `tuning` | 366-102-0 | 78.2% (74.2–81.7) |
| `mcts-200-tactical-short` | Easy | `held-out` | 342-75-3 | 81.8% (77.8–85.2) |
| `mcts-8-tactical-short`, the final Normal | Easy | `tuning` | 299-165-4 | 64.3% (59.9–68.5) |

Normal is settled. Hard beats the first Hard but falls just short of 80% against Easy on the tuning decks, so it now spends part of the time it saved on 260 tries. Measured again on new games (workflow run 52397791497):

| Player | Against | Games | Won, lost, drawn | Score (95% range) | Result |
| --- | --- | --- | --- | --- | --- |
| `mcts-260-tactical-short` | Easy | 936 | 751-183-2 | 80.3% (77.7–82.8) | **The final Hard** |
| The same with 4 possible deals instead of 8 (`…-deals4`) | The final Hard | 468 | 237-230-1 | 50.7% (46.2–55.3) | Left off |
| The same with sharper first guesses (`…-sharp`) | The final Hard | 468 | 209-259-0 | 44.7% (40.2–49.2) | Left off |

The final Hard's exit games (workflow run 52400731658): 56.4% (51.9–60.8) against the first Hard over 468 games on the tuning decks (263-203-2), and 83.9% (80.1–87.1) against Easy over 420 on the decks kept aside (352-67-1). It takes 1.06 times as long per decision as the first Hard on the same machines, with no failed searches.

## After the milestone: habits that read what cards do

On 2026-12-31 and 2027-01-01, a first look for an Expert level.

**Searching more.** Four times Hard's tries (`mcts-1040-tactical-short`) scored 54.7% against Hard (481-398-9 over 888 games, workflow run 52895206470) for about 4.5 times the time per decision. Four other settings at that budget (`mcts-1040-wide`, `-deep`, `-board`, `-deals16`) were no better than it (workflow run 53049266984). All left off.

**Reading effects.** `tactical` sees only the damage printed on a card. `effects` also estimates what attacks, Abilities and Trainers do from their effect data (`EffectReader`), for any deck and without knowing a card by name: coins count as their average, and what cannot be told from the table counts as nothing. Without thinking ahead it scores 59.8% (58.0–61.5) against `tactical` over 3,120 games on the tuning decks, and 57.0% over 3,480 on 29 shipped decks outside both sets.

In the search, against Hard as it was (`mcts-260-tactical-short`, workflow run 53063991287):

| Player | Decks | Won, lost, drawn | Score (95% range) | Result |
| --- | --- | --- | --- | --- |
| `mcts-260-effects` | `tuning` | 254-212-2 | 54.5% (50.0–58.9) | |
| `mcts-260-effects` | `held-out` | 222-191-7 | 53.7% (48.9–58.4) | |
| `mcts-260-effects` | both | 476-403-9 | 54.1% (50.8–57.4) | **The new Hard** |
| `mcts-1040-effects` | `tuning` | 273-194-1 | 58.4% (53.9–62.8) | |
| `mcts-1040-effects` | `held-out` | 240-171-9 | 58.2% (53.4–62.8) | No Expert yet |

The new Hard takes 1.01 to 1.02 times as long per decision as the old one on the same machines, with no failed searches. It was not measured again on the phone. Easy and Normal did not change, and a match saved with the old Hard keeps the old settings.

**Sharing what the guesses at the hidden cards teach.** Hard searches each of its 8 guesses in a tree of its own, so 260 tries look about two actions ahead. A shared tree (`sharedTrees`) plays on many guesses in turn and takes positions that look the same to the player for one. `roundSize` lets the threads of one tree work side by side without changing any decision. Against the new Hard (`mcts-260-effects`), tuning and held-out decks together unless noted (workflow runs 53104997387, 53112168897 and 53112819925), no failed searches:

| Player | Games | Score (95% range) | Time per decision, one thread | Result |
| --- | --- | --- | --- | --- |
| `mcts-1040-effects`, no sharing (tuning) | 468 | 55.3% (50.8–59.8) | 4.5 times | Left off |
| `mcts-260-shared1` | 888 | 55.9% (52.6–59.1) | 1.05 times | Cannot use several threads |
| `mcts-1040-shared1` | 888 | 62.4% (59.2–65.5) | 4.5 to 4.7 times | Cannot use several threads |
| `mcts-1040-shared4`, four trees (tuning) | 468 | 54.8% (50.3–59.3) | 4.2 times | Left off |
| `mcts-1040-shared1-round8` | 888 | 60.8% (57.5–63.9) | 4.4 to 4.6 times | Left off: too slow for the phone |
| `mcts-1040-shared1-round16` (tuning) | 468 | 62.6% (58.1–66.9) | 4.5 times | Left off: too slow for the phone |
| `mcts-1040-shared1-round8-short`, shorter playouts | 888 | 55.5% (52.2–58.7) | 3.4 times | Left off |
| `mcts-520-shared1-round8` | 888 | 56.9% (53.6–60.1) | 2.1 to 2.2 times | **Expert** |

The owner chose the faster Expert on 2027-01-02. From Hard's 2.0 seconds it should take about 5 seconds a decision on the Moto G; that is an estimate, still to be measured there.

Tuning who gets the Energy by hand gained 2.5 points on the tuning decks and nothing on the 29 decks outside both sets, so it was dropped.

## Thinking time on a phone

`clients/tools/Measure-AndroidThinking.ps1` plays three whole matches at a level inside the motion trial app and reports how long each decision took. Build that app with `Build-AndroidClient.ps1 -Mode FullAot -MotionTrial -Tag <tag>`.

On the Moto G Power on 2026-12-28, three matches at each level (build 2d28fed, before the second step of C2):

| Level | Decisions | Median | 95% within | Longest |
| --- | --- | --- | --- | --- |
| Hard (200 tries) | 97 | 2.6 s | 3.5 s | 5.1 s |
| Normal (16 tries) | 114 | 0.3 s | 0.4 s | 2.2 s |

Hard missed its 3-second target there. With the settings chosen since (build c723369, the same day, three matches at each level):

| Level | Decisions | Median | 95% within | Longest |
| --- | --- | --- | --- | --- |
| Hard (260 tries, shorter playouts) | 89 | 2.0 s | 2.5 s | 3.7 s |
| Normal (8 tries, shorter playouts) | 78 | 0.1 s | 0.2 s | 2.2 s |

Hard meets the target. The matches differ from the first ones and the phone started 2.5 °C cooler, so the gain is approximate. The longest decision at each level is the first one of a match.

## Startup on the phone (C6)

Moto G Power, 2026-12-28, 16 launches of each build, alternating with the Milestone 9 build (2909631) in the same sitting. Medians, launch to start screen:

| Build | Milestone 9 | This build | Loading (`resources.total`) |
| --- | --- | --- | --- |
| 8bc1e57 | 4.50 s | 4.63 s | 0.43 s longer |
| 675680c | 4.49 s | 4.55 s | 0.23 s longer |

The first build read the levels file with the serializer, whose preparation cost most of the difference. The second reads it by hand, in 0.04 s. Where the rest of the longer loading comes from is not known; little of it reaches the start screen.

## Levels on Windows and the emulator (C1)

Checked on the owner's PC on 2026-12-28, at commit 0fd22f5. On the Android emulator (Android 12, two cores) each level played three whole matches inside the app without a failure. On Windows the new match checks passed, a whole Normal match was played in the trial host, and the desktop app opened and closed cleanly. The owner then played a match at each level on the phone and on Windows, on build 8bc1e57, and passed it.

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
