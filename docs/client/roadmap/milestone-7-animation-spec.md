# Milestone 7: how the animations should look

**Status:** the owner's description of 2026-12-24, with open points. It replaces the simple moves of the phone trial as the goal. The [roadmap](milestone-7-card-animation.md) still has the older limits (2.5 seconds, no particle effects) until the owner settles the open points below.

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
2. With that, it slowly turns over a quarter of the way.
3. After a short pause, it explodes in a burst of yellow energy.

**Switch**
1. The Benched Pokémon rises and moves to the Active Spot.
2. With that, the Active Pokémon slides underneath, and both resize.

**Attack**
1. The attacker jumps up and slowly turns a quarter of the way.
2. Then a banner with the attack's name shoots in from the left, with a smaller line under it that names the attacking Pokémon.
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

## Assumed where the description is silent

Each stands until the owner says otherwise.

| Case | Assumed |
| --- | --- |
| The opponent draws | The card goes from the deck to their hand face down, without the close-up, because it must stay hidden |
| Several cards drawn at once | They come up side by side in one close-up |
| A card is tapped instead of dragged, or the opponent plays it | The same, starting from where the card is |
| Evolving the Active Pokémon | The same, landing on the Active Spot |
| The attack's hit | When the attacker lands, the target shakes and its HP drops |
| A Knock Out on the Bench | It plays on that Bench slot |
| A Knocked Out Pokémon whose cards go to the hand | The beam and the card go to the hand |
| Stadium and Tool cards | No explosion, since they stay in play: they land in their place |
| Two or more points at once | One banner, and the spaces fill one after another |
| "A quarter of the way" | The card tilts to about 30 degrees, so its face can still be read. A full quarter turn would show only its edge |
| Flashes | Never more than three in a second, for players who are sensitive to flashing light |

## Open

**How long a whole attack may take.** Attack, Knock Out, point, promotion and the opponent's draw come to about 6 seconds as described (an estimate, not measured). The plan's limit is 2.5 seconds.

**Whether the phone can draw it smoothly.** The A0 measurements cover hand-sized cards only, not a card that fills the screen, banners or energy effects.
