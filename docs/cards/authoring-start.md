# Write your first card

A card is a JSON file. It says what the card does, and the engine does the rest: legal moves, choices, coins and the Battle Log. A new card needs no C#.

This page gets you from a printed card to a card that plays. The [full authoring guide](authoring-cards-and-effects.md) is the reference for everything else.

## The steps

1. **Find the shape.** Match the card's text to a shape in the table below, one clause at a time. Most cards are one shape, or two in the same `effects` list.
2. **Copy the example** into `data/cards/review-needed/`. Name the file after the card: `a1-033-p-charmander.json` is set A1, number 033, `p` for Pokémon. The other letters are `i` Item, `t` Pokémon Tool (`i` in some older sets), `s` Supporter and `st` Stadium.
3. **Wrap it in its set** and fill in the printed values:

   ```text
   { "setId": "A1", "setVersion": 1, "cards": [ …the card, with "id": "A1-033"… ] }
   ```

4. **Load it.** `dotnet run -c Release --project src/PocketEngine.Tests -- --filter "Card"` loads every card file. A mistake is refused with the card, the place in the file and usually the fix.
5. **Play it.** Add a row to `CardBehaviorTests.cs` that plays the card and checks what the printed text says, not what your JSON says.
6. **Release it** with the review tool: [Reviewing cards](reviewing-cards.md).

## Five rules that prevent most mistakes

- **Energy types, stages and kinds are lower case**, and `evolvesFrom` is the other card's name exactly as written there.
- **`damage` is what is printed.** Use 0 when the attack only damages Pokémon the player picks. Bonuses go in `effects`.
- **`filter` narrows what can be picked. `condition` decides whether the effect happens at all.**
- **One question per effect.** Two choices are two effects, linked with `id` and `ref`.
- **No question inside a coin's `onHeads` or `onTails`.** Put the choice before the flip, or flip first and give the next effect the condition `{"check": "triggered", "ref": "flip"}`.

