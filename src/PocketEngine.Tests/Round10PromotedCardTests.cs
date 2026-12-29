using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Round 10: the 14 cards written for the six QR decks of 2026-12-28 that were waiting for them. The owner passed them on 2026-12-29.
/// <see cref="CardBehaviorTests"/> holds one entry for each attack and Ability; <see cref="QrDeckRound3CardPlayTests"/> plays them all.
/// </summary>
public static class Round10PromotedCardTests
{
    public static readonly (string Key, string Name, bool Trainer)[] Cards =
    {
        ("A2b:A2b-035", "Giratina ex", false),
        ("A2b:A2b-042", "Riolu", false),
        ("A3:A3-093", "Drilbur", false),
        ("A3:A3-098", "Rockruff", false),
        ("A3:A3-104", "Passimian ex", false),
        ("A3:A3-117", "Alolan Diglett", false),
        ("A3:A3-119", "Excadrill", false),
        ("A4:A4-034", "Ho-Oh ex", false),
        ("B2:B2-063", "Ralts", false),
        ("B2:B2-064", "Kirlia", false),
        ("B2a:B2a-034", "Frigibax", false),
        ("B2a:B2a-035", "Arctibax", false),
        ("B2a:B2a-036", "Baxcalibur", false),
        ("B3:B3-054", "Magnezone ex", false),
    };

    public static void RegisterAll()
    {
        Test("promoted Round 10 (QR decks of 2026-12-28): the names in this list are the cards at those keys, and the Trainer flag matches the card", () =>
        {
            foreach (var (key, name, trainer) in Cards)
            {
                var def = TestData.All.Get(key);
                Assert.Equal(name, def.Name, key);
                Assert.Equal(trainer, def.Trainer != null, $"{key}: Trainer flag");
            }
            Assert.Equal(14, Cards.Length, "the 14 cards the six decks need");
        });
    }
}
