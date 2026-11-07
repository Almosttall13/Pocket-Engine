using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// The card-pool survey's gap ledger (docs/card-pool-survey.md). Each probe is the most natural encoding of a REAL card text that an earlier survey called a gap, loaded through
/// the real loader. A probe that loads is a closed gap (the loader only accepts shapes the engine plays); one that is refused is an open gap, and the refusal says why.
/// The expectation is written down here, so closing a gap flips a test: the author then moves the line in the survey from "open" to "closed" and changes the expectation.
/// A probe says whether the text can be WRITTEN; whether the card then plays right is for the card's own tests.
/// </summary>
public static class SurveyProbeTests
{
    private sealed record Probe(string Card, string Text, string Kind, string Effects, string? RefusedWith);

    private static CardDatabase? Try(string kind, string effects, out string? error)
    {
        string body = kind switch
        {
            "attack" => $$"""{ "id": "X-1", "name": "Probe", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1, "attacks": [ { "id": "hit", "name": { "en": "Hit" }, "cost": [], "damage": 10, "effects": [ {{effects}} ], "text": {} } ], "abilities": [] } }""",
            "ability" => $$"""{ "id": "X-1", "name": "Probe", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1, "attacks": [], "abilities": [ { "id": "a", "name": { "en": "A" }, "usage": "onceEachTurn", "effects": [ {{effects}} ], "text": {} } ] } }""",
            "passive" => $$"""{ "id": "X-1", "name": "Probe", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1, "attacks": [], "abilities": [ { "id": "a", "name": { "en": "A" }, "usage": "passive", "effects": [ {{effects}} ], "text": {} } ] } }""",
            "tool" => $$"""{ "id": "X-1", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "tool", "effects": [ {{effects}} ], "text": {} } }""",
            _ => throw new ArgumentException(kind),
        };
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "x", "setVersion": 1, "cards": [ {{body}} ] }""");
        try { var db = new CardDatabase().LoadSetFile(path); error = null; return db; }
        catch (Exception ex) { error = ex.Message.Replace("\n", " "); return null; }
        finally { File.Delete(path); }
    }

    /// <summary>Real texts from the dataset, with the encoding the engine's own documentation points to. `RefusedWith` null: the loader accepts it (closed); otherwise the part of the refusal that names the gap.</summary>
    private static readonly Probe[] Probes =
    {
        new("Phanpy / Flail", "This attack does damage to your opponent's Active Pokémon equal to the damage this Pokémon has on it.", "attack",
            """{ "type": "VariableDamage", "target": "activeOpponent", "amount": 1, "per": { "subject": "self", "count": "damage" } }""", null),
        new("Team Rocket's Slowking ex / Hand Kinesis", "This attack does 20 damage for each card in your hand.", "attack",
            """{ "type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": { "subject": "player", "count": "handSize" } }""", null),
        new("Chimecho / Extrasensory", "If you have the same number of cards in your hand as your opponent, this attack does 40 more damage.", "attack",
            """{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 40, "duration": "instant", "condition": [ { "subject": "player", "check": "handSize", "operator": "==", "value": { "subject": "opponent", "count": "handSize" } } ] }""", "numeric"),
        new("Aipom / Imitate", "Draw cards until you have the same number of cards in your hand as your opponent.", "ability",
            """{ "type": "Draw", "target": "self", "amount": { "op": "difference", "args": [ { "subject": "opponent", "count": "handSize" }, { "subject": "player", "count": "handSize" } ] } }""", null),
        new("Lucky Egg / Lucky Egg", "If the Pokémon this card is attached to is Knocked Out by damage from an attack from your opponent's Pokémon, draw cards until you have 5 cards in your hand.", "tool",
            """{ "type": "Reaction", "on": "knockedOut", "then": [ { "type": "Draw", "target": "self", "amount": { "op": "difference", "args": [ 5, { "subject": "player", "count": "handSize" } ] } } ] }""", null),
        new("Leaf Cape / Leaf Cape", "The [G] Pokémon this card is attached to gets +30 HP.", "tool",
            """{ "type": "HpModifier", "amount": 30, "condition": [ { "subject": "self", "check": "type", "value": "grass" } ] }""", null),
        new("Clear Veil / Clear Veil", "Prevent all effects of attacks used by your opponent's Pokémon done to the Pokémon this card is attached to.", "tool",
            """{ "type": "EffectPrevention", "direction": "incoming", "target": "self", "duration": "permanent" }""", null),
        new("Chinchou / Luring Glow", "Flip a coin. If heads, switch in 1 of your opponent's Benched Pokémon to the Active Spot.", "attack",
            """{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "Switch", "target": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller", "required": true } } } ] }""", "FlipCoins"),
        new("Dedenne ex / Dede-Circuit", "This attack does 40 damage for each Pokémon Tool attached to all of your Pokémon.", "attack",
            """{ "type": "VariableDamage", "target": "activeOpponent", "amount": 40, "per": { "subject": "self", "count": "toolsAttached" } }""", "toolsAttached"),
        new("Bidoof / Super Fang", "Halve your opponent's Active Pokémon's remaining HP, rounded down.", "attack",
            """{ "type": "Damage", "target": "activeOpponent", "amount": { "op": "half", "args": [ { "subject": "activeOpponent", "count": "remainingHp" } ] } }""", "amount"),
        new("Hoothoot / Insomnia", "This Pokémon can't be Asleep.", "passive",
            """{ "type": "Denial", "deny": "specialCondition", "target": "self", "duration": "permanent" }""", null),
    };

    public static IEnumerable<(string, Action)> All()
    {
        foreach (var probe in Probes)
            yield return ($"Survey probe: {probe.Card} {(probe.RefusedWith == null ? "loads (gap closed)" : "is refused (gap open)")}", () =>
            {
                Try(probe.Kind, probe.Effects, out var error);
                Console.WriteLine($"#   {probe.Card}: {(error == null ? "loads" : "refused: " + (error.Length > 700 ? error[..700] : error))}");
                if (probe.RefusedWith == null) Check.True(error == null, $"'{probe.Text}' was a closed gap but the loader now says: {error}");
                else Check.True(error != null && error.Contains(probe.RefusedWith, StringComparison.OrdinalIgnoreCase),
                    $"'{probe.Text}' was an open gap ({probe.RefusedWith}) but the loader says: {error ?? "nothing - it loads now: close the gap in the survey"}");
            });
    }
}
