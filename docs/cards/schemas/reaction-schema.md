# Conditions, Reactions and Tools

## Conditions: one vocabulary, one registry

An effect's `condition` is an ANDed list of predicates. Every check lives in `PredicateRegistry` (`Effects/PredicateRegistry.cs`); adding one is
one `PredicateCheck` registration. A check declares what it is ABOUT, and that decides how `subject` is read and where it may be used:

| About | `subject` | Checks |
|---|---|---|
| Pokemon (also usable as query filters) | a board keyword: `self`, `activeSelf`, `activeOpponent`, `benchSelf`, `allOpponent` ... | `name` `type` `stage` `cardType` `damage` `remainingHp` `energyAttached` `energyAttachedBeyondCost` `status` `toolAttached` `zone` `movedToActiveThisTurn` `retreatCost` `hasAbility` `hasAttack` |
| Player | `player` or `opponent` | `turnsTaken` `pokemonInPlay` `knockedOutLastTurn` |
| Attack (attack effects only) | ignored (`attack`) | `defenderKnockedOut` |
| Event (inside a Reaction only) | ignored (`event`) | `eventKnockedOut` `eventByAttack` `eventEnergyType` `eventTurn` `eventSourceStage` `eventDamage` (the damage the event carries, after Weakness and every modifier: on `damaged` what it put on the Pokemon, on `damageIncoming` what is about to land; compared with `operator` and `value`: Giant Bomb's "takes 120 or more damage" is `{"subject": "event", "check": "eventDamage", "operator": ">=", "value": 120}`) |

* A subject that names several Pokemon (`benchSelf`) takes `"quantifier": "any" | "all" | "none"` (default `any`) - Drampa.
* Numeric checks take `operator` (`== != > >= < <=`) and a `value` that is a number **or a measure of another Pokemon**:
  `{"subject": "self", "count": "remainingHp"}` (Lycanroc). Measures (`damage`, `remainingHp`, `maxHp`, `halfMaxHp`, `retreatCost`, `energyAttached`) are registered in `Measures`
  and are also what `VariableDamage.per.count` reads.
  `halfMaxHp` uses the current maximum HP and rounds down (Sitrus Berry). The `retreatCost` measure is the Retreat Cost the rules use right now (printed cost, X Speed-style tags, standing modifiers), the number the `retreatCost` check compares: `per: {"subject": "activeOpponent", "count": "retreatCost"}` is "for each Energy in your opponent's Active Pokémon's Retreat Cost" (Whimsicott ex).
* `status` takes a status, a list, or `"any"`. `toolAttached` takes optional tool names. `zone` takes `active` / `bench`.
* `retreatCost` compares the current Retreat Cost, including temporary and standing modifiers, with a floor of zero.
* `hasAbility` checks for a printed Ability, even when it is disabled. Use `negate` to match Pokémon without one.
* `hasAttack` takes a printed English attack name or a list of names and matches if any of them appear on the card.
* The loader rejects an unknown check, a wrong kind of subject, an attack/event check in the wrong place, and a malformed value - at load, with the card key.
* The engine skips any effect whose `condition` fails (`RunEffectsResumable`), so primitives never check it themselves. Primitives that read their own
  (`DamageModifier`, `Reaction`) say so with `OwnsCondition`.
* An **ability** may also carry a top-level `condition` that must hold for it to be *activated at all* ("if this Pokemon is in the Active Spot", Weezing).

## Results the engine defines

`attackDamage` (count; after the damage step - Kabutops heals by it), `holder` and `attacker` (targets; inside a Reaction's `then`), and `attached` (target; inside the `then` of a
Reaction on `energyAttachedFromZone`: the Pokemon the Energy was attached to, which is not the holder when the `binding` reaches further - Jolteon ex). They are ordinary
`{"ref": ...}` references and cannot be used as an effect `id`.

## Reactions

`Reaction` = "when `on` happens to the holder, run `then`".

```json
{ "type": "Reaction", "on": "damaged",
  "condition": [ { "subject": "self", "check": "zone", "value": "active" } ],
  "then": [ { "type": "Damage", "target": { "ref": "attacker", "of": "target" }, "amount": 20 } ] }
```

Events (`ReactionEvents`): `damaged` (by an opponent's attack; fired before a knockout is processed, so a Knocked Out Pokemon still answers),
`energyAttachedFromZone`, `toolAttached` (a Pokémon Tool was played onto the Pokémon, fired for it right after: Steel Apron), and three turn-boundary events, each fired for **every** Pokemon in play (both players), in this order across a turn change:
`endOfTurn` ("At the end of the turn", which comes BEFORE the Pokemon Checkup - Lum Berry: "at the end of each turn, before the Pokemon Checkup step"; the
Stadium's own end-of-turn effects follow it), `pokemonCheckup` (the Checkup between turns, after Poison/Burn/Sleep/Paralysis have been dealt with: "During
Pokemon Checkup, ..."), and, when the next turn starts (Energy generated, card drawn), `startOfTurn` ("At the beginning of your turn, ..."). A Reaction's
`then` runs to its end like a FlipCoins branch: a knockout inside it holds its promotion until the Reaction is over, and a choice already open when it starts
(a Checkup knockout's promotion) does not interrupt it. The event check **`eventTurn`**
(`"subject": "event"`, `"value": "own"` | `"opponent"`) says whose turn the event belongs to from the holder's side: "At the end of *your* turn" is `endOfTurn` +
`eventTurn: own`, "At the end of your opponent's turn" is `endOfTurn` + `eventTurn: opponent`, "At the end of each turn" has no `eventTurn`, and "At the end of
your first turn" adds `{"subject": "player", "check": "turnsTaken", "operator": "==", "value": 1}`. The Active-Spot clause is the usual `zone` check. The same effect has three homes:

* a `passive` ability (Poliwrath, Druddigon, Pyukumuku, Darkrai),
* a Pokemon Tool's `effects` (Rocky Helmet, Poison Barb, Lum Berry),
* an attack, with a `duration` (Alolan Sandslash: `opponentNextTurn`).

`binding` (instance by default) says whose events it hears. A reaction cannot ask anyone to choose, except a standing Reaction on a Knockout (`on: "knockedOut"`, Electrical Cord) or on damage from an attack (`on: "damaged"`, Jellicent): each runs as its own effect frame, ahead of the Knockout. Firing a new event = one `Reactions.Fire` call at the
place it happens plus a name in `ReactionEvents`.

### Spot Reactions (`anchor: "spot"`)

"Choose a spot from among your opponent's Active Spot and Bench. At the end of your opponent's next turn, do 70 damage to the Pokémon in the spot you chose"
(Meowscarada ex, B2a-003; Armaldo, B4-082, Knocks it Out instead). A timed Reaction left by an attack normally lives on the Pokemon its `target` names, follows that
Pokemon and is lost with it. With `"anchor": "spot"` it is left on the **spot** that Pokemon is in when the Reaction is made (the Active Spot, or a Bench position):

```json
{ "type": "Reaction", "anchor": "spot", "on": "endOfTurn", "duration": "opponentNextTurn",
  "target": { "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "opponent" },
              "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } },
  "then": [ { "type": "Damage", "amount": 70, "target": { "ref": "holder" } } ] }
```

* The player picks a Pokemon; the engine remembers its spot (`PlayerState.SpotReactions`, on the spot owner's side, in the save) and announces it (`SpotMarked`).
* When the event comes, `holder` inside `then` is **whichever Pokemon is in the spot then** - after a retreat or a switch that is the new one - and the `then` list runs as
  the player who made the attack, so a Knockout's points are theirs. An empty spot does nothing (`SpotReactionTriggered` with no Pokemon).
* It outlives the Pokemon that left it: it is the player's, not the attacker's, so Meowscarada ex being Knocked Out does not cancel it.
* The loader requires a `duration` of `thisTurn`, `opponentNextTurn` or `yourNextTurn`, an `on` that is announced to the whole board (`endOfTurn`, `pokemonCheckup`,
  `startOfTurn`), no `binding`, and a `target` that picks one Pokemon. Like every timed Reaction, its `then` cannot ask anyone to choose.
* The views show it as a standing effect of the player, "Spot reaction", with the spot ("active", "bench 2") as its detail.

**Rules decisions to confirm.** (1) Only spots with a Pokemon in them are offered: the choice is a Pokemon choice, so an empty Bench spot cannot be picked. (2) A Bench spot
is a position in the Bench as the engine keeps it, and the engine closes up the Bench when a Pokemon leaves it, so a Pokemon that moves up into the remembered position is
the one hit.

## Pokemon Tools

A card of kind `tool` is played by attaching it to one of your Pokemon with no Tool (the engine runs the `AttachTool` primitive; the card stays in hand until
it lands). The card's own `effects` are STANDING effects of the holder, validated like a passive ability: `HpModifier` (Giant Cape), `Reaction`,
`DamageModifier`, `CostModifier` ... A Tool is not an Ability (ability denial does not switch it off), goes to the discard pile with its Pokemon, and is
kept through evolution.

## Other standing numbers

`CostModifier` passive with `"amount": "all"` = no Retreat Cost (Giratina, Wimpod, Heatran). `DamageModifier` may carry `attackId` to apply to one attack only
(Togekiss, `duration: yourNextTurn`). Retreat is paid with Energy worth exactly the cost, honouring `EnergyMultiplier` (Jungle Totem).

## Can this be played?

A primitive may declare `CanResolve`. For Trainer cards and Abilities (never attacks) the card is not playable / usable when its effect could do nothing:
`MoveEnergy` needs a source holding qualifying Energy and a different destination (Dawn, Elemental Switch, Tyranitar); `AttachEnergy` from the discard pile
needs qualifying Energy there (Volkner, Flame Patch).

## Triggered abilities (`trigger`)

A Reaction answers an event in the middle of another action and cannot ask anyone anything (except a standing `knockedOut` or `damaged` Reaction, see above). "Once during your turn, when you play this Pokemon from your hand to evolve 1 of
your Pokemon, you may ..." is different: it is optional, it is the ability's whole point, and its effects often make choices (Delcatty's Supporter, Milotic's Pokemon to
heal). So it is an **ability with a `trigger`**, not a Reaction:

```json
{ "id": "rain-dance", "name": { "en": "Soothing Song" }, "trigger": "onEvolve",
  "effects": [ { "type": "Heal", "amount": 60, "target": { "query": ..., "selection": ... } } ], "text": { "en": "..." } }
```

* `trigger` is `onEvolve` (played from hand to evolve a Pokemon in play; the evolved Pokemon is the holder) or `onBench` (played from hand onto the Bench; not when it becomes the
  Active Spot because there was none). `usage` may be omitted or `onceEachTurn` (it can only happen once per Pokemon entering play anyway); `passive` is refused.
* The action that put the Pokemon into play schedules a `TriggerOfferFrame`. When it runs, the ability is **offered only if it could do something**: its own `condition` holds,
  no Ability denial applies, and its effects are satisfiable (a required selection has a candidate). Then the controller is asked a yes/no question: a pending choice of
  `Kind: "confirm"` with the options `"yes"` and `"no"` (`RulesEngine.ConfirmKind`, `ConfirmYes`, `ConfirmNo`). Declining ends it; the ability is not offered again.
* On "yes" the effects run exactly like an activated ability's (event `AbilityUsed`, then an `EffectsFrame`), so a choice inside them pauses and resumes, and a save taken at
  the offer or at the inner choice loads and finishes identically.
* A triggered ability can never be activated with `UseAbilityAction` (admission refuses it; the legal-action list does not contain it).
* Load-time: an unknown `trigger`, a `passive` one, and one with no effects are errors.

## The opponent retreats

`opponentRetreated` fires for the Pokémon in the Active Spot when the opponent's Active Pokémon retreats, once the replacement is in place; `attacker` inside `then` is that replacement. A switch made by an effect and a promotion after a Knock Out are not retreats. Galarian Stunfisk's Snapping Trap leaves it on itself for the opponent's next turn; a Pokémon that leaves the Active Spot loses it with every other effect on it.

## Changing the outcome: events that fire before it is settled

Four events fire BEFORE their outcome is settled, so a Reaction can change it. Inside `then`, three effects edit the outcome; each works only on its own events (the loader refuses them anywhere else, also inside a `FlipCoins` branch), produces nothing and never asks anything, so a coin flip is just a `FlipCoins` around it.

| Event | Fires | Holder | Edit effect |
|---|---|---|---|
| `damageIncoming` | when an opponent's attack is about to damage the Pokémon, after weakness and every modifier | the damaged Pokémon | `ReduceDamage` |
| `wouldBeKnockedOut` | when that damage would Knock the Pokémon Out | the damaged Pokémon | `SurviveKnockout` |
| `knockedOut` | when the Pokémon is Knocked Out, while it is still in play and before points are awarded | the Knocked Out Pokémon | `KnockoutPoints`, `KnockoutDestination` |
| `knockedOutOpponent` | when an attack's damage Knocked an opponent's Pokémon Out | the ATTACKER (or its Tool); `attacker` inside `then` is the Pokémon that was Knocked Out | `KnockoutPoints` (and anything else: `Draw`, a timed `DamagePrevention`) |

* `ReduceDamage`: `amount: 100` is "takes −100 damage" (never below 0); `amount: "all"` is "prevent that damage". A hit reduced to 0 is not damage: no `DamageApplied`, and no `damaged` reaction. It still counts as the Pokémon's first hit (below). The engine reports it as `DamageIntercepted` (`before`, `after`).
* `SurviveKnockout`: `amount` is the HP the Pokémon is left with ("its remaining HP becomes 10"). Reported as `KnockoutAvoided`. The Pokémon then counts as damaged by an attack, not Knocked Out.
* `KnockoutPoints`: `amount: 1` is "you get 1 more point" (negative takes points off); `amount: "all"` is "your opponent can't get any points for it", which wins over added points. Reported as `KnockoutPointsChanged`.
* `KnockoutDestination`: `destination: "hand"` is "put it into your hand instead of the discard pile" (Rescue Scarf). Only on `knockedOut`. The Knockout still counts (the points are awarded) and the Pokémon's Energy and Tools are still discarded; the Pokémon and every card it is made of go to the hand if they ALL fit under the hand limit, else to the discard pile. Reported as `KnockedOutToHand` after `PokemonKnockedOut`. "...by damage from an attack from your opponent's Pokémon" is the event check `eventByAttack` (true only when an opponent's attack damage did it: not Poison, not a Burn, not recoil).
* Condition `notYetDamagedByAttack` (on the holder): true until an opponent's attack has damaged it since it came into play. Mimikyu ex's Disguise is `damageIncoming` + that condition + `ReduceDamage: "all"`. The count (`attackHitsTaken` in a save) is cleared when the Pokémon leaves play.
* Event check `eventSourceZone` (`active` | `bench`): where the Pokémon that caused the event is. For `knockedOutOpponent` that is the Knocked Out Pokémon: Iris's "if your opponent's Active Pokémon is Knocked Out".
* Event check `eventDamage` (`operator`, `value`): the damage the event carries. For `damageIncoming` it is the damage about to land, after Weakness and every modifier (what `ReduceDamage` lowers); for `damaged` the damage that landed. "Prevent all damage ... if that damage is 40 or less" (Silcoon, Cascoon: Harden) is a timed `damageIncoming` Reaction with `eventDamage <= 40` and `ReduceDamage: "all"`; "if the holder takes at least 40 damage, do 20 to the attacker" is the same check on `damaged`. A `ReduceDamage` condition reads the amount BEFORE the Reaction's own reduction.
* Event check `eventSourceStage` (`basic` | `stage1` | `stage2`): the stage of the Pokémon that caused the event, as its top card says now (for `damageIncoming` and `damaged` the attacker). "Prevent all damage done to this Pokémon by attacks from Basic Pokémon" (Carracosta: Blocking Shell) is a timed `damageIncoming` Reaction with this check and `ReduceDamage: "all"`. False when the event has no source Pokémon.
* A timed Reaction (a Supporter's `duration`) with a selection of ALL matching Pokémon (`"cardinality": {"mode": "all"}`) is left on each of them: "your Hariyama or Crabominable" (Hala), "your Haxorus" (Iris).
* "Damage from an attack" means an opponent's attack, as for `damaged`; an attacker's own recoil and ability or Trainer damage do not fire these events.

```json
{ "type": "Reaction", "on": "damageIncoming",
  "then": [ { "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "ReduceDamage", "amount": 100 } ] } ] }
```

All thirteen cards are in `examples/interception.json` (Bastiodon, Togekiss, Mimikyu ex, Conkeldurr, Hala, Dusknoir, Iris, Garchomp, Lucky Mittens) and played in `InterceptionTests`.
