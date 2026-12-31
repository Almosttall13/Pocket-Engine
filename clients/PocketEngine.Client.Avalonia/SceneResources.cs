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
    private DeckCodeCards? _codes;
    /// <summary>Which card each number of a deck code is, and so which cards are reprints. Read on first use, from any thread.</summary>
    public DeckCodeCards DeckCodes => LazyInitializer.EnsureInitialized(ref _codes, () => SceneResources.DeckCodes(Catalog!));
    /// <summary>The local artwork folder in use, or null when none is installed (packaged art, if any, is then in use).</summary>
    public string? ArtworkRoot { get; init; }
}

public static class SceneResources
{
    public const string ResourceRoot = "avares://PocketEngine.Client.Avalonia/Assets/";
    /// <summary>The prepared match Developer's Restart prepared turn loads, and the preview verification galleries draw.</summary>
    public const string DefaultScenario = ClientScenarios.Default;
    /// <summary>The prepared match Start deals when the content carries it: a new match at its setup, before either opening placement.</summary>
    public const string NewMatchScenario = ClientScenarios.NewMatch;
    private static readonly Lazy<Task<PreparedScenes>> Prepared = new(() => Task.Run(() => LoadAsyncCore(null)));
    /// <summary>The content, with the start screen's table: empty, drawn from the default ruleset, before any match is dealt.</summary>
    public static Task<PreparedScenes> LoadAsync() => Prepared.Value;
    /// <summary>
    /// A separate load that reads the content again (packaged and local), previewing <paramref name="scenario"/>, or the empty start table
    /// when null. For verification.
    /// </summary>
    public static Task<PreparedScenes> LoadFreshAsync(string? scenario) => Task.Run(() => LoadAsyncCore(scenario));

    private static async Task<PreparedScenes> LoadAsyncCore(string? scenario)
    {
        var clock = Stopwatch.StartNew();
        var phase = Stopwatch.StartNew();
        var stages = ImmutableDictionary.CreateBuilder<string, double>();
        void Record(string name, double milliseconds) { stages[name] = milliseconds; StartupTrace.Stage(name, milliseconds); }
        var sets = Assets("Data/Cards/", ".json").Select(Read).ToArray();
        if (sets.Length == 0) throw new InvalidDataException("Packaged card catalog is missing.");
        // Every packaged ruleset and prepared match, plus any in a local content folder. Each match is played under the ruleset
        // its recording names, so nothing here picks a ruleset.
        string? content = ContentFolder.Resolve();
        var rules = Assets("Data/Rulesets/", ".json").Select(Read).Concat(ContentFolder.Files(content, "rulesets", ".json").Select(File.ReadAllText)).ToArray();
        var matches = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var uri in Assets("Data/Fixtures/", ".pocketmatch")) matches[Path.GetFileNameWithoutExtension(uri.AbsolutePath)] = Read(uri);
        foreach (string path in ContentFolder.Files(content, "matches", ".pocketmatch")) matches[Path.GetFileNameWithoutExtension(path)] = File.ReadAllText(path);
        // Decks for a new match, by file name: a local deck of the same name replaces the packaged one, as matches do.
        var decks = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var uri in Assets("Data/Decks/", ".json")) decks[Path.GetFileNameWithoutExtension(uri.AbsolutePath)] = Read(uri);
        foreach (string path in ContentFolder.Files(content, "decks", ".json")) decks[Path.GetFileNameWithoutExtension(path)] = File.ReadAllText(path);
        Record("resources.read", phase.Elapsed.TotalMilliseconds);
        var catalog = PreparedMatchCatalog.Load(sets, rules, null, matches, Record, decks, Read(new Uri(ResourceRoot + "Data/Ai/levels.json")));
        CultureInfo[] cultures = [CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("es")];
        phase.Restart();
        // The start screen replays nothing: it draws the empty table of the default ruleset until a match is dealt.
        var snapshots = scenario == null ? catalog.EmptyTable(cultures) : await catalog.PreviewAsync(scenario, cultures, Record);
        if (scenario == null) Record("preview.empty-table", phase.Elapsed.TotalMilliseconds);
        phase.Restart();
        string manifest = Read(new Uri(ResourceRoot + "Art/artwork.json"));
        string? folder = ArtworkFolder.Resolve();
        var artwork = RegisterArtwork(manifest, folder, folder == null ? HostFolders.PackagedArtwork : null);
        Record("resources.art-manifest", phase.Elapsed.TotalMilliseconds);
        Record("resources.total", clock.Elapsed.TotalMilliseconds);
        return new(snapshots[0], snapshots[1], artwork) { ArtworkRoot = folder, ResourceAndProjectionMilliseconds = clock.ElapsedMilliseconds, Catalog = catalog, StartupStages = stages.ToImmutable() };
    }

    /// <summary>
    /// Registers each manifest card whose WebP is present: in <paramref name="folder"/> when one is installed, otherwise in the
    /// host's <paramref name="packagedRoot"/> (avares://). Cards with neither draw the neutral placeholder face.
    /// </summary>
    public static ImmutableDictionary<string, ArtworkSource> RegisterArtwork(string manifest, string? folder, string? packagedRoot)
    {
        string? origin = folder ?? packagedRoot;
        var artwork = ImmutableDictionary.CreateBuilder<string, ArtworkSource>(StringComparer.Ordinal);
        if (origin == null) return artwork.ToImmutable();
        string revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifest + "\n" + origin))) + ":" + typeof(SceneResources).Assembly.ManifestModule.ModuleVersionId;
        using var document = JsonDocument.Parse(manifest);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            if (!entry.Value.TryGetProperty("images", out var images)) continue;
            // WebP is the only shipped art format; the "png" key names a master that the client never reads.
            if (!images.TryGetProperty("webp", out var image) || image.GetString() is not { } relative) continue;
            string? path = folder != null ? ArtworkFolder.Locate(folder, relative) : ArtworkFolder.LocatePackaged(packagedRoot!, relative);
            if (path == null) continue;
            string credit = entry.Value.TryGetProperty("credit", out var c) ? c.GetString() ?? "" : "";
            artwork[entry.Name] = new(path, credit, revision);
        }
        return artwork.ToImmutable();
    }

    /// <summary>Which card each number of a deck code is.</summary>
    public static DeckCodeCards DeckCodes(PreparedMatchCatalog catalog) => new(Read(new Uri(ResourceRoot + "Data/DeckCodes/card-map.json")), catalog);

    private static IEnumerable<Uri> Assets(string folder, string extension) => AssetLoader.GetAssets(new Uri(ResourceRoot + folder), null)
        .Where(uri => uri.AbsolutePath.EndsWith(extension, StringComparison.Ordinal)).OrderBy(uri => uri.AbsoluteUri, StringComparer.Ordinal);
    private static string Read(Uri uri) { using var input = AssetLoader.Open(uri); using var reader = new StreamReader(input); return reader.ReadToEnd(); }
}
