using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// Dual Fusion (C1) probe ledger (docs/c1-dual-fusion-plan). Same method as <see cref="SurveyProbeTests"/>: the most natural encoding of a REAL C1 card text, loaded through the
/// real loader. A probe that loads says the text can be WRITTEN today; one that is refused is a gap, and the refusal says why. The expectation is written down here, so closing a
/// gap flips a test: move the line in the survey, then change the expectation. A probe says nothing about whether the card then PLAYS right: that is for the card's own test.
/// </summary>
public static class C1ProbeTests
{
    /// <summary>`RefusedWith` null: the loader accepts the card. Otherwise the part of the refusal that names the gap (case-insensitive).</summary>
    private sealed record Probe(string Id, string Card, string Text, string CardJson, string? RefusedWith);

    private static string Mon(string attacks = "", string abilities = "", string types = "\"fire\"", string stage = "basic", string name = "Probe") =>
        $$"""{ "id": "X-1", "name": "{{name}}", "cardType": "pokemon", "pokemon": { "stage": "{{stage}}", "hp": 60, "types": [{{types}}], "retreatCost": 1, "attacks": [ {{attacks}} ], "abilities": [ {{abilities}} ] } }""";

    private static string Atk(string effects, string damage = "10", string name = "Hit") =>
        $$"""{ "id": "hit", "name": { "en": "{{name}}" }, "cost": [], "damage": {{damage}}, "effects": [ {{effects}} ], "text": {} }""";

    private static string Abi(string effects, string usage = "onceEachTurn", string? trigger = null) =>
        $$"""{ "id": "a", "name": { "en": "A" }, "usage": "{{usage}}", {{(trigger == null ? "" : $"\"trigger\": \"{trigger}\", ")}}"effects": [ {{effects}} ], "text": {} }""";

    private static string Trainer(string kind, string effects, string extra = "") =>
        $$"""{ "id": "X-1", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "{{kind}}", {{extra}}"effects": [ {{effects}} ], "text": {} } }""";

    private const string OwnMon = """{ "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }""";

