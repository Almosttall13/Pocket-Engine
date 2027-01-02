using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// The real card database, loaded once per process. Loading parses and validates every card file, which used to be repeated on every step of a game; a test that only
/// READS cards shares these. A test that adds, edits or tampers with cards must load its own copy (<c>CardDatabase.FromDirectory</c>) - never mutate a shared one.
/// </summary>
internal static class TestData
{
    private static readonly Lazy<CardDatabase> _all = new(LoadAll);
    private static readonly Lazy<CardDatabase> _released = new(() => CardDatabase.FromDirectory(Path.Combine(World.RepoRoot(), "data", "cards")));
    private static readonly Lazy<CardDatabase> _desugared = new(() => CardDatabase.FromDirectory(Path.Combine(World.RepoRoot(), "data", "cards-desugared")));

    /// <summary>
    /// The prints of <see cref="MissingVariantCards"/> and <see cref="MissingCardEffectTests"/> come last, wherever their files are: a test that takes "the first card named X" means the print it was written for.
    /// </summary>
    internal static CardDatabase LoadAll()
    {
        var folder = Path.Combine(World.RepoRoot(), "data", "cards");
        var later = MissingVariantCards.Ids.Select(key => key[(key.IndexOf(':') + 1)..]).Concat(MissingCardEffectTests.Ids).Select(id => id.ToLowerInvariant()).ToHashSet();
        bool Later(string path) => later.Contains(Path.GetFileNameWithoutExtension(path) is var stem && stem.LastIndexOf("-p-", StringComparison.Ordinal) is > 0 and var at ? stem[..at] : "");
        return CardDatabase.FromFiles(Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories).OrderBy(Later).ThenBy(p => p, StringComparer.Ordinal), TagVocabulary.FromFile(Path.Combine(World.RepoRoot(), "data", "vocabulary", "tags.json")));
    }

    /// <summary>Every card, including the review-needed and work-in-progress folders. Shared: do not modify.</summary>
    public static CardDatabase All => _all.Value;
    /// <summary>Only released cards. Shared: do not modify.</summary>
    public static CardDatabase Released => _released.Value;
    /// <summary>The desugared (canonical) form of the released cards. Shared: do not modify.</summary>
    public static CardDatabase Desugared => _desugared.Value;

    /// <summary>The files of the released cards, for a catalog that loads their text.</summary>
    public static IEnumerable<string> ReleasedCardFiles()
    {
        string cards = Path.Combine(World.RepoRoot(), "data/cards");
        return Directory.GetFiles(cards, "*.json", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(cards, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0] is not (CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder))
            .Order(StringComparer.Ordinal);
    }

    /// <summary>The ordered deck pool used to record the event and arena baselines.</summary>
    internal static IReadOnlyList<DeckList> LoadBaselineDecks() =>
        new[] { "honey-gather", "mega-greninja-ex", "mega-mewtwo-x-ex", "mega-tyranitar-ex", "pikachu-ex", "rabbit-jumping" }
            .Select(id => DeckList.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "decks", id + ".json"))).ToArray();
}
