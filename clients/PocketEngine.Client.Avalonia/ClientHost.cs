using Avalonia.Controls;
using Avalonia.Threading;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// What one client process owns (Milestone 4 B2, TD-11): the session, which survives an Android activity recreation; the artwork cache;
/// whether the host's surface is active (foreground on Android, not minimized on desktop); the resource report and its timer; the clock the
/// scene times feedback with; and a verification view a host may put in place of the table. <see cref="App"/> keeps its static members as
/// thin forwards to <see cref="Process"/>, so the hosts and checks call them as before.
/// </summary>
public sealed class ClientHost
{
    /// <summary>The process's host. Hosts and the app use this one; a check may build its own.</summary>
    public static ClientHost Process { get; } = new();

    private DispatcherTimer? _resourceTimer;

    /// <param name="artwork">
    /// The decoded-art cache; by default the platform's cap (16 MiB on Android, 64 MiB elsewhere), reserving through the process's ledger
    /// (<see cref="ResourceManager"/>) under the combined budget.
    /// </param>
    public ClientHost(ArtworkCache? artwork = null, TimeProvider? clock = null)
    {
        if (artwork == null)
        {
            long cap = OperatingSystem.IsAndroid() ? 16 * 1024 * 1024 : 64 * 1024 * 1024;
            ResourceManager.Ledger.SetLimit(ResourceOwner.Artwork, cap);
            artwork = new(cap, cap / 4, ledger: ResourceManager.Ledger);
        }
        Artwork = artwork;
        Clock = clock ?? TimeProvider.System;
    }

    /// <summary>The process's decoded-art cache, shared by every table it shows.</summary>
    public ArtworkCache Artwork { get; }
    /// <summary>The clock feedback cues are timed by.</summary>
    public TimeProvider Clock { get; }
    /// <summary>How long the table's feedback (moments, banners, the error notice) stays up; checks hold it longer to look at it.</summary>
    public FeedbackTimings Feedback { get; init; } = FeedbackTimings.Default;
    /// <summary>
    /// How many times as long as motion.json says cards take to move; 0 shows every board at once. Checks that do not look at motion use that.
    /// </summary>
    public double MotionPace { get; set; } = 1;
    /// <summary>Whether the device asks for less motion, where the host can read it. It holds until the player chooses in Settings, and is asked again for each motion.</summary>
    public static Func<bool>? DeviceReducesMotion { get; set; }
    /// <summary>Keeps the device's screen on, or lets it go off again, where the host can (Android). A phone that locks itself loses a match with someone nearby within minutes.</summary>
    public static Action<bool>? KeepScreenOn { get; set; }
    /// <summary>
    /// Lets questions that go to every device on the network through to this one, or no longer, where the host has to ask for that (Android). Without it many phones drop them
    /// to save power, and a match hosted there is found by its code alone.
    /// </summary>
    public static Action<bool>? HearNetwork { get; set; }
    /// <summary>The live session, once the first table has loaded its content; one per process.</summary>
    public ClientSession? Session { get; private set; }

    /// <summary>The process's session, made on first use from the loaded content.</summary>
    public ClientSession SessionFor(PreparedScenes scenes) => Session ??= new ClientSession(scenes.Catalog ?? throw new InvalidOperationException("Prepared content missing."))
    { AiPacing = App.OpponentPacing, Diagnostics = StartupTrace.Diagnostics, History = ResultHistory.OnDevice(), DeckFiles = SavedDeckFiles.OnDevice() };

    /// <summary>
    /// Whether the host's surface is active. Android: false in the background (between pause and resume). Desktop: false only while the
    /// window is minimized; losing focus keeps the table live (TD-07, owner decision 2026-12-12).
    /// </summary>
    public bool SurfaceActive { get; private set; } = true;
    /// <summary>Raised when <see cref="SurfaceActive"/> is set, with the new value.</summary>
    public event Action<bool>? SurfaceStateChanged;
    public void SetSurfaceActive(bool active) { SurfaceActive = active; SurfaceStateChanged?.Invoke(active); }

    /// <summary>A verification view a host puts in place of the table (the Android resource probe); null in ordinary hosts.</summary>
    public Func<Control>? ViewFactoryOverride { get; set; }

    /// <summary>
    /// Writes the resource report: the artwork and text caches, whether the surface is active and input admitted (no card identities, offers or
    /// private text), then every owner of image pixels with the managed heap, then the scene counters. Explicit diagnostic requests only.
    /// </summary>
    public void ReportResources()
    {
        var stamp = Session?.CurrentStamp;
        var memory = GC.GetGCMemoryInfo();
        Console.WriteLine("PocketEngine.Resources " + System.Text.Json.JsonSerializer.Serialize(new
        {
            UTC = DateTimeOffset.UtcNow.ToString("o"), Artwork = Artwork.Metrics,
            ArtworkBudgetBytes = Artwork.BudgetBytes, Text = SceneTextBlock.Metrics, SurfaceActive,
            SessionStarted = Session?.Started == true,
            InputAdmitted = stamp is { } current && Session!.CanAdmit(current),
        }));
        // Milestone 4 B0: every owner of image pixels (printed-card bakes and card parts included; reporting only, budgets unchanged), the
        // managed heap, and the scene counters. Separate lines, because Android's log keeps only about 1,000 characters of each.
        Console.WriteLine("PocketEngine.Images " + System.Text.Json.JsonSerializer.Serialize(new
        {
            Images = ClientPerf.Ledger(Artwork), PrintedBakeBudgetBytes = PrintedCards.BudgetBytes, PrintedBakesMade = PrintedCards.BakeCount, PrintedCards.PrebakesSkipped,
            Managed = new { HeapBytes = GC.GetTotalMemory(false), memory.TotalCommittedBytes, memory.HeapSizeBytes, Gen0 = GC.CollectionCount(0), Gen1 = GC.CollectionCount(1), Gen2 = GC.CollectionCount(2) },
        }));
        // Milestone 4 B5: the process ledger every owner reserves through, against the combined budget.
        Console.WriteLine("PocketEngine.Ledger " + System.Text.Json.JsonSerializer.Serialize(LedgerLine(ResourceManager.Snapshot())));
        Console.WriteLine("PocketEngine.Scene " + System.Text.Json.JsonSerializer.Serialize(ClientPerf.Counters));
    }

    /// <summary>The ledger on one short line: the budget, the total and every owner's held, peak and denied or overdrawn counts.</summary>
    internal static object LedgerLine(ResourceLedgerSnapshot ledger) => new
    {
        ledger.BudgetBytes, ledger.HeldBytes, ledger.PeakBytes, ledger.Denials, ledger.Overdrafts, ledger.Underflows,
        Owners = ledger.Owners.ToDictionary(o => o.Owner.ToString(), o => new[] { o.HeldBytes, o.PeakBytes, o.Denials, o.Overdrafts }),
    };

    /// <summary>Starts (every 10 s, and once now) or stops the resource report. UI thread.</summary>
    public void SetResourceSampling(bool enabled)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!enabled) { _resourceTimer?.Stop(); return; }
        _resourceTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Background, (_, _) => ReportResources());
        _resourceTimer.Start(); ReportResources();
    }

    /// <summary>The desktop app is exiting: stop sampling and let the caches go.</summary>
    public void Shutdown() { _resourceTimer?.Stop(); Artwork.Dispose(); SceneTextBlock.ClearCache(); PrintedCards.Clear(); CardParts.Default.ReleasePixels(); }
}
