using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The engine work the 23 missing cards needed, each card written here from its PRINTED text and played through real actions on a board. The cards are not in data/cards yet: this is the proof that they
/// can be, and how each is written. The "X" cards are plain helpers.
/// Several cards rest on a reading the printed text leaves open; each such test says so: Super Fang (half, rounded down to a whole ten), Snapping Trap (no Weakness), the second Double-Punching Family.
/// </summary>
public static class MissingCardEffectTests
{
    private const string Cards = """
    { "setId": "M22", "setVersion": 1, "cards": [
      {"id": "M-1", "name": "Espeon", "cardType": "pokemon", "pokemon": {"stage": "stage1", "evolvesFrom": "Eevee", "hp": 100, "types": ["psychic"], "weakness": "darkness", "retreatCost": 1, "attacks": [{"id": "energy-crush", "name": {"en": "Energy Crush"}, "cost": ["psychic"], "damage": 0, "text": {"en": "This attack does 20 damage for each Energy attached to all of your opponent's Pokémon."}, "effects": [{"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"subject": "opponent", "count": "energyInPlay"}}]}], "abilities": []}},
      {"id": "M-2", "name": "Zoroark", "cardType": "pokemon", "pokemon": {"stage": "stage1", "evolvesFrom": "Zorua", "hp": 100, "types": ["darkness"], "weakness": "grass", "retreatCost": 1, "attacks": [{"id": "energy-crush", "name": {"en": "Energy Crush"}, "cost": ["darkness"], "damage": 0, "text": {"en": "This attack does 20 damage for each Energy attached to all of your opponent's Pokémon."}, "effects": [{"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"subject": "opponent", "count": "energyInPlay"}}]}], "abilities": []}},
      {"id": "M-3", "name": "Eelektross", "cardType": "pokemon", "pokemon": {"stage": "stage2", "evolvesFrom": "Eelektrik", "hp": 140, "types": ["lightning"], "weakness": "fighting", "retreatCost": 3, "attacks": [{"id": "energy-crush", "name": {"en": "Energy Crush"}, "cost": ["lightning", "colorless"], "damage": 50, "text": {"en": "This attack does 20 more damage for each Energy attached to all of your opponent's Pokémon."}, "effects": [{"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"subject": "opponent", "count": "energyInPlay"}}]}], "abilities": []}},
      {"id": "M-4", "name": "Emolga", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 70, "types": ["lightning"], "weakness": "lightning", "retreatCost": 1, "attacks": [{"id": "windup-thunder", "name": {"en": "Windup Thunder"}, "cost": ["lightning", "lightning"], "damage": 0, "text": {"en": "This attack does 30 damage for each Pokémon Tool attached to all of your Pokémon."}, "effects": [{"type": "VariableDamage", "target": "activeOpponent", "amount": 30, "per": {"subject": "player", "count": "toolsInPlay"}}]}], "abilities": []}},
      {"id": "M-5", "name": "Galarian Rapidash", "cardType": "pokemon", "pokemon": {"stage": "stage1", "evolvesFrom": "Galarian Ponyta", "hp": 100, "types": ["psychic"], "weakness": "darkness", "retreatCost": 2, "attacks": [{"id": "photon-laser", "name": {"en": "Photon Laser"}, "cost": ["psychic"], "damage": 40, "text": {"en": "If you have 5 or more {Psychic} Energy in play, this attack does 60 more damage."}, "effects": [{"type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 60, "duration": "instant", "condition": [{"subject": "player", "check": "energyInPlay", "energyType": "psychic", "operator": ">=", "value": 5}]}]}], "abilities": []}},
      {"id": "M-6", "name": "Porygon-Z", "cardType": "pokemon", "pokemon": {"stage": "stage2", "evolvesFrom": "Porygon2", "hp": 140, "types": ["colorless"], "weakness": "fighting", "retreatCost": 2, "attacks": [{"id": "cyberjack", "name": {"en": "Cyberjack"}, "cost": ["colorless", "colorless", "colorless"], "damage": 20, "text": {"en": "This attack does 20 more damage for each Trainer card in your opponent's deck."}, "effects": [{"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"subject": "opponent", "count": "deckSize", "filter": {"cardType": "trainer"}}}]}], "abilities": []}},
      {"id": "M-7", "name": "Pachirisu", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 70, "types": ["lightning"], "weakness": "fighting", "retreatCost": 1, "attacks": [{"id": "crackling-snap", "name": {"en": "Crackling Snap"}, "cost": ["lightning"], "damage": 30, "text": {"en": "Discard the top card of your deck, and if that card is an Item, this attack does 20 more damage."}, "effects": [{"type": "Discard", "id": "top", "target": {"query": {"entity": "card", "zone": {"location": "deck"}, "owner": "self"}, "selection": {"cardinality": {"mode": "exactly", "value": 1}, "selectionMode": "top"}}}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"ref": "top", "of": "target", "filter": {"cardType": "item"}}}]}], "abilities": []}},
      {"id": "M-8", "name": "Dugtrio", "cardType": "pokemon", "pokemon": {"stage": "stage1", "evolvesFrom": "Diglett", "hp": 90, "types": ["fighting"], "weakness": "grass", "retreatCost": 1, "attacks": [{"id": "cliff-crumbler", "name": {"en": "Cliff Crumbler"}, "cost": ["fighting"], "damage": 40, "text": {"en": "Discard the top card of your deck. If that card is a {Fighting} Pokémon, this attack does 60 more damage."}, "effects": [{"type": "Discard", "id": "top", "target": {"query": {"entity": "card", "zone": {"location": "deck"}, "owner": "self"}, "selection": {"cardinality": {"mode": "exactly", "value": 1}, "selectionMode": "top"}}}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 60, "per": {"ref": "top", "of": "target", "filter": {"cardType": "pokemon", "type": "fighting"}}}]}], "abilities": []}},
      {"id": "M-9", "name": "Golurk", "cardType": "pokemon", "pokemon": {"stage": "stage1", "evolvesFrom": "Golett", "hp": 130, "types": ["fighting"], "weakness": "grass", "retreatCost": 3, "attacks": [{"id": "heavy-rocket", "name": {"en": "Heavy Rocket"}, "cost": ["fighting", "fighting"], "damage": 0, "text": {"en": "Reveal the top 3 cards of your deck. This attack does 60 damage for each Pokémon with a Retreat Cost of 3 or more you find there. Shuffle the revealed cards back into your deck."}, "effects": [{"type": "RevealDeck", "id": "shown", "target": "self", "public": true, "count": 3, "remainder": "shuffle"}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 60, "per": {"ref": "shown", "of": "target", "filter": {"cardType": "pokemon", "retreatCostAtLeast": "3"}}}]}], "abilities": []}},
      {"id": "M-10", "name": "Team Rocket's Wobbuffet", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 80, "types": ["psychic"], "weakness": "darkness", "retreatCost": 2, "attacks": [{"id": "rocket-frenzy", "name": {"en": "Rocket Frenzy"}, "cost": ["colorless", "colorless"], "damage": 0, "text": {"en": "Reveal the top 6 cards of your deck. This attack does 30 damage for each Pokémon you find there that has “Team Rocket” in its name. Shuffle the revealed cards back into your deck."}, "effects": [{"type": "RevealDeck", "id": "shown", "target": "self", "public": true, "count": 6, "remainder": "shuffle"}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 30, "per": {"ref": "shown", "of": "target", "filter": {"cardType": "pokemon", "nameContains": "Team Rocket"}}}]}], "abilities": []}},
      {"id": "M-11", "name": "Lillipup", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 60, "types": ["colorless"], "weakness": "fighting", "retreatCost": 1, "attacks": [{"id": "puppy-pile", "name": {"en": "Puppy Pile"}, "cost": ["colorless", "colorless"], "damage": 0, "text": {"en": "Reveal all of your Pokémon in play and in your hand that have the Puppy Pile attack, and this attack does 20 damage for each Pokémon you revealed in this way."}, "effects": [{"type": "RevealHand", "target": "self", "public": true, "filter": {"hasAttack": "Puppy Pile"}}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"subject": "player", "count": "boardSize", "filter": {"hasAttack": "Puppy Pile"}}}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"subject": "player", "count": "handSize", "filter": {"hasAttack": "Puppy Pile"}}}]}], "abilities": []}},
      {"id": "M-12", "name": "Growlithe", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 80, "types": ["fire"], "weakness": "water", "retreatCost": 3, "attacks": [{"id": "puppy-pile", "name": {"en": "Puppy Pile"}, "cost": ["colorless", "colorless"], "damage": 0, "text": {"en": "Reveal all of your Pokémon in play and in your hand that have the Puppy Pile attack, and this attack does 20 damage for each Pokémon you revealed in this way."}, "effects": [{"type": "RevealHand", "target": "self", "public": true, "filter": {"hasAttack": "Puppy Pile"}}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"subject": "player", "count": "boardSize", "filter": {"hasAttack": "Puppy Pile"}}}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"subject": "player", "count": "handSize", "filter": {"hasAttack": "Puppy Pile"}}}]}], "abilities": []}},
      {"id": "M-13", "name": "Rockruff", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 60, "types": ["fighting"], "weakness": "grass", "retreatCost": 1, "attacks": [{"id": "puppy-pile", "name": {"en": "Puppy Pile"}, "cost": ["colorless", "colorless"], "damage": 0, "text": {"en": "Reveal all of your Pokémon in play and in your hand that have the Puppy Pile attack, and this attack does 20 damage for each Pokémon you revealed in this way."}, "effects": [{"type": "RevealHand", "target": "self", "public": true, "filter": {"hasAttack": "Puppy Pile"}}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"subject": "player", "count": "boardSize", "filter": {"hasAttack": "Puppy Pile"}}}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {"subject": "player", "count": "handSize", "filter": {"hasAttack": "Puppy Pile"}}}]}], "abilities": []}},
      {"id": "M-14", "name": "Xatu", "cardType": "pokemon", "pokemon": {"stage": "stage1", "evolvesFrom": "Natu", "hp": 80, "types": ["psychic"], "weakness": "darkness", "retreatCost": 1, "attacks": [{"id": "life-drain", "name": {"en": "Life Drain"}, "cost": ["psychic", "psychic"], "damage": 0, "text": {"en": "Flip a coin. If heads, your opponent's Active Pokémon's remaining HP is now 10."}, "effects": [{"type": "FlipCoins", "coins": 1, "onHeads": [{"type": "SetRemainingHp", "target": "activeOpponent", "amount": 10}]}]}], "abilities": []}},
      {"id": "M-15", "name": "Bidoof", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 60, "types": ["colorless"], "weakness": "fighting", "retreatCost": 2, "attacks": [{"id": "super-fang", "name": {"en": "Super Fang"}, "cost": ["colorless", "colorless"], "damage": 0, "text": {"en": "Halve your opponent's Active Pokémon's remaining HP, rounded down."}, "effects": [{"type": "SetRemainingHp", "target": "activeOpponent", "amount": {"subject": "activeOpponent", "count": "halfRemainingHp"}}]}], "abilities": []}},
      {"id": "M-16", "name": "Eevee ex", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 90, "types": ["colorless"], "weakness": "fighting", "retreatCost": 1, "knockoutPoints": 2, "attacks": [{"id": "bite", "name": {"en": "Bite"}, "cost": ["colorless"], "damage": 30, "text": {}, "effects": []}], "abilities": [{"id": "veevee-volve", "name": {"en": "Veevee 'volve"}, "usage": "passive", "text": {"en": "This Pokémon can evolve into any Pokémon that evolves from Eevee if you play it from your hand onto this Pokémon. (This Pokémon can't evolve during your first turn or the turn you play it.)"}, "effects": [{"type": "EvolvesAs", "card": "Eevee"}]}]}},
      {"id": "M-17", "name": "Serperior", "cardType": "pokemon", "pokemon": {"stage": "stage2", "evolvesFrom": "Servine", "hp": 100, "types": ["grass"], "weakness": "fire", "retreatCost": 2, "attacks": [{"id": "flog", "name": {"en": "Flog"}, "cost": ["colorless", "colorless", "colorless"], "damage": 60, "text": {"en": "Flip a coin. If heads, this attack does 60 more damage."}, "effects": [{"type": "FlipCoins", "id": "flip", "coins": 1}, {"type": "VariableDamage", "target": "activeOpponent", "amount": 60, "per": {"ref": "flip", "of": "count"}}]}], "abilities": [{"id": "regal-bloom", "name": {"en": "Regal Bloom"}, "usage": "passive", "text": {"en": "This Pokémon gets +30 HP for each {Grass} Energy attached to it."}, "effects": [{"type": "HpModifier", "binding": "instance", "target": "self", "amount": 30, "per": {"subject": "self", "count": "energyAttached", "filter": {"type": "grass"}}, "duration": "permanent"}]}]}},
      {"id": "M-18", "name": "Hoopa", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 70, "types": ["psychic"], "weakness": "darkness", "retreatCost": 1, "attacks": [{"id": "mischievous-ring", "name": {"en": "Mischievous Ring"}, "cost": ["colorless"], "damage": 20, "text": {"en": "Before doing damage, shuffle all Pokémon Tools from each of your opponent's Pokémon into their deck."}, "effects": [{"type": "ShuffleIntoDeck", "beforeDamage": true, "target": {"query": {"entity": "tool", "zone": {"location": "attached", "attachedTo": {"entity": "pokemon", "zone": {"location": ["active", "bench"]}, "owner": "opponent"}}, "owner": "opponent"}, "selection": {"cardinality": {"mode": "all"}}}}]}], "abilities": []}},
      {"id": "M-19", "name": "Galarian Stunfisk", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 80, "types": ["metal"], "weakness": "fire", "retreatCost": 2, "attacks": [{"id": "snapping-trap", "name": {"en": "Snapping Trap"}, "cost": ["metal", "colorless"], "damage": 40, "text": {"en": "During your opponent's next turn, if this Pokémon is in the Active Spot when your opponent's Active Pokémon retreats, this attack does 40 damage to the new Active Pokémon."}, "effects": [{"type": "Reaction", "on": "opponentRetreated", "target": "self", "duration": "opponentNextTurn", "then": [{"type": "Damage", "amount": 40, "target": {"ref": "attacker", "of": "target"}}]}]}], "abilities": []}},
      {"id": "M-20", "name": "Delcatty", "cardType": "pokemon", "pokemon": {"stage": "stage1", "evolvesFrom": "Skitty", "hp": 90, "types": ["colorless"], "weakness": "fighting", "retreatCost": 1, "attacks": [{"id": "energy-blender", "name": {"en": "Energy Blender"}, "cost": ["colorless", "colorless"], "damage": 50, "text": {"en": "You may move any amount of Energy from your Pokémon in play to your other Pokémon in any way you like."}, "effects": [{"type": "Choose", "options": [{"id": "move", "label": {"en": "Move Energy"}, "effects": [{"type": "MoveEnergy", "source": "allSelf", "destination": "allSelf", "energyType": "all", "amount": "all", "distribution": "playerChoice"}]}, {"id": "keep", "label": {"en": "Leave it as it is"}, "effects": []}]}]}], "abilities": []}},
      {"id": "M-21", "name": "Mega Kangaskhan ex", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 180, "types": ["colorless"], "weakness": "fighting", "retreatCost": 3, "knockoutPoints": 3, "attacks": [{"id": "double-punching-family", "name": {"en": "Double-Punching Family"}, "cost": ["colorless", "colorless", "colorless"], "damage": 80, "text": {"en": "This attack is used twice in a row. The second attack does 40 damage.\n(If the first attack Knocks Out your opponent's Active Pokémon, the second attack is used after your opponent chooses a new Active Pokémon.)"}, "effects": [{"type": "RepeatAttack", "amount": 40}]}], "abilities": []}},
      {"id": "M-22", "name": "Mega Mawile ex", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 170, "types": ["metal"], "weakness": "fire", "retreatCost": 1, "knockoutPoints": 3, "attacks": [{"id": "heat-up-crunch", "name": {"en": "Heat-Up Crunch"}, "cost": ["metal", "colorless"], "damage": 60, "text": {"en": "Until this Pokémon leaves the Active Spot, this Pokémon's Heat-Up Crunch attack does +30 damage. This effect stacks."}, "effects": [{"type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 30, "duration": "untilLeavesActive", "attackId": "heat-up-crunch"}]}], "abilities": []}},
      {"id": "M-23", "name": "Gholdengo ex", "cardType": "pokemon", "pokemon": {"stage": "stage1", "evolvesFrom": "Gimmighoul", "hp": 150, "types": ["metal"], "weakness": "fire", "retreatCost": 2, "knockoutPoints": 2, "attacks": [{"id": "spending-rush", "name": {"en": "Spending Rush"}, "cost": ["metal"], "damage": 0, "text": {"en": "1 of your opponent's Pokémon is chosen at random for each [M] Energy attached to this Pokémon. For each time a Pokémon was chosen, do 40 damage to it."}, "effects": [{"type": "Damage", "amount": 40, "target": {"query": {"entity": "pokemon", "zone": {"location": ["active", "bench"]}, "owner": "opponent"}, "selection": {"cardinality": {"mode": "exactly", "value": {"per": {"subject": "self", "count": "energyAttached", "filter": {"type": "metal"}}}}, "selectionMode": "random", "withReplacement": true}}}]}], "abilities": []}},
      {"id": "X-1", "name": "Dummy", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [{"id": "h20", "name": {"en": "h20"}, "cost": [], "damage": 20, "text": {}, "effects": []}], "abilities": []}},
      {"id": "X-2", "name": "Dummy Seven", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 70, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": []}},
      {"id": "X-3", "name": "Fighter", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 300, "types": ["fighting"], "retreatCost": 1, "attacks": [], "abilities": []}},
      {"id": "X-4", "name": "Weak Dummy", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [], "weakness": "colorless"}},
      {"id": "X-5", "name": "Eevee", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 60, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": []}},
      {"id": "X-6", "name": "Stone Evolution", "cardType": "pokemon", "pokemon": {"stage": "stage1", "hp": 120, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [], "evolvesFrom": "Eevee"}},
      {"id": "X-7", "name": "Other Evolution", "cardType": "pokemon", "pokemon": {"stage": "stage1", "hp": 120, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [], "evolvesFrom": "Dummy"}},
      {"id": "X-8", "name": "Heavy", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 4, "attacks": [], "abilities": []}},
      {"id": "X-9", "name": "Team Rocket's Dummy", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": []}},
      {"id": "X-10", "name": "Dummy Eighty", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 80, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": []}},
      {"id": "X-11", "name": "Thorny", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [{"id": "t", "name": {"en": "Thorns"}, "usage": "passive", "text": {}, "effects": [{"type": "Reaction", "on": "damaged", "then": [{"type": "Damage", "amount": 20, "target": {"ref": "attacker", "of": "target"}}]}]}]}},
      {"id": "X-12", "name": "Shielded", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [{"id": "s", "name": {"en": "Shield"}, "usage": "passive", "text": {}, "effects": [{"type": "EffectPrevention", "direction": "incoming", "target": "self", "duration": "permanent"}]}]}},
      {"id": "X-13", "name": "Copier", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [{"id": "copy", "name": {"en": "Copy"}, "cost": [], "damage": 0, "text": {}, "effects": [{"type": "CopyAttack", "copyFrom": "defending", "requireCost": false}]}], "abilities": []}},
      {"id": "X-20", "name": "Plain Item", "cardType": "trainer", "trainer": {"kind": "item", "text": "", "effects": [{"type": "Draw", "amount": 1}]}},
      {"id": "X-21", "name": "Plain Supporter", "cardType": "trainer", "trainer": {"kind": "supporter", "text": "", "effects": [{"type": "Draw", "amount": 1}]}},
      {"id": "X-22", "name": "Cape", "cardType": "trainer", "trainer": {"kind": "tool", "text": "", "effects": [{"type": "HpModifier", "binding": "instance", "target": "self", "amount": 20, "duration": "permanent"}]}},
      {"id": "X-23", "name": "Padding", "cardType": "trainer", "trainer": {"kind": "tool", "text": "", "effects": [{"type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -10, "duration": "permanent"}]}}
    ] }
    """;

