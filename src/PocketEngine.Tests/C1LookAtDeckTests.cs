using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>LookAtDeck with `take` (Serena's Choice: look at the top 3, put 1 into your hand, shuffle the rest back into your deck).</summary>
public static class C1LookAtDeckTests
{
    private static World Table(out CardInstance user, params string[] top)
    {
        var w = new World(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
        var p1 = w.S.Player("p1");
        p1.Active = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, "p1");
        w.S.Player("p2").Active = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, "p2");
        p1.Hand.Clear();
        for (int i = top.Length - 1; i >= 0; i--) p1.Deck.Insert(0, new CardInstance(w.Db.All().First(d => d.Name == top[i]).Key, "p1"));
        user = new CardInstance(w.Db.All().First(d => d.Name == "Choosy Researcher").Key, "p1"); p1.Hand.Add(user);
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }
    private static string Name(World w, CardInstance c) => w.Db.Get(c.DefinitionKey).Name;

    public static void RegisterAll()
    {
        Test("LookAtDeck take: the player is shown the top 3 and chooses 1; it goes to the hand, the rest are shuffled back into the deck", () =>
        {
            var w = Table(out var user, "Kit", "Pup", "Full Heal", "Max Repel");
            var p1 = w.S.Player("p1"); int deck = p1.Deck.Count;
            w.Engine.Act(new PlayTrainerAction("p1", user.InstanceId));
            var pending = w.S.PendingChoice!; Assert.Equal(3, pending.Options!.Count, "three cards are offered");
            Assert.True(pending.Options.Select(id => Name(w, p1.Deck.First(c => c.InstanceId == id))).OrderBy(n => n).SequenceEqual(new[] { "Full Heal", "Kit", "Pup" }), "the top three, not the fourth");
            Assert.Equal(1, pending.MinCount, "exactly one"); Assert.Equal(0, p1.Hand.Count(c => Name(w, c) != "Choosy Researcher"), "nothing moved before the answer");
            var pick = pending.Options.First(id => Name(w, p1.Deck.First(c => c.InstanceId == id)) == "Pup");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(pending.ContextId, pick)));
            Assert.True(p1.Hand.Any(c => c.InstanceId == pick), "Pup is in the hand"); Assert.Equal(deck - 1, p1.Deck.Count, "the deck lost one card");
            Assert.True(p1.Deck.Count(c => Name(w, c) is "Kit" or "Full Heal") == 2, "the other two are back in the deck");
            Assert.Equal(1, w.Log("DeckShuffled").Count(e => (string)e.Payload["playerId"]! == "p1"), "and the deck was shuffled");
        });
        Test("LookAtDeck take: an answer that names a card that was not offered is refused, and the choice stays open", () =>
        {
            var w = Table(out var user, "Kit", "Pup", "Full Heal", "Max Repel");
            w.Engine.Act(new PlayTrainerAction("p1", user.InstanceId));
            var pending = w.S.PendingChoice!; var fourth = w.S.Player("p1").Deck.First(c => Name(w, c) == "Max Repel").InstanceId;
            Check.Throws<RuleViolation>(() => w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(pending.ContextId, fourth))));
            Assert.True(w.S.PendingChoice != null, "still asked");
        });
        Test("LookAtDeck take: with no more cards than may be taken there is nothing to decide", () =>
        {
            var w = Table(out var user);
            var p1 = w.S.Player("p1"); p1.Deck.Clear(); p1.Deck.Add(new CardInstance(w.Db.All().First(d => d.Name == "Kit").Key, "p1")); w.Engine.RebaselineInvariants();
            w.Engine.Act(new PlayTrainerAction("p1", user.InstanceId));
            Assert.True(w.S.PendingChoice == null, "no question"); Assert.True(p1.Hand.Any(c => Name(w, c) == "Kit"), "the only card is taken"); Assert.Equal(0, p1.Deck.Count, "deck empty");
        });
        Test("LookAtDeck take: the rest can go to the bottom instead, and bad shapes are refused at load", () =>
        {
            string Load(string effect)
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, "{ \"setId\": \"q\", \"setVersion\": 1, \"cards\": [ { \"id\": \"Q\", \"name\": \"Q\", \"cardType\": \"trainer\", \"trainer\": { \"kind\": \"supporter\", \"effects\": [ " + effect + " ], \"text\": {} } } ] }");
                try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
            }
            Assert.True(Load("{ \"type\": \"LookAtDeck\", \"target\": \"self\", \"count\": 3, \"take\": 1, \"destination\": \"hand\", \"remainder\": \"bottom\" }") == "", "bottom loads");
            Assert.True(Load("{ \"type\": \"LookAtDeck\", \"target\": \"self\", \"count\": 3, \"take\": 0, \"destination\": \"hand\" }") != "", "take 0 refused");
            Assert.True(Load("{ \"type\": \"LookAtDeck\", \"target\": \"self\", \"count\": 3, \"take\": 1 }") != "", "no destination refused");
            Assert.True(Load("{ \"type\": \"LookAtDeck\", \"target\": \"self\", \"count\": 3, \"remainder\": \"shuffle\" }") != "", "shuffle without take refused");
            Assert.True(Load("{ \"type\": \"LookAtDeck\", \"target\": \"self\", \"count\": 3, \"take\": 1, \"destination\": \"hand\", \"filter\": { \"name\": \"Kit\" } }") != "", "take with filter refused");
        });
    }
}
