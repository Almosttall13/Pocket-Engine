using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Round 8, Legend of the Silver Ocean (C2): the 86 cards of phase S1 of Milestone 6, and the 8 other cards that were in review (B1 Wurmple line, B2a Sprigatito line, B4 Anorith and Armaldo), which the owner passed in the same review. These are the other 68 C2 cards, the 15 new promos (P-C-011, P-C-014 to P-C-027), Wailord ex (B4-037) and
/// Rotom ex (B4-055), which the set reprints, and Milcery (A3B-036), which Alcremie evolves from. They are listed here BEFORE the owner's review moves them out of review-needed/, so
/// <see cref="CardBehaviorTests"/> already holds and runs one entry for each attack, Ability and Trainer; <see cref="C2CardPlayTests"/> plays the new mechanics.
/// </summary>
public static class Round8PromotedCardTests
{
    public static readonly (string Key, string Name, bool Trainer)[] Cards =
    {
        ("A3B:A3B-036", "Milcery", false),
        ("B4:B4-037", "Wailord ex", false),
        ("B4:B4-055", "Rotom ex", false),
        ("B1:B1-003", "Wurmple", false),
        ("B1:B1-006", "Cascoon", false),
        ("B1:B1-007", "Dustox", false),
        ("B2a:B2a-001", "Sprigatito", false),
        ("B2a:B2a-002", "Floragato", false),
        ("B2a:B2a-003", "Meowscarada ex", false),
        ("B4:B4-081", "Anorith", false),
        ("B4:B4-082", "Armaldo", false),
        ("C2:C2-001", "Oddish", false),
        ("C2:C2-002", "Gloom", false),
        ("C2:C2-003", "Bellossom", false),
        ("C2:C2-004", "Venonat", false),
        ("C2:C2-005", "Venomoth", false),
        ("C2:C2-006", "Shuckle", false),
        ("C2:C2-007", "Wimpod", false),
        ("C2:C2-008", "Golisopod", false),
        ("C2:C2-009", "Dhelmise", false),
        ("C2:C2-010", "Larvesta", false),
        ("C2:C2-011", "Volcarona", false),
        ("C2:C2-015", "Sizzlipede", false),
        ("C2:C2-016", "Centiskorch", false),
        ("C2:C2-017", "Horsea", false),
        ("C2:C2-018", "Seadra", false),
        ("C2:C2-019", "Kingdra", false),
        ("C2:C2-022", "Lapras", false),
        ("C2:C2-023", "Wailmer", false),
        ("C2:C2-024", "Wailord", false),
        ("C2:C2-026", "Wishiwashi", false),
        ("C2:C2-027", "Mareanie", false),
        ("C2:C2-028", "Toxapex", false),
        ("C2:C2-031", "Chinchou", false),
        ("C2:C2-032", "Lanturn", false),
        ("C2:C2-033", "Rotom", false),
        ("C2:C2-034", "Tynamo", false),
        ("C2:C2-037", "Stunfisk", false),
        ("C2:C2-038", "Morpeko", false),
        ("C2:C2-039", "Togepi", false),
        ("C2:C2-040", "Togetic", false),
        ("C2:C2-041", "Togekiss", false),
        ("C2:C2-042", "Natu", false),
        ("C2:C2-043", "Xatu", false),
        ("C2:C2-044", "Sigilyph", false),
        ("C2:C2-045", "Frillish", false),
        ("C2:C2-046", "Jellicent", false),
        ("C2:C2-047", "Hoopa", false),
        ("C2:C2-048", "Sinistea", false),
        ("C2:C2-049", "Polteageist", false),
        ("C2:C2-050", "Machop", false),
        ("C2:C2-051", "Machoke", false),
        ("C2:C2-052", "Machamp", false),
        ("C2:C2-053", "Barboach", false),
        ("C2:C2-054", "Whiscash", false),
        ("C2:C2-055", "Baltoy", false),
        ("C2:C2-056", "Claydol", false),
        ("C2:C2-057", "Relicanth", false),
        ("C2:C2-058", "Sandygast", false),
        ("C2:C2-059", "Palossand", false),
        ("C2:C2-060", "Carvanha", false),
        ("C2:C2-061", "Sharpedo", false),
        ("C2:C2-066", "Kingambit", false),
        ("C2:C2-067", "Skrelp", false),
        ("C2:C2-068", "Dragalge", false),
        ("C2:C2-071", "Mawile", false),
        ("C2:C2-072", "Jirachi", false),
        ("C2:C2-073", "Dreepy", false),
        ("C2:C2-074", "Drakloak", false),
        ("C2:C2-075", "Dragapult", false),
        ("C2:C2-076", "Pidgey", false),
        ("C2:C2-077", "Pidgeotto", false),
        ("C2:C2-078", "Pidgeot", false),
        ("C2:C2-080", "Oranguru", false),
        ("C2:C2-081", "Shroodle", false),
        ("C2:C2-082", "Grafaiai", false),
        ("C2:C2-084", "Giant Bomb", true),
        ("C2:C2-087", "Young Expeditioner", true),
        ("C2:C2-088", "Sunken Temple", true),
        ("P-C:P-C-011", "Alcremie", false),
        ("P-C:P-C-014", "Venomoth", false),
        ("P-C:P-C-015", "Bellsprout", false),
        ("P-C:P-C-016", "Weepinbell", false),
        ("P-C:P-C-017", "Mega Victreebel ex", false),
        ("P-C:P-C-018", "Heracross", false),
        ("P-C:P-C-019", "Volcarona", false),
        ("P-C:P-C-020", "Fennekin", false),
        ("P-C:P-C-021", "Bouffalant", false),
        ("P-C:P-C-022", "Lechonk", false),
        ("P-C:P-C-023", "Alder", true),
        ("P-C:P-C-024", "Togepi", false),
        ("P-C:P-C-025", "Mareep", false),
        ("P-C:P-C-026", "Flaaffy", false),
        ("P-C:P-C-027", "Ampharos", false),
    };

    public static void RegisterAll()
    {
        Test("promoted Round 8 (Silver Ocean): the names in this list are the cards at those keys, and the Trainer flag matches the card", () =>
        {
            foreach (var (key, name, trainer) in Cards)
            {
                var def = TestData.All.Get(key);
                Assert.Equal(name, def.Name, key);
                Assert.Equal(trainer, def.Trainer != null, $"{key}: Trainer flag");
            }
            Assert.Equal(94, Cards.Length, "the 86 cards of S1 and the 8 other cards in review on 2026-12-22");
        });
    }
}
