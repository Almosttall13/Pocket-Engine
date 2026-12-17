using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The 35 Review-Needed prints the nine QR decks of 2026-12 play (Alolan Raichu, Galarian Perrserker ex, Grimsley, Lugia ex, Mega Delphox ex, Mega Eelektross ex, Mega Starmie ex, Alolan Exeggutor ex and Giratina ex),
/// reviewed on 2026-12-17. <see cref="QrDeckCardPlayTests"/> and <see cref="C2CardPlayTests"/> play them; <see cref="CardBehaviorTests"/> holds one entry for each attack and Ability.
/// </summary>
public static class Round7PromotedCardTests
{
    public static readonly (string Key, string Name, bool Trainer)[] Cards =
    {
        ("A1a:A1a-001", "Exeggcute", false),
        ("A2b:A2b-036", "Gimmighoul", false),
        ("A3:A3-123", "Magearna", false),
        ("A3B:A3B-010", "Torkoal", false),
        ("A4:A4-066", "Pichu", false),
        ("A4a:A4a-026", "Tynamo", false),
        ("B1:B1-070", "Keldeo", false),
        ("B1:B1-080", "Eiscue", false),
        ("B1:B1-121", "Indeedee ex", false),
        ("B4:B4-116", "Dratini", false),
        ("B4:B4-117", "Dragonair", false),
        ("B4:B4-124", "Drampa", false),
        ("B4A:B4A-051", "Gholdengo", false),
        ("B4A:B4A-058", "Team Rocket's Rattata", false),
        ("B4A:B4A-059", "Team Rocket's Raticate ex", false),
        ("C2:C2-012", "Fennekin", false),
        ("C2:C2-013", "Braixen", false),
        ("C2:C2-014", "Mega Delphox ex", false),
        ("C2:C2-020", "Staryu", false),
        ("C2:C2-021", "Mega Starmie ex", false),
        ("C2:C2-025", "Piplup ex", false),
        ("C2:C2-029", "Pikachu", false),
        ("C2:C2-030", "Alolan Raichu", false),
        ("C2:C2-035", "Eelektrik", false),
        ("C2:C2-036", "Mega Eelektross ex", false),
        ("C2:C2-062", "Purrloin", false),
        ("C2:C2-063", "Liepard", false),
        ("C2:C2-064", "Pawniard", false),
        ("C2:C2-065", "Bisharp", false),
        ("C2:C2-069", "Galarian Meowth", false),
        ("C2:C2-070", "Galarian Perrserker ex", false),
        ("C2:C2-079", "Lugia ex", false),
        ("C2:C2-083", "Silver Feather", true),
        ("C2:C2-085", "Canari", true),
        ("C2:C2-086", "Grimsley", true),
    };

    public static void RegisterAll()
    {
        Test("promoted Round 7 (QR decks): the names in this list are the cards at those keys, and the Trainer flag matches the card", () =>
        {
            foreach (var (key, name, trainer) in Cards)
            {
                var def = TestData.All.Get(key);
                Assert.Equal(name, def.Name, key);
                Assert.Equal(trainer, def.Trainer != null, $"{key}: Trainer flag");
            }
            Assert.Equal(35, Cards.Length, "the 35 cards");
        });
    }
}
