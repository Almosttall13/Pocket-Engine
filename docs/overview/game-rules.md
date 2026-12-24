# Pokémon TCG Pocket Ruleset

# Deck configuration
Pokémon TCG Pocket is played with 20 card decks containing Pokémon and Trainer cards, with a maximum of 2 copies of a card with the same name. Decks can be assigned any number of the 10 Energy types, and the corresponding Energies are generated randomly from each Player's Energy Zone. 

# Zones of Play
Each Player will have several zones of play: 
  1- Deck
  2- Hand
  3- Energy Zone
  4- Discard Pile
  5- Energy Discard Pile
  6- Active Spot
  7- Bench (3 spots)

# Objective
The goal of the game is to win by being the first Player to obtain 3 points first. There are not prize cards. Points are awarded to a Player when they Knock-Out an opponent's Pokémon that is in play. 

Milling the opponent is not a win condition. A Player can continue to play even when their deck is empty, and there is no more cards to draw from. 

*Engine note:* this is the shipped ruleset's choice (`win.millingIsLoss` is `false`). A ruleset can turn it on, and then a player who attempts to draw from an empty deck loses (win reason `deck_empty`); drawing the last card is fine. `win.drawingFromEmptyDeckIsLoss` is an older alias of the same rule. `turn.retreatsPerTurn` sets how many retreats a turn allows (1 here).

If a Player has no more Pokémon in play after a Knock-Out, they lose. 

A Player may **concede** at any time, on either player's turn, whatever is pending, and during setup: the game ends at once and the other Player wins (win reason `concede`). A concede scores no points and is never a draw.

*Engine note:* concede is the `ConcedeAction`. It is not a move, so `GenerateLegalActions` never lists it (agents and searches never consider it); a client asks `RulesEngine.CanConcede(playerId)` (or `WouldAdmit`) and submits the action. It is refused only for an unknown player or a game that is already over (`UNKNOWN_PLAYER`; "Game is not in progress"). The game ends through `GameEndResolver`, which also drops any pending choice and queued work, and emits `GameEnded` with `reason: "concede"` and the opponent as `winnerId`. A game conceded during setup is finished with players who never placed their opening board; the invariants allow exactly that.

# Before the Game Begins
Decks are shuffled, and a coin is flipped to determine which Player will go first. Players start the game with 5 cards in hand, which will include at least 1 basic Pokémon. Game setup involves Players simultaneously placing a basic Pokémon face down from their hand into the Active Spot, and up to 3 others face down onto the Bench. After both Players have at least added a Pokémon card to their Active Spot, both Players reveal all Pokémon played to the Active Spot and to the Bench. 

# During the Player's Turn
On a Player's turn, after having drawn a card at the beginning of their turn, the active Player can perform actions in any order, including: 
  1- Play a basic Pokémon onto the Bench. The Player can play more basic Pokémon from their hand onto their Bench. 
  2- Attach the 1 randomly-generated Energy from the Energy Zone to one of their Pokémon in play that they control (only once per turn). That Energy statys with the Pokémon and powers its attacks. 
  3- Retreat their Active Pokémon, once per turn, by discarding attached Energy from the Active Pokémon to bring it back to the Bench. The Pokémon's Retreat Cost determines how much Energy is needed to discard. Discarded Energy are placed in the Energy Discard Pile. After discarding the required amount, the Player should choose 1 of the Benched Pokémon to promote up to the Benched Pokémon to become the new Active Pokémon. These two steps happen at the same time, so that the Player may switch even if their Bench is full.  
  4- **Evolve a Pokémon** that was previously in play. This can be done as many times as possible, as long as the Pokémon was previously in play; evolving a Pokémon counts as playing, so that the Player must wait until their next turn to evolve it a second time. To evolve a basic Pokémon, a Stage 1 Pokémon is placed on top of the basic Pokémon card; all Damage counters, attached Energy, and an attached Pokémon tool are kept. 
  5- Play Trainer cards (as many as available; limited to 1 Supporter and 1 Stadium per turn). After a Trainer card is played, it is moved to the Discard Pile. 
  6- **Use Abilities**. Some Pokémon have special Abilities they can use. Most of them can be used on the active Player's turn before they attack. Others only work if a condition is met. Others work all the time, even without being used. Abilities aren't attacks. A Player can still attack if they use an ability. Abilities can be used by both Active and Benched Pokémon. 
  7- **Attack with their Active Pokémon.** If the Active Pokémon has the required amount of right Energies attached to it, the Player may choose one of the attacks on the card. Damage counters are added to your opponent's Pokémon. Some attacks don't do damage, but have other effects. Weakenss causes a Pokémon to take more damage from certain attacks; this is typically a +20 Damage. Though, later abilities, trainer cards, and stadiums may change this to increase the amount or even change it to a multipler. Resistance currently is not implemented; maybe in a future update. 

