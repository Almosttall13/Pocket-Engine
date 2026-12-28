# Milestone 9: energy effects and motion everywhere

**Status:** Done on 2026-12-28. Accepted by the owner on 2026-12-27.
**Follows:** [Milestone 8: deck builder and match setup](milestone-8-deck-builder.md), closed 2026-12-27.
**Next:** [Milestone 10: a stronger computer opponent](milestone-10-stronger-opponent.md).

## Goal

Add the energy effects left out of Milestone 7, and give motion to everything that still appears or changes at once: match moments, setup, menus, decks and results.

## Starting point

Cards already travel, and attacks play in order. These parts do not move yet, as read in the code on main at `116ab99`:

| Today | Where |
| --- | --- |
| Coins appear with their result already showing | `FeedbackPresenter.Coins` |
| Using an Ability shows nothing of its own; only the Battle Log says so | `TableEvents.Still` |
| The turn passes with nothing to see | `CardMotion.Still` |
| HP jumps to its new number, and a condition is simply there | `MotionScript.Attack.cs` |
| In setup, a tapped Pokémon jumps to its spot | `BattlefieldView`, `OpeningDraft` |
| A card dropped where it can't go vanishes from the finger | `TableInteraction.ClearReleased` |
| Opened cards, menus, decks and the result appear at once | `OverlayHost`, `ResultSheet` |

60 simulated `pocket-v4` matches with the built-in decks show how often each moment comes up:

| Moment | Per match | What it means |
| --- | --- | --- |
| Turns | 11.7 | The turn banner has to be the shortest |
| Attacks | 8.5 | The effect must fit the time an attack takes now |
| Evolutions | 4.3 | Room for a richer effect |
| Abilities | 3.7, both players together | Room for a short banner |
| Coin flips | 1.8, and 92% have three coins or fewer | Coins can land one by one |
| Special Conditions | 0.2 | Rare. The owner asked for an effect of its own for each (2026-12-27) |

## What gets animated

The energy effects are the owner's, from the [animation description](milestone-7-animation-spec.md#energy-effects-for-a-later-milestone). The owner accepted the rest as proposed. All times are starting values, to be tuned on the phone.

### Energy effects

| Where | Effect | Added time |
| --- | --- | --- |
| Evolve | White-blue streaks rush in, the card whites out, regains its colors as it drops, and streaks shoot up as it lands | Up to 0.5 s |
| Trainer, Stadium, Tool | A yellow, green or purple burst | None |
| Attack | Energy shoots from the sides of the card as it lands, in the color of the attack's Energy | None |
| Knock Out | A beam shoots to the discard pile as the stamp fades | None |

### Match moments

| Where | Motion | Time |
| --- | --- | --- |
| Coins | Each coin flips in the air and lands on its result, one after another | 0.6 s, plus 0.25 s for each further coin, 2 s at most |
| Ability | The Pokémon glows, and a plaque that looks like the Ability on its card comes out of it, so that it is not taken for an attack | 1 s |
| Turn change | A banner says "Your turn" or "Opponent's turn" | 0.7 s |
| HP | The number counts down or up during the hit or the healing | None |
| Special Condition | The card is tinted in its color, and Zs, electricity, bubbles, spirals or flames come off it (owner, 2026-12-27). Its marker fades when it ends | 1.4 s, 0.3 s when it ends |

### Setup and hand

- **Placing a Pokémon:** a tapped card glides from the hand to its spot, and back when it is returned.
- **A drop that doesn't count:** the card or Energy glides back to where it came from.
- **Opening the hand:** the cards rise and spread, and close the same way.

### Menus, decks and results

- **Reading a card:** it grows from its place, on the table and in the card lists, and shrinks back.
- **Menu, Settings, Battle Log and New match:** each slides in from its own edge, and the background dims with it.
- **Card browser and decks:** the screen fades in with a small rise.
- **Deck editor:** an added card pops into the row, a removed one shrinks away, and the others close the gap.
- **Result:** a win gets a gold burst and a loss a quiet fade. Points, Knock Outs and damage then count up.

## Phase status

