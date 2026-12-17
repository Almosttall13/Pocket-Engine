using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;
using ClientApplication = PocketEngine.Client.Avalonia.App;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>Separate verification surface; not referenced by ordinary Android packages.</summary>
public static class ResourceWorkloadBridge
{
    private static WeakReference<ResourceWorkloadHost>? _current;
    public static Control CreateRoot()
    {
        var host = new ResourceWorkloadHost(); _current = new(host); return host;
    }
    public static void Request(string command)
    {
        if (_current?.TryGetTarget(out var host) == true) _ = host.RequestAsync(command);
    }
}

public sealed class ResourceWorkloadHost : UserControl
{
    // A recreated surface must wait for the previous surface's decoder and
    // compositor consumers to retire before allocating another artwork ledger.
    private static readonly SemaphoreSlim LedgerOwner = new(1, 1);
    private readonly DispatcherTimer _timer;
    private readonly TimeSpan _galleryHold;
    private readonly TimeSpan _pressureReleaseAfter;
    private readonly List<ArtworkLease> _pins = [];
    private readonly List<CardTile> _tiles = [];
    private readonly HashSet<int> _seen = [];
    private CancellationTokenSource? _cancel;
    private Task _operation = Task.CompletedTask;
    private PreparedScenes? _scenes;
    private ArtworkCache? _cache;
    /// <summary>The artwork cache the current workload draws from (checks).</summary>
    public ArtworkCache? Cache => _cache;
    private ArtworkMetrics _last = new(0, 0, 0, 0, 0, 0, 0);
    private BattlefieldView? _view;
    private ClientSession? _session;
    private LeasedArtwork? _full;
    private ScrollViewer? _scroll;
    private bool _attached, _ownsLedger, _spanish;
    private double _textScale = 1;
    private long _run, _heartbeat;
    private int _cases, _step;
    private string _mode = "idle", _phase = "idle", _selection = "";
    private string? _failure;
    private long _budget;
    private Stopwatch? _pressureClock;
    private string _releaseOrigin = "";
    private int _surfaceChanges;
    private WeakReference<CardInspection>? _lastInspection;
    private long _inspectionEpoch;

