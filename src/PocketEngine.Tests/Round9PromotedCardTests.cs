using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Round 9: the 38 cards written for the nine QR decks added on 2026-12-25. They are listed here BEFORE the owner's review moves them out of review-needed/, so
/// <see cref="CardBehaviorTests"/> already holds one entry for each attack and Ability; <see cref="QrDeckRound2CardPlayTests"/> plays them all.
/// </summary>
public static class Round9PromotedCardTests
{
    public static readonly (string Key, string Name, bool Trainer)[] Cards =
    {
        ("A2:A2-091", "Riolu", false),
        ("A2:A2-092", "Lucario", false),
        ("A2:A2-119", "Dialga ex", false),
        ("A2a:A2a-010", "Leafeon ex", false),
        ("A2b:A2b-022", "Pikachu ex", false),
        ("A3:A3-084", "Tapu Lele", false),
        ("A3:A3-090", "Makuhita", false),
        ("A4:A4-099", "Phanpy", false),
        ("A4:A4-100", "Donphan ex", false),
        ("A4:A4-120", "Absol", false),
        ("A4a:A4a-010", "Entei ex", false),
        ("A4a:A4a-023", "Mantyke", false),
        ("B1:B1-002", "Mega Pinsir ex", false),
        ("B1:B1-017", "Petilil", false),
        ("B1:B1-018", "Lilligant", false),
        ("B1:B1-033", "Torchic", false),
        ("B1:B1-034", "Combusken", false),
        ("B1:B1-036", "Mega Blaziken ex", false),
        ("B1:B1-050", "Magikarp", false),
        ("B1:B1-052", "Mega Gyarados ex", false),
        ("B1:B1-068", "Frillish", false),
        ("B1:B1-069", "Jellicent", false),
        ("B1:B1-081", "Jolteon ex", false),
        ("B1:B1-102", "Mega Altaria ex", false),
        ("B1:B1-106", "Jirachi", false),
        ("B1:B1-119", "Carbink", false),
        ("B1:B1-151", "Mega Absol ex", false),
        ("B1:B1-155", "Deino", false),
        ("B1:B1-156", "Zweilous", false),
        ("B1:B1-157", "Hydreigon", false),
        ("B1:B1-174", "Melmetal ex", false),
        ("B1:B1-184", "Eevee", false),
        ("B1:B1-194", "Delcatty", false),
        ("B1:B1-196", "Swablu", false),
        ("B2:B2-110", "Galarian Meowth", false),
        ("B2:B2-111", "Galarian Perrserker", false),
        ("B4:B4-080", "Hariyama", false),
        ("P-B:P-B-084", "Skitty", false),
    };

    public static void RegisterAll()
    {
        Test("promoted Round 9 (QR decks of 2026-12-25): the names in this list are the cards at those keys, and the Trainer flag matches the card", () =>
        {
            foreach (var (key, name, trainer) in Cards)
            {
                var def = TestData.All.Get(key);
                Assert.Equal(name, def.Name, key);
                Assert.Equal(trainer, def.Trainer != null, $"{key}: Trainer flag");
            }
            Assert.Equal(38, Cards.Length, "the 38 cards the nine decks need");
        });
    }
}
