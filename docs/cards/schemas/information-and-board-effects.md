# Information, board and borrowed-attack effects (new-cards ledger)

Added for the 27 cards of `new-cards-mechanics-ledger.csv`. Every primitive follows the pause contract (choice first, then state/events/RNG) and the refusal contract (admission is read-only; `required` selections and `CanResolve` make impossible cards unplayable).

## Information
| Primitive | Fields | Notes |
|---|---|---|
| `RevealHand` | `target` (player), optional `filter` (same keys as `Search`; shows only matching cards), optional `public: true` | Emits `HandRevealed`; audience = acting player, `cards` redacted for everyone else. With `public: true` it emits `CardsRevealed` instead, which both players see in full (default `target` is then `self`: Vespiquen's Honey Rush reveals every Sweet Honey in your hand, `{ "type": "RevealHand", "public": true, "filter": { "name": "Sweet Honey" } }`). The Determinizer remembers publicly revealed cards of the opponent's hand. No card moves. Produces: the number of cards shown. |
| `RevealDeck` | `target` (player; default `allOpponent`), `filter` (same keys as `Search`), `public: true` (required) | Emits `DeckRevealed`, shown to both players: which cards in the deck match, sorted by id so the deck order stays hidden; the deck is not changed or shuffled. Looker ("your opponent reveals all of the Supporter cards in their deck"). A viewer who was shown it is treated as knowing those cards are in that deck until that player next does anything (a draw or search could take one out), so the determinizer keeps them in the deck in every sample |
| `LookAtDeck` | `count`, `filter`, `destination: "hand"`, `remainder: "bottom"` | Emits `DeckLooked` (acting player only). Without `destination` nothing moves (Pokédex, Data Scan). With it, matching cards go to hand and the rest to the bottom (Mythical Slab). A short or empty deck is fine. |
| `ShuffleHandIntoDeck` | `target` (player) | One `_rng.Shuffle` call; emits `HandShuffledIntoDeck` + `DeckShuffled`. Produces a Count (the cards that were in the hand), so a later `Draw` can read it with `{ "ref": id, "of": "count" }` (Iono). |

## Counted draws
`Draw` accepts `per { subject: "self"|"opponent", count: <measure> }`; the draw is `amount × measure`. Player measures: `handSize`, `deckSize`, `discardSize`, `benchSize`, `boardSize` (Active + Bench), `points`, `pointsNeeded` (Mars, Chatot, Red Card use a fixed amount).

## Board
| Primitive | Notes |
|---|---|
| `ReturnPokemon` (`destination: hand|deck`) | Not a knockout: no point. Energy → Energy Discard, Tools → Discard, an evolution stack becomes separate cards (hand) or is shuffled into the deck. The owner promotes if the Active left; the owner loses if nothing is left. |
| `Devolve` | Default target `activeOpponent`. Top card goes to its owner's hand; damage and conditions stay, so it may KO. |
| `KnockOut` | Default target `activeOpponent` ("your opponent's Active Pokémon is Knocked Out": Bewear, Raging Bolt). A real Knock Out - discard pile, the points the card is worth (2 for an ex), a promotion for its owner, Knock Out Reactions - but not damage: no damage is applied, and "would be Knocked Out by damage from an attack" Reactions do not run. A Pokémon that prevents effects of attacks is not Knocked Out. Inside a coin flip it is the heads branch (`FlipCoins` with `onHeads`). |
| `MoveDamage` | Moves all damage from the chosen Pokémon to the source (or `destination`). Dusknoir excludes itself with `isSource` negated. `amount` (a positive number) limits what moves to the lesser of `amount` and the damage the Pokémon holds, so a Pokémon with 30 damage moves 30 (Acerola, `destination: activeOpponent`: "move 40 of its damage to your opponent's Active Pokémon"). Moved damage is not dealt: no Weakness, no modifiers, no Reaction, not damage from an attack; it can Knock the receiving Pokémon Out. |
| `PutOnBench` | Moves a chosen (or random) Pokemon card from a discard pile, deck, or hand to its owner's Bench. |
| `Switch` | `destination` may be a query (Cyrus: damaged opponent Bench). |

## Borrowed and copied attacks
* `CopyAttack` (Mew ex): chooses one of the Defending Pokémon's printed attacks (`PendingChoice` kind `"attack"`, public). Only payable attacks are offered unless `requireCost: false`; copying attacks are excluded. The copied attack's before-damage effects, damage and after-damage effects run as this attack. Event: `AttackCopied`.
* `PreviousEvolutionAttacks` (passive, channel `AttackGrant`; Celebi B3 with `binding: team`, Memory Light as a Tool): evolved Pokémon may use attacks printed on cards under them. `AttackAction.FromCardKey` names the printed card; `AttackDeclared.FromCardKey` carries it (omitted when null, so saves and logs of ordinary attacks are unchanged).

## Predicates and modifiers
* `isMega`: a Mega Evolution Pokémon ex - the name starts with "Mega " and ends in " ex" (Calem, and the `isMega` search filter key for Serena: `"filter": {"isMega": "true"}`). No `value`. `isEx`: name ends in " ex" (data test: every such card is worth ≥ 2 points). `isSource`: the effect's own source Pokémon.
* `appliesWhen` on a timed `DamageModifier`: conditions evaluated when the modifier is **read** (Blaine, Red), unlike `condition`, which is checked when it is granted.

## Second batch (Moltres ex, Ditto, Dragonite, Articuno ex, Nidoran♀)
* **Energy split by a counted amount** (Moltres ex, Inferno Dance): `AttachEnergy` with `distribution: "playerChoice"` takes `pool` as a number **or** `{"ref": id, "of": "count"}`. Flip first (`FlipCoins` with an `id`), then attach at the top level, because a player-divided attach cannot sit in a coin branch (it would pause). A pool of 0, or no Benched Pokémon that qualifies, is no decision and no change.
* **Copy any opposing attack** (Ditto): `CopyAttack` gained `copyFrom: "defending" | "opponentPokemon" | "ownBench"` and `onUnpayable: "nothing"`. With `opponentPokemon` every attack printed on any opposing Pokémon in play is offered (option id `cardKey|attackId`, since two cards can print the same attack id); with `onUnpayable: "nothing"` unpayable attacks are offered too, and choosing one makes the attack do nothing. Copying attacks are never offered. `onUnpayable` and `requireCost` are mutually exclusive.
* **Random picks with repeats** (Dragonite): a selection `{"cardinality": {"mode": "exactly", "value": 4}, "selectionMode": "random", "withReplacement": true}` makes 4 independent picks from all candidates; a candidate's `count` says how often it came up. Only valid for random `exactly`. The omitted/false form is byte-for-byte what it was, so saves and logs are unchanged.
* **Multi-target `Damage`** (Dragonite, Articuno ex's "10 to each Benched Pokémon"): a `Damage` whose target selects several (`all`, `exactly` > 1, or `withReplacement`) hits each selected Pokémon once per time selected, through the same pipeline as a single hit (weakness once and only on the Defending Pokémon, modifiers, immunities). A Pokémon Knocked Out by an earlier hit is not hit again. Single-target Damage is untouched.
* **Deck to Bench** (Nidoran♀): already covered by `SearchRandom` with `destination: "bench"` and `filter: {"name": ...}`; no new code.
* **Evolution links** must resolve inside the loaded database, so Dratini and Dragonair were added with Dragonite.

## Third batch (the remaining A1 cards with effects)
Almost all of these are JSON over existing primitives. The engine additions:
* **`per.filter`** - `{"subject": "player", "count": "benchSize", "filter": {"type": "lightning"}}` counts only the Benched Pokémon that match (`type`, `stage`, `name`). Pikachu ex ("for each of your Benched [L] Pokémon"), Nidoqueen ("for each of your Benched Nidoking"). Without `filter` it is the whole Bench (Cinccino). Valid with a player subject and `benchSize`, or `boardSize` (Active + Bench; keys `type`, `stage`, `name`, `isMega`; any other key is refused). `subject: "bothPlayers"` adds both sides and reads only `boardSize`: Calem, "a card for each Mega Evolution Pokémon ex in play (both yours and your opponent's)" is `{"subject": "bothPlayers", "count": "boardSize", "filter": {"isMega": "true"}}`. The loader says so otherwise.
* **`{"ref": id, "of": "triggered"}`** - 1 if the referenced `FlipCoins` condition held (`mode: "all"`: every coin heads; otherwise at least one heads), else 0. Kingler: `FlipCoins` (2 coins, `mode: "all"`, with an `id`) then a top-level `VariableDamage` of 80 per `triggered`. Stored as an optional field on the result (omitted when unset, so saves are unchanged).
* **Multi-target `Heal`** - like multi-target `Damage`, a `Heal` whose target selects several (`all`, `exactly` > 1) heals each selected Pokémon. Butterfree's Powder Heal: target `{query: own Active+Bench, selection: all}`.
* **Passive denials honour `condition`** (already the case in `PassiveSources`): Gengar ex's Shadowy Spellbind is a passive `Denial` of `supporter` with `condition: [{subject: self, check: zone, value: [active]}]`.

Earlier evolution stages are in the data because the loader rejects an evolution whose previous stage is missing: the basics and Stage 1s of Vileplume, Venomoth, Tentacruel, Frosmoth, Nidoking, Wigglytuff ex, Butterfree, Exeggutor ex, Kingler, Seaking, Eelektross, Heliolisk, Golurk, Golem, Arcanine, Centiskorch, Seadra, Magneton, Victreebel, Grapploct, Pidgeot, Cinccino and Nidoqueen.
