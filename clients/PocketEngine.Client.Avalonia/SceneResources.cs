using System.Collections.Immutable;
using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Platform;
using PocketEngine.App;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public sealed record ArtworkSource(string Path, string Credit, string Revision);
public sealed record PreparedScenes(BattlefieldPresentation English, BattlefieldPresentation Spanish,
    ImmutableDictionary<string, ArtworkSource> Artwork)
{
    public long ResourceAndProjectionMilliseconds { get; init; }
    public ImmutableDictionary<string, double> StartupStages { get; init; } = ImmutableDictionary<string, double>.Empty;
    public PreparedMatchCatalog? Catalog { get; init; }
    /// <summary>The local artwork folder in use, or null when none is installed.</summary>
    public string? ArtworkRoot { get; init; }
}

public static class SceneResources
{
    public const string ResourceRoot = "avares://PocketEngine.Client.Avalonia/Assets/";
    private static readonly Lazy<Task<PreparedScenes>> Prepared = new(() => Task.Run(LoadAsyncCore));
    public static Task<PreparedScenes> LoadAsync() => Prepared.Value;

    private static async Task<PreparedScenes> LoadAsyncCore()
    {
        var clock = Stopwatch.StartNew();
        var phase = Stopwatch.StartNew();
        var stages = ImmutableDictionary.CreateBuilder<string, double>();
        void Record(string name, double milliseconds) { stages[name] = milliseconds; StartupTrace.Stage(name, milliseconds); }
        var sets = AssetLoader.GetAssets(new Uri(ResourceRoot + "Data/Cards/"), null)
            .Where(uri => uri.AbsolutePath.EndsWith(".json", StringComparison.Ordinal)).OrderBy(uri => uri.AbsoluteUri, StringComparer.Ordinal)
            .Select(Read).ToArray();
        if (sets.Length == 0) throw new InvalidDataException("Packaged card catalog is missing.");
        string rules = Read(new Uri(ResourceRoot + "Data/pocket-v4.json"));
        var matches = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in new[] { "01-card-energy", "02-attack", "03-choice" }) matches[name] = Read(new Uri(ResourceRoot + "Data/Fixtures/" + name + ".pocketmatch"));
        Record("resources.read", phase.Elapsed.TotalMilliseconds);
        var catalog = PreparedMatchCatalog.Load(sets, rules, matches, Record);
        var snapshots = await catalog.PreviewAsync("01-card-energy", [CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("es")], Record);
        phase.Restart();
        string manifest = Read(new Uri(ResourceRoot + "Art/artwork.json"));
        string? folder = ArtworkFolder.Resolve();
        string revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifest + "\n" + folder))) + ":" + typeof(SceneResources).Assembly.ManifestModule.ModuleVersionId;
        using var document = JsonDocument.Parse(manifest);
        var artwork = ImmutableDictionary.CreateBuilder<string, ArtworkSource>(StringComparer.Ordinal);
        // Only cards whose file is installed locally are registered; the rest draw the neutral placeholder face.
        if (folder != null)
            foreach (var entry in document.RootElement.EnumerateObject())
            {
                if (!entry.Value.TryGetProperty("images", out var images)) continue;
                string? Find(string format) => images.TryGetProperty(format, out var image) && image.GetString() is { } relative
                    ? ArtworkFolder.Locate(folder, relative) : null;
                if ((Find("webp") ?? Find("png")) is not { } path) continue;
                string credit = entry.Value.TryGetProperty("credit", out var c) ? c.GetString() ?? "" : "";
                artwork[entry.Name] = new(path, credit, revision);
            }
        Record("resources.art-manifest", phase.Elapsed.TotalMilliseconds);
        Record("resources.total", clock.Elapsed.TotalMilliseconds);
        return new(snapshots[0], snapshots[1], artwork.ToImmutable()) { ArtworkRoot = folder, ResourceAndProjectionMilliseconds = clock.ElapsedMilliseconds, Catalog = catalog, StartupStages = stages.ToImmutable() };
    }

    private static string Read(Uri uri) { using var input = AssetLoader.Open(uri); using var reader = new StreamReader(input); return reader.ReadToEnd(); }
}
