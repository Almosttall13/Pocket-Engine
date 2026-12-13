using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    private bool _targetsReportedInOpening;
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
        Content = new TextBlock { Text = "Pocket Engine", Foreground = ClientTheme.Brush("ink"), FontFamily = ClientFonts.Names, FontWeight = ClientFonts.NamesWeight, FontSize = 24,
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
        ClientErrors.Shown += ShowErrorNotice;
        _topLevel = TopLevel.GetTopLevel(this);
        ClientPerf.Attach(_topLevel);
        ClientPerf.TargetsRequested += ReportTargets;
        if (_topLevel != null)
        {
            _topLevel.BackRequested += BackRequested;
            _topLevel.AddHandler(KeyDownEvent, HostKeyDown, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }
        long loadingGeneration = ++_generation;
        try
        {
            if (_scenes == null)
            {
                var loading = SceneResources.LoadAsync();
                if (!loading.IsCompleted) StartupWarmup.Start(_spanish);
                _scenes = await loading;
            }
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
        ClientErrors.Shown -= ShowErrorNotice;
        ClientPerf.TargetsRequested -= ReportTargets;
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
        var perf = ClientPerf.Begin();
        try { BuildScene(); }
        finally { ClientPerf.EndBuild(perf); }
    }
    private bool _countControls;
    private void BuildScene()
    {
        if (_scenes == null) return;
        long buildStart = _startupLiveLogged ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        var model = _session?.Started == true ? _session.Project(_spanish) : _spanish ? _scenes.Spanish : _scenes.English;
        if (model == null) return;
        var priorInspection = Inspection?.Card;
        bool samePublication = _model != null && DisplayStamp.Of(_model) == DisplayStamp.Of(model);
        if (!samePublication) ClientPerf.Publication();
        _countControls = true;
        if (!samePublication) { priorInspection = null; _drawerMode = 0; _choosingOffers = []; _offerStamp = null; _handExpanded = false; }
        if (_dragStamp.HasValue && _dragStamp != DisplayStamp.Of(model)) CancelDrag();
        _model = model; _admissions.Clear();
        long generation = ++_generation;
        bool Authorized() => _attached && _generation == generation;
        Inspection = null;
        // No app bar and no footer: the board runs from the top edge to the hand. The menu button on the board opens Settings and
        // the Battle Log, and the side panels dock on wide windows or open from edge tabs.
        var root = _root = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        SceneTextBlock.SetLocale(root, _spanish ? "es" : "en");
        var columns = _columns = new Grid { ColumnDefinitions = new ColumnDefinitions("0,*,0") };
        _docksPopulated = false;
        _leftDock = new StackPanel(); columns.Children.Add(_leftSurface = DockSurface(_leftDock, 0));
        _rightDock = new StackPanel(); columns.Children.Add(_rightSurface = DockSurface(_rightDock, 2));
        var stamp = DisplayStamp.Of(model);
        Stage = new BattlefieldStage(model, _spanish, _textScale, Artwork, _scenes.Artwork, Authorized, CardTap,
            _session == null ? null : () => RunFlow(() => EndTurnAsync(stamp)),
            _session == null ? null : () => RunFlow(() => _session.SelectEnergyAsync(stamp)),
            _session == null ? null : slot => RunFlow(() => TargetAsync(stamp, null, slot)), start: _session is { Started: false },
            menu: () => OpenDrawer(DrawerMenu), effects: () => OpenDrawer(DrawerStatus));
        if (Stage.EnergyButton != null) BindEnergyDrag(Stage.EnergyButton);
        _admissions.Add(() => Stage.EndTurnButton.IsEnabled = _session is { Started: false, Busy: false }
            || _session?.CanAdmit(stamp) == true && model.Decision?.Actions.Any(a => a.Role == ActionRole.EndTurn) == true);
        if (Stage.EnergyButton != null) _admissions.Add(() => Stage.EnergyButton.IsEnabled = _session?.CanAdmit(stamp) == true
            && model.Decision?.Actions.Any(a => a.Role == ActionRole.AttachEnergy) == true);
        Grid.SetColumn(Stage, 1); columns.Children.Add(Stage);
        _leftTab = EdgeTab(true); _rightTab = EdgeTab(false);
        columns.Children.Add(_leftTab); columns.Children.Add(_rightTab);
        root.Children.Add(columns);
        // The hand fans along the bottom edge under the stage. Its overlap comes from the ruleset's hand limit; the first touch hold
        // expands it and shows the "Hand N" pill. A hand larger than the limit planned for pans sideways.
        int handLimit = model.Table?.HandLimit ?? TableLayout.Default.Hand.FallbackLimit;
        var hand = _handFan = new HandFan(TableLayout.Default.Hand, handLimit) { Name = "hand_fan", HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var card in model.Hand.Cards)
            hand.Add(new CardTile(card, true, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(card.ArtworkKey), Authorized, CardTap, _spanish));
        HandScroll = new ScrollViewer { Content = hand, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _handPill = new Border { Name = "hand_pill", Background = ClientTheme.Brush("surface"), BorderBrush = ClientTheme.Brush("surfaceLine"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 1), HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
            Child = SceneText.Name(SceneText.T(_spanish, "hand") + " " + model.Hand.Cards.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), 11 * _textScale) };
        var handArea = _handArea = new StackPanel { Name = "hand_area", Children = { _handPill, HandScroll } };
        ShowHandExpansion();
        Grid.SetRow(handArea, 1); root.Children.Add(handArea);
        // The choice treatments draw over the board and the hand, under previews, the drag ghost, the parked card and the overlay.
        _choiceLayer = new Grid { Name = "choice_layer" };
        Grid.SetRowSpan(_choiceLayer, 2); root.Children.Add(_choiceLayer);
        _overlay = new Grid { Background = ClientTheme.Brush("scrim"), IsVisible = false };
        _overlay.PointerReleased += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, _overlay)) return;
            if (Inspection != null || _drawerMode > 0) CloseOverlay();
            else if (_session?.IsTargeting == true) CancelLocal();
            e.Handled = true;
        };
        Grid.SetRowSpan(_overlay, 2); root.Children.Add(_overlay);
        Content = root; UpdateDocking();
        BuildGestureLayers(root);
        root.Children.Remove(_overlay); root.Children.Add(_overlay);
        AddCoinBanner(root, model);
        ShowMoments(model);
        if (_errorNotice != null) { (_errorNotice.Parent as Panel)?.Children.Remove(_errorNotice); Grid.SetRowSpan(_errorNotice, 2); root.Children.Add(_errorNotice); }
        ShowChoice();
        Prebake(model);
        if (priorInspection != null) Inspect(priorInspection);
        else if (_drawerMode > 0) OpenDrawer(_drawerMode);
        else if (!_choosingOffers.IsEmpty && _offerStamp == stamp) ShowOfferChooser(_choosingOffers, stamp);
        if (!_loggedReady) { _loggedReady = true; Console.WriteLine($"PocketEngine.Scene installed; resources/projection: {_scenes.ResourceAndProjectionMilliseconds} ms"); }
        if (_session?.Started == true && _boundSession != model.SessionId)
        { _boundSession = model.SessionId; Console.WriteLine($"PocketEngine.Session bound: {model.SessionId.Value}; revision: {model.Revision}"); }
        if (buildStart != 0) _startupBuilds[StartupPhase] += System.Diagnostics.Stopwatch.GetElapsedTime(buildStart).TotalMilliseconds;
    }
    /// <summary>
    /// Bakes the printed Full card of every Pokémon in view (your hand, both boards and any choice) while the app is idle, at the
    /// width a Full card is shown at here, so the hold preview and inspection open on a card that is already built. From the first
    /// publication of a match, and again as new cards come into view; cards already baked are skipped.
    /// </summary>
    private void Prebake(BattlefieldPresentation model)
    {
        int width = PrintedCards.PreferredWidth;
        if (width <= 0)
        {
            double scaling = _topLevel?.RenderScaling ?? TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            double shown = Bounds.Width > 0 ? Math.Min(420, Bounds.Width) : 360;
            width = PrintedCards.Bucket(shown * scaling);
        }
        // The printed card holds printed values only, so a card is baked once however the match changes it.
        var cards = model.Hand.Cards
            .Concat(model.Player.Bench.Select(s => s.Pokemon).Prepend(model.Player.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Opponent.Bench.Select(s => s.Pokemon).Prepend(model.Opponent.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Decision?.Choice is { } choice ? choice.Candidates.Select(c => c.Card).Concat(choice.Options.Select(o => o.Card)).OfType<CardPresentation>() : []);
        PrintedCards.Prebake(cards, _spanish, width, card => PrintedCards.Artist(_scenes?.Artwork.GetValueOrDefault(card.ArtworkKey)));
    }
    /// <summary>
    /// Diagnostic runs only: where the opening candidates (the visible strip of each in the hand), the opening tray's Ready and End Turn
    /// are now, in the screen's physical pixels (<see cref="ClientPerf.ScreenOffset"/>), so the phone frame script taps the right card
    /// whatever the deal. Reported when frame sampling is turned on, and once more when the opening placement has left the table, since
    /// End Turn sits lower once play starts.
    /// </summary>
    private void ReportTargets()
    {
        if (_topLevel is not { } top || _model == null) return;
        _targetsReportedInOpening = _model.Decision?.Opening != null;
        double scale = top.RenderScaling;
        var (offsetX, offsetY) = ClientPerf.ScreenOffset;
        (int, int)? At(Visual? control, Point? local = null) => control != null && control.IsEffectivelyVisible
            && control.TranslatePoint(local ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), top) is { } p
            ? ((int)Math.Round(p.X * scale) + offsetX, (int)Math.Round(p.Y * scale) + offsetY) : null;
        var candidates = new List<(int, int)>();
        if (_model.Decision?.Opening is { } opening && _handFan != null)
        {
            var ids = opening.Candidates.Select(c => c.InstanceId).ToHashSet(StringComparer.Ordinal);
            foreach (var tile in _handFan.Children.OfType<CardTile>().Where(t => ids.Contains(t.Card.InstanceId)))
                if (At(tile, _handFan.VisiblePoint(tile)) is { } point) candidates.Add(point);
        }
        ClientPerf.Walk("report-targets");
        var ready = this.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "submit_opening" && c.IsEffectivelyVisible);
        ClientPerf.Targets(candidates, At(ready), At(Stage?.EndTurnButton));
    }
    /// <summary>Draws the table again in English or Spanish, as Settings does.</summary>
    public void SetLanguage(bool spanish) { _spanish = spanish; Build(); SettingsChanged?.Invoke(Settings); }
    /// <summary>The language and text size on screen.</summary>
    public ClientSettings Settings => new(_spanish, _textScale);
    /// <summary>Raised after Settings changes the language or the text size; the app keeps them in <see cref="SettingsStore"/>.</summary>
    public event Action<ClientSettings>? SettingsChanged;
    private void SetTextScale(double scale) { _textScale = scale; Build(); SettingsChanged?.Invoke(Settings); }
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
        if (_leftTab != null && _rightTab != null) _leftTab.IsVisible = _rightTab.IsVisible = !wide;
        if (_choiceLayer != null) _choiceLayer.Margin = new Thickness(wide ? DockWidth : 0, 0, wide ? DockWidth : 0, 0);
        if (HandScroll != null) HandScroll.Margin = new Thickness(wide ? DockWidth : 0, 0, wide ? DockWidth : 0, 0);
        _handFan?.SetReference(Bounds.Width - (wide ? 2 * DockWidth : 0), Bounds.Height);
    }
    private const double WideWidth = 900, DockWidth = 220;
    private HandFan? _handFan;
    private Border? _handPill;
    private Control? _handArea;
    /// <summary>The player's hand.</summary>
    public HandFan? Hand => _handFan;
    /// <summary>Shows the hand whole with its "Hand N" pill after the first touch hold, or collapsed to the top of each card.</summary>
    private void ShowHandExpansion()
    {
        if (_handFan != null) _handFan.Expanded = _handExpanded;
        if (_handPill != null) _handPill.IsVisible = _handExpanded;
    }
    private Control? _leftSurface, _rightSurface;
    /// <summary>A side panel's surface: a rounded card that scrolls when its content is taller than the window.</summary>
    private static Control DockSurface(StackPanel content, int column)
    {
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        // The left panel is the Battle Log: it shows its newest line.
        if (column == 0) ScrollToEndOnce(scroll);
        var surface = new Border { Background = ClientTheme.Brush("surface"), BorderBrush = ClientTheme.Brush("surfaceLine"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Margin = new Thickness(8, 4, 8, 8), IsVisible = false, Child = scroll };
        Grid.SetColumn(surface, column);
        return surface;
    }
    /// <summary>Scrolls to the end the first time the viewer has content laid out.</summary>
    private static void ScrollToEndOnce(ScrollViewer scroll)
    {
        scroll.LayoutUpdated += Once;
        void Once(object? sender, EventArgs e)
        {
            if (scroll.Extent.Height <= scroll.Viewport.Height || scroll.Viewport.Height <= 0) return;
            scroll.LayoutUpdated -= Once;
            scroll.ScrollToEnd();
        }
    }
    /// <summary>The most lines the Battle Log draws; earlier lines are summarised by one note.</summary>
    public const int MaxLogLines = 400;
    private StackPanel PanelContent(bool history)
    {
        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(14), Name = history ? "battle_log" : "match_status" };
        panel.Children.Add(SceneText.Name(history ? SceneText.T(_spanish, "battle-log") : SceneText.T(_spanish, "match-status"), 16 * _textScale));
        if (Presentation is not { } model) return panel;
        if (history)
        {
            // The whole match, oldest first; the log opens scrolled to the newest line. Very long matches keep their last lines.
            var lines = model.Events.History;
            if (lines.Length > MaxLogLines) panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "battle-log-earlier"), 12 * _textScale));
            foreach (var line in lines.Skip(Math.Max(0, lines.Length - MaxLogLines)))
            {
                var row = SceneText.Prose(line, 13 * _textScale); row.TextWrapping = TextWrapping.Wrap; row.Name = "battle_log_line";
                panel.Children.Add(row);
            }
            if (model.Events.History.IsEmpty) panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "prepared-position-loaded"), 14 * _textScale));
        }
        else
        {
            panel.Children.Add(SceneText.Prose(_session is { Started: true } ? _session.FeedbackIn(_spanish)
                : SceneText.T(_spanish, model.Decision == null ? "start-help" : "prepared-preview-help"), 14 * _textScale));
            // The turn number and what the table is waiting for, which the footer status line used to carry.
            panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "turn") + " " + model.Turn.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), 14 * _textScale));
            if (_session?.Busy == true) panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "status-waiting"), 14 * _textScale));
            else if (_session?.IsTargeting == true) panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "status-choose-target"), 14 * _textScale));
            foreach (var board in new[] { model.Player, model.Opponent })
            {
                panel.Children.Add(SceneText.Name(board.PlayerId, 14 * _textScale));
                panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "energy-now") + SceneText.Energy(board.EnergyZone.Next, _spanish), 14 * _textScale));
                panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "energy-next-turn") + SceneText.Energy(board.EnergyZone.Preview, _spanish), 14 * _textScale));
                if (!board.EnergyZone.Queue.IsEmpty) panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "energy-extra-this-turn") + string.Join(", ", board.EnergyZone.Queue.Select(e => SceneText.Energy(e, _spanish))), 14 * _textScale));
                foreach (string effect in board.StandingEffects) panel.Children.Add(SceneText.Prose(effect, 14 * _textScale));
            }
            // The pending choice as a text list of the same answers, for keyboards and screen readers; the table draws it on the board.
            if (PendingChoice is { } choice) panel.Children.Add(ChoiceTextList(model, choice));
            else if (!string.IsNullOrEmpty(model.Decision?.Prompt)) panel.Children.Add(SceneText.Prose(model.Decision.Prompt, 14 * _textScale));
        }
        return panel;
    }
    /// <summary>What the overlay holds: the Battle Log (left panel), match status (right panel), the menu sheet or Settings.</summary>
    private const int DrawerHistory = 1, DrawerStatus = 2, DrawerMenu = 3, DrawerSettings = 4, DrawerConcede = 5;
    private Button? _leftTab, _rightTab;
    private bool _newMatchReadyLogged;
    /// <summary>A tab at mid-height on the window's edge that opens a side panel while it is not docked.</summary>
    private Button EdgeTab(bool left)
    {
        var tab = new Button { Content = SceneText.Name(left ? "›" : "‹", 18), Width = 28, MinHeight = 56, Padding = new Thickness(0),
            Background = ClientTheme.Brush("edgeTab"), BorderBrush = ClientTheme.Brush("surfaceLine"),
            CornerRadius = left ? new CornerRadius(0, 10, 10, 0) : new CornerRadius(10, 0, 0, 10),
            HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        global::Avalonia.Automation.AutomationProperties.SetName(tab, SceneText.T(_spanish, left ? "battle-log" : "match-status"));
        tab.Click += (_, _) => OpenDrawer(left ? DrawerHistory : DrawerStatus);
        Grid.SetColumn(tab, 1);
        return tab;
    }
    /// <summary>
    /// The menu sheet (board U4): New match, Concede, Settings and the Battle Log. Concede, outlined in red, is live while a match runs (on either
    /// turn) and asks for confirmation first; without a match it is disabled and its tooltip says why.
    /// </summary>
    private StackPanel MenuContent()
    {
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(14) };
        Button Item(string key)
        {
            var button = new Button { Name = "menu_" + key, Content = SceneText.Name(SceneText.T(_spanish, key), 15 * _textScale), MinHeight = 48,
                HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(24) };
            panel.Children.Add(button); return button;
        }
        // New match opens the deck picker; it replaces a match in progress only once Start is pressed there.
        var newMatch = Item("new-match"); newMatch.IsEnabled = _session is { Busy: false };
        newMatch.Click += (_, _) => { if (_session is { Busy: false }) OpenDrawer(DrawerNewMatch); };
        var concede = ClientTheme.Danger(Item("concede")); concede.IsEnabled = _session?.CanConcede == true;
        if (!concede.IsEnabled) { ToolTip.SetTip(concede, SceneText.T(_spanish, "concede-unavailable")); ToolTip.SetShowOnDisabled(concede, true); }
        concede.Click += (_, _) => { if (_session?.CanConcede == true) OpenDrawer(DrawerConcede); };
        Item("settings").Click += (_, _) => OpenDrawer(DrawerSettings);
        Item("battle-log").Click += (_, _) => OpenDrawer(DrawerHistory);
        return panel;
    }
    /// <summary>Concede's confirmation, in the menu sheet: it ends the match for good, so it takes a second, explicit press. Cancel returns to the menu.</summary>
    private StackPanel ConcedeContent()
    {
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(14) };
        panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "concede-confirm"), 15 * _textScale));
        var confirm = ClientTheme.Danger(new Button { Name = "concede_confirm", Content = SceneText.Name(SceneText.T(_spanish, "concede-yes"), 15 * _textScale),
            MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(24), IsEnabled = _session?.CanConcede == true });
        long generation = _generation;
        confirm.Click += (_, _) =>
        {
            if (_session is not { } session || generation != _generation || !session.CanConcede) { CloseOverlay(); return; }
            CloseOverlay(); RunFlow(session.ConcedeAsync);
        };
        var cancel = new Button { Name = "concede_cancel", Content = SceneText.Prose(SceneText.T(_spanish, "cancel"), 15 * _textScale), MinHeight = 48,
            HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(24) };
        cancel.Click += (_, _) => OpenDrawer(DrawerMenu);
        panel.Children.Add(confirm); panel.Children.Add(cancel);
        return panel;
    }
    /// <summary>Settings: language and text size, then a Developer section with the ruleset for new matches and the prepared matches.</summary>
    private StackPanel SettingsContent()
    {
        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        panel.Children.Add(SceneText.Name(SceneText.T(_spanish, "settings"), 16 * _textScale));
        void Choice(string heading, (string Label, bool Selected, Action Apply)[] options)
        {
            panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, heading), 13 * _textScale));
            var row = new global::Avalonia.Controls.Primitives.UniformGrid { Rows = 1 };
            foreach (var (label, selected, apply) in options)
            {
                var button = new Button { Content = SceneText.Prose(label, 14 * _textScale), MinHeight = 48, Margin = new Thickness(2),
                    HorizontalAlignment = HorizontalAlignment.Stretch };
                if (selected) ClientTheme.Primary(button);
                button.Click += (_, _) => { if (!selected) apply(); };
                row.Children.Add(button);
            }
            panel.Children.Add(row);
        }
        // Each language names itself, so it can be found from either one.
        Choice("language", [("English", !_spanish, () => SetLanguage(false)), ("Español", _spanish, () => SetLanguage(true))]);
        Choice("text-size", [(SceneText.T(_spanish, "text-standard"), _textScale <= 1, () => SetTextScale(ClientSettings.StandardText)),
            (SceneText.T(_spanish, "text-large"), _textScale > 1, () => SetTextScale(ClientSettings.LargeText))]);
        if (_session != null)
        {
            var developer = SceneText.Name(SceneText.T(_spanish, "developer"), 14 * _textScale); developer.Margin = new Thickness(0, 8, 0, 0);
            panel.Children.Add(developer);
            AddNewMatchRulesets(panel);
            AddScenarios(panel);
        }
        return panel;
    }
    private void OpenDrawer(int mode)
    {
        if (_overlay == null) return;
        _previewLayer?.Children.Clear(); _previewCard = null;
        if (_parked != null) _parked.IsVisible = false;
        _drawerMode = mode;
        _returnFocus ??= _topLevel?.FocusManager?.GetFocusedElement() as Control;
        Inspection = null;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var close = new Button { Content = SceneText.Prose(SceneText.T(_spanish, "close"), 15), MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => CloseOverlay(); root.Children.Add(close);
        Control content = mode switch { DrawerMenu => MenuContent(), DrawerConcede => ConcedeContent(), DrawerSettings => SettingsContent(),
            DrawerNewMatch => NewMatchContent(), _ => PanelContent(mode == DrawerHistory) };
        var scroll = new ScrollViewer { Content = content, Name = "drawer_scroll" }; Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        // New match keeps Start below the list, always in reach however far the list is scrolled.
        if (mode == DrawerNewMatch && _newMatchStart is { } footer)
        {
            Grid.SetRow(footer, 2); root.Children.Add(footer);
            // The startup measurement's second step: the sheet Start opened is laid out, its Start in reach.
            if (_session?.Started == false && !_newMatchReadyLogged)
            {
                _newMatchReadyLogged = true;
                Dispatcher.UIThread.Post(() => StartupTrace.Mark("new-match-ready"), DispatcherPriority.Loaded);
            }
        }
        // The Battle Log opens at its newest line.
        if (mode == DrawerHistory) ScrollToEndOnce(scroll);
        _overlay.Children.Clear(); _overlay.Background = ClientTheme.Brush("scrim");
        // The menu is a sheet over the board's lower left, by the menu button; the other panels sit in the middle.
        // New match is a sheet from the bottom edge, as wide as the board up to 440, and only as tall as its list needs.
        bool sheet = mode is DrawerMenu or DrawerConcede, bottomSheet = mode == DrawerNewMatch;
        _overlay.Children.Add(new Border { Name = bottomSheet ? "new_match_sheet" : null, Background = ClientTheme.Brush("surface"), CornerRadius = new CornerRadius(14), Margin = new Thickness(10), Padding = new Thickness(6),
            MaxWidth = sheet ? 320 : 440, MinWidth = sheet ? 260 : 0, Child = root,
            HorizontalAlignment = sheet ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
            VerticalAlignment = sheet || bottomSheet ? VerticalAlignment.Bottom : VerticalAlignment.Stretch });
        _overlay.IsVisible = true; close.Focus();
    }
    public void Inspect(CardPresentation card)
    {
        if (_overlay == null || _scenes == null || Presentation is not { } model) return;
        var visible = model.Hand.Cards.Concat(model.Player.Discard).Concat(model.Opponent.Discard)
            .Concat(model.Player.Bench.Select(s => s.Pokemon).Prepend(model.Player.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Opponent.Bench.Select(s => s.Pokemon).Prepend(model.Opponent.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Stadium is { } stadium ? [stadium.Card] : [])
            // A malformed choice (INT-15) offers no cards of its own; the rest of the table stays inspectable.
            .Concat(model.Decision?.Choice is { } choice && ChoiceDraft.IsSupported(choice)
                ? choice.Candidates.Select(c => c.Card).Concat(choice.Options.Select(o => o.Card)).OfType<CardPresentation>() : [])
            .FirstOrDefault(c => c.InstanceId == card.InstanceId && c.DefinitionKey == card.DefinitionKey);
        if (visible == null) return;
        _previewLayer?.Children.Clear(); _previewCard = null;
        if (_parked != null) _parked.IsVisible = false;
        card = visible;
        _returnFocus = _topLevel?.FocusManager?.GetFocusedElement() as Control;
        long generation = _generation;
        _drawerMode = 0;
        // Your Active, or a Benched Pokémon with a usable ability, enlarges in place with its actions as rows (C1); any other card
        // opens read-only in the middle of the board. Either way the board is only lightly dimmed.
        var rows = ActionRowsFor(card);
        Inspection = new CardInspection(card, _spanish, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(card.ArtworkKey),
            () => _attached && _generation == generation, CloseOverlay, CardActions(card, generation), rows: rows);
        if (rows != null) BindActionRows(Inspection, generation);
        string id = card.InstanceId;
        bool inPlace = rows != null && model.Player.Active.Pokemon?.InstanceId == id;
        var anchor = new AnchorPanel(Inspection, inPlace ? () => TileCenter(id) : null) { Name = "inspection_anchor" };
        _overlay.Background = ClientTheme.Brush("scrimLight");
        _overlay.Children.Clear(); _overlay.Children.Add(anchor); _overlay.IsVisible = true;
    }
    /// <summary>The centre of the board card with this instance, in the overlay's coordinates.</summary>
    private Point? TileCenter(string id)
    {
        if (Stage == null || _overlay == null) return null;
        ClientPerf.Walk("tile-center");
        var tile = Stage.GetVisualDescendants().OfType<CardTile>().FirstOrDefault(t => t.Card.InstanceId == id);
        return tile?.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), _overlay);
    }
    public void CloseOverlay()
    {
        if (_overlay == null) return;
        _overlay.Children.Clear(); _overlay.IsVisible = false; Inspection = null;
        _choosingOffers = []; _offerStamp = null;
        _drawerMode = 0;
        if (_returnFocus is { } previous && TopLevel.GetTopLevel(previous) == _topLevel) previous.Focus();
        _returnFocus = null;
        PositionParked();
    }
}