    private static readonly Probe[] Probes =
    {
        // ---- named gaps (section 4 of the plan): expected refused today ----
        new("G1", "Ribombee / Honey Gather", "Put a Sweet Honey rental card into your hand.",
            Mon(abilities: Abi("""{ "type": "CreateCard", "card": "Sweet Honey", "tag": "rental", "destination": "hand" }""")), null),
        new("G2", "Zangoose / Immunity", "This Pokemon can't be affected by any Special Conditions.",
            Mon(abilities: Abi("""{ "type": "Denial", "deny": "specialCondition", "target": "self", "duration": "permanent" }""", "passive")), null),
        new("G3", "Mega Mewtwo X ex / Dual Impact", "If a Stadium is in play, this attack does 40 more damage.",
            Mon(attacks: Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 40, "duration": "instant", "condition": [ { "subject": "player", "check": "stadiumInPlay" } ] }""", "100")), null),
        new("G4", "Rising Star", "You can use this card only if you have 3 or more different Pokemon types in play.",
            Trainer("supporter", """{ "type": "Switch", "target": "activeSelf", "chooser": "controller", "destination": "bench", "condition": [ { "subject": "player", "check": "distinctTypes", "operator": ">=", "value": 3 } ] }"""), null),
        new("G5", "Jigglypuff / Soothing Lullaby", "Asleep; your opponent flips 2 coins for this Special Condition and is still Asleep if either is tails.",
            Mon(attacks: Atk("""{ "type": "ApplyStatus", "target": "activeOpponent", "status": "asleep", "recoveryCoins": 2 }""", "30")), null),
        new("G6", "Raboot / Jumping Coach", "Flip 3 more coins for the Rabbit Jumping attack used by your Pokemon.",
            Mon(abilities: Abi("""{ "type": "CoinModifier", "attack": "Rabbit Jumping", "amount": 3, "binding": "team" }""", "passive")), null),
        new("G7", "Vespiquen / Honey Rush", "50 damage for each Sweet Honey in your hand (revealed).",
            Mon(attacks: Atk("""{ "type": "RevealHand", "public": true, "filter": { "name": "Sweet Honey" } }, { "type": "VariableDamage", "target": "activeOpponent", "amount": 50, "per": { "subject": "player", "count": "handCount:Sweet Honey" } }""", "50")), null),
        new("G8", "Hand limit (a ruleset rule, not card text)", "A draw at the maximum hand size draws nothing. Plain Draw loads; the limit is the ruleset's `hand` block.",
            Trainer("item", """{ "type": "Draw", "target": "self", "amount": 2 }"""), null),

        // ---- dual type ----
        new("Dual", "Mega Greninja ex / Splash of Darkness", "Two types; the Defending Pokemon can't retreat.",
            Mon(types: "\"water\", \"darkness\"", stage: "stage2", attacks: Atk("""{ "type": "Denial", "deny": "retreat", "target": "activeOpponent", "duration": "opponentNextTurn" }""", "100")), null),

        // ---- probes: expected to load ----
        new("P01", "Amoonguss / Astonish", "Look at a random card from your opponent's hand and shuffle it into their deck.",
            Mon(attacks: Atk("""{ "type": "ShuffleIntoDeck", "target": { "query": { "entity": "card", "zone": { "location": "hand" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "random" } } }""", "50")), null),
        new("P02", "Sweet Honey", "Flip a coin until you get tails. For each heads, heal 20 damage from that Pokemon.",
            Trainer("item", $$"""{ "type": "FlipCoins", "coins": "untilTails", "id": "f", "mode": "each", "target": {{OwnMon}}, "onHeads": [ { "type": "Heal", "target": { "type": "resultReference", "ref": "f" }, "amount": 20 } ] }"""), null),
        new("P03", "Mew ex / Secret Guidance", "Flip 3 coins; take that much [P] Energy from the Zone and attach it to your Benched [P] Pokemon in any way you like.",
            Mon(types: "\"psychic\"", attacks: Atk("""{ "type": "FlipCoins", "id": "flips", "coins": 3 }, { "type": "AttachEnergy", "target": "benchSelf", "filter": { "type": "psychic" }, "energyType": "psychic", "source": "energyZone", "distribution": "playerChoice", "pool": { "ref": "flips", "of": "count" } }""", "0")), null),
        new("P04", "Dewgong / Dual Blizzard", "Discard 2 [W] Energy; 60 damage to 2 of your opponent's Pokemon.",
            Mon(attacks: Atk("""{ "type": "EnergyDiscard", "target": "self", "energyType": "water", "amount": 2 }, { "type": "Damage", "amount": 60, "target": { "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 2 }, "selectionMode": "choose", "chooser": "controller" } } }""", "0")), null),
        new("P05", "Lunala / Wings of the Moone", "Move all Energy from this Pokemon to your Benched Pokemon in any way you like.",
            Mon(attacks: Atk("""{ "type": "MoveEnergy", "source": "activeSelf", "destination": "benchSelf", "energyType": "all", "amount": "all", "distribution": "playerChoice" }""", "110")), null),
        new("P06", "Melmetal / Metal Scrum", "All of your [M] Pokemon take -20 damage from attacks (does not stack).",
            Mon(abilities: Abi("""{ "type": "DamageModifier", "direction": "incoming", "binding": "team", "target": "self", "amount": -20, "duration": "permanent", "appliesWhen": [ { "subject": "self", "check": "type", "value": "metal" } ] }""", "passive")), null),
        new("P07", "Eviolite", "The Basic Pokemon this card is attached to takes -20 damage from attacks.",
            Trainer("tool", """{ "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -20, "duration": "permanent", "condition": [ { "subject": "self", "check": "stage", "value": "basic" } ] }"""), null),
        new("P08", "Light Ball", "Attacks used by the Pikachu ex this card is attached to do +30 damage to your opponent's Active Pokemon.",
            Trainer("tool", """{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 30, "duration": "permanent", "condition": [ { "subject": "self", "check": "name", "value": "Pikachu ex" } ] }"""), null),
        new("P09", "Lorelei", "This turn, attacks used by your Dewgong, Cloyster or Lapras do +30 damage to your opponent's Pokemon.",
            Trainer("supporter", """{ "type": "DamageModifier", "direction": "outgoing", "binding": "team", "target": { "type": "self" }, "amount": 30, "duration": "thisTurn", "appliesToBench": true, "appliesWhen": [ { "subject": "self", "check": "name", "value": ["Dewgong", "Cloyster", "Lapras"] } ] }"""), null),
        new("P10", "Blue's Provocation", "Only with Venusaur, Charizard, Blastoise or Pidgeot in play. Switch in 1 of your opponent's Benched Pokemon.",
            Trainer("supporter", """{ "type": "Switch", "target": { "query": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 } } }, "chooser": "controller", "destination": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller", "required": true } }, "condition": [ { "subject": "player", "check": "pokemonInPlay", "value": ["Venusaur", "Charizard", "Blastoise", "Pidgeot"] } ] }"""), null),
        new("P11", "Max Repel", "Switch out your opponent's Active Stage 2 Pokemon to the Bench. Your opponent chooses the new Active.",
            Trainer("item", """{ "type": "Switch", "target": { "query": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "opponent", "filters": [ { "check": "stage", "value": "stage2" } ] }, "selection": { "cardinality": { "mode": "exactly", "value": 1 } } }, "chooser": "opponent", "destination": "bench" }"""), null),
        new("P12", "Poke Mart Guy", "Put 2 random cards from among Super Potion, Max Repel and Full Heal from your deck into your hand.",
            Trainer("supporter", """{ "type": "SearchRandom", "filter": { "name": ["Super Potion", "Max Repel", "Full Heal"] }, "count": 2, "destination": "hand" }"""), null),
        new("P13", "Serena's Choice", "Look at the top 3 cards of your deck and put 1 of them into your hand. Shuffle back into your deck.",
            Trainer("supporter", """{ "type": "LookAtDeck", "target": "self", "count": 3, "take": 1, "destination": "hand", "remainder": "shuffle" }"""), null),
        new("P14", "Super Potion", "Heal 40 damage from 1 of your Pokemon that has any Energy attached. If you healed any damage, discard a random Energy from it.",
            Trainer("item", """{ "type": "Heal", "id": "h", "amount": 40, "target": { "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "self", "filters": [ { "check": "energyAttached", "operator": ">", "value": 0 } ] }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } }, { "type": "EnergyDiscard", "target": { "type": "resultReference", "ref": "h" }, "energyType": "random", "amount": 1, "condition": [ { "check": "resultCount", "ref": "h", "operator": ">=", "value": 1 } ] }"""), null),
        new("P15", "Pidgey / Find a Friend", "Put 1 random [C] Pokemon from your deck into your hand.",
            Mon(types: "\"colorless\"", attacks: Atk("""{ "type": "SearchRandom", "filter": { "cardType": "pokemon", "type": "colorless" }, "count": 1, "destination": "hand" }""", "0")), null),
        new("P16", "Eevee / Signs of Evolution", "Put a random card that evolves from Eevee from your deck into your hand.",
            Mon(types: "\"colorless\"", attacks: Atk("""{ "type": "SearchRandom", "filter": { "cardType": "pokemon", "evolvesFrom": "Eevee" }, "count": 1, "destination": "hand" }""", "0")), null),
        new("P17", "Frogadier / Sudden Duplication", "When you play this card from your hand to evolve, you may put a random Frogadier from your deck onto your Bench.",
            Mon(stage: "stage1", name: "Frogadier", abilities: Abi("""{ "type": "PutOnBench", "target": { "query": { "entity": "card", "zone": { "location": "deck" }, "owner": "self", "filters": [ { "check": "name", "value": "Frogadier" } ] }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "random" } } }""", trigger: "onEvolve")), null),
        new("P18", "Deoxys / Psycho Boost", "During your next turn, this Pokemon's Psycho Boost does -50 damage.",
            Mon(types: "\"psychic\"", attacks: Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": -50, "duration": "yourNextTurn", "attackId": "psycho-boost" }""", "100", "Psycho Boost")), null),
        new("P19", "Zoroark / Foul Play", "Choose 1 of your opponent's Active Pokemon's attacks and use it as this attack.",
            Mon(types: "\"darkness\"", attacks: Atk("""{ "type": "CopyAttack" }""", "0")), null),
        new("P20", "Ceruledge / Rally Back", "If any of your Pokemon were Knocked Out by damage from an attack during your opponent's last turn, +70 damage.",
            Mon(attacks: Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 70, "duration": "instant", "condition": [ { "subject": "player", "check": "knockedOutLastTurn" } ] }""", "70")), null),
        new("P21", "Blastoise / Aqua Charge", "Once during your turn, take a [W] Energy from your Energy Zone and attach it to this Pokemon.",
            Mon(abilities: Abi("""{ "type": "AttachEnergy", "target": "self", "energyType": "water", "amount": 1, "source": "energyZone" }""")), null),
        new("P22", "Pawmot / Electrocreation", "Take a [L] Energy from your Energy Zone and attach it to the [L] Pokemon in the Active Spot.",
            Mon(abilities: Abi("""{ "type": "AttachEnergy", "target": "activeSelf", "energyType": "lightning", "amount": 1, "source": "energyZone", "condition": [ { "subject": "activeSelf", "check": "type", "value": "lightning" } ] }""")), null),
        new("P23", "Charizard / Flame Aura", "Whenever you attach a [R] Energy from your Energy Zone to this Pokemon, do 30 damage to your opponent's Active Pokemon.",
            Mon(abilities: Abi("""{ "type": "Reaction", "on": "energyAttachedFromZone", "then": [ { "type": "Damage", "target": "activeOpponent", "amount": 30 } ], "condition": [ { "check": "eventEnergyType", "value": "fire" } ] }""", "passive")), null),
        new("P24", "Lycanroc ex / Reflexive Retaliation", "If in the Active Spot and damaged by an attack, do 30 damage to the Attacking Pokemon.",
            Mon(abilities: Abi("""{ "type": "Reaction", "on": "damaged", "then": [ { "type": "Damage", "target": { "ref": "attacker", "of": "target" }, "amount": 30 } ], "condition": [ { "subject": "self", "check": "zone", "value": "active" } ] }""", "passive")), null),
        new("P25", "Espeon / Brainwave", "20 more damage for each [P] Energy attached to this Pokemon.",
            Mon(types: "\"psychic\"", attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": { "subject": "self", "count": "energyAttached", "filter": { "type": "psychic" } } }""", "10")), null),
        new("P26", "Rika", "Produce 2 [F] Energy from your Energy Zone and attach it to 1 of your Whiscash or Paldean Clodsire.",
            Trainer("supporter", """{ "type": "AttachEnergy", "energyType": "fighting", "amount": 2, "source": "energyZone", "target": { "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "self", "filters": [ { "check": "name", "value": ["Whiscash", "Paldean Clodsire"] } ] }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } }"""), null),
        new("P27", "Palkia / Spacial Rend", "If your opponent has a Stadium in play, discard it.",
            Mon(attacks: Atk("""{ "type": "Discard", "target": { "query": { "entity": "card", "zone": { "location": "stadium" } }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } }""", "70")), null),
        new("P28", "Abandoned Station", "Once during each player's turn, that player may flip a coin. If heads, draw a card.",
            """{ "id": "X-1", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "stadium", "effects": [], "ability": { "id": "s", "name": { "en": "s" }, "effects": [ { "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "Draw", "target": "self", "amount": 1 } ] } ] }, "text": {} } }""", null),

        // ---- workaround probes: can an existing shape stand in for a gap? ----
        new("P05b", "Lunala / Wings of the Moone (pool: all)", "Move all Energy from this Pokemon to your Benched Pokemon in any way you like.",
            Mon(attacks: Atk("""{ "type": "MoveEnergy", "source": "activeSelf", "destination": "benchSelf", "energyType": "all", "amount": "all", "distribution": "playerChoice", "pool": "all" }""", "110")), null),
        // Still refused on purpose: an empty `filter` is not how "take any 1" is written; `take` is (see P13).
        new("P13b", "Serena's Choice (empty filter)", "Look at the top 3 cards of your deck and put 1 of them into your hand.",
            Trainer("supporter", """{ "type": "LookAtDeck", "target": "self", "count": 3, "filter": {}, "destination": "hand" }"""), "filter"),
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
            yield return ($"C1 probe {probe.Id}: {probe.Card} {(probe.RefusedWith == null ? "loads" : "is refused (gap open)")}", () =>
            {
                var error = TryLoad(probe.CardJson);
                Console.WriteLine($"#   {probe.Id} {probe.Card}: {(error == null ? "loads" : "refused: " + (error.Length > 600 ? error[..600] : error))}");
                if (probe.RefusedWith == null) Check.True(error == null, $"'{probe.Text}' should load but the loader says: {error}");
                else Check.True(error != null && error.Contains(probe.RefusedWith, StringComparison.OrdinalIgnoreCase),
                    $"'{probe.Text}' was expected to be refused ({probe.RefusedWith}) but the loader says: {error ?? "nothing - it loads now: close the gap and flip this expectation"}");
            });
    }
}
