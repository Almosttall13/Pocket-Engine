using System.Globalization;
using System.Text.Json;
using PocketEngine.App;
using PocketEngine.Model;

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
                    Check.True(previews.All(p => p.IsReadOnly && p.Player.EnergyZone.Preview != null && p.Opponent.EnergyZone.Preview != null));
                }
        });
    }
}