    private static World Table()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, Cards);
        try { return new World(db => db.LoadSetFile(path)); } finally { File.Delete(path); }
    }

    private static CardInstance Make(World w, string owner, string name) => new(w.Db.All().First(d => d.Name == name).Key, owner);

    /// <summary>A Pokemon on the board, or a card in a hand, deck (at the bottom) or discard pile, with Energy attached.</summary>
    private static CardInstance Place(World w, string owner, string name, string zone, params string[] energy)
    {
        var c = Make(w, owner, name);
        c.AttachedEnergy.AddRange(energy);
        var p = w.S.Player(owner);
        switch (zone)
        {
            case "active": p.Active = c; break;
            case "bench": p.Bench.Add(c); break;
            case "hand": p.Hand.Add(c); break;
            case "deck": p.Deck.Add(c); break;
        }
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static void Tool(World w, CardInstance on, string name)
    {
        var tool = Make(w, on.OwnerId, name);
        on.AttachedTools.Add(new CardRef(tool.InstanceId, tool.DefinitionKey));
        w.Engine.RebaselineInvariants();
    }
    private static void Attack(World w, string attack, string player = "p1") => w.Engine.Act(new AttackAction(player, attack));
    private static string[] Of(string type, int n) => Enumerable.Repeat(type, n).ToArray();
    private static int Count(CardInstance c, string type) => c.AttachedEnergy.Count(e => e == type);
    private static void Pick(World w, string player, CardInstance c) => w.Engine.Act(new SubmitChoiceAction(player, ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, c.InstanceId)));

    /// <summary>What loading a Pokemon with this attack effect list (or this passive Ability) says; "" when it loads.</summary>
    private static string Load(string effects, bool ability = false)
    {
        var path = Path.GetTempFileName();
        string attacks = ability ? "" : "{ \"id\": \"a\", \"name\": { \"en\": \"A\" }, \"cost\": [], \"damage\": 10, \"text\": {}, \"effects\": [" + effects + "] }";
        string abilities = ability ? "{ \"id\": \"b\", \"name\": { \"en\": \"B\" }, \"usage\": \"passive\", \"text\": {}, \"effects\": [" + effects + "] }" : "";
        File.WriteAllText(path, "{ \"setId\": \"q\", \"setVersion\": 1, \"cards\": [ { \"id\": \"Q\", \"name\": \"Q\", \"cardType\": \"pokemon\", \"pokemon\": { \"stage\": \"basic\", \"hp\": 60, \"types\": [\"fire\"], \"retreatCost\": 1, \"abilities\": ["
            + abilities + "], \"attacks\": [" + attacks + "] } } ] }");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }
    private static void Refused(string expected, string effects, bool ability = false)
    {
        var message = Load(effects, ability);
        Assert.True(message.Contains(expected, StringComparison.Ordinal), $"expected a refusal saying \"{expected}\", got: {(message == "" ? "it loaded" : message)}");
    }

    public static void RegisterAll()
    {
        // ---- counting what is on the table or in a pile
        Test("missing cards: Energy Crush counts every Energy on all of the opponent's Pokemon (Espeon, Zoroark, Eelektross)", () =>
        {
            foreach (var (name, attack, energy, printed) in new[] { ("Espeon", "energy-crush", new[] { "psychic" }, 0), ("Zoroark", "energy-crush", new[] { "darkness" }, 0), ("Eelektross", "energy-crush", new[] { "lightning", "colorless" }, 50) })
            {
                var w = Table();
                Place(w, "p1", name, "active", energy); Place(w, "p1", "Dummy", "bench", "fire", "fire");
                var foe = Place(w, "p2", "Dummy", "active", "fire", "water"); Place(w, "p2", "Dummy", "bench", "fire");
                Attack(w, attack);
                Assert.Equal(printed + 60, foe.Damage, $"{name}: three Energy across the Active and the Bench, none of its own");
            }
            var none = Table();
            Place(none, "p1", "Espeon", "active", "psychic"); var bare = Place(none, "p2", "Dummy", "active");
            Attack(none, "energy-crush");
            Assert.Equal(0, bare.Damage, "no Energy, no damage");
        });
        Test("missing cards: Windup Thunder counts the Pokemon Tools on all of your Pokemon (Emolga)", () =>
        {
            var w = Table();
            var emolga = Place(w, "p1", "Emolga", "active", "lightning", "lightning"); var bench = Place(w, "p1", "Dummy", "bench"); var foe = Place(w, "p2", "Dummy", "active");
            Tool(w, emolga, "Cape"); Tool(w, bench, "Cape"); Tool(w, foe, "Cape");
            Attack(w, "windup-thunder");
            Assert.Equal(60, foe.Damage, "two of its own; the opponent's Tool does not count");
        });
        Test("missing cards: Photon Laser needs 5 [P] Energy across your Pokemon (Galarian Rapidash)", () =>
        {
            foreach (var (benched, expected) in new[] { (4, 100), (3, 40) })
            {
                var w = Table();
                Place(w, "p1", "Galarian Rapidash", "active", "psychic"); Place(w, "p1", "Dummy", "bench", Of("psychic", benched).Append("fire").ToArray());
                var foe = Place(w, "p2", "Dummy", "active", Of("psychic", 5));
                Attack(w, "photon-laser");
                Assert.Equal(expected, foe.Damage, $"{benched + 1} [P] Energy in play, another type and the opponent's not counted");
            }
        });
        Test("missing cards: Cyberjack counts the Trainer cards left in the opponent's deck (Porygon-Z)", () =>
        {
            var w = Table();
            Place(w, "p1", "Porygon-Z", "active", Of("colorless", 3)); var foe = Place(w, "p2", "Dummy", "active");
            Place(w, "p2", "Plain Item", "deck"); Place(w, "p2", "Plain Supporter", "deck"); Place(w, "p2", "Cape", "deck"); Place(w, "p2", "Plain Item", "hand");
            Attack(w, "cyberjack");
            Assert.Equal(80, foe.Damage, "20 and three Trainer cards of any kind in the deck, not the one in the hand");
        });

        // ---- the card that was discarded
        Test("missing cards: Crackling Snap adds damage only when the discarded card is an Item (Pachirisu)", () =>
        {
            foreach (var (card, expected) in new[] { ("Plain Item", 50), ("Plain Supporter", 30), ("Dummy", 30) })
            {
                var w = Table();
                w.P1.Deck.Clear(); var on = Place(w, "p1", card, "deck"); var next = Place(w, "p1", "Plain Item", "deck");
                Place(w, "p1", "Pachirisu", "active", "lightning"); var foe = Place(w, "p2", "Dummy", "active");
                Attack(w, "crackling-snap");
                Assert.Equal(expected, foe.Damage, $"with {card} on top");
                Assert.True(w.P1.Discard.Count == 1 && w.P1.Discard[0] == on && w.P1.Deck.Contains(next), "one card, the top one, was discarded");
            }
            var empty = Table();
            empty.P1.Deck.Clear(); Place(empty, "p1", "Pachirisu", "active", "lightning"); var hit = Place(empty, "p2", "Dummy", "active");
            Attack(empty, "crackling-snap");
            Assert.Equal(30, hit.Damage, "an empty deck: the attack still does its 30");
        });
        Test("missing cards: Cliff Crumbler adds damage only for a [F] Pokemon (Dugtrio)", () =>
        {
            foreach (var (card, expected) in new[] { ("Fighter", 100), ("Dummy", 40), ("Plain Item", 40) })
            {
                var w = Table();
                w.P1.Deck.Clear(); Place(w, "p1", card, "deck");
                Place(w, "p1", "Dugtrio", "active", "fighting"); var foe = Place(w, "p2", "Dummy", "active");
                Attack(w, "cliff-crumbler");
                Assert.Equal(expected, foe.Damage, $"with {card} on top");
            }
        });

        // ---- the top cards of the deck, shown to everyone
        Test("missing cards: Heavy Rocket reveals three cards, counts the heavy Pokemon among them and shuffles them back (Golurk)", () =>
        {
            var w = Table();
            w.P1.Deck.Clear();
            var top = new[] { Place(w, "p1", "Heavy", "deck"), Place(w, "p1", "Plain Item", "deck"), Place(w, "p1", "Golurk", "deck") }; // Retreat Cost 4 and 3
            Place(w, "p1", "Heavy", "deck"); // the fourth card is not revealed
            Place(w, "p1", "Golurk", "active", "fighting", "fighting"); var foe = Place(w, "p2", "Dummy", "active");
            int shuffles = w.Rng.ShuffleCalls;
            Attack(w, "heavy-rocket");
            Assert.Equal(120, foe.Damage, "two of the three");
            var shown = (DeckRevealed)w.Log("DeckRevealed").Single().Data!;
            Assert.True(shown.PlayerId == "p1" && ((IEnumerable<Dictionary<string, string>>)shown.Cards!).Select(c => c["instanceId"]).SequenceEqual(top.Select(c => c.InstanceId)), "both players see the three cards");
            Assert.True(w.P1.Deck.Count == 4 && w.P1.Discard.Count == 0 && w.Rng.ShuffleCalls > shuffles, "all four are still in the deck, which was shuffled");
            Assert.True(w.Log("DeckShuffled").Single().Seq < w.Log("DamageApplied").Single().Seq, "the cards are back before the damage is done");
        });
        Test("missing cards: Rocket Frenzy counts \"Team Rocket\" Pokemon in the top six, and fewer cards than six are all revealed (Team Rocket's Wobbuffet)", () =>
        {
            foreach (var (rockets, others, expected) in new[] { (2, 5, 60), (3, 0, 90), (0, 0, 0) })
            {
                var w = Table();
                w.P1.Deck.Clear();
                for (int i = 0; i < rockets; i++) Place(w, "p1", "Team Rocket's Dummy", "deck");
                for (int i = 0; i < others; i++) Place(w, "p1", "Dummy", "deck");
                Place(w, "p1", "Team Rocket's Wobbuffet", "active", "colorless", "colorless"); var foe = Place(w, "p2", "Dummy", "active");
                Attack(w, "rocket-frenzy");
                Assert.Equal(expected, foe.Damage, $"{rockets} of {rockets + others}");
                Assert.Equal(Math.Min(6, rockets + others), ((DeckRevealed)w.Log("DeckRevealed").Single().Data!).Count, "how many were revealed");
            }
        });
        Test("missing cards: Puppy Pile counts itself and every Pokemon with the attack in play and in hand (Lillipup, Growlithe, Rockruff)", () =>
        {
            foreach (var name in new[] { "Lillipup", "Growlithe", "Rockruff" })
            {
                var w = Table();
                Place(w, "p1", name, "active", "colorless", "colorless"); Place(w, "p1", "Growlithe", "bench"); Place(w, "p1", "Dummy", "bench");
                var held = Place(w, "p1", "Rockruff", "hand"); Place(w, "p1", "Dummy", "hand"); Place(w, "p2", "Lillipup", "bench"); var foe = Place(w, "p2", "Dummy", "active");
                Attack(w, "puppy-pile");
                Assert.Equal(60, foe.Damage, $"{name}: two in play, one in hand");
                var shown = (IEnumerable<Dictionary<string, string>>)((CardsRevealed)w.Log("CardsRevealed").Single().Data!).Cards!;
                Assert.True(shown.Single()["instanceId"] == held.InstanceId, "only the matching card of the hand is shown");
            }
        });

        // ---- setting what HP is left
        Test("missing cards: Life Drain leaves 10 HP on heads, whatever Weakness says, and never heals (Xatu)", () =>
        {
            foreach (var (heads, damage, expected) in new[] { (true, 0, 290), (false, 0, 0), (true, 290, 290) })
            {
                var w = Table();
                Place(w, "p1", "Xatu", "active", "psychic", "psychic"); var foe = Place(w, "p2", "Dummy", "active"); foe.Damage = damage;
                w.Rng.Coins.Enqueue(heads);
                Attack(w, "life-drain");
                Assert.Equal(expected, foe.Damage, $"heads: {heads}, damage before: {damage}");
                Assert.Equal(0, w.Log("DamageApplied").Count(), "it is not damage");
            }
        });
        Test("missing cards: Super Fang halves the remaining HP, rounded down to a whole ten (Bidoof; the reading of \"rounded down\" is ours)", () =>
        {
            foreach (var (name, damage, left) in new[] { ("Dummy Eighty", 0, 40), ("Dummy Seven", 0, 30), ("Dummy Seven", 50, 10), ("Dummy", 100, 100) })
            {
                var w = Table();
                Place(w, "p1", "Bidoof", "active", "colorless", "colorless"); var foe = Place(w, "p2", name, "active"); foe.Damage = damage;
                Attack(w, "super-fang");
                int max = w.Db.Get(foe.DefinitionKey).Pokemon!.Hp;
                Assert.Equal(left, max - foe.Damage, $"{max - damage} HP halved");
                Assert.Equal(0, w.Log("DamageApplied").Count(), "it is not damage");
            }
        });
        Test("missing cards: Super Fang on 10 HP leaves none: a Knock Out, worth its point", () =>
        {
            var w = Table();
            Place(w, "p1", "Bidoof", "active", "colorless", "colorless"); var foe = Place(w, "p2", "Dummy Seven", "active"); foe.Damage = 60; var next = Place(w, "p2", "Dummy", "bench");
            Attack(w, "super-fang");
            Assert.True(w.P1.Points == 1 && w.P2.Active == next && w.P2.Discard.Contains(foe), "Knocked Out and replaced");
        });
        Test("missing cards: setting HP is an effect: a Reaction to damage stays quiet, a Pokemon shielded from effects keeps its HP, and a Cape's HP counts", () =>
        {
            foreach (var (name, left) in new[] { ("Thorny", 150), ("Shielded", 300) })
            {
                var w = Table();
                var bidoof = Place(w, "p1", "Bidoof", "active", "colorless", "colorless"); var foe = Place(w, "p2", name, "active");
                Attack(w, "super-fang");
                Assert.Equal(left, 300 - foe.Damage, name); Assert.Equal(0, bidoof.Damage, $"{name} did not hit back");
            }
            var caped = Table();
            Place(caped, "p1", "Bidoof", "active", "colorless", "colorless"); var worn = Place(caped, "p2", "Dummy Eighty", "active"); Tool(caped, worn, "Cape");
            Attack(caped, "super-fang");
            Assert.Equal(50, worn.Damage, "100 HP with the Cape: 50 left");
        });

        // ---- evolving as another Pokemon, and HP that follows the Energy
        Test("missing cards: Eevee ex takes a card that evolves from Eevee, from the hand, and nothing else", () =>
        {
            var w = Table();
            var eevee = Place(w, "p1", "Eevee ex", "active", "fire"); eevee.Damage = 20; Place(w, "p2", "Dummy", "active");
            var stone = Place(w, "p1", "Stone Evolution", "hand"); var other = Place(w, "p1", "Other Evolution", "hand");
            var offered = w.Engine.GenerateLegalActions("p1").OfType<EvolvePokemonAction>().ToList();
            Assert.True(offered.Count == 1 && offered[0].HandCardInstanceId == stone.InstanceId, "only the Eevee evolution is on offer");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new EvolvePokemonAction("p1", eevee.InstanceId, other.InstanceId)));
            w.Engine.Act(offered[0]);
            Assert.True(w.Db.Get(eevee.DefinitionKey).Name == "Stone Evolution" && eevee.Damage == 20 && Count(eevee, "fire") == 1, "it evolved and kept its damage and Energy");
        });
        Test("missing cards: Eevee ex keeps the usual evolution timing (not the turn it was played, not on the first turn)", () =>
        {
            var w = Table();
            var eevee = Place(w, "p1", "Eevee ex", "active"); Place(w, "p2", "Dummy", "active"); var stone = Place(w, "p1", "Stone Evolution", "hand");
            eevee.TurnPlayed = w.S.TurnNumber;
            Check.Throws<RuleViolation>(() => w.Engine.Act(new EvolvePokemonAction("p1", eevee.InstanceId, stone.InstanceId)));
            eevee.TurnPlayed = 0; w.P1.TurnsTaken = 1;
            Check.Throws<RuleViolation>(() => w.Engine.Act(new EvolvePokemonAction("p1", eevee.InstanceId, stone.InstanceId)));
        });
        Test("missing cards: a deck with Eevee ex and no Eevee has something for its evolutions to evolve from", () =>
        {
            var db = Table().Db;
            string Key(string name) => db.All().First(d => d.Name == name).Key;
            List<SetupProblem> Warnings(params string[] names) => SetupValidator.DeckWarnings(db, names.Select(n => new DeckListEntry(Key(n), 1)));
            Assert.Equal(0, Warnings("Eevee ex", "Stone Evolution").Count); Assert.Equal(1, Warnings("Dummy", "Stone Evolution").Count);
        });
        Test("missing cards: an Ability that evolves as a Pokemon nobody has printed is a load error", () =>
        {
            var db = new CardDatabase().Add(World.Mon("Plain", "fire", 60));
            db.Add(new CardDefinition { Id = "Odd", Name = "Odd", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 60, Stage = PokemonStage.Basic, Types = new() { "fire" },
                Abilities = new() { new AbilityDefinition { Id = "o", Name = LocalizedText.FromPlainString("O"), Usage = AbilityUsage.Passive, Effects = new() { new EffectData { Type = "EvolvesAs", Card = "Evee" } } } } } });
            Assert.True(Check.Throws<InvalidDataException>(() => db.ValidateEvolutionLinks()).Message.Contains("Evee"), "the misspelt name is named");
        });
        Test("missing cards: Regal Bloom gives 30 HP for each [G] Energy, and losing the Energy can Knock Serperior Out", () =>
        {
            var w = Table();
            var snake = Place(w, "p1", "Serperior", "bench", "grass", "grass", "water"); Place(w, "p1", "Dummy", "active"); Place(w, "p2", "Dummy", "active");
            Assert.Equal(160, Modifiers.MaxHp(w.Ctx("p1", snake.InstanceId), snake), "two [G] Energy; the [W] adds nothing");
            Assert.Equal(300, Modifiers.MaxHp(w.Ctx("p1", snake.InstanceId), w.P1.Active!), "only itself");
            snake.Damage = 120;
            w.Run(w.Ctx("p1", snake.InstanceId), World.E("EnergyDiscard", "self", 1, "water"));
            Assert.True(w.P1.Bench.Contains(snake), "160 HP against 120 damage");
            w.Run(w.Ctx("p1", snake.InstanceId), World.E("EnergyDiscard", "self", 2, "grass"));
            Assert.True(!w.P1.Bench.Contains(snake) && w.P2.Points == 1, "100 HP against 120 damage");
        });
        Test("missing cards: a Serperior that pays its retreat with the Energy that kept it alive is Knocked Out", () =>
        {
            var w = Table();
            var snake = Place(w, "p1", "Serperior", "active", "grass", "grass"); snake.Damage = 110; var next = Place(w, "p1", "Dummy", "bench"); Place(w, "p2", "Dummy", "active");
            w.Engine.Act(new RetreatAction("p1", next.InstanceId, new[] { "grass", "grass" }));
            Assert.True(w.P1.Active == next && w.P1.Bench.Count == 0 && w.P2.Points == 1, "it left the Active Spot, and then the game");
        });
        Test("missing cards: Flog does 60 more on heads (Serperior)", () =>
        {
            foreach (var (heads, expected) in new[] { (true, 120), (false, 60) })
            {
                var w = Table();
                Place(w, "p1", "Serperior", "active", Of("grass", 3)); var foe = Place(w, "p2", "Dummy", "active");
                w.Rng.Coins.Enqueue(heads);
                Attack(w, "flog");
                Assert.Equal(expected, foe.Damage);
            }
        });

        // ---- Tools into the deck, before the damage
        Test("missing cards: Mischievous Ring shuffles every Tool of the opponent's Pokemon into their deck before the damage (Hoopa)", () =>
        {
            var w = Table();
            var mine = Place(w, "p1", "Hoopa", "active", "colorless"); Tool(w, mine, "Cape");
            var foe = Place(w, "p2", "Dummy", "active"); Tool(w, foe, "Padding"); var bench = Place(w, "p2", "Dummy Seven", "bench"); Tool(w, bench, "Cape"); bench.Damage = 80;
            int deck = w.P2.Deck.Count;
            Attack(w, "mischievous-ring");
            Assert.Equal(20, foe.Damage, "the Padding is gone before the damage is done");
            Assert.True(foe.AttachedTools.Count == 0 && mine.AttachedTools.Count == 1, "only the opponent's Tools");
            Assert.True(!w.P2.Bench.Contains(bench) && w.P1.Points == 1, "a Pokemon its Cape was keeping in play is Knocked Out");
            Assert.True(w.P2.Deck.Count >= deck + 1 && w.P2.Deck.Concat(w.P2.Hand).Count(c => w.Db.Get(c.DefinitionKey).Name is "Padding" or "Cape") == 2 && w.P2.Discard.All(c => w.Db.Get(c.DefinitionKey).Trainer == null), "both Tools went to the deck, none to the discard pile");
            Assert.Equal(2, ((CardsShuffledIntoDeck)w.Log("CardsShuffledIntoDeck").Single().Data!).Count, "told once, for both");
        });

        // ---- answering a retreat
        Test("missing cards: Snapping Trap hits the Pokemon that comes in when the opponent retreats, once per turn left (Galarian Stunfisk; without Weakness, our reading)", () =>
        {
            var w = Table();
            Place(w, "p1", "Galarian Stunfisk", "active", "metal", "colorless"); var out_ = Place(w, "p2", "Dummy", "active", "fire"); var in_ = Place(w, "p2", "Dummy", "bench");
            Attack(w, "snapping-trap");
            Assert.Equal(40, out_.Damage);
            w.Engine.Act(new RetreatAction("p2", in_.InstanceId, new[] { "fire" }));
            Assert.True(w.P2.Active == in_ && in_.Damage == 40 && out_.Damage == 40, "the new Active Pokemon takes 40, the one that left nothing more");
        });
        Test("missing cards: Snapping Trap stays quiet when the opponent switches by an effect, or a turn later", () =>
        {
            var w = Table();
            Place(w, "p1", "Galarian Stunfisk", "active", "metal", "colorless"); Place(w, "p2", "Dummy", "active", "fire"); var in_ = Place(w, "p2", "Dummy", "bench");
            Attack(w, "snapping-trap");
            w.Run(w.Ctx("p2", w.P2.Active!.InstanceId), World.E("Switch", "self"));
            Assert.True(w.P2.Active == in_ && in_.Damage == 0, "a switch is not a retreat");
            var late = Table();
            Place(late, "p1", "Galarian Stunfisk", "active", "metal", "colorless"); Place(late, "p2", "Dummy", "active", "fire"); var next = Place(late, "p2", "Dummy", "bench");
            Attack(late, "snapping-trap"); late.Engine.Act(new EndTurnAction("p2")); late.Engine.Act(new EndTurnAction("p1"));
            late.Engine.Act(new RetreatAction("p2", next.InstanceId, new[] { "fire" }));
            Assert.Equal(0, next.Damage, "it was for one turn");
        });
        Test("missing cards: a Pokemon Knocked Out as it comes in is a point, and the opponent promotes another", () =>
        {
            var w = Table();
            Place(w, "p1", "Galarian Stunfisk", "active", "metal", "colorless"); var out_ = Place(w, "p2", "Dummy", "active", "fire"); var weak = Place(w, "p2", "Dummy Seven", "bench"); weak.Damage = 40; var spare = Place(w, "p2", "Dummy", "bench");
            Attack(w, "snapping-trap");
            w.Engine.Act(new RetreatAction("p2", weak.InstanceId, new[] { "fire" }));
            Assert.True(w.P1.Points == 1 && w.S.PendingChoice?.PlayerId == "p2" && w.S.ActivePlayerId == "p2", "Knocked Out: p2 chooses, in its own turn");
            Pick(w, "p2", spare);
            Assert.True(w.P2.Active == spare && w.P2.Bench.Contains(out_), "and play goes on");
        });

        // ---- moving Energy anywhere
        Test("missing cards: Energy Blender puts your Energy wherever you like, one type at a time, or leaves it (Delcatty)", () =>
        {
            var w = Table();
            var cat = Place(w, "p1", "Delcatty", "active", "fire", "fire", "water"); var a = Place(w, "p1", "Dummy", "bench", "fire"); var b = Place(w, "p1", "Dummy", "bench"); var foe = Place(w, "p2", "Dummy", "active", "fire");
            Attack(w, "energy-blender");
            Assert.True(w.S.PendingChoice!.Kind == "mode" && foe.Damage == 50, "the damage is done, then the player is asked whether to move any");
            var move = w.Engine.GenerateLegalActions("p1").OfType<SubmitChoiceAction>().First();
            w.Engine.Act(move);
            void Divide(params (CardInstance To, int N)[] parts) => w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(w.S.PendingChoice!.ContextId, parts.Select(p => new Candidate(CandidateIds.Pokemon(p.To.InstanceId), p.N)))));
            Assert.True(w.S.PendingChoice!.Kind == "distribute", "how to divide the first type");
            var first = w.S.PendingChoice.Prompt!.Contains("water");
            if (first) { Divide((b, 1)); Divide((cat, 1), (b, 2)); } else { Divide((cat, 1), (b, 2)); Divide((b, 1)); }
            Assert.True(w.S.PendingChoice == null && w.S.ActivePlayerId == "p2", "nothing more to ask");
            Assert.True(Count(cat, "fire") == 1 && Count(cat, "water") == 0 && a.AttachedEnergy.Count == 0 && Count(b, "fire") == 2 && Count(b, "water") == 1, "where the player said, and none lost or made");
            Assert.Equal(1, foe.AttachedEnergy.Count, "the opponent's stays");
        });
        Test("missing cards: Energy Blender may be declined, and moves nothing then", () =>
        {
            var w = Table();
            var cat = Place(w, "p1", "Delcatty", "active", "fire", "fire"); Place(w, "p1", "Dummy", "bench"); Place(w, "p2", "Dummy", "active");
            Attack(w, "energy-blender");
            w.Engine.Act(w.Engine.GenerateLegalActions("p1").OfType<SubmitChoiceAction>().Last());
            Assert.True(cat.AttachedEnergy.Count == 2 && w.Log("EnergyMoved").Count() == 0 && w.S.ActivePlayerId == "p2");
        });

        // ---- an attack used twice
        Test("missing cards: Double-Punching Family hits twice, each with its own Weakness and its own Reactions (Mega Kangaskhan ex; our reading of \"used twice in a row\")", () =>
        {
            var w = Table();
            Place(w, "p1", "Mega Kangaskhan ex", "active", Of("colorless", 3)); var foe = Place(w, "p2", "Weak Dummy", "active");
            Attack(w, "double-punching-family");
            Assert.Equal(160, foe.Damage, "80 and 20 for Weakness, then 40 and 20 for Weakness");
            Assert.True(w.Log("AttackDeclared").Count() == 2 && w.Log("TurnEnded").Count() == 1 && w.S.ActivePlayerId == "p2", "two attacks in one turn");
            var spiky = Table();
            var mother = Place(spiky, "p1", "Mega Kangaskhan ex", "active", Of("colorless", 3)); Place(spiky, "p2", "Thorny", "active");
            Attack(spiky, "double-punching-family");
            Assert.Equal(40, mother.Damage, "Thorns answer both hits");
        });
        Test("missing cards: Double-Punching Family: after a Knock Out the opponent chooses first, then the second attack hits the new Active, also when the game was saved in between", () =>
        {
            foreach (var saved in new[] { false, true })
            {
                var w = Table();
                Place(w, "p1", "Mega Kangaskhan ex", "active", Of("colorless", 3)); Place(w, "p2", "Dummy Eighty", "active"); var a = Place(w, "p2", "Dummy", "bench"); var b = Place(w, "p2", "Dummy", "bench");
                Attack(w, "double-punching-family");
                Assert.True(w.P1.Points == 1 && w.S.PendingChoice?.PlayerId == "p2" && a.Damage == 0 && b.Damage == 0, "the second attack waits for the choice");
                var engine = w.Engine;
                if (saved)
                {
                    engine = new RulesEngine(World.LoadRuleset(), w.Db, new EventBus(), new ScriptedRng()) { VerifyInvariants = true, AllowScenarios = true };
                    engine.Load(w.Engine.Save());
                }
                engine.PerformAction(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(engine.State.PendingChoice!.ContextId, b.InstanceId)));
                var p2 = engine.State.Player("p2");
                Assert.True(p2.Active!.InstanceId == b.InstanceId && p2.Active.Damage == 40 && p2.Bench.Single().Damage == 0 && engine.State.ActivePlayerId == "p2", $"40 to the new Active, then the turn ends (saved: {saved})");
            }
        });
        Test("missing cards: Double-Punching Family stops when the first attack wins the game, or its Pokemon does not survive it", () =>
        {
            var won = Table();
            Place(won, "p1", "Mega Kangaskhan ex", "active", Of("colorless", 3)); Place(won, "p2", "Dummy Eighty", "active");
            Attack(won, "double-punching-family");
            Assert.True(won.S.Status == GameStatus.Finished && won.Log("AttackDeclared").Count() == 1, "no Pokemon left: over after the first");
            var lost = Table();
            var mother = Place(lost, "p1", "Mega Kangaskhan ex", "active", Of("colorless", 3)); mother.Damage = 170; Place(lost, "p1", "Dummy", "bench"); var foe = Place(lost, "p2", "Thorny", "active");
            Attack(lost, "double-punching-family");
            Assert.True(foe.Damage == 80 && lost.Log("AttackDeclared").Count() == 1, "Knocked Out by Thorns: no second attack");
        });

        Test("missing cards: an attack used twice is used twice by whoever copies it", () =>
        {
            var w = Table();
            var copier = Place(w, "p1", "Copier", "active"); var foe = Place(w, "p2", "Mega Kangaskhan ex", "active");
            Attack(w, "copy");
            Assert.Equal(120, foe.Damage, "80 and 40"); Assert.True(w.S.ActivePlayerId == "p2" && copier.Damage == 0);
        });

        // ---- a bonus that grows until the Pokemon leaves
        Test("missing cards: Heat-Up Crunch grows by 30 each time and starts over after leaving the Active Spot (Mega Mawile ex)", () =>
        {
            var w = Table();
            var mawile = Place(w, "p1", "Mega Mawile ex", "active", "metal", "colorless", "metal"); var bench = Place(w, "p1", "Dummy", "bench"); var foe = Place(w, "p2", "Dummy", "active");
            int last = 0;
            int Hit() { Attack(w, "heat-up-crunch"); w.Engine.Act(new EndTurnAction("p2")); int hit = foe.Damage - last; last = foe.Damage; return hit; }
            Assert.Equal(60, Hit()); Assert.Equal(90, Hit());
            w.Engine.Act(new RetreatAction("p1", bench.InstanceId, new[] { "metal" })); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2"));
            mawile.AttachedEnergy.Add("colorless"); bench.AttachedEnergy.Add("colorless"); w.Engine.RebaselineInvariants();
            w.Engine.Act(new RetreatAction("p1", mawile.InstanceId, new[] { "colorless" }));
            Assert.Equal(60, Hit(), "back to the printed damage");
        });

        // ---- a random pick for each Energy of one type
        Test("missing cards: Spending Rush picks once for each [M] Energy, whatever other Energy is attached (Gholdengo ex)", () =>
        {
            int Total(params string[] energy)
            {
                var w = Table();
                Place(w, "p1", "Gholdengo ex", "active", energy); Place(w, "p2", "Dummy", "active"); Place(w, "p2", "Dummy", "bench"); Place(w, "p2", "Dummy", "bench");
                Attack(w, "spending-rush");
                Assert.True(w.P2.AllBoardPokemon().All(p => p.Damage % 40 == 0), "40 for each time chosen");
                return w.P2.AllBoardPokemon().Sum(p => p.Damage);
            }
            Assert.Equal(40, Total("metal")); Assert.Equal(40, Total("metal", "fire"), "the [R] Energy does not count");
            Assert.Equal(120, Total("fire", "metal", "metal", "fire", "metal"));
        });
        Test("missing cards: Spending Rush can choose the same Pokemon more than once (Gholdengo ex)", () =>
        {
            var w = Table();
            Place(w, "p1", "Gholdengo ex", "active", "metal", "metal", "metal", "fire"); var foe = Place(w, "p2", "Dummy", "active");
            Attack(w, "spending-rush");
            Assert.Equal(120, foe.Damage, "alone, it is chosen all three times");
        });
        Test("missing cards: a filtered number of picks is written back as it was read, one type or several, and saved with the game", () =>
        {
            foreach (var type in new[] { "\"metal\"", "[\"metal\",\"fire\"]" })
            {
                string json = "{\"query\":{\"entity\":\"pokemon\",\"zone\":{\"location\":\"bench\"},\"owner\":\"opponent\"},\"selection\":{\"cardinality\":{\"mode\":\"exactly\",\"value\":{\"per\":{\"subject\":\"self\",\"count\":\"energyAttached\",\"filter\":{\"type\":" + type + "}}}},\"selectionMode\":\"random\"}}";
                var spec = TargetSpecParser.Parse(System.Text.Json.JsonDocument.Parse(json).RootElement);
                Assert.True(TargetSpecWriter.Write(spec).ToJsonString().Contains("\"filter\":{\"type\":" + type + "}"), "written as authored");
                var saved = System.Text.Json.JsonSerializer.Serialize(((QueryTarget)spec).Selection);
                Assert.Equal(saved, System.Text.Json.JsonSerializer.Serialize(System.Text.Json.JsonSerializer.Deserialize<SelectionSpec>(saved)), "the save form");
                Assert.True(saved.Contains("metal"), "the save keeps the type");
            }
        });

        // ---- what the loader refuses
        Test("missing cards: the new shapes are refused at load when they would quietly do nothing or the wrong thing", () =>
        {
            Refused("of", """{ "type": "Discard", "id": "d", "target": { "query": { "entity": "card", "zone": { "location": "deck" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "top" } } }, { "type": "VariableDamage", "amount": 20, "per": { "ref": "d", "filter": { "cardType": "item" } } }""");
            Refused("unknown key 'kind'", """{ "type": "RevealDeck", "id": "d", "target": "self", "public": true, "count": 3 }, { "type": "VariableDamage", "amount": 20, "per": { "ref": "d", "of": "target", "filter": { "kind": "item" } } }""");
            Refused("whole number", """{ "type": "RevealDeck", "target": "self", "public": true, "count": 3, "filter": { "retreatCostAtLeast": "three" } }""");
            Refused("remainder", """{ "type": "RevealDeck", "target": "self", "public": true, "count": 3, "remainder": "bottom" }""");
            Refused("not an Energy type", """{ "type": "VariableDamage", "amount": 20, "per": { "subject": "opponent", "count": "energyInPlay", "filter": { "type": "ghost" } } }""");
            string Picks(string filter) => """{ "type": "Damage", "amount": 40, "target": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": { "per": { "subject": "self", "count": "energyAttached", "filter": """ + filter + """ } } }, "selectionMode": "random" } } }""";
            Refused("not an Energy type", Picks("""{ "type": "ghost" }""")); Refused("one key, `type`", Picks("""{ "stage": "basic" }""")); Refused("filter", Picks("""{ "type": 3 }"""));
            Refused("multiple of 10", """{ "type": "SetRemainingHp", "amount": 15 }""");
            Refused("needs an `amount`", """{ "type": "SetRemainingHp" }""");
            Refused("one effect", """{ "type": "RepeatAttack", "amount": 40 }, { "type": "Heal", "target": "self", "amount": 10 }""");
            Refused("one effect", """{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "RepeatAttack", "amount": 40 } ] }""");
            Refused("untilLeavesActive", """{ "type": "DamageModifier", "direction": "outgoing", "binding": "team", "amount": 30, "duration": "untilLeavesActive" }""");
            Refused("its own Pokemon", """{ "type": "HpModifier", "amount": 30, "per": { "subject": "self", "count": "maxHp" } }""", ability: true);
            Refused("its own Pokemon", """{ "type": "HpModifier", "binding": "team", "amount": 30, "per": { "subject": "self", "count": "energyAttached" } }""", ability: true);
            Refused("needs `card`", """{ "type": "EvolvesAs" }""", ability: true);
            Assert.Equal("", Load("""{ "type": "RepeatAttack", "amount": 40 }"""));
        });
    }
}
