using PocketEngine.Client.Core;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The single owner of the process's resource ledger (Milestone 4 B5, TD-04). Every owner of image memory the client holds reserves through
/// <see cref="Ledger"/>: the process's artwork cache (<see cref="ClientHost.Artwork"/>), the printed-card bakes (<see cref="PrintedCards"/>),
/// the card parts (<see cref="CardParts"/>: decoded layers, tinted backgrounds and the kept grey texture), the scene text cache
/// (<see cref="SceneTextBlock"/>) and the pictures of the energy effects (<see cref="EnergyStreak"/>). The combined budget is the owner's (see the milestone page); each owner keeps its own cap inside it.
/// </summary>
public static class ResourceManager
{
    private const long MiB = 1024 * 1024;

    /// <summary>
    /// The combined budget on Android: every owner together. The owner set 96 MiB on 2026-12-17: the Moto G Power peaked at 53.9 MiB in the
    /// publication-burst workload, and the rest is room for assets that do not exist yet (backgrounds, coins) and larger decks and Benches.
    /// </summary>
    public const long AndroidBudgetBytes = 96 * MiB;
    /// <summary>The combined budget elsewhere (Windows, Linux): the 64 MiB artwork cap plus room for the bakes, parts and text.</summary>
    public const long DesktopBudgetBytes = 128 * MiB;
    /// <summary>The text cache's own cap (unchanged from before B5).</summary>
    public const long TextCacheLimitBytes = 2 * MiB;

    /// <summary>The process's ledger.</summary>
    public static ResourceLedger Ledger { get; } = new(OperatingSystem.IsAndroid() ? AndroidBudgetBytes : DesktopBudgetBytes,
        new Dictionary<ResourceOwner, long> { [ResourceOwner.TextCache] = TextCacheLimitBytes });

    /// <summary>The ledger now.</summary>
    public static ResourceLedgerSnapshot Snapshot() => Ledger.Snapshot();

    /// <summary>
    /// Where an owner's own count of what it holds differs from what the ledger counts for it: empty when no memory is held outside the ledger.
    /// <paramref name="artwork"/> are the artwork caches that reserve through the process ledger (each one's owned and reserved bytes). Read it
    /// on the UI thread when no decode is running; the text cache is an estimate, compared with its own estimate. Checks.
    /// </summary>
    public static IReadOnlyList<string> Unaccounted(params ArtworkCache[] artwork)
    {
        var ledger = Ledger.Snapshot();
        var problems = new List<string>();
        long art = artwork.Where(c => ReferenceEquals(c.Ledger, Ledger)).Sum(c => { var m = c.Metrics; return m.OwnedBytes + m.ReservedBytes; });
        Compare(ResourceOwner.Artwork, art);
        Compare(ResourceOwner.PrintedBakes, PrintedCards.HeldBytes);
        Compare(ResourceOwner.CardParts, CardParts.Default.HeldBytes);
        Compare(ResourceOwner.TextCache, SceneTextBlock.Metrics.EstimatedBytes);
        Compare(ResourceOwner.Effects, EnergyStreak.HeldBytes);
        if (ledger.Underflows > 0) problems.Add(ledger.Underflows + " releases of more than an owner held");
        return problems;

        void Compare(ResourceOwner owner, long own)
        {
            long counted = ledger[owner].HeldBytes;
            if (counted != own) problems.Add($"{owner}: holds {own} bytes, the ledger counts {counted}");
        }
    }

    /// <summary>
    /// Lets go of everything no one holds: the artwork cache's idle art, every bake not on screen, the card parts, the text cache's unused
    /// runs and the energy effects' pictures (checks, and a host that is going away). UI thread. Bakes and runs still on screen stay counted until their faces let go.
    /// </summary>
    public static void ReleaseIdle()
    {
        PrintedCards.Clear();
        CardParts.Default.ReleasePixels();
        SceneTextBlock.ClearCache();
        Ledger.ReclaimIdle(long.MaxValue);
    }
}
