using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PocketEngine.Client;

internal interface ICardArtwork : IDisposable
{
    string? Credit(string artworkKey);
    Task<Bitmap?> LoadAsync(string artworkKey, Size bounds, CancellationToken cancellation);
    Task<Bitmap?> LoadStatusAsync(string status, CancellationToken cancellation);
}

/// <summary>Decodes requested PNGs off the UI thread and returns caller-owned bitmaps.</summary>
internal sealed class LocalCardArtwork : ICardArtwork
{
    internal const long DecodedCacheLimit = 16 * 1024 * 1024;
    private const int SourcePixelLimit = 4_000_000;
    private readonly string _root;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _decoder = new(1);
    private readonly object _cacheLock = new();
    private readonly LinkedList<Cached> _cache = new();
    private long _cacheBytes;
    private bool _disposed;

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
                if (!relative.StartsWith("png/", StringComparison.Ordinal) ||
                    relative[4..].IndexOfAny(['/', '\\', ':']) >= 0 ||
                    !relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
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

    public async Task<Bitmap?> LoadAsync(string artworkKey, Size bounds, CancellationToken cancellation)
    {
        if (_entries.TryGetValue(artworkKey, out var entry) &&
            await LoadPathAsync(entry.Path, bounds, cancellation).ConfigureAwait(false) is { } image) return image;
        return await LoadPathAsync("assets/asset-missing.png", bounds, cancellation).ConfigureAwait(false);
    }

    public Task<Bitmap?> LoadStatusAsync(string status, CancellationToken cancellation)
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
        return icon == null ? Task.FromResult<Bitmap?>(null)
            : LoadPathAsync($"assets/asset-status-{icon}.png", new Size(22, 22), cancellation);
    }

    private async Task<Bitmap?> LoadPathAsync(string relative, Size bounds, CancellationToken cancellation)
    {
        await _decoder.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Load(relative, bounds, cancellation), cancellation).ConfigureAwait(false);
        }
        finally { _decoder.Release(); }
    }

    private Bitmap? Load(string relative, Size bounds, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        lock (_cacheLock)
        {
            if (_disposed) return null;
            for (var node = _cache.First; node != null; node = node.Next)
            {
                if (node.Value.Path != relative || node.Value.Bounds != bounds) continue;
                _cache.Remove(node);
                _cache.AddFirst(node);
                return (Bitmap)node.Value.Image.Clone();
            }
        }

        var bitmap = Decode(Path.Combine(_root, relative), bounds);
        if (bitmap == null) return null;
        lock (_cacheLock)
        {
            if (_disposed || cancellation.IsCancellationRequested)
            {
                bitmap.Dispose();
                return null;
            }
            var entry = new Cached(relative, bounds, bitmap);
            if (entry.Bytes > DecodedCacheLimit) return bitmap;
            Bitmap copy;
            try { copy = (Bitmap)bitmap.Clone(); }
            catch { bitmap.Dispose(); throw; }
            while (_cacheBytes + entry.Bytes > DecodedCacheLimit && _cache.Last is { } tail)
            {
                _cacheBytes -= tail.Value.Bytes;
                tail.Value.Image.Dispose();
                _cache.RemoveLast();
            }
            _cache.AddFirst(entry);
            _cacheBytes += entry.Bytes;
            return copy;
        }
    }

    private static Bitmap? Decode(string path, Size bounds)
    {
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
            using var source = Image.FromStream(file, useEmbeddedColorManagement: false, validateImageData: true);
            double scale = Math.Min(1, Math.Min((double)bounds.Width / width, (double)bounds.Height / height));
            var result = new Bitmap(Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)), PixelFormat.Format32bppPArgb);
            try
            {
                using var graphics = Graphics.FromImage(result);
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(source, 0, 0, result.Width, result.Height);
                return result;
            }
            catch { result.Dispose(); throw; }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or ExternalException or OutOfMemoryException)
        {
            Trace.TraceInformation("Artwork unavailable for {0}: {1}", path, error.Message);
            return null;
        }
    }

    public void Dispose()
    {
        lock (_cacheLock)
        {
            _disposed = true;
            foreach (var entry in _cache) entry.Image.Dispose();
            _cache.Clear();
            _cacheBytes = 0;
        }
    }
}
