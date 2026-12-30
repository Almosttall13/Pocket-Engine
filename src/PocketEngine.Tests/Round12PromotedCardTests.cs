using System.Text.Json.Nodes;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Round 12: the 23 cards that needed engine work (<see cref="MissingCardEffectTests"/>, which plays them). The owner passed them on 2026-12-30.
/// <see cref="CardBehaviorTests"/> holds one entry for each attack and Ability.
/// </summary>
public static class Round12PromotedCardTests
{
    public static readonly (string Key, string Name, bool Trainer)[] Cards = MissingCardEffectTests.Ids.Select(id => TestData.All.All().Single(c => c.Id == id)).Select(c => (c.Key, c.Name, false)).ToArray();

    public static void RegisterAll()
    {
        Test("promoted Round 12 (cards that needed engine work, 2026-12-30): all 23 are released Pokemon, with the names the reference dataset gives those numbers", () =>
        {
            var reference = JsonNode.Parse(File.ReadAllText(Path.Combine(World.RepoRoot(), "data", "reference", "cards.json")))!["cards"]!;
            Assert.Equal(23, MissingCardEffectTests.Ids.Distinct().Count());
            foreach (var (key, name, _) in Cards)
            {
                var card = TestData.Released.Get(key); var id = card.Id.ToLowerInvariant();
                Assert.True(card.Pokemon != null, key);
                Assert.Equal(reference[id.StartsWith("p-") ? "p" + id[2..] : id]!["name"]!.GetValue<string>().Replace('\u2019', '\''), name, key);
            }
        });
    }
}
