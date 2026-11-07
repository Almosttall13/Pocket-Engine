using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;

namespace PocketEngine.Tests;

/// <summary>
/// The cards the review sheet corrected against the reference dataset (see docs/reviewing-cards.md), played through the real engine:
/// each one behaved differently from its printed text before the fix.
/// </summary>
public static class ReviewFixTests
{
    private static void Play(World w, CardInstance c) => w.Engine.Act(new PlayTrainerAction("p1", c.InstanceId));

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Big Malasada: heals 10 and removes ONE Special Condition, chosen at random - the other stays", () =>
        {
            var removed = new List<StatusCondition>();
            foreach (var pick in new[] { 0, 1 })
            {
                var w = NewWorld();
                var mon = w.Put("p1", "Water", "active"); w.Put("p2", "Fire", "active");
                mon.Damage = 30;
                mon.StatusConditions.Add(StatusCondition.Poisoned); mon.StatusConditions.Add(StatusCondition.Burned);
                var before = mon.StatusConditions.ToList();
                w.Rng.Ints.Enqueue(pick);
                Play(w, Real(w, "p1", "Big Malasada", "hand"));
                Check.Eq(20, mon.Damage, "healed 10");
                Check.Eq(1, mon.StatusConditions.Count, "one condition is gone, one stays");
                removed.Add(before.Single(s => !mon.StatusConditions.Contains(s)));
            }
            Check.True(removed[0] != removed[1], "the random pick decides which one goes");
        });

        yield return ("Big Malasada with no Special Condition still heals 10, and removing 'a random one' from nothing is not an error", () =>
        {
            var w = NewWorld();
            var mon = w.Put("p1", "Water", "active"); w.Put("p2", "Fire", "active"); mon.Damage = 10;
            Play(w, Real(w, "p1", "Big Malasada", "hand"));
            Check.Eq(0, mon.Damage); Check.Eq(0, mon.StatusConditions.Count);
        });

        yield return ("Vaporeon Wash Out: moves Water Energy from a Benched Water Pokemon to the Active Pokemon only when that one is Water too", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "A1a:A1a-019", "bench");
            var vaporeon = w.P1.Bench[0];
            var active = w.Put("p1", "Water", "active");
            var donor = w.Put("p1", "Water", "bench", "water");
            w.Put("p2", "Fire", "active");
            w.Engine.Act(new UseAbilityAction("p1", vaporeon.InstanceId, "wash-out"));
            Check.Eq(1, active.AttachedEnergy.Count); Check.Eq(0, donor.AttachedEnergy.Count);

            var w2 = NewWorld();
            Real(w2, "p1", "A1a:A1a-019", "bench");
            var vap2 = w2.P1.Bench[0];
            var fire = w2.Put("p1", "Fire", "active");
            var donor2 = w2.Put("p1", "Water", "bench", "water");
            w2.Put("p2", "Fire", "active");
            Check.Throws<RuleViolation>(() => w2.Engine.Act(new UseAbilityAction("p1", vap2.InstanceId, "wash-out")));
            Check.Eq(0, fire.AttachedEnergy.Count); Check.Eq(1, donor2.AttachedEnergy.Count);
        });
    }
}
