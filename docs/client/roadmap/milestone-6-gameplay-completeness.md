# Milestone 6: gameplay completeness

**Status:** Accepted by the owner on 2026-12-22, with one change: the Silver Ocean (C2) release is part of the milestone. All phases are done, and merging PR 135 closes the milestone (2026-12-23, [exit review](#g6-result-2026-12-23)).
**Follows:** [Milestone 5: responsive layout](milestone-5-responsive-layout.md), accepted 2026-12-22.
**Next:** card animation, as Milestone 7. It gets its own roadmap page when it starts.

## Goal

Make every match playable from deal to result without a confusing or missing step, and keep a record of finished matches.

At the end of the milestone:

- Every decision a released card can ask for is shown with its cards, a correct question and distinguishable answers, in English and Spanish.
- A player can see everything the rules let them see: discard piles, revealed cards, and what each effect did.
- A finished match ends on a results view, and past results can be looked up after the app restarts.
- An automated check covers every released card's decisions, so a new set that brings a new kind of decision fails the build, not a match.
- The owner has played full matches on the phone and the desktop without getting stuck or confused.

## Starting point

The table can already answer every decision that came up. In 4,595 simulated `pocket-v4` matches on main at `e086c7b`, 911 of the 918 released cards appeared and 23,877 decisions were raised. None was one the client refuses to draw. The gaps are in what the player is shown:

| Gap | Evidence | Where |
| --- | --- | --- |
| Looked-at and revealed cards are never shown | Hand Scope, Pokédex, Looker and similar effects report the cards, but the client has no display for them. 20 released prints use these effects; only those that also ask for a pick show the cards | `MatchHistory.cs` |
| Discard piles can't be opened | The table shows a count only | `BattlefieldStage.cs` |
| Many effects leave no Battle Log line | 30+ event types, among them cards discarded, shuffled or taken, an attack stopped by Confusion, and copied attacks | `MatchHistory.cs` |
| Card picks drawn as text rows | 1,170 picks of cards from a hand, deck or discard pile listed names, not cards. In 105, two rows read the same | `ChoiceDraft.Classify`, `ListTray` |
| Energy division drawn as text rows | All 342 cases list "Moltres ex (Bench 1)" instead of the Pokémon on the board | `ListTray` |
| Wrong question | Nasty Notice (B2B-065) asks to "Choose 0 card" when 2 to 6 must be discarded | `TargetSelector.cs` |
| English questions in Spanish | 2,523 decisions (11%) | `PromptMessages.cs` |
| Result is one line | Winner and reason, with Play again and Change decks | `FeedbackPresenter.cs` |
| Nothing is kept after a match | No history. Saving and replay exist in the App layer but no screen uses them | `MatchController.cs` |

The simulation checked what the client would be asked to draw, not the drawn screens. It was played by AI agents, so the counts show how common a case is, not how often a person meets it.

## Scope and rules

How the original gameplay outline is covered:

| Outline item | Today | In Milestone 6 |
| --- | --- | --- |
| Full-match workflows | Deal, play, concede, result and rematch work | Automated full matches that answer real decisions (G0), owner playthroughs (G6) |
| Decision handling | All kinds answerable, some unclear | G1 |
| Results | One line | G3 |
| Match history | None | G4, a list of results |
| Effect primitive metadata | Fields and pause rules moved onto the descriptors in November | Only what G1 and G2 need |
| Simpler effect authoring | A 1,232-line guide, a schema and load checks | G5: a short start guide and one worked example per common card shape |
| Continuation and nested effects | Nested questions are refused at load; the register lists no known card that needs them | Not built. G0 reports it if a card ever does |
| RulesEngine responsibilities | Already a facade over separate resolvers | No refactor without a gap that needs it |
| State transitions and transactions | Illegal moves change nothing; an engine failure stops the match | G5 proves the player never sees half an action |

- **The gap list sets the work.** G0 records every gap; G1 and G2 take rows out of that list. Work over the estimate comes back to the owner before it starts.
- **Hidden stays hidden.** The client shows only events already filtered for the player who is looking.
- **New screens follow M5.** Each new surface meets the [layout rules](../architecture/layout-rules.md) and joins the size grid in the same PR.
- **Every PR stays green.** The portable suite, the smoke harness and both Release builds pass at every PR.

**Out of scope:** card animation, session recovery after the app is killed, replay viewing, a deck builder, online play, screen readers, landscape.

## Phase status

| Phase | Result | Effort | Needs | Status |
| --- | --- | --- | --- | --- |
| G0 Coverage check | Every released card's decisions and effects checked in CI, with a list of known gaps | 2–3 days | – | Done |
| G1 Clear decisions | Cards shown as cards, correct questions, Spanish throughout | 4–7 days | G0 | Done |
| G2 Nothing hidden by accident | Revealed cards, discard piles, complete Battle Log | 4–6 days | G0 | Done |
| G3 Results view | Outcome, points, turns and key moments | 2–4 days | G2 | Done |
| G4 Match history | Past results kept on the device | 2–4 days | G3 | Done |
| G5 Engine follow-through | Whole-action guarantee tested, authoring start guide | 2–3 days | G0 | Done |
| S1 Silver Ocean (C2) release | The rest of the set promoted, with Spanish text, and covered by the check | 1–2 days, plus the owner's review | G0 | Done |
| G6 Exit review | Targets measured, owner playthroughs | 1–2 days | All | Done |

Effort is focused engineering time including verification. It is provisional, not a schedule. The total is about 18–31 days. Statuses are Not started, Started and Done. A phase is Done when every success criterion has executed evidence or the owner records a scope change.

```mermaid
flowchart LR
    G0["G0 Coverage check"] --> G1["G1 Clear decisions"]
    G0 --> G2["G2 Nothing hidden"]
    G0 --> G5["G5 Engine follow-through"]
    G0 --> S1["S1 Silver Ocean release"]
    G2 --> G3["G3 Results view"]
    G3 --> G4["G4 Match history"]
    G1 --> G6["G6 Exit review"]
    G4 --> G6
    G5 --> G6
    S1 --> G6
```

G1, G2, G5 and S1 can run side by side once G0 is in CI. If the milestone has to shrink, G4 goes first, then the authoring guide in G5.

## G0: Coverage check

- Turn the simulation above into a repeatable check with fixed seeds, plus a direct test for each released card the matches miss.
- Record each decision's kind, where it is drawn, its question in both languages and whether its answers can be told apart.
- Add prepared matches for the kinds that have none: attack, mode, Energy division and ordering.

**Success:** CI fails on a new gap and on a listed gap that has been fixed, as the Milestone 5 layout grid did.

**Result (2026-12-22):** the check, its rules and its list are in [Gameplay gaps](../architecture/gameplay-gaps.md).

- **Reach.** All 918 released cards are played: one full match each and 4,100 prepared tables, 10,749 decisions. Every attack, Ability and Trainer effect was used, and no decision is one the client refuses to draw.
- **Both ways.** A gap with no row failed the check, and so did a row whose gap was fixed. Both were tried on the real cards.
- **Prepared matches.** Attack, mode, Energy division and ordering each have one. The smoke harness draws it, answers it by hand and checks what the engine received.
- **The list** has 111 rows: 46 for G1, 53 for G2, and 12 for questions and kinds of choice that no released card uses.

Found beyond the starting point above, for G1: four answers with no Spanish text, attached Energy, attached Tools and Stadiums drawn as text rows, and a count that says "Choose 0 to 2" or shows one slot when a division or an ordering takes everything.

## G1: Clear decisions

- Show cards as cards when picking from a hand, deck or discard pile, and pick or divide on the board when the targets are in play.
- Name the card or effect that is asking.
- Fix Nasty Notice's count and every question that has no Spanish text.

**Success:** no text row stands in for a card, no two answers look the same unless they are identical copies, and no English question appears in Spanish.

**Result:** all 46 G1 rows are gone from the [gap list](../architecture/gameplay-gaps.md), and the check finds no new ones.

- **Cards:** cards from a hand are picked in the hand, and cards from a discard pile, Tools and Stadiums are drawn as cards. A Tool says which Pokémon it is on.
- **Energy:** Energy is divided, moved and discarded by tapping the Pokémon. Each shows what it gets or loses. Where a tap does not say which type is meant, the types are buttons under the question.
- **Questions:** every question names the card, and the attack or Ability, that asks it. The check has a new rule for this.
- **Counts:** Nasty Notice says how many cards it takes. A division and an ordering ask for exactly what they take.
- **Spanish:** the 34 English texts are in `data/locales/messages.es.json`, under `texts`. The card files did not change, so no card needs another review. The owner has still to check the wording.

## G2: Nothing hidden by accident

- Show looked-at and revealed cards to the players allowed to see them, until dismissed.
- Open either discard pile with a tap.
- Give every event a Battle Log line, or list it as deliberately silent (such as phase changes).

**Success:** a test fails when an event type has neither a line nor a listed reason, and hidden cards stay hidden from the other player.

**Result:** all 53 G2 rows are gone from the [gap list](../architecture/gameplay-gaps.md), and the check finds no new ones.

- **Revealed cards:** cards an effect shows the player come up on a sheet, as cards, and stay until the player closes it, whatever happens behind it. When the effect goes on to ask for a pick from the same cards, the question shows them and the sheet does not come up as well.
- **Discard piles:** a tap on either pile opens the same sheet, with the last card first and the Energy in the pile counted by type.
- **Battle Log:** every event has a line in English and Spanish. Three are silent on purpose, and the gap list gives the reason for each. The other player reads that cards were looked at or taken, but not which.
- **The check:** it now fails on an event type with neither a line nor a listed reason, and on a card a player is told about but not shown.
- **To try it:** the prepared match "Revealed cards scenario" (Settings, Developer) opens on a turn with Hand Scope in hand and cards in both discard piles.

The owner reviewed the Spanish wording on 2026-12-22, and the changes are in.

## G3: Results view

- Show the outcome and reason, both players' points and decks, turns played, Knock Outs and damage dealt.
- Keep Play again and Change decks, and add a way to look at the final board and Battle Log.

**Success:** every way a match can end, including a draw and a concede, has a checked results view at all supported sizes.

**Result:** a finished match ends on a results view, drawn and checked for every ending at all 17 sizes, in both languages and both text sizes.

- **What it shows:** who won and why, then each player's deck, points, Knock Outs and damage dealt side by side, and the turns played.
- **What counts:** a Knock Out counts for the other player, whatever caused it. Damage counts the same way, Poison and Burn included, except that damage a player's own cards do to their own Pokémon, such as recoil or a Stadium they played, counts for nobody.
- **When it comes up:** after the hit that ended the match has been seen on the board. After a concede it comes up at once.
- **Looking back:** "Look at the board", Back, Escape or a tap beside the view leaves the final board on screen, where cards and discard piles still open. End Turn then reads "Result" and brings the view back. The Battle Log opens over it.
- **The checks:** `ResultTests` ends matches through the engine by points, no Pokémon left, a concede, Poison, both draws, the turn limit and an empty deck. The size grid draws each ending.
- **For G4:** the view reads its facts from one plain record, `MatchSummary`, which the history can store.
- **To try it:** start a match and concede it from the menu.

The owner approved the Spanish wording on 2026-12-23.

## G4: Match history

- Keep the last 100 results on the device: date, decks, outcome, reason, points and turns.
- Store results as plain facts rather than replays, so a card update can't make them unreadable.
- Open the list from the menu, with an option to clear it.

**Success:** results survive a restart, and a damaged file gives an empty list instead of a crash.

**Result:** the menu opens a list of the last 100 results, which is still there after a restart.

- **What it shows:** who won and why, both decks, the points, the turns played, and the date and time, with the newest match first. The file also keeps Knock Outs and damage dealt, which the list leaves out.
- **What is kept:** every match started from decks that ends with a result, conceded ones included. Prepared matches (Settings, Developer) are left out, and so is a match that was stopped, which has no result.
- **The file:** `match-history.json`, beside the settings. It holds names and numbers, no cards or recordings. A damaged file opens as an empty list and takes new results, and an app that is killed while saving leaves the old file whole.
- **Clearing:** "Clear history" asks first, because the results cannot be brought back.
- **The checks:** `ClientCoreTests` writes and reads every outcome and reason, damages the file in nine ways, and has the session keep a match exactly once. The smoke harness opens the list in new sessions after a full match, in both languages. The size grid draws the list, the empty list and the question.
- **To try it:** start a match, concede it, close the app, open it again and choose "Match history" from the menu.

The owner has still to check the Spanish wording: "Historial de partidas", "Borrar historial", "contra" between the decks, "Puntos", the empty list's text and the question before clearing.

## G5: Engine follow-through

- Test that a failure at any step of an action leaves the player on a clear "match stopped" notice with a way to start a new match, never on a half-finished board that accepts input.
- Write the short authoring guide and its worked examples.

**Success:** injected failures in actions, choices and Checkup all pass that test; the examples load and play in the test suite.

**Result:** a match that cannot go on says so, and the board shows nothing of the step that failed.

- **The guarantee test** (`FailedActionTests`) records matches until 13 kinds of step have come up: the opening, each kind of action, a choice, a Knock Out, and Checkup with its damage and Knock Outs. It then plays each step again with a failure at every point the engine reports. All 117 failures leave the board, the hand and the Battle Log as they were before the step, take no more input, and let a new match start.
- **What it found:** after a failure the table used to be read again, so half an action was drawn, with only a small status line. The table now keeps the last whole board. A match that fails while starting is reported, and the match before it stays playable.
- **The notice:** a stopped match says so over the board, with a New match button. When nothing was lost, such as when only the opponent's decision failed, the notice says the match is paused and offers Try again. Both are checked in the real client in English and Spanish, and joined the size grid. The owner reviewed the Spanish wording on 2026-12-23, and the changes are in.
- **The guide:** [Write your first card](../../cards/authoring-start.md) has one worked example for each common card shape. The tests read the 13 example cards from the page itself, load them and play them. The full guide's own worked example turned out to be refused by the loader; it is corrected and tested too.

## S1: Silver Ocean (C2) release

20 C2 cards are already released. This phase promotes 86 more from `data/cards/review-needed/`: the other 68 C2 cards, 15 promos (P-C-011 and P-C-014 to P-C-027), Wailord ex (B4-037) and Rotom ex (B4-055), which the set reprints, and Milcery (A3B-036), which Alcremie evolves from. The steps are Phases 3 and 4 of the [C2 release audit](../../cards/coverage/c2-release-audit.md):

- The owner reviews the card files, then `ReviewCards` moves them into the released sets and `data/cards-desugared` is regenerated.
- Import the Spanish, French and German text with `tools/localization`. The owner first has to allow `ptcgp-assets.centropkmn.com` in the environment's network settings.
- Rebuild `tools/deck-codes/card-map.json` so alternate-art prints point to their cards, and add artwork as it arrives.
- Check that the client draws a Fire/Psychic Mega ex and a Tool that discards itself, and add a C2 deck or two.

**Success:** all 86 cards are released with Spanish text, and the coverage check includes them with no unlisted gap.

**Result (2026-12-22):** the owner reviewed the 86 cards and they are released, with Spanish, French and German text. The coverage check plays them all and finds no gap. The other 8 cards in review were not Silver Ocean cards (Wurmple, Cascoon and Dustox, the Sprigatito line, Anorith and Armaldo). The same review covered them, so they were released the same day and nothing is left in review. A dual-type card draws both types, and two sample decks use the new cards ([audit](../../cards/coverage/c2-release-audit.md#promotion-2026-12-22)).

## G6: Exit review

| Measure | At the start | Exit target |
| --- | --- | --- |
| Decisions the client can't draw | 0 of 23,877 | 0 |
| Released cards covered by the check | 911 of 918, run by hand | All, in CI, Silver Ocean included |
| Card choices drawn as text rows | 1,170 picks and 342 divisions | 0 |
| Questions without Spanish | 2,523 | 0 |
| Event types with no line and no reason | 30+ | 0 |
| Layout grid violations | 0 | 0, new screens included |
| Startup on the Moto G Power | About 4.3 s to the start screen | No worse beyond normal variation |
| Owner playthroughs | – | 3 full matches on the phone, 2 on Windows |

### G6 result (2026-12-23)

Measured on `main` at af6b728 (G4 merged), from its CI runs and a second run of the coverage check on Linux. The Spanish import, the phone and the Windows matches are from 8bd003f (PR 135). Seven of the eight targets are met, and the owner accepted the eighth, startup, as it is.

| Measure | Exit target | Measured | Met |
| --- | --- | --- | --- |
| Decisions the client can't draw | 0 | 0 of 11,774 | Yes |
| Released cards covered by the check | All, in CI, Silver Ocean included | 1,012 of 1,012, in CI on Linux and Windows: one match each and 4,504 prepared tables | Yes |
| Card choices drawn as text rows | 0 | 0. Rows of text are left for attacks, modes and Energy in the Energy discard pile, which are not cards | Yes |
| Questions without Spanish | 0 | 0, after the import below ([G6-1](#g6-1)) | Yes |
| Event types with no line and no reason | 0 | 0; three are silent on purpose | Yes |
| Layout grid violations | 0, new screens included | 0 over 17 sizes, both languages and both text sizes: 272 tables and 7,448 surfaces, 96,570 texts measured | Yes |
| Startup on the Moto G Power | No worse beyond normal variation | Start screen 4.39–4.45 s against 4.29 s for Milestone 5's build; Start to deal 1.11 s against 1.04 s | No; the slowdown is accepted by the owner (2026-12-23) |
| Owner playthroughs | 3 full matches on the phone, 2 on Windows | 6 on the phone and 2 on Windows, with nothing confusing | Yes |

- **Other checks.** The portable suite passes on Linux and Windows (3,200 tests), with the 1,000-game sweep. The desktop build, the full smoke harness, the native window check and the three Android builds pass.
- **Performance scenario.** Within `clients/perf-budget.json`: 2 full builds, 0 tree walks. The most image memory held at once is 67.3 MiB of the 128 MiB budget. Milestone 5 ended at 47.7 MiB.
- **Phone matches (Moto G Power, 8bd003f, 2026-12-23).** The owner played six matches to their result, four won and two lost, and reported that nothing was confusing and everything worked well. Match history lists all six correctly, and still did after the app was closed, reopened and installed over.
- **Windows matches (8bd003f, 2026-12-23).** The owner played two matches on the desktop client and reported that they went well.
- **Startup (same phone, FullAot arm64 Release).** Medians of 15 launches each, in three alternating pairs of five. 8bd003f against Milestone 5's e7811c2: 4,451 and 4,292 ms to the start screen, 1,111 and 1,038 ms from Start to a deal. The new build was slower to the start screen in every pair, by 463, 339 and 57 ms. A second set the same day gave 4,387 ms for 8bd003f. About 119 ms of the difference is in loading the content (`resources.total`): 1,012 cards instead of 918, their Spanish text and more decks. APK 48,747,402 → 48,931,722 bytes. The owner accepted the slowdown.
- **AOT profile.** `startup.aprof` was recorded again (2,802,599 → 2,898,020 bytes, 22,191 → 22,842 methods) and compared in three more pairs: 4,420 ms with it and 4,387 ms without to the start screen, 1,177 and 1,282 ms from Start to a deal, where single deals vary by 300–400 ms. It does not bring the launch time back, so the committed profile is kept.

<a id="g6-1"></a>**G6-1: English card names in Spanish, fixed.** Every question was worded in Spanish, but 386 of the 1,012 released cards, all from sets before Silver Ocean, had a name, attack, Ability or rules text with none. The client fell back to English inside Spanish sentences: "¿Usar Thieving Incisors?" (B4A-059), the line that says which card is asking, and Battle Log lines such as "Player 2 jugó Quick-Grow Extract". The check missed it, because it compares whole questions. The owner chose on 2026-12-23 to fix it before the exit.

- **Import.** The Spanish text of those cards comes from `tools/localization`, as for Silver Ocean ([record](../../../data/reference/localization/older-sets-es-import.json)). Only displayed text changed. Where the English differed from the source, each difference was looked at: Energy types as words or icons, Stadium action labels, line breaks and italics ([list](../../../tools/localization/older-sets-english-equivalences.json)). Three cards were copied by hand.
- **Corrected.** Vaporeon, Gabite and Garchomp had Spanish that is not on the printed card, such as "Arañazo" for Garra Dragón. They now read as printed.
- **The check** has a new rule, "no Spanish on the card". A released card without Spanish text now fails the build.
- **Not included:** French and German text for these cards. The client offers English and Spanish.

## Owner decisions

Made on 2026-12-22.

| # | Question | Decision |
| --- | --- | --- |
| 1 | Which cards count as covered? | Released cards, including Silver Ocean (C2). C2 cards can be promoted as part of this milestone (S1) |
| 2 | Which rulesets? | `pocket-v4` in full. v1 to v3 keep today's tests |
| 3 | What does "transactional guarantees" mean? | The player never sees or acts on half an action. The engine does not roll back a failed action, which keeps the existing decision that a failure ends the match |
| 4 | What is match history? | A list of results. Watching replays waits, because a card or rules update can make an old recording unplayable |
| 5 | How much engine work? | Only what a listed gap needs, plus G5. No standalone refactor |
| 6 | What comes after? | Card animation, as Milestone 7 |

## Risks

| Risk | Handling |
| --- | --- |
| The check finds more gaps than expected | G0 finishes first and its list sets the size of G1 and G2. Anything over the estimate comes back to the owner before work starts |
| Showing revealed cards leaks hidden information | Use only the events already filtered for each player, and extend the existing hidden-information tests |
| New screens break the layout rules | Each new surface joins the Milestone 5 size grid in the same PR |
| Wording changes disturb saved games or recorded test logs | Questions are stored in saves as English text, so check save hashes and re-record logs only for intended changes |
| Silver Ocean waits on the card review or the network setting | Both are asked for when G0 starts. No other phase waits on S1; only the exit review does |
| Scope grows into animation or recovery | Both stay out; new needs go to the next milestone |
