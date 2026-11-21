using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>A search `filter` whose value is a list of names (Poke Mart Guy), and the `evolvesFrom` key (Eevee's Signs of Evolution).</summary>
public static class C1SearchFilterTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
    private static string[] Search(string playerCard, string deckNames, string how)
    {
        var w = Table(); var p1 = w.S.Player("p1");
        w.S.Player("p2").Active = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, "p2");
        p1.Hand.Clear(); p1.Deck.Clear();
        foreach (var name in deckNames.Split(',')) p1.Deck.Add(new CardInstance(w.Db.All().First(d => d.Name == name.Trim()).Key, "p1"));
        var user = new CardInstance(w.Db.All().First(d => d.Name == playerCard).Key, "p1");
        if (how == "attack") p1.Active = user; else { p1.Active = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, "p1"); p1.Hand.Add(user); }
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        if (how == "attack") w.Engine.Act(new AttackAction("p1", "signs")); else w.Engine.Act(new PlayTrainerAction("p1", user.InstanceId));
        return p1.Hand.Select(c => w.Db.Get(c.DefinitionKey).Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }

    public static void RegisterAll()
    {
        Test("filter list: \"2 random cards from among Super Potion, Max Repel and Full Heal\" takes two of the listed names and nothing else", () =>
        {
            var hand = Search("Mart Guy", "Super Potion, Max Repel, Full Heal, Plain Stadium, Plain Stadium, Kit", "trainer");
            Assert.Equal(2, hand.Length, "two cards"); Assert.True(hand.All(n => n is "Super Potion" or "Max Repel" or "Full Heal"), "all from the list: " + string.Join(",", hand));
            Assert.Equal(2, hand.Distinct().Count(), "two different cards (each name is in the deck once)");
        });
        Test("filter list: with fewer matches than asked it takes what there is", () =>
        {
            var hand = Search("Mart Guy", "Full Heal, Plain Stadium, Kit", "trainer");
            Assert.True(hand.SequenceEqual(new[] { "Full Heal" }), "only the Full Heal: " + string.Join(",", hand));
        });
        Test("evolvesFrom: a random card that evolves from the named Pokemon", () =>
        {
            for (int i = 0; i < 8; i++)
            {
                var hand = Search("Kit Seeker", "Kit, Pup, Pup Evo, Kit Fire, Kit Water, Plain Stadium", "attack");
                Assert.Equal(1, hand.Length, "one card"); Assert.True(hand[0] is "Kit Fire" or "Kit Water", "an evolution of Kit, not Pup's or the Basic: " + hand[0]);
            }
        });
        Test("filter list: bad shapes are refused at load, and a list is saved back as a list", () =>
        {
            string Load(string filter)
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, "{ \"setId\": \"q\", \"setVersion\": 1, \"cards\": [ { \"id\": \"Q\", \"name\": \"Q\", \"cardType\": \"trainer\", \"trainer\": { \"kind\": \"item\", \"effects\": [ { \"type\": \"SearchRandom\", \"filter\": " + filter + ", \"count\": 1, \"destination\": \"hand\" } ], \"text\": {} } } ] }");
                try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
            }
            Assert.True(Load("{ \"name\": [\"A\", \"B\"] }") == "", "a list of names loads");
            Assert.True(Load("{ \"name\": [] }") != "", "an empty list is refused");
            Assert.True(Load("{ \"name\": [1] }") != "", "a list of non-strings is refused");
            Assert.True(Load("{ \"cardType\": [\"item\", \"nothing\"] }") != "", "each listed value is checked against the vocabulary");
            Assert.True(Load("{ \"cardType\": [\"item\", \"supporter\"] }") == "", "a list of cardTypes loads");
            var back = System.Text.Json.JsonSerializer.Serialize(new EffectData { Type = "SearchRandom", Filter = new() { ["name"] = "A|B" } });
            Assert.True(back.Contains("[\"A\",\"B\"]"), "written as a list: " + back);
        });
    }
}
