using System.Buffers;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;

namespace PocketEngine.Client.Avalonia;

/// <summary>Scene work counted since start. Counts are deterministic for a scripted match; the milliseconds and bytes are reported only.</summary>
public sealed record ScenePerfCounters(long Notifications, long Publications, long FullBuilds, long TilesCreated, long TilesReconciled, long ControlsCreated,
    long LayoutPasses, long Acknowledgements, long TreeWalks, IReadOnlyDictionary<string, long> TreeWalksBySite, long BuildAllocatedBytes,
    long AcknowledgeAllocatedBytes, double BuildMilliseconds, double AcknowledgeMilliseconds, long Updates = 0)
{
    /// <summary>What happened between <paramref name="earlier"/> and this snapshot.</summary>
    public ScenePerfCounters Since(ScenePerfCounters earlier) => new(Notifications - earlier.Notifications, Publications - earlier.Publications,
        FullBuilds - earlier.FullBuilds, TilesCreated - earlier.TilesCreated, TilesReconciled - earlier.TilesReconciled, ControlsCreated - earlier.ControlsCreated,
        LayoutPasses - earlier.LayoutPasses, Acknowledgements - earlier.Acknowledgements, TreeWalks - earlier.TreeWalks,
        TreeWalksBySite.Where(p => p.Value != earlier.TreeWalksBySite.GetValueOrDefault(p.Key))
            .ToDictionary(p => p.Key, p => p.Value - earlier.TreeWalksBySite.GetValueOrDefault(p.Key), StringComparer.Ordinal),
        BuildAllocatedBytes - earlier.BuildAllocatedBytes, AcknowledgeAllocatedBytes - earlier.AcknowledgeAllocatedBytes,
        BuildMilliseconds - earlier.BuildMilliseconds, AcknowledgeMilliseconds - earlier.AcknowledgeMilliseconds, Updates - earlier.Updates);
}

/// <summary>Image memory the client holds now, by owner, in bytes of decoded pixels (width × height × 4).</summary>
public sealed record ImageLedger(long ArtworkBytes, long ArtworkPeakBytes, long PrintedBakeBytes, long PrintedBakePeakBytes, int PrintedBakeCount,
    long CardPartBytes, long CardPartPeakBytes, int CardPartCount, long TextCacheBytes)
{
    public long TotalBytes => ArtworkBytes + PrintedBakeBytes + CardPartBytes + TextCacheBytes;
}

/// <summary>
/// Milestone 4 B0 counters. Scene work (builds, tiles, controls, layout passes, visual-tree walks, allocations) is counted on the UI
/// thread at all times; it is a handful of additions per publication. Frame intervals are sampled only when a diagnostic run asks for
/// them (<see cref="FramesEnabled"/>), because sampling keeps the render loop ticking.
/// </summary>
public static class ClientPerf
{
    private static long _notifications, _publications, _builds, _updates, _tiles, _reconciled, _controls, _layouts, _acks, _walks, _buildBytes, _ackBytes;
    private static double _buildMs, _ackMs;
    private static readonly Dictionary<string, long> Walks = new(StringComparer.Ordinal);

    /// <summary>
    /// Counts every control as it is loaded into a table (Milestone 4 B4: a full build loads the whole scene, an update only what it drew new).
    /// Only checks and diagnostic runs turn it on.
    /// </summary>
    public static bool CountControls
    {
        get => _countControls;
        set
        {
            _countControls = value;
            if (!value || _loadedHooked) return;
            _loadedHooked = true;
            Control.LoadedEvent.AddClassHandler<Control>((_, _) => { if (_countControls) _controls++; }, global::Avalonia.Interactivity.RoutingStrategies.Direct, handledEventsToo: true);
        }
    }
    private static bool _countControls, _loadedHooked;

    public static ScenePerfCounters Counters
    {
        get
        {
            Dispatcher.UIThread.VerifyAccess();
            return new(_notifications, _publications, _builds, _tiles, _reconciled, _controls, _layouts, _acks, _walks,
                new Dictionary<string, long>(Walks, StringComparer.Ordinal), _buildBytes, _ackBytes, _buildMs, _ackMs, _updates);
        }
    }

    internal static void Notification() => _notifications++;
    internal static void Publication() { _publications++; FrameProbe.Extend("publication"); }
    internal static void TileCreated() => _tiles++;
    /// <summary>A tile kept from the last publication instead of created again (B4's table renderer reconciles the stage and the hand by instance id).</summary>
    internal static void TileReconciled() => _reconciled++;
    internal static void LayoutPass() => _layouts++;
    /// <summary>Counts one walk of the visual tree, by the code that walks it.</summary>
    internal static void Walk(string site) { _walks++; Walks[site] = Walks.GetValueOrDefault(site) + 1; }

