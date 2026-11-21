using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, G18: the Reaction event `toolAttached` (a Pokemon Tool was played onto the Pokemon). Steel Apron, played as its real file: the [M] Pokemon takes -10 from the opponent's
/// attacks, can't be affected by Special Conditions (both standing halves), and recovers from all of them the moment the Apron is attached (the new trigger).
/// </summary>
public static class TrainerSteelApronTests
{
    private const string Apron = "A4:A4-153";

    private static World Table() => new(db =>
    {
        LoadRealCards(db);
        var hit = new AttackDefinition { Id = "hit", Name = LocalizedText.FromPlainString("Hit"), Cost = new(), Damage = 50 };
        db.Add(World.Mon("Striker", "colorless", 100, new() { hit }));
        db.Add(World.Mon("Steelix", "metal", 100));
        db.Add(World.Mon("Fireling", "fire", 100));
    });

    /// <summary>p2's Active (`type` Pokemon, with the given conditions) gets the Apron played onto it by p2; returns the world and the Pokemon.</summary>
    private static (World w, CardInstance mon) Equip(string name, params StatusCondition[] conditions)
    {
        var w = Table();
        Real(w, "p1", "t:Striker", "active");
        var mon = Real(w, "p2", "t:" + name, "active");
        for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Striker", "deck"); Real(w, "p2", "t:Striker", "deck"); }
        foreach (var c in conditions) mon.StatusConditions.Add(c);
        var apron = Real(w, "p2", Apron, "hand");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p2"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction("p2", apron.InstanceId));
        return (w, mon);
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Steel Apron: attached to a [M] Pokemon it recovers from ALL its Special Conditions at once", () =>
        {
            var (w, mon) = Equip("Steelix", StatusCondition.Poisoned, StatusCondition.Burned, StatusCondition.Confused);
            Check.Eq(1, mon.AttachedTools.Count, "the Apron is attached");
            Check.Eq(0, mon.StatusConditions.Count, "every condition is gone");
            Check.Eq(1, w.Log("StatusRemoved").Count(), "told once");
        });

        yield return ("Steel Apron: attached to a Pokemon that is not [M] it recovers nothing (the conditions stay)", () =>
        {
            var (_, mon) = Equip("Fireling", StatusCondition.Poisoned);
            Check.Eq(1, mon.AttachedTools.Count, "attached");
            Check.True(mon.StatusConditions.Contains(StatusCondition.Poisoned), "still Poisoned");
        });

        yield return ("Steel Apron: a [M] Pokemon with no conditions: the trigger does nothing and tells nothing", () =>
        {
            var (w, mon) = Equip("Steelix");
            Check.Eq(1, mon.AttachedTools.Count, "attached"); Check.Eq(0, w.Log("StatusRemoved").Count(), "nothing was removed");
        });

        yield return ("Steel Apron: only the Pokemon the Apron is attached to recovers - the opponent's Poisoned Active is not cured", () =>
        {
            var w = Table();
            var foe = Real(w, "p1", "t:Steelix", "active"); foe.StatusConditions.Add(StatusCondition.Poisoned);
            var mine = Real(w, "p2", "t:Steelix", "active"); mine.StatusConditions.Add(StatusCondition.Burned);
            for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Striker", "deck"); Real(w, "p2", "t:Striker", "deck"); }
            var apron = Real(w, "p2", Apron, "hand");
            w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p2"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new PlayTrainerAction("p2", apron.InstanceId));
            Check.Eq(0, mine.StatusConditions.Count, "the Pokemon that got the Apron recovered");
            Check.True(foe.StatusConditions.Contains(StatusCondition.Poisoned), "the other side's [M] Pokemon is still Poisoned");
        });

        yield return ("Steel Apron: the standing halves still hold - [M] takes 10 less from an attack (a non-[M] Pokemon with the Apron does not)", () =>
        {
            int Damage(string name)
            {
                var (w, mon) = Equip(name);
                w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                w.Engine.Act(new AttackAction("p1", "hit"));
                return mon.Damage;
            }
            Check.Eq(40, Damage("Steelix"), "50 - 10"); Check.Eq(50, Damage("Fireling"), "the Apron only helps [M]");
        });
    }
}
