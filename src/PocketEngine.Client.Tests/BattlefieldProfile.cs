using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace PocketEngine.Client.Tests;

internal sealed class BattlefieldProfile : IDisposable
{
    private const uint GdiObjects = 0;
    private const uint PeakGdiObjects = 2;
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly System.Threading.Timer _sampler;
    private readonly object _sync = new();
    private long _peakPrivateBytes;
    private long _scenarioPeak;
    private readonly Dictionary<(string Scenario, string Stage, MetricUnit Unit), Samples> _stages = new();
    private readonly List<object> _scenarios = new();
    private readonly List<object> _artworkMemory = new();
    private readonly List<object> _workflowWaits = new();
    private string _scenario = "startup";
    private readonly object _metadata;
    private bool _acceptSamples = true;
    private readonly IntPtr _originalAffinity;
    public OperationMetrics Metrics { get; } = new();
    internal bool Completed { get; set; }

    private sealed class Samples
    {
        internal int Count;
        internal double Max;
        internal readonly List<double> Values = new();
    }

    private void Record(OperationMeasurement sample)
    {
        lock (_sync)
        {
            if (!_acceptSamples) return;
            var key = (_scenario, sample.Stage, sample.Unit);
            if (!_stages.TryGetValue(key, out var series)) _stages[key] = series = new();
            series.Count++;
            series.Max = Math.Max(series.Max, sample.Value);
            if (series.Values.Count < 8192) series.Values.Add(sample.Value);
        }
    }

    public SeatController? Mode { get; }
    public bool ShortWorkflow { get; }
    public string Activity { get; set; } = "";

    internal void RecordWorkflowWait(string step, TimeSpan elapsed, string state, bool stillBusy)
    {
        var sample = new { Step = step, ElapsedMs = elapsed.TotalMilliseconds, State = state,
            StillBusy = stillBusy, ExceededNormalWatchdog = elapsed.TotalSeconds > 10 };
        _workflowWaits.Add(sample);
        Console.WriteLine("# workflow wait: " + JsonSerializer.Serialize(sample));
    }

    internal void RecordArtwork(string label, LocalCardArtwork artwork)
    {
        var memory = artwork.MemoryUsage;
        _artworkMemory.Add(new { Label = label, Usage = memory });
        Console.WriteLine($"# artwork memory {label}: cache={memory.CacheBytes}, callers={memory.OutstandingBytes}, in-flight={memory.InFlightBytes}, peak total={memory.PeakTotalBytes}, evictions={memory.Evictions}");
    }

    public void ReportSlowWork(long start, string operation)
    {
        ReportSlowWork(operation, Stopwatch.GetElapsedTime(start));
    }

    public void ReportSlowWork(string operation, TimeSpan elapsed)
    {
        if (elapsed.TotalMilliseconds >= 50)
            Console.WriteLine($"# Timing: {operation} took {elapsed.TotalMilliseconds:F0} ms during {Activity}");
    }