*Engine note - where damage comes from.* Every `DamageApplied` event says where the hit came from (`reason`: `attack`, `recoil`, `ability`, `trainer`, `reaction`, `poison`, `burn`, `other`), and a hit that Weakness added to also carries `weaknessBonus` (the points Weakness added, before the defender's reductions). See "Where damage comes from" in `docs/cards/authoring-cards-and-effects.md`.

*Engine note - one attack, one hit per Pokémon.* An attack is one attack however many times it picks a Pokémon: "1 of your opponent's Pokémon is chosen at random 4 times. For each time a Pokémon was chosen, do 50 damage to it" (Dragonite) puts all of a Pokémon's 50s on it as **one** hit. Weakness, the attacker's bonuses (Giovanni), the defender's reductions and the defender's reactions (Rocky Helmet) therefore apply once to it, not once per time it was chosen. An attack that is "used twice in a row" (Mega Kangaskhan ex) is different: it is two attacks, and each gets its own bonuses and reactions. (No card in the current pool does that yet.)

# Knock-Out

A Pokémon is Knocked-Out when it has Damage counters that are equal or more than its HP. When a Pokémon is Knocked-Out, it goes to the Discard Pile, the attacking Player is awarded a Point, and the defending Player promotes a Benched Pokémon to the Active Spot. All of an attack's damage and effects, to the Active Spot and to the Bench, happen before that promotion. After the attack is finished, the Player's turn is over. Victory is achieved by knocking-out the opponent's last Pokémon in play or being the first to obtain 3 points.  

# Turn Structure

Turn Structure consists of three phases:
  1- **Draw phase**: The Player draws one card from their Deck, if possible. 
  2- **Action phase**: The Player may perform actions in any order.
  3- **Attack Phase**: The Player may use an attack available on their Active Pokémon, then end their turn.
  4- **Pokémon Checkup** is a special step that happens between turns. Before the game continues to the next Player, the Game Engine will take care of any Special Conditions affecting the Pokémon. 

*Engine note - end of turn, then Checkup.* Effects that happen "at the end of the turn" resolve **before** the Pokémon Checkup: first every `endOfTurn` Reaction (Lum Berry cures its Pokémon before Poison or Burn can hurt it), then the Stadium's end-of-turn effects (Hiking Trail, Soothing Shore), and only then the Checkup (Poison, Burn, the recovery coins, Paralysis ending) and the "During Pokémon Checkup" Reactions. If the end of the turn already decided the game, there is no Checkup.

# Turns 1 and 2

Energy is not produced by the Energy Zone on Turn 1. In Pocket Ruleset v3, the starting player can attack if they can pay the attack's cost, including attacks that cost no Energy. Neither player can evolve a Pokémon on their first turn.

# Energy Preview

*Engine note - `turn.energyPreview` (optional; false = off, and left out of the ruleset hash; on in `pocket-v4`).* With the rule on, each player's Energy Zone shows, ahead of time, the type of the Energy it will generate at the start of that player's next turn. Both players see both previews.

- **Setup.** When both boards are placed, and before Turn 1, each Zone rolls its first preview (the first player's, then the second's): one uniform pick among the Energy types the deck declares.
- **Generating.** At the start of a turn that generates Energy, the Zone makes the type its preview showed, and only then rolls the next preview. A type is never decided early. Each player has their own preview, and only the player whose turn it is advances theirs.
- **Turn 1.** If `turn.firstTurnGeneratesEnergy` is false, the first player's Turn 1 generates nothing and their preview stays as it was; they generate from it on Turn 3. The second player's Turn 2 generates from the preview rolled at setup. (With `energyPerTurn` above 1, each Energy a turn makes uses the preview and rolls a new one, in order.)
- **Porygon-Z** changes the type of the opponent's preview, so both players see the new value; the opponent's Zone makes it at the start of their next turn. A second change replaces the first.
- **Rainbow Cave** discards the Energy in the user's Zone to their Energy Discard Pile (so Dragonair's Dragon's Blessing can attach it) and generates a new Energy of the previewed type, then a new preview is rolled. It cannot be used when the Zone holds no Energy.

With the rule off (every ruleset before `pocket-v4`) the Zone rolls a type at the moment it generates, and Porygon-Z holds its change as a one-shot override.

# Special Conditions

Somtimes a Pokémon can become Asleep, Burned, Confused, Paralyzed or Poisoned; these are called "Special Conditions". 

Special Conditions can only be applied to an Active Pokémon. When a Pokémon is retreated from the Active Spot to the Bench, it recovers from all Special Conditions. Pokémon also recover when they evolve. 

Special Conditions are as follows:
  1- **Asleep**: If a Pokémon is Asleep, add a temporary Asleep counter to the Pokémon, and the Asleep Pokémon cannot attack or retreat. During Pokémon Checkup, the Player who controls the Asleep Pokémon will flip a coin. If heads, the Pokémon recovers. Otherwise, it stays Asleep. 
  2- **Burned**: When a Pokémon is Burned, add a temporary Burn counter to the Pokémon. During Pokémon Checkup, add 2 Damage counters on the Burned Pokémon, then flip a coin. If heads, the Pokémon recovers (remove the Burn counter). A Pokémon cannot have two Burn counters. If an attack give it another Burn counter, the new Burned Condition simply replaces the old one. 
  3- **Confused**: If a Pokémon is Confused, add a Confused counter to the Pokémon. The Player must flip a coin before attacking with the Confused Pokémon. If heads, the attack works normally. If tails, the attack doesn't happen. An attack that doesn't happen was not "used": it does not count for effects such as "if this Pokémon used this attack during your last turn" or "the first time this Pokémon uses an attack". (The engine treats an attack stopped by a coin-flip gate, such as Weezing's Smokescreen, the same way.) 
  4- **Paralyzed**: If a Pokémon is Paralyzed, add a temporary Paralyzed counter to the Pokémon, and it cannot attack or retreat. After its owners next turn, it recovers during Pokémon Checkup. 
  5- **Poisoned**: When a Pokémon is Poisoned, put a temporary Poison counter on it. During Pokémon Checkup, put a Damage counter on Poisoned Pokémon. A Pokémon cannot ahve to Poison counters. If an attack gives another Poison counter, the new Poisoned Condition simply replaces the old one. 

# Removing Special Conditions

When a Pokémon evolves, is moved to the Bench, or when specific cards have been played, it recovers from all Special Conditions. When a Pokémon evolves, every other debuff and effect **on that Pokémon** also ends, whatever caused it ("this Pokémon can't attack during your next turn", "takes +30 damage", "can't retreat", a Trainer's "retreats for 1 less this turn", ...). Only the evolving Pokémon is affected: effects on the opponent's Pokémon, on the player's other Pokémon, and on a whole side (Giovanni's "+10 this turn") all remain. Damage counters, Energy and Tools stay with it, as above. The only Special Conditions that prevent Pokémon from retreating are Asleep and Paralyzed (a Confused Pokémon may retreat; it only flips a coin when it attacks). Asleep, Confused and Paralyzed exclude each other: only one of the three can be on a Pokémon at a time, and applying a new one replaces the old one. The Poisoned and Burned Special Conditions do not affect other Special Conditions, and can be stacked. An unfortunate Pokémon could be Burned, Paralyzed, and Poisoned at the same time (or Burned, Confused and Poisoned). 

> **Engine note - evolution rules.** The evolution timing rules above are ruleset fields under `turn`, all defaulting to `false` (the Pocket rule): `canEvolveOnOwnFirstTurn` (counted per player, so it holds whoever goes first), `canEvolveSameTurnPlaced`, and `canEvolveTwiceInATurn`. A field left at `false` is omitted from the ruleset hash, so adding a field like this never invalidates existing saves; name new rules so that the shipped behaviour is the `false`/`0` default.

> **Engine note - how a game ends, and draws.** A knockout only removes the Pokémon and awards its points; it never ends the game by itself. The board decides once whatever is running is over: after an attack's last effect (so recoil and "discard Energy" costs still resolve), after the Pokémon Checkup (both players' status damage counts together), and when everything queued has run. A player has won if they reached `win.pointsToWin` or the opponent has no Pokémon left in play; if both players have won at once (both reached the points together, both were left with no Pokémon, or one of each) the game is a **draw**: `GameEnded` has a null `winnerId`, the state has `WinnerId == null` and `IsDraw`. Nobody is asked to promote a replacement in a game that is already decided. An empty-deck loss is still immediate.
>
> **Knockout points.** A Pokémon's `pokemon.knockoutPoints` (1 regular, 2 "ex", 3 "Mega ex") is what the opponent scores when it is Knocked Out; when a card leaves it out, `win.pointsPerKnockout` applies. It must be at least 1, and an unset value is not written, so existing card-database hashes and saves are unaffected.

> **Engine note - more ruleset fields.**
> - `turn.energyPerTurn` (≥ 1): the Energy Zone makes that many Energy a turn and a player may attach that many. The extras wait in `PlayerState.QueuedEnergy`; the `TurnStarted` event lists them under `extraEnergyGenerated` (the key is absent when the value is 1, so the event format is unchanged).
> - `board.toolsPerPokemon` (optional, default 1): how many Pokémon Tools one Pokémon can hold. Left out of the file it is left out of the ruleset hash.
> - `coin.headsChance` (optional block, default 0.5): the odds of every coin an attack or effect flips. The between-turn recovery coins and the Confusion coin keep their own `statusConditions` odds, and the opening coin that picks who goes first stays fair.
> - `hand` (optional block, default none = no limit): `hand.maxSize` is the most cards a hand holds (Pokémon TCG Pocket: 10) and `hand.drawAtLimit` says what a draw does at that size: `"stop"` (default; nothing is drawn and the card stays in the deck - the turn-start draw reports "Hand full; unable to draw cards", and Professor's Research draws only as many as fit) or `"discard"` (the card is drawn and goes to the discard pile). A draw blocked by a full hand is never a deck-out loss. **Every way a card enters a hand obeys the limit** (team ruling, 2026-11-02): a search, a random search, "look at the top cards and take" and a created card take only as many cards as fit (the player is asked to choose no more than that), a Pokemon returned to the hand (a bounce) needs room for its WHOLE stack (the Pokemon and its evolution cards), and a Devolve needs room for the card it returns. **A card whose bounce cannot fit cannot be played** (ruling 2026-11-03): the room is counted after the card itself has left the hand, so Koga bouncing a two-card Muk is playable with 9 cards in hand (8 after playing it, room for 2) but not with 10 (room for 1). A bounce to the deck needs no room. A card that does not fit stays where it was, with no other effect; the rest of the card's effect still happens (a deck is still shuffled after a search). `GameInvariants` reports a hand above the limit. Left out of the file it is left out of the ruleset hash.
> - `rental.handToDeck` (optional block, default `"deck"`): what happens when an effect puts a rental card (one made by `CreateCard`, e.g. Sweet Honey from Honey Gather) from the hand into the deck. `"deck"`: it is shuffled in like any card; `"discard"`: it goes to the discard pile instead (and the event log tells it as a `CardsDiscarded`, not a shuffle; `HandShuffledIntoDeck` counts only the cards that went into the deck). Team ruling 2026-11-02: tentatively `"deck"`. Pocket has not been observed to rule on this yet, so it is one switch, decided in one place (`CardEffects.RentalGoesToDiscardInstead`). A search player (`Determinizer`) keeps an opponent's hidden rental in their hand unless it can have reached a deck: never under `"discard"`, and under `"deck"` not before a card was seen moving from that hand into that deck. Left out of the file it is left out of the ruleset hash.
> - The evolve rules, knockout points and draws are described above. Fields that are optional in the file are skipped when hashing the ruleset while unset, so adding one never invalidates existing saves.

> **Engine note - removed fields, empty boards.** `turn.phases` and `statusConditions.list` were vocabulary the engine never read as a setting; they are gone from the ruleset file (a file that still has them is refused as an unknown rule). The ruleset hash still stands for them with their one possible value, so existing saves keep loading. A side with no Pokémon in play loses only when its last Pokémon just left play (`PlayerState.LostLastPokemon`); a hand-built scenario that starts with an empty side is not a loss.

> **Engine note - turn limit.** `turn.maxTurns` (optional; unset = no limit, and left out of the ruleset hash) ends a game nobody has won in a **draw** once that many turns have been played in all - both players' turns count, so 30 is fifteen each, and it is the number `TurnStarted` reports. The last turn's Pokemon Checkup still happens first, and a win it (or that turn's attack) decides is still a win. The draw is a `GameEnded` with a null `winnerId` and reason `turn_limit`. Milling is still not a loss, so without a limit two decks that cannot hurt each other would play on for ever. `pocket-v1` has no limit (its hash is what saves were written under); **`pocket-v2` is `pocket-v1` plus `maxTurns: 30`** and is what the CLI plays.
>
> **Engine note - hand limit and rentals in `pocket-v2`.** `pocket-v2` sets `"hand": { "maxSize": 10, "drawAtLimit": "stop" }` (a draw at a full hand draws nothing; `"discard"` would discard the drawn card instead) and `"rental": { "handToDeck": "deck" }` (a rental card shuffled from the hand into the deck becomes a deck card for the rest of the game; `"discard"` sends it to the discard pile instead). Both are rulings still being confirmed against the real game, which is why they are ruleset options rather than fixed behaviour.

> **Engine note - dual-type Pokémon (Dual Fusion).** A Pokémon's `types` is a list, and a Pokémon with two types (Mega Mewtwo X ex is Psychic/Fighting, Mega Greninja ex is Water/Darkness) counts as BOTH for every rule that reads a type: the opponent's Weakness applies if it matches either type (and still at most once per attack), a `type` check matches either type, a boost for a type fires for each type it has, and a Knock Out remembers both types. Energy is not affected: the Energy Zone makes only the Energy types the deck file declares (`data/decks`), so a dual-type Pokémon needs no extra Energy type in the deck. Pinned by `C1DualTypeTests`; a worked file is `docs/examples/dual-fusion.json`.
