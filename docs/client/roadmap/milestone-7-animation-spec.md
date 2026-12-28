# Milestone 7: how the animations should look

**Status:** described and confirmed by the owner on 2026-12-24. Milestone 7 builds the movements, turns and banners. The energy effects wait for a later milestone and are listed [below](#energy-effects-for-a-later-milestone).

*Then* means that a step waits for the one before; *with* means at the same time. "Toward the camera" means the card grows and lies above the table.

## The owner's description

**Draw**
1. A face-down card slides from the deck and off the bottom of the screen.
2. Then it slides back in from the bottom middle to the middle of the screen.
3. With the slide, it turns over halfway and rises toward the camera until it fills the screen.
4. Then it falls back down toward the hand.
5. With the fall, it shrinks to hand size.

**Play a Basic**
1. The dragged card, when let go, hovers for the briefest of moments.
2. Then it rises a little toward the camera.
3. Then it drops to the Bench slot.
4. With that, it resizes to fit the slot.

**Evolve**
1. The dragged card, when let go, hovers for the briefest of moments.
2. Then it rises a little toward the camera.
3. Then it hovers a moment while streaks of white-blue energy rush toward it.
4. With that, the card whites out, glowing with energy.
5. Then it drops to its slot.
6. With that, it resizes to fit and regains its true colors.
7. When it lands, streaks of white-blue energy shoot out of it and up toward the camera.

**Attach Energy**
1. The dragged Energy, when let go over a valid target, pops.
2. Then it rushes to its spot and pops in.
3. With that, it resizes to fit its spot.

**Trainer**
1. The card appears over the Active Spot and rises toward the camera to fill the screen.
2. With that, it slowly turns until it faces the player, and stays that way.
3. After a short pause, it explodes in a burst of yellow energy.

**Switch**
1. The Benched Pokémon rises toward the camera and moves to the Active Spot while it is high.
2. With that, the Active Pokémon slides underneath to the Bench, and both resize.
3. Then the Benched Pokémon drops onto the Active Spot.

**Attack**
1. The attacker jumps up and slowly turns a quarter of the way.
2. Then a banner with the attack's name shoots in from the left, in the color of the attacker's type on the top three quarters, and the attacking Pokémon's name on gray on the bottom quarter. Nothing shows through either part. It lies just below the raised card and on a slight diagonal, its left side lower, so that the card stays in view.
3. After a moment, the banner shoots off to the right.
4. Then the card falls back down, and energy shoots out from its sides as it lands.

**Knock Out**
1. A KO stamp appears large and shrinks onto the card.
2. After a short pause, the card shrinks away on its spot.
3. Then an energy beam shoots to the discard pile. With that, the stamp fades.
4. The card appears over the discard pile and falls on top of it. With that, it resizes.

**Point**
1. A banner shoots in from the left with the player's name and spaces for the points.
2. The next space glows for a brief moment and is then filled in gold.
3. Then "+X point!" appears over the banner.
4. Then everything shoots off to the right.
5. The score bar is updated.

## Details

Confirmed by the owner on 2026-12-24, except the rows marked *assumed*, which stand until the owner says otherwise.

| Case | What happens |
| --- | --- |
| "Turns a quarter of the way" | A subtle turn of the card from left to right, with its face always in view |
| The opponent draws | No close-up: the card goes from the deck to their hand face down |
| Several cards drawn at once | Each comes up as the one before begins to drop to the hand |
| The attack's hit | When the attacker lands, the target shakes and its HP drops |
| Stadium and Tool cards | The same as a Trainer, with a green burst for a Stadium and a purple one for a Tool |
| Two or more points at once | The banner stays, and the spaces fill one after another |
| Lift and drop | After trying the moves on the phone, the owner asked for a real lift and drop in Switch, in a Benched Pokémon taking the Active Spot, and in Play: up, across while high, then straight down. A shadow under the card shows its height, and it gives a little as it lands. *Assumed:* Evolve drops the same way |
| Trainer turn, attack banner and streaks | Changed by the owner on 2026-12-27 after seeing the [energy effects](#energy-effects-for-a-later-milestone) play: the Trainer stops when its face is parallel to the screen, the banner has two parts, and the streaks of an attack and of a landed evolution are smaller and stay nearer to the card |
| Flashes | Never more than three in a second, for players who are sensitive to flashing light |
| Length | Everything plays in full for both players, about 6 seconds for a whole attack (an estimate). A tap finishes it at once |
| After the burst | *Assumed:* a Stadium or Tool is then in its place on the table, and any other Trainer is in the discard pile |
| A card is tapped instead of dragged, or the opponent plays it | *Assumed:* the same, starting from where the card is |
| Evolving the Active Pokémon | *Assumed:* the same, landing on the Active Spot |
| The start of a match | Confirmed by the owner on the phone on 2026-12-24: both decks shuffle, a card goes to each player in turn, and the player's own turn face up on the way. The opponent's opening Pokémon lie face down until both boards are revealed, and then turn over where they are |
| Reduced motion | *Assumed:* the same order, with each card fading out where it was and in where it goes. A played Trainer fades in and out in the middle, and then in where it is put away: the discard pile, or the hand for one that goes back to it |
| A Knock Out on the Bench | *Assumed:* it plays on that Bench slot |
| A Knocked Out Pokémon whose cards go to the hand | *Assumed:* they go to the hand instead of the discard pile |

## Energy effects, for a later milestone

Milestone 7 leaves room for each and shows the plain version until then. [Milestone 9: energy effects and motion everywhere](milestone-9-energy-effects-and-motion.md) builds them.

| Where | Effect | Until then |
| --- | --- | --- |
| Evolve, while it hovers | Streaks of white-blue energy rush toward the card, and it whites out | The card hovers |
| Evolve, as it drops | It regains its true colors | It drops in its own colors |
| Evolve, as it lands | Streaks of white-blue energy shoot out and up toward the camera | It lands |
| Trainer | An explosion with a burst of yellow energy | The card shrinks into the discard pile |
| Stadium | The same in green | The card drops to its place |
| Tool | The same in purple | The card drops onto the Pokémon |
| Attack, as the attacker lands | Energy shoots out from the sides of the card | It lands and the target shakes |
| Knock Out | An energy beam shoots to the discard pile | The stamp fades and the card appears over the pile |

That milestone needs a phone trial of its own first: the A0 measurements cover moving cards, not particles or glows. The limit on flashes applies to all of them.
