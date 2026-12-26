using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Milestone 4 B5, end to end on the process ledger: memory given back across owners, both when the owner asked can let go at once and when
/// it can only let go later on its own thread, and the denied owner trying again without anything else happening.
/// <list type="number">
/// <item>Deferred: idle bakes fill the combined budget; a Full art decode on the decoder thread is denied, the bakes (UI thread only) let go
/// later, and the art on screen retries by itself and draws, inside the budget.</item>
/// <item>Immediate: idle art fills the budget; a bake on the UI thread is charged, the artwork cache lets its idle art go at once, and once
/// the parts the bake was drawn from go (they are always charged, and may pass the budget meanwhile) what is left fits the budget.</item>
/// </list>
/// Before them, pictures that follow each other, as in a scrolled list, are decoded into the rasters of earlier ones, look the same, and stay charged.
/// Both end with nothing outside the ledger and teardown to zero for every owner.
/// </summary>
public static class LedgerChecks
{
    private const long MiB = 1024 * 1024;

    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        PocketEngine.Client.Avalonia.App.SetSurfaceActive(true);
        var ledger = ResourceManager.Ledger;
        long budget = ledger.BudgetBytes;
        var basis = scenes.English.Player.Active.Pokemon ?? throw new InvalidOperationException("The prepared scene has no Active Pokémon.");
        var art = scenes.Artwork.OrderBy(p => p.Key, StringComparer.Ordinal).First().Value;
        var cache = new ArtworkCache(16 * MiB, 4 * MiB, ledger: ledger);
        Window? window = null;
        try
        {
            ResourceManager.ReleaseIdle(); Settle();
            Require(ledger.HeldBytes == 0, "The ledger was not empty before the checks.");
            Reuse(scenes, ledger);

            // 1. Deferred give-back: idle bakes fill the budget, the decoder is denied, the bakes let go on the UI thread, the art retries.
            int width = PrintedCards.Bucket(10_000); // the construction width: the largest bake
            for (int i = 0; i < 3; i++) PrintedCards.Release(PrintedCards.Lease(basis with { DefinitionKey = "ledger:" + i }, false, width));
            Until(() => !PrintedCards.Busy && ledger.Held(ResourceOwner.CardParts) == 0); // the parts go when the bake queue is empty
            long bakes = ledger.Held(ResourceOwner.PrintedBakes);
            int baked = PrintedCards.HeldCount;
            Require(baked == 3 && bakes > 3 * MiB && ledger.HeldBytes == bakes, $"Three idle bakes should be all the ledger holds: {baked} bakes, {System.Text.Json.JsonSerializer.Serialize(ledger.Snapshot())}");
            ledger.SetBudget(bakes + MiB); // a Full art decode plans more than 1 MiB, so it fits only once bakes are given back
            ledger.ResetPeaks();
            var before = ledger.Snapshot();
            var results = new List<ArtworkResultKind?>();
            var image = new LeasedArtwork(cache, art, () => true, priority: ArtworkPriority.Full) { Width = 300, Height = 185 };
            image.ResultChanged += () => results.Add(image.LastResult);
            window = new Window { Width = 360, Height = 640, Content = image };
            window.Show();
            Until(() => image.HasArtwork);
            var after = ledger.Snapshot();
            Require(results.Contains(ArtworkResultKind.BudgetUnavailable), "The first decode should be denied by the combined budget: " + string.Join(",", results));
            Require(results[^1] == ArtworkResultKind.Ready, "The art did not retry by itself after the bakes let go.");
            Require(after[ResourceOwner.Artwork].Denials > before[ResourceOwner.Artwork].Denials, "The ledger did not count the artwork's denial.");
            Require(PrintedCards.HeldCount < baked && after[ResourceOwner.PrintedBakes].HeldBytes < bakes, "The idle bakes were not given back.");
            Require(after.PeakBytes <= after.BudgetBytes && after.Overdrafts == before.Overdrafts, "The combined budget was passed.");
            cache.WhenIdleAsync().Wait();
            var unaccounted = ResourceManager.Unaccounted(cache);
            Require(unaccounted.Count == 0, "Memory outside the ledger after the retry: " + string.Join("; ", unaccounted));
            Console.WriteLine($"Ledger: deferred give-back: art denied with {bakes / (double)MiB:0.0} MiB of idle bakes in a {after.BudgetBytes / (double)MiB:0.0} MiB budget; " +
                $"{baked - PrintedCards.HeldCount} bakes let go on the UI thread; the art retried by itself and drew ({string.Join(" > ", results)}).");

            // 2. Immediate give-back: the art goes idle in the cache and fills the budget; a bake charged on the UI thread takes its room.
            window.Close(); window = null; Settle();
            PrintedCards.Clear(); Settle();
            var idle = cache.Metrics;
            Require(idle.CacheBytes > 0 && idle.LiveLeases == 0 && ledger.Held(ResourceOwner.Artwork) == idle.OwnedBytes, "The art should be idle in the cache.");
            // Room for the bake (its full-size drawing and a tiny scaled copy) only if about half the idle art goes: the drawing is charged
            // first, so the art must be given back then, before the parts the bake draws from (which are always charged) are decoded.
            var size = CardParts.Default.Size;
            int tiny = PrintedCards.Bucket(1);
            long needed = (long)(int)size.Width * (int)size.Height * 4 + (long)tiny * (int)Math.Round(tiny * size.Height / size.Width) * 4;
            ledger.SetBudget(ledger.HeldBytes - idle.OwnedBytes / 2 + needed);
            ledger.ResetPeaks();
            before = ledger.Snapshot();
            var bake = PrintedCards.Lease(basis with { DefinitionKey = "ledger:charged" }, false, tiny);
            after = ledger.Snapshot();
            Require(cache.Metrics.OwnedBytes == 0 && after[ResourceOwner.Artwork].ReclaimedBytes > before[ResourceOwner.Artwork].ReclaimedBytes,
                "The artwork cache did not give its idle art back at once.");
            PrintedCards.Release(bake);
            Until(() => !PrintedCards.Busy && ledger.Held(ResourceOwner.CardParts) == 0);
            Require(ledger.HeldBytes <= ledger.BudgetBytes, "Once the parts went, the bake and what was left should fit the budget.");
            unaccounted = ResourceManager.Unaccounted(cache);
            Require(unaccounted.Count == 0, "Memory outside the ledger after the charge: " + string.Join("; ", unaccounted));
            Console.WriteLine($"Ledger: immediate give-back: a bake charged on the UI thread took the room of {idle.OwnedBytes / (double)MiB:0.0} MiB of idle art at once.");
        }
        finally
        {
            window?.Close();
            cache.Dispose(); cache.WhenIdleAsync().Wait();
            ledger.SetBudget(budget);
            Until(() => { ResourceManager.ReleaseIdle(); return ledger.HeldBytes == 0; });
        }
        var end = ledger.Snapshot();
        Require(end.Owners.All(o => o.HeldBytes == 0) && end.Underflows == 0, "Teardown left bytes in the ledger.");
        Console.WriteLine("Ledger: deferred and immediate give-back across owners, retry without a rebuild, nothing outside the ledger and teardown to zero passed.");
    }

    /// <summary>A small cache under a long run of pictures: rasters are used again, the garbage collector hears of few, and each picture is what a new raster would hold.</summary>
    private static void Reuse(PreparedScenes scenes, ResourceLedger ledger)
    {
        var pictures = scenes.Artwork.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value).Distinct().Take(60).ToArray();
        using var small = new ArtworkCache(16 * MiB, MiB, ledger: ledger);
        GC.Collect(); int collected = GC.CollectionCount(2);
        foreach (var picture in pictures) Get(small, picture).Dispose();
        collected = GC.CollectionCount(2) - collected;
        var metrics = small.Metrics;
        Require(metrics.Reused > pictures.Length / 2, $"Only {metrics.Reused} of {pictures.Length} pictures were decoded into an earlier one's raster.");
        Require(collected <= 2, $"{pictures.Length} pictures in a row made the garbage collector collect everything {collected} times.");
        Require(ledger.Held(ResourceOwner.Artwork) == metrics.OwnedBytes && metrics.CacheBytes == metrics.OwnedBytes, "The rasters kept for reuse are not charged as idle.");
        // The last pictures, once from used rasters and once from new ones.
        foreach (var picture in pictures[^4..])
        {
            using var fresh = new ArtworkCache(16 * MiB, MiB);
            using var expected = Get(fresh, picture); using var actual = Get(small, picture);
            Require(expected.Content == actual.Content && Pixels(expected).SequenceEqual(Pixels(actual)), "A picture in a used raster differs from the same one in a new raster.");
        }
        ledger.ReclaimIdle(long.MaxValue);
        Require(small.Metrics.OwnedBytes == 0 && ledger.Held(ResourceOwner.Artwork) == 0, "The rasters kept for reuse were not given back when memory was asked for.");
        Console.WriteLine($"Ledger: {metrics.Reused} of {pictures.Length} pictures in a row were decoded into the raster of an earlier one, with {collected} full garbage collections; they are pixel for pixel the same, charged, and given back when asked.");

        static ArtworkLease Get(ArtworkCache cache, ArtworkSource source)
        {
            var asked = cache.RequestAsync(source, 400, middle: .86); Until(() => asked.IsCompleted);
            return asked.Result.Lease ?? throw new InvalidOperationException("No picture: " + asked.Result.Kind);
        }
        static byte[] Pixels(ArtworkLease lease)
        {
            using var buffer = ((global::Avalonia.Media.Imaging.WriteableBitmap)lease.Pixels).Lock();
            byte[] pixels = new byte[buffer.RowBytes * buffer.Size.Height];
            System.Runtime.InteropServices.Marshal.Copy(buffer.Address, pixels, 0, pixels.Length);
            return pixels;
        }
    }

    private static void Settle() { for (int i = 0; i < 20; i++) Pump(); }
    private static void Until(Func<bool> ready, int timeout = 20000)
    {
        var clock = Stopwatch.StartNew();
        while (!ready()) { Pump(); if (clock.ElapsedMilliseconds > timeout) throw new TimeoutException("Ledger check timed out."); }
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
