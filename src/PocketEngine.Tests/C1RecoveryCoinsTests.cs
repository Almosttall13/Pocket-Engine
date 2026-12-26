using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>`ApplyStatus` with `recoveryCoins` (Jigglypuff's Soothing Lullaby: the opponent flips 2 coins for the Asleep and is still Asleep if either is tails).</summary>
public static class C1RecoveryCoinsTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
    /// <summary>p1 puts the foe to sleep with `attack`; the Checkup that follows is given `coins`. Returns whether the foe is still Asleep and how many coins were flipped by the Checkup.</summary>
    private static (bool asleep, int flipped, CardInstance foe) Sleep(string attack, params bool[] coins)
    {
        var w = Table();
        w.S.Player("p1").Active = new CardInstance(w.Db.All().First(d => d.Name == "Lullaby Singer").Key, "p1");
        var foe = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, "p2");
        w.S.Player("p2").Active = foe;
        w.Engine.RebaselineInvariants();
        foreach (var c in coins) ((ScriptedRng)w.Rng).Coins.Enqueue(c);
        int before = ((ScriptedRng)w.Rng).ChanceCalls;
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction("p1", attack));
        return (foe.StatusConditions.Contains(StatusCondition.Asleep), ((ScriptedRng)w.Rng).ChanceCalls - before, foe);
    }

    public static void RegisterAll()
    {
        Test("recoveryCoins: two coins, both heads wakes the Pokemon", () => { var r = Sleep("lullaby", true, true); Assert.True(!r.asleep, "woke"); Assert.Equal(2, r.flipped, "two coins"); });
        Test("recoveryCoins: a tails on either coin keeps it Asleep, and both coins are still flipped", () =>
        {
            var a = Sleep("lullaby", true, false); Assert.True(a.asleep, "second tails"); Assert.Equal(2, a.flipped, "two coins");
            var b = Sleep("lullaby", false, true); Assert.True(b.asleep, "first tails"); Assert.Equal(2, b.flipped, "two coins even after a tails");
        });
        Test("recoveryCoins: without it Asleep keeps its single coin", () =>
        {
            var a = Sleep("nap", false); Assert.True(a.asleep, "tails"); Assert.Equal(1, a.flipped, "one coin");
            var b = Sleep("nap", true); Assert.True(!b.asleep, "heads"); 
        });
        Test("recovery flips: every coin is reported before the Pokemon wakes, for either player's Pokemon and to both players", () =>
        {
            foreach (var (owner, coins) in new[] { ("p1", new[] { true, true }), ("p2", new[] { true, false }), ("p2", new[] { false, false }) })
            {
                var w = Table();
                foreach (var p in new[] { "p1", "p2" }) w.S.Player(p).Active = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, p);
                var sleeper = w.S.Player(owner).Active!;
                sleeper.StatusConditions.Add(StatusCondition.Asleep); sleeper.AsleepRecoveryCoins = 2;
                w.Engine.RebaselineInvariants();
                foreach (var c in coins) ((ScriptedRng)w.Rng).Coins.Enqueue(c);
                w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                w.Engine.Act(new EndTurnAction("p1"));
                bool woke = coins.All(c => c);
                Assert.Equal(woke, !sleeper.StatusConditions.Contains(StatusCondition.Asleep), "asleep");
                foreach (var viewer in new[] { "p1", "p2" })
                {
                    var seen = w.Events.GetLogFor(viewer).Select(e => e.Data).ToList();
                    int at = seen.FindIndex(e => e is RecoveryCoinsFlipped);
                    var flip = (RecoveryCoinsFlipped)seen[at]!;
                    Assert.Equal((owner, sleeper.InstanceId, "asleep", woke), (flip.PlayerId, flip.InstanceId, flip.Status, flip.Recovered), "the flip");
                    Assert.True(flip.Results.SequenceEqual(coins), "each coin, in order");
                    Assert.Equal(woke ? 1 : 0, seen.Skip(at).Count(e => e is StatusCleared { Status: "asleep" }), "recovers after the flip");
                    Assert.Equal(1, seen.Count(e => e is RecoveryCoinsFlipped), "one flip event");
                }
            }
        });
        Test("recoveryCoins: survives save and load", () =>
        {
            var w = Table();
            w.S.Player("p1").Active = new CardInstance(w.Db.All().First(d => d.Name == "Lullaby Singer").Key, "p1");
            var foe = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, "p2");
            foe.StatusConditions.Add(StatusCondition.Asleep); foe.AsleepRecoveryCoins = 2;
            w.S.Player("p2").Active = foe; w.Engine.RebaselineInvariants();
            var w2 = Table(); w2.Engine.Load(w.Engine.Save());
            Assert.Equal(2, w2.S.Player("p2").Active!.AsleepRecoveryCoins, "kept");
        });
        Test("recoveryCoins: refused for another condition or a bad count", () =>
        {
            foreach (var bad in new[] { "\"status\": \"burned\", \"recoveryCoins\": 2", "\"status\": \"asleep\", \"recoveryCoins\": 1" })
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, "{ \"setId\": \"q\", \"setVersion\": 1, \"cards\": [ { \"id\": \"Q\", \"name\": \"Q\", \"cardType\": \"pokemon\", \"pokemon\": { \"stage\": \"basic\", \"hp\": 60, \"types\": [\"fire\"], \"retreatCost\": 1, \"abilities\": [], \"attacks\": [ { \"id\": \"a\", \"name\": { \"en\": \"A\" }, \"cost\": [], \"damage\": 0, \"effects\": [ { \"type\": \"ApplyStatus\", \"target\": \"activeOpponent\", " + bad + " } ], \"text\": {} } ] } } ] }");
                string err = ""; try { new CardDatabase().LoadSetFile(path); } catch (Exception ex) { err = ex.Message; } finally { File.Delete(path); }
                Assert.True(err != "", "refused: " + bad);
            }
        });
    }
}
