using PocketEngine.App;

namespace PocketEngine.Client;

/// <summary>One caller owns this handle; the Bitmap is borrowed for rendering and must not be disposed separately.</summary>
internal sealed class OwnedArtwork(Bitmap bitmap, Action? released = null) : IDisposable
{
    private Bitmap? _bitmap = bitmap;
    public Bitmap Bitmap => Volatile.Read(ref _bitmap) ?? throw new ObjectDisposedException(nameof(OwnedArtwork));
    public int Width => Bitmap.Width;
    public int Height => Bitmap.Height;
    public Size Size => Bitmap.Size;
    public void Dispose()
    {
        var image = Interlocked.Exchange(ref _bitmap, null);
        if (image == null) return;
        try { image.Dispose(); }
        finally { released?.Invoke(); }
    }
}

internal readonly record struct ArtworkMemorySnapshot(long CacheBytes, long OutstandingBytes, long InFlightBytes,
    int CacheEntries, int OutstandingImages, int ActiveDecodes, int QueuedRequests, int ActiveRequests, long Evictions,
    long PeakCacheBytes, long PeakOutstandingBytes, long PeakInFlightBytes, long PeakTotalBytes)
{
    public long TotalBytes => CacheBytes + OutstandingBytes + InFlightBytes;
}

/// <summary>Pixel payload/reservations only; excludes native codec/graphics overhead. Lives independently of the provider.</summary>
internal sealed class ArtworkMemory
{
    private readonly object _gate = new();
    private ArtworkMemorySnapshot _usage;
    internal ClientMetrics? Metrics { get; set; }
    internal ArtworkMemorySnapshot Snapshot { get { lock (_gate) return _usage; } }
    internal void Change(long cache = 0, long caller = 0, long flight = 0, int entries = 0, int images = 0,
        int decodes = 0, int queued = 0, int requests = 0, long evictions = 0)
    {
        ArtworkMemorySnapshot next;
        lock (_gate)
        {
            next = _usage with
            {
                CacheBytes = checked(_usage.CacheBytes + cache), OutstandingBytes = checked(_usage.OutstandingBytes + caller),
                InFlightBytes = checked(_usage.InFlightBytes + flight), CacheEntries = _usage.CacheEntries + entries,
                OutstandingImages = _usage.OutstandingImages + images, ActiveDecodes = _usage.ActiveDecodes + decodes,
                QueuedRequests = _usage.QueuedRequests + queued, Evictions = _usage.Evictions + evictions,
                ActiveRequests = _usage.ActiveRequests + requests,
            };
            if (next.CacheBytes < 0 || next.OutstandingBytes < 0 || next.InFlightBytes < 0 || next.CacheEntries < 0
                || next.OutstandingImages < 0 || next.ActiveDecodes < 0 || next.QueuedRequests < 0 || next.ActiveRequests < 0)
                throw new InvalidOperationException("Artwork ownership accounting underflow.");
            next = next with
            {
                PeakCacheBytes = Math.Max(next.PeakCacheBytes, next.CacheBytes),
                PeakOutstandingBytes = Math.Max(next.PeakOutstandingBytes, next.OutstandingBytes),
                PeakInFlightBytes = Math.Max(next.PeakInFlightBytes, next.InFlightBytes),
                PeakTotalBytes = Math.Max(next.PeakTotalBytes, next.TotalBytes),
            };
            _usage = next;
        }
        if ((cache == 0 && caller == 0 && flight == 0) || Metrics?.Enabled != true) return;
        Metrics.Record("artwork.cache_bytes", next.CacheBytes, ClientMetricUnit.Bytes);
        Metrics.Record("artwork.outstanding_bytes", next.OutstandingBytes, ClientMetricUnit.Bytes);
        Metrics.Record("artwork.inflight_reserved_bytes", next.InFlightBytes, ClientMetricUnit.Bytes);
        Metrics.Record("artwork.total_pixel_bytes", next.TotalBytes, ClientMetricUnit.Bytes);
    }
}
