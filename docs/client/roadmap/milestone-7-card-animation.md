# Milestone 7: card animation

**Status:** Done on 2026-12-26. Accepted by the owner on 2026-12-23.
**Follows:** [Milestone 6: gameplay completeness](milestone-6-gameplay-completeness.md), closed 2026-12-23.
**Next:** [Milestone 8: deck builder and match setup](milestone-8-deck-builder.md).

## Goal

Make every card visibly travel from where it was to where it goes, and play an attack in the order it happened. The rules engine stays in charge: motion only shows what has already been decided, and a tap finishes it at once.

## Starting point

Cards jump today. When the engine finishes a step, the table is redrawn in its final state, and only the damage, healing, Knock Out and coin markers fade or pop (`FeedbackPresenter.cs`).

120 simulated `pocket-v4` matches with the sample decks, on main at `a9ff3b5`, recorded what the client would be told at each of 6,848 steps:

| Finding | Measured | What it means |
| --- | --- | --- |
| Many steps contain several things | 34% of steps | The player sees the end, not the order |
| Attacks contain the most | 3.9 things on average over 1,046 attacks | Hit, Knock Out, point and promotion need to be played one after another |
| An attack often includes the next turn | 57% of attacks | The turn change and next draw appear together with the hit |
| Some moves are not named in the events | All 122 switches caused by a card | The client must compare the board before and after, or the engine must say more |
| Played Trainers are named by type, not by copy | Every `TrainerPlayed` | Two copies in hand can't be told apart from the event alone |

The AI never retreated in these matches, so retreat needs a prepared match of its own. The count covers what the client is told, not drawn screens.

Three things needed for motion already exist:

- **Positions.** `TableGeometry` (Milestone 5) gives every card's place, and `TableGeometry.Compare` follows each card from one board to the next.
- **Kept cards.** Since Milestone 4, a card that hasn't changed is not redrawn.
- **A pause between AI moves.** Each opponent move stays up for at least 0.9 seconds (`App.OpponentPacing`).

## What moves

The owner kept these times as the default after trying them on the reference phone (A0, 2026-12-23). The player can choose another speed in Settings (A4).

**Changed on 2026-12-24:** the owner described how each move should look in [How the animations should look](milestone-7-animation-spec.md). Where that differs from this table, that document wins. The table is what the phone trial showed first.

| What happens | Motion | Time |
| --- | --- | --- |
| Draw | Card slides from the deck to the hand and turns face up; the opponent's stays face down | 0.25 s |
| Play a Basic | Card goes from the hand, or from the finger, to its Bench slot | 0.25 s |
| Evolve | The new card lands on the old one | 0.3 s |
| Attach Energy or a Tool | It travels to the Pokémon | 0.25 s |
| Play a Trainer | Card shows in the middle of the table, then goes to the discard pile | 0.6 s |
| Retreat, switch or promote | The two Pokémon trade places | 0.3 s |
| Attack | The attacker lunges, and the target shakes as its HP drops | 0.5 s |
| Knock Out | The card gets its KO stamp, then goes to the discard pile or hand | 0.6 s |
| Point | It travels to the player's score | 0.3 s |
| Shuffle, deal and reveal | Short deck shuffle; opening cards are dealt and turned over | Up to 1.5 s |

An attack that Knocks Out the Active Pokémon plays in this order: lunge, hit, Knock Out, point, promotion, turn change, draw. It plays in full, about 6 seconds at Normal speed (owner, 2026-12-24; the plan first allowed 2.5).

## How it works

1. The engine finishes a step and publishes the final board, as it does now.
2. A new part of `PocketEngine.Client.Core` compares the old and new boards, reads the ordered events, and writes a motion plan: which cards move, where, and in what order.
3. The table plays the plan on a layer above the board. Each slot keeps its old picture until its turn in the plan.
4. When the plan ends, or is cut short, the table shows the published board and accepts input.

The plan has no UI code, so it can be tested for every card without a window.

### Rules

