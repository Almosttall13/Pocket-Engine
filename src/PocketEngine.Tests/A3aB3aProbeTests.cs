using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// Set Coverage - Round 3, Phase 1: probe ledger for the A3a (folder `a3a_interdimensional_crisis`) and B3a texts that have NO encoded twin in the repo
/// (docs/set-coverage-plan.md, section 11 and the audit appendix). Same method as <see cref="C1ProbeTests"/>: the most natural encoding of the REAL card text, loaded through the real loader.
/// `RefusedWith` null: the loader should accept it. A string: the part of the refusal that names the gap. "*": refused, any message. The expectation was written BEFORE the first run;
/// a mismatch is either a gap I did not foresee or a vocabulary slip in the encoding, and the audit says which. A probe says nothing about whether the card PLAYS right.
/// </summary>
public static class A3aB3aProbeTests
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

    private static readonly Probe[] Probes =
    {
        // ================= A3a =================
        new("A00", "Buzzwole ex / Big Beat", "During your next turn, this Pokemon can't use Big Beat. (ONE named attack, not all attacks)",
            Mon(attacks: Atk("""{ "type": "Denial", "deny": "attack", "target": "self", "duration": "yourNextTurn", "attackId": "hit" }""", "120")), null),
        new("A01", "Luxray / Intimidating Fang", "While in the Active Spot, attacks used by your opponent's Active Pokemon do -20 damage.",
            Mon(abilities: Abi("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "opponent", "target": "self", "amount": -20, "duration": "permanent", "condition": [ { "subject": "self", "check": "zone", "value": "active" } ] }""", "passive")), null),
        new("A02", "Zeraora / Thunderclap Flash", "At the end of your first turn, attach a [L] Energy from the Zone to this Pokemon.",
            Mon(abilities: Abi("""{ "type": "Reaction", "on": "endOfTurn", "condition": [ { "subject": "player", "check": "turnsTaken", "operator": "==", "value": 1 } ], "then": [ { "type": "AttachEnergy", "target": "self", "energyType": "lightning", "source": "energyZone" } ] }""", "passive")), null),
        new("A03", "Shiinotic / Illuminate", "Once during your turn, put a random Pokemon from your deck into your hand.",
            Mon(abilities: Abi("""{ "type": "SearchRandom", "filter": { "cardType": "pokemon" }, "count": 1, "destination": "hand" }""")), null),
        new("A04", "Claydol / Heal Block", "Pokemon (both yours and your opponent's) can't be healed. (G4: healing denial, built)",
            Mon(abilities: Abi("""{ "type": "Denial", "deny": "healing", "binding": "global" }""", "passive")), null),
        new("A05", "Lycanroc ex / Lycanfang", "Discard a [F] Energy from this Pokemon.",
            Mon(attacks: Atk("""{ "type": "EnergyDiscard", "target": "self", "energyType": "fighting", "amount": 1 }""", "130")), null),
        new("A06", "Passimian / Let's Throw", "If Passimian is on your Bench, this attack does 40 more damage.",
            Mon(attacks: Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 40, "duration": "instant", "condition": [ { "subject": "self", "check": "zone", "value": "bench" } ] }""", "40")), null),
        new("A07", "Alolan Meowth / Meddle", "Discard a random Pokemon Tool card from your opponent's hand.",
            Mon(attacks: Atk($$"""{ "type": "Discard", "target": {{Pick("card", "\"hand\"", "opponent", """{ "check": "cardType", "value": "tool" }""", 1, "random")}} }""", "0")), null),
        new("A08", "Krookodile / Poaching Fangs", "Flip 3 coins. For each heads, a random card from your opponent's hand is revealed and shuffled into their deck.",
            Mon(attacks: Atk($$"""{ "type": "FlipCoins", "coins": 3, "perHeads": [ { "type": "ShuffleIntoDeck", "target": {{Pick("card", "\"hand\"", "opponent", "", 1, "random")}} } ] }""", "90")), null),
        new("A09", "Nihilego / More Poison", "Your opponent's Active Pokemon takes +10 damage from being Poisoned (poison does 20 instead of 10). (G5: StatusDamageModifier, built)",
            Mon(abilities: Abi("""{ "type": "StatusDamageModifier", "binding": "opponent", "status": "poisoned", "amount": 10 }""", "passive")), null),
        new("A10", "Guzzlord ex / Grindcore", "Flip a coin until you get tails. For each heads, discard a random Energy from your opponent's Active Pokemon.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": "untilTails", "perHeads": [ { "type": "EnergyDiscard", "target": "activeOpponent", "energyType": "random", "amount": 1 } ] }""", "30")), null),
        new("A11", "Stoutland / Guard Dog Visage", "While in the Active Spot, attacks used by your opponent's Active Pokemon cost 1 [C] more.",
            Mon(abilities: Abi("""{ "type": "CostModifier", "costType": "attack", "binding": "opponent", "target": "self", "amount": 1, "duration": "permanent", "condition": [ { "subject": "self", "check": "zone", "value": "active" } ] }""", "passive")), null),
        new("A12", "Bewear / Superpowered Hug", "Flip 2 coins. If both are heads, your opponent's Active Pokemon is Knocked Out. (Also Raging Bolt B3a-055.) (G3: KnockOut, built)",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 2, "mode": "all", "onHeads": [ { "type": "KnockOut", "target": "activeOpponent" } ] }""", "0")), null),
        new("A13", "Silvally / Brave Buddies", "If you played a Supporter card from your hand during this turn, this attack does 50 more damage. (G6: supporterPlayedThisTurn, built)",
            Mon(attacks: Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 50, "duration": "instant", "condition": [ { "subject": "player", "check": "supporterPlayedThisTurn" } ] }""", "50")), null),
        new("A14", "Celesteela / Ultra Thrusters", "Once during your turn, switch your Active Ultra Beast with 1 of your Benched Ultra Beasts. (G1: card tags, built)",
            Mon(abilities: Abi($$"""{ "type": "Switch", "target": "activeSelf", "chooser": "controller", "destination": {{Pick("pokemon", "\"bench\"", "self", """{ "check": "tag", "value": "ultra_beasts" }""")}}, "condition": [ { "subject": "activeSelf", "check": "tag", "value": "ultra_beasts" } ] }""")), null),
        new("A15", "Beast Wall", "Only if your opponent has no points. During your opponent's next turn, all your Ultra Beasts take -20 damage from attacks. (G1: card tags, built)",
            Trainer("item", """{ "type": "DamageModifier", "direction": "incoming", "binding": "team", "target": "self", "amount": -20, "duration": "opponentNextTurn", "appliesWhen": [ { "subject": "self", "check": "tag", "value": "ultra_beasts" } ], "condition": [ { "subject": "player", "check": "points", "operator": "==", "value": 0 } ] }"""), null),
        new("A16", "Repel", "Switch out your opponent's Active Basic Pokemon to the Bench. (Your opponent chooses the new Active.)",
            Trainer("item", """{ "type": "Switch", "target": "activeOpponent", "chooser": "opponent", "condition": [ { "subject": "activeOpponent", "check": "stage", "value": "basic" } ] }"""), null),
        new("A17", "Electrical Cord", "If the [L] Pokemon this is attached to is Knocked Out in the Active Spot by an attack, move 2 [L] Energy from it and attach 1 each to 2 of your Benched Pokemon.",
            Trainer("tool", $$"""{ "type": "Reaction", "on": "knockedOut", "condition": [ { "subject": "self", "check": "type", "value": "lightning" } ], "then": [ { "type": "MoveEnergy", "source": "self", "destination": {{Pick("pokemon", "\"bench\"", "self", "", 2)}}, "energyType": "lightning", "amount": 1, "distribution": "each" } ] }"""), "*"),
        new("A18", "Beastite", "Attacks used by the Ultra Beast this is attached to do +10 damage for each point you have gotten. (G1: card tags, built)",
            Trainer("tool", """{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": { "op": "product", "args": [ 10, { "subject": "player", "count": "points" } ] }, "duration": "permanent", "condition": [ { "subject": "self", "check": "tag", "value": "ultra_beasts" } ] }"""), null),
        new("A19", "Gladion", "Put 1 random Type: Null or Silvally from your deck into your hand.",
            Trainer("supporter", """{ "type": "SearchRandom", "filter": { "name": ["Type: Null", "Silvally"] }, "count": 1, "destination": "hand" }"""), null),
        new("A20", "Looker", "Your opponent reveals all of the Supporter cards in their deck. (G7: RevealDeck, built)",
            Trainer("supporter", """{ "type": "RevealDeck", "target": "allOpponent", "filter": { "cardType": "supporter" }, "public": true }"""), null),
        new("A21", "Lusamine", "Only if your opponent has at least 1 point. Choose 1 of your Ultra Beasts; attach 2 random Energy from your discard pile to it. (G1: card tags, G8: random Energy from the discard pile, built)",
            Trainer("supporter", $$"""{ "type": "AttachEnergy", "target": {{Pick("pokemon", "[\"active\", \"bench\"]", "self", """{ "check": "tag", "value": "ultra_beasts" }""")}}, "energyType": "random", "amount": 2, "source": "discardPile", "condition": [ { "subject": "player", "check": "points", "operator": ">=", "value": 1 } ] }"""), null),
        new("A21b", "Lusamine, without the tag", "Same, for any of your Pokemon: attach 2 random Energy from your discard pile to 1 chosen Pokemon.",
            Trainer("supporter", $$"""{ "type": "AttachEnergy", "target": {{Pick("pokemon", "[\"active\", \"bench\"]", "self")}}, "energyType": "random", "amount": 2, "source": "discardPile" }"""), null),

        // ================= B3a =================
        new("B22", "Iron Moth / Thermal Gust", "Flip 3 coins. 1 heads: +20; 2 heads: +50; 3 heads: +120.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 3, "id": "f" }, { "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 20, "duration": "instant", "condition": [ { "check": "resultCount", "ref": "f", "operator": "==", "value": 1 } ] }, { "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 50, "duration": "instant", "condition": [ { "check": "resultCount", "ref": "f", "operator": "==", "value": 2 } ] }, { "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 120, "duration": "instant", "condition": [ { "check": "resultCount", "ref": "f", "operator": "==", "value": 3 } ] }""")), "no longer exist"),
        new("B22b", "Iron Moth, written with flat Damage", "Same tiers, but as separate direct Damage effects (skips Weakness and damage modifiers, so NOT the printed text).",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 3, "id": "f" }, { "type": "Damage", "target": "activeOpponent", "amount": 20, "condition": [ { "check": "resultCount", "ref": "f", "operator": "==", "value": 1 } ] }, { "type": "Damage", "target": "activeOpponent", "amount": 50, "condition": [ { "check": "resultCount", "ref": "f", "operator": "==", "value": 2 } ] }, { "type": "Damage", "target": "activeOpponent", "amount": 120, "condition": [ { "check": "resultCount", "ref": "f", "operator": "==", "value": 3 } ] }""")), null),
        new("B23", "Iron Bundle ex / Cold Start", "If this is the first time this Pokemon has used an attack after coming into play: +20 damage and the Defending Pokemon is Paralyzed.",
            Mon(attacks: Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 20, "duration": "instant", "condition": [ { "subject": "self", "check": "firstAttackSincePlayed" } ] }, { "type": "ApplyStatus", "target": "activeOpponent", "status": "paralyzed", "condition": [ { "subject": "self", "check": "firstAttackSincePlayed" } ] }""", "60")), null),
        new("B24", "Pawmo / Spark", "This attack also does 10 damage to 1 of your opponent's Benched Pokemon. (same shape as the encoded Pheromosa)",
            Mon(attacks: Atk($$"""{ "type": "Damage", "target": {{OppBench1}}, "amount": 10 }""", "20")), null),
        new("B25", "Miraidon ex / Legendary Drive", "When you put this from your hand onto your Bench, you may switch it with your Active; if you do, move all your Energy in play to this Pokemon. (also Koraidon ex)",
            Mon(abilities: Abi($$"""{ "type": "Switch", "id": "sw", "target": "activeSelf", "chooser": "controller", "destination": "self" }, { "type": "MoveEnergy", "source": "allSelf", "destination": "self", "energyType": "all", "amount": "all", "condition": [ { "check": "ran", "ref": "sw" } ] }""", "", "onBench")), null),
        new("B26", "Miraidon ex / Hadron Ray", "+20 damage for each [L] Energy attached to this Pokemon.",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": { "subject": "activeSelf", "count": "energyAttached", "filter": { "type": "lightning" } } }""", "20")), null),
        new("B27", "Espathra / Lumina Crash", "During your next turn, the Defending Pokemon takes +50 damage from attacks.",
            Mon(attacks: Atk("""{ "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "activeOpponent", "amount": 50, "duration": "yourNextTurn" }""", "50")), null),
        new("B28", "Scream Tail / Shooing Shout", "Flip 2 coins. If both are heads, discard your opponent's Active Pokemon.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 2, "mode": "all", "onHeads": [ { "type": "Discard", "target": { "query": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "random" } } } ] }""", "0")), null),
        new("B29", "Flutter Mane ex / Spellbinding Start", "First attack after coming into play: during your opponent's next turn they can't use any Trainer cards from their hand (Item, Supporter, Tool, Stadium). (G4: tool and stadium denial, built)",
            Mon(attacks: Atk("""{ "type": "Denial", "deny": "item", "target": "allOpponent", "duration": "opponentNextTurn", "condition": [ { "subject": "self", "check": "firstAttackSincePlayed" } ] }, { "type": "Denial", "deny": "supporter", "target": "allOpponent", "duration": "opponentNextTurn", "condition": [ { "subject": "self", "check": "firstAttackSincePlayed" } ] }, { "type": "Denial", "deny": "tool", "target": "allOpponent", "duration": "opponentNextTurn", "condition": [ { "subject": "self", "check": "firstAttackSincePlayed" } ] }, { "type": "Denial", "deny": "stadium", "target": "allOpponent", "duration": "opponentNextTurn", "condition": [ { "subject": "self", "check": "firstAttackSincePlayed" } ] }""", "70")), null),
        new("B30", "Iron Valiant / Future System", "Attacks used by your Future Pokemon cost 1 less [C] Energy. (G1: card tags, built)",
            Mon(abilities: Abi("""{ "type": "CostModifier", "costType": "attack", "binding": "team", "target": "self", "amount": -1, "duration": "permanent", "appliesWhen": [ { "subject": "self", "check": "tag", "value": "future" } ] }""", "passive")), null),
        new("B31", "Garganacl / Blessed Salt", "During Pokemon Checkup, heal 10 damage from each of your Pokemon.",
            Mon(abilities: Abi($$"""{ "type": "Reaction", "on": "pokemonCheckup", "then": [ { "type": "Heal", "target": {{OwnAll}}, "amount": 10 } ] }""", "passive")), null),
        new("B32", "Sandy Shocks / Pull In and Pound", "Switch in 1 of your opponent's Benched Pokemon to the Active Spot. If you do, 50 damage to the new Active Pokemon.",
            Mon(attacks: Atk($$"""{ "type": "Switch", "id": "sw", "target": "activeOpponent", "chooser": "controller", "destination": {{OppBench1}} }, { "type": "Damage", "target": "activeOpponent", "amount": 50, "condition": [ { "check": "ran", "ref": "sw" } ] }""", "0")), null),
        new("B34", "Koraidon ex / World Wrecker", "Discard the top card of your deck.",
            Mon(attacks: Atk($$"""{ "type": "Discard", "target": {{Pick("card", "\"deck\"", "self", "", 1, "top")}} }""", "110")), null),
        new("B35", "Weavile / Raid", "If this Pokemon evolved from Sneasel during this turn, this attack does 20 more damage. (also Dudunsparce)",
            Mon(stage: "stage1", attacks: Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 20, "duration": "instant", "condition": [ { "subject": "self", "check": "evolvedThisTurn" } ] }""", "40")), null),
        new("B36", "Sableye / Jeweled Gift", "Take a random Energy from among [G] [R] [W] [L] [P] [F] [D] [M] from your Energy Zone and attach it to 1 of your Benched Pokemon. (LOADS BUT DOES NOTHING: AttachEnergy from the Energy Zone needs a named type; only the Energy Discard Pile form takes `random`. Needs G13, see plan section 28.)",
            Mon(attacks: Atk($$"""{ "type": "AttachEnergy", "target": {{OwnBench1}}, "energyType": "random", "amount": 1, "source": "energyZone" }""", "0")), null),
        new("B37", "Kingambit / Overlord's Blade", "+40 damage for each time your Pokemon have been Knocked Out during this game.",
            Mon(stage: "stage2", attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 40, "per": { "subject": "player", "count": "knockedOutCount" } }""", "60")), null),
        new("B38", "Glimmora / Shattering Crystal", "When this Pokemon is Knocked Out, flip a coin. If heads, your opponent can't get any points for it.",
            Mon(stage: "stage1", abilities: Abi("""{ "type": "Reaction", "on": "knockedOut", "then": [ { "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "KnockoutPoints", "amount": "all" } ] } ] }""", "passive")), null),
        new("B39", "Roaring Moon / Ancient Roar", "When you put this from your hand onto your Bench, you may switch out your opponent's Active Pokemon to the Bench. (Your opponent chooses.)",
            Mon(abilities: Abi("""{ "type": "Switch", "target": "activeOpponent", "chooser": "opponent" }""", "", "onBench")), null),
        new("B40", "Altaria / Fly", "Flip a coin. If tails, this attack does nothing. If heads, during your opponent's next turn prevent all damage from, and effects of, attacks done to this Pokemon.",
            Mon(stage: "stage1", attacks: Atk("""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "DamagePrevention", "direction": "incoming", "target": "self", "duration": "opponentNextTurn" }, { "type": "EffectPrevention", "direction": "incoming", "target": "self", "duration": "opponentNextTurn" } ], "onTails": [ { "type": "DamagePrevention", "direction": "outgoing", "target": "self", "duration": "instant" } ] }""", "50")), null),
        new("B41", "Walking Wake / Sweeping Billow", "Discard an Energy from this Pokemon; also 20 damage to each of your opponent's Benched Pokemon.",
            Mon(attacks: Atk($$"""{ "type": "EnergyDiscard", "target": "self", "energyType": "any", "amount": 1 }, { "type": "Damage", "target": {{OppBenchAll}}, "amount": 20 }""", "60")), null),
        new("B42", "Gouging Fire / Scorching Interruption", "Discard 2 Energy from this Pokemon. During your opponent's next turn, this Pokemon takes -30 damage from attacks.",
            Mon(attacks: Atk("""{ "type": "EnergyDiscard", "target": "self", "energyType": "any", "amount": 2 }, { "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -30, "duration": "opponentNextTurn" }""", "100")), null),
        new("B43", "Raging Bolt / Baneful Boom", "Discard all Energy from this Pokemon. Knock Out your opponent's Active Pokemon.",
            Mon(attacks: Atk("""{ "type": "EnergyDiscard", "target": "self", "energyType": "all", "amount": "all" }, { "type": "KnockOut", "target": "activeOpponent" }""", "0")), null),
        new("B44", "Dudunsparce / Sudden Drilling", "If this Pokemon evolved from Dunsparce during this turn, discard 2 random Energy from your opponent's Active Pokemon.",
            Mon(stage: "stage1", attacks: Atk("""{ "type": "EnergyDiscard", "target": "activeOpponent", "energyType": "random", "amount": 2, "condition": [ { "subject": "self", "check": "evolvedThisTurn" } ] }""", "60")), null),
        new("B45", "Hawlucha / Acrobatics", "Flip 2 coins. This attack does 20 more damage for each heads.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 2, "id": "f" }, { "type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": { "ref": "f", "of": "count" } }""", "10")), null),
        new("B46", "Terapagos ex / Prism Impact", "+20 damage for each TYPE of Energy attached to this Pokemon. (G11: energyTypesAttached, built)",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": { "subject": "activeSelf", "count": "energyTypesAttached" } }""", "80")), null),
        new("B47", "Ancient Booster Energy Capsule", "The Ancient Pokemon this card is attached to gets +40 HP. (G1: card tags, built)",
            Trainer("tool", """{ "type": "HpModifier", "amount": 40, "binding": "instance", "condition": [ { "subject": "self", "check": "tag", "value": "ancient" } ] }"""), null),
        new("B48", "Future Booster Energy Capsule", "Attacks used by the Future Pokemon this is attached to do +20 damage to your opponent's Active Pokemon. (G1: card tags, built)",
            Trainer("tool", """{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 20, "duration": "permanent", "condition": [ { "subject": "self", "check": "tag", "value": "future" } ] }"""), null),
        new("B49", "Juliana", "Put a random Stage 2 Pokemon from your deck into your hand.",
            Trainer("supporter", """{ "type": "SearchRandom", "filter": { "cardType": "pokemon", "stage": "stage2" }, "count": 1, "destination": "hand" }"""), null),
        new("B50", "Professor Sada", "Attach 3 different types of Energy from your discard pile to your Ancient Pokemon in any way you like. (U13: tag + distinct types)",
            Trainer("supporter", $$"""{ "type": "AttachEnergy", "target": {{Pick("pokemon", "[\"active\", \"bench\"]", "self", """{ "check": "tag", "value": "ancient" }""", 3)}}, "energyType": "any", "amount": 3, "distinctTypes": true, "source": "discardPile" }"""), "*"),
        new("B51", "Professor Turo", "Shuffle 1 of your Future Pokemon in play into your deck. (G1: card tags; G12: ReturnPokemon to the deck)",
            Trainer("supporter", $$"""{ "type": "ReturnPokemon", "destination": "deck", "target": {{Pick("pokemon", "[\"active\", \"bench\"]", "self", """{ "check": "tag", "value": "future" }""")}} }"""), null),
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
            yield return ($"A3a/B3a probe {probe.Id}: {probe.Card} {(probe.RefusedWith == null ? "loads" : "is refused (gap open)")}", () =>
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
