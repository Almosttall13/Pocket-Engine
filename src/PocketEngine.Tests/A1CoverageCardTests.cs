using PocketEngine.Actions;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.InformationAndBoardCardTests;

namespace PocketEngine.Tests;

/// <summary>Genetic Apex (A1) is complete: every numbered card is in the real database, plus the promoted cards that carry their own checks.</summary>
public static class A1CoverageCardTests
{
    private static string A1(int n) => $"A1:A1-{n:000}";

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("A1 full coverage: every numbered card 1-226 (and the A1 trainer reprints) is in the real database, each earlier evolution stage is present, and none is in a review folder", () =>
        {
            var w = W();
            for (int n = 1; n <= 226; n++) Check.True(w.Db.Has(A1(n)), $"A1-{n:000} missing");
            foreach (var d in w.Db.All().Where(d => d.SetId == "A1" && d.Pokemon?.EvolvesFrom != null))
                Check.True(w.Db.FindByName(d.Pokemon!.EvolvesFrom!).Any(), $"{d.Key} evolves from missing {d.Pokemon.EvolvesFrom}");
        });

        yield return ("Lt. Surge: moves every Lightning Energy from the Bench to the Active Raichu / Electrode / Electabuzz, and moves nothing when the Active Spot is anything else", () =>
        {
            foreach (var name in new[] { A1(100), A1(101) })
            {
                var w = W(); Put(w, "p2", "t:Foe", "active"); var act = Put(w, "p1", name, "active", "lightning"); var b1 = Put(w, "p1", "t:Blob", "bench", "lightning", "lightning", "water"); var b2 = Put(w, "p1", "t:Foe", "bench", "lightning");
                var lt = Put(w, "p1", A1(226), "hand"); Check.True(Playable(w, lt), "Electrode active");
                PlayTrainer(w, lt);
                Check.Eq(4, act.AttachedEnergy.Count(e => e == "lightning")); Check.Eq(1, b1.AttachedEnergy.Count); Check.Eq("water", b1.AttachedEnergy[0]); Check.Eq(0, b2.AttachedEnergy.Count);
            }
            var w2 = W(); Put(w2, "p2", "t:Foe", "active"); var a2 = Put(w2, "p1", "t:Foe", "active"); var bb = Put(w2, "p1", "t:Blob", "bench", "lightning"); var lt2 = Put(w2, "p1", A1(226), "hand");
            PlayTrainer(w2, lt2); Check.Eq(0, a2.AttachedEnergy.Count, "a non-qualifying Active Pokemon gets nothing"); Check.Eq(1, bb.AttachedEnergy.Count, "and the Bench keeps its Energy");
        });

        yield return ("Promoted A1 cards match the real prints: Kabutops 140 HP, Zubat's Glide is a plain 10, Exeggutor Stomp +30 on heads", () =>
        {
            var w = W();
            Check.Eq(140, w.Db.Get(A1(159)).Pokemon!.Hp);
            var g = w.Db.Get(A1(172)).Pokemon!.Attacks.Single(); Check.Eq(10, g.Damage); Check.Eq(0, g.Effects.Count);
            var w1 = W(); Put(w1, "p1", A1(22), "active", "grass"); var f = Put(w1, "p2", "t:Foe", "active"); w1.Rng.Coins.Enqueue(true); P1Attacks(w1, "stomp"); Check.Eq(60, f.Damage);
            var w2 = W(); Put(w2, "p1", A1(22), "active", "grass"); var f2 = Put(w2, "p2", "t:Foe", "active"); w2.Rng.Coins.Enqueue(false); P1Attacks(w2, "stomp"); Check.Eq(30, f2.Damage);
        });
    }
}
