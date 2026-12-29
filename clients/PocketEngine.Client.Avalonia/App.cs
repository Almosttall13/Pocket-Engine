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
    // What the process owns lives in ClientHost (Milestone 4 B2, TD-11); these forwards keep the hosts' and checks' calls as they were.
    public static event Action<bool>? SurfaceStateChanged
    {
        add => ClientHost.Process.SurfaceStateChanged += value;
        remove => ClientHost.Process.SurfaceStateChanged -= value;
    }
    public static bool SurfaceActive => ClientHost.Process.SurfaceActive;
    public static void SetSurfaceActive(bool active) => ClientHost.Process.SetSurfaceActive(active);
    // Explicit diagnostic request only; no card identities, offers or private text.
    public static void ReportResources() => ClientHost.Process.ReportResources();
    public static void SetResourceSampling(bool enabled) => ClientHost.Process.SetResourceSampling(enabled);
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
            desktop.Exit += (_, _) => ClientHost.Process.Shutdown();
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime android)
            android.MainViewFactory = CreateBattlefieldView;
        base.OnFrameworkInitializationCompleted();
        StartupTrace.Mark("framework-initialization-exit");
    }

    // Hosts can explicitly substitute a verification surface. Ordinary hosts
    // leave this unset and retain the existing match/cache lifetime.
    public static Func<Control>? ViewFactoryOverride
    {
        get => ClientHost.Process.ViewFactoryOverride;
        set => ClientHost.Process.ViewFactoryOverride = value;
    }
    public static Control CreateBattlefieldView()
    {
        var host = ClientHost.Process;
        if (host.ViewFactoryOverride?.Invoke() is { } substitute) return substitute;
        // What the player chose last time (TD-08); a fresh install starts in English at Standard text, with motion as the device asks.
        var settings = SettingsStore.Load();
        var view = new BattlefieldView(spanish: settings.Spanish, textScale: settings.TextScale, artwork: host.Artwork, liveFactory: host.SessionFor, host: host, motion: settings.Motion, animationPace: settings.AnimationPace);
        view.SettingsChanged += SettingsStore.Save;
        return view;
    }
    /// <summary>How long each opponent move stays on screen before the next one (the Moto G showed a whole opponent turn and a KO in under 3 s).</summary>
    public static readonly TimeSpan OpponentPacing = TimeSpan.FromMilliseconds(900);
    /// <summary>The desktop window: always portrait, opened at a size that fits the screen (<see cref="DesktopWindow"/>).</summary>
    public static Window CreateDesktopWindow()
    {
        var window = new Window { Title = "Pocket Engine", Content = CreateBattlefieldView() };
        DesktopWindow.KeepPortrait(window);
        // TD-07 (owner decision 2026-12-12): a window that loses focus keeps the table live; only a minimized window pauses it.
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property != Window.WindowStateProperty) return;
            bool active = window.WindowState != WindowState.Minimized;
            if (active != ClientHost.Process.SurfaceActive) SetSurfaceActive(active);
        };
        bool closing = false;
        window.Closing += async (_, e) =>
        {
            if (ClientHost.Process.Session is not { } session || closing) return;
            e.Cancel = true; closing = true;
            try { await session.CloseAsync(); if (LanPlay.Of(session) is { } nearby) await nearby.LeaveAsync(); }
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
