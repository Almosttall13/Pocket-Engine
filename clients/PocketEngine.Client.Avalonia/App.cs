using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace PocketEngine.Client.Avalonia;

public sealed class App : Application
{
    private static readonly Lazy<Task> CatalogReader = new(PrepareCatalogReaderCoreAsync);
    public static Task PrepareCatalogReaderAsync() => CatalogReader.Value;
    private static async Task PrepareCatalogReaderCoreAsync()
    {
        StartupTrace.Mark("catalog-reader-requested");
        try
        {
            await PocketEngine.App.PreparedMatchCatalog.PrepareReaderAsync().ConfigureAwait(false);
            StartupTrace.Mark("catalog-reader-ready");
        }
        catch (Exception error)
        {
            // Load observes the same task and presents its normal failure UI.
            Console.WriteLine("PocketEngine catalog reader preparation failed: " + error.GetType().Name);
        }
    }
    private static readonly ArtworkCache ProcessArtwork = OperatingSystem.IsAndroid()
        ? new(16 * 1024 * 1024, 4 * 1024 * 1024) : new(64 * 1024 * 1024, 16 * 1024 * 1024);
    private static ClientSession? ProcessSession;
    private static DispatcherTimer? ResourceTimer;
    public static event Action<bool>? SurfaceStateChanged;
    public static bool SurfaceActive { get; private set; } = true;
    public static void SetSurfaceActive(bool active) { SurfaceActive = active; SurfaceStateChanged?.Invoke(active); }
    // Explicit diagnostic request only; no card identities, offers or private text.
    public static void ReportResources()
    {
        var stamp = ProcessSession?.CurrentStamp;
        var memory = GC.GetGCMemoryInfo();
        Console.WriteLine("PocketEngine.Resources " + System.Text.Json.JsonSerializer.Serialize(new
        {
            UTC = DateTimeOffset.UtcNow.ToString("o"), Artwork = ProcessArtwork.Metrics,
            ArtworkBudgetBytes = ProcessArtwork.BudgetBytes, Text = SceneTextBlock.Metrics, SurfaceActive,
            SessionStarted = ProcessSession?.Started == true,
            InputAdmitted = stamp is { } current && ProcessSession!.CanAdmit(current),
        }));
        // Milestone 4 B0: every owner of image pixels (printed-card bakes and card parts included; reporting only, budgets unchanged), the
        // managed heap, and the scene counters. Separate lines, because Android's log keeps only about 1,000 characters of each.
        Console.WriteLine("PocketEngine.Images " + System.Text.Json.JsonSerializer.Serialize(new
        {
            Images = ClientPerf.Ledger(ProcessArtwork), PrintedBakeBudgetBytes = PrintedCards.BudgetBytes, PrintedBakesMade = PrintedCards.BakeCount,
            Managed = new { HeapBytes = GC.GetTotalMemory(false), memory.TotalCommittedBytes, memory.HeapSizeBytes, Gen0 = GC.CollectionCount(0), Gen1 = GC.CollectionCount(1), Gen2 = GC.CollectionCount(2) },
        }));
        Console.WriteLine("PocketEngine.Scene " + System.Text.Json.JsonSerializer.Serialize(ClientPerf.Counters));
    }
    public static void SetResourceSampling(bool enabled)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!enabled) { ResourceTimer?.Stop(); return; }
        ResourceTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Background, (_, _) => ReportResources());
        ResourceTimer.Start(); ReportResources();
    }
    public override void Initialize()
    {
        StartupTrace.Mark("app-initialize-enter");
        // Every host (desktop, Android, the headless checks) goes through here before its first view.
        ClientErrors.Install();
        _ = PrepareCatalogReaderAsync();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Styles.Add(new FluentTheme());
        StartupTrace.Stage("framework.theme", clock.Elapsed.TotalMilliseconds); clock.Restart();
        Styles.Add(ClientTheme.ButtonStyles());
        StartupTrace.Stage("client.button-styles", clock.Elapsed.TotalMilliseconds);
        // Overlap packaged content preparation with platform/window setup.
        // BattlefieldView observes the shared task and presents any load failure.
        _ = SceneResources.LoadAsync();
        StartupTrace.Mark("app-initialize-exit");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        StartupTrace.Mark("framework-initialization-enter");
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = CreateDesktopWindow();
            // --perf: frame intervals during publication bursts and drags, and the resource report every 10 s (diagnostic runs only).
            if (desktop.Args?.Contains("--perf", StringComparer.Ordinal) == true)
                Dispatcher.UIThread.Post(() => { ClientPerf.FramesEnabled = true; SetResourceSampling(true); }, DispatcherPriority.Background);
            desktop.Exit += (_, _) => { ResourceTimer?.Stop(); ProcessArtwork.Dispose(); SceneTextBlock.ClearCache(); };
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime android)
            android.MainViewFactory = CreateBattlefieldView;
        base.OnFrameworkInitializationCompleted();
        StartupTrace.Mark("framework-initialization-exit");
    }

    // Hosts can explicitly substitute a verification surface. Ordinary hosts
    // leave this unset and retain the existing match/cache lifetime.
    public static Func<Control>? ViewFactoryOverride { get; set; }
    public static Control CreateBattlefieldView()
    {
        if (ViewFactoryOverride?.Invoke() is { } substitute) return substitute;
        // The language and text size the player chose last time (TD-08); a fresh install starts in English at Standard text.
        var settings = SettingsStore.Load();
        var view = new BattlefieldView(spanish: settings.Spanish, textScale: settings.TextScale, artwork: ProcessArtwork,
            liveFactory: scenes => ProcessSession ??= new ClientSession(scenes.Catalog ?? throw new InvalidOperationException("Prepared content missing."))
            { AiPacing = OpponentPacing, Diagnostics = StartupTrace.Diagnostics });
        view.SettingsChanged += SettingsStore.Save;
        return view;
    }
    /// <summary>How long each opponent move stays on screen before the next one (the Moto G showed a whole opponent turn and a KO in under 3 s).</summary>
    public static readonly TimeSpan OpponentPacing = TimeSpan.FromMilliseconds(900);
    // Start desktop development at the phone reference size; wider windows remain resizable.
    public static Window CreateDesktopWindow()
    {
        var window = new Window { Title = "Pocket Engine", Width = 360, Height = 640, MinWidth = 360, MinHeight = 640, Content = CreateBattlefieldView() };
        window.Deactivated += (_, _) => SetSurfaceActive(false);
        window.Activated += (_, _) => SetSurfaceActive(true);
        bool closing = false;
        window.Closing += async (_, e) =>
        {
            if (ProcessSession == null || closing) return;
            e.Cancel = true; closing = true;
            try { await ProcessSession.CloseAsync(); }
            catch (Exception error) { Console.WriteLine("Client shutdown: " + error.GetType().Name); }
            finally { window.Close(); }
        };
        return window;
    }

    public static Control CreateBootstrapView() => new Border
    {
        Background = ClientTheme.Brush("table"),
        Padding = new Thickness(24),
        Child = new StackPanel
        {
            Spacing = 16,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = "Pocket Engine",
                    FontFamily = ClientFonts.Names,
                    FontWeight = ClientFonts.NamesWeight,
                    FontSize = 28,
                    TextAlignment = TextAlignment.Center,
                },
                new TextBlock
                {
                    Text = "Battlefield client setup",
                    FontFamily = ClientFonts.Prose,
                    FontSize = 18,
                    TextAlignment = TextAlignment.Center,
                },
                new TextBlock
                {
                    Text = "120   +30",
                    FontFamily = ClientFonts.Numbers,
                    FontWeight = ClientFonts.NumbersWeight,
                    FontSize = 24,
                    TextAlignment = TextAlignment.Center,
                },
            },
        },
    };
}
