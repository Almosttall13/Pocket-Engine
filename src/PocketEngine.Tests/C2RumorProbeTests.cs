using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// Set Coverage - Round 3, Phase 6: RUMOR probes for set C2. The only source is the owner's image "C2 - NEW CARD EFFECTS" (2026-11-08): 19 effect TEMPLATES "found in the files", whose [Values] are
/// still unknown. Nothing here is a card: every number, type and name below is a PLACEHOLDER (damage 20, number 2, [R], "Pikachu"), and the wording of each template is read as literally as it
/// can be. Nothing under `data/cards` is written from this text; when the real C2 text is released, the survey and Phases 1 to 5 run again.
/// Same method as <see cref="A3aB3aProbeTests"/>: the most natural encoding, through the real loader. `RefusedWith` null: the loader should accept it; "*": refused. The expectation was written
/// BEFORE the first run. A probe says only that the encoding LOADS; it says nothing about whether the template plays right, or which of its readings the real card will use (see the readiness note,
/// docs/c2-rumor-readiness.md, for the readings that need an owner decision).
/// </summary>
public static class C2RumorProbeTests
{
    private sealed record Probe(string Id, string Section, string Template, string CardJson, string? RefusedWith);

    private static string Mon(string attacks = "", string abilities = "", string types = "\"colorless\"", string name = "RumorProbe") =>
        $$"""{ "id": "X-1", "name": "{{name}}", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": [{{types}}], "retreatCost": 1, "attacks": [ {{attacks}} ], "abilities": [ {{abilities}} ] } }""";

    private static string Atk(string effects, string damage = "20") =>
        $$"""{ "id": "hit", "name": { "en": "Hit" }, "cost": [], "damage": {{damage}}, "effects": [ {{effects}} ], "text": {} }""";

    private static string Abi(string effects, string usage = "onceEachTurn") =>
        $$"""{ "id": "a", "name": { "en": "A" }, "usage": "{{usage}}", "effects": [ {{effects}} ], "text": {} }""";

    private static string Trainer(string kind, string effects) =>
        $$"""{ "id": "X-1", "name": "RumorProbe", "cardType": "trainer", "trainer": { "kind": "{{kind}}", "effects": [ {{effects}} ], "text": {} } }""";

    private static string Chooser(string mode) => mode == "random" ? "" : ", \"chooser\": \"controller\"";

    private static string Pick(string entity, string zone, string owner, string filters = "", int n = 1, string mode = "choose") =>
        $$"""{ "query": { "entity": "{{entity}}", "zone": { "location": {{zone}} }, "owner": "{{owner}}"{{(filters == "" ? "" : $", \"filters\": [ {filters} ]")}} }, "selection": { "cardinality": { "mode": "exactly", "value": {{n}} }, "selectionMode": "{{mode}}"{{Chooser(mode)}} } }""";

