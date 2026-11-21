using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Trainer Coverage F2: a member the loader does not read, in a condition or a filter, is refused (or, loaded leniently, reported as a warning) instead of being dropped silently.</summary>
public static class CardMemberCheckTests
{
    private static string Card(string conditionOrFilter, bool asFilter = false)
    {
        var heal = asFilter
            ? $$"""{ "type": "Heal", "amount": 30, "target": { "query": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "self", "filters": [ {{conditionOrFilter}} ] }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "random" } } }"""
            : $$"""{ "type": "Heal", "amount": 30, "target": "activeSelf", "condition": [ {{conditionOrFilter}} ] }""";
        return $$"""
{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "M-1", "name": "Member", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{heal}} ], "text": {} } } ] }
""";
    }

    private static (string error, CardDatabase db) Load(string json, bool lenient = false)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, json);
        var db = new CardDatabase { LenientMembers = lenient };
        try { db.LoadSetFile(path); return ("", db); } catch (Exception ex) { return (ex.Message, db); } finally { File.Delete(path); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("member check: a condition with an unknown member is refused, naming the member and where it is, with a hint for the usual slips", () =>
        {
            var (err, _) = Load(Card("""{ "subject": "activeSelf", "check": "energyAttached", "operator": ">=", "value": 1, "filter": { "type": "water" } }"""));
            Check.True(err.Contains("unknown condition member 'filter'") && err.Contains("did you mean 'energyType'"), "the Round 4 slip: " + err);
            Check.True(err.Contains("effects[0].condition[0]"), "it says where: " + err);
            var (err2, _) = Load(Card("""{ "subject": "benchSelf", "check": "damage", "operator": ">", "value": 0, "quantifer": "any" }"""));
            Check.True(err2.Contains("did you mean 'quantifier'"), "a misspelling: " + err2);
        });
        yield return ("member check: the extension-data property is not itself a member a card may use", () =>
        {
            var (err, _) = Load(Card("""{ "subject": "activeSelf", "check": "damage", "operator": ">", "value": 0, "unread": 1 }"""));
            Check.True(err.Contains("unknown condition member 'unread'"), err);
        });
        yield return ("member check: query filters are checked too, and so are the members of anyOf / allOf", () =>
        {
            var (err, _) = Load(Card("""{ "check": "damage", "operator": ">", "value": 0, "quantifier": "any" }""", asFilter: true));
            Check.True(err.Contains("unknown filter member 'quantifier'"), "a filter has no quantifier: " + err);
            var (err2, _) = Load(Card("""{ "anyOf": [ { "subject": "self", "check": "name", "value": "A", "bogus": 1 } ] }"""));
            Check.True(err2.Contains("anyOf[0]") && err2.Contains("'bogus'"), "inside a group: " + err2);
        });
        yield return ("member check: every member the loader reads is accepted, and a note (`_` or `x-`) is allowed and ignored", () =>
        {
            Check.Eq("", Load(Card("""{ "subject": "benchSelf", "check": "damage", "operator": ">", "value": 0, "quantifier": "any", "negate": false }""")).error, "known members load");
            Check.Eq("", Load(Card("""{ "subject": "activeSelf", "check": "damage", "operator": ">", "value": 0, "_note": "try 20?", "x-reviewer": "ana" }""")).error, "notes load");
            Check.Eq("", Load(Card("""{ "check": "damage", "operator": ">", "value": 0, "_why": "playtest" }""", asFilter: true)).error, "notes load in a filter");
        });
        yield return ("member check: lenient mode loads the card and lists each unknown member as a warning; strict mode lists none", () =>
        {
            var json = Card("""{ "subject": "activeSelf", "check": "damage", "operator": ">", "value": 0, "typo": 1 }""");
            var (err, db) = Load(json, lenient: true);
            Check.Eq("", err, "it loads");
            Check.Eq(1, db.Warnings.Count, "one warning");
            Check.True(db.Warnings[0].Contains("'typo'") && db.Warnings[0].Contains("condition[0]"), db.Warnings[0]);
            var (strictErr, strict) = Load(json);
            Check.True(strictErr != "", "strict refuses the same file");
            Check.Eq(0, strict.Warnings.Count, "and records no warning");
        });
    }
}