    public ResourceWorkloadHost(TimeSpan? galleryHold = null, TimeSpan? pressureReleaseAfter = null)
    {
        _galleryHold = galleryHold ?? TimeSpan.FromMilliseconds(600);
        _pressureReleaseAfter = pressureReleaseAfter ?? TimeSpan.FromSeconds(330);
        Background = Brush.Parse("#E9E6DB");
        Content = Label("Resource verification ready", 18);
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            _heartbeat++;
            if (_mode == "pressure" && _phase == "ready" && Admitted())
            {
                _pressureClock ??= Stopwatch.StartNew();
                if (_pressureClock.Elapsed >= _pressureReleaseAfter) _ = ReleaseAsync("timer");
            }
            if (_heartbeat % 5 == 0) Report("sample");
        });
    }
    public Task Operation => _operation;
    public string Phase => _phase;
    public string? Failure => _failure;
    public ClientSession? Session => _session;
    public BattlefieldView? View => _view;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e); _attached = true;
        ClientApplication.SurfaceStateChanged += SurfaceChanged; _timer.Start(); Report("attached");
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false; ClientApplication.SurfaceStateChanged -= SurfaceChanged;
        _timer.Stop(); _ = RequestAsync("stop"); base.OnDetachedFromVisualTree(e);
    }
    public Task RequestAsync(string command)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (command == "report") { Report("requested"); return Task.CompletedTask; }
        if (command == "release") return ReleaseAsync("command");
        if (command is not ("gallery" or "pressure" or "deny" or "stop"))
        { Report("unknown-command"); return Task.CompletedTask; }
        var previousCancel = _cancel; previousCancel?.Cancel();
        var cancellation = _cancel = new();
        return _operation = SequenceAsync(command, _operation, previousCancel, cancellation.Token);
    }
    private async Task SequenceAsync(string command, Task previous, CancellationTokenSource? oldCancel, CancellationToken token)
    {
        try
        {
            await previous; oldCancel?.Dispose();
            await RetireAsync(); token.ThrowIfCancellationRequested();
            _run++; _failure = null; _mode = command; _cases = _step = 0; _seen.Clear();
            _pressureClock = null; _releaseOrigin = ""; _surfaceChanges = 0;
            if (command == "stop") { _phase = "stopped"; Report("stopped"); return; }
            _phase = "preparing"; Report("starting");
            // The workloads draw the prepared turn (the start screen itself is an empty table).
            _scenes ??= await SceneResources.LoadFreshAsync(SceneResources.DefaultScenario); token.ThrowIfCancellationRequested();
            if (!await LedgerOwner.WaitAsync(TimeSpan.FromSeconds(30), token)) throw new TimeoutException("Previous artwork ledger did not retire.");
            _ownsLedger = true;
            _budget = command == "deny" ? 1024 : 16 * 1024 * 1024;
            // B5: the workloads run with the combined ledger: the cache keeps its own cap and reserves through the process ledger.
            _cache = new ArtworkCache(_budget, command == "deny" ? 0 : 4 * 1024 * 1024, ledger: ResourceManager.Ledger);
            await UntilAsync(() => _attached && ClientApplication.SurfaceActive, token);
            if (command == "gallery") await GalleryAsync(token);
            else
            {
                if (command == "pressure") await PinAsync(token);
                // The workloads measure the prepared turn (Energy previews, an Energy to attach), not a new match's opening placement.
                _session = new ClientSession(_scenes.Catalog!, startScenario: SceneResources.DefaultScenario) { Diagnostics = StartupTrace.Diagnostics };
                _view = new BattlefieldView(_scenes, artwork: _cache, liveFactory: _ => _session);
                Content = _view;
                await UntilAsync(() => _view.Stage?.IsArrangeValid == true && _view.Presentation != null, token);
                _phase = "ready"; Report("ready");
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Report("cancelled"); }
        catch (Exception error)
        {
            _failure = error.GetType().Name + ": " + error.Message; _phase = "failed"; Report("failed");
        }
    }
    private KeyValuePair<string, ArtworkSource>[] Samples()
    {
        var all = _scenes!.Artwork.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
        if (all.Length < 41) throw new InvalidOperationException("41 registered samples required.");
        var samples = all.Take(41).ToArray();
        _selection = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", samples.Select(p => p.Key + ":" + p.Value.Path))))).ToLowerInvariant();
        return samples;
    }
    private async Task GalleryAsync(CancellationToken token)
    {
        var samples = Samples();
        foreach (bool spanish in new[] { false, true })
            foreach (double scale in new[] { 1d, 1.5d })
            {
                _spanish = spanish; _textScale = scale; _seen.Clear(); _tiles.Clear();
                var grid = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var basis = _scenes!.English.Player.Active.Pokemon!;
                for (int i = 0; i < 40; i++)
                {
                    var card = basis with { InstanceId = "verification-gallery-" + i, ArtworkKey = samples[i].Key,
                        Name = (spanish ? "Muestra " : "Sample ") + (i + 1), Face = null, MaxHp = null };
                    var tile = new CardTile(card, false, scale, _cache!, samples[i].Value, () => _attached && !token.IsCancellationRequested)
                    { Width = 104, Height = 100 + (scale > 1 ? 18 : 0), Margin = new Thickness(4) };
                    _tiles.Add(tile); grid.Children.Add(tile);
                }
                _scroll = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
                _full = new LeasedArtwork(_cache!, samples[40].Value, () => _attached && !token.IsCancellationRequested, priority: ArtworkPriority.Full)
                    { Width = 300, Height = 185, HorizontalAlignment = HorizontalAlignment.Center };
                var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
                SceneTextBlock.SetLocale(root, spanish ? "es" : "en"); SceneTextBlock.SetTier(root, "resource-gallery");
                root.Children.Add(Label(spanish ? "Galería: 40 Board + un Full" : "Gallery: 40 Board + one Full", 16 * scale));
                Grid.SetRow(_full, 1); root.Children.Add(_full); Grid.SetRow(_scroll, 2); root.Children.Add(_scroll);
                var caption = Label((spanish ? "Texto " : "Text ") + (scale == 1 ? "1x" : "1.5x"), 14 * scale);
                Grid.SetRow(caption, 3); root.Children.Add(caption); Content = root;
                await Task.Delay(200, token); _phase = "running";
                double offset = 0;
                while (true)
                {
                    _scroll.Offset = new Vector(0, offset); await Task.Delay(200, token);
                    await UntilAsync(() => _full.IsInViewport && _full.HasArtwork && _tiles.Where(t => t.Artwork.IsInViewport).All(t => t.Artwork.HasArtwork), token);
                    if (!ClientApplication.SurfaceActive) throw new InvalidOperationException("Gallery surface interrupted.");
                    for (int i = 0; i < _tiles.Count; i++) if (_tiles[i].Artwork.IsInViewport && _tiles[i].Artwork.HasArtwork) _seen.Add(i);
                    if (_tiles.Where(t => !t.Artwork.IsInViewport).Any(t => t.Artwork.HasArtwork)) throw new InvalidOperationException("Offscreen gallery art retained a control lease.");
                    ValidateBudget(); _step++; Report("gallery-step"); await Task.Delay(_galleryHold, token);
                    double maximum = Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height);
                    if (offset >= maximum - 1) break;
                    offset = Math.Min(maximum, offset + Math.Max(1, _scroll.Viewport.Height * .75));
                }
                if (_seen.Count != 40) throw new InvalidOperationException("Gallery did not visit all forty Board images.");
                if (_cache!.Metrics.Denials != 0) throw new InvalidOperationException("Normal gallery denied an artwork allocation.");
                _cases++; Report("gallery-case-complete");
            }
        _phase = "complete"; Report("gallery-complete");
    }
    private async Task PinAsync(CancellationToken token)
    {
        var samples = Samples(); Content = Label("Preparing pinned-raster pressure", 18);
        foreach (int width in new[] { 2048, 80 })
            foreach (var sample in samples)
            {
                token.ThrowIfCancellationRequested();
                var result = await _cache!.RequestAsync(sample.Value, width, token, ArtworkPriority.Speculative);
                if (result.Lease != null) _pins.Add(result.Lease);
                else if (result.Kind == ArtworkResultKind.BudgetUnavailable) break;
                else throw new InvalidOperationException("Registered pressure sample failed: " + result.Kind);
            }
        if (_pins.Count == 0 || _cache!.Metrics.Denials == 0) throw new InvalidOperationException("Pinned workload did not reach its artwork budget.");
        ValidateBudget(); Report("pinned");
    }
    private bool Admitted() => _view?.Presentation is { } model && _session?.CanAdmit(DisplayStamp.Of(model)) == true;
    private void SurfaceChanged(bool active)
    {
        _surfaceChanges++;
        if (!active && _mode == "pressure" && _phase == "ready" && _pressureClock != null)
        { _failure = "Pressure surface interrupted"; _phase = "failed"; Report("failed"); }
    }
    private async Task ReleaseAsync(string origin)
    {
        await _operation;
        if (_mode != "pressure" || _cache == null || _phase == "failed") { Report("release-rejected"); return; }
        foreach (var pin in _pins) pin.Dispose(); _pins.Clear();
        _releaseOrigin = origin;
        _phase = "released"; Report("pressure-released");
    }
    private async Task RetireAsync()
    {
        Content = Label("Resource verification ready", 18);
        _tiles.Clear(); _full = null; _scroll = null; _view = null;
        if (_session != null) { await _session.CloseAsync(); await _session.Controller.DrainShutdownAsync(); _session = null; }
        foreach (var pin in _pins) pin.Dispose(); _pins.Clear();
        if (_cache != null)
        {
            _cache.Dispose(); await _cache.WhenIdleAsync();
            var clock = Stopwatch.StartNew();
            while (_cache.Metrics.OwnedBytes != 0 || _cache.Metrics.ReservedBytes != 0)
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException("Artwork consumers did not retire.");
                await Task.Delay(50);
            }
            _last = _cache.Metrics; _cache = null;
        }
        if (_ownsLedger) { _ownsLedger = false; LedgerOwner.Release(); }
    }
    private async Task UntilAsync(Func<bool> ready, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        while (!ready())
        {
            token.ThrowIfCancellationRequested();
            if (clock.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException("Resource workload did not settle.");
            await Task.Delay(50, token);
        }
    }
    private void ValidateBudget()
    {
        var metrics = _cache!.Metrics;
        if (metrics.OwnedBytes + metrics.ReservedBytes > _budget || metrics.PeakBytes > _budget || metrics.PeakQueued > 32 || metrics.Running > 1)
            throw new InvalidOperationException("Artwork ledger or queue exceeded its bound.");
    }
    public ResourceWorkloadSnapshot Snapshot()
    {
        Dispatcher.UIThread.VerifyAccess();
        var images = VisibleImages(this);
        var model = _view?.Presentation;
        var inspection = _view?.Inspection;
        if (inspection == null) _lastInspection = null;
        else if (_lastInspection?.TryGetTarget(out var prior) != true || !ReferenceEquals(prior, inspection))
        { _lastInspection = new(inspection); _inspectionEpoch++; }
        var inspectionImages = inspection == null ? [] : VisibleImages(inspection);
        return new(DateTimeOffset.UtcNow, _run, _mode, _phase, _failure, _heartbeat, ClientApplication.SurfaceActive,
            _cache?.Metrics ?? _last, _budget, SceneTextBlock.Metrics, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1,
            _mode == "gallery" ? (_spanish ? "es" : "en") : "", _mode == "gallery" ? _textScale : 0,
            _cases, _step, _seen.Count, _selection, _pins.Count,
            images.Length, images.Count(i => i.HasArtwork), images.Count(i => i.LastResult == ArtworkResultKind.BudgetUnavailable),
            images.Count(i => i.LastResult == ArtworkResultKind.Missing),
            _session?.Started == true, model != null && _session?.CanAdmit(DisplayStamp.Of(model)) == true,
            model?.Player.EnergyZone.Preview != null && model.Opponent.EnergyZone.Preview != null,
            model?.Turn.Number, model?.Player.Active.Pokemon?.AttachedEnergy.Length,
            _pressureClock?.Elapsed.TotalSeconds ?? 0, _pressureReleaseAfter.TotalSeconds, _releaseOrigin, _surfaceChanges,
            inspection != null, _inspectionEpoch, _session?.IsTargeting == true,
            inspectionImages.Length > 0 && inspectionImages.All(i => i.HasArtwork),
            inspectionImages.Count(i => i.LastResult == ArtworkResultKind.BudgetUnavailable), ResourceManager.Snapshot());
    }
    private static LeasedArtwork[] VisibleImages(Visual root) => root.GetVisualDescendants().OfType<LeasedArtwork>()
        .Where(i => i.HasSource && i.IsInViewport && i.IsVisible && i.Bounds.Width > 0 && i.Bounds.Height > 0
            && i.GetVisualAncestors().OfType<Control>().All(parent => parent.IsVisible)).ToArray();
    private static long _reportSequence;
    private void Report(string kind)
    {
        // Android's managed console logger truncates long records. Each ASCII
        // fragment fits beneath that limit; the native harness requires all parts.
        var unready = kind == "failed" ? VisibleImages(this).Where(i => !i.HasArtwork)
            .Select((i, index) => new { Index = index, Bounds = i.Bounds.ToString(), i.LastResult, Inspection = i.GetVisualAncestors().OfType<CardInspection>().Any() }).ToArray() : null;
        var data = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { Event = kind, State = Snapshot(), Unready = unready })));
        var sequence = Interlocked.Increment(ref _reportSequence);
        const int chunkSize = 600;
        var count = (data.Length + chunkSize - 1) / chunkSize;
        for (var index = 0; index < count; index++)
            Console.WriteLine($"PocketEngine.WorkloadPart {sequence}:{index}:{count}:{data.Substring(index * chunkSize, Math.Min(chunkSize, data.Length - index * chunkSize))}");
    }
    private static TextBlock Label(string text, double size) => new SceneTextBlock
    {
        Text = text, FontFamily = ClientFonts.Prose, FontSize = size, Foreground = Brush.Parse("#24332F"),
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8),
    };
}

public sealed record ResourceWorkloadSnapshot(DateTimeOffset UTC, long Run, string Mode, string Phase, string? Failure, long Heartbeat,
    bool SurfaceActive, ArtworkMetrics Artwork, long ArtworkBudgetBytes, SceneTextMetrics Text, double RenderScale, string GalleryLocale,
    double GalleryTextScale, int GalleryCases, int GalleryStep, int GallerySeen, string SelectionSHA256, int PinnedLeases,
    int VisibleArt, int ReadyArt, int DeniedArt, int MissingArt, bool SessionStarted, bool InputAdmitted, bool BothEnergyPreviews,
    int? Turn, int? ActiveEnergyCount, double PressureSeconds, double ReleaseAfterSeconds, string ReleaseOrigin, int SurfaceChanges,
    bool InspectionOpen, long InspectionEpoch, bool Targeting, bool InspectionArtReady, int InspectionDeniedArt, ResourceLedgerSnapshot? Ledger = null);
