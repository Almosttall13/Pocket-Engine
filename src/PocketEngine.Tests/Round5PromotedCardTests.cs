using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>The remaining coin/choice, Weakness and Tier D prints reviewed on 2026-11-24.</summary>
public static class Round5PromotedCardTests
{
    public static readonly (string Key, string Name, bool Trainer)[] Cards =
    {
        ("A3:A3-148", "Acerola", true),
        ("A4:A4-161", "Hiker", true),
        ("A4a:A4a-071", "Morty", true),
        ("B1:B1-025", "Grookey", false),
        ("B1:B1-026", "Thwackey", false),
        ("B1:B1-027", "Rillaboom", false),
        ("B1:B1-124", "Hitmonchan ex", false),
        ("B1:B1-150", "Absol", false),
        ("B1a:B1a-051", "Steelix", false),
        ("B1a:B1a-052", "Mega Steelix ex", false),
        ("B2:B2-001", "Ledyba", false),
        ("B2:B2-002", "Ledian", false),
        ("B2a:B2a-086", "Electric Generator", true),
        ("B3:B3-151", "Cheren", true),
        ("B3:B3-155", "Bounded Field", true),
        ("B4:B4-032", "Staryu", false),
        ("B4:B4-033", "Starmie", false),
        ("B4B:B4B-199", "Electric Generator", true),
        ("B4B:B4B-230", "Bounded Field", true),
        ("B4B:B4B-365", "Electric Generator", true),
        ("B4B:B4B-396", "Bounded Field", true),
        ("P-A:P-A-095", "Chinchou", false),
    };

    public static void RegisterAll()
    {
        Test("promoted Round 5 cards: every reviewed print is released", () =>
        {
            foreach (var (key, name, _) in Cards)
                Assert.Equal(name, TestData.Released.Get(key).Name, key);
        });

        Test("promoted Round 5 cards: Hitmonchan ex and Mega Steelix ex award their printed Knock Out points", () =>
        {
            foreach (var (key, points) in new[] { ("B1:B1-124", 2), ("B1a:B1a-052", 3) })
            {
                var w = NewWorld(); w.Put("p1", "Striker", "active");
                var foe = Real(w, "p2", key, "active"); w.Put("p2", "Fire", "bench");
                foe.Damage = w.Db.Get(key).Pokemon!.Hp - 10;
                w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                P1Attacks(w, "hit");
                Assert.Equal(points, w.P1.Points, key);
                Assert.True(w.P2.Discard.Any(c => c.InstanceId == foe.InstanceId), "the exact print was Knocked Out");
            }
        });
    }
}
