using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using PocketEngine.Client.Core;

namespace PocketEngine.Client.Avalonia;

public enum ArtworkResultKind { Ready, Missing, BudgetUnavailable, QueueFull, Retired, WorkerFailed }
public enum ArtworkPriority { Full, Board, Hand, Speculative }
public readonly record struct ArtworkAvailability(long Memory, long Queue);
public sealed record ArtworkResult(ArtworkResultKind Kind, ArtworkLease? Lease = null, ArtworkAvailability Availability = default);
public sealed record ArtworkMetrics(long OwnedBytes, long ReservedBytes, long PeakBytes, int Entries, int LiveLeases, int Denials, int Queued)
{
    public long CacheBytes { get; init; }
    public long LeasedBytes { get; init; }
    // A subset of leased bytes: only deferred draws remain, or the provider is closing.
    public long RetiringBytes { get; init; }
    public int Running { get; init; }
    public int PeakQueued { get; init; }
    public int Evictions { get; init; }
    public int Cancellations { get; init; }
    public int WorkerFailures { get; init; }
    public int NegativeEntries { get; init; }
    /// <summary>Pictures decoded into the raster of an earlier one.</summary>
    public int Reused { get; init; }
    public int Decoded { get; init; }
}

/// <summary>
/// One serialized decoder and one ledger. Every compositor draw retains its own lease. <paramref name="budgetBytes"/> is the artwork's own cap;
/// with a shared <paramref name="ledger"/> (the process's, <see cref="ResourceManager.Ledger"/>) every byte it owns or reserves is also
/// reserved there, under the combined budget, and the other owners can ask it to let go of art no one holds (Milestone 4 B5). Without one
/// it keeps a ledger of its own, as before.
/// </summary>
public sealed class ArtworkCache(long budgetBytes = 16 * 1024 * 1024, long cacheTargetBytes = 4 * 1024 * 1024,
    Func<ArtworkSource, Stream>? sourceOpener = null, ResourceLedger? ledger = null) : IDisposable
{
    /// <summary>In an entry's key: it holds only the middle of its picture.</summary>
    private const string Middle = ":middle:";
    private readonly object _gate = new();
    private readonly ResourceLedger _ledger = ledger ?? new ResourceLedger(long.MaxValue);
    private IDisposable? _reclaimer;
    private int _deniedByLedger;
    // Every release in the shared ledger, counted, so a denial can tell whether memory came back before its waiters heard of it.
    private long _ledgerReleases;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Work> _pending = new(StringComparer.Ordinal);
    private readonly List<Work> _queue = [];
    /// <summary>
    /// Rasters whose pictures are gone, kept for the next pictures of the same size. The toolkit reports every new raster to the garbage collector as memory
    /// pressure, and about every tenth makes it collect everything: on a phone a pause of 100 to 130 ms, several in one flick through a card list.
    /// They count as owned, and are the first to go when memory is wanted.
    /// </summary>
    private readonly List<(WriteableBitmap Pixels, long Bytes)> _spares = [];
    private const int MaxSpares = 6;
    private long _spareBytes;
    private int _reused, _decoded;
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);
    private long _owned, _reserved, _peak, _clock, _sequence, _memoryVersion, _queueVersion;
    private int _denials, _evictions, _cancellations, _failures, _peakQueued;
    private bool _disposed, _workerActive;
    private Work? _running;
    private Task _worker = Task.CompletedTask;
    public event Action? CapacityChanged;
    public long BudgetBytes => budgetBytes;
    /// <summary>The ledger this cache reserves through: the shared one it was given, or its own.</summary>
    public ResourceLedger Ledger => _ledger;
    private void Attach()
    {
        if (_reclaimer != null || ledger == null) return;
        // Called from another owner's thread: never wait for this cache's lock (its decoder may be waiting on that owner), give nothing instead.
        _reclaimer = _ledger.RegisterReclaimer(ResourceOwner.Artwork, wanted =>
        {
            if (!Monitor.TryEnter(_gate)) return 0;
            long freed = 0;
            try
            {
                while (freed < wanted && _spares.Count > 0) freed += DropSpare();
                foreach (var entry in _entries.Values.Where(e => e.Consumers == 0).OrderBy(e => e.Used).ToArray())
                {
                    if (freed >= wanted) break;
                    freed += entry.Bytes; Remove(entry, keep: false);
                }
            }
            finally { Monitor.Exit(_gate); }
            if (freed > 0) ThreadPool.QueueUserWorkItem(_ => NotifyCapacity());
            return freed;
        });
        // Another owner let go: art the shared budget denied may fit now.
        _ledger.Released += LedgerReleased;
    }
    // Raised inside other owners' locks: take none here, retry on the pool.
    private void LedgerReleased()
    {
        Interlocked.Increment(ref _ledgerReleases);
        if (Interlocked.Exchange(ref _deniedByLedger, 0) == 0) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (_gate) { if (_disposed) return; _memoryVersion++; }
            NotifyCapacity();
        });
    }
    public ArtworkAvailability Availability { get { lock (_gate) return AvailabilityCore; } }
    private ArtworkAvailability AvailabilityCore => new(_memoryVersion, _queueVersion);
    public ArtworkMetrics Metrics
    {
        get
        {
            lock (_gate) return new(_owned, _reserved, _peak, _entries.Count, _entries.Values.Sum(e => e.Consumers), _denials, _queue.Count)
            {
                CacheBytes = _entries.Values.Where(e => e.Consumers == 0).Sum(e => e.Bytes) + _spareBytes,
                LeasedBytes = _entries.Values.Where(e => e.Consumers > 0).Sum(e => e.Bytes),
                RetiringBytes = _entries.Values.Where(e => _disposed || e.Consumers > 0 && e.Consumers == e.DrawConsumers).Sum(e => e.Bytes),
                Running = _running == null ? 0 : 1, PeakQueued = _peakQueued, Evictions = _evictions,
                Cancellations = _cancellations, WorkerFailures = _failures,
                NegativeEntries = _missing.Count, Reused = _reused, Decoded = _decoded,
            };
        }
    }

    /// <param name="physicalWidth">How wide the whole picture is on screen, in pixels.</param>
    /// <param name="middle">Only the middle of the picture is shown, in a window of this width/height, and only that much is held.</param>
    public Task<ArtworkResult> RequestAsync(ArtworkSource source, double physicalWidth, CancellationToken cancellation = default,
        ArtworkPriority priority = ArtworkPriority.Board, double? middle = null)
    {
        int bucket = Math.Clamp((int)Math.Ceiling(Math.Clamp(physicalWidth, 1, 2048) / 16) * 16, 16, 2048);
        string key = source.Revision + ":" + source.Path + ":" + bucket + (middle is { } shape ? Middle + shape.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "");
        Work work;
        var waiter = new Waiter();
        lock (_gate)
        {
            if (_disposed || cancellation.IsCancellationRequested) return Task.FromResult(new ArtworkResult(ArtworkResultKind.Retired, Availability: AvailabilityCore));
            if (_entries.TryGetValue(key, out var hit)) return Task.FromResult(new ArtworkResult(ArtworkResultKind.Ready, Lease(hit), AvailabilityCore));
            if (_missing.Contains(source.Revision + ":" + source.Path)) return Task.FromResult(new ArtworkResult(ArtworkResultKind.Missing, Availability: AvailabilityCore));
            if (!_pending.TryGetValue(key, out work!) || work.Abandoned)
            {
                if (_queue.Count >= 32 && priority != ArtworkPriority.Speculative
                    && _queue.LastOrDefault(w => w.Priority == ArtworkPriority.Speculative) is { } speculative)
                    RetireQueued(speculative);
                if (_queue.Count >= 32) return Task.FromResult(new ArtworkResult(ArtworkResultKind.QueueFull, Availability: AvailabilityCore));
                work = new Work(key, source, bucket, middle, priority, ++_sequence);
                _pending[key] = work;
                _queue.Add(work); _peakQueued = Math.Max(_peakQueued, _queue.Count);
            }
            else if (priority < work.Priority) work.Priority = priority;
            work.Waiters.Add(waiter);
            Attach();
            if (!_workerActive) { _workerActive = true; _worker = Task.Run(ProcessQueue); }
        }
        return AwaitResultAsync(work, waiter, cancellation);
    }

    /// <summary>
    /// The largest whole picture held of <paramref name="source"/> now, whatever size it was made for; null when there is none. It decodes nothing. For a card that is
    /// drawn at another size than before, which would be without its art until that is decoded.
    /// </summary>
    public ArtworkLease? TryHeld(ArtworkSource source)
    {
        string of = source.Revision + ":" + source.Path + ":";
        lock (_gate)
            return !_disposed && _entries.Values.Where(e => e.Key.StartsWith(of, StringComparison.Ordinal) && !e.Key.Contains(Middle, StringComparison.Ordinal)).MaxBy(e => e.Bytes) is { } entry ? Lease(entry) : null;
    }

    private async Task<ArtworkResult> AwaitResultAsync(Work work, Waiter waiter, CancellationToken cancellation)
    {
        using var registration = cancellation.Register(() => Cancel(work, waiter));
        var result = await waiter.Completion.Task.ConfigureAwait(false);
        if (!cancellation.IsCancellationRequested) return result;
        result.Lease?.Dispose();
        return new(ArtworkResultKind.Retired, Availability: result.Availability);
    }
    private void Cancel(Work work, Waiter waiter)
    {
        lock (_gate)
        {
            if (!work.Waiters.Remove(waiter)) return;
            _cancellations++;
            waiter.Completion.TrySetResult(new(ArtworkResultKind.Retired, Availability: AvailabilityCore));
            if (work.Waiters.Count == 0)
            {
                if (ReferenceEquals(_running, work)) work.Abandoned = true;
                else RetireQueued(work);
            }
        }
        NotifyCapacity();
    }
    private void RetireQueued(Work work)
    {
        _queue.Remove(work); RemovePending(work); _queueVersion++;
        foreach (var waiter in work.Waiters) waiter.Completion.TrySetResult(new(ArtworkResultKind.Retired, Availability: AvailabilityCore));
        _cancellations += work.Waiters.Count; work.Waiters.Clear();
    }
    private void ProcessQueue()
    {
        while (true)
        {
            Work work;
            lock (_gate)
            {
                if (_queue.Count == 0) { _workerActive = false; _running = null; return; }
                work = _queue.OrderBy(w => w.Priority).ThenBy(w => w.Sequence).First();
                _queue.Remove(work); _queueVersion++; _running = work;
            }
            NotifyCapacity();
            var result = Decode(work);
            lock (_gate)
            {
                RemovePending(work); _running = null;
                // Pin before completing any waiter, so a subsequent decode cannot evict their result.
                foreach (var waiter in work.Waiters)
                    waiter.Completion.TrySetResult(result == ArtworkResultKind.Ready && work.CompletedEntry is { } entry
                        ? new(result, Lease(entry), AvailabilityCore) : new(result, Availability: AvailabilityCore));
                work.Waiters.Clear();
                // Memory came back to the shared ledger after the denial but before the waiters had their result (another owner gave back
                // later, on its own thread): the version they hold already counts that release, so move it on once more or they never retry.
                if (work.DeniedAtRelease is { } denied && Interlocked.Read(ref _ledgerReleases) != denied) _memoryVersion++;
                if (work.CompletedEntry is { } completed)
                {
                    // The decoder owns this pin until every waiting consumer
                    // has its lease. Concurrent releases cannot evict the handoff.
                    work.CompletedEntry = null; completed.Consumers--;
                    if (completed.Consumers == 0) _memoryVersion++;
                    if (_disposed && completed.Consumers == 0) Remove(completed, keep: false);
                    else EvictUntil(0, cacheTargetBytes);
                }
            }
            NotifyCapacity();
        }
    }
    private void RemovePending(Work work)
    {
        // A new request can be queued for the same key while an abandoned,
        // uninterruptible decoder finishes retiring its previous generation.
        if (_pending.TryGetValue(work.Key, out var current) && ReferenceEquals(current, work)) _pending.Remove(work.Key);
    }
    private ArtworkResultKind Decode(Work work)
    {
        long reservation = 0;
        WriteableBitmap? pixels = null;
        try
        {
            lock (_gate) if (_disposed || work.Waiters.Count == 0) return ArtworkResultKind.Retired;
            using var stream = sourceOpener?.Invoke(work.Source) ?? ArtworkFolder.Open(work.Source);
            var (width, height) = SourceSize(stream);
            int contentWidth = Math.Max(1, Math.Min(Math.Min(work.Bucket, width), (int)Math.Floor(2048d * width / height)));
            int contentHeight = Math.Max(1, (int)Math.Ceiling((double)height * contentWidth / width));
            int shownWidth = work.Middle is { } shape ? Math.Clamp((int)Math.Ceiling(contentHeight * shape), 1, contentWidth) : contentWidth;
            int paddedWidth = (shownWidth + 15) / 16 * 16, paddedHeight = (contentHeight + 15) / 16 * 16;
            // Reserve full-source codec staging plus decoder output plus padded CPU raster.
            long planned = checked((long)width * height * 4 + (long)contentWidth * contentHeight * 4 + (long)(paddedWidth * 4 + 256) * paddedHeight);
            lock (_gate)
            {
                // A spare taken here is part of the plan already: what it owned is given back, and planned again below.
                int spare = _spares.FindIndex(s => s.Pixels.PixelSize == new PixelSize(paddedWidth, paddedHeight));
                if (spare >= 0) { pixels = _spares[spare].Pixels; Unspare(spare); }
                EvictUntil(planned, budgetBytes);
                if (_disposed || work.Waiters.Count == 0) return ArtworkResultKind.Retired;
                if (_owned + _reserved + planned > budgetBytes) { _denials++; return ArtworkResultKind.BudgetUnavailable; }
                // The combined budget (B5): the ledger may ask the other owners for idle memory; it never calls back into this cache.
                long releases = Interlocked.Read(ref _ledgerReleases);
                if (!_ledger.TryReserve(ResourceOwner.Artwork, planned))
                { _denials++; work.DeniedAtRelease = releases; Volatile.Write(ref _deniedByLedger, 1); return ArtworkResultKind.BudgetUnavailable; }
                _reserved += reservation = planned; Peak();
            }
            long bytes; Rect content;
            using (var decoded = Bitmap.DecodeToWidth(stream, contentWidth, BitmapInterpolationMode.HighQuality))
            {
                // In the decoder's own format, so that a part of the picture can be copied as it is.
                var format = decoded.Format ?? PixelFormat.Bgra8888; var alpha = decoded.AlphaFormat ?? AlphaFormat.Premul;
                if (pixels != null && (pixels.Format != format || pixels.AlphaFormat != alpha)) { pixels.Dispose(); pixels = null; }
                bool spareTaken = pixels != null;
                pixels ??= new WriteableBitmap(new(paddedWidth, paddedHeight), new(96, 96), format, alpha);
                using var buffer = pixels.Lock();
                // The room beyond the picture stays empty in a raster used again, as it is in a new one.
                if (spareTaken)
                {
                    byte[] empty = new byte[paddedWidth * 4];
                    for (int row = 0; row < paddedHeight; row++) System.Runtime.InteropServices.Marshal.Copy(empty, 0, buffer.Address + row * buffer.RowBytes, empty.Length);
                    Interlocked.Increment(ref _reused);
                }
                var shown = new PixelRect((decoded.PixelSize.Width - Math.Min(shownWidth, decoded.PixelSize.Width)) / 2, 0, Math.Min(shownWidth, decoded.PixelSize.Width), Math.Min(paddedHeight, decoded.PixelSize.Height));
                decoded.CopyPixels(shown, buffer.Address, buffer.RowBytes * paddedHeight, buffer.RowBytes);
                bytes = checked((long)buffer.RowBytes * paddedHeight);
                if (bytes > (long)(paddedWidth * 4 + 256) * paddedHeight) throw new InvalidDataException("Unexpected raster stride.");
                content = new Rect(0, 0, shown.Width, shown.Height);
            }
            // Publish only after the pixel lock and native decoder have ended.
            // A temporary worker pin protects the completed raster until handoff.
            lock (_gate)
            {
                if (_disposed || work.Waiters.Count == 0) return ArtworkResultKind.Retired;
                var entry = new Entry(work.Key, pixels, content, bytes) { Used = ++_clock, Consumers = 1 };
                _entries.Add(work.Key, entry); _decoded++;
                _reserved -= bytes; reservation -= bytes; _owned += bytes;
                work.CompletedEntry = entry; pixels = null; Peak();
            }
            return ArtworkResultKind.Ready;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            lock (_gate)
            {
                if (_missing.Count >= 128) _missing.Clear();
                _missing.Add(work.Source.Revision + ":" + work.Source.Path);
            }
            return ArtworkResultKind.Missing;
        }
        catch (OutOfMemoryException)
        {
            // Native/process pressure can exceed the artwork ledger. Keep text/input available and allow renewal.
            lock (_gate) _denials++;
            return ArtworkResultKind.BudgetUnavailable;
        }
        catch (Exception)
        {
            // A worker failure is transient, not a missing-source cache entry or an unobserved task fault.
            lock (_gate) _failures++;
            return ArtworkResultKind.WorkerFailed;
        }
        finally
        {
            pixels?.Dispose();
            lock (_gate) { _reserved -= reservation; if (reservation > 0) { _memoryVersion++; _ledger.Release(ResourceOwner.Artwork, reservation); } }
        }
    }

    /// <summary>
    /// Decodes a picture the player chose, hands it to <paramref name="read"/> and frees it before returning. Nothing shows it or keeps it, so it is no
    /// entry and is not charged: its size is known only once it is decoded.
    /// </summary>
    internal static T ReadOnce<T>(Stream picture, Func<Bitmap, T> read)
    {
        using var bitmap = new Bitmap(picture);
        return read(bitmap);
    }

    // Read dimensions before any codec allocation. Card art is WebP; packaged icons are PNG.
    private static (int Width, int Height) SourceSize(Stream stream)
    {
        Span<byte> header = stackalloc byte[30];
        stream.ReadExactly(header); stream.Position = 0;
        int w, h;
        if (header[0] == 0xff && header[1] == 0xd8)
        {
            stream.Position = 2; w = h = 0;
            while (stream.Position < stream.Length)
            {
                if (stream.ReadByte() != 0xff) throw new InvalidDataException("Invalid JPEG marker.");
                int marker; do { marker = stream.ReadByte(); } while (marker == 0xff);
                if (marker is 0xd9 or 0xda or -1) break;
                if (marker is >= 0xd0 and <= 0xd8 or 0x01) continue;
                int length = (stream.ReadByte() << 8) | stream.ReadByte();
                if (length < 2 || stream.Position + length - 2 > stream.Length) throw new InvalidDataException("Invalid JPEG segment.");
                if (marker is 0xc0 or 0xc1 or 0xc2)
                { stream.ReadByte(); h = (stream.ReadByte() << 8) | stream.ReadByte(); w = (stream.ReadByte() << 8) | stream.ReadByte(); break; }
                stream.Seek(length - 2, SeekOrigin.Current);
            }
            stream.Position = 0;
        }
        else if (header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
        { w = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.Slice(16, 4)); h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.Slice(20, 4)); }
        else if (!header[..4].SequenceEqual("RIFF"u8) || !header.Slice(8, 4).SequenceEqual("WEBP"u8)) throw new InvalidDataException("Expected PNG or WebP art.");
        else if (header.Slice(12, 4).SequenceEqual("VP8X"u8))
        { w = 1 + header[24] + (header[25] << 8) + (header[26] << 16); h = 1 + header[27] + (header[28] << 8) + (header[29] << 16); }
        else if (header.Slice(12, 4).SequenceEqual("VP8 "u8))
        { w = (header[26] | header[27] << 8) & 0x3fff; h = (header[28] | header[29] << 8) & 0x3fff; }
        else if (header.Slice(12, 4).SequenceEqual("VP8L"u8) && header[20] == 0x2f)
        { w = 1 + header[21] + ((header[22] & 0x3f) << 8); h = 1 + (header[22] >> 6) + (header[23] << 2) + ((header[24] & 0xf) << 10); }
        else throw new InvalidDataException("Unsupported WebP header.");
        if (w < 1 || h < 1 || (long)w * h > 4_000_000) throw new InvalidDataException("Art exceeds the source pixel limit.");
        return (w, h);
    }

    private ArtworkLease Lease(Entry entry, bool draw = false) { entry.Consumers++; if (draw) entry.DrawConsumers++; entry.Used = ++_clock; return new(this, entry, draw); }
    internal ArtworkLease Retain(Entry entry) { lock (_gate) { if (entry.Consumers == 0 && !_entries.ContainsKey(entry.Key)) throw new ObjectDisposedException(nameof(ArtworkLease)); return Lease(entry, draw: true); } }
    internal void Release(Entry entry, bool draw)
    {
        lock (_gate)
        {
            entry.Consumers--; if (draw) entry.DrawConsumers--;
            if (entry.Consumers == 0) _memoryVersion++;
            if (_disposed && entry.Consumers == 0) Remove(entry, keep: false);
            else EvictUntil(0, cacheTargetBytes);
        }
        NotifyCapacity();
    }
    private void EvictUntil(long addition, long ceiling)
    {
        // Within the budget spares go first. The idle target is for pictures, which are worth more than a spare: it leaves the spares out.
        if (ceiling == budgetBytes) while (_spares.Count > 0 && _owned + _reserved + addition > ceiling) DropSpare();
        foreach (var entry in _entries.Values.Where(e => e.Consumers == 0).OrderBy(e => e.Used).ToArray())
        {
            if (_owned - _spareBytes + _reserved + addition <= ceiling) break;
            Remove(entry, keep: ceiling != budgetBytes);
        }
    }
    private void Remove(Entry entry, bool keep)
    {
        if (!_entries.Remove(entry.Key)) return;
        _evictions++; _memoryVersion++;
        if (keep && !_disposed)
        {
            // The oldest makes room: its size may be one that no one asks for any more.
            if (_spares.Count == MaxSpares) DropSpare();
            _spares.Add((entry.Pixels, entry.Bytes)); _spareBytes += entry.Bytes;
            return;
        }
        _owned -= entry.Bytes; entry.Pixels.Dispose();
        _ledger.Release(ResourceOwner.Artwork, entry.Bytes);
    }
    private long DropSpare() { var (pixels, bytes) = _spares[0]; Unspare(0); pixels.Dispose(); return bytes; }
    /// <summary>The spare is no longer this list's: its bytes are given back, whoever has the raster now.</summary>
    private void Unspare(int index)
    {
        long bytes = _spares[index].Bytes;
        _spares.RemoveAt(index); _spareBytes -= bytes; _owned -= bytes; _memoryVersion++;
        _ledger.Release(ResourceOwner.Artwork, bytes);
    }
    private void Peak() => _peak = Math.Max(_peak, _owned + _reserved);
    public void CancelSpeculative()
    {
        lock (_gate) foreach (var work in _queue.Where(w => w.Priority == ArtworkPriority.Speculative).ToArray()) RetireQueued(work);
        NotifyCapacity();
    }
    public Task WhenIdleAsync() { lock (_gate) return _worker; }
    private void NotifyCapacity()
    {
        if (CapacityChanged is not { } handlers) return;
        foreach (Action handler in handlers.GetInvocationList())
            try { handler(); } catch (Exception) { Console.WriteLine("Artwork capacity observer failed."); }
    }
    public void Dispose()
    {
        lock (_gate)
        {
            _reclaimer?.Dispose(); _reclaimer = null; _ledger.Released -= LedgerReleased;
            _disposed = true;
            foreach (var work in _queue.ToArray()) RetireQueued(work);
            if (_running is { } running)
            {
                foreach (var waiter in running.Waiters) waiter.Completion.TrySetResult(new(ArtworkResultKind.Retired, Availability: AvailabilityCore));
                _cancellations += running.Waiters.Count; running.Waiters.Clear();
            }
            foreach (var entry in _entries.Values.Where(e => e.Consumers == 0).ToArray()) Remove(entry, keep: false);
            while (_spares.Count > 0) DropSpare();
        }
        NotifyCapacity();
    }
    private sealed class Work(string key, ArtworkSource source, int bucket, double? middle, ArtworkPriority priority, long sequence)
    {
        public string Key { get; } = key;
        public ArtworkSource Source { get; } = source;
        public int Bucket { get; } = bucket;
        public double? Middle { get; } = middle;
        public ArtworkPriority Priority { get; set; } = priority;
        public bool Abandoned { get; set; }
        public Entry? CompletedEntry { get; set; }
        /// <summary>The ledger's release count when the shared budget denied this decode, or null.</summary>
        public long? DeniedAtRelease { get; set; }
        public long Sequence { get; } = sequence;
        public List<Waiter> Waiters { get; } = [];
    }
    private sealed class Waiter
    {
        public TaskCompletionSource<ArtworkResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    internal sealed class Entry(string key, WriteableBitmap pixels, Rect content, long bytes)
    {
        public string Key { get; } = key;
        public WriteableBitmap Pixels { get; } = pixels;
        public Rect Content { get; } = content;
        public long Bytes { get; } = bytes;
        public int Consumers { get; set; }
        public int DrawConsumers { get; set; }
        public long Used { get; set; }
    }
}

public sealed class ArtworkLease : IDisposable
{
    private ArtworkCache? _owner;
    private readonly ArtworkCache.Entry _entry;
    private readonly bool _draw;
    internal ArtworkLease(ArtworkCache owner, ArtworkCache.Entry entry, bool draw) { _owner = owner; _entry = entry; _draw = draw; }
    public Bitmap Pixels => _owner != null ? _entry.Pixels : throw new ObjectDisposedException(nameof(ArtworkLease));
    public Rect Content => _entry.Content;
    public ArtworkLease Retain() => (_owner ?? throw new ObjectDisposedException(nameof(ArtworkLease))).Retain(_entry);
    public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release(_entry, _draw);
}