    internal readonly struct Span(long ticks, long bytes)
    {
        public long Ticks { get; } = ticks;
        public long Bytes { get; } = bytes;
    }
    internal static Span Begin() => new(Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread());
    internal static void EndBuild(Span span)
    {
        _builds++;
        _buildBytes += GC.GetAllocatedBytesForCurrentThread() - span.Bytes;
        double ms = Stopwatch.GetElapsedTime(span.Ticks).TotalMilliseconds;
        _buildMs += ms;
        FrameProbe.Build(ms);
    }
    /// <summary>A render that updated the table in place (Milestone 4 B4): its time and bytes count with the builds', but it is not a full build.</summary>
    internal static void EndUpdate(Span span)
    {
        _updates++;
        _buildBytes += GC.GetAllocatedBytesForCurrentThread() - span.Bytes;
        double ms = Stopwatch.GetElapsedTime(span.Ticks).TotalMilliseconds;
        _buildMs += ms;
        FrameProbe.Build(ms);
    }
    internal static void EndAcknowledge(Span span)
    {
        _acks++;
        _ackBytes += GC.GetAllocatedBytesForCurrentThread() - span.Bytes;
        _ackMs += Stopwatch.GetElapsedTime(span.Ticks).TotalMilliseconds;
    }

    /// <summary>The image memory the client holds now.</summary>
    public static ImageLedger Ledger(ArtworkCache artwork)
    {
        var art = artwork.Metrics;
        var parts = CardParts.Default;
        // B5: the parts' peak is the ledger's, which counts the board card's construction too.
        return new(art.OwnedBytes, art.PeakBytes, PrintedCards.HeldBytes, PrintedCards.PeakBytes, PrintedCards.HeldCount,
            parts.HeldBytes, ResourceManager.Ledger.Snapshot()[ResourceOwner.CardParts].PeakBytes, parts.HeldCount, SceneTextBlock.Metrics.EstimatedBytes);
    }

    /// <summary>Starts or stops frame-interval sampling for this top level (diagnostic runs only).</summary>
    public static bool FramesEnabled
    {
        get => FrameProbe.Enabled;
        set
        {
            Dispatcher.UIThread.VerifyAccess(); FrameProbe.Enabled = value; CountControls |= value;
            if (value) TargetsRequested?.Invoke();
        }
    }
    /// <summary>How many frame-interval bursts have been reported since start (checks).</summary>
    public static int FrameReports { get; private set; }
    /// <summary>Asks the table to report where its tap targets are (when frame sampling is turned on), for the phone workload script.</summary>
    internal static event Action? TargetsRequested;
    /// <summary>
    /// Where the top level's origin is on the device screen, in physical pixels: on Android the table starts below the status bar, and adb
    /// taps are in screen pixels. The Android host sets it before turning frame sampling on; elsewhere it stays (0, 0).
    /// </summary>
    public static (int X, int Y) ScreenOffset { get; set; }
    /// <summary>The last reported tap targets, in physical pixels of the screen (the top level's plus <see cref="ScreenOffset"/>; checks).</summary>
    internal static (IReadOnlyList<(int X, int Y)> OpeningCandidates, (int X, int Y)? Ready, (int X, int Y)? EndTurn)? LastTargets { get; private set; }
    /// <summary>Writes where the opening candidates, the opening's Start (as Ready) and End Turn are, so a phone script needs no fixed coordinates.</summary>
    internal static void Targets(IReadOnlyList<(int X, int Y)> candidates, (int X, int Y)? ready, (int X, int Y)? endTurn)
    {
        LastTargets = (candidates, ready, endTurn);
        Write(writer =>
        {
            writer.WriteString("Kind", "targets");
            writer.WriteStartArray("OpeningCandidates");
            foreach (var (x, y) in candidates) { writer.WriteStartArray(); writer.WriteNumberValue(x); writer.WriteNumberValue(y); writer.WriteEndArray(); }
            writer.WriteEndArray();
            Point("Ready", ready); Point("EndTurn", endTurn);
            void Point(string name, (int X, int Y)? at)
            {
                if (at is not { } p) { writer.WriteNull(name); return; }
                writer.WriteStartArray(name); writer.WriteNumberValue(p.X); writer.WriteNumberValue(p.Y); writer.WriteEndArray();
            }
        });
    }
    internal static void Attach(TopLevel? top) => FrameProbe.Top = top;
    internal static void Drag(bool active) { if (active) FrameProbe.Extend("drag"); }

