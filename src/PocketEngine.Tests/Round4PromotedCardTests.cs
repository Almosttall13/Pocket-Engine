using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The cards promoted in the Round 4 review: each PLAYED as its real file, like the C1 set in <see cref="C1PromotedCardTests"/>. Every attack is used against a
/// 2000-HP Dummy with Energy to pay it (the engine must not fault, a pending decision is answered, and a plain-number attack does exactly its printed damage); every Trainer is played from a hand with
/// Pokemon in play. What each card DOES is pinned row by row in <see cref="CardBehaviorTests"/>, which reads this list too. A batch adds its cards here in the same change that promotes them.
/// </summary>
public static class Round4PromotedCardTests
{
    internal static readonly (string Key, string Name, bool Trainer)[] Cards =
    {
        // step 4-0: the owner's priority card
        ("B1:B1-225", "Copycat", true),
        ("C1:C1-064", "Cosmog", false),
        // Additional cards that passed the review gate.
        ("A2:A2-006", "Yanma", false),
        ("A2:A2-018", "Vespiquen", false),
        ("A2:A2-051", "Magnemite", false),
        ("A2:A2-052", "Magneton", false),
        ("A2:A2-063", "Togepi", false),
        ("A2:A2-064", "Togetic", false),
        ("A2:A2-088", "Cranidos", false),
        ("A3:A3-038", "Alolan Sandshrew", false),
        ("A3:A3-099", "Rockruff", false),
        ("A4:A4-062", "Ducklett", false),
        ("A4:A4-103", "Larvitar", false),
        ("C1:C1-006", "Pinsir", false),
        ("C1:C1-007", "Combee", false),
        ("C1:C1-009", "Deerling", false),
        ("C1:C1-011", "Foongus", false),
        ("C1:C1-017", "Charmeleon", false),
        ("C1:C1-020", "Salandit", false),
        ("C1:C1-021", "Salazzle", false),
        ("C1:C1-026", "Charcadet", false),
        ("C1:C1-030", "Wartortle", false),
        ("C1:C1-032", "Seel", false),
        ("C1:C1-034", "Shellder", false),
        ("C1:C1-036", "Jynx", false),
        ("C1:C1-044", "Voltorb", false),
        ("C1:C1-046", "Stunfisk", false),
        ("C1:C1-053", "Abra", false),
        ("C1:C1-054", "Kadabra", false),
        ("C1:C1-061", "Wobbuffet", false),
        ("C1:C1-065", "Cosmoem", false),
        ("C1:C1-069", "Rhyhorn", false),
        ("C1:C1-071", "Rhyperior", false),
        ("C1:C1-072", "Sudowoodo", false),
        ("C1:C1-073", "Paldean Wooper", false),
        ("C1:C1-077", "Barboach", false),
        ("C1:C1-079", "Rockruff", false),
        ("C1:C1-082", "Haunter", false),
        ("C1:C1-087", "Zorua", false),
        ("C1:C1-089", "Nickit", false),
        ("C1:C1-090", "Thievul", false),
        ("C1:C1-093", "Ferroseed", false),
        ("C1:C1-094", "Ferrothorn", false),
        ("C1:C1-096", "Meltan", false),
        ("C1:C1-098", "Dratini", false),
        ("C1:C1-099", "Dragonair", false),
        ("C1:C1-103", "Pidgeotto", false),
        ("C1:C1-105", "Spearow", false),
        ("C1:C1-106", "Fearow", false),
        ("C1:C1-109", "Porygon2", false),
        ("C1:C1-113", "Bidoof", false),
        ("C1:C1-114", "Bibarel", false),
        ("C1:C1-117", "Stufful", false),
    };


    private static World Table() => NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));
    private static void Settle(World w)
    {
        for (int i = 0; i < 20 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First());
    }

    public static void RegisterAll()
    {
        Test("promoted Round 4 cards: the names in this list are the cards at those keys", () =>
        {
            foreach (var (key, name, _) in Cards) Assert.Equal(name, TestData.All.Get(key).Name, key);
        });

        Test("promoted Round 4 cards: every attack of every Pokemon can be used, and a plain-number attack does exactly its printed damage", () =>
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

        Test("promoted Round 4 cards: every Trainer can be played from a hand with Pokemon in play, or is refused as unplayable - never a fault", () =>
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
