using System.Globalization;
using System.Text.Json;
using PocketEngine.App;
using PocketEngine.Model;
using PocketEngine.Presentation;

namespace PocketEngine.Tests;

public static class PreparedCatalogStartupTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Catalog startup: shared preparation preserves strict JSON rejection across repeated loads", () =>
        {
            var prepared = PreparedMatchCatalog.PrepareReaderAsync();
            Check.True(ReferenceEquals(prepared, PreparedMatchCatalog.PrepareReaderAsync()));
            prepared.GetAwaiter().GetResult();
            string rules = File.ReadAllText(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v4.json"));
            var matches = new Dictionary<string, string>();
            for (int i = 0; i < 2; i++)
            {
                _ = PreparedMatchCatalog.Load(["{\"SETID\":\"t\",\"setVersion\":1,\"cards\":[]}"], rules, matches);
                Check.Throws<JsonException>(() => PreparedMatchCatalog.Load(
                    ["{\"setId\":\"t\",\"setVersion\":1,\"cards\":[],\"typo\":true}"], rules, matches));
                Check.Throws<JsonException>(() => PreparedMatchCatalog.Load(
                    ["{\"setId\":\"t\",\"setVersion\":1,\"cards\":[{\"id\":\"p\",\"pokemon\":{\"canRetreat\":null}}]}"], rules, matches));
            }
        });
        yield return ("Catalog startup: card sets prepared in parallel load into the same database as sets loaded one by one, and a prepared set's bad card still fails", () =>
        {
            string directory = Path.Combine(World.RepoRoot(), "data/cards");
            var texts = Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories)
                .Where(path => Path.GetRelativePath(directory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0]
                    is not (CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder))
                .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
            CardSetFile Parse(string text) => JsonSerializer.Deserialize<CardSetFile>(text, ContentJson.Strict)!;
            var plain = new CardDatabase();
            foreach (string text in texts) plain.LoadSet(Parse(text));
            var prepared = new CardDatabase();
            var sets = new CardSetFile[texts.Length];
            Parallel.For(0, texts.Length, i => { sets[i] = Parse(texts[i]); prepared.PrepareSet(sets[i]); });
            foreach (var set in sets) prepared.LoadSet(set);
            Check.Eq(plain.Identity, prepared.Identity);
            Check.Eq(plain.All().Count, prepared.All().Count);
            // An attack with an unknown effect: refused by PrepareSet exactly as LoadSet refuses it.
            const string bad = """
                {"setId":"t","setVersion":1,"cards":[{"id":"T-001","name":"Bulbasaur","cardType":"pokemon","pokemon":{"stage":"basic","hp":70,"types":["grass"],
                "weakness":"fire","retreatCost":1,"attacks":[{"id":"vine-whip","name":{"en":"Vine Whip"},"cost":["grass"],"damage":40,"effects":[{"type":"NoSuchEffect"}]}],"abilities":[]}}]}
                """;
            string loadError = Check.Throws<InvalidDataException>(() => new CardDatabase().LoadSet(Parse(bad))).Message;
            Check.Eq(loadError, Check.Throws<InvalidDataException>(() => new CardDatabase().PrepareSet(Parse(bad))).Message);
        });
        yield return ("Catalog startup: concurrent catalog loads retain fixture identities and both public previews", () =>
        {
            string root = World.RepoRoot(), directory = Path.Combine(root, "data/cards");
            var sets = Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories)
                .Where(path => Path.GetRelativePath(directory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0]
                    is not (CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder))
                .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
            string rules = File.ReadAllText(Path.Combine(root, "data/rulesets/pocket-v4.json"));
            var matches = Directory.GetFiles(Path.Combine(root, "data/client-fixtures"), "*.pocketmatch")
                .ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText, StringComparer.Ordinal);
            var catalogs = Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => PreparedMatchCatalog.Load(sets, rules, matches))))
                .GetAwaiter().GetResult();
            foreach (var catalog in catalogs)
                foreach (string scenario in matches.Keys)
                {
                    // Restore verifies the recorded rules/card identities and final
                    // state before publishing either localized public preview.
                    var previews = catalog.PreviewAsync(scenario, [CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("es")])
                        .GetAwaiter().GetResult();
                    Check.Eq(2, previews.Length);
                    // A new match restored at its setup (the opening placement) has no Energy Zone yet; every later fixture shows both previews.
                    Check.True(previews.All(p => p.IsReadOnly && (p.Turn.Status == MatchStatusView.Setup && p.Decision?.Opening != null
                        || p.Player.EnergyZone.Preview != null && p.Opponent.EnergyZone.Preview != null)));
                }
        });
    }
}
