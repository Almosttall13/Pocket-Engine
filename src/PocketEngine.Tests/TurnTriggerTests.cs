using PocketEngine.Actions;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Turn-boundary Reactions - `startOfTurn`, `pokemonCheckup`, `endOfTurn` - and the `eventTurn` check that says whose turn it is from the holder's side
/// ("At the end of YOUR turn" is `own`, "... your opponent's turn" is `opponent`, "each turn" says nothing). Real JSON cards played through the real engine.
/// </summary>
public static class TurnTriggerTests
{
    private static string Mon(string id, string reaction) => $$"""
        { "id": "{{id}}", "name": "{{id}}", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["fire"], "weakness": "water", "retreatCost": 1, "attacks": [],
          "abilities": [ { "id": "go", "name": { "en": "Go" }, "usage": "passive", "effects": [ {{reaction}} ], "text": { "en": "x" } } ] } }
        """;

    private static string Reaction(string on, string conditions, string then) => $$"""{ "type": "Reaction", "on": "{{on}}", "condition": [ {{conditions}} ], "then": [ {{then}} ] }""";

    private const string Active = """{ "subject": "self", "check": "zone", "value": "active" }""";
    private static string Turn(string whose) => $$"""{ "subject": "event", "check": "eventTurn", "value": "{{whose}}" }""";
    private const string HealSelf = """{ "type": "Heal", "target": { "ref": "holder", "of": "target" }, "amount": 20 }""";
    private const string HitFoe = """{ "type": "Damage", "target": "activeOpponent", "amount": 10 }""";
    private const string DrawOne = """{ "type": "Draw", "target": "self", "amount": 1 }""";

    private static World Table(string card)
    {
        var json = $$"""{ "setId": "q", "setVersion": 1, "cards": [ {{card}} ] }""";
        return new World(db =>
        {
            var path = Path.GetTempFileName(); File.WriteAllText(path, json);
            try { db.LoadSetFile(path); } finally { File.Delete(path); }
        });
    }