If a card fits no shape, look in the [effect catalog](authoring-cards-and-effects.md#7-effect-catalog-quick-reference), then in the [patterns the engine cannot express](unsupported-patterns.md).

## The shapes

The example cards are made up. The test suite loads each one from this page and plays it (`AuthoringStartTests`), so they work as written.

| Shape | Example | A released card like it |
| --- | --- | --- |
| [An attack that only does damage](#1-an-attack-that-only-does-damage) | Leaf Pup | Bulbasaur (A1-001) |
| [More damage if something is true](#2-more-damage-if-something-is-true) | Grudge Cub | Blastoise (A1-055) |
| [More damage for each heads](#3-more-damage-for-each-heads) | Coin Crab | Exeggutor (A1-022) |
| [A coin that decides an extra effect](#4-a-coin-that-decides-an-extra-effect) | Static Mole | Articuno (A1-083) |
| [Damage to a Pokémon the player picks](#5-damage-to-a-pokémon-the-player-picks) | Dart Finch | Zebstrika (A1-106) |
| [An attack that costs Energy](#6-an-attack-that-costs-energy) | Ember Kit | Charmander (A1-033) |
| [An evolution with an Ability the player uses](#7-an-evolution-with-an-ability-the-player-uses) | Leaf Hound | Magneton (A1-098) |
| [An Ability that is always on](#8-an-ability-that-is-always-on) | Shell Snail | Cloyster (A1-067) |
| [An Item that does two things to one Pokémon](#9-an-item-that-does-two-things-to-one-pokémon) | Herbal Wrap | Potion (P-A-001), for the first half |
| [A Supporter that takes a card from the deck](#10-a-supporter-that-takes-a-card-from-the-deck) | Pet Shop Owner | Team Galactic Grunt (A2-151) |
| [A Supporter that lasts for the turn](#11-a-supporter-that-lasts-for-the-turn) | Pep Talk | Blaine (A1-221) |
| [A Pokémon Tool that answers an attack](#12-a-pokémon-tool-that-answers-an-attack) | Bramble Vest | Rocky Helmet (A2-148) |
| [A Stadium](#13-a-stadium) | Hill Track | Training Area (B2-153) |

### 1. An attack that only does damage

Everything is in the printed values, so `effects` is empty.

```json
{
  "id": "X-001", "name": "Leaf Pup", "cardType": "pokemon",
  "pokemon": {
    "stage": "basic", "hp": 70, "types": ["grass"], "weakness": "fire", "retreatCost": 1,
    "attacks": [{ "id": "nibble", "name": "Nibble", "cost": ["grass", "colorless"], "damage": 40, "effects": [] }]
  }
}
```

### 2. More damage if something is true

The printed damage stays in `damage`; the bonus is an `instant` `DamageModifier` with a `condition`.

```json
{
  "id": "X-002", "name": "Grudge Cub", "cardType": "pokemon",
  "pokemon": {
    "stage": "basic", "hp": 80, "types": ["fire"], "weakness": "water", "retreatCost": 1,
    "attacks": [
      {
        "id": "press-on", "name": "Press On", "cost": ["fire"], "damage": 30,
        "effects": [
          {
            "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": { "type": "self" }, "amount": 40,
            "duration": "instant",
            "condition": [{ "subject": "activeOpponent", "check": "damage", "operator": ">", "value": 0 }]
          }
        ],
        "text": { "en": "If your opponent's Active Pokémon has damage on it, this attack does 40 more damage." }
      }
    ]
  }
}
```

### 3. More damage for each heads

The flip gets an `id`, and `VariableDamage` counts its heads with `per`. The same shape counts Benched Pokémon or Energy: see Pikachu ex (A1-096).

```json
{
  "id": "X-003", "name": "Coin Crab", "cardType": "pokemon",
  "pokemon": {
    "stage": "basic", "hp": 80, "types": ["water"], "weakness": "lightning", "retreatCost": 1,
    "attacks": [
      {
        "id": "double-pinch", "name": "Double Pinch", "cost": ["water"], "damage": 20,
        "effects": [
          { "type": "FlipCoins", "id": "flip", "coins": 2 },
          { "type": "VariableDamage", "target": "self", "amount": 30, "per": { "ref": "flip", "of": "count" } }
        ],
        "text": { "en": "Flip 2 coins. This attack does 30 more damage for each heads." }
      }
    ]
  }
}
```

### 4. A coin that decides an extra effect

What happens on heads goes in `onHeads`, on tails in `onTails`. Nothing in there may ask the player to choose.

```json
{
  "id": "X-004", "name": "Static Mole", "cardType": "pokemon",
  "pokemon": {
    "stage": "basic", "hp": 60, "types": ["lightning"], "weakness": "fighting", "retreatCost": 1,
    "attacks": [
      {
        "id": "jolt", "name": "Jolt", "cost": ["lightning"], "damage": 20,
        "effects": [{ "type": "FlipCoins", "coins": 1, "onHeads": [{ "type": "ApplyStatus", "target": "activeOpponent", "status": "paralyzed" }] }],
        "text": { "en": "Flip a coin. If heads, your opponent's Active Pokémon is now Paralyzed." }
      }
    ]
  }
}
```

### 5. Damage to a Pokémon the player picks

All the damage is in the effect, so the printed `damage` is 0. With only one Pokémon to pick, the engine does not ask.

```json
{
  "id": "X-005", "name": "Dart Finch", "cardType": "pokemon",
  "pokemon": {
    "stage": "basic", "hp": 60, "types": ["colorless"], "weakness": "lightning", "retreatCost": 1,
    "attacks": [
      {
        "id": "long-dart", "name": "Long Dart", "cost": ["colorless", "colorless"], "damage": 0,
        "effects": [{ "type": "Damage", "target": "chooseOpponent", "amount": 30 }],
        "text": { "en": "This attack does 30 damage to 1 of your opponent's Pokémon." }
      }
    ]
  }
}
```

### 6. An attack that costs Energy

`EnergyDiscard` with the target `self` discards from the attacker. `"amount": "all"` takes all of it.

```json
{
  "id": "X-006", "name": "Ember Kit", "cardType": "pokemon",
  "pokemon": {
    "stage": "basic", "hp": 60, "types": ["fire"], "weakness": "water", "retreatCost": 1,
    "attacks": [
      {
        "id": "flare", "name": "Flare", "cost": ["fire"], "damage": 50,
        "effects": [{ "type": "EnergyDiscard", "energyType": "fire", "target": { "type": "self" }, "amount": 1 }],
        "text": { "en": "Discard a Fire Energy from this Pokémon." }
      }
    ]
  }
}
```

### 7. An evolution with an Ability the player uses

`evolvesFrom` is the exact name of the card before it. `"usage": "onceEachTurn"` makes the Ability a move the player can choose once a turn.

```json
{
  "id": "X-007", "name": "Leaf Hound", "cardType": "pokemon",
  "pokemon": {
    "stage": "stage1", "evolvesFrom": "Leaf Pup", "hp": 100, "types": ["grass"], "weakness": "fire", "retreatCost": 2,
    "attacks": [{ "id": "bite", "name": "Bite", "cost": ["grass", "grass"], "damage": 60, "effects": [] }],
    "abilities": [
      {
        "id": "sunbathe", "name": "Sunbathe", "usage": "onceEachTurn",
        "effects": [{ "type": "AttachEnergy", "target": "self", "energyType": "grass", "amount": 1, "source": "energyZone" }],
        "text": { "en": "Once during your turn, you may take a Grass Energy from your Energy Zone and attach it to this Pokémon." }
      }
    ]
  }
}
```

### 8. An Ability that is always on

`"usage": "passive"` with a `permanent` duration. The player never presses anything.

```json
{
  "id": "X-008", "name": "Shell Snail", "cardType": "pokemon",
  "pokemon": {
    "stage": "basic", "hp": 90, "types": ["water"], "weakness": "lightning", "retreatCost": 2,
    "attacks": [{ "id": "bump", "name": "Bump", "cost": ["water"], "damage": 20, "effects": [] }],
    "abilities": [
      {
        "id": "thick-shell", "name": "Thick Shell", "usage": "passive",
        "effects": [
          {
            "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -10, "duration": "permanent"
          }
        ],
        "text": { "en": "This Pokémon takes −10 damage from attacks." }
      }
    ]
  }
}
```

### 9. An Item that does two things to one Pokémon

The first effect asks and gets an `id`. The second reuses the answer with `ref`, so the player picks once. Use this whenever the text says "it" or "that Pokémon".

```json
{
  "id": "X-009", "name": "Herbal Wrap", "cardType": "trainer",
  "trainer": {
    "kind": "item",
    "effects": [
      { "id": "picked", "type": "Heal", "target": "chooseOwn", "amount": 30 },
      { "type": "RemoveStatus", "target": { "ref": "picked", "of": "target" } }
    ],
    "text": { "en": "Heal 30 damage from 1 of your Pokémon, and it recovers from all Special Conditions." }
  }
}
```

### 10. A Supporter that takes a card from the deck

`SearchRandom` takes cards at random. The `filter` says which ones count.

```json
{
  "id": "X-010", "name": "Pet Shop Owner", "cardType": "trainer",
  "trainer": {
    "kind": "supporter",
    "effects": [{ "type": "SearchRandom", "filter": { "stage": "basic" }, "count": 1, "destination": "hand" }],
    "text": { "en": "Put 1 random Basic Pokémon from your deck into your hand." }
  }
}
```

### 11. A Supporter that lasts for the turn

`"binding": "team"` covers all your Pokémon, and `thisTurn` ends it. To limit it to some of them, add `appliesWhen`.

```json
{
  "id": "X-011", "name": "Pep Talk", "cardType": "trainer",
  "trainer": {
    "kind": "supporter",
    "effects": [
      {
        "type": "DamageModifier", "direction": "outgoing", "binding": "team", "target": { "type": "self" }, "amount": 20,
        "duration": "thisTurn"
      }
    ],
    "text": { "en": "During this turn, attacks used by your Pokémon do +20 damage to your opponent's Active Pokémon." }
  }
}
```

### 12. A Pokémon Tool that answers an attack

A `Reaction` waits for its `on` event. `attacker` is a `ref` the event provides. A Tool that only adds HP is a single `HpModifier`: see Giant Cape (A2-147).

```json
{
  "id": "X-012", "name": "Bramble Vest", "cardType": "trainer",
  "trainer": {
    "kind": "tool",
    "effects": [
      {
        "type": "Reaction", "on": "damaged",
        "condition": [{ "subject": "self", "check": "zone", "value": "active" }],
        "then": [{ "type": "Damage", "target": { "ref": "attacker", "of": "target" }, "amount": 20 }]
      }
    ],
    "text": {
      "en": "If the Pokémon this card is attached to is in the Active Spot and is damaged by an attack from your opponent's Pokémon, do 20 damage to the Attacking Pokémon."
    }
  }
}
```

### 13. A Stadium

`"binding": "global"` covers both players for as long as the Stadium is in play. `self` in the condition is the Pokémon that attacks.

```json
{
  "id": "X-013", "name": "Hill Track", "cardType": "trainer",
  "trainer": {
    "kind": "stadium",
    "effects": [
      {
        "type": "DamageModifier", "direction": "outgoing", "binding": "global", "amount": 10,
        "condition": [{ "subject": "self", "check": "stage", "value": "stage1" }]
      }
    ],
    "text": { "en": "Attacks used by Stage 1 Pokémon in play (both yours and your opponent's) do +10 damage to the opponent's Active Pokémon." }
  }
}
```

## Where to go next

| You want to | Read |
| --- | --- |
| Pick targets more precisely | [Targeting](authoring-cards-and-effects.md#4-targeting-what-a-target-field-can-look-like) |
| Make one effect depend on another | [`id` and `ref`](authoring-cards-and-effects.md#6-composability-id-and-ref) |
| Work with coins | [Coin flips](schemas/coin-flip-schema.md) |
| Move, attach or discard Energy | [Energy](schemas/energy-manipulation-schema.md) |
| Raise, lower or prevent damage | [Damage modifiers](schemas/damage-modifier-schema.md) |
| Stop a player or Pokémon from doing something | [Denial](schemas/denial-schema.md) |
| React to something that happens | [Reactions and Tools](schemas/reaction-schema.md) |