    private static void WriteList(int seq, string name, double[] values)
    {
        int parts = Math.Max(1, (values.Length + 99) / 100);
        for (int part = 0; part < parts; part++)
            Write(writer =>
            {
                writer.WriteString("Kind", "list"); writer.WriteNumber("Seq", seq); writer.WriteString("Name", name);
                writer.WriteNumber("Part", part); writer.WriteNumber("Of", parts);
                writer.WriteStartArray("Values"); foreach (double v in values.Skip(part * 100).Take(100)) writer.WriteNumberValue(v); writer.WriteEndArray();
            });
    }

    /// <summary>Writes one <c>PocketEngine.Perf</c> line (JSON after the prefix), like <see cref="StartupTrace"/>.</summary>
    internal static void Write(Action<Utf8JsonWriter> fields)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer)) { writer.WriteStartObject(); fields(writer); writer.WriteEndObject(); }
        Console.WriteLine("PocketEngine.Perf " + Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    /// <summary>
    /// Frame intervals from <see cref="TopLevel.RequestAnimationFrame"/> while publications arrive or a drag runs, and for a short
    /// tail after the last one. Each burst ends with one <c>PocketEngine.Perf</c> line: its workload, the intervals' median, p95 and
    /// worst, how many were over 33 and 50 ms, and the scene work done during it.
    /// </summary>
    private static class FrameProbe
    {
        private static readonly TimeSpan Tail = TimeSpan.FromMilliseconds(1500);
        public static bool Enabled;
        public static TopLevel? Top;
        private static bool _running, _drag;
        private static long _until;
        private static TimeSpan? _last;
        private static readonly List<double> Intervals = [];
        private static readonly List<double> Builds = [];
        private static ScenePerfCounters? _start;
        private static long _started;

        public static void Extend(string workload)
        {
            if (!Enabled || Top is not { } top) return;
            if (workload == "drag") _drag = true;
            _until = Stopwatch.GetTimestamp() + (long)(Tail.TotalSeconds * Stopwatch.Frequency);
            if (_running) return;
            _running = true; _last = null; Intervals.Clear(); Builds.Clear();
            _start = Counters; _started = Stopwatch.GetTimestamp();
            top.RequestAnimationFrame(Tick);
        }
        public static void Build(double ms) { if (_running) Builds.Add(ms); }
        private static void Tick(TimeSpan at)
        {
            if (_last is { } last) Intervals.Add((at - last).TotalMilliseconds);
            _last = at;
            if (Enabled && Top is { } top && Stopwatch.GetTimestamp() < _until) { top.RequestAnimationFrame(Tick); return; }
            _running = false;
            Report();
        }
        private static void Report()
        {
            if (_start == null || Intervals.Count == 0) { _drag = false; return; }
            var work = Counters.Since(_start);
            var sorted = Intervals.OrderBy(v => v).ToArray();
            double Percentile(double fraction) => sorted[Math.Max(0, (int)Math.Ceiling(sorted.Length * fraction) - 1)];
            string workload = _drag ? "drag" : "publication";
            _drag = false;
            int seq = ++FrameReports;
            var intervals = Intervals.Select(v => Math.Round(v, 1)).ToArray();
            var builds = Builds.Select(v => Math.Round(v, 1)).ToArray();
            Write(writer =>
            {
                writer.WriteString("Kind", "frames"); writer.WriteNumber("Seq", seq); writer.WriteString("Workload", workload);
                writer.WriteNumber("WindowMilliseconds", Math.Round(Stopwatch.GetElapsedTime(_started).TotalMilliseconds, 1));
                writer.WriteNumber("Frames", sorted.Length); writer.WriteNumber("MedianMs", Math.Round(Percentile(.5), 2));
                writer.WriteNumber("P95Ms", Math.Round(Percentile(.95), 2)); writer.WriteNumber("MaxMs", Math.Round(sorted[^1], 2));
                writer.WriteNumber("Over33", sorted.Count(v => v > 33)); writer.WriteNumber("Over50", sorted.Count(v => v > 50));
                writer.WriteNumber("Publications", work.Publications); writer.WriteNumber("Notifications", work.Notifications);
                writer.WriteNumber("FullBuilds", work.FullBuilds); writer.WriteNumber("Updates", work.Updates); writer.WriteNumber("TilesCreated", work.TilesCreated);
                writer.WriteNumber("ControlsCreated", work.ControlsCreated); writer.WriteNumber("LayoutPasses", work.LayoutPasses);
                writer.WriteNumber("TreeWalks", work.TreeWalks);
                writer.WriteNumber("BuildAllocatedBytes", work.BuildAllocatedBytes); writer.WriteNumber("AcknowledgeAllocatedBytes", work.AcknowledgeAllocatedBytes);
            });
            // The lists go on lines of their own, at most 100 values each: Android's log keeps only about 1,000 characters of a line.
            WriteList(seq, "BuildMs", builds); WriteList(seq, "IntervalsMs", intervals);
        }
    }
}
