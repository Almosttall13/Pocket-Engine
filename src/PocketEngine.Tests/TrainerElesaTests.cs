using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, G23: `Discard` with `destination: "hand"` over a Tool query ("return all Pokemon Tools attached to each Pokemon, both yours and your opponent's, to their
/// owner's hand"). Elesa, played as her real file: every Tool goes back to ITS OWNER's hand, none to a discard pile; a hand that is full leaves a Tool attached; a Tool that raised maximum HP
/// leaves its Pokemon Knocked Out if the damage now covers the HP.
/// </summary>
public static class TrainerElesaTests
{
    private const string Cape = "A2:A2-147"; // Giant Cape: +20 maximum HP

    private static World Table(int? handLimit = null) => new(db =>
    {
        LoadRealCards(db);
        db.Add(World.Mon("Dummy", "colorless", 100));
    }, null, r => { if (handLimit != null) r.Hand = new HandConfig { MaxSize = handLimit.Value }; });

    private static string Fit(World w, CardInstance on, string owner)
    {
        var t = new CardInstance(w.Db.Get(Cape).Key, owner);
        on.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey));
        return t.InstanceId;
    }

    private static CardInstance Play(World w)
    {
        var elesa = Real(w, "p1", "B3b:B3b-066", "hand");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction("p1", elesa.InstanceId));
        return elesa;
    }

    private static bool In(IEnumerable<CardInstance> zone, string id) => zone.Any(c => c.InstanceId == id);

    private static string Load(string effect)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "C-1", "name": "Card", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ {{effect}} ], "text": { "en": "x" } } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }
    private static string Return(string entity, string dest = "hand") =>
        $$"""{ "type": "Discard", "destination": "{{dest}}", "target": { "query": { "entity": "{{entity}}", "zone": { "location": "{{(entity == "tool" ? "attached" : "hand")}}" }, "owner": "any" }, "selection": { "cardinality": { "mode": "all" } } } }""";

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Elesa: every Tool on every Pokemon of both players goes to its OWNER's hand; nothing goes to a discard pile", () =>
        {
            var w = Table();
            var mine = Real(w, "p1", "t:Dummy", "active"); var myBench = Real(w, "p1", "t:Dummy", "bench"); var theirs = Real(w, "p2", "t:Dummy", "active"); var theirBench = Real(w, "p2", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "bench");
            for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
            var a = Fit(w, mine, "p1"); var b = Fit(w, myBench, "p1"); var c = Fit(w, theirs, "p2"); var d = Fit(w, theirBench, "p2");
            var elesa = Play(w);
            Check.True(In(w.P1.Hand, a) && In(w.P1.Hand, b), "my two Tools are in my hand");
            Check.True(In(w.P2.Hand, c) && In(w.P2.Hand, d), "their two Tools are in their hand");
            Check.Eq(0, mine.AttachedTools.Count + myBench.AttachedTools.Count + theirs.AttachedTools.Count + theirBench.AttachedTools.Count, "no Tool is left on a Pokemon");
            Check.False(In(w.P1.Discard, a) || In(w.P2.Discard, c), "none went to a discard pile");
            Check.True(In(w.P1.Discard, elesa.InstanceId), "Elesa herself is discarded");
            Check.Eq(2, w.Log("ToolsReturnedToHand").Count(), "one event per owner");
            Check.Eq(0, w.Log("CardsDiscarded").Count(), "and no discard is reported for them");
        });

        yield return ("Elesa: a Pokemon with two Tools returns both; Pokemon with no Tool are untouched; with no Tool in play nothing happens", () =>
        {
            var w = Table();
            var mine = Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
            var a = Fit(w, mine, "p1"); var b = Fit(w, mine, "p1");
            Play(w);
            Check.True(In(w.P1.Hand, a) && In(w.P1.Hand, b), "both Tools came back");

            var empty = Table();
            Real(empty, "p1", "t:Dummy", "active"); Real(empty, "p2", "t:Dummy", "active");
            for (int i = 0; i < 3; i++) { Real(empty, "p1", "t:Dummy", "deck"); Real(empty, "p2", "t:Dummy", "deck"); }
            int before = empty.P1.Hand.Count;
            Play(empty);
            Check.Eq(0, empty.Log("ToolsReturnedToHand").Count(), "no event"); Check.Eq(before, empty.P1.Hand.Count, "the hand only lost Elesa herself (she was added to it first)");
        });

        yield return ("Elesa: a hand with no room keeps the Tool attached; the Tools that fit still return", () =>
        {
            var w = Table(handLimit: 6);
            var mine = Real(w, "p1", "t:Dummy", "active"); var foe = Real(w, "p2", "t:Dummy", "active");
            for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
            while (w.P2.Hand.Count < 5) Real(w, "p2", "t:Dummy", "hand"); // one free place
            var c1 = Fit(w, foe, "p2"); var c2 = Fit(w, foe, "p2"); Fit(w, mine, "p1");
            Play(w);
            Check.Eq(6, w.P2.Hand.Count, "their hand is exactly full"); Check.Eq(1, foe.AttachedTools.Count, "the second Tool stayed attached");
            Check.True(In(w.P2.Hand, c1) ^ In(w.P2.Hand, c2), "exactly one of the two came back");
        });

        yield return ("Elesa: a Tool that added maximum HP is gone, and a Pokemon whose damage now covers its HP is Knocked Out (the opponent scores)", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active"); var foe = Real(w, "p2", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "bench");
            for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
            Fit(w, foe, "p2"); foe.Damage = 110; // 100 HP + 20 from Giant Cape
            Play(w);
            Check.Eq(1, w.P1.Points, "the Pokemon was Knocked Out when its HP went back to 100");
        });

        yield return ("Discard destination: `hand` only over a Tool query; any other entity or place is refused at load", () =>
        {
            Check.Eq("", Load(Return("tool")), "Tools to hand loads");
            Check.True(Load(Return("tool", "deck")).Contains("destination"), "deck is refused: " + Load(Return("tool", "deck")));
            Check.True(Load(Return("card")).Contains("destination"), "cards to hand is refused: " + Load(Return("card")));
            Check.True(Load("""{ "type": "Discard", "destination": "hand", "target": { "type": "self" } }""").Contains("destination"), "self is refused");
        });
    }
}
