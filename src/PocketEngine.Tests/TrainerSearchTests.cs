using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Trainer Coverage - Round 4, G9: `SearchRandom` over the OPPONENT's discard pile and the `notName` filter key (Team Rocket's Thieving Machine).</summary>
public static class TrainerSearchTests
{
    private const string Thieving = "Team Rocket's Thieving Machine";
    private static string Item(string id, string name, string effects = "") => $$"""{ "id": "{{id}}", "name": "{{name}}", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effects}} ], "text": {} } }""";
    private static string Supporter(string id, string name) => $$"""{ "id": "{{id}}", "name": "{{name}}", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [], "text": {} } }""";
    private static string Machine(string extra) => Item("S-1", Thieving, $$"""{ "type": "SearchRandom", "target": "allOpponent", "source": "discard", "filter": { "cardType": "item", "notName": "{{Thieving}}" }, "count": 1, "destination": "hand" {{extra}} }""");

    private static string Load(string cards)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{cards}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static World Setup()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{Machine("")}}, {{Item("S-2", "Item A")}}, {{Item("S-3", "Item B")}}, {{Supporter("S-4", "Some Supporter")}} ] }""");
        try { return NewWorld(db => { db.Add(World.Mon("Dummy", "colorless", 2000)); db.LoadSetFile(path); }); } finally { File.Delete(path); }
    }

    private static CardInstance Put(World w, string player, string key, List<CardInstance> zone) { var c = new CardInstance(key, player); zone.Add(c); return c; }

    private static void Play(World w)
    {
        var card = Real(w, "p1", "probe:S-1", "hand");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("notName filter: SearchRandom over MY discard pile takes a random Item that is not the named one, and never the named one", () =>
        {
            const string own = """{ "type": "SearchRandom", "source": "discard", "filter": { "cardType": "item", "notName": "Team Rocket's Thieving Machine" }, "count": 1, "destination": "hand" }""";
            var seen = new HashSet<string>();
            for (int trial = 0; trial < 3; trial++)
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{Item("S-1", Thieving, own)}}, {{Item("S-2", "Item A")}}, {{Item("S-3", "Item B")}}, {{Supporter("S-4", "Some Supporter")}} ] }""");
                World w;
                try { w = NewWorld(db => { db.Add(World.Mon("Dummy", "colorless", 2000)); db.LoadSetFile(path); }); } finally { File.Delete(path); }
                Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
                Put(w, "p1", "probe:S-2", w.P1.Discard); Put(w, "p1", "probe:S-3", w.P1.Discard); var machine = Put(w, "p1", "probe:S-1", w.P1.Discard); var sup = Put(w, "p1", "probe:S-4", w.P1.Discard);
                Play(w);
                var taken = w.P1.Hand.Where(c => c.DefinitionKey != "probe:S-1").ToList();
                Check.Eq(1, taken.Count, "exactly one card reaches my hand");
                Check.True(taken[0].DefinitionKey is "probe:S-2" or "probe:S-3", "an Item that is not the Machine and not the Supporter");
                Check.True(w.P1.Discard.Any(c => c.InstanceId == machine.InstanceId) && w.P1.Discard.Any(c => c.InstanceId == sup.InstanceId), "the excluded cards stay in the pile");
                seen.Add(taken[0].DefinitionKey);
            }
        });
        yield return ("a search with an opponent-side target is refused instead of silently reading MY pile (Thieving Machine as printed)", () =>
        {
            Check.True(Load(Machine("")) != "", "Thieving Machine as printed is refused until a card may change owner");
            Check.True(Load(Machine("").Replace("\"allOpponent\"", "\"allSelf\"")) == "", "the same effect on my own pile loads");
            Check.True(Load(Machine("").Replace("SearchRandom", "Search")) != "", "Search with an opponent-side target is refused too");
        });
    }
}
