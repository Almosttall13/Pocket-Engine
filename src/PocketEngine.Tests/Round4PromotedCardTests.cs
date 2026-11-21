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
        // Review-Needed reference corrections and Energy and retreat batch.
        ("A2:A2-007", "Yanmega ex", false),
        ("A2:A2-061", "Pachirisu ex", false),
        ("A2:A2-099", "Weavile ex", false),
        ("A2:A2-110", "Darkrai ex", false),
        ("A2:A2-149", "Lum Berry", true),
        ("A2a:A2a-056", "Mawile", false),
        ("A3:A3-100", "Lycanroc", false),
        ("A3:A3-124", "Drampa", false),
        ("B1a:B1a-031", "Mismagius", false),
        ("A1a:A1a-006", "Serperior", false),
        ("A1a:A1a-009", "Dhelmise", false),
        ("A2:A2-053", "Magnezone", false),
        ("A2:A2-056", "Electabuzz", false),
        ("A2:A2-057", "Electivire", false),
        ("A2:A2-078", "Giratina", false),
        ("A2:A2-153", "Volkner", true),
        ("A2:A2-154", "Dawn", true),
        ("A2a:A2a-013", "Heatran", false),
        ("A2a:A2a-070", "Arceus", false),
        ("A3:A3-021", "Wimpod", false),
        ("A4:A4-063", "Swanna", false),
        ("A4:A4-151", "Elemental Switch", true),
        ("A4:A4-152", "Squirt Bottle", true),
        ("B1:B1-217", "Flame Patch", true),
        ("B3:B3-022", "Camerupt", false),
        ("B3:B3-097", "Kubfu", false),
        ("C1:C1-010", "Sawsbuck", false),
        ("C1:C1-016", "Charmander", false),
        ("C1:C1-018", "Charizard", false),
        ("C1:C1-031", "Blastoise", false),
        ("C1:C1-060", "Espeon", false),
        ("C1:C1-066", "Lunala", false),
        ("C1:C1-078", "Whiscash", false),
        ("C1:C1-101", "Giratina ex", false),
        ("C1:C1-108", "Porygon", false),
        ("C1:C1-128", "Rika", true),
        // Review-Needed damage, status, healing and prevention.
        ("A1a:A1a-015", "Salandit", false),
        ("A2:A2-098", "Sneasel", false),
        ("A2:A2-111", "Skarmory", false),
        ("A2a:A2a-009", "Carnivine", false),
        ("A3:A3-112", "Absol", false),
        ("B3:B3-021", "Numel", false),
        ("C1:C1-019", "Volcanion", false),
        ("C1:C1-025", "Fuecoco ex", false),
        ("C1:C1-052", "Wigglytuff", false),
        ("C1:C1-055", "Alakazam", false),
        ("C1:C1-063", "Mimikyu", false),
        ("C1:C1-068", "Dugtrio", false),
        ("C1:C1-070", "Rhydon", false),
        ("C1:C1-084", "Umbreon", false),
        ("C1:C1-091", "Mega Skarmory ex", false),
        ("C1:C1-095", "Solgaleo", false),
        ("C1:C1-104", "Pidgeot", false),
        ("C1:C1-118", "Bewear ex", false),
        ("A1a:A1a-016", "Salazzle", false),
        ("A4:A4-104", "Pupitar", false),
        ("C1:C1-001", "Bulbasaur", false),
        ("C1:C1-002", "Ivysaur", false),
        ("C1:C1-003", "Venusaur", false),
        ("C1:C1-004", "Exeggcute", false),
        ("C1:C1-013", "Genesect", false),
        ("C1:C1-027", "Armarouge", false),
        ("C1:C1-029", "Squirtle", false),
        ("C1:C1-039", "Basculin", false),
        ("C1:C1-051", "Jigglypuff", false),
        ("C1:C1-067", "Diglett", false),
        ("C1:C1-081", "Gastly", false),
        ("C1:C1-083", "Gengar", false),
        ("C1:C1-086", "Seviper", false),
        ("C1:C1-097", "Melmetal", false),
        ("C1:C1-111", "Snorlax", false),
        ("C1:C1-112", "Zangoose", false),
        ("C1:C1-120", "Super Potion", true),
        ("C1:C1-122", "Full Heal", true),
        // Review-Needed combat timing, choices, and Stadiums.
        ("A1a:A1a-056", "Druddigon", false),
        ("A2:A2-065", "Togekiss", false),
        ("A2:A2-089", "Rampardos", false),
        ("A2:A2-148", "Rocky Helmet", true),
        ("A3:A3-022", "Golisopod", false),
        ("A3:A3-039", "Alolan Sandslash", false),
        ("A3:A3-054", "Pyukumuku", false),
        ("A3:A3-146", "Poison Barb", true),
        ("C1:C1-005", "Alolan Exeggutor ex", false),
        ("C1:C1-024", "Cinderace", false),
        ("C1:C1-028", "Ceruledge", false),
        ("C1:C1-033", "Dewgong", false),
        ("C1:C1-035", "Cloyster", false),
        ("C1:C1-037", "Lapras", false),
        ("C1:C1-045", "Electrode", false),
        ("C1:C1-074", "Paldean Clodsire", false),
        ("C1:C1-080", "Lycanroc ex", false),
        ("C1:C1-088", "Zoroark", false),
        ("C1:C1-100", "Mega Dragonite ex", false),
        ("C1:C1-110", "Porygon-Z", false),
        ("C1:C1-125", "Lorelei", true),
        ("B1a:B1a-030", "Misdreavus", false),
        ("C1:C1-012", "Amoonguss", false),
        ("C1:C1-038", "Palkia", false),
        ("C1:C1-092", "Dialga", false),
        ("C1:C1-102", "Pidgey", false),
        ("C1:C1-107", "Eevee", false),
        ("C1:C1-121", "Max Repel", true),
        ("C1:C1-126", "Blue's Provocation", true),
        ("C1:C1-129", "Poké Mart Guy", true),
        ("C1:C1-130", "Rising Star", true),
        ("C1:C1-131", "Abandoned Station", true),
        // Trainer coverage batch.
        ("A2B:A2B-069", "Iono", true),
        ("A3:A3-150", "Kiawe", true),
        ("A3:A3-152", "Lana", true),
        ("A3B:A3B-066", "Eevee Bag", true),
        ("A4:A4-153", "Steel Apron", true),
        ("A4:A4-155", "Rescue Scarf", true),
        ("B1:B1-218", "Sitrus Berry", true),
        ("B1:B1-219", "Heavy Helmet", true),
        ("B1a:B1a-069", "Serena", true),
        ("B2:B2-145", "Lucky Ice Pop", true),
        ("B2:B2-151", "Juggler", true),
        ("B2:B2-152", "Piers", true),
        ("B2A:B2A-088", "Team Star Grunt", true),
        ("B2B:B2B-065", "Nasty Notice", true),
        ("B2B:B2B-066", "Maintenance", true),
        ("B2b:B2b-068", "Calem", true),
        ("B3:B3-147", "Field Blower", true),
        ("B3b:B3b-066", "Elesa", true),
        ("B4:B4-150", "Psychic", true),
        ("B4:B4-151", "Drayden", true),
        ("B4A:B4A-071", "Team Rocket's Boss", true),
        // Review queue promotion, 2026-11-21.
        ("A2:A2-145", "Armor Fossil", true),
        ("A2:A2-146", "Pokémon Communication", true),
        ("A2:A2-151", "Team Galactic Grunt", true),
        ("A2:A2-152", "Cynthia", true),
        ("A2a:A2a-073", "Celestic Town Elder", true),
        ("A2a:A2a-074", "Barry", true),
        ("A2a:A2a-075", "Adaman", true),
        ("A2B:A2B-072", "Team Rocket Grunt", true),
        ("A3:A3-143", "Fishing Net", true),
        ("A3:A3-145", "Rotom Dex", true),
        ("A3:A3-147", "Leaf Cape", true),
        ("A3:A3-149", "Ilima", true),
        ("A3:A3-151", "Guzma", true),
        ("A3:A3-153", "Sophocles", true),
        ("A3:A3-154", "Mallow", true),
        ("A3B:A3B-067", "Leftovers", true),
        ("A3B:A3B-068", "Hau", true),
        ("A3B:A3B-069", "Penny", true),
        ("A4:A4-156", "Will", true),
        ("A4:A4-157", "Lyra", true),
        ("A4:A4-159", "Fisher", true),
        ("A4:A4-160", "Jasmine", true),
        ("A4a:A4a-067", "Inflatable Boat", true),
        ("A4a:A4a-069", "Whitney", true),
        ("A4a:A4a-070", "Traveling Merchant", true),
        ("B1:B1-213", "Prank Spinner", true),
        ("B1:B1-214", "Plume Fossil", true),
        ("B1:B1-215", "Hitting Hammer", true),
        ("B1:B1-216", "Cover Fossil", true),
        ("B1:B1-220", "Lucky Mittens", true),
        ("B1:B1-221", "Marlon", true),
        ("B1:B1-222", "Hala", true),
        ("B1:B1-224", "Fantina", true),
        ("B1a:B1a-066", "Clemont's Backpack", true),
        ("B1a:B1a-068", "Clemont", true),
        ("B2:B2-144", "Jaw Fossil", true),
        ("B2:B2-146", "Sail Fossil", true),
        ("B2:B2-148", "Metal Core Barrier", true),
        ("B2:B2-149", "Diantha", true),
        ("B2:B2-150", "Sightseer", true),
        ("B2A:B2A-087", "Big Air Balloon", true),
        ("B2a:B2a-090", "Nemona", true),
        ("B2a:B2a-091", "Arven", true),
        ("B2b:B2b-067", "Iris", true),
        ("B3:B3-148", "Lucky Egg", true),
        ("B3:B3-149", "Korrina", true),
        ("B3:B3-150", "Cabbie", true),
        ("B3:B3-152", "Parasol Lady", true),
        ("B3B:B3B-064", "Small Balloon", true),
        ("B3B:B3B-065", "Elegant Cape", true),
        ("B3B:B3B-067", "Puppy-Loving Girl", true),
        ("B3B:B3B-068", "Wallace", true),
        ("B4:B4-145", "Order Pad", true),
        ("B4:B4-146", "Claw Fossil", true),
        ("B4:B4-147", "Root Fossil", true),
        ("B4:B4-148", "Deceptive Needle", true),
        ("B4:B4-149", "Clear Veil", true),
        ("B4A:B4A-068", "Team Rocket's Goo-zooka", true),
        ("B4A:B4A-070", "Team Rocket's Master Plan", true),
        ("P-C:P-C-001", "Pikachu", false),
        ("P-C:P-C-002", "Mega Mewtwo Y ex", false),
        ("P-C:P-C-003", "Deoxys", false),
        ("P-C:P-C-004", "Inkay", false),
        ("P-C:P-C-005", "Malamar", false),
        ("P-C:P-C-006", "Cosmog", false),
        ("P-C:P-C-007", "Cosmoem", false),
        ("P-C:P-C-008", "Lunala", false),
        ("P-C:P-C-009", "Genome Converter Y", true),
        ("P-C:P-C-010", "Stantler", false),
        ("P-C:P-C-012", "Delibird", false),
        ("P-C:P-C-013", "Mega Dragonite ex", false),
    };


    private static World Table() => NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));
    private static void Settle(World w)
    {
        for (int i = 0; i < 20 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First());
    }

    public static void RegisterAll()
    {
        Test("promoted Round 4 cards: every listed print is in the released card database", () =>
        {
            foreach (var (key, name, _) in Cards) Assert.Equal(name, TestData.Released.Get(key).Name, key);
        });

        Test("review corrections: each of the four A2 Pokémon ex awards two points when Knocked Out", () =>
        {
            foreach (var key in new[] { "A2:A2-007", "A2:A2-061", "A2:A2-099", "A2:A2-110" })
            {
                var w = Table();
                w.Put("p1", "Striker", "active");
                var defender = Real(w, "p2", key, "active");
                defender.Damage = w.Db.Get(key).Pokemon!.Hp - 10;
                var replacement = w.Put("p2", "Fire", "bench");
                P1Attacks(w, "hit");
                Assert.Equal(2, w.P1.Points, key);
                Assert.Equal(replacement.InstanceId, w.P2.Active!.InstanceId, key);
            }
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
