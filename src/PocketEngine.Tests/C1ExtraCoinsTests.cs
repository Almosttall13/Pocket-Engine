using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>`CoinModifier` (Raboot's Jumping Coach: flip 3 more coins for the Rabbit Jumping attack used by your Pokemon).</summary>
public static class C1ExtraCoinsTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
    private static CardInstance Place(World w, string owner, string name, bool bench = false)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, owner);
        if (bench) w.S.Player(owner).Bench.Add(c); else w.S.Player(owner).Active = c;
        w.Engine.RebaselineInvariants();
        return c;
    }
    /// <summary>The coins flipped and the damage dealt when p1 uses `attack`, every coin heads.</summary>
    private static (int coins, int damage) Use(string attack, bool coachOnMine, bool coachOnTheirs = false)
    {
        var w = Table();
        Place(w, "p1", "Rabbit Hopper"); var foe = Place(w, "p2", "Plain Target");
        if (coachOnMine) Place(w, "p1", "Jumping Coach", bench: true);
        if (coachOnTheirs) Place(w, "p2", "Jumping Coach", bench: true);
        for (int i = 0; i < 12; i++) ((ScriptedRng)w.Rng).Coins.Enqueue(true);
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction("p1", attack));
        return (w.Log("CoinsFlipped").Sum(e => ((CoinsFlipped)e.Data!).Coins), foe.Damage);
    }

    public static void RegisterAll()
    {
        Test("CoinModifier: Jumping Coach adds 3 coins to Rabbit Jumping", () =>
        {
            Assert.Equal((1, 10), Use("jump", false), "no Coach: one coin");
            Assert.Equal((4, 40), Use("jump", true), "a Coach on the Bench: four coins");
        });
        Test("CoinModifier: other attacks, and the opponent's Coach, change nothing", () =>
        {
            Assert.Equal((1, 10), Use("other", true), "a different attack");
            Assert.Equal((1, 10), Use("jump", false, coachOnTheirs: true), "the opponent's Coach is not yours");
        });
        Test("CoinModifier: refused at load without an attack name or a whole amount", () =>
        {
            foreach (var bad in new[] { """{ "type": "CoinModifier", "amount": 3, "binding": "team" }""", """{ "type": "CoinModifier", "attack": "A", "amount": 0, "binding": "team" }""" })
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, "{ \"setId\": \"q\", \"setVersion\": 1, \"cards\": [ { \"id\": \"Q\", \"name\": \"Q\", \"cardType\": \"pokemon\", \"pokemon\": { \"stage\": \"basic\", \"hp\": 60, \"types\": [\"fire\"], \"retreatCost\": 1, \"attacks\": [], \"abilities\": [ { \"id\": \"a\", \"name\": { \"en\": \"A\" }, \"usage\": \"passive\", \"effects\": [ " + bad + " ] } ] } } ] }");
                string err = ""; try { new CardDatabase().LoadSetFile(path); } catch (Exception ex) { err = ex.Message; } finally { File.Delete(path); }
                Assert.True(err != "", "refused: " + bad);
            }
        });
    }
}
