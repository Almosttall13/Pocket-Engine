using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>`RevealDeck` (Set Coverage - Round 3, gap G7): Looker, "your opponent reveals all of the Supporter cards in their deck". A public event; the deck is untouched; a viewer who was shown it keeps those cards in that deck.</summary>
public static class RevealDeckTests
{
    private const string Reveal = """{ "type": "RevealDeck", "target": "allOpponent", "filter": { "cardType": "supporter" }, "public": true }""";

    private static string Set(string effect) =>
        $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Mon", "name": "Mon", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [] } }, { "id": "Looker", "name": "Looker", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ {{effect}} ], "text": {} } }, { "id": "Aide", "name": "Aide", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [], "text": {} } } ] }""";

    private static string? Load(string effect)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, Set(effect));
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static (World w, CardInstance looker, List<CardInstance> aides) Table()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, Set(Reveal));
        var w = new World(db => db.LoadSetFile(path));
        File.Delete(path);
        CardInstance Make(string n, string o) => new(w.Db.All().First(d => d.Name == n).Key, o);
        w.P1.Active = Make("Mon", "p1"); w.P2.Active = Make("Mon", "p2");
        var looker = Make("Looker", "p1"); w.P1.Hand.Add(looker);
        w.P2.Hand.Clear(); w.P2.Deck.Clear();
        for (int i = 0; i < 3; i++) w.P2.Hand.Add(Make("Mon", "p2"));
        var aides = new List<CardInstance> { Make("Aide", "p2"), Make("Aide", "p2") };
        foreach (var c in new[] { "Mon", "Mon", "Mon", "Mon" }.Select(n => Make(n, "p2")).Concat(aides)) w.P2.Deck.Add(c);
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return (w, looker, aides);
    }

    public static void RegisterAll()
    {
        Test("RevealDeck: shows exactly the matching cards of the opponent's deck to both players, and changes nothing", () =>
        {
            var (w, looker, aides) = Table();
            var deckBefore = w.P2.Deck.Select(c => c.InstanceId).ToList();
            w.Engine.Act(new PlayTrainerAction("p1", looker.InstanceId));
            var ev = (DeckRevealed)w.Log("DeckRevealed").Single().Data!;
            Assert.Equal("p2", ev.PlayerId, "the opponent's deck");
            Assert.Equal(2, ev.Count, "the two Supporters");
            var ids = ((IEnumerable<Dictionary<string, string>>)ev.Cards!).Select(c => c["instanceId"]).ToList();
            Assert.True(aides.All(a => ids.Contains(a.InstanceId)), "both Aides are named");
            Assert.True(deckBefore.SequenceEqual(w.P2.Deck.Select(c => c.InstanceId)), "the deck is exactly as it was, in the same order");
        });

        Test("RevealDeck: loads only as a public reveal with known filter keys", () =>
        {
            Assert.True(Load(Reveal) == null, "Looker's shape loads");
            Assert.True(Load("""{ "type": "RevealDeck", "target": "allOpponent", "filter": { "cardType": "supporter" } }""")?.Contains("public") == true, "a private reveal is refused");
            Assert.True(Load("""{ "type": "RevealDeck", "target": "allOpponent", "filter": { "cardTpye": "supporter" }, "public": true }""")?.Contains("cardTpye") == true, "a misspelt filter key is refused");
        });

        Test("RevealDeck: a viewer who was shown the Supporters has them in that deck in every sample, until that player does something", () =>
        {
            var (w, looker, aides) = Table();
            using var viewer = new Determinizer(w.Engine, "p1");
            w.Engine.Act(new PlayTrainerAction("p1", looker.InstanceId));
            var ids = aides.Select(a => a.InstanceId).ToList();
            for (int i = 0; i < 12; i++)
            {
                var sample = viewer.Sample(new Rng(i)).State.Player("p2");
                Assert.True(ids.All(id => sample.Deck.Any(c => c.InstanceId == id)), $"sample {i}: both revealed Supporters are in the deck");
                Assert.Equal(3, sample.Hand.Count, "the hand keeps its size");
            }
            w.Engine.Act(new EndTurnAction("p1")); // p2's turn begins and p2 draws: one of the revealed cards could be the one drawn, so nothing is known any more
            bool dealtToHand = false;
            for (int i = 0; i < 40 && !dealtToHand; i++)
                dealtToHand = viewer.Sample(new Rng(i)).State.Player("p2").Hand.Any(c => ids.Contains(c.InstanceId));
            Assert.True(dealtToHand, "after p2 acts the reveal is forgotten, so a Supporter may be anywhere again");
        });
    }
}
