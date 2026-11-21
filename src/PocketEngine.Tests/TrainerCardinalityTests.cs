using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Trainer Coverage - Round 4, G12: `per.minus` on a cardinality (Nasty Notice: "your opponent discards cards from their hand until they have 4 cards in their hand").</summary>
public static class TrainerCardinalityTests
{
    private static string Notice(string per) => $$"""{ "type": "Discard", "target": { "query": { "entity": "card", "zone": { "location": "hand" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": { "per": {{per}} } }, "selectionMode": "choose", "chooser": "opponent" } } }""";
    private const string Minus4 = """{ "subject": "opponent", "count": "handSize", "minus": 4 }""";

    private static string File(string per) => $$"""
{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "N-1", "name": "Notice", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{Notice(per)}} ], "text": {} } } ] }
""";

    private static World Setup(int theirHand, bool roundTrip = false)
    {
        var path = Path.GetTempFileName();
        string json = File(Minus4);
        System.IO.File.WriteAllText(path, roundTrip ? CardSetDesugarer.DesugarText(json) : json);
        World w;
        try { w = NewWorld(db => { db.Add(World.Mon("Dummy", "colorless", 2000)); db.LoadSetFile(path); }); } finally { System.IO.File.Delete(path); }
        Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
        for (int i = 0; i < theirHand; i++) Real(w, "p2", "t:Dummy", "hand");
        var card = Real(w, "p1", "probe:N-1", "hand");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        var pending = w.S.PendingChoice;
        if (roundTrip && pending != null)
        {
            w.Engine.Load(w.Engine.Save());
            pending = w.S.PendingChoice;
        }
        if (pending != null)
        {
            Check.Eq("p2", pending.PlayerId, "the OPPONENT chooses what to discard");
            var chosen = pending.Candidates!.Take(pending.MaxCount).Select(c => new Candidate(c.Id)).ToArray();
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForSelected(pending.ContextId, chosen)));
        }
        return w;
    }

    private static string Load(string per)
    {
        var path = Path.GetTempFileName();
        System.IO.File.WriteAllText(path, File(per));
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { System.IO.File.Delete(path); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("per.minus (Nasty Notice): the opponent discards down to 4 cards", () =>
        {
            Check.Eq(4, Setup(7).P2.Hand.Count, "7 in hand: discards 3, keeps 4");
            Check.Eq(4, Setup(5).P2.Hand.Count, "5 in hand: discards 1, keeps 4");
            Check.Eq(4, Setup(4).P2.Hand.Count, "already 4: nothing to discard");
        });
        yield return ("per.minus (Nasty Notice): a hand smaller than 4 is left alone, and the discards go to the discard pile", () =>
        {
            var small = Setup(2);
            Check.Eq(2, small.P2.Hand.Count, "2 in hand: the count floors at 0, not negative");
            Check.Eq(0, small.P2.Discard.Count, "nothing was discarded");
            var big = Setup(6);
            Check.Eq(2, big.P2.Discard.Count, "6 in hand: 2 are in their discard pile");
        });
        yield return ("per.minus: needs a whole number of 0 or more", () =>
        {
            Check.Eq("", Load(Minus4), "a number: loads");
            Check.True(Load("""{ "subject": "opponent", "count": "handSize", "minus": -1 }""") != "", "negative: refused");
            Check.True(Load("""{ "subject": "opponent", "count": "handSize", "minus": "four" }""") != "", "not a number: refused");
        });
        yield return ("per.minus survives desugaring and save/resume during the choice", () =>
        {
            var w = Setup(7, roundTrip: true);
            Check.Eq(4, w.P2.Hand.Count);
            Check.Eq(3, w.P2.Discard.Count);
        });
    }
}