    private static CardInstance Put(World w, string player, string name, string zone)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, player);
        var p = w.S.Player(player);
        if (zone == "active") p.Active = c; else p.Bench.Add(c);
        w.Engine.RebaselineInvariants();
        return c;
    }

    private static void Stock(World w, string player, int n) { for (var i = 0; i < n; i++) w.S.Player(player).Deck.Add(new CardInstance(w.Db.All().First(d => d.Name == "Fire").Key, player)); w.Engine.RebaselineInvariants(); }

    private static string? TryLoad(string card)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ {{card}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message.Replace("\n", " | "); } finally { File.Delete(path); }
    }

    public static void RegisterAll()
    {
        Test("turn triggers: 'at the end of your turn' (Snorlax ex) heals at the end of the holder's turn only - not at the end of the opponent's", () =>
        {
            var w = Table(Mon("Dozer", Reaction("endOfTurn", Active + "," + Turn("own"), HealSelf)));
            var dozer = Put(w, "p1", "Dozer", "active"); dozer.Damage = 60;
            Put(w, "p2", "Fire", "active"); Stock(w, "p1", 3); Stock(w, "p2", 3);
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(40, dozer.Damage, "p1's turn ended: healed 20");
            w.Engine.Act(new EndTurnAction("p2"));
            Assert.Equal(40, dozer.Damage, "p2's turn ended: not healed");
        });

        Test("turn triggers: 'at the end of your opponent's turn' is the other way round", () =>
        {
            var w = Table(Mon("Sentry", Reaction("endOfTurn", Turn("opponent"), HealSelf)));
            var sentry = Put(w, "p1", "Sentry", "active"); sentry.Damage = 60;
            Put(w, "p2", "Fire", "active"); Stock(w, "p1", 3); Stock(w, "p2", 3);
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(60, sentry.Damage, "own turn: no");
            w.Engine.Act(new EndTurnAction("p2"));
            Assert.Equal(40, sentry.Damage, "opponent's turn: yes");
        });

        Test("turn triggers: with no `eventTurn` it is 'each turn'", () =>
        {
            var w = Table(Mon("Bed", Reaction("endOfTurn", "", HealSelf)));
            var bed = Put(w, "p1", "Bed", "active"); bed.Damage = 60;
            Put(w, "p2", "Fire", "active"); Stock(w, "p1", 3); Stock(w, "p2", 3);
            w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2"));
            Assert.Equal(20, bed.Damage, "healed after both turns");
        });

        Test("turn triggers: 'during Pokemon Checkup' (Glaceon ex) fires after every turn, whoever's it was, and only from the Active Spot", () =>
        {
            var w = Table(Mon("Frost", Reaction("pokemonCheckup", Active, HitFoe)));
            Put(w, "p1", "Frost", "active"); var bench = Put(w, "p1", "Frost", "bench");
            var foe = Put(w, "p2", "Fire", "active"); Stock(w, "p1", 3); Stock(w, "p2", 3);
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(10, foe.Damage, "after p1's turn (the Benched copy does nothing)");
            w.Engine.Act(new EndTurnAction("p2"));
            Assert.Equal(20, foe.Damage, "after p2's turn too");
            Assert.True(bench.Damage == 0);
        });

        Test("turn triggers: the Checkup reaction comes after Poison damage", () =>
        {
            var w = Table(Mon("Both", Reaction("pokemonCheckup", "", HitFoe)));
            var first = Put(w, "p1", "Both", "active");
            var foe = Put(w, "p2", "Fire", "active"); foe.StatusConditions.Add(StatusCondition.Poisoned);
            Stock(w, "p1", 3); Stock(w, "p2", 3);
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(20, foe.Damage, "10 Poison, then 10 from the Checkup ability");
            Assert.True(first.Damage == 0);
        });

        Test("turn triggers: 'at the beginning of your turn' (Meloetta) fires when the holder's turn starts, not the opponent's", () =>
        {
            var w = Table(Mon("Muse", Reaction("startOfTurn", Active + "," + Turn("own"), DrawOne)));
            Put(w, "p1", "Muse", "active"); Put(w, "p2", "Fire", "active"); Stock(w, "p1", 6); Stock(w, "p2", 6);
            w.Engine.Act(new EndTurnAction("p1"));       // p2's turn starts: Muse's owner draws nothing extra
            var afterP2Start = w.P1.Hand.Count;
            w.Engine.Act(new EndTurnAction("p2"));       // p1's turn starts: normal draw + Muse's draw
            Assert.Equal(afterP2Start + 2, w.P1.Hand.Count, "turn draw + Muse");
        });

        Test("turn triggers: 'at the end of your first turn' (Zeraora) is endOfTurn + own + turnsTaken == 1", () =>
        {
            var first = """{ "subject": "player", "check": "turnsTaken", "operator": "==", "value": 1 }""";
            var w = Table(Mon("Spark", Reaction("endOfTurn", Turn("own") + "," + first, HealSelf)));
            var spark = Put(w, "p1", "Spark", "active"); spark.Damage = 60; w.P1.TurnsTaken = 1;
            Put(w, "p2", "Fire", "active"); Stock(w, "p1", 4); Stock(w, "p2", 4);
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(40, spark.Damage, "the first turn: healed");
            w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(40, spark.Damage, "later turns: not");
        });

        Test("turn triggers: the loader refuses an unknown `eventTurn` value, and `eventTurn` outside a Reaction", () =>
        {
            var bad = TryLoad(Mon("Bad", Reaction("endOfTurn", Turn("everyone"), HealSelf)));
            Assert.True(bad != null && bad.Contains("everyone"), "bad value: " + bad);
            var outside = TryLoad($$"""{ "id": "T", "name": "T", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ { "type": "Draw", "amount": 1, "condition": [ {{Turn("own")}} ] } ], "text": {} } }""");
            Assert.True(outside != null, "eventTurn is only meaningful inside a Reaction");
            Assert.True(TryLoad(Mon("Ok", Reaction("startOfTurn", Turn("own"), DrawOne))) == null, "a valid one loads");
            var unknownEvent = TryLoad(Mon("Bad2", Reaction("everyHour", "", DrawOne)));
            Assert.True(unknownEvent != null, "unknown event is refused");
        });
    }
}
