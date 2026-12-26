using System.Collections.Immutable;

namespace PocketEngine.App.Presentation;

public sealed partial class BattlefieldProjector
{
    /// <summary>Every card of the database as printed, in set and number order: series by series, a series' promos after its sets.</summary>
    public ImmutableArray<LibraryCard> Library() =>
        [.. cards.All().Select(card => new LibraryCard(Card("library:" + card.Key, card.Key), LibrarySet(card.SetId), card.Id[(card.Id.LastIndexOf('-') + 1)..]))
            .OrderBy(card => IsPromo(card.SetId) ? card.SetId[^1] : card.SetId[0]).ThenBy(card => IsPromo(card.SetId)).ThenBy(card => card.SetId, StringComparer.Ordinal)
            .ThenBy(card => card.Number.Length).ThenBy(card => card.Number, StringComparer.Ordinal).ThenBy(card => card.Key, StringComparer.Ordinal)];

    private static bool IsPromo(string set) => set.StartsWith("P-", StringComparison.Ordinal);

    /// <summary>One spelling for a set the card data writes in two ways ("A1a" and "A1A"): the part after the series and its number is small.</summary>
    private static string LibrarySet(string set) => IsPromo(set) || set.Length < 3 ? set : set[..2] + set[2..].ToLowerInvariant();
}
