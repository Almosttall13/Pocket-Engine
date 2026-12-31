using System.Text.Json.Nodes;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Round 11: the 789 other prints of Pokemon the game already had (<see cref="MissingVariantCards"/>). The owner passed them on 2026-12-30.
/// <see cref="CardBehaviorTests"/> holds one entry for each attack and Ability; <see cref="PrintedTextCardTests"/> plays them all.
/// </summary>
public static class Round11PromotedCardTests
{
    public static readonly (string Key, string Name, bool Trainer)[] Cards = MissingVariantCards.Ids.Select(key => (key, TestData.All.Get(key).Name, false)).ToArray();

    public static void RegisterAll()
    {
        Test("promoted Round 11 (other prints, 2026-12-30): all 789 are released Pokemon, with the names the reference dataset gives those numbers", () =>
        {
            var reference = JsonNode.Parse(File.ReadAllText(Path.Combine(World.RepoRoot(), "data", "reference", "cards.json")))!["cards"]!;
            Assert.Equal(789, MissingVariantCards.Ids.Distinct().Count());
            foreach (var (key, name, _) in Cards)
            {
                var card = TestData.Released.Get(key); var id = card.Id.ToLowerInvariant();
                Assert.True(card.Pokemon != null, key);
                Assert.Equal(reference[id.StartsWith("p-") ? "p" + id[2..] : id]!["name"]!.GetValue<string>().Replace('\u2019', '\''), name, key);
            }
        });
    }
}
