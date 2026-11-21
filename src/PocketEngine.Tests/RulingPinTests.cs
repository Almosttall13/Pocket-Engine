using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Rulings the team made on 2026-11-02 (docs/Game-Rules.md), each pinned so a later change cannot undo them silently:
///  - two Jumping Coaches (Raboot) in play: their extra coins ADD UP;
///  - Asleep applied any other way after a Soothing Lullaby (Jigglypuff) does NOT keep the two-coin recovery; a new Lullaby sets two coins again.
/// </summary>
public static class RulingPinTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
    private static CardInstance Place(World w, string owner, string name, bool bench = false)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, owner);
        if (bench) w.S.Player(owner).Bench.Add(c); else w.S.Player(owner).Active = c;
        w.Engine.RebaselineInvariants();
        return c;
    }

    private static (int coins, int damage) RabbitJumping(int coaches)
    {
        var w = Table();
        Place(w, "p1", "Rabbit Hopper"); var foe = Place(w, "p2", "Plain Target");
        for (int i = 0; i < coaches; i++) Place(w, "p1", "Jumping Coach", bench: true);
        for (int i = 0; i < 20; i++) ((ScriptedRng)w.Rng).Coins.Enqueue(true);
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction("p1", "jump"));
        return (w.Log("CoinsFlipped").Sum(e => ((CoinsFlipped)e.Data!).Coins), foe.Damage);
    }

    /// <summary>The foe starts Asleep with `before` recovery coins; p1 uses `attack`; the Checkup that follows is given all-heads. Returns the recovery coins the foe carries right after the attack and the coins the Checkup flipped.</summary>
    private static (int stored, int flipped) SleepAgain(int before, string attack)
    {
        var w = Table();
        Place(w, "p1", "Lullaby Singer"); var foe = Place(w, "p2", "Plain Target");
        foe.StatusConditions.Add(StatusCondition.Asleep); foe.AsleepRecoveryCoins = before;
        w.Engine.RebaselineInvariants();
        for (int i = 0; i < 6; i++) ((ScriptedRng)w.Rng).Coins.Enqueue(true);
        int chanceBefore = ((ScriptedRng)w.Rng).ChanceCalls;
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        // Read the stored value between the attack and the Checkup: the Checkup clears it when the Pokemon wakes.
        int stored = -1;
        using var sub = w.Events.On("StatusApplied", _ => { if (stored < 0) stored = foe.AsleepRecoveryCoins; });
        w.Engine.Act(new AttackAction("p1", attack));
        return (stored, ((ScriptedRng)w.Rng).ChanceCalls - chanceBefore);
    }

    public static void RegisterAll()
    {
        Test("ruling: two Jumping Coaches add up - 1 + 3 + 3 coins for Rabbit Jumping", () =>
        {
            Assert.Equal((1, 10), RabbitJumping(0), "no Coach");
            Assert.Equal((4, 40), RabbitJumping(1), "one Coach");
            Assert.Equal((7, 70), RabbitJumping(2), "two Coaches: the extra coins add up");
        });
        Test("ruling: Asleep applied any other way replaces a Lullaby's two-coin recovery with the usual one coin", () =>
        {
            var r = SleepAgain(before: 2, attack: "nap");
            Assert.Equal(0, r.stored, "the extra coins are gone (0 = the usual one coin)"); Assert.Equal(1, r.flipped, "the Checkup flips one coin");
        });
        Test("ruling: a new Lullaby sets the two-coin recovery again, whatever the Pokemon had before", () =>
        {
            var r = SleepAgain(before: 0, attack: "lullaby");
            Assert.Equal(2, r.stored, "two coins stored"); Assert.Equal(2, r.flipped, "the Checkup flips two coins");
        });
    }
}
