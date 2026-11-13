using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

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

    public SeatController? Mode { get; }
    public string Activity { get; set; } = "";

    public void ReportSlowWork(long start, string operation)
    {
        ReportSlowWork(operation, Stopwatch.GetElapsedTime(start));
    }

    public void ReportSlowWork(string operation, TimeSpan elapsed)
    {
        if (elapsed.TotalMilliseconds >= 50)
            Console.WriteLine($"# Timing: {operation} took {elapsed.TotalMilliseconds:F0} ms during {Activity}");
    }

    public BattlefieldProfile(SeatController? mode)
    {
        Mode = mode;
        Console.WriteLine($"# {RuntimeInformation.OSDescription} | {Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")}"
            + $" | {Environment.ProcessorCount} logical processors available to .NET");
        _sampler = new System.Threading.Timer(_ => Sample(), null, 0, 10);
    }

    public IDisposable Measure(string label)
    {
        Activity = label;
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
        _process.Dispose();
    }

    private static string Mib(long bytes) => (bytes / (1024.0 * 1024)).ToString("F1");

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetGuiResources(IntPtr process, uint flags);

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
                _dispatchSamples.Add(elapsed.TotalMilliseconds);
                if (elapsed > _dispatch.Time) _dispatch = (elapsed, _profile.Activity);
                Volatile.Write(ref _postPending, 0);
            }, null);
        }

        private void RecordTick()
        {
            var now = _clock.Elapsed;
            var gap = now - _lastTick;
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

        using (var artwork = new LocalCardArtwork(root))
        {
            var subset = keys.Take(8).ToArray();
            TimeArtwork(artwork, subset, "cold decoded cache");
            TimeArtwork(artwork, subset, "warm decoded cache");
            using (profile.Measure($"full-size decode and cache eviction ({keys.Length} cards)"))
            {
                long requested = TimeArtwork(artwork, keys, "full art set");
                var (bytes, entries) = artwork.CacheUsage;
                Require(bytes <= LocalCardArtwork.DecodedCacheLimit
                    && (requested <= LocalCardArtwork.DecodedCacheLimit || entries < keys.Length),
                    "the decoded LRU evicts within its byte budget");
                Console.WriteLine($"# decoded cache after full set: {bytes / (1024.0 * 1024):F2} MiB in {entries} entries");
            }
        }

        using (var artwork = new LocalCardArtwork(root))
        {
            int maxHandSize = rules.Hand!.MaxSize;
            rules.Deck.StartingHandSize = maxHandSize;
            RunWindow(cards, rules, decks, form => ExerciseLargeHand(form, maxHandSize, profile), artwork: artwork);
        }
        CheckCompleteMatches(cards, decks, profile);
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

    private static async Task<(Bitmap?, double)> TimedLoad(LocalCardArtwork artwork, string key)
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
            [.. slots], new("Water", [], []), [], []);
        var timings = new List<double>();
        Find<CheckBox>(form, "ShowInspector").Checked = true;
        using (profile.Measure("large hand and repeated board refresh"))
        {
            for (int pass = 0; pass < 10; pass++)
            {
                for (int index = 0; index < handSize; index++)
                {
                    var timer = Stopwatch.StartNew();
                    board.ShowBoard(crowded with { Active = new(null, sample[index] with { Damage = index * 10 }) }, null, _ => null);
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
