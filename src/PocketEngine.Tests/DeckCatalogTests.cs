using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>The decks a client can start a new match with: packaged data/decks, read through the App catalog, each checked against every ruleset.</summary>
public static class DeckCatalogTests
{
    private static string[] CardSets()
    {
        string directory = Path.Combine(World.RepoRoot(), "data/cards");
        return Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(directory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0]
                is not (CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder))
            .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
    }

    private static string[] Rulesets() => Directory.GetFiles(Path.Combine(World.RepoRoot(), "data/rulesets"), "*.json")
        .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();

    private static Dictionary<string, string> PackagedDecks() => Directory.GetFiles(Path.Combine(World.RepoRoot(), "data/decks"), "*.json")
        .ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText, StringComparer.Ordinal);

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Deck catalog: every packaged deck can be played under every packaged ruleset", () =>
        {
            var decks = PackagedDecks();
            var catalog = PreparedMatchCatalog.Load(CardSets(), Rulesets(), "pocket-v4", new Dictionary<string, string>(), decks: decks);
            Check.Eq(decks.Count, catalog.Decks.Length);
            foreach (var deck in catalog.Decks)
                foreach (string ruleset in catalog.RulesetIds)
                    Check.True(deck.IsPlayableUnder(ruleset), $"{deck.Id} under {ruleset}: " + string.Join("; ", deck.Problems[ruleset].Select(p => p.Code + " " + p.Message)));
            var pikachu = catalog.Decks.Single(d => d.Id == "pikachu-ex");
            Check.Eq("Pikachu ex", pikachu.DisplayName);
            Check.Seq(["lightning"], pikachu.EnergyTypes);
            Check.Eq(20, pikachu.CardCount);
            Check.Seq(catalog.Decks.Select(d => d.DisplayName).Order(StringComparer.OrdinalIgnoreCase), catalog.Decks.Select(d => d.DisplayName), "listed by display name");
        });

        yield return ("Deck catalog: a deck that cannot be read, resolved or played is listed with its reason and never stops the load", () =>
        {
            var decks = PackagedDecks();
            var pikachu = DeckList.FromJson(decks["pikachu-ex"], "pikachu-ex");
            pikachu.Cards.First(c => c.Count > 1).Count -= 1; // 19 cards
            decks["short"] = System.Text.Json.JsonSerializer.Serialize(pikachu, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
            decks["broken"] = "{ not json";
            decks["unknown"] = "{\"deckId\":\"unknown\",\"displayName\":\"Unknown\",\"energyTypes\":[\"fire\"],\"cards\":[{\"set\":\"A1\",\"name\":\"No Such Card\",\"count\":20}]}";
            decks["nulls"] = "{\"deckId\":\"nulls\",\"displayName\":\"Nulls\",\"energyTypes\":[\"fire\"],\"cards\":null}";
            var catalog = PreparedMatchCatalog.Load(CardSets(), Rulesets(), "pocket-v4", new Dictionary<string, string>(), decks: decks);
            DeckOption Deck(string id) => catalog.Decks.Single(d => d.Id == id);
            Check.False(Deck("short").IsPlayableUnder("pocket-v4"));
            Check.Seq(["INVALID_DECK_SIZE"], Deck("short").Problems["pocket-v4"].Select(p => p.Code));
            Check.Eq(19, Deck("short").CardCount);
            Check.Seq(["DECK_UNREADABLE"], Deck("broken").Problems["pocket-v4"].Select(p => p.Code));
            Check.Eq("broken", Deck("broken").DisplayName);
            Check.Seq(["DECK_UNRESOLVED"], Deck("unknown").Problems["pocket-v1"].Select(p => p.Code));
            Check.Seq(["DECK_UNREADABLE"], Deck("nulls").Problems["pocket-v2"].Select(p => p.Code));
            Check.False(Deck("pikachu-ex").IsPlayableUnder("no-such-ruleset"));
            Check.True(Deck("pikachu-ex").IsPlayableUnder("pocket-v4"));
        });

        yield return ("Setup validation: ValidateDeck reports one player's deck exactly as Validate does inside a game setup", () =>
        {
            var ruleset = World.LoadRuleset();
            var cards = new CardDatabase();
            var bad = new PlayerSetup("P1", ["fire", "fire"], [new DeckListEntry("t:nothing", 3)]);
            var good = new PlayerSetup("P2", ["fire"], [new DeckListEntry("t:nothing", 1)]);
            var alone = SetupValidator.ValidateDeck(ruleset, cards, bad);
            var inGame = SetupValidator.Validate(ruleset, cards, [bad, good], DeckRules.Standard).Where(p => p.Message.Contains("P1")).ToList();
            Check.True(alone.Count > 0);
            Check.Seq(inGame.Select(p => p.Code + p.Message), alone.Select(p => p.Code + p.Message));
        });
    }
}
