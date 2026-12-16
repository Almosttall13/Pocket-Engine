using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// Set Coverage - B1 (Mega Rising), audit probes: the B1 effect texts that have NO encoded twin in the repo, each as the most natural encoding loaded through the real loader
/// (same method as <see cref="A3aB3aProbeTests"/>). `RefusedWith` null: expected to load. "*": expected refused. The expectation was written BEFORE the first run.
/// A probe says nothing about whether the card PLAYS right.
/// </summary>
public static class B1ProbeTests
{
    private sealed record Probe(string Id, string Card, string Text, string CardJson, string? RefusedWith);

    private static string Mon(string attacks = "", string abilities = "", string types = "\"colorless\"", string stage = "basic", string name = "Probe") =>
        $$"""{ "id": "X-1", "name": "{{name}}", "cardType": "pokemon", "pokemon": { "stage": "{{stage}}", "hp": 60, "types": [{{types}}], "retreatCost": 1, "attacks": [ {{attacks}} ], "abilities": [ {{abilities}} ] } }""";

    private static string Atk(string effects, string damage = "10", string name = "Hit") =>
        $$"""{ "id": "hit", "name": { "en": "{{name}}" }, "cost": [], "damage": {{damage}}, "effects": [ {{effects}} ], "text": {} }""";

    private static string Abi(string effects, string usage = "onceEachTurn", string? trigger = null) =>
        $$"""{ "id": "a", "name": { "en": "A" }, {{(usage == "" ? "" : $"\"usage\": \"{usage}\", ")}}{{(trigger == null ? "" : $"\"trigger\": \"{trigger}\", ")}}"effects": [ {{effects}} ], "text": {} }""";

    private static string Trainer(string kind, string effects, string extra = "") =>
        $$"""{ "id": "X-1", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "{{kind}}", {{extra}}"effects": [ {{effects}} ], "text": {} } }""";

    private static string Pick(string entity, string zone, string owner, string filters = "", int n = 1, string mode = "choose") =>
        $$"""{ "query": { "entity": "{{entity}}", "zone": { "location": {{zone}} }, "owner": "{{owner}}"{{(filters == "" ? "" : $", \"filters\": [ {filters} ]")}} }, "selection": { "cardinality": { "mode": "exactly", "value": {{n}} }, "selectionMode": "{{mode}}"{{(mode == "choose" ? ", \"chooser\": \"controller\"" : "")}} } }""";

    private const string OppBench1 = """{ "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }""";
    private const string OppBenchAll = """{ "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "all" } } }""";
    private const string OwnAll = """{ "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "self" }, "selection": { "cardinality": { "mode": "all" } } }""";
    private const string OwnBench1 = """{ "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }""";

    private const string OppAll = """{ "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "all" } } }""";


