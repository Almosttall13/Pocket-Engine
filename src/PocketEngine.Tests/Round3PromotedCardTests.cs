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
        // batch 6: the first twenty B3a cards (Surskit to Sneasel lines, the Eevee evolutions)
        ("B3a:B3a-001", "Surskit", false),
        ("B3a:B3a-002", "Masquerain", false),
        ("B3a:B3a-006", "Psyduck", false),
        ("B3a:B3a-007", "Golduck", false),
        ("B3a:B3a-008", "Vaporeon", false),
        ("B3a:B3a-009", "Buizel", false),
        ("B3a:B3a-010", "Floatzel", false),
        ("B3a:B3a-011", "Snom", false),
        ("B3a:B3a-012", "Frosmoth", false),
        ("B3a:B3a-014", "Pawmi", false),
        ("B3a:B3a-015", "Pawmo", false),
        ("B3a:B3a-020", "Espeon", false),
        ("B3a:B3a-021", "Flittle", false),
        ("B3a:B3a-022", "Espathra", false),
        ("B3a:B3a-023", "Greavard", false),
        ("B3a:B3a-024", "Houndstone", false),
        ("B3a:B3a-037", "Umbreon", false),
        ("B3a:B3a-038", "Sneasel", false),
        ("B3a:B3a-039", "Weavile", false),
        ("B3a:B3a-056", "Eevee", false),
        // batch 7: B3a, the middle (Rock, Dark, Metal and Colorless lines and the coin cards)
        ("B3a:B3a-016", "Pawmot", false),
        ("B3a:B3a-031", "Nacli", false),
        ("B3a:B3a-032", "Naclstack", false),
        ("B3a:B3a-033", "Garganacl", false),
        ("B3a:B3a-040", "Sableye", false),
        ("B3a:B3a-041", "Pawniard", false),
        ("B3a:B3a-042", "Bisharp", false),
        ("B3a:B3a-043", "Kingambit", false),
        ("B3a:B3a-044", "Glimmet", false),
        ("B3a:B3a-045", "Glimmora", false),
        ("B3a:B3a-048", "Corviknight", false),
        ("B3a:B3a-049", "Cufant", false),
        ("B3a:B3a-050", "Copperajah", false),
        ("B3a:B3a-052", "Altaria", false),
        ("B3a:B3a-057", "Girafarig", false),
        ("B3a:B3a-058", "Farigiraf", false),
        ("B3a:B3a-059", "Dunsparce", false),
        ("B3a:B3a-060", "Dudunsparce", false),
        ("B3a:B3a-061", "Swablu", false),
        ("B3a:B3a-062", "Rufflet", false),
        ("B3a:B3a-063", "Braviary", false),
        ("B3a:B3a-064", "Hawlucha", false),
        ("B3a:B3a-065", "Rookidee", false),
        ("B3a:B3a-066", "Corvisquire", false),
        ("B3a:B3a-067", "Flamigo", false),
        // batch 8: the Ancient and Future cards, Miraidon ex and Koraidon ex
        ("B3a:B3a-003", "Brute Bonnet", false),
        ("B3a:B3a-004", "Slither Wing", false),
        ("B3a:B3a-005", "Iron Moth", false),
        ("B3a:B3a-072", "Professor Sada", true),
        ("A3a:A3a-065", "Electrical Cord", true),
        ("B3a:B3a-013", "Iron Bundle ex", false),
        ("B3a:B3a-017", "Iron Hands", false),
        ("B3a:B3a-018", "Iron Thorns", false),
        ("B3a:B3a-019", "Miraidon ex", false),
        ("B3a:B3a-025", "Scream Tail", false),
        ("B3a:B3a-028", "Iron Leaves", false),
        ("B3a:B3a-029", "Iron Boulder", false),
        ("B3a:B3a-030", "Iron Crown", false),
        ("B3a:B3a-034", "Great Tusk", false),
        ("B3a:B3a-035", "Sandy Shocks", false),
        ("B3a:B3a-036", "Koraidon ex", false),
        ("B3a:B3a-046", "Iron Jugulis", false),
        ("B3a:B3a-047", "Roaring Moon", false),
        ("B3a:B3a-051", "Iron Treads", false),
        ("B3a:B3a-053", "Walking Wake", false),
        ("B3a:B3a-054", "Gouging Fire", false),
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
        // batch 5: the rest of A3a (Electrical Cord stays deferred, G9)
        ("A3a:A3a-001", "Petilil", false),
        ("A3a:A3a-002", "Lilligant", false),
        ("A3a:A3a-008", "Kartana", false),
        ("A3a:A3a-009", "Blacephalon", false),
        ("A3a:A3a-010", "Mantine", false),
        ("A3a:A3a-018", "Emolga", false),
        ("A3a:A3a-019", "Tapu Koko ex", false),
        ("A3a:A3a-021", "Zeraora", false),
        ("A3a:A3a-022", "Clefairy", false),
        ("A3a:A3a-023", "Clefable", false),
        ("A3a:A3a-024", "Phantump", false),
        ("A3a:A3a-025", "Trevenant", false),
        ("A3a:A3a-032", "Rockruff", false),
        ("A3a:A3a-033", "Lycanroc ex", false),
        ("A3a:A3a-037", "Alolan Meowth", false),
        ("A3a:A3a-038", "Alolan Persian", false),
        ("A3a:A3a-039", "Sandile", false),
        ("A3a:A3a-040", "Krokorok", false),
        ("A3a:A3a-041", "Krookodile", false),
        ("A3a:A3a-043", "Guzzlord ex", false),
        ("A3a:A3a-051", "Ferroseed", false),
        ("A3a:A3a-052", "Ferrothorn", false),
        ("A3a:A3a-057", "Stufful", false),
        ("A3a:A3a-059", "Oranguru", false),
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
