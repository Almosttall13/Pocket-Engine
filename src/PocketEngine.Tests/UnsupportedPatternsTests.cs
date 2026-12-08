using System.Text.RegularExpressions;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// docs/unsupported-patterns.md, checked. Every pattern the register lists as "Refused at load" is written out as card JSON here and must fail the load with the message fragment shown
/// (so a refusal cannot quietly turn into acceptance, nor into a different, unhelpful error); every ID on the page must be accounted for here, as a refusal or as a row that is not
/// load-checked with the reason, and every ID here must be on the page.
/// </summary>
public static class UnsupportedPatternsTests
{
    private const string Bench1 = """{ "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }""";

    private sealed record Row(string Id, string Name, string Effects, string Fragment, string Kind = "item");

    private static readonly Row[] Refused =
    {
        new("U01", "a choice inside a FlipCoins branch", $$"""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "Heal", "amount": 0, "target": {{Bench1}} } ] }""", "inside a FlipCoins branch"),
        new("U02", "a choice inside a Reaction's then", $$"""{ "type": "Reaction", "on": "damaged", "duration": "opponentNextTurn", "then": [ { "type": "Heal", "amount": 0, "target": {{Bench1}} } ] }""", "inside a Reaction"),
        new("U03", "EnergyDiscard: chosen Pokemon, unnamed Energy", $$"""{ "type": "EnergyDiscard", "target": {{Bench1}}, "energyType": "any", "amount": 1 }""", "EnergyDiscard chooses a Pokemon"),
        new("U04", "AttachEnergy from the pile: chosen Pokemon, unnamed type", $$"""{ "type": "AttachEnergy", "target": {{Bench1}}, "energyType": "any", "amount": 1, "source": "discardPile" }""", "AttachEnergy from the Energy Discard Pile chooses a Pokemon"),
        new("U05", "MoveEnergy: chosen destination, unnamed Energy", $$"""{ "type": "MoveEnergy", "source": "activeSelf", "destination": {{Bench1}}, "energyType": "any", "amount": 1 }""", "MoveEnergy chooses the receiving Pokemon"),
        new("U07", "an id produced inside a branch, read after it", """{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "Damage", "id": "t", "amount": 10, "target": "activeOpponent" } ] }, { "type": "Damage", "amount": 5, "target": { "ref": "t", "of": "target" } }""", "not defined earlier in scope"),
        new("U08", "a reference to an id defined later", """{ "type": "Damage", "amount": 5, "target": { "ref": "later", "of": "target" } }, { "type": "Damage", "id": "later", "amount": 5, "target": "activeOpponent" }""", "not defined earlier in scope"),
        new("U09", "the same id twice", """{ "type": "Damage", "id": "a", "amount": 5, "target": "activeOpponent" }, { "type": "Heal", "id": "a", "amount": 5, "target": "activeSelf" }""", "duplicate id"),
        new("U10", "Damage with a referenced amount", """{ "type": "Draw", "id": "x", "amount": 1, "target": "self" }, { "type": "Damage", "amount": { "ref": "x", "of": "count" }, "target": "activeOpponent" }""", "Damage needs a numeric"),
        new("U12", "MoveEnergy distribution each", """{ "type": "MoveEnergy", "source": "activeSelf", "destination": "benchSelf", "energyType": "fire", "amount": 1, "distribution": "each" }""", "only `distribution`"),
        new("U13", "AttachEnergy distinctTypes", """{ "type": "AttachEnergy", "target": "benchSelf", "energyType": "fire", "amount": 2, "source": "discardPile", "distinctTypes": true }""", "distinctTypes"),
        new("U14", "AttachEnergy filter with a key that is not a Pokemon check (category)", """{ "type": "AttachEnergy", "target": "benchSelf", "energyType": "fire", "amount": 1, "source": "discardPile", "filter": { "category": "ancient" } }""", "unknown key 'category'"),
        new("U14", "MoveEnergy filter with a key that is not a Pokemon check (category)", """{ "type": "MoveEnergy", "source": "benchSelf", "destination": "activeSelf", "energyType": "fire", "amount": 1, "filter": { "category": "ancient" } }""", "unknown key 'category'"),
        new("U11", "a passive ability's effect reading an earlier id in its condition", """{ "type": "DamageModifier", "id": "x", "amount": 10, "direction": "outgoing", "binding": "instance" }, { "type": "DamageModifier", "amount": 10, "direction": "outgoing", "binding": "instance", "condition": [ { "check": "ran", "ref": "x" } ] }""", "cannot be used here", "passive"),
        new("U11", "a passive ability's appliesWhen reading an earlier id", """{ "type": "DamageModifier", "id": "x", "amount": 10, "direction": "outgoing", "binding": "instance" }, { "type": "DamageModifier", "amount": 10, "direction": "outgoing", "binding": "instance", "appliesWhen": [ { "check": "ran", "ref": "x" } ] }""", "cannot be used here", "passive"),
        new("U11", "a Stadium's standing effect reading an earlier id in its condition", """{ "type": "DamageModifier", "id": "x", "amount": 10, "direction": "outgoing", "binding": "global" }, { "type": "DamageModifier", "amount": 10, "direction": "outgoing", "binding": "global", "condition": [ { "check": "ran", "ref": "x" } ] }""", "cannot be used here", "stadium"),
        new("U11", "a Reaction's own condition reading an earlier id", """{ "type": "FlipCoins", "id": "f", "coins": 1 }, { "type": "Reaction", "on": "damaged", "duration": "permanent", "condition": [ { "check": "triggered", "ref": "f" } ], "then": [ { "type": "Damage", "amount": 10, "target": "activeOpponent" } ] }""", "cannot be used here"),
        new("U24", "Switch whose replacement query reads the other player's Bench", $$"""{ "type": "Switch", "target": "activeOpponent", "destination": {{Bench1}} }""", "whose Active is switched"),
        new("U25", "MoveDamage to a chosen destination", $$"""{ "type": "MoveDamage", "target": {{Bench1}}, "destination": {{Bench1}} }""", "is fixed ('self' or a ref), not chosen"),
        new("U26", "an effect's own condition reading its own id", """{ "type": "Heal", "id": "p", "amount": 10, "target": "activeSelf", "condition": [ { "check": "ran", "ref": "p" } ] }""", "not defined earlier in scope"),
        new("U28", "SearchRandom with an opponent-side target (Thieving Machine)", """{ "type": "SearchRandom", "source": "discard", "target": "allOpponent", "filter": { "cardType": "item", "notName": "Team Rocket's Thieving Machine" }, "count": 1, "destination": "hand" }""", "reads only your own deck or discard pile"),
        new("U27", "Choose not last", """{ "type": "Choose", "options": [ { "id": "a", "label": { "en": "A" }, "effects": [ { "type": "Draw", "amount": 1, "target": "self" } ] }, { "id": "b", "label": { "en": "B" }, "effects": [ { "type": "Draw", "amount": 2, "target": "self" } ] } ] }, { "type": "Draw", "amount": 1, "target": "self" }""", "LAST"),
        new("U27", "Choose in a Tool", """{ "type": "Choose", "options": [ { "id": "a", "label": { "en": "A" }, "effects": [ { "type": "Draw", "amount": 1, "target": "self" } ] }, { "id": "b", "label": { "en": "B" }, "effects": [ { "type": "Draw", "amount": 2, "target": "self" } ] } ] }""", "LAST top-level", Kind: "tool"),
        new("U15", "CopySupporter not last", """{ "type": "CopySupporter", "source": "opponentDeck" }, { "type": "Draw", "amount": 1, "target": "self" }""", "LAST effect"),
        new("U16", "a condition subject reference to an unknown id", """{ "type": "Heal", "amount": 10, "target": "activeSelf", "condition": [ { "subject": { "ref": "nope" }, "check": "damage", "operator": ">", "value": 0 } ] }""", "not defined earlier in scope"),
        new("U17", "a Reaction's then reading an id of the enclosing list", $$"""{ "type": "Heal", "id": "p", "amount": 0, "target": {{Bench1}} }, { "type": "Reaction", "on": "damaged", "duration": "opponentNextTurn", "then": [ { "type": "Damage", "amount": 10, "target": { "ref": "p", "of": "target" } } ] }""", "not defined earlier in scope"),
        new("U23", "AttachEnergy distribution with source discardPile", """{ "type": "AttachEnergy", "target": "benchSelf", "energyType": "fire", "source": "discardPile", "distribution": "playerChoice", "pool": 2 }""", "does not take it out of the Energy Discard Pile"),
        new("U19", "MoveEnergy playerChoice with a numeric amount", """{ "type": "MoveEnergy", "source": "activeSelf", "destination": "benchSelf", "energyType": "fire", "amount": 1, "distribution": "playerChoice" }""", "does not read `amount`"),
        new("U19", "AttachEnergy playerChoice with a numeric amount", """{ "type": "AttachEnergy", "target": "benchSelf", "energyType": "fire", "source": "energyZone", "amount": 2, "distribution": "playerChoice", "pool": 2 }""", "does not read `amount`"),
        new("U30", "a spot Reaction with no duration", $$"""{ "type": "Reaction", "anchor": "spot", "on": "endOfTurn", "target": {{Bench1}}, "then": [ { "type": "Damage", "amount": 10, "target": { "ref": "holder" } } ] }""", "give it a `duration`"),
        new("U30", "a spot Reaction on an event that is not announced to the whole board", $$"""{ "type": "Reaction", "anchor": "spot", "on": "damaged", "duration": "opponentNextTurn", "target": {{Bench1}}, "then": [ { "type": "Damage", "amount": 10, "target": { "ref": "holder" } } ] }""", "can only answer"),
    };

