using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The A3a and B3a cards promoted in Set Coverage - Round 3 (Phase 5), batch by batch: each PLAYED as its real file, like the C1 set in <see cref="C1PromotedCardTests"/>. Every attack is used against a
/// 2000-HP Dummy with Energy to pay it (the engine must not fault, a pending decision is answered, and a plain-number attack does exactly its printed damage); every Trainer is played from a hand with
/// Pokemon in play. What each card DOES is pinned row by row in <see cref="CardBehaviorTests"/>, which reads this list too. A batch adds its cards here in the same change that promotes them.
/// </summary>
public static class Round3PromotedCardTests
{
    internal static readonly (string Key, string Name, bool Trainer)[] Cards =
    {
        // batch 1: the cards the new engine pieces (G1-G11) unblocked
        ("A3a:A3a-042", "Nihilego", false),
        ("A3a:A3a-058", "Bewear", false),
        ("A3a:A3a-060", "Type: Null", false),
        ("A3a:A3a-061", "Silvally", false),
        ("A3a:A3a-063", "Beast Wall", true),
        ("A3a:A3a-068", "Looker", true),
        ("A3a:A3a-069", "Lusamine", true),
        ("B3a:B3a-055", "Raging Bolt", false),
        ("B3a:B3a-068", "Terapagos ex", false),
        // batch 2: the Ultra Beast, Ancient and Future cards the tag field and the Denial kinds unblocked
        ("A3a:A3a-030", "Baltoy", false),
        ("A3a:A3a-031", "Claydol", false),
        ("A3a:A3a-062", "Celesteela", false),
        ("A3a:A3a-066", "Beastite", true),
        ("B3a:B3a-026", "Flutter Mane ex", false),
        ("B3a:B3a-027", "Iron Valiant", false),
        ("B3a:B3a-069", "Ancient Booster Energy Capsule", true),
        ("B3a:B3a-070", "Future Booster Energy Capsule", true),
        ("B3a:B3a-073", "Professor Turo", true),
        // batch 3: the Lightning / Colorless lines, Buzzwole ex, and the three search and switch Trainers
        ("A3a:A3a-006", "Buzzwole ex", false),
        ("A3a:A3a-013", "Shinx", false),
        ("A3a:A3a-014", "Luxio", false),
        ("A3a:A3a-015", "Luxray", false),
        ("A3a:A3a-026", "Morelull", false),
        ("A3a:A3a-027", "Shiinotic", false),
        ("A3a:A3a-034", "Passimian", false),
        ("A3a:A3a-054", "Lillipup", false),
        ("A3a:A3a-055", "Herdier", false),
        ("A3a:A3a-056", "Stoutland", false),
        ("A3a:A3a-064", "Repel", true),
        ("A3a:A3a-067", "Gladion", true),
        ("B3a:B3a-071", "Juliana", true),
        // batch 4: the coin, status, Bench-damage and "can't" attacks of the first A3a lines
        ("A3a:A3a-003", "Rowlet", false),
        ("A3a:A3a-004", "Dartrix", false),
        ("A3a:A3a-005", "Decidueye", false),
        ("A3a:A3a-011", "Carvanha", false),
        ("A3a:A3a-012", "Sharpedo", false),
        ("A3a:A3a-016", "Blitzle", false),
        ("A3a:A3a-017", "Zebstrika", false),
        ("A3a:A3a-020", "Xurkitree", false),
        ("A3a:A3a-028", "Meditite", false),
        ("A3a:A3a-029", "Medicham", false),
        ("A3a:A3a-035", "Sandygast", false),
        ("A3a:A3a-036", "Palossand", false),
        ("A3a:A3a-044", "Poipole", false),
        ("A3a:A3a-045", "Naganadel", false),
        ("A3a:A3a-046", "Alolan Diglett", false),
        ("A3a:A3a-047", "Alolan Dugtrio ex", false),
        ("A3a:A3a-048", "Aron", false),
        ("A3a:A3a-049", "Lairon", false),
        ("A3a:A3a-050", "Aggron", false),
        ("A3a:A3a-053", "Stakataka", false),
    };

    private static World Table() => NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));
    private static void Settle(World w)
    {
        for (int i = 0; i < 20 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First());
    }

    public static void RegisterAll()
    {
        Test("promoted Round 3 cards: the names in this list are the cards at those keys", () =>
        {
            foreach (var (key, name, _) in Cards) Assert.Equal(name, TestData.All.Get(key).Name, key);
        });

        Test("promoted Round 3 cards: every attack of every Pokemon can be used, and a plain-number attack does exactly its printed damage", () =>
        {
            int used = 0;
            foreach (var (key, name, _) in Cards.Where(c => !c.Trainer))
            {
                foreach (var attack in TestData.All.Get(key).Pokemon!.Attacks)
                {
                    var w = Table();
                    var energy = attack.Cost.Select(t => t == "colorless" ? "grass" : t).Concat(new[] { "grass", "grass" }).ToArray();
                    Real(w, "p1", key, "active", energy); Real(w, "p1", "t:Dummy", "bench");
                    var foe = Real(w, "p2", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "bench");
                    w.Engine.RebaselineInvariants();
                    w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                    try { w.Engine.Act(new AttackAction("p1", attack.Id)); }
                    catch (RuleViolation ex) { throw new Exception($"{name}: {attack.Id} was refused with Energy to pay it: {ex.Message}"); }
                    Settle(w); used++;
                    if (attack.Damage is { } dmg && (attack.Effects == null || attack.Effects.Count == 0)) Assert.Equal(dmg, foe.Damage, $"{name}: {attack.Id} is a printed number");
                }
            }
            Assert.Equal(Cards.Where(c => !c.Trainer).Sum(c => TestData.All.Get(c.Key).Pokemon!.Attacks.Count), used, "every attack was used");
        });

        Test("promoted Round 3 cards: every Trainer can be played from a hand with Pokemon in play, or is refused as unplayable - never a fault", () =>
        {
            foreach (var (key, _, _) in Cards.Where(c => c.Trainer))
            {
                var w = Table();
                Real(w, "p1", "t:Dummy", "active"); Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "bench");
                for (int i = 0; i < 3; i++) Real(w, "p1", "t:Dummy", "deck");
                var card = Real(w, "p1", key, "hand");
                w.Engine.RebaselineInvariants();
                w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                try { w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId)); Settle(w); }
                catch (RuleViolation) { } // nothing for it to do here: refused cleanly
            }
        });
    }
}
