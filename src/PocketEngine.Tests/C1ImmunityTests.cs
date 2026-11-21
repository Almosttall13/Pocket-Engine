using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Special Condition immunity (Zangoose "can't be affected by any Special Conditions", Hoothoot-style "can't be Asleep"): the `specialCondition` denial.</summary>
public static class C1ImmunityTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
    private static CardInstance Place(World w, string owner, string name)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, owner);
        w.S.Player(owner).Active = c;
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static void Cast(World w, string attack)
    {
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction("p1", attack));
    }

    public static void RegisterAll()
    {
        Test("specialCondition denial: an immune Pokemon is not affected by any Special Condition", () =>
        {
            var w = Table(); Place(w, "p1", "Status Caster"); var foe = Place(w, "p2", "Immune Mon");
            Cast(w, "sleep");
            Assert.True(foe.StatusConditions.Count == 0, "Asleep did not land");
        });

        Test("specialCondition denial: Poison is refused too, and a plain Pokemon is still affected", () =>
        {
            var w = Table(); Place(w, "p1", "Status Caster"); var foe = Place(w, "p2", "Immune Mon");
            Cast(w, "poison");
            Assert.True(foe.StatusConditions.Count == 0, "Poisoned did not land");
            var w2 = Table(); Place(w2, "p1", "Status Caster"); var plain = Place(w2, "p2", "Plain Target");
            Cast(w2, "poison");
            Assert.True(plain.StatusConditions.Contains(StatusCondition.Poisoned), "a Pokemon without the denial is poisoned");
        });

        Test("specialCondition denial: a refused exclusive condition does not remove the one already there", () =>
        {
            var w = Table(); Place(w, "p1", "Status Caster"); var foe = Place(w, "p2", "Sleepless Mon");
            foe.StatusConditions.Add(StatusCondition.Confused);
            Cast(w, "sleep");
            Assert.True(foe.StatusConditions.Contains(StatusCondition.Confused), "Confused stays");
            Assert.True(!foe.StatusConditions.Contains(StatusCondition.Asleep), "Asleep refused");
        });

        Test("specialCondition denial with `statuses`: only the named condition is refused", () =>
        {
            var w = Table(); Place(w, "p1", "Status Caster"); var foe = Place(w, "p2", "Sleepless Mon");
            Cast(w, "sleep");
            Assert.True(!foe.StatusConditions.Contains(StatusCondition.Asleep), "can't be Asleep");
            var w2 = Table(); Place(w2, "p1", "Status Caster"); var foe2 = Place(w2, "p2", "Sleepless Mon");
            Cast(w2, "para");
            Assert.True(foe2.StatusConditions.Contains(StatusCondition.Paralyzed), "Paralyzed is not covered");
        });

        Test("specialCondition denial: a random pick never chooses a refused condition", () =>
        {
            for (int i = 0; i < 12; i++)
            {
                var w = Table(); Place(w, "p1", "Status Caster"); var foe = Place(w, "p2", "Sleepless Mon");
                Cast(w, "rand");
                Assert.True(foe.StatusConditions.Contains(StatusCondition.Poisoned) && !foe.StatusConditions.Contains(StatusCondition.Asleep), "only Poisoned was open");
            }
        });

        Test("specialCondition denial: survives save and load", () =>
        {
            var w = Table(); Place(w, "p1", "Status Caster"); Place(w, "p2", "Sleepless Mon");
            var saved = w.Engine.Save();
            var w2 = Table(); w2.Engine.Load(saved);
            var foe = w2.S.Player("p2").Active!;
            Cast(w2, "sleep");
            Assert.True(!foe.StatusConditions.Contains(StatusCondition.Asleep), "still immune after a load");
        });
    }
}