    private static readonly Probe[] Probes =
    {
        // ---- Cocoon line / Dustox
        new("P01", "Silcoon, Cascoon / Harden", "During your opponent's next turn, prevent all damage done to this Pokemon by attacks if that damage is 40 or less.",
            Mon(attacks: Atk("""{ "type": "Reaction", "on": "damageIncoming", "target": "self", "duration": "opponentNextTurn", "condition": [ { "subject": "event", "check": "eventDamage", "operator": "<=", "value": 40 } ], "then": [ { "type": "ReduceDamage", "amount": "all" } ] }""", "0")), null),
        new("P02", "Dustox / Select Powder", "Choose either Poisoned or Confused. Your opponent's Active Pokemon is now affected by that Special Condition. (Choose, in an attack)",
            Mon(attacks: Atk("""{ "type": "Choose", "options": [ { "id": "p", "label": { "en": "Poisoned" }, "effects": [ { "type": "ApplyStatus", "target": "activeOpponent", "status": "poisoned" } ] }, { "id": "c", "label": { "en": "Confused" }, "effects": [ { "type": "ApplyStatus", "target": "activeOpponent", "status": "confused" } ] } ] }""", "0")), null),
        new("P03", "Shiftry / Nipping Cyclone", "Discard a random card from your opponent's hand.",
            Mon(attacks: Atk($$"""{ "type": "Discard", "target": {{Pick("card", "\"hand\"", "opponent", "", 1, "random")}} }""", "90")), null),
        new("P04", "Whimsicott ex / Grass Knot", "+30 damage for each Energy in your opponent's Active Pokemon's Retreat Cost.",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 30, "per": { "subject": "activeOpponent", "count": "retreatCost" } }""", "30")), null),
        new("P05", "Lilligant / Toughness Aroma", "Each of your [G] Pokemon gets +20 HP.",
            Mon(abilities: Abi("""{ "type": "HpModifier", "amount": 20, "binding": "team", "appliesWhen": [ { "subject": "self", "check": "type", "value": "grass" } ] }""", "passive")), null),
        new("P06", "Virizion, Keldeo, Terrakion, Cobalion / Sacred Sword", "During your next turn, this Pokemon can't use Sacred Sword.",
            Mon(attacks: Atk("""{ "type": "Denial", "deny": "attack", "target": "self", "duration": "yourNextTurn", "attackId": "hit" }""", "100")), null),
        new("P07", "Arcanine / Fire Fang", "Flip a coin. If heads, your opponent's Active Pokemon is now Burned.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "ApplyStatus", "target": "activeOpponent", "status": "burned" } ] }""", "60")), null),
        new("P08", "Ho-Oh / Blessed Burn", "Heal 30 damage from each of your Benched Basic Pokemon.",
            Mon(attacks: Atk("""{ "type": "Heal", "amount": 30, "target": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self", "filters": [ { "check": "stage", "value": "basic" } ] }, "selection": { "cardinality": { "mode": "all" } } } }""", "60")), null),
        new("P09", "Mega Blaziken ex / Mega Burning", "Discard a [R] Energy from this Pokemon. Your opponent's Active Pokemon is now Burned.",
            Mon(attacks: Atk("""{ "type": "EnergyDiscard", "target": "self", "energyType": "fire", "amount": 1 }, { "type": "ApplyStatus", "target": "activeOpponent", "status": "burned" }""", "120")), null),
        new("P10", "Chandelure / Slow Sear", "Once during your turn, you may discard the top card of your opponent's deck.",
            Mon(abilities: Abi($$"""{ "type": "Discard", "target": {{Pick("card", "\"deck\"", "opponent", "", 1, "top")}} }""")), null),
        new("P11", "Magikarp / Waterfall Evolution", "Put a random card from your deck that evolves from this Pokemon onto this Pokemon to evolve it.",
            Mon(attacks: Atk("""{ "type": "EvolveFromDeck", "target": "self" }""", "0")), null),
        new("P12", "Mega Gyarados ex / Mega Blaster", "Discard the top 3 cards of your opponent's deck.",
            Mon(attacks: Atk($$"""{ "type": "Discard", "target": {{Pick("card", "\"deck\"", "opponent", "", 3, "top")}} }""", "140")), null),
        new("P13", "Ludicolo / Rhythmic Steps", "If you have exactly 1, 3, or 5 cards in your hand, this attack does 60 more damage.",
            Mon(attacks: Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 60, "duration": "instant", "condition": [ { "anyOf": [ { "subject": "player", "check": "handSize", "operator": "==", "value": 1 }, { "subject": "player", "check": "handSize", "operator": "==", "value": 3 }, { "subject": "player", "check": "handSize", "operator": "==", "value": 5 } ] } ] }""", "60")), null),
        new("P14", "Wailord / Whale Pump", "+10 damage for each [W] Energy attached to this Pokemon.",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 10, "per": { "subject": "self", "count": "energyAttached", "filter": { "type": "water" } } }""", "70")), null),
        new("P15", "Carracosta / Blocking Shell", "During your opponent's next turn, prevent all damage done to this Pokemon by attacks from Basic Pokemon.",
            Mon(attacks: Atk("""{ "type": "Reaction", "on": "damageIncoming", "target": "self", "duration": "opponentNextTurn", "condition": [ { "subject": "event", "check": "eventSourceStage", "value": "basic" } ], "then": [ { "type": "ReduceDamage", "amount": "all" } ] }""", "90")), null),
        new("P16", "Jellicent / Bouncy Body", "If in the Active Spot and damaged by an attack, take a [W] Energy from your Energy Zone and attach it to 1 of your Benched Pokemon. (a CHOICE in a passive Reaction's then)",
            Mon(abilities: Abi($$"""{ "type": "Reaction", "on": "damaged", "condition": [ { "subject": "self", "check": "zone", "value": "active" } ], "then": [ { "type": "AttachEnergy", "target": {{OwnBench1}}, "energyType": "water", "amount": 1, "source": "energyZone" } ] }""", "passive")), "inside a Reaction"),
        new("P17", "Greninja ex / Shifting Stream", "Once during your turn, you may switch your Active [W] Pokemon with 1 of your Benched Pokemon.",
            Mon(abilities: Abi($$"""{ "type": "Switch", "target": "activeSelf", "chooser": "controller", "destination": {{OwnBench1}}, "condition": [ { "subject": "activeSelf", "check": "type", "value": "water" } ] }""")), null),
        new("P18", "Eiscue / Ice Face", "If this Pokemon has full HP, it takes -40 damage from attacks from your opponent's Pokemon.",
            Mon(abilities: Abi("""{ "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -40, "duration": "permanent", "condition": [ { "subject": "self", "check": "damage", "operator": "==", "value": 0 } ] }""", "passive")), null),
        new("P19", "Jolteon ex / Electromagnetic Wall", "While in the Active Spot, whenever your opponent attaches an Energy from their Energy Zone to 1 of their Pokemon, do 20 damage to that Pokemon.",
            Mon(abilities: Abi("""{ "type": "Reaction", "on": "energyAttachedFromZone", "binding": "opponent", "condition": [ { "subject": "self", "check": "zone", "value": "active" } ], "then": [ { "type": "Damage", "target": { "ref": "attached", "of": "target" }, "amount": 20 } ] }""", "passive")), "not defined earlier"),
        new("P20", "Mega Ampharos ex / Lightning Lancer", "1 of your opponent's Benched Pokemon is chosen at random 3 times. For each time a Pokemon was chosen, also do 20 damage to it.",
            Mon(attacks: Atk("""{ "type": "Damage", "amount": 20, "target": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 3 }, "selectionMode": "random", "withReplacement": true } } }""", "90")), null),
        new("P21", "Dedenne / Electric Nibbling", "Discard a [L] Energy from your opponent's Active Pokemon.",
            Mon(attacks: Atk("""{ "type": "EnergyDiscard", "target": "activeOpponent", "energyType": "lightning", "amount": 1 }""", "20")), null),
        new("P22", "Sableye / Dirty Throw", "Discard a card from your hand. If you can't, this attack does nothing.",
            Mon(attacks: Atk($$"""{ "type": "DamagePrevention", "direction": "outgoing", "target": "self", "condition": [ { "subject": "player", "check": "handSize", "operator": "==", "value": 0 } ] }, { "type": "Discard", "target": {{Pick("card", "\"hand\"", "self")}} }""", "70")), null),
        new("P23", "Cofagrigus / Soul Shot", "Discard 2 cards from your hand. If you can't discard 2 cards, this attack does nothing.",
            Mon(attacks: Atk($$"""{ "type": "DamagePrevention", "direction": "outgoing", "target": "self", "condition": [ { "subject": "player", "check": "handSize", "operator": "<", "value": 2 } ] }, { "type": "Discard", "target": {{Pick("card", "\"hand\"", "self", "", 2)}} }""", "120")), null),
        new("P24", "Mega Altaria ex, Altaria / Mega Harmony, Do the Wave", "+30 (+20) damage for each of your Benched Pokemon.",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 30, "per": { "subject": "player", "count": "benchSize" } }""", "30")), null),
        new("P25", "Drifblim / Balloon Barrage", "+20 damage for each Energy attached to this Pokemon.",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": { "subject": "self", "count": "energyAttached" } }""", "20")), null),
        new("P26", "Gothitelle / Stellar Cradle", "During your opponent's next turn, if they attach Energy from their Energy Zone to the Defending Pokemon, that Pokemon will be Asleep.",
            Mon(attacks: Atk("""{ "type": "Reaction", "on": "energyAttachedFromZone", "target": "activeOpponent", "binding": "instance", "duration": "opponentNextTurn", "then": [ { "type": "ApplyStatus", "target": { "ref": "holder", "of": "target" }, "status": "asleep" } ] }""", "30")), null),
        new("P27", "Klefki / Dismantling Keys", "Once during your turn, if this Pokemon is on your Bench, you may discard all Pokemon Tools from your opponent's Active Pokemon. If you do, discard this Pokemon.",
            Mon(abilities: Abi($$"""{ "type": "Discard", "id": "t", "target": { "query": { "entity": "tool", "zone": { "location": "attached", "attachedTo": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "opponent" } }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "all" } } }, "condition": [ { "subject": "self", "check": "zone", "value": "bench" } ] }, { "type": "Discard", "target": { "type": "self" }, "condition": [ { "check": "resultCount", "ref": "t", "operator": ">=", "value": 1 } ] }""")), null),
        new("P28", "Hariyama / Slapping Knockdown", "Before doing damage, discard all Pokemon Tools from your opponent's Active Pokemon. (ORDER: before damage, `beforeDamage`)",
            Mon(attacks: Atk("""{ "type": "Discard", "beforeDamage": true, "target": { "query": { "entity": "tool", "zone": { "location": "attached", "attachedTo": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "opponent" } }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "all" } } } }""", "80")), null),
        new("P29", "Hippowdon / Crashing Fangs", "Flip a coin. If tails, during your next turn, this Pokemon can't attack.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 1, "onTails": [ { "type": "Denial", "deny": "attack", "target": "self", "duration": "yourNextTurn" } ] }""", "120")), null),
        new("P30", "Archeops / Wild Spin", "This attack does 20 damage to each of your opponent's Pokemon. During your next turn, this Pokemon's Wild Spin does +20 damage to each of your opponent's Pokemon.",
            Mon(attacks: Atk($$"""{ "type": "Damage", "amount": 20, "target": {{OppAll}} }, { "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 20, "duration": "yourNextTurn", "attackId": "hit", "appliesToBench": true }""", "0")), null),
        new("P31", "Golurk / Heavy Rocket", "Reveal the top 3 cards of your deck. 60 damage for each Pokemon with a Retreat Cost of 3 or more you find there. Shuffle the revealed cards back.",
            Mon(attacks: Atk("""{ "type": "LookAtDeck", "id": "l", "count": 3, "public": true, "remainder": "shuffle" }, { "type": "VariableDamage", "target": "activeOpponent", "amount": 60, "per": { "ref": "l", "of": "count" } }""", "0")), "produces no result"),
        new("P32", "Crabominable / Last-Chance Punch", "If this Pokemon's remaining HP is 30 or less, +60 damage.",
            Mon(attacks: Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 60, "duration": "instant", "condition": [ { "subject": "self", "check": "remainingHp", "operator": "<=", "value": 30 } ] }""", "60")), null),
        new("P33", "Coalossal / Coal Drop", "If your opponent's Active Pokemon is a [G] Pokemon, +50 damage.",
            Mon(attacks: Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 50, "duration": "instant", "condition": [ { "subject": "activeOpponent", "check": "type", "value": "grass" } ] }""", "40")), null),
        new("P34", "Honchkrow / Evil Admonition", "+40 damage for each of your opponent's Pokemon in play that has an Ability.",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 40, "per": { "subject": "opponent", "count": "boardSize", "filter": { "hasAbility": "true" } } }""", "0")), null),
        new("P35", "Mega Absol ex / Darkness Claw", "Your opponent reveals their hand. Choose a Supporter card you find there and discard it.",
            Mon(attacks: Atk($$"""{ "type": "RevealHand", "target": "allOpponent" }, { "type": "Discard", "target": {{Pick("card", "\"hand\"", "opponent", """{ "check": "cardType", "value": "supporter" }""")}} }""", "100")), null),
        new("P36", "Drapion / Stun Poison", "Flip a coin. If heads, your opponent's Active Pokemon is now Poisoned and Paralyzed.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "ApplyStatus", "target": "activeOpponent", "status": "poisoned" }, { "type": "ApplyStatus", "target": "activeOpponent", "status": "paralyzed" } ] }""", "70")), null),
        new("P37", "Hydreigon / Roar in Unison", "Once during your turn, take 2 [D] Energy from your Energy Zone and attach it to this Pokemon. If you do, do 30 damage to this Pokemon.",
            Mon(abilities: Abi("""{ "type": "AttachEnergy", "id": "a", "target": "self", "energyType": "darkness", "amount": 2, "source": "energyZone" }, { "type": "Damage", "target": "self", "amount": 30, "condition": [ { "check": "ran", "ref": "a" } ] }""")), null),
        new("P38", "Dragalge ex / Poison Point", "If in the Active Spot and damaged by an attack from your opponent's Pokemon, the Attacking Pokemon is now Poisoned.",
            Mon(abilities: Abi("""{ "type": "Reaction", "on": "damaged", "condition": [ { "subject": "self", "check": "zone", "value": "active" } ], "then": [ { "type": "ApplyStatus", "target": { "ref": "attacker", "of": "target" }, "status": "poisoned" } ] }""", "passive")), null),
        new("P39", "Morgrem / False Surrender", "This attack's damage isn't affected by any effects on your opponent's Active Pokemon.",
            Mon(attacks: """{ "id": "hit", "name": { "en": "Hit" }, "cost": [], "damage": 50, "ignoresOpposingEffects": true, "effects": [], "text": {} }"""), null),
        new("P40", "Aegislash / Cursed Metal", "Attacks used by your [P] Pokemon and [M] Pokemon do +30 damage to your opponent's Active Pokemon.",
            Mon(abilities: Abi("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "team", "target": "self", "amount": 30, "duration": "permanent", "appliesWhen": [ { "anyOf": [ { "subject": "self", "check": "type", "value": "psychic" }, { "subject": "self", "check": "type", "value": "metal" } ] } ] }""", "passive")), null),
        new("P41", "Corviknight / Iron Wings", "Discard 2 [M] Energy from this Pokemon. During your opponent's next turn, this Pokemon takes -50 damage from attacks.",
            Mon(attacks: Atk("""{ "type": "EnergyDiscard", "target": "self", "energyType": "metal", "amount": 2 }, { "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -50, "duration": "opponentNextTurn" }""", "130")), null),
        new("P42", "Druddigon / Giga Claw", "Flip 2 coins. If both of them are tails, this attack does nothing.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 2, "id": "f" }, { "type": "DamagePrevention", "direction": "outgoing", "target": "self", "condition": [ { "check": "triggered", "ref": "f", "value": false } ] }""", "100")), null),
        new("P43", "Pidgeot / Twister", "Flip 2 coins. For each heads, discard a random Energy from your opponent's Active Pokemon. If both of them are tails, this attack does nothing.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 2, "id": "f", "perHeads": [ { "type": "EnergyDiscard", "target": "activeOpponent", "energyType": "random", "amount": 1 } ] }, { "type": "DamagePrevention", "direction": "outgoing", "target": "self", "condition": [ { "check": "triggered", "ref": "f", "value": false } ] }""", "60")), null),
        new("P44", "Tauros ex / Wild Tackle", "Flip a coin. If tails, this Pokemon also does 30 damage to itself.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 1, "onTails": [ { "type": "Damage", "target": "self", "amount": 30 } ] }""", "100")), null),
        new("P45", "Eevee / Boosted Evolution", "As long as this Pokemon is in the Active Spot, it can evolve during your first turn or the turn you play it.",
            Mon(abilities: Abi("""{ "type": "EvolutionOverride", "binding": "instance", "target": "self", "canEvolveOnFirstTurn": true, "canEvolveSameTurnPlaced": true, "condition": [ { "subject": "self", "check": "zone", "value": "active" } ] }""", "passive")), "canEvolveOnFirstTurn"),
        new("P46", "Ambipom / Excited Tail", "Flip 2 coins. 30 damage for each heads. If this Pokemon has Lucky Mittens attached, flip 4 coins instead.",
            Mon(stage: "stage1", attacks: Atk("""{ "type": "FlipCoins", "id": "f2", "coins": 2, "condition": [ { "subject": "self", "check": "toolAttached", "value": "Lucky Mittens", "negate": true } ] }, { "type": "FlipCoins", "id": "f4", "coins": 4, "condition": [ { "subject": "self", "check": "toolAttached", "value": "Lucky Mittens" } ] }, { "type": "VariableDamage", "target": "activeOpponent", "amount": 30, "per": { "ref": "f2", "of": "count" } }, { "type": "VariableDamage", "target": "activeOpponent", "amount": 30, "per": { "ref": "f4", "of": "count" } }""", "0")), null),
        new("P47", "Delcatty / Search for Friends", "Once during your turn, when you play this Pokemon from your hand to evolve 1 of your Pokemon, you may put a Supporter card from your discard pile into your hand.",
            Mon(stage: "stage1", abilities: Abi("""{ "type": "Search", "source": "discard", "filter": { "cardType": "supporter" }, "count": 1, "destination": "hand" }""", "", "onEvolve")), null),
        new("P48", "Spinda / Dizzying Headbutt", "Both Active Pokemon are now Confused.",
            Mon(attacks: Atk("""{ "type": "ApplyStatus", "target": "activeSelf", "status": "confused" }, { "type": "ApplyStatus", "target": "activeOpponent", "status": "confused" }""", "30")), null),
        new("P49", "Furfrou / Fur Coat", "This Pokemon takes -20 damage from attacks.",
            Mon(abilities: Abi("""{ "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -20, "duration": "permanent" }""", "passive")), null),
    };

    private static string? TryLoad(string cardJson)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "x", "setVersion": 1, "cards": [ {{cardJson}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return null; }
        catch (Exception ex) { return ex.Message.Replace("\n", " "); }
        finally { File.Delete(path); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        foreach (var probe in Probes)
            yield return ($"B1 probe {probe.Id}: {probe.Card} {(probe.RefusedWith == null ? "loads" : "is refused (gap open)")}", () =>
            {
                var error = TryLoad(probe.CardJson);
                Console.WriteLine($"#   {probe.Id} {probe.Card}: {(error == null ? "loads" : "refused: " + (error.Length > 700 ? error[..700] : error))}");
                if (probe.RefusedWith == null) Check.True(error == null, $"'{probe.Text}' should load but the loader says: {error}");
                else if (probe.RefusedWith == "*") Check.True(error != null, $"'{probe.Text}' was expected to be refused but it loads now: close the gap and flip this expectation");
                else Check.True(error != null && error.Contains(probe.RefusedWith, StringComparison.OrdinalIgnoreCase),
                    $"'{probe.Text}' was expected to be refused ({probe.RefusedWith}) but the loader says: {error ?? "nothing - it loads now"}");
            });
    }
}