- **The final board always wins.** An event the plan doesn't know, a resize, a new match or the app going to the background jumps straight to it.
- **Hidden stays hidden.** The plan sees only what that player may see. The opponent's draw is a card back, and inspecting a card never shows a result that hasn't played yet.
- **No early or stored input.** Moves are blocked while motion plays, as decided on 2026-11-29. The menu and card inspection stay open.
- **Motion comes from data.** Times and styles live in a data file beside `table.json`. No card has its own animation code.
- **No new packages.** Avalonia 12.2.1 has the animation features this needs. A0 checks how they perform on the phone.
- **Every PR stays green.** The portable suite, the smoke harness and both Release builds pass at every PR.

**Out of scope:** sound, foil and particle effects, the [energy effects](milestone-7-animation-spec.md#energy-effects-for-a-later-milestone) and special effects per attack or type, which are for a later milestone, AI thinking pauses, replay viewing and session recovery.

## Phase status

These phases are Milestone 7's own. They are not the A0–A5 phases of the [cross-platform roadmap](cross-platform-client-roadmap.md).

| Phase | Result | Effort | Needs | Status |
| --- | --- | --- | --- | --- |
| A0 Phone trial | Best drawing method chosen, times tuned with the owner | 1–2 days | – | Done |
| A1 Motion plan | Every board change becomes an ordered plan, checked for all released cards | 3–4 days | – | Done |
| A2 Single moves | Draw, play, evolve, attach, discard, retreat and switch move on the table | 3–5 days | A0, A1 | Done |
| A3 Attacks and chains | Attack to next turn plays in order, for both players | 3–4 days | A2 | Done |
| A4 Match start and settings | Deal, reveal, shuffle, and the motion settings | 2–3 days | A2 | Done |
| A5 Polish and exit review | The owner's polish list done, targets measured, matches played by the owner | 2–4 days | All | Done |

Effort is focused engineering time including checks, about 14–22 days in total. It is provisional, not a schedule. Statuses are Not started, Started and Done. A phase is Done when every success criterion has executed evidence or the owner records a scope change.

A0 and A1 can run side by side, and so can A3 and A4. If the milestone has to shrink, the shuffle and deal in A4 go first.

## A0: Phone trial

Move one, two and ten real cards on the Moto G Power with two drawing methods, and measure both. This comes first because dragging a card measured about 33 ms per frame there in [Milestone 4](milestone-4-client-foundations.md), half the speed of the rest of the table.

**Success:** one method meets the frame target below, or the owner chooses a lower target from the measured numbers.

### Measured on 2026-12-23

Moto G Power (2022), Android 12, screen at 60 Hz, FullAot build of `f3a03052`. Hand cards crossed the prepared turn's table for 2 seconds at a time. Two runs, each with three counted rounds after a warm-up. The numbers are the times between frames the phone showed, in ms, as run 1 / run 2.

| How the card moves | Cards | Median | 95% | Worst | Getting the cards ready |
| --- | --- | --- | --- | --- | --- |
| Laid out again every frame, as dragging does (reference) | 1 | 16.54 / 16.53 | 16.88 / 16.94 | 33.30 / 18.17 | 26 / 27 |
| | 2 | 16.53 / 16.53 | 16.90 / 16.95 | 32.83 / 33.32 | 53 / 53 |
| | 10 | 16.53 / 16.54 | 17.55 / 17.09 | 49.52 / 33.18 | 237 / 248 |
| The card itself, moved by the compositor | 1 | 16.54 / 16.54 | 16.99 / 17.06 | 33.35 / 33.34 | 26 / 27 |
| | 2 | 16.54 / 16.54 | 17.09 / 16.93 | 18.50 / 33.25 | 52 / 55 |
| | 10 | 16.54 / 16.53 | 17.39 / 17.36 | 33.34 / 33.89 | 223 / 224 |
| A picture of the card, moved by the compositor | 1 | 16.54 / 16.54 | 17.16 / 16.98 | 33.56 / 33.11 | 55 / 59 |
| | 2 | 16.54 / 16.53 | 17.14 / 17.06 | 33.20 / 18.51 | 100 / 93 |
| | 10 | 16.54 / 16.53 | 17.13 / 16.98 | 32.99 / 33.83 | 453 / 472 |

- **Every method meets the frame target**, so smoothness does not decide between them.
- **Method for A2: the card itself, moved by the compositor.** It needs about half the preparation of a picture, and unlike the reference it is not laid out again each frame. The picture stays the fallback.
- **Preparation is what A2 has to hide.** Making a new card took about 25 ms, more than one frame. The trial waits in 15 ms steps for each card in turn, so this is an upper figure. A2 should move the card already on the table where there is one, and make any other card before its motion starts.
- **The first moving frame** came 38–51 ms after the start (median of each case), with the cards already drawn.
- **The 33 ms of a real drag is not explained by moving the card**: the reference moves it the same way at 16.5 ms. The trial has no touch input or play zone, and its cause was not looked for here.
- The phone's 90 Hz mode, heat over a long match and the new board being drawn at the same moment were not measured.

**Times (owner, 2026-12-23):** the planned times stay as the default, and the player gets a speed setting. The owner found the moves functionally strong; how they look is refined in A5, once the whole system works.

### The owner's movements, measured on 2026-12-24

The same phone, FullAot build of `d4bc234d`, playing [the owner's movements](milestone-7-animation-spec.md) without their energy effects. Two runs, each with three counted plays after a warm-up, in ms, as run 1 / run 2. Every move met the target in both runs.

| Move | Median | 95% within | Worst | Frames over 33.5 ms |
| --- | --- | --- | --- | --- |
| Draw | 16.58 / 16.56 | 33.22 / 33.14 | 34.58 / 35.19 | 3 / 4 |
| Draw 2 | 16.59 / 16.56 | 33.12 / 33.36 | 50.76 / 49.92 | 5 / 9 |
| Play | 16.52 / 16.55 | 17.56 / 17.81 | 33.21 / 33.67 | 0 / 1 |
| Evolve | 16.55 / 16.54 | 17.60 / 16.97 | 33.26 / 33.41 | 0 / 0 |
| Energy | 16.54 / 16.53 | 17.70 / 16.97 | 34.31 / 32.83 | 2 / 0 |
| Trainer | 16.57 / 16.58 | 33.34 / 33.28 | 99.68 / 49.96 | 5 / 7 |
| Switch | 16.55 / 16.54 | 32.55 / 33.01 | 33.18 / 33.45 | 0 / 0 |
| Attack | 16.54 / 16.54 | 17.76 / 18.23 | 34.44 / 33.45 | 1 / 0 |
| Knock Out | 16.54 / 16.54 | 17.07 / 17.30 | 33.03 / 34.90 | 0 / 1 |
| Point | 16.54 / 16.55 | 17.19 / 31.00 | 34.21 / 35.73 | 1 / 3 |
| 2 points | 16.54 / 16.54 | 17.11 / 17.21 | 34.26 / 33.57 | 1 / 1 |
| Whole attack | 16.54 / 16.54 | 17.18 / 17.22 | 48.41 / 34.16 | 1 / 1 |

- **Trainer and Draw are the tightest.** Their 95% is close to the 33 ms limit. Both fill the screen with a card that turns, and the turn is set from the UI thread on each frame, which is the likely cause and has not been confirmed. A2 should look at that first.
- **The first play after opening the app is rougher.** It is left out of the table as warm-up. Draw then paused for up to 132 ms, and getting a move's cards ready took up to about 0.4 s. A2 should prepare the large card before it is needed.
- **A whole attack took about 5 seconds** at Normal speed, against the estimate of 6. The trial does not lower the HP or fill the score bar.

**After the owner's notes, the same day** (build of `723a9eda`: a real lift and drop with a shadow, and a lower, slanted attack banner). Every move met the target in both runs again. These changed:

| Move | Median | 95% within | Worst | Frames over 33.5 ms |
| --- | --- | --- | --- | --- |
| Play | 16.55 / 16.55 | 33.30 / 33.07 | 33.84 / 33.31 | 1 / 0 |
| Evolve | 16.55 / 16.56 | 33.16 / 33.12 | 49.85 / 33.76 | 3 / 3 |
| Switch | 16.54 / 16.58 | 33.27 / 33.18 | 36.51 / 33.44 | 2 / 0 |
| Attack | 16.54 / 16.55 | 32.19 / 31.84 | 33.27 / 34.79 | 0 / 2 |
| Whole attack | 16.54 / 16.54 | 17.34 / 17.57 | 33.45 / 33.45 | 0 / 0 |

- **Play and Evolve skip more frames than before**, about 1 in 10. The soft shadow, drawn again each frame, is a possible cause that has not been tested. A2 should try a shadow drawn once as a picture.
- **In Play, the tall hand card and the wide board card are both seen** for about 0.05 s as one fades into the other.
- **A whole attack now takes about 5.5 seconds** at Normal speed.

## A1: Motion plan

Build the comparison and the ordering, and add the missing detail to the engine's events: which Pokémon switched, and which copy of a Trainer was played. Check first whether that affects saved matches and recordings.

**Success:** in Milestone 6's coverage check, every visible card change for all 1,012 released cards is in a plan, every plan ends on the published board, and no plan contains a card that player may not see. A new card that breaks this fails the build.

**Result (2026-12-23):** met. The [motion plan](../architecture/motion-plan.md) is made and checked for both players in every match and prepared table of the coverage check:

- 257,450 plans over all 1,012 released cards. Every visible change is in a plan, every plan ends on the published board, and none names a card its player may not see.
- An attack that Knocks Out plays in the order given above, and no plan is longer than the 2.5 seconds first planned. A3 raises that limit, so that a whole attack plays in full.
- The two event additions leave saved matches and recordings alone, because those hold no events. In the reference logs of 48 seeded matches, nothing else changed.

Nothing on screen moves yet. That is A2.

## A2: Single moves

Add the motion layer and the moves above. A dropped card continues from the finger instead of restarting from the hand.

**Success:** tapping, resizing, backgrounding and conceding in the middle of a move all leave the correct board, at all 17 layout sizes.

**Result (2026-12-24):** met. How it works is in the [motion plan](../architecture/motion-plan.md#on-the-table).

- **Cut short:** 68 moves were ended by a tap, another size, the background or a concede, across all 17 layout sizes. Each left the board the engine published, compared with a table drawn from scratch.
- **On the Moto G:** a prepared match with the real opponent, played several times over in two runs (build of `247b1400`). Every move met the target: medians of 16.5 to 16.9 ms, and 95% within 33.5 ms. None of the 228 moves had a pause over 60 ms, and the longest gap between frames was 50 ms.
- **After the review fixes** (build of `5531453c`): every move met the target again and none of 152 was skipped for a late picture or first frame. One of 114 moves had a pause over 60 ms (99 ms, cause unknown). Evolutions took the longest to get ready, up to 468 ms, under the limit of 800 ms.

What the phone showed on the way:

- **Drawing other cards during a move made it pause.** In the first measurement, 86 of 228 moves had a pause over 60 ms, mostly 100 to 165 ms. Each went with a full garbage collection. With cards that are not needed yet drawn only once the others rest, it was 1 of 114, and then none.
- **The opponent can think while cards move.** Making it wait changed nothing, so the engine works ahead and only publishes after the cards rest.
- **Moving a picture of a card instead of drawing it each frame** made no clear difference overall (2.1% of frames over 33.5 ms, against 2.2%). It is kept, because Evolve ran more evenly with it.

Left for later:

- A new card in the hand can be without its picture for up to 0.1 s, and for up to 0.25 s when a match starts (A4 or A5).
- "Waiting for opponent…" still greys the table for about a second around an attack, which jumps until A3 (fixed there).
- The HP on a Pokémon switched to the Active Spot changes size as it lifts (A5).
- The time from a tap to the finished board was not measured on the phone (A5).

## A3: Attacks and chains

Play the parts of an attack in order, for both players, together with the existing damage, Knock Out and coin markers. The opponent's next move and the results view wait for the chain to finish. A chain is longer than the 3-second display watchdog, so the watchdog has to allow for one that is playing, and the 2.5-second `longest` in `motion.json` (A1) goes up.

**Success:** prepared matches cover Weakness, Bench damage, a double Knock Out, coins, Poison at Checkup and the last point, and each plays in the engine's order.

**Result (2026-12-24):** met.

- **The prepared matches:** all six play in the engine's order for both players. At each moment every card shows the damage it had then, the score changes with its point, and the result opens after the chain. A tap in the middle of each leaves the published board.
- **In full:** a Knock Out with its point, promotion and the opponent's draw takes 5.6 seconds, and an attack with two Knock Outs takes 8.7. Chains with an attack, a Knock Out or points may take 9 seconds, and all others keep the 2.5 seconds of A2.
- **The display watchdog** and the opponent's next step allow for a chain that is playing. This is tested with the longest one at Slow.
- **On the Moto G** (build of `81bc406`): a prepared match with attacks, played in two runs. Every attack met the target both times: medians of 16.5 to 16.6 ms, 95% within 33.4 ms, and no gap over 51 ms. No move was skipped, and the longest preparation was 479 ms. One Stadium move of the 120 moves had a pause over 60 ms (99 ms, cause unknown) and missed the target in that run.

What the phone showed, both fixed since:

- **The damage on a card went out for a quarter of a second** when the cards came to rest. The card of the motion lies over the table's own until that has its pictures, and covered the new marker. The marker of the motion now stays as long as the card does.
- **"Waiting for opponent…" still flashed** between other moves of the opponent, 7 times in 178 seconds and for 0.4 seconds at most, though never around an attack. The notice came after 1 second, and the opponent rests for 0.9. It now comes after 2 seconds, counted from when the cards rest.

**After the fixes** (build of `1627103`): in a 178-second recording the damage stayed until it faded after every attack without a Knock Out, and "Waiting for opponent…" did not show at all. In one measured run every attack met the target again and none of its moves was skipped.

Left for A5:

- Two of the 60 moves in that run, both attacks with a Knock Out, had one pause over 60 ms (66 and 100 ms, cause unknown). The two runs before had none in an attack.
- The Stadium move missed the target by a little in two of the three runs: 95% within 34.4 and 33.9 ms, against 33.5. It is played only once in a run that counts.
- The opponent's deck count changes at the end of a chain, not as each card is drawn.

Found on the way: when an attack Knocked Out the Active Pokémon and also damaged the Bench (Articuno ex's Blizzard), the engine asked for the new Active Pokémon before the Bench damage. Fixed in the engine since: the new Active Pokémon is chosen after all of the attack.

**With the settings of A4:** Reduced plays an attack in the same order. The attacker stays on its place, nothing shakes, and the banners, the KO stamp and the marks fade in and out. All six prepared matches are checked in both modes.

## A4: Match start and settings

Animate the deal and the reveal, and add Motion to Settings: Full or Reduced. Reduced swaps travel for short fades and keeps the order. Its first value follows the device's own setting where the app can read it.

Add Animation speed too: Fast (0.7 times the planned times), Normal (the planned times, the default) and Slow (1.5 times). It is one factor over the times in the data file, applied when a plan is played, so the order and every plan stay the same. Slow makes a 6-second chain about 9 seconds.

**Success:** both settings survive a restart and are in English and Spanish, a full match plays in both modes, and the longest chain plays at Slow without the display watchdog firing.

**Built on 2026-12-24.** How it works is in the [motion plan](../architecture/motion-plan.md#the-deal).

- **Match start:** both decks are shuffled, the hands are dealt a card to each player in turn, and the player's own turn face up on the way (1.3 s). The opponent's Pokémon go to their places face down. After Ready, the player's cards go from the tray to their places, and the opponent's turn over.
- **Banners:** "Boards revealed" shows as the cards turn over. The first-turn limits wait until the first draw is in the hand.
- **The blank hand at the start** that A2 noted: the deal now waits for the cards' pictures. On the phone, no dealt card was blank.
- **Settings:** both survive a restart, are in both languages, and change the next move.
- **Confirmed by the owner** after a short playtest of a preview build on the Moto G (2026-12-24): the times of the shuffle (0.4 s), deal (1 s), placement (0.5 s, and 0.12 s for each further card) and reveal (0.5 s), and how each looks.

**After the owner's review, the same day:** the match session now remembers that a deal was started, so a table that Android makes again in the middle of one does not start it over. With Reduced, a played Trainer is now seen to go where it is put away, such as Lucky Ice Pop back to the hand.

Known gap: when the opponent's Lucky Ice Pop goes back to their hand, neither mode shows the card. It is on no board the player is sent, so the table has no picture of it.

**The longest chain at Slow** (with A3 in): the prepared double Knock Out takes 11.1 seconds as the attacker sees it and 12.8 as the opponent does. The display watchdog did not fire, and it does fire after 3 seconds when the allowance for cards on their way is taken out. Two whole matches at Slow reached their result with no watchdog and no skipped move.

**On the Moto G** (2026-12-24, build of `8f691791`, `Measure-AndroidMotion.ps1 -Workload opening`): every move of the match start met the target in both runs, none was skipped, and no counted round had a pause over 60 ms.

| Move | Median | 95% within |
| --- | --- | --- |
| Shuffle and deal, with the opponent's cards laid down | 16.5 ms | 17.2 and 17.5 ms |
| Placing, reveal and first draw | 16.5 ms | 33.1 and 33.2 ms |

Getting the pictures of a deal ready took up to 0.6 s, within its 1.5 s. In the first run, the deal of the warm-up round had two pauses, of 83 and 348 ms; the second run had none. A `match` run on the same build met the target for every move, with one pause over 60 ms (a Stadium, 99 ms).

**Found in the recording, and fixed after it:** after Ready, the placed card was nowhere for up to 0.33 s, because the tray was hidden while the card's picture was made. The tray now keeps its cards until they leave it. A second recording (`cd486512`) showed no gap in any of four rounds. It did show a light patch where the hand's cards had been, for up to 0.1 s while the tray waits. The table is now no longer dimmed in that time. That last change is checked on the drawn table only.

Left for A5: the first deal after a start stopped once for about 0.35 s in two of three measured runs (cause unknown), both deck counters change at the end of the deal, not with each card, and a card put in the tray can be without its picture for about 0.06 s.

## A5: Polish and exit review

Polish comes first: easing, overlaps, the look of a hit and a Knock Out, and single times, from the owner's list after playing with the finished system. The measurements come after it, so they cover what ships.

| Measure | At the start | Exit target |
| --- | --- | --- |
| Visible card changes with no motion and no listed reason | All of them | 0 across all released cards |
| Plans that end on a different board or show a hidden card | – | 0 |
| Frame time on the Moto G Power while cards move | Not measured; dragging was about 33 ms | Median 20 ms or less, 95% within 33 ms |
| Longest ordinary attack chain, at Normal speed | – | About 6 s |
| Wait after a tap to finish | – | Under 0.1 s |
| Startup on the Moto G Power | 4.39–4.45 s to the start screen | No worse beyond normal variation |
| Owner playthroughs | – | 3 matches on the phone and 2 on Windows, one with Reduced |

**Started on 2026-12-24** with what the earlier phases left. The owner has nothing for the polish list (2026-12-25). `Measure-AndroidMotion.ps1 -Workload finish` is new for the time from a tap to the finished board.

- **Pauses on the phone.** The saved A3 and A4 measurements show where they were. The first deal stopped for 347 and 348 ms at the same moment, about 1.4 s in, in the two runs that followed an install, and not in the one that did not. Two of four Stadium moves stopped for 99 ms as the board's picture of the card first shows. The compositor makes no picture of a control that is not to be seen, so a card's was made in the frame that first showed it. Every card is now drawn once, too small and faint to be seen, before the first one leaves. Those of 66 to 100 ms in four other moves have no known cause.
- **Counters.** The number on a deck changes as each card leaves it, in the deal too, and the discard pile's once the cards are there.
- **HP on a switch.** Both Pokémon keep the look of the place they leave until they cross, and then change to that of the place they go to.
- **Late pictures.** A card drawn at a new size, such as one put in the tray, shows the art it has at another size until its own is decoded.

**First measurements on the Moto G Power (2026-12-25, build of `b6e425e`).** Five runs of matches and openings and one of taps to finish:

- **Pauses:** the first deal after an install no longer stops, in two runs that followed one. The only two pauses over 50 ms, of 66 and 50 ms, came in one Knock Out attack. No move was skipped.
- **Frame time:** medians of 16.5 to 16.7 ms. The 95% was within 33.5 ms for every move but one: 33.9 ms for Turn and Draw in one opening of three. `Hit` missed the script's share of frames counted (0.898 against 0.9) in both match runs, with every frame within 18.3 ms.
- **Startup:** 4.38 s to the start screen, the median of 15 launches, against 4.39–4.45 s.
- **Attack chain:** 6.9 s for a Knock Out in an attack that also draws cards. An ordinary one takes 5.6 s (A3).
- **A tap to finish took 288 ms** (median of 50), 559 at worst, against under 100. Printed cards for later were made as soon as the motion was over, before the board was drawn. They now wait for it.
- **Blank art:** in a screen recording, dealt cards turned face up without their art, for up to 1.3 s. A card that is nearly edge on counted as out of sight, and let its picture go. A card on its way now keeps it.

**With both fixes (build of `fccacdb`, same day):**

- **Blank art:** none in four deals in a recording. The opening and match runs met the target for every move, with no pause over 51 ms and no skipped move.
- **A tap to finish:** 100 ms (median of 51), 95% within 207 and 356 at worst. The slowest were the Knock Out chains.

The board takes the phone that long to draw, so a tap now first puts every card where it ends, which takes one frame, and the board is drawn under them after it.

**With that (build of `96281cb`, 2026-12-26):** after a tap, every card is where it ends in 42 ms (median of 51), 95% within 93. One took 134 ms, in the longest Knock Out chain. The board under them, which takes the next move, comes at 154 ms (median), 366 for 95% and 436 at worst. In a recording of 16 taps no card blinked, doubled, jumped back or was without its art. The damage on a card went out for about 0.4 s after a tap and came back, because the board faded it in anew. It is now there at once, which is checked on the drawn table only.

### Exit review (2026-12-26)

| Measure | Result | Met |
| --- | --- | --- |
| Visible card changes with no motion and no listed reason | 0 in 257,450 plans over all 1,012 released cards (A1). One known gap in what is drawn: the opponent's Lucky Ice Pop goes back to their hand unseen (A4) | Yes, with that gap |
| Plans that end on a different board or show a hidden card | 0 in the same plans; the check runs on every build | Yes |
| Frame time on the Moto G Power while cards move | Median 16.5–16.7 ms, 95% within 33.5 ms, with one move at 33.9 ms in one run of the first build | Yes |
| Longest ordinary attack chain, at Normal speed | 5.6 s; 6.9 s when the attack also draws cards | Yes |
| Wait after a tap to finish | 42 ms until every card is where it ends (one of 51 took 134 ms); 154 ms until the next move can be made | Yes for what is seen, no for the next move |
| Startup on the Moto G Power | 4.38 s to the start screen | Yes |
| Owner playthroughs | All 5 matches played, on the phone and on Windows, Reduced included (2026-12-26, build of `e02c24b`): "they look good" | Yes |

A5 and the milestone are Done. The owner played the matches after being told of both times for a tap to finish. Left as they are: the wait for the next move after a tap, and the opponent's Lucky Ice Pop.

## Owner decisions

Made on 2026-12-23.

| # | Question | Decision |
| --- | --- | --- |
| 1 | What does a tap do while cards are moving? | It finishes the motion at once and does nothing else, so no move is made on a board the player hasn't seen |
| 2 | May the opponent's turn take longer? | Yes. First about 1–2 seconds more on a turn with an attack; since 2026-12-24 the whole attack plays in full, about 6 seconds. These are estimates; a typical turn takes about 4 seconds now |
| 3 | Is motion on by default? | Yes, unless the device asks for reduced motion. This replaces the scene spec's default of off |
| 4 | How showy should it be? | Card movement, turns and banners as in the [animation description](milestone-7-animation-spec.md) (2026-12-24). Energy effects are for a later milestone |
| 5 | May A1 add detail to engine events? | Yes, only the two additions named there, with no change to the rules |
| 6 | May the player choose the speed? | Yes: Fast, Normal and Slow in Settings, with the planned times as Normal, the default |

## Risks

| Risk | Handling |
| --- | --- |
| The phone can't move cards smoothly | A0 finds out before anything is built on it. Moving a ready-made picture of the card is the fallback |
| Drawing the new board causes a stutter as motion starts | Draw first, then start the motion, and measure the first frame separately |
| Motion makes the game feel slow | Short times, overlap, tap to finish, and the owner's check in A0 and A3 |
| The 3-second display watchdog fires during a long chain | A3 makes it allow for a chain that is playing, and tests the longest one |
| Existing checks slow down or become unreliable | Checks run on a controlled clock and can finish motion instantly |