| Phase | Result | Size | Needs | Status |
| --- | --- | --- | --- | --- |
| E0 Phone trial | Bursts, streaks, a glow and a beam run on the Moto G Power, and one way of drawing them is chosen | Small | The phone | Done: every effect meets the target, and [each streak is a picture moved by the compositor](../../../clients/README.md#motion-trial) |
| E1 Energy effects | All effects in the first table play in real matches | Large | E0 | Done: every build checks each effect for both players, and the flashes. [How they are drawn](../architecture/motion-plan.md#energy-effects). On the phone no move paused for more than 60 ms, the first time included ([measurements](../../../clients/README.md#motion-trial)) |
| E2 Match moments | Coins, Abilities, turns, HP and conditions | Medium | – | Done: [how they are drawn](../architecture/motion-plan.md) |
| E3 Setup and hand | Placing, returning, a failed drop and opening the hand | Medium | – | Done: [how it works](../architecture/motion-plan.md#what-the-player-does-before-the-engine-hears-of-it) |
| E4 Menus, decks and results | Cards, sheets, screens, the deck row and the result | Medium | – | Done: every build closes each of them halfway through. [How it works](../architecture/motion-plan.md#menus-decks-and-the-result). The owner accepted its looks on 2026-12-27. On the Moto G it runs at 60 frames a second, with one late frame as the menu, New match or a card that is read starts ([measured](../../../clients/README.md#motion-trial)) |
| E5 Polish and exit review | The owner's list, then measurements and playtest | Small | All | Done: whole moves stay within three flashes a second, also at Fast (a Trainer that draws two cards broke that at every speed before), and the phone trial can measure coins, Special Conditions, setup and what closed cards leave in memory. On the phone, all but the glides of setup and the hand meet the frame target ([measured](../../../clients/README.md#motion-trial)); those have the median, but some have late frames. The owner's playtest passed on 2026-12-28 |

E0, E2 and E3 can start side by side. E4 is best after E3, because both need the same small motion helper. The Ability's glow and the win burst start plain and take their effect from E1. If the milestone has to shrink, E4 goes first.

### Success criteria

- **E0:** every effect meets the frame target below while a card moves, or the owner accepts a simpler look from what the trial shows.
- **E1:** each effect plays for both players and for every released card, with no code for a single card. No effect flashes more than three times in a second.
- **E2:** the motion coverage check includes Abilities. Coins never show their result before they land, and HP ends on the published number.
- **E3:** checked at all 17 layout sizes in both languages. A resize, the background or a quick second tap leaves the correct board.
- **E4:** every sheet and screen takes input from its first frame, and closing one halfway through leaves nothing behind.
- **E5:** every exit target below has a measured result.

## Rules

- **The Milestone 7 rules stay.** The published board always wins, hidden cards stay hidden, and a tap finishes match motion at once.
- **Menus never make you wait.** Their motion takes 0.2 s or less and never blocks input. The result's count-up can be skipped with a tap.
- **Settings apply everywhere.** Animation speed changes all of it. Reduced motion turns bursts, glows and slides into short fades or nothing.
- **Looks come from data.** Colors, amounts and times sit in `motion.json`.
- **No rule changes and no new packages.** The engine already reports Abilities; the app only has to pass them on to the table.
- **Every PR stays green.**

**Out of scope:** sound and vibration, foil cards, a special effect for a single attack or card, and replays.

## Exit targets

| Measure | Now | Target |
| --- | --- | --- |
| Frame time on the Moto G Power, effects included | Match, coins, conditions and Abilities: median 16.5–17 ms, 95% within 33.5 ms, but for one match run of five at 21.5–22 ms. Setup and the hand: median 16.5–16.9 ms, 95% within 33–50 ms | Median 20 ms or less, 95% within 33.5 ms |
| Ordinary Knock Out attack at Normal speed | 6.6 s with its promotion, turn banner included (5.6 s before this milestone) | About 6 s, turn banner included |
| Time until every card is in place after a tap | 51–57 ms (median), 95% within 88–101 ms | Under 100 ms |
| Startup on the Moto G Power | 4.49 s, against 4.47 s for the Milestone 8 build in the same sitting (medians of 16 launches each). It was 0.17 s slower before the start screen stopped waiting for `motion.json` | No worse than 4.43 s beyond normal variation |
| Flashes in any second | 3 at most in every prepared move, from start to end at Fast speed. Checked on every build | 3 at most, checked on every build |
| Owner playtest | Passed on Windows and the Moto G (2026-12-28, build of `2909631`) | 3 matches on the phone and 2 on Windows, one with Reduced, and one deck edited on each |

**Exit review (2026-12-28):** every target has a measured result. Two are missed. The owner was told of both before the playtest, and passed it:

- **Setup and the hand** have some late frames: 95% are within 33–50 ms, where the target is 33.5.
- **An ordinary Knock Out attack** takes 6.6 s, where the plan aims at about 6.

A tap also takes 101 ms instead of 100 for 95% of moves in one of two runs; its median is 51–57.

## Risks

| Risk | Handling |
| --- | --- |
| Glows and particles are too slow on the phone | E0 comes before E1. Ready-made pictures moved by the compositor are the first thing to try |
| More banners make a match feel slow | Short times, a tap skips them, and the turn banner overlaps the first draw |
| Opening a card stutters while its large picture is made | The card already on screen grows first, and the sharp picture replaces it |
| Existing screen checks become unreliable | They run with motion off, as they do now, and the new motion has checks of its own |

## Owner decisions

Accepted with the plan on 2026-12-27. Each can be changed later.

| # | Question | Decision |
| --- | --- | --- |
| 1 | What color is an attack's burst? | The first typed Energy in the attack's cost, or the Pokémon's own type when the cost has none |
| 2 | Who gets a turn banner? | Both players |
| 3 | Do the opponent's Abilities get the banner too? | Yes, because they are the easiest to miss |
| 4 | How do coins land? | One after another, faster when there are many |
| 5 | What if the phone can't keep up with the effects? | One simpler look on every device, without a new setting |
| 6 | How does a loss look? | A quiet fade, with no effect |
