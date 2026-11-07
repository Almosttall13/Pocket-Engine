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

    private sealed record Row(string Id, string Name, string Effects, string Fragment);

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
        new("U15", "CopySupporter not last", """{ "type": "CopySupporter", "source": "opponentDeck" }, { "type": "Draw", "amount": 1, "target": "self" }""", "LAST effect"),
        new("U16", "a condition subject reference to an unknown id", """{ "type": "Heal", "amount": 10, "target": "activeSelf", "condition": [ { "subject": { "ref": "nope" }, "check": "damage", "operator": ">", "value": 0 } ] }""", "not defined earlier in scope"),
        new("U17", "a Reaction's then reading an id of the enclosing list", $$"""{ "type": "Heal", "id": "p", "amount": 0, "target": {{Bench1}} }, { "type": "Reaction", "on": "damaged", "duration": "opponentNextTurn", "then": [ { "type": "Damage", "amount": 10, "target": { "ref": "p", "of": "target" } } ] }""", "not defined earlier in scope"),
        new("U19", "MoveEnergy playerChoice with a numeric amount", """{ "type": "MoveEnergy", "source": "activeSelf", "destination": "benchSelf", "energyType": "fire", "amount": 1, "distribution": "playerChoice" }""", "does not read `amount`"),
        new("U19", "AttachEnergy playerChoice with a numeric amount", """{ "type": "AttachEnergy", "target": "benchSelf", "energyType": "fire", "source": "energyZone", "amount": 2, "distribution": "playerChoice", "pool": 2 }""", "does not read `amount`"),
    };

    /// <summary>Register rows that are not refused at load, each with why there is no row above. (U14 is an open defect: it is on the page so it is not forgotten, and has no test until it is fixed.)</summary>
    private static readonly Dictionary<string, string> NotLoadChecked = new()
    {
        ["U06"] = "runtime backstop (NotSupportedException); the known cases U03-U05 are checked above",
        ["U11"] = "load behaviour not yet probed (targeting-schema section 21 documents it)",
        ["U14"] = "OPEN DEFECT: the loader accepts an unknown legacy filter key and the engine faults when the card is played; fix, then move to the table above",
        ["U20"] = "a rule about timing, not a refusal; to be pinned by a play test (plan step 2.2)",
        ["U21"] = "not modeled: nothing can be written",
        ["U22"] = "runtime limit (energyAttachedBeyondCost ignores EnergyMultiplier)",
    };

    private static string Card(string effects) => $$"""
        { "setId": "q", "setVersion": 1, "cards": [ { "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effects}} ], "text": {} } } ] }
        """;

    private static string? Rejection(string effects)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, Card(effects));
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message.Replace("\n", " | "); } finally { File.Delete(path); }
    }

    public static void RegisterAll()
    {
        foreach (var row in Refused)
            Test($"unsupported {row.Id}: {row.Name} is refused at load", () =>
            {
                var message = Rejection(row.Effects);
                Assert.True(message != null, $"{row.Id} was accepted: it is listed as \"Refused at load\" in docs/unsupported-patterns.md");
                Assert.True(message!.Contains(row.Fragment), $"{row.Id}: expected the message to contain '{row.Fragment}', got: {message}");
            });

        Test("unsupported: every ID on docs/unsupported-patterns.md is tested or explained here, and every ID here is on the page", () =>
        {
            var page = File.ReadAllText(Path.Combine(World.RepoRoot(), "docs", "unsupported-patterns.md"));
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