    public BattlefieldProfile(SeatController? mode, bool shortWorkflow = false)
    {
        Mode = mode;
        ShortWorkflow = shortWorkflow;
        _originalAffinity = _process.ProcessorAffinity;
        if (Environment.GetEnvironmentVariable("POCKET_PROFILE_TWO_CPU") == "1")
        {
            long available = _originalAffinity.ToInt64(), chosen = 0;
            int count = 0;
            for (int bit = 0; bit < 64 && count < 2; bit++)
                if ((available & (1L << bit)) != 0) { chosen |= 1L << bit; count++; }
            if (count != 2) throw new InvalidOperationException("Tier A profile requires two available logical CPUs.");
            _process.ProcessorAffinity = new IntPtr(chosen);
        }
        using var dpiProbe = new Control();
        dpiProbe.CreateControl();
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        bool memoryAvailable = GlobalMemoryStatusEx(ref memory);
        string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        _metadata = new
        {
            CapturedUtc = DateTimeOffset.UtcNow, Tier = Environment.GetEnvironmentVariable("POCKET_PROFILE_TIER") ?? "development",
            OS = RuntimeInformation.OSDescription, Runtime = RuntimeInformation.FrameworkDescription,
            CPU = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "unknown"),
            LogicalProcessors = Environment.ProcessorCount, Affinity = _process.ProcessorAffinity.ToInt64().ToString("X"),
            TotalPhysicalBytes = memoryAvailable ? memory.TotalPhysical : (ulong?)null,
            ControlDpi = dpiProbe.DeviceDpi, HighDpiMode = Application.HighDpiMode.ToString(),
            ScreenWidth = Screen.PrimaryScreen?.Bounds.Width, ScreenHeight = Screen.PrimaryScreen?.Bounds.Height,
            ArtworkManifestSha256 = Hash("data/images/artwork.json"), RulesetSha256 = Hash("data/rulesets/pocket-v2.json"),
            CardFilesSha256 = HashCardFiles(), DeckHashes = new[] { Hash("data/decks/honey-gather.json"), Hash("data/decks/mega-greninja-ex.json") },
            HumanSeed = 1122L, AiSeed = 4085175208534514763L,
            MctsIterations = 200, MctsDeterminizations = 8, MctsRolloutDepth = 40, MctsThreads = 1,
            ArtworkDecoder = "PNG; WebP paths checked by workflow suite", TimingsAreReports = true,
            WorkflowWatchdogSeconds = 60,
            Fixture = shortWorkflow ? "normal workflow: MaxTurns=4, MCTS only" : "full profiling workflow",
            NormalWorkflowWatchdogSeconds = 10,
            Sampling = "10 ms private-byte sampler; stage summaries retain first 8192 samples per scenario/stage"
        };
        Console.WriteLine("# metadata: " + JsonSerializer.Serialize(_metadata));
        Metrics.Observer = Record;
        _sampler = new System.Threading.Timer(_ => Sample(), null, 0, 10);
    }

    public IDisposable Measure(string label)
    {
        Activity = label;
        lock (_sync) _scenario = label;
        return new Scenario(this, label);
    }

    private void Sample()
    {
        lock (_sync)
        {
            _process.Refresh();
            long bytes = _process.PrivateMemorySize64;
            _scenarioPeak = Math.Max(bytes, _scenarioPeak);
            _peakPrivateBytes = Math.Max(bytes, _peakPrivateBytes);
        }
    }

    public void Dispose()
    {
        _sampler.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Sample();
        Console.WriteLine($"# process peak private bytes sampled every 10 ms: {Mib(_peakPrivateBytes)} MiB"
            + $" | Windows peak GDI objects: {GetGuiResources(_process.Handle, PeakGdiObjects)}");
        Metrics.Observer = null;
        lock (_sync) _acceptSamples = false;
        var stages = _stages.OrderBy(p => p.Key.Scenario, StringComparer.Ordinal).ThenBy(p => p.Key.Stage, StringComparer.Ordinal).Select(pair =>
        {
            var values = pair.Value.Values.Order().ToArray();
            double Percentile(double p) => values[(int)Math.Ceiling(values.Length * p) - 1];
            return new { pair.Key.Scenario, pair.Key.Stage, pair.Key.Unit, pair.Value.Count, Retained = values.Length,
                P50 = Percentile(.5), P95 = values.Length >= 20 ? Percentile(.95) : (double?)null,
                P99 = values.Length >= 100 ? Percentile(.99) : (double?)null, pair.Value.Max };
        }).ToArray();
        foreach (var stage in stages)
            Console.WriteLine($"# stage: {stage.Scenario} / {stage.Stage}: n={stage.Count}, p50={stage.P50:F3}, p95={stage.P95:F3}, p99={stage.P99:F3}, max={stage.Max:F3} {stage.Unit}");
        string? output = Environment.GetEnvironmentVariable("POCKET_PROFILE_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            File.WriteAllText(output, JsonSerializer.Serialize(new { SchemaVersion = 2, Completed, Metadata = _metadata,
                PeakPrivateBytes = _peakPrivateBytes, PeakGdiObjects = GetGuiResources(_process.Handle, PeakGdiObjects),
                ObserverFailures = Metrics.ObserverFailures, Scenarios = _scenarios, ArtworkMemory = _artworkMemory,
                WorkflowWaits = _workflowWaits, Stages = stages },
                new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } }));
        }
        _process.ProcessorAffinity = _originalAffinity;
        _process.Dispose();
    }

    private static string Mib(long bytes) => (bytes / (1024.0 * 1024)).ToString("F1");

    private static string HashCardFiles()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in Directory.EnumerateFiles("data/cards", "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath("data/cards", file).Replace('\\', '/')));
            hash.AppendData(new byte[] { 0 });
            hash.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetGuiResources(IntPtr process, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    private sealed class Scenario : IDisposable
    {
        private readonly BattlefieldProfile _profile;
        private readonly string _label;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly System.Windows.Forms.Timer _ui = new() { Interval = 15 };
        private readonly System.Threading.Timer _pulse;
        private readonly SynchronizationContext _context = SynchronizationContext.Current
            ?? throw new InvalidOperationException("The profile requires a UI message loop.");
        private readonly uint _initialGdi;
        private TimeSpan _lastTick;
        private TimeSpan _longestGap;
        private (TimeSpan Time, string Activity) _dispatch;
        private readonly List<double> _dispatchSamples = [];
        private string _gapActivity = "";
        private int _postPending;
        private bool _disposed;

        public Scenario(BattlefieldProfile profile, string label)
        {
            _profile = profile;
            _label = label;
            lock (profile._sync) profile._scenarioPeak = 0;
            profile.Sample();
            _initialGdi = GetGuiResources(profile._process.Handle, GdiObjects);
            _ui.Tick += (_, _) => RecordTick();
            _ui.Start();
            _pulse = new System.Threading.Timer(_ => Post(), null, 0, 15);
        }

        private void Post()
        {
            if (Interlocked.Exchange(ref _postPending, 1) != 0) return;
            long queued = Stopwatch.GetTimestamp();
            _context.Post(_ =>
            {
                if (_disposed) return;
                var elapsed = Stopwatch.GetElapsedTime(queued);
                _profile.Metrics.Record("ui.dispatch", elapsed.TotalMilliseconds, MetricUnit.Milliseconds);
                _dispatchSamples.Add(elapsed.TotalMilliseconds);
                if (elapsed > _dispatch.Time) _dispatch = (elapsed, _profile.Activity);
                Volatile.Write(ref _postPending, 0);
            }, null);
        }

        private void RecordTick()
        {
            var now = _clock.Elapsed;
            var gap = now - _lastTick;
            _profile.Metrics.Record("ui.message_loop_gap", gap.TotalMilliseconds, MetricUnit.Milliseconds);
            if (gap > _longestGap)
            {
                _longestGap = gap;
                _gapActivity = _profile.Activity;
            }
            _lastTick = now;
        }

        public void Dispose()
        {
            _ui.Dispose();
            _disposed = true;
            _pulse.DisposeAsync().AsTask().GetAwaiter().GetResult();
            RecordTick();
            _profile.Sample();
            long peak;
            lock (_profile._sync) peak = _profile._scenarioPeak;
            uint finalGdi = GetGuiResources(_profile._process.Handle, GdiObjects);
            _dispatchSamples.Sort();
            double p95 = _dispatchSamples.Count == 0 ? 0 : _dispatchSamples[(int)Math.Ceiling(_dispatchSamples.Count * .95) - 1];
            Console.WriteLine($"# {_label}: {Mib(peak)} MiB peak sampled private bytes | GDI {_initialGdi} → {finalGdi}"
                + $" | longest UI timer gap {_longestGap.TotalMilliseconds:F0} ms ({_gapActivity})"
                + $" | posted dispatch p95 {p95:F1} ms, max {_dispatch.Time.TotalMilliseconds:F0} ms ({_dispatch.Activity})");
            lock (_profile._sync)
            {
                _profile._scenarios.Add(new { Label = _label, PeakPrivateBytes = peak, InitialGdi = _initialGdi, FinalGdi = finalGdi,
                    LongestMessageLoopGapMs = _longestGap.TotalMilliseconds, LongestGapActivity = _gapActivity,
                    DispatchCount = _dispatchSamples.Count, DispatchP95Ms = _dispatchSamples.Count >= 20 ? p95 : (double?)null,
                    DispatchMaxMs = _dispatch.Time.TotalMilliseconds, DispatchMaxActivity = _dispatch.Activity });
                _profile._scenario = "between scenarios";
            }
        }
    }
}

internal static partial class MatchWindowChecks
{
    private static void RunBattlefieldProfile(CardDatabase cards, BattlefieldProfile profile)
    {
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }
            .Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
        if (profile.Mode != null)
        {
            CheckCompleteMatches(cards, decks, profile);
            return;
        }
        string root = Path.Combine("data", "images");
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "artwork.json")));
        string[] keys = manifest.RootElement.EnumerateObject().Select(card => card.Name).ToArray();
        Require(keys.Length >= 8, "the profile needs a representative local art set");

        using (var artwork = new LocalCardArtwork(root) { Metrics = profile.Metrics })
        {
            var subset = keys.Take(8).ToArray();
            using (profile.Measure("artwork: cold decoded cache")) TimeArtwork(artwork, subset, "cold decoded cache");
            profile.RecordArtwork("cold decoded cache", artwork);
            using (profile.Measure("artwork: warm decoded cache")) TimeArtwork(artwork, subset, "warm decoded cache");
            profile.RecordArtwork("warm decoded cache", artwork);
            using (profile.Measure($"full-size decode and cache eviction ({keys.Length} cards)"))
            {
                long requested = TimeArtwork(artwork, keys, "full art set");
                var (bytes, entries) = artwork.CacheUsage;
                Require(bytes <= LocalCardArtwork.DecodedCacheLimit
                    && (requested <= LocalCardArtwork.DecodedCacheLimit || entries < keys.Length),
                    "the decoded LRU evicts within its byte budget");
                Console.WriteLine($"# decoded cache after full set: {bytes / (1024.0 * 1024):F2} MiB in {entries} entries");
                profile.RecordArtwork("full art set", artwork);
            }
            var retained = new List<OwnedArtwork>();
            try
            {
                using (profile.Measure("24 retained full-size caller copies"))
                    foreach (string key in keys.Take(24))
                    {
                        var load = artwork.LoadAsync(key, new Size(744, 1039), CancellationToken.None);
                        WaitForTask(load, "retained caller copy");
                        retained.Add(load.Result ?? throw new InvalidOperationException("Expected retained artwork"));
                    }
                profile.RecordArtwork("24 retained full-size caller copies", artwork);
            }
            finally { foreach (var image in retained) image.Dispose(); }
            profile.RecordArtwork("retained caller copies released", artwork);
            artwork.Dispose();
            Require(artwork.MemoryUsage.TotalBytes == 0, "sequential artwork workload releases all ownership");
            profile.RecordArtwork("full art set after provider disposal", artwork);
        }

        using (var artwork = new LocalCardArtwork(root) { Metrics = profile.Metrics })
        {
            int maxHandSize = rules.Hand!.MaxSize;
            rules.Deck.StartingHandSize = maxHandSize;
            var controller = new MatchController(cards, rules, () => WorkflowSeed) { Metrics = profile.Metrics };
            RunWindow(cards, rules, decks, form => ExerciseLargeHand(form, maxHandSize, profile), controller: controller, artwork: artwork);
            FinishArtworkProfile("crowded hand and enlarged inspectors", artwork, profile);
        }
        CheckCompleteMatches(cards, decks, profile);
    }

    private static void FinishArtworkProfile(string label, LocalCardArtwork artwork, BattlefieldProfile profile)
    {
        WaitFor(() => artwork.MemoryUsage.OutstandingImages == 0 && artwork.MemoryUsage.ActiveDecodes == 0
            && artwork.MemoryUsage.QueuedRequests == 0 && artwork.MemoryUsage.ActiveRequests == 0
            && artwork.MemoryUsage.InFlightBytes == 0, "component images and pending artwork to release");
        profile.RecordArtwork(label + " after window close", artwork);
        artwork.Dispose();
        Require(artwork.MemoryUsage.TotalBytes == 0, "closed workflow and provider release every accounted byte");
        profile.RecordArtwork(label + " after provider disposal", artwork);
    }

    private static long TimeArtwork(LocalCardArtwork artwork, string[] keys, string label)
    {
        var timings = new List<double>(keys.Length);
        long decodedBytes = 0;
        foreach (string key in keys)
        {
            var load = TimedLoad(artwork, key);
            WaitForTask(load, "the profiled card decode");
            var (bitmap, elapsed) = load.Result;
            using var image = bitmap ?? throw new InvalidOperationException($"Expected offline artwork for {key}.");
            decodedBytes += (long)image.Width * image.Height * 4;
            timings.Add(elapsed);
        }
        timings.Sort();
        Console.WriteLine($"# {label}: {timings.Count} loads | p50 {timings[(timings.Count - 1) / 2]:F1} ms"
            + $" | p95 {timings[(int)Math.Ceiling(timings.Count * .95) - 1]:F1} ms");
        return decodedBytes;
    }

    private static async Task<(OwnedArtwork?, double)> TimedLoad(LocalCardArtwork artwork, string key)
    {
        var clock = Stopwatch.StartNew();
        var image = await artwork.LoadAsync(key, new Size(744, 1039), CancellationToken.None).ConfigureAwait(false);
        return (image, clock.Elapsed.TotalMilliseconds);
    }

    private static void ExerciseLargeHand(MatchForm form, int handSize, BattlefieldProfile profile)
    {
        var hand = Find<HandControl>(form, "Hand");
        var board = Find<PlayerBoardControl>(form, "PlayerBoard");
        var preview = Find<PictureBox>(form, "CardArtworkPreview");
        using (profile.Measure("first match with a ruleset-capacity opening hand"))
        {
            Find<Button>(form, "NewMatch").PerformClick();
            WaitFor(() => hand.Items.Count == handSize, "a ruleset-capacity opening hand");
        }
        var sample = hand.Items.Cast<CardRow>().Select(row => row.Card!).ToArray();
        var slots = new PokemonSlotPresentation[] { new(1, sample[1]), new(2, sample[2]), new(3, sample[3]) };
        var crowded = new PlayerBoardPresentation("Player 1", 0, handSize, 10, true, false, new(null, sample[0]),
            [.. slots], new(PocketEngine.Presentation.EnergyType.Water, [], []), [], []);
        var timings = new List<double>();
        Find<CheckBox>(form, "ShowInspector").Checked = true;
        using (profile.Measure("large hand and repeated board refresh"))
        {
            for (int pass = 0; pass < 10; pass++)
            {
                for (int index = 0; index < handSize; index++)
                {
                    var timer = Stopwatch.StartNew();
                    board.ShowBoard(crowded with { Active = new(null, sample[index] with { Damage = index * 10 }) }, _ => null);
                    hand.SelectedIndex = index;
                    Application.DoEvents();
                    timings.Add(timer.Elapsed.TotalMilliseconds);
                }
            }
            WaitFor(() => preview.Image != null, "artwork for the final rapid selection");
            Require(Find<TextBox>(form, "CardInspector").Text == sample[^1].Description, "the latest selection owns the inspector");
        }
        timings.Sort();
        Console.WriteLine($"# {handSize}-card hand, full Bench: {timings.Count} refresh/selection pairs"
            + $" | p95 {timings[(int)Math.Ceiling(timings.Count * .95) - 1]:F1} ms | max {timings[^1]:F1} ms");
        using (profile.Measure("offscreen board and hand paint"))
        using (var boardImage = new Bitmap(board.Width, board.Height))
        using (var handImage = new Bitmap(hand.Width, hand.Height))
            for (int pass = 0; pass < 100; pass++)
            {
                board.DrawToBitmap(boardImage, board.ClientRectangle);
                hand.DrawToBitmap(handImage, hand.ClientRectangle);
            }
        using (profile.Measure("first enlarged artwork window"))
            CheckFullArtwork(form, expectedSize: null);
        using (profile.Measure($"{handSize} further enlarged artwork windows"))
        {
            for (int index = 0; index < handSize; index++)
            {
                hand.SelectedIndex = index;
                CheckFullArtwork(form, expectedSize: null);
                Application.DoEvents();
            }
        }
    }
}