    /// <summary>Register rows that are not refused at load, each with why there is no row above. (U14 is an open defect: it is on the page so it is not forgotten, and has no test until it is fixed.)</summary>
    private static readonly Dictionary<string, string> NotLoadChecked = new()
    {
        ["U06"] = "runtime backstop (NotSupportedException); audited in Milestone 3 (plan step 3.2): the known cases U03-U05 and U25 are refused above, and no other primitive found needs two dependent choices",
        ["U20"] = "a rule about timing, not a refusal; to be pinned by a play test (plan step 2.2)",
        ["U21"] = "narrowed: the card shapes are built (spot Reactions, played in SpotReactionTests; May's ref cardinality); what stays, a choice of an empty spot or a choice held by anything else, cannot be written",
        ["U29"] = "not modeled: a general optional step that is not the last effect of a list (the last-effect case is a Choose with an empty decline option, Rotom Dex); nothing can be written",
        ["U22"] = "runtime limit (energyAttachedBeyondCost ignores EnergyMultiplier)",
    };

    /// <summary>The card the effects are written on: an Item (the default), a Stadium, or a Pokemon with a passive ability (where results never exist).</summary>
    private static string Card(string effects, string kind = "item") => kind == "passive"
        ? $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "PROBE", "name": "Probe", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "weakness": "water", "retreatCost": 1, "attacks": [], "abilities": [ { "id": "a", "name": { "en": "A", "es": "" }, "effects": [ {{effects}} ], "text": {}, "usage": "passive" } ] } } ] }"""
        : $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "{{kind}}", "effects": [ {{effects}} ], "text": {} } } ] }""";

    private static string? Rejection(string effects, string kind = "item")
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, Card(effects, kind));
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message.Replace("\n", " | "); } finally { File.Delete(path); }
    }

    public static void RegisterAll()
    {
        foreach (var row in Refused)
            Test($"unsupported {row.Id}: {row.Name} is refused at load", () =>
            {
                var message = Rejection(row.Effects, row.Kind);
                Assert.True(message != null, $"{row.Id} was accepted: it is listed as \"Refused at load\" in docs/unsupported-patterns.md");
                Assert.True(message!.Contains(row.Fragment), $"{row.Id}: expected the message to contain '{row.Fragment}', got: {message}");
            });

        Test("unsupported U14: a filter key that IS a Pokemon check still loads on AttachEnergy and MoveEnergy (the refusal is for unknown keys only)", () =>
        {
            var attach = Rejection("""{ "type": "AttachEnergy", "target": "benchSelf", "energyType": "fire", "amount": 1, "source": "discardPile", "filter": { "type": "fire" } }""");
            var move = Rejection("""{ "type": "MoveEnergy", "source": "benchSelf", "destination": "activeSelf", "energyType": "fire", "amount": 1, "filter": { "type": "fire" } }""");
            Assert.True(attach == null, "AttachEnergy with filter type was refused: " + attach);
            Assert.True(move == null, "MoveEnergy with filter type was refused: " + move);
        });

        Test("unsupported U24: a Switch whose replacement query reads the SAME player's Bench as its target still loads (Cyrus-style and the plain forms)", () =>
        {
            Assert.True(Rejection($$"""{ "type": "Switch", "target": "activeSelf", "destination": {{Bench1}} }""") == null, "own side, own Bench");
            Assert.True(Rejection("""{ "type": "Switch", "target": "activeOpponent", "destination": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } }""") == null, "opponent's side, opponent's Bench");
            Assert.True(Rejection("""{ "type": "Switch", "target": "activeOpponent", "chooser": "opponent" }""") == null, "no authored replacement");
        });

        Test("unsupported: every ID on docs/unsupported-patterns.md is tested or explained here, and every ID here is on the page", () =>
        {
            var page = File.ReadAllText(Path.Combine(World.RepoRoot(), "docs", "cards", "unsupported-patterns.md"));
            var onPage = Regex.Matches(page, @"^\| (U\d\d) \|", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
            Assert.True(onPage.Count == onPage.Distinct().Count(), "an ID appears twice on the page: " + string.Join(", ", onPage.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key)));
            var known = Refused.Select(r => r.Id).Concat(NotLoadChecked.Keys).ToHashSet();
            var missing = onPage.Where(id => !known.Contains(id)).ToList();
            var stale = known.Where(id => !onPage.Contains(id)).ToList();
            Assert.True(missing.Count == 0, "on the page but neither tested nor explained in UnsupportedPatternsTests: " + string.Join(", ", missing));
            Assert.True(stale.Count == 0, "tested or explained here but not on the page: " + string.Join(", ", stale));
        });
    }
}
