using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using PocketEngine.App;

namespace PocketEngine.Client;

internal interface ICardArtwork : IDisposable
{
    ViewScope? Scope => null;
    bool IsCurrent(ViewScope? scope) => true;
    string? Credit(string artworkKey);
    Task<OwnedArtwork?> LoadAsync(string artworkKey, Size bounds, CancellationToken cancellation);
    Task<OwnedArtwork?> LoadStatusAsync(string status, CancellationToken cancellation);
}

/// <summary>Decodes requested PNGs off the UI thread and returns caller-owned bitmaps.</summary>
internal sealed class LocalCardArtwork : ICardArtwork, IAsyncDisposable
{
    internal const long DecodedCacheLimit = 16 * 1024 * 1024;
    private readonly ArtworkMemory _memory = new();
    internal ClientMetrics? Metrics { get => _memory.Metrics; set => _memory.Metrics = value; }
    internal ArtworkMemorySnapshot MemoryUsage => _memory.Snapshot;
    internal Action? DecodeReservedForTest { get; set; }
    internal Action? BeforeCloneForTest { get; set; }
    private const int SourcePixelLimit = 4_000_000;
    private readonly string _root;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _decoder = new(1);
    private readonly object _cacheLock = new();
    private readonly LinkedList<Cached> _cache = new();
    private long _cacheBytes;
    private volatile bool _disposed;
    private readonly object _requestGate = new();
    private int _requests;
    private bool _stopping;
    private readonly TaskCompletionSource _requestsDrained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _closing = new();
    private Task? _cleanup;

    private sealed record Entry(string Path, string? Credit);
    private sealed record Cached(string Path, Size Bounds, Bitmap Image)
    {
        public long Bytes => (long)Image.Width * Image.Height * 4;
    }

    public LocalCardArtwork(string root)
    {
        _root = root;
        try
        {
            using var manifest = File.OpenRead(Path.Combine(root, "artwork.json"));
            using var json = JsonDocument.Parse(manifest);
            foreach (var card in json.RootElement.EnumerateObject())
            {
                if (card.Value.ValueKind != JsonValueKind.Object ||
                    !card.Value.TryGetProperty("images", out var images) || images.ValueKind != JsonValueKind.Object ||
                    !images.TryGetProperty("png", out var png) || png.ValueKind != JsonValueKind.String) continue;
                string relative = png.GetString()!;
                // Set folders are valid; empty/dot segments, Win32 normalization,
                // alternate streams and rooted paths must not escape the art pack.
                if (!relative.StartsWith("png/", StringComparison.Ordinal) ||
                    !relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                    !relative[4..^4].Split('/').All(segment => segment.Length > 0
                        && segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))) continue;
                string? credit = card.Value.TryGetProperty("credit", out var label) && label.ValueKind == JsonValueKind.String
                    ? label.GetString() : null;
                _entries.TryAdd(card.Name, new Entry(relative, credit));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            Trace.TraceInformation("Card artwork manifest unavailable: {0}", error.Message);
        }
    }

    public string? Credit(string artworkKey) => _entries.GetValueOrDefault(artworkKey)?.Credit;

    internal (long Bytes, int Entries) CacheUsage
    {
        get { lock (_cacheLock) return (_cacheBytes, _cache.Count); }
    }

    public Task<OwnedArtwork?> LoadAsync(string artworkKey, Size bounds, CancellationToken cancellation) =>
        TrackAsync(token => LoadCardAsync(artworkKey, bounds, token), cancellation);

    public Task<OwnedArtwork?> LoadStatusAsync(string status, CancellationToken cancellation) =>
        TrackAsync(token => LoadStatusCoreAsync(status, token), cancellation);

