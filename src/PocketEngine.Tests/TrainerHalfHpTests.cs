using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Trainer Coverage - Round 4, G19: the measure `halfMaxHp` (Sitrus Berry: "at the end of each turn, if the Pokemon has half of its maximum HP or less remaining, heal 30 damage from it. If you do, discard this card.").</summary>
public static class TrainerHalfHpTests
{
    private const string Berry = """{ "id": "H-1", "name": "Berry", "cardType": "trainer", "trainer": { "kind": "tool", "text": {}, "effects": [ { "type": "Reaction", "on": "endOfTurn", "binding": "instance", "condition": [ { "subject": "self", "check": "remainingHp", "operator": "<=", "value": { "subject": "self", "count": "halfMaxHp" } } ], "then": [ { "type": "Heal", "amount": 30, "target": "self", "id": "h" }, { "type": "Discard", "target": { "query": { "entity": "tool", "zone": { "location": "attached" }, "owner": "self", "filters": [ { "check": "isSource" } ] }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "random" } }, "condition": [ { "check": "ran", "ref": "h" } ] } ] } ] } }""";

    private static (World w, CardInstance mon) Played(int damage)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{Berry}} ] }""");
        World w;
        try { w = NewWorld(db => { db.Add(World.Mon("Dummy", "colorless", 100)); db.LoadSetFile(path); }); } finally { File.Delete(path); }
        var mon = Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
        for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        mon.Damage = damage;
        mon.AttachTool("probe:H-1", "berry-1");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new EndTurnAction("p1"));
        return (w, mon);
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("halfMaxHp (Sitrus Berry): at exactly half or less remaining it heals 30 and is discarded", () =>
        {
            var (w, mon) = Played(50);
            Check.Eq(20, mon.Damage, "50 damage on 100 HP is half remaining: healed 30");
            Check.Eq(0, mon.AttachedTools.Count, "the Berry is discarded");
            Check.Eq(1, w.P1.Discard.Count(c => c.DefinitionKey == "probe:H-1"), "and sits in the discard pile");
            Check.Eq(50, Played(80).mon.Damage, "80 damage (20 left): healed 30 too");
        });
        yield return ("halfMaxHp (Sitrus Berry): with more than half remaining nothing happens and the Berry stays", () =>
        {
            var (_, mon) = Played(40);
            Check.Eq(40, mon.Damage, "60 of 100 left: not healed");
            Check.Eq(1, mon.AttachedTools.Count, "the Berry stays attached");
        });
    }
}
