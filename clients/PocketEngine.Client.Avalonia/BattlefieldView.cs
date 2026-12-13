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
    private Grid? _root, _overlay;
    private StackPanel? _leftDock, _rightDock;
    private bool _docksPopulated;
    private Grid? _columns;
    private TopLevel? _topLevel => _scene.TopLevel;
    private Control? _returnFocus;
    /// <summary>The open drawer's scroller, so a redraw of New match keeps where it was scrolled to.</summary>
    private ScrollViewer? _drawerScroll;
    private readonly bool _ownsArtwork;
    // Lifecycle (attach, load, session changes, suspension, admission) is the coordinator's and its state machine's (Milestone 4 B2).
    private readonly SceneCoordinator _scene;
    private ClientSession? _session => _scene.Session;
    private BattlefieldPresentation? _model;
    private int _drawerMode;
    private bool _targetsReportedInOpening;
    public ArtworkCache Artwork { get; }
    public BattlefieldStage? Stage { get; private set; }
    public ScrollViewer? HandScroll { get; private set; }
    public CardInspection? Inspection { get; private set; }
    public BattlefieldPresentation? Presentation => _model ?? (_scenes == null ? null : _spanish ? _scenes.Spanish : _scenes.English);
    public ClientSession? Session => _session;
    /// <summary>The scene's lifecycle: surface, match phase and admission (Milestone 4 B2).</summary>
    public SceneStateMachine Scene => _scene.Machine;
    /// <param name="host">What the process owns (surface activity, the feedback clock); the process's host by default.</param>
    public BattlefieldView(PreparedScenes? scenes = null, bool spanish = false, double textScale = 1, ArtworkCache? artwork = null,
        Func<PreparedScenes, ClientSession>? liveFactory = null, ClientHost? host = null)
    {
        var diagnostics = new SceneDiagnostics(() => _model != null, () => _session?.Started == true);
        diagnostics.Constructing();
        Artwork = artwork ?? new(); _ownsArtwork = artwork == null;
        _scene = new SceneCoordinator(this, host ?? ClientHost.Process, liveFactory, diagnostics);
        _scenes = scenes; _spanish = spanish; _textScale = textScale;
        Background = ClientTheme.Brush("table");
        Content = new TextBlock { Text = "Pocket Engine", Foreground = ClientTheme.Brush("ink"), FontFamily = ClientFonts.Names, FontWeight = ClientFonts.NamesWeight, FontSize = 24,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        SizeChanged += (_, _) => UpdateDocking();
        LayoutUpdated += (_, _) => _scene.LayoutUpdated();
        InitializeGestures();
        diagnostics.Constructed();
    }
    protected override Size MeasureOverride(Size availableSize) => _scene.Diagnostics.Measure(() => base.MeasureOverride(availableSize));
    protected override Size ArrangeOverride(Size finalSize) => _scene.Diagnostics.Arrange(() => base.ArrangeOverride(finalSize));
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _ = _scene.Attached(TopLevel.GetTopLevel(this));
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _scene.Detached();
        if (_ownsArtwork) Artwork.Dispose();
        base.OnDetachedFromVisualTree(e);
    }
    // ----- What the coordinator asks of the view -----
    internal PreparedScenes? Scenes { get => _scenes; set => _scenes = value; }
    internal bool Spanish => _spanish;
    internal BattlefieldPresentation? ShownModel => _model;
    internal bool IsArranged => Stage?.IsArrangeValid == true;
    internal void Render() => Build();
    /// <summary>The surface left Ready or another match came: a carry is cancelled and presses and hovers end (invariant 2).</summary>
    internal void CancelGestures() { _input.Interrupt(); CancelDrag(); }
    internal void AttachInput(TopLevel? top)
    {
        if (top == null) return;
        top.BackRequested += BackRequested;
        top.AddHandler(KeyDownEvent, HostKeyDown, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }
    internal void DetachInput(TopLevel? top)
    {
        if (top == null) return;
        top.BackRequested -= BackRequested;
        top.RemoveHandler(KeyDownEvent, HostKeyDown);
    }
    internal void ShowLoadFailed(Exception error) =>
        Content = new ScrollViewer { Content = SceneText.Prose("Prepared match could not be loaded.\n" + error.Message, 16), Margin = new Thickness(20) };
    /// <summary>The controller is closing: the table shows that the match ended and nothing else.</summary>
    internal void ShowClosed()
    {
        _model = null; Stage = null; Inspection = null;
        Content = SceneText.Prose(SceneText.T(_spanish, "match-ended"), 20);
    }
    /// <summary>Another match replaced the one on screen: a placeholder until it is drawn.</summary>
    internal void ShowScopeLoading()
    {
        _model = null; Inspection = null; Stage = null; _drawerMode = 0;
        Content = SceneText.Prose(SceneText.T(_spanish, "loading-match"), 18);
        SceneTextBlock.ClearCache();
    }
    /// <summary>The surface is suspended: nothing is drawn and the caches let go of what they can.</summary>
    internal void ShowPaused()
    {
        Content = SceneText.Prose(SceneText.T(_spanish, "paused"), 20);
        SceneTextBlock.ClearCache();
        Artwork.CancelSpeculative();
    }
    internal void ShowOperationFailure() => OpenDrawer(DrawerStatus);
    internal void CountControlsOnce()
    {
        if (_countControls && _root != null && ClientPerf.CountControls) { _countControls = false; ClientPerf.ControlsCounted(_root.GetVisualDescendants().Count()); }
    }
    internal void LaidOutWithoutSession() { ApplyTileCues(false); PositionChoice(); }
    internal void LaidOut()
    {
        PositionParked();
        if (_carry != CarryKind.None) MoveGhost(); // The play zone follows the table as it is laid out now.
    }
    internal void ApplyAdmission(bool admitted)
    {
        if (_session is not { } session || _model == null || Stage == null) return;
        Stage.UpdateTargetCues((card, empty) => admitted && session.IsTargeting && !session.Targets(card, empty).IsEmpty);
        ApplyTileCues(admitted);
        PositionChoice();
        ResolvePendingPick(admitted);
        // The phone frame script's End Turn tap: report the targets again once the opening placement is gone and play is laid out.
        if (_targetsReportedInOpening && admitted && _model.Decision?.Opening == null && ClientPerf.FramesEnabled) ReportTargets();
    }
    // Android Back and the window's keys reach the table's input as gestures, like the pointer (Milestone 4 B3).
    private void BackRequested(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (SceneBack.Handles(_overlay?.IsVisible == true, _session?.IsTargeting == true) && _input.Recognizer.Back()) e.Handled = true;
    }
    private void HostKeyDown(object? sender, KeyEventArgs e)
    {
        if (_input.KeyDown(e)) e.Handled = true;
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
        long buildStart = _scene.Diagnostics.BuildStarted();
        var model = _session?.Started == true ? _session.Project(_spanish) : _spanish ? _scenes.Spanish : _scenes.English;
        if (model == null) return;
        var priorInspection = Inspection?.Card;
        // Invariant 4: the same publication drawn again keeps inspection, the open drawer and the offer chooser; a new one closes them.
        var change = _scene.BeginRender(DisplayStamp.Of(model));
        bool samePublication = change == PublicationChange.Same && _model != null;
        if (!samePublication) ClientPerf.Publication();
        _countControls = true;
        if (!samePublication) { priorInspection = null; _drawerMode = 0; _choosingOffers = []; _offerStamp = null; _handExpanded = false; }
        if (_dragStamp.HasValue && _dragStamp != DisplayStamp.Of(model)) CancelDrag();
        _model = model;
        var token = _scene.Token;
        bool Authorized() => token.IsLive;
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
        Stage = new BattlefieldStage(model, _spanish, _textScale, Artwork, _scenes.Artwork, Authorized,
            _session == null ? null : () => Run(IntentKind.EndTurn, () => EndTurnAsync(stamp)),
            _session == null ? null : () => Run(IntentKind.SelectEnergy, () => _session.SelectEnergyAsync(stamp)), start: _session is { Started: false },
            menu: () => OpenDrawer(DrawerMenu), effects: () => OpenDrawer(DrawerStatus));
        _scene.AddAdmission(() => Stage.EndTurnButton.IsEnabled = _session is { Started: false, Busy: false }
            || _scene.Admits(stamp) && model.Decision?.Actions.Any(a => a.Role == ActionRole.EndTurn) == true);
        if (Stage.EnergyButton != null) _scene.AddAdmission(() => Stage.EnergyButton.IsEnabled = _scene.Admits(stamp)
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
            hand.Add(new CardTile(card, true, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(card.ArtworkKey), Authorized, _spanish) { Kind = TargetKind.HandCard });
        HandScroll = new ScrollViewer { Content = hand, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _handPill = new Border { Name = "hand_pill", Background = ClientTheme.Brush("surface"), BorderBrush = ClientTheme.Brush("surfaceLine"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 1), HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
            Child = SceneText.Name(SceneText.T(_spanish, "hand") + " " + model.Hand.Cards.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), 11 * _textScale) };
        var handArea = _handArea = new StackPanel { Name = "hand_area", Children = { _handPill, HandScroll } };
        InputTargets.Set(handArea, new InputTarget(TargetKind.HandArea));
        ShowHandExpansion();
        Grid.SetRow(handArea, 1); root.Children.Add(handArea);
        // The choice treatments draw over the board and the hand, under previews, the drag ghost, the parked card and the overlay.
        _choiceLayer = new Grid { Name = "choice_layer" };
        Grid.SetRowSpan(_choiceLayer, 2); root.Children.Add(_choiceLayer);
        _overlay = new Grid { Background = ClientTheme.Brush("scrim"), IsVisible = false };
        // A tap on the scrim itself closes a drawer or inspection, or steps back out of targeting (the table's input and router).
        InputTargets.Set(_overlay, new InputTarget(TargetKind.Backdrop));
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
        _scene.Diagnostics.Built(buildStart, model, _scenes.ResourceAndProjectionMilliseconds);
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
            // A malformed choice (INT-15) may carry no candidate or option lists at all; it has no cards of its own to bake.
            .Concat(model.Decision?.Choice is { } choice && ChoiceDraft.IsSupported(choice) ? choice.Candidates.Select(c => c.Card).Concat(choice.Options.Select(o => o.Card)).OfType<CardPresentation>() : []);
        PrintedCards.Prebake(cards, _spanish, width, card => PrintedCards.Artist(_scenes?.Artwork.GetValueOrDefault(card.ArtworkKey)));
    }
    /// <summary>
    /// Diagnostic runs only: where the opening candidates (the visible strip of each in the hand), the opening tray's Ready and End Turn
    /// are now, in the screen's physical pixels (<see cref="ClientPerf.ScreenOffset"/>), so the phone frame script taps the right card
    /// whatever the deal. Reported when frame sampling is turned on, and once more when the opening placement has left the table, since
    /// End Turn sits lower once play starts.
    /// </summary>
    internal void ReportTargets()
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
        var ready = _opening != null && _readyButton is { IsEffectivelyVisible: true } button ? button : null;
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
        var token = _scene.Token;
        confirm.Click += (_, _) =>
        {
            if (_session is not { } session || !token.IsLive || !session.CanConcede) { CloseOverlay(); return; }
            CloseOverlay(); Run(IntentKind.Concede, session.ConcedeAsync);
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
        var scroll = _drawerScroll = new ScrollViewer { Content = content, Name = "drawer_scroll" }; Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        // New match keeps Start below the list, always in reach however far the list is scrolled.
        if (mode == DrawerNewMatch && _newMatchStart is { } footer)
        {
            Grid.SetRow(footer, 2); root.Children.Add(footer);
            // The startup measurement's second step: the sheet Start opened is laid out, its Start in reach.
            if (_session?.Started == false) _scene.Diagnostics.NewMatchSheetShown(started: false);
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
        var token = _scene.Token;
        _drawerMode = 0;
        // Your Active, or a Benched Pokémon with a usable ability, enlarges in place with its actions as rows (C1); any other card
        // opens read-only in the middle of the board. Either way the board is only lightly dimmed.
        var rows = ActionRowsFor(card);
        Inspection = new CardInspection(card, _spanish, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(card.ArtworkKey),
            () => token.IsLive, CloseOverlay, CardActions(card, token), rows: rows);
        if (rows != null) BindActionRows(Inspection, token);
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
