using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The 41 cards the six C1 pre-constructed decks need (the set promoted together, reviewed by DJP), each PLAYED as its real file. Every attack of every Pokemon is used against a 2000-HP Dummy
/// with Energy to pay it and a Bench on both sides: the engine must not fault, any pending decision is answered, and an attack that is only a printed number does exactly that damage.
/// Every Trainer is played from a hand with Pokemon in play; it either resolves or the engine says it cannot be played here (never a fault). The mechanics themselves are pinned in
/// C1CardPlayTests, C1EvolveFromHandTests and the A1-B3 tests that cover the encodings these cards share. Names are listed so the review gate can see each card is exercised.
/// </summary>
public static class C1PromotedCardTests
{
    internal static readonly (string Key, string Name, bool Trainer)[] Cards =
    {
            ("A2:A2-017", "Combee", false),
            ("A2:A2-147", "Giant Cape", true),
            ("A3:A3-144", "Rare Candy", true),
            ("A3:A3-155", "Lillie", true),
            ("A4:A4-119", "Tyranitar", false),
            ("A4a:A4a-020", "Suicune ex", false),
            ("B1:B1-223", "May", true),
            ("B1:B1-226", "Lisia", true),
            ("B1a:B1a-055", "Ditto", false),
            ("B1a:B1a-067", "Quick-Grow Extract", true),
            ("B3:B3-154", "Arena of Antiquity", true),
            ("B3B:B3B-035", "Flutter Mane", false),
            ("B4:B4-074", "Wynaut", false),
            ("B4:B4-153", "Wally", true),
            ("C1:C1-008", "Vespiquen", false),
            ("C1:C1-014", "Cutiefly", false),
            ("C1:C1-015", "Ribombee", false),
            ("C1:C1-022", "Scorbunny", false),
            ("C1:C1-023", "Raboot", false),
            ("C1:C1-040", "Froakie", false),
            ("C1:C1-041", "Frogadier", false),
            ("C1:C1-042", "Mega Greninja ex", false),
            ("C1:C1-043", "Pikachu ex", false),
            ("C1:C1-047", "Zeraora", false),
            ("C1:C1-048", "Pawmi", false),
            ("C1:C1-049", "Pawmo", false),
            ("C1:C1-050", "Pawmot", false),
            ("C1:C1-056", "Mega Mewtwo X ex", false),
            ("C1:C1-057", "Mew ex", false),
            ("C1:C1-058", "Marill", false),
            ("C1:C1-059", "Azumarill", false),
            ("C1:C1-062", "Deoxys", false),
            ("C1:C1-075", "Larvitar", false),
            ("C1:C1-076", "Pupitar", false),
            ("C1:C1-085", "Mega Tyranitar ex", false),
            ("C1:C1-115", "Buneary", false),
            ("C1:C1-116", "Lopunny", false),
            ("C1:C1-119", "Sweet Honey", true),
            ("C1:C1-123", "Eviolite", true),
            ("C1:C1-124", "Light Ball", true),
            ("C1:C1-127", "Serena's Choice", true)
    };

    private static World Table() => NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));
    private static void Settle(World w)
    {
        for (int i = 0; i < 20 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First());
    }

    public static void RegisterAll()
    {
        Test("promoted C1 set: the names in this list are the cards at those keys", () =>
        {
            foreach (var (key, name, _) in Cards) Assert.Equal(name, TestData.All.Get(key).Name, key);
            Assert.Equal(41, Cards.Length, "the 41 cards");
        });

        Test("promoted C1 set: every attack of every Pokemon can be used, and a plain-number attack does exactly its printed damage", () =>
        {
            int used = 0;
            foreach (var (key, name, trainer) in Cards.Where(c => !c.Trainer))
            {
                var def = TestData.All.Get(key);
                foreach (var attack in def.Pokemon!.Attacks)
                {
                    var w = Table();
                    var types = attack.Cost.Select(t => t == "colorless" ? "grass" : t).Concat(new[] { "grass", "grass", "grass" }).ToList();
                    Real(w, "p1", key, "active", attack.Cost.Select(t => t == "colorless" ? "grass" : t).Concat(types.Where(t => !attack.Cost.Contains(t)).Distinct()).Concat(attack.Cost.Where(t => t != "colorless").Distinct()).Concat(new[] { "grass", "grass" }).ToArray());
                    Real(w, "p1", "t:Dummy", "bench");
                    var foe = Real(w, "p2", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "bench");
                    w.Engine.RebaselineInvariants();
                    w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                    try { w.Engine.Act(new AttackAction("p1", attack.Id)); }
                    catch (RuleViolation ex) { throw new Exception($"{name}: {attack.Id} was refused with Energy to pay it: {ex.Message}"); }
                    Settle(w); used++;
                    if (attack.Damage is { } dmg && (attack.Effects == null || attack.Effects.Count == 0))
                        Assert.Equal(dmg, foe.Damage, $"{name}: {attack.Id} is a printed number");
                }
            }
            Assert.Equal(Cards.Where(c => !c.Trainer).Sum(c => TestData.All.Get(c.Key).Pokemon!.Attacks.Count), used, "every attack was used");
        });

        Test("promoted C1 set: every Trainer can be played from a hand with Pokemon in play, or is refused as unplayable - never a fault", () =>
        {
            foreach (var (key, name, trainer) in Cards.Where(c => c.Trainer))
            {
                var w = Table();
                var mon = Real(w, "p1", "t:Dummy", "active"); Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "bench");
                for (int i = 0; i < 3; i++) Real(w, "p1", "t:Dummy", "deck");
                var card = Real(w, "p1", key, "hand");
                w.Engine.RebaselineInvariants();
                w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                try { w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId)); Settle(w); }
                catch (RuleViolation) { } // nothing for it to do here (Tools need a legal host elsewhere, Stadiums etc. go through other actions): refused cleanly
            }
        });
    }
}
