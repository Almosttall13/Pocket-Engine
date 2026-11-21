using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Trainer Coverage - Round 4, G11: `ShuffleHandIntoDeck` produces a Count a later `Draw` can read (Iono: "each player shuffles the cards in their hand into their deck, then draws that many cards").</summary>
public static class TrainerShuffleTests
{
    private const string Iono = """{ "type": "ShuffleHandIntoDeck", "target": "self", "id": "mine" }, { "type": "ShuffleHandIntoDeck", "target": "allOpponent", "id": "theirs" }, { "type": "Draw", "target": "self", "amount": { "ref": "mine", "of": "count" } }, { "type": "Draw", "target": "allOpponent", "amount": { "ref": "theirs", "of": "count" } }""";

    private static World Setup()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""
{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "I-1", "name": "Ionoish", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ {{Iono}} ], "text": {} } } ] }
""");
        try { return NewWorld(db => { db.Add(World.Mon("Dummy", "colorless", 2000)); db.LoadSetFile(path); }); } finally { File.Delete(path); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("ShuffleHandIntoDeck count (Iono): each player shuffles their hand into their deck and draws as many cards as THEY shuffled", () =>
        {
            var w = Setup();
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            for (int i = 0; i < 6; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
            for (int i = 0; i < 2; i++) Real(w, "p1", "t:Dummy", "hand");
            for (int i = 0; i < 5; i++) Real(w, "p2", "t:Dummy", "hand");
            var card = Real(w, "p1", "probe:I-1", "hand");   // 3 in my hand, the Supporter leaves it: 2 are shuffled
            int mineDeck = w.P1.Deck.Count, theirDeck = w.P2.Deck.Count;
            w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Check.Eq(2, w.P1.Hand.Count, "I drew the 2 I shuffled");
            Check.Eq(5, w.P2.Hand.Count, "they drew the 5 they shuffled");
            Check.Eq(mineDeck, w.P1.Deck.Count, "my deck is the same size again");
            Check.Eq(theirDeck, w.P2.Deck.Count, "so is theirs");
        });
        yield return ("ShuffleHandIntoDeck count (Iono): an empty hand draws nothing", () =>
        {
            var w = Setup();
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
            var card = Real(w, "p1", "probe:I-1", "hand");
            w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Check.Eq(0, w.P1.Hand.Count, "nothing shuffled, nothing drawn");
            Check.Eq(0, w.P2.Hand.Count, "same for them");
        });
    }
}
