using System.Buffers.Binary;
using System.Text.Json;
using PocketEngine.Client;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckArtworkMemory()
    {
        string parent = Path.GetFullPath("TestResults/image-memory/fixtures");
        string root = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "png"));
        Directory.CreateDirectory(Path.Combine(root, "assets"));
        try
        {
            using (var bitmap = new Bitmap(400, 560)) bitmap.Save(Path.Combine(root, "png", "0.png"));
            for (int i = 1; i < 20; i++) File.Copy(Path.Combine(root, "png", "0.png"), Path.Combine(root, "png", $"{i}.png"));
            using (var fallback = new Bitmap(20, 20)) fallback.Save(Path.Combine(root, "assets", "asset-missing.png"));
            File.WriteAllText(Path.Combine(root, "artwork.json"), JsonSerializer.Serialize(Enumerable.Range(0, 20)
                .ToDictionary(i => i.ToString(), i => new { images = new { png = $"png/{i}.png" } })));
            CheckCallerAccounting(root);
            CheckEvictionAndProviderDisposal(root);
            CheckDecodeRetirement(root);
            CheckAccountingFailures(root);
            CheckStaleOwnedPreview(root);
            CheckMaximumSource(root);
            CheckProviderStop(root);
            Console.WriteLine("ok - " + QuickFixCatalog.Artwork);
        }
        finally
        {
            Require(Path.GetFullPath(root).StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "fixture cleanup stays in its named directory");
            Directory.Delete(root, recursive: true);
        }
    }

    private static void CheckProviderStop(string root)
    {
        var provider = new LocalCardArtwork(root);
        using (var owned = LoadOwned(provider)) { }
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        provider.DecodeReservedForTest = () => { entered.Set(); release.Wait(); };
        var active = provider.LoadAsync("2", new Size(400, 560), CancellationToken.None);
        Require(entered.Wait(TimeSpan.FromSeconds(5)), "provider decode entered");
        var queued = provider.LoadAsync("3", new Size(400, 560), CancellationToken.None);
        var close = provider.DisposeAsync().AsTask();
        try
        {
            WaitForTask(queued, "provider shutdown cancels a queued request without caller cancellation");
            Require(queued.Result == null && !close.IsCompleted && provider.MemoryUsage.CacheBytes > 0,
                "unavailable queued result; native work and cache remain owned until drain");
        }
        finally { release.Set(); }
        WaitForTask(active, "accepted native decode finishes safely");
        WaitForTask(close, "cache released after active work");
        Require(active.Result == null && provider.MemoryUsage.TotalBytes == 0 && provider.MemoryUsage.ActiveRequests == 0,
            "retired native result discarded and all images released");
        Require(ReferenceEquals(close, provider.DisposeAsync().AsTask()), "provider retirement is idempotent");
        Require(provider.LoadAsync("1", new Size(10, 10), CancellationToken.None).GetAwaiter().GetResult() == null,
            "closed provider returns unavailable");
    }

    private static OwnedArtwork LoadOwned(LocalCardArtwork provider, string key = "0", Size? size = null)
    {
        var task = provider.LoadAsync(key, size ?? new Size(100, 140), CancellationToken.None);
        WaitForTask(task, "owned artwork load");
        return task.Result ?? throw new InvalidOperationException("Expected an owned artwork image");
    }

    private static void CheckCallerAccounting(string root)
    {
        using var provider = new LocalCardArtwork(root);
        using var first = LoadOwned(provider);
        using var second = LoadOwned(provider);
        const long bytes = 100 * 140 * 4;
        var memory = provider.MemoryUsage;
        Require(memory.CacheBytes == bytes && memory.OutstandingBytes == bytes * 2 && memory.OutstandingImages == 2
            && memory.CacheEntries == 1 && memory.InFlightBytes == 0, "cache and caller clones have separate exact 32bpp payloads");
        Require(!ReferenceEquals(first.Bitmap, second.Bitmap), "the cache never shares a caller bitmap");
        first.Dispose(); first.Dispose();
        Require(provider.MemoryUsage.OutstandingBytes == bytes && provider.MemoryUsage.OutstandingImages == 1, "a repeated handle disposal releases once");
        _ = second.Bitmap.GetPixel(0, 0);
        Console.WriteLine("ok - artwork memory: separate cache/caller bytes, independent clones and idempotent ownership release");
    }

    private static void CheckEvictionAndProviderDisposal(string root)
    {
        using var provider = new LocalCardArtwork(root);
        var held = new List<OwnedArtwork>();
        try
        {
            for (int i = 0; i < 20; i++) held.Add(LoadOwned(provider, i.ToString(), new Size(400, 560)));
            var memory = provider.MemoryUsage;
            Require(memory.CacheBytes <= LocalCardArtwork.DecodedCacheLimit && memory.Evictions > 0
                && memory.OutstandingBytes == 20L * 400 * 560 * 4, "eviction accounts for all retained clones");
            _ = held[0].Bitmap.GetPixel(0, 0);
            provider.Dispose(); provider.Dispose();
            Require(provider.MemoryUsage.CacheBytes == 0 && provider.MemoryUsage.OutstandingImages == 20,
                "provider disposal must not pretend caller-owned copies are released");
            _ = held[0].Bitmap.GetPixel(0, 0);
        }
        finally { foreach (var image in held) image.Dispose(); }
        Require(provider.MemoryUsage.TotalBytes == 0, "the final caller release clears the disposed provider's ledger");
        Console.WriteLine("ok - artwork memory: eviction and provider shutdown preserve live caller ownership, then reach zero");
    }

    private static void CheckDecodeRetirement(string root)
    {
        using var provider = new LocalCardArtwork(root);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        provider.DecodeReservedForTest = () => { entered.Set(); release.Wait(); };
        var first = provider.LoadAsync("0", new Size(400, 560), CancellationToken.None);
        WaitFor(() => entered.IsSet, "reserved decode to begin");
        using var cancellation = new CancellationTokenSource();
        var queued = provider.LoadAsync("1", new Size(400, 560), cancellation.Token);
        try
        {
            var memory = provider.MemoryUsage;
            Require(memory.InFlightBytes == 400L * 560 * 12 && memory.ActiveDecodes == 1 && memory.QueuedRequests == 1,
                "source/destination capacity is reserved before allocation; a queued request reserves no image payload");
            cancellation.Cancel();
            try { queued.GetAwaiter().GetResult(); throw new InvalidOperationException("queued request was not cancelled"); }
            catch (OperationCanceledException) { }
            provider.Dispose();
            Require(provider.MemoryUsage.InFlightBytes > 0, "close cannot erase active decode reservations");
        }
        finally { release.Set(); }
        WaitForTask(first, "decode to drain after provider disposal");
        Require(first.Result == null && provider.MemoryUsage.TotalBytes == 0 && provider.MemoryUsage.ActiveDecodes == 0 && provider.MemoryUsage.ActiveRequests == 0
            && provider.MemoryUsage.QueuedRequests == 0, "late decode is discarded and every reservation/queue count unwinds");
        Console.WriteLine("ok - artwork memory: active decode reservations, queued cancellation and close-during-decode balance");
    }

    private static void CheckAccountingFailures(string root)
    {
        using var provider = new LocalCardArtwork(root);
        provider.BeforeCloneForTest = () => throw new InvalidOperationException("injected clone failure");
        var failed = provider.LoadAsync("0", new Size(100, 140), CancellationToken.None);
        WaitFor(() => failed.IsCompleted, "injected clone failure");
        try { failed.GetAwaiter().GetResult(); throw new InvalidOperationException("clone should fail"); }
        catch (InvalidOperationException error) when (error.Message == "injected clone failure") { }
        Require(provider.MemoryUsage.TotalBytes == 0, "failed clone releases its own reservation and decoded result");
        provider.BeforeCloneForTest = null;
        provider.Metrics = new PocketEngine.Util.OperationMetrics { Observer = _ => throw new InvalidOperationException("sink failure") };
        using (var image = LoadOwned(provider)) Require(provider.Metrics.ObserverFailures > 0, "throwing diagnostics are isolated");
        Require(provider.MemoryUsage.OutstandingBytes == 0 && provider.MemoryUsage.InFlightBytes == 0, "sink failure cannot lose ownership accounting");

        using var malformed = new LocalCardArtwork(root);
        malformed.DecodeReservedForTest = () => throw new ArgumentException("injected native decode failure");
        var decode = malformed.LoadAsync("0", new Size(100, 140), CancellationToken.None);
        WaitForTask(decode, "decode failure and fallback failure");
        Require(decode.Result == null && malformed.MemoryUsage.TotalBytes == 0 && malformed.MemoryUsage.ActiveDecodes == 0,
            "decode failure and failed fallback leave no reservation");
        Console.WriteLine("ok - artwork memory: clone/decode/fallback failures and throwing metric sinks balance ownership");
    }

    private static void CheckStaleOwnedPreview(string root)
    {
        using var provider = new LocalCardArtwork(root);
        using var preview = new ArtworkPreview("ownership-preview");
        preview.CreateControl();
        var old = LoadOwned(provider);
        var pending = new TaskCompletionSource<OwnedArtwork?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stale = preview.ShowAsync(_ => pending.Task);
        var current = preview.ShowAsync(token => provider.LoadAsync("1", new Size(100, 140), token));
        WaitForTask(current, "current owned preview");
        pending.SetResult(old);
        WaitForTask(stale, "stale owned preview");
        Require(provider.MemoryUsage.OutstandingImages == 1, "a stale completion disposes its owned handle");
        WaitForTask(preview.ShowAsync(null), "preview clear");
        Require(provider.MemoryUsage.OutstandingBytes == 0, "clearing a PictureBox also releases its owned handle");
        Console.WriteLine("ok - artwork memory: stale preview rejection and control replacement release caller bytes");
    }

    private static void CheckMaximumSource(string root)
    {
        string path = Path.Combine(root, "png", "19.png");
        using (var large = new Bitmap(2000, 2000)) large.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        using var provider = new LocalCardArtwork(root);
        using (var image = LoadOwned(provider, "19", new Size(2000, 2000)))
        {
            Require(provider.MemoryUsage.PeakInFlightBytes == 48_000_000 && provider.MemoryUsage.OutstandingBytes == 16_000_000,
                "maximum accepted source reserves 64bpp source plus 32bpp destination without hiding the caller copy");
        }
        provider.Dispose();
        Require(provider.MemoryUsage.TotalBytes == 0, "maximum-size source releases all accounted payload");
        byte[] invalid = new byte[24];
        new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(invalid, 0);
        "IHDR"u8.CopyTo(invalid.AsSpan(12));
        BinaryPrimitives.WriteInt32BigEndian(invalid.AsSpan(16), 2001);
        BinaryPrimitives.WriteInt32BigEndian(invalid.AsSpan(20), 2000);
        File.WriteAllBytes(path, invalid);
        using var oversize = new LocalCardArtwork(root);
        using var fallback = LoadOwned(oversize, "19");
        Require(fallback.Size == new Size(20, 20) && oversize.MemoryUsage.PeakInFlightBytes < 10_000,
            "an oversized header is rejected before reserving/decoding its source");
        Console.WriteLine("ok - artwork memory: maximum-source reservation and pre-decode pixel-limit rejection");
    }
}
