using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>Projected battlefield with an optional live App-controller adapter.</summary>
public sealed partial class BattlefieldView : UserControl
{
    private PreparedScenes? _scenes;
    private bool _spanish;
    private double _textScale;
    private long _generation;
    private bool _attached;
    private Grid? _root, _overlay;
    private StackPanel? _leftDock, _rightDock;
    private bool _docksPopulated;
    private Grid? _columns;
    private TopLevel? _topLevel;
    private Control? _returnFocus;
    private readonly bool _ownsArtwork;
    private readonly Func<PreparedScenes, ClientSession>? _liveFactory;
    private ClientSession? _session;
    private BattlefieldPresentation? _model;
    private long _surface;
    private readonly List<Action> _admissions = [];
    private int _drawerMode;
    private bool _loggedReady;
    private SessionId? _boundSession;
    private readonly double[] _startupMeasures = new double[3], _startupArranges = new double[3], _startupBuilds = new double[3];
    private readonly int[] _startupMeasureCounts = new int[3], _startupArrangeCounts = new int[3];
    private int StartupPhase => _model == null ? 0 : _session?.Started == true ? 2 : 1;
    public ArtworkCache Artwork { get; }
    public BattlefieldStage? Stage { get; private set; }
    public ScrollViewer? HandScroll { get; private set; }
    public CardInspection? Inspection { get; private set; }
    public BattlefieldPresentation? Presentation => _model ?? (_scenes == null ? null : _spanish ? _scenes.Spanish : _scenes.English);
    public ClientSession? Session => _session;
    public BattlefieldView(PreparedScenes? scenes = null, bool spanish = false, double textScale = 1, ArtworkCache? artwork = null,
        Func<PreparedScenes, ClientSession>? liveFactory = null)
    {
        StartupTrace.Mark("view-constructor-enter");
        Artwork = artwork ?? new(); _ownsArtwork = artwork == null;
        _liveFactory = liveFactory;
        _scenes = scenes; _spanish = spanish; _textScale = textScale;
        Background = ClientTheme.Brush("table");
        Content = new TextBlock { Text = "Pocket Engine", Foreground = ClientTheme.Brush("ink"), FontFamily = ClientFonts.Names, FontWeight = FontWeight.ExtraBold, FontSize = 24,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        SizeChanged += (_, _) => UpdateDocking();
        LayoutUpdated += (_, _) => AcknowledgeLayout();
        InitializeGestures();
        StartupTrace.Mark("view-constructor-exit");
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        if (_startupLiveLogged) return base.MeasureOverride(availableSize);
        int phase = StartupPhase; long start = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return base.MeasureOverride(availableSize); }
        finally { _startupMeasures[phase] += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds; _startupMeasureCounts[phase]++; }
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_startupLiveLogged) return base.ArrangeOverride(finalSize);
        int phase = StartupPhase; long start = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return base.ArrangeOverride(finalSize); }
        finally { _startupArranges[phase] += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds; _startupArrangeCounts[phase]++; }
    }
    private void ReportStartupLayout(int phase, string name)
    {
        StartupTrace.Stage("scene." + name + ".build", _startupBuilds[phase]);
        StartupTrace.Layout(name, _startupMeasures[phase], _startupArranges[phase], _startupMeasureCounts[phase], _startupArrangeCounts[phase]);
    }
    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e); _attached = true;
        StartupTrace.Mark("view-attached");
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel != null)
        {
            _topLevel.BackRequested += BackRequested;
            _topLevel.AddHandler(KeyDownEvent, HostKeyDown, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }
        long loadingGeneration = ++_generation;
        try
        {
            _scenes ??= await SceneResources.LoadAsync();
            StartupTrace.Mark("view-content-observed");
            if (_attached && loadingGeneration == _generation)
            {
                _session = _liveFactory?.Invoke(_scenes);
                if (_session != null) { _surface = _session.AttachSurface(); _session.Changed += SessionChanged; }
                App.SurfaceStateChanged += SurfaceChanged;
                Build();
                if (!App.SurfaceActive) SurfaceChanged(false);
                else if (_session?.Started == true) RunFlow(() => _session.ResumeAsync(_surface));
            }
        }
        catch (Exception error)
        {
            if (_attached && loadingGeneration == _generation)
                Content = new ScrollViewer { Content = SceneText.Prose("Prepared match could not be loaded.\n" + error.Message, 16), Margin = new Thickness(20) };
        }
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false; ++_generation;
        CancelDrag();
        _watchdog?.Stop();
        if (_ownsArtwork) Artwork.Dispose();
        App.SurfaceStateChanged -= SurfaceChanged;
        if (_session != null) { _session.Changed -= SessionChanged; _session.DetachSurface(_surface); }
        if (_topLevel != null)
        {
            _topLevel.BackRequested -= BackRequested;
            _topLevel.RemoveHandler(KeyDownEvent, HostKeyDown);
        }
        base.OnDetachedFromVisualTree(e);
    }
    private void BackRequested(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_overlay?.IsVisible == true || _session?.IsTargeting == true) { CancelLocal(); e.Handled = true; }
    }
    private void HostKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { CancelLocal(); e.Handled = true; }
    }
    private void Build()
    {
        if (_scenes == null) return;
        long buildStart = _startupLiveLogged ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        var model = _session?.Started == true ? _session.Project(_spanish) : _spanish ? _scenes.Spanish : _scenes.English;
        if (model == null) return;
        var priorInspection = Inspection?.Card;
        bool samePublication = _model != null && DisplayStamp.Of(_model) == DisplayStamp.Of(model);
        if (!samePublication) { priorInspection = null; _drawerMode = 0; _choosingOffers = []; _offerStamp = null; }
        if (_dragStamp.HasValue && _dragStamp != DisplayStamp.Of(model)) CancelDrag();
        _model = model; _admissions.Clear();
        long generation = ++_generation;
        bool Authorized() => _attached && _generation == generation;
        Inspection = null;
        var root = _root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto") };
        SceneTextBlock.SetLocale(root, _spanish ? "es" : "en");
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("48,*,48,48,48"), Margin = new Thickness(4, 0) };
        Button Tool(string text, int column, Action action)
        {
            var button = ClientTheme.Tool(new Button { Content = SceneText.Name(text, 15), MinWidth = 48, MinHeight = 48, Padding = new Thickness(4) });
            button.Click += (_, _) => action(); Grid.SetColumn(button, column); toolbar.Children.Add(button); return button;
        }
        Tool("≡", 0, () => OpenDrawer(true));
        var title = SceneText.Name("Pocket Engine", 15); title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(6, 0);
        Grid.SetColumn(title, 1); toolbar.Children.Add(title);
        Tool(_spanish ? "ES" : "EN", 2, () => { _spanish = !_spanish; Build(); });
        Tool(_textScale > 1 ? "Aa+" : "Aa", 3, () => { _textScale = _textScale > 1 ? 1 : 1.5; Build(); });
        Tool("i", 4, () => OpenDrawer(false)); root.Children.Add(toolbar);
        var columns = _columns = new Grid { ColumnDefinitions = new ColumnDefinitions("0,*,0") };
        _docksPopulated = false;
        _leftDock = new StackPanel(); columns.Children.Add(_leftSurface = DockSurface(_leftDock, 0));
        _rightDock = new StackPanel(); columns.Children.Add(_rightSurface = DockSurface(_rightDock, 2));
        var stamp = DisplayStamp.Of(model);
        Stage = new BattlefieldStage(model, _spanish, _textScale, Artwork, _scenes.Artwork, Authorized, CardTap,
            _session == null ? null : () => RunFlow(() => EndTurnAsync(stamp)),
            _session == null ? null : () => RunFlow(() => _session.SelectEnergyAsync(stamp)),
            _session == null ? null : () => RunFlow(() => TargetAsync(stamp, null, true)), start: _session is { Started: false });
        _admissions.Add(() => Stage.EndTurnButton.IsEnabled = _session is { Started: false, Busy: false }
            || _session?.CanAdmit(stamp) == true && model.Decision?.Actions.Any(a => a.Role == ActionRole.EndTurn) == true);
        if (Stage.EnergyButton != null) _admissions.Add(() => Stage.EnergyButton.IsEnabled = _session?.CanAdmit(stamp) == true
            && model.Decision?.Actions.Any(a => a.Role == ActionRole.AttachEnergy) == true);
        Grid.SetColumn(Stage, 1); columns.Children.Add(Stage); Grid.SetRow(columns, 1); root.Children.Add(columns);
        // Wide windows have the room for the larger hand that a touch on the hand opens on phones.
        var hand = _handPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 4), HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var card in model.Hand.Cards)
            hand.Children.Add(new CardTile(card, true, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(card.ArtworkKey), Authorized, CardTap));
        SizeHand(Bounds.Width >= WideWidth);
        HandScroll = new ScrollViewer { Content = hand, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, MaxWidth = 760 };
        Grid.SetRow(HandScroll, 2); root.Children.Add(HandScroll);
        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 2, 8, 6), HorizontalAlignment = HorizontalAlignment.Center };
        status.Children.Add(SceneText.Prose(SceneText.T(_spanish, "hand"), 11 * _textScale));
        status.Children.Add(SceneText.Number(model.Player.HandCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + (model.Table?.HandLimit is { } limit ? " / " + limit.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""), 12 * _textScale));
        status.Children.Add(SceneText.Prose(SceneText.T(_spanish, "status-turn"), 11 * _textScale));
        status.Children.Add(SceneText.Number(model.Turn.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), 12 * _textScale));
        status.Children.Add(SceneText.Prose(_session?.Busy == true ? SceneText.T(_spanish, "status-waiting") : _session?.IsTargeting == true
            ? SceneText.T(_spanish, "status-choose-target") : SceneText.T(_spanish, "status-inspect-cards"), 11 * _textScale));
        Grid.SetRow(status, 3); root.Children.Add(status);
        _overlay = new Grid { Background = ClientTheme.Brush("scrim"), IsVisible = false };
        _overlay.PointerReleased += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, _overlay)) return;
            if (Inspection != null || _drawerMode > 0) CloseOverlay();
            else if (_session?.IsTargeting == true) CancelLocal();
            e.Handled = true;
        };
        Grid.SetRowSpan(_overlay, 4); root.Children.Add(_overlay);
        Content = root; UpdateDocking();
        BuildGestureLayers(root);
        root.Children.Remove(_overlay); root.Children.Add(_overlay);
        if (priorInspection != null) Inspect(priorInspection);
        else if (_drawerMode > 0) OpenDrawer(_drawerMode == 1);
        else if (!_choosingOffers.IsEmpty && _offerStamp == stamp) ShowOfferChooser(_choosingOffers, stamp);
        else ShowChoice();
        if (!_loggedReady) { _loggedReady = true; Console.WriteLine($"PocketEngine.Scene installed; resources/projection: {_scenes.ResourceAndProjectionMilliseconds} ms"); }
        if (_session?.Started == true && _boundSession != model.SessionId)
        { _boundSession = model.SessionId; Console.WriteLine($"PocketEngine.Session bound: {model.SessionId.Value}; revision: {model.Revision}"); }
        if (buildStart != 0) _startupBuilds[StartupPhase] += System.Diagnostics.Stopwatch.GetElapsedTime(buildStart).TotalMilliseconds;
    }
    private void UpdateDocking()
    {
        if (_columns == null || _leftDock == null || _rightDock == null) return;
        bool wide = Bounds.Width >= WideWidth;
        if (wide && !_docksPopulated)
        {
            _docksPopulated = true;
            _leftDock.Children.Add(PanelContent(true));
            _rightDock.Children.Add(PanelContent(false));
        }
        _columns.ColumnDefinitions[0].Width = new GridLength(wide ? DockWidth : 0);
        _columns.ColumnDefinitions[2].Width = new GridLength(wide ? DockWidth : 0);
        _leftDock.IsVisible = _rightDock.IsVisible = wide;
        if (_leftSurface != null && _rightSurface != null) _leftSurface.IsVisible = _rightSurface.IsVisible = wide;
        SizeHand(wide);
    }
    private const double WideWidth = 900, DockWidth = 220;
    private StackPanel? _handPanel;
    /// <summary>Hand cards are larger when the hand is expanded by touch, or always on a wide window, which has the room.</summary>
    private void SizeHand(bool wide)
    {
        if (_handPanel == null) return;
        bool large = _handExpanded || wide;
        foreach (var tile in _handPanel.Children.OfType<CardTile>())
        { tile.Width = large ? 116 : 88; tile.Height = (large ? 128 : 96) + (_textScale > 1 ? 12 : 0); }
    }
    private Control? _leftSurface, _rightSurface;
    /// <summary>A side panel's surface: a rounded card that scrolls when its content is taller than the window.</summary>
    private static Control DockSurface(StackPanel content, int column)
    {
        var surface = new Border { Background = ClientTheme.Brush("surface"), BorderBrush = ClientTheme.Brush("surfaceLine"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Margin = new Thickness(8, 4, 8, 8), IsVisible = false,
            Child = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } };
        Grid.SetColumn(surface, column);
        return surface;
    }
    private StackPanel PanelContent(bool history)
    {
        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        panel.Children.Add(SceneText.Name(history ? SceneText.T(_spanish, "recent-events") : SceneText.T(_spanish, "match-status"), 16 * _textScale));
        if (Presentation is not { } model) return panel;
        if (history)
        {
            foreach (var line in model.Events.History.TakeLast(8)) panel.Children.Add(SceneText.Prose(line, 13 * _textScale));
            if (model.Events.History.IsEmpty) panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "prepared-position-loaded"), 14 * _textScale));
        }
        else
        {
            panel.Children.Add(SceneText.Prose(_session is { Started: true } ? _session.Feedback
                : SceneText.T(_spanish, "prepared-preview-help"), 14 * _textScale));
            AddScenarios(panel);
            foreach (var board in new[] { model.Player, model.Opponent })
            {
                panel.Children.Add(SceneText.Name(board.PlayerId, 14 * _textScale));
                panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "energy-now") + SceneText.Energy(board.EnergyZone.Next, _spanish), 14 * _textScale));
                panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "energy-next-turn") + SceneText.Energy(board.EnergyZone.Preview, _spanish), 14 * _textScale));
                if (!board.EnergyZone.Queue.IsEmpty) panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "energy-extra-this-turn") + string.Join(", ", board.EnergyZone.Queue.Select(e => SceneText.Energy(e, _spanish))), 14 * _textScale));
                foreach (string effect in board.StandingEffects) panel.Children.Add(SceneText.Prose(effect, 14 * _textScale));
            }
            panel.Children.Add(SceneText.Prose(model.Decision?.Prompt ?? "", 14 * _textScale));
            foreach (var card in model.Player.Bench.Select(s => s.Pokemon).Prepend(model.Player.Active.Pokemon)
                .Concat(model.Opponent.Bench.Select(s => s.Pokemon).Prepend(model.Opponent.Active.Pokemon)).Where(c => c != null))
            {
                var captured = card!;
                var button = new Button { Content = SceneText.Prose(captured.Face?.Name ?? captured.Name, 14 * _textScale), MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch };
                button.Click += (_, _) => Inspect(captured); panel.Children.Add(button);
            }
        }
        return panel;
    }
    private void OpenDrawer(bool history)
    {
        if (_overlay == null) return;
        _previewLayer?.Children.Clear(); _previewCard = null;
        if (_parked != null) _parked.IsVisible = false;
        _drawerMode = history ? 1 : 2;
        _returnFocus = _topLevel?.FocusManager?.GetFocusedElement() as Control;
        Inspection = null;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var close = new Button { Content = SceneText.Prose(SceneText.T(_spanish, "close"), 15), MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => CloseOverlay(); root.Children.Add(close);
        var scroll = new ScrollViewer { Content = PanelContent(history) }; Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        _overlay.Children.Clear();
        _overlay.Children.Add(new Border { Background = ClientTheme.Brush("surface"), CornerRadius = new CornerRadius(14), Margin = new Thickness(10), Padding = new Thickness(6), MaxWidth = 440, Child = root });
        _overlay.IsVisible = true; close.Focus();
    }
    public void Inspect(CardPresentation card)
    {
        if (_overlay == null || _scenes == null || Presentation is not { } model) return;
        var visible = model.Hand.Cards.Concat(model.Player.Discard).Concat(model.Opponent.Discard)
            .Concat(model.Player.Bench.Select(s => s.Pokemon).Prepend(model.Player.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Opponent.Bench.Select(s => s.Pokemon).Prepend(model.Opponent.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Stadium is { } stadium ? [stadium.Card] : [])
            .Concat(model.Decision?.Choice?.Candidates.Select(c => c.Card).OfType<CardPresentation>() ?? [])
            .Concat(model.Decision?.Choice?.Options.Select(c => c.Card).OfType<CardPresentation>() ?? [])
            .FirstOrDefault(c => c.InstanceId == card.InstanceId && c.DefinitionKey == card.DefinitionKey);
        if (visible == null) return;
        _previewLayer?.Children.Clear(); _previewCard = null;
        if (_parked != null) _parked.IsVisible = false;
        card = visible;
        _returnFocus = _topLevel?.FocusManager?.GetFocusedElement() as Control;
        long generation = _generation;
        _drawerMode = 0;
        Inspection = new CardInspection(card, _spanish, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(card.ArtworkKey),
            () => _attached && _generation == generation, CloseOverlay, CardActions(card, generation));
        _overlay.Children.Clear(); _overlay.Children.Add(Inspection); _overlay.IsVisible = true;
    }
    public void CloseOverlay()
    {
        if (_overlay == null) return;
        _overlay.Children.Clear(); _overlay.IsVisible = false; Inspection = null;
        _choosingOffers = []; _offerStamp = null;
        _drawerMode = 0;
        if (_returnFocus is { } previous && TopLevel.GetTopLevel(previous) == _topLevel) previous.Focus();
        _returnFocus = null;
        ShowChoice();
        PositionParked();
    }
}