    private async Task<OwnedArtwork?> TrackAsync(Func<CancellationToken, Task<OwnedArtwork?>> load, CancellationToken cancellation)
    {
        CancellationTokenSource linked;
        lock (_requestGate)
        {
            if (_stopping) return null;
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _closing.Token);
            _requests++;
        }
        try
        {
            var image = await load(linked.Token).ConfigureAwait(false);
            if (_disposed) { image?.Dispose(); return null; }
            return image;
        }
        catch (OperationCanceledException) when (_disposed) { return null; }
        finally
        {
            linked.Dispose();
            lock (_requestGate)
                if (--_requests == 0 && _stopping) _requestsDrained.TrySetResult();
        }
    }

    private async Task<OwnedArtwork?> LoadCardAsync(string artworkKey, Size bounds, CancellationToken cancellation)
    {
        _memory.Change(requests: 1);
        try
        {
            if (_entries.TryGetValue(artworkKey, out var entry) &&
                await LoadPathAsync(entry.Path, bounds, cancellation).ConfigureAwait(false) is { } image) return image;
            return await LoadPathAsync("assets/asset-missing.png", bounds, cancellation).ConfigureAwait(false);
        }
        finally { _memory.Change(requests: -1); }
    }

    private async Task<OwnedArtwork?> LoadStatusCoreAsync(string status, CancellationToken cancellation)
    {
        string? icon = status.ToLowerInvariant() switch
        {
            "burned" => "burn",
            "confused" => "confusion",
            "paralyzed" => "paralysis",
            "poisoned" => "poison",
            "asleep" => "sleep",
            _ => null,
        };
        if (icon == null) return null;
        _memory.Change(requests: 1);
        try { return await LoadPathAsync($"assets/asset-status-{icon}.png", new Size(22, 22), cancellation).ConfigureAwait(false); }
        finally { _memory.Change(requests: -1); }
    }

    private async Task<OwnedArtwork?> LoadPathAsync(string relative, Size bounds, CancellationToken cancellation)
    {
        _memory.Change(queued: 1);
        try
        {
            using (Metrics?.Measure("artwork.queue_wait") ?? default)
                await _decoder.WaitAsync(cancellation).ConfigureAwait(false);
        }
        finally { _memory.Change(queued: -1); }
        try
        {
            return await Task.Run(() => Load(relative, bounds, cancellation), cancellation).ConfigureAwait(false);
        }
        finally { _decoder.Release(); }
    }

    private OwnedArtwork? Load(string relative, Size bounds, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        lock (_cacheLock)
        {
            using var lookup = Metrics?.Measure("artwork.lookup") ?? default;
            if (_disposed) return null;
            for (var node = _cache.First; node != null; node = node.Next)
            {
                if (node.Value.Path != relative || node.Value.Bounds != bounds) continue;
                _cache.Remove(node);
                _cache.AddFirst(node);
                return CloneOwned(node.Value.Image, node.Value.Bytes);
            }
        }

        var bitmap = Decode(Path.Combine(_root, relative), bounds);
        if (bitmap == null) return null;
        long bytes = (long)bitmap.Width * bitmap.Height * 4;
        bool consumed = false;
        try
        {
            lock (_cacheLock)
            {
                if (_disposed || cancellation.IsCancellationRequested) return null;
                var entry = new Cached(relative, bounds, bitmap);
                if (bytes > DecodedCacheLimit)
                {
                    var owned = Own(bitmap, bytes);
                    _memory.Change(caller: bytes, flight: -bytes, images: 1);
                    consumed = true;
                    return owned;
                }
                // Evict before allocating a caller copy, reducing the transient clone peak.
                while (_cacheBytes + bytes > DecodedCacheLimit && _cache.Last is { } tail)
                {
                    long evictedBytes = tail.Value.Bytes;
                    _cacheBytes -= evictedBytes;
                    tail.Value.Image.Dispose();
                    _cache.RemoveLast();
                    _memory.Change(cache: -evictedBytes, entries: -1, evictions: 1);
                }
                var copy = CloneOwned(bitmap, bytes);
                try { _cache.AddFirst(entry); }
                catch { copy.Dispose(); throw; }
                _cacheBytes += bytes;
                _memory.Change(cache: bytes, flight: -bytes, entries: 1);
                consumed = true;
                return copy;
            }
        }
        finally
        {
            if (!consumed) { bitmap.Dispose(); _memory.Change(flight: -bytes); }
        }
    }

    private OwnedArtwork Own(Bitmap bitmap, long bytes)
    {
        var memory = _memory; // a live caller handle retains the small ledger, not the provider/cache
        return new OwnedArtwork(bitmap, () => memory.Change(caller: -bytes, images: -1));
    }

    private OwnedArtwork CloneOwned(Bitmap source, long bytes)
    {
        _memory.Change(flight: bytes);
        bool transferred = false;
        Bitmap? copy = null;
        try
        {
            BeforeCloneForTest?.Invoke();
            copy = (Bitmap)source.Clone();
            var result = Own(copy, bytes);
            _memory.Change(caller: bytes, flight: -bytes, images: 1);
            transferred = true;
            return result;
        }
        finally { if (!transferred) { copy?.Dispose(); _memory.Change(flight: -bytes); } }
    }

    private Bitmap? Decode(string path, Size bounds)
    {
        using var timing = Metrics?.Measure("artwork.decode") ?? default;
        try
        {
            using var file = File.OpenRead(path);
            Span<byte> header = stackalloc byte[24];
            file.ReadExactly(header);
            if (!header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
                !header.Slice(12, 4).SequenceEqual("IHDR"u8)) return null;
            int width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
            int height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
            if (width <= 0 || height <= 0 || (long)width * height > SourcePixelLimit) return null;
            file.Position = 0;
            double scale = Math.Min(1, Math.Min((double)bounds.Width / width, (double)bounds.Height / height));
            int targetWidth = Math.Max(1, (int)(width * scale)), targetHeight = Math.Max(1, (int)(height * scale));
            // PNG can contain up to 16-bit RGBA. Reserve eight bytes per source pixel before native decode;
            // returned/cache images use known 32bpp PArgb. Codec scratch/palettes/graphics objects remain outside pixel accounting.
            long sourceBytes = (long)width * height * 8;
            long destinationBytes = (long)targetWidth * targetHeight * 4;
            _memory.Change(flight: sourceBytes + destinationBytes, decodes: 1);
            Metrics?.Record("artwork.decode_estimated_pixel_bytes", sourceBytes + destinationBytes, ClientMetricUnit.Bytes);
            Bitmap? result = null;
            bool returned = false;
            try
            {
                DecodeReservedForTest?.Invoke();
                using (var source = Image.FromStream(file, useEmbeddedColorManagement: false, validateImageData: true))
                {
                    result = new Bitmap(targetWidth, targetHeight, PixelFormat.Format32bppPArgb);
                    using var graphics = Graphics.FromImage(result);
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(source, 0, 0, result.Width, result.Height);
                }
                returned = true;
                return result;
            }
            finally
            {
                if (!returned) result?.Dispose();
                _memory.Change(flight: -sourceBytes - (returned ? 0 : destinationBytes), decodes: -1);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or ExternalException or OutOfMemoryException)
        {
            Trace.TraceInformation("Artwork unavailable for {0}: {1}", path, error.Message);
            return null;
        }
    }

    public void Dispose()
    {
        lock (_requestGate)
        {
            if (_stopping) return;
            _stopping = true;
            _disposed = true;
            _closing.Cancel();
            if (_requests == 0) _requestsDrained.TrySetResult();
            _cleanup = ClearAfterDrainAsync();
        }
    }

    private async Task ClearAfterDrainAsync()
    {
        await _requestsDrained.Task.ConfigureAwait(false);
        lock (_cacheLock)
        {
            foreach (var entry in _cache) entry.Image.Dispose();
            _memory.Change(cache: -_cacheBytes, entries: -_cache.Count);
            _cache.Clear();
            _cacheBytes = 0;
        }
        _closing.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return new(_cleanup!);
    }
}