    private static readonly Probe[] Probes =
    {
        // ================= Abilities =================
        new("R01", "Ability", "Once per turn: applies [damage] as ability damage to your opponent's Pokemon that already has damage on them. (reading: one chosen Pokemon; 'each' is the other reading)",
            Mon(abilities: Abi($$"""{ "type": "Damage", "amount": 20, "target": {{Pick("pokemon", "[\"active\", \"bench\"]", "opponent", """{ "check": "damage", "operator": ">", "value": 0 }""")}} }""")), null),
        new("R02", "Ability", "Once per turn: draw [number] cards.",
            Mon(abilities: Abi("""{ "type": "Draw", "amount": 2 }""")), null),
        new("R03", "Ability", "Static effect (always active): increase damage dealt to Basic Pokemon by [number]. (reading: by your attacks; who is hurt, and Active only or any, is open)",
            Mon(abilities: Abi("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "team", "amount": 20, "duration": "permanent", "condition": [ { "subject": "activeOpponent", "check": "stage", "value": "basic" } ] }""", "passive")), null),
        new("R04", "Ability", "Static Ability: while this effect is active, no player can attach Pokemon Tools.",
            Mon(abilities: Abi("""{ "type": "Denial", "deny": "tool", "target": "self", "binding": "global" }, { "type": "Denial", "deny": "tool", "target": "allOpponent", "binding": "global" }""", "passive")), null),

        // ================= Trainer effects =================
        new("R05", "Trainer", "Attach [number] [Energy type] Energy from your discard pile to your Active [card name]. (Limited to one specific Pokemon.)",
            Trainer("item", """{ "type": "AttachEnergy", "target": "activeSelf", "filter": { "name": "Pikachu" }, "energyType": "fire", "amount": 2, "source": "discardPile" }"""), null),
        new("R06", "Trainer", "Put [number] random [type] Pokemon from your deck into your hand.",
            Trainer("item", """{ "type": "SearchRandom", "filter": { "cardType": "pokemon", "type": "fire" }, "count": 2, "destination": "hand" }"""), null),
        new("R07", "Trainer", "Flip a coin. If heads, your [list of Pokemon] do +[damage] to the opponent's Active Pokemon this turn.",
            Trainer("item", """{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "DamageModifier", "direction": "outgoing", "binding": "team", "target": "activeOpponent", "amount": 20, "duration": "thisTurn", "condition": [ { "subject": "self", "check": "name", "value": ["Pikachu", "Raichu"] } ] } ] }"""), null),
        new("R08", "Trainer", "Attacks do [number] less damage to your Basic Pokemon during the opponent's next turn.",
            Trainer("item", """{ "type": "DamageModifier", "direction": "incoming", "binding": "team", "target": "allSelf", "amount": -20, "duration": "opponentNextTurn", "appliesWhen": [ { "subject": "self", "check": "stage", "value": "basic" } ] }"""), null),
        new("R09", "Trainer", "Reduce the cost of attacks for [Pokemon 1] and [Pokemon 2] by [number] [Energy type].",
            Trainer("item", """{ "type": "CostModifier", "costType": "attack", "binding": "team", "target": "allSelf", "amount": -1, "energyType": "fire", "duration": "thisTurn", "appliesWhen": [ { "subject": "self", "check": "name", "value": ["Pikachu", "Raichu"] } ] }"""), null),

        // ================= Tool effects =================
        new("R10", "Tool", "Attach to 1 of your Pokemon; discard it at the end of your opponent's turn. (the self-discarding half; reading: `self` here is the HOLDER, not the Tool - it loads, and would discard the wrong card)",
            Trainer("tool", """{ "type": "Reaction", "on": "endOfTurn", "condition": [ { "subject": "event", "check": "eventTurn", "value": "opponent" } ], "then": [ { "type": "Discard", "target": { "type": "self" } } ] }"""), null),
        new("R10b", "Tool", "... the same, naming THIS Tool: a Tool-entity query narrowed to the source card.",
            Trainer("tool", """{ "type": "Reaction", "on": "endOfTurn", "condition": [ { "subject": "event", "check": "eventTurn", "value": "opponent" } ], "then": [ { "type": "Discard", "target": { "query": { "entity": "tool", "zone": { "location": "attached" }, "owner": "self", "filters": [ { "check": "isSource" } ] }, "selection": { "cardinality": { "mode": "all" } } } } ] }"""), null), // predicted refused; it loads (a miss in the prediction)
        new("R11", "Tool", "If the holder takes at least [number] damage from an opponent's attack, it deals [damage] back to the attacker. (the threshold half)",
            Trainer("tool", """{ "type": "Reaction", "on": "damaged", "condition": [ { "subject": "event", "check": "eventDamage", "operator": ">=", "value": 40 } ], "then": [ { "type": "Damage", "amount": 20, "target": { "ref": "attacker", "of": "target" } } ] }"""), "*"),

        // ================= Attack effects =================
        new("R12", "Attack", "Damage multiplied by the number of [Energy type] Energy attached.",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": { "subject": "activeSelf", "count": "energyAttached", "filter": { "type": "fire" } } }""", "0")), null),
        new("R13", "Attack", "Reveals your opponent's hand. Damage is [damage] times the number of Trainer cards in it.",
            Mon(attacks: Atk("""{ "type": "RevealHand", "target": "allOpponent" }, { "type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": { "subject": "opponent", "count": "handSize", "filter": { "cardType": "trainer" } } }""", "0")), null), // was "*" (refused) until the C2 teaser Rotom needed the same filtered card count on discardSize; built once for both
        new("R14", "Attack", "Deals an additional [damage] to [number] selected opponent's Pokemon.",
            Mon(attacks: Atk($$"""{ "type": "Damage", "amount": 20, "target": {{Pick("pokemon", "[\"active\", \"bench\"]", "opponent", "", 2)}} }""", "30")), null),
        new("R15", "Attack", "If this Pokemon moved from your Bench to the Active Spot this turn, apply [condition] to your opponent's Active Pokemon.",
            Mon(attacks: Atk("""{ "type": "ApplyStatus", "target": "activeOpponent", "status": "poisoned", "condition": [ { "subject": "self", "check": "movedToActiveThisTurn" } ] }""", "30")), null),
        new("R16", "Attack", "Your opponent does not get a point when knocking out your Pokemon during their next turn.",
            Mon(attacks: Atk("""{ "type": "Reaction", "on": "knockedOut", "binding": "team", "duration": "opponentNextTurn", "then": [ { "type": "KnockoutPoints", "amount": "all" } ] }""", "30")), null),
        new("R17", "Attack", "Discard 1 Energy from the attacker; the opponent's Active Pokemon is Knocked Out at the end of your opponent's turn. (Like Armaldo, but fixed to the Active Pokemon.)",
            Mon(attacks: Atk("""{ "type": "EnergyDiscard", "target": "self", "energyType": "any", "amount": 1 }, { "type": "Reaction", "on": "endOfTurn", "binding": "instance", "duration": "opponentNextTurn", "then": [ { "type": "KnockOut", "target": "activeOpponent" } ] }""", "0")), null), // predicted refused; it loads (a miss in the prediction)
        new("R18", "Attack", "Both players draw [number] cards.",
            Mon(attacks: Atk("""{ "type": "Draw", "amount": 2 }, { "type": "Draw", "amount": 2, "target": "allOpponent" }""", "0")), null),
        new("R19", "Attack", "Flip a coin. If heads, put [number] random cards from your discard pile into your deck.",
            Mon(attacks: Atk($$"""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "ShuffleIntoDeck", "target": {{Pick("card", "\"discard\"", "self", "", 2, "random")}} } ] }""", "0")), null),

        // ================= Stadium =================
        new("R20", "Stadium", "Benched Pokemon can't be damaged by the other player's attacks or Abilities. (reading: both sides' Bench; the 'or Abilities' half is a separate question)",
            Trainer("stadium", """{ "type": "DamageModifier", "direction": "incoming", "binding": "global", "amount": -9999, "duration": "permanent", "condition": [ { "subject": "self", "check": "zone", "value": "bench" } ] }"""), null),
    };

    private static string? TryLoad(string cardJson)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "rumor", "setVersion": 1, "cards": [ {{cardJson}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return null; }
        catch (Exception ex) { return ex.Message.Replace("\n", " "); }
        finally { File.Delete(path); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        // The image lists 19 templates; R10/R11 are the two halves of the one Tool template (R10b is a second encoding of the first half), so 21 probes cover 19 templates.
        foreach (var probe in Probes)
            yield return ($"C2 rumor probe {probe.Id} ({probe.Section}) {(probe.RefusedWith == null ? "loads" : "is refused (gap)")}", () =>
            {
                var error = TryLoad(probe.CardJson);
                Console.WriteLine($"#   {probe.Id} {probe.Section}: {(error == null ? "loads" : "refused: " + (error.Length > 500 ? error[..500] : error))}");
                if (probe.RefusedWith == null) Check.True(error == null, $"RUMOR '{probe.Template}' should load but the loader says: {error}");
                else if (probe.RefusedWith == "*") Check.True(error != null, $"RUMOR '{probe.Template}' was expected to be refused but it loads now: flip this expectation");
                else Check.True(error != null && error.Contains(probe.RefusedWith, StringComparison.OrdinalIgnoreCase),
                    $"RUMOR '{probe.Template}' was expected to be refused ({probe.RefusedWith}) but the loader says: {error ?? "nothing - it loads now"}");
            });
    }
}
