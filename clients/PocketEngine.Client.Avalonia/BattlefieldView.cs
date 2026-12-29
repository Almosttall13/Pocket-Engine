using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The table (Milestone 4 B4: a thin shell). It wires the components and passes the coordinator's calls on: <see cref="TableRenderer"/> draws the
/// stage and the hand, <see cref="ChoicePresenter"/> the pending choice and the opening placement, <see cref="FeedbackPresenter"/> moments,
/// banners, waiting and the error notice, <see cref="ResultSheet"/> the finished match, <see cref="OverlayHost"/> drawers, inspection and the offer chooser,
/// <see cref="CardSheet"/> revealed cards and discard piles, <see cref="SidePanels"/> the Battle Log and match status, and <see cref="TableInteraction"/> input and the carry. Lifecycle is the
/// <see cref="SceneCoordinator"/>'s. A render rebuilds the table only for a change of scope; a publication in the same match updates it.
/// </summary>
public sealed class BattlefieldView : UserControl
{
    private readonly TableContext _table;
    private readonly SceneCoordinator _scene;
    private readonly bool _ownsArtwork;
    private Grid? _root;
    /// <summary>The table with its choice, and that with everything else under the overlay: what lies over either moves over one picture of it (<see cref="SheetLayer"/>).</summary>
    private Grid? _board, _under;
    /// <summary>The table on screen is not the one last drawn (never drawn, or replaced by a placeholder, or the settings changed).</summary>
    private bool _replaced = true;
    private bool _targetsReportedInOpening;

    /// <param name="host">What the process owns (surface activity, the feedback clock and timings); the process's host by default.</param>
    public BattlefieldView(PreparedScenes? scenes = null, bool spanish = false, double textScale = 1, ArtworkCache? artwork = null,
        Func<PreparedScenes, ClientSession>? liveFactory = null, ClientHost? host = null, string? motion = null, double animationPace = 1)
    {
        host ??= ClientHost.Process;
        var diagnostics = new SceneDiagnostics(() => _table?.Model != null, () => _table?.Started == true);
        diagnostics.Constructing();
        Artwork = artwork ?? new(ledger: ResourceManager.Ledger); _ownsArtwork = artwork == null; // B5: art a view decodes is in the process ledger
        _scene = new SceneCoordinator(this, host, liveFactory, diagnostics);
        _table = new TableContext(this, _scene, Artwork) { Scenes = scenes, Spanish = spanish, TextScale = textScale, MotionChoice = motion, AnimationPace = animationPace };
        _table.Overlay = new OverlayHost(_table);
        _table.Cards = new CardSheet(_table);
        _table.Results = new ResultSheet(_table);
        _table.Panels = new SidePanels(_table);
        _table.Choice = new ChoicePresenter(_table);
        _table.Feedback = new FeedbackPresenter(_table, host.Feedback);
        _table.Table = new TableRenderer(_table);
        _table.Interaction = new TableInteraction(_table);
        _table.Motion = new CardMotion(_table, host);
        _table.Glides = new TableGlides(_table, host);
        Background = ClientTheme.Brush("table");
        Content = new TextBlock { Text = "Pocket Engine", Foreground = ClientTheme.Brush("ink"), FontFamily = ClientFonts.Names, FontWeight = ClientFonts.NamesWeight, FontSize = 24,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        LayoutUpdated += (_, _) => _scene.LayoutUpdated();
        diagnostics.Constructed();
    }

    // ----- What checks and hosts read -----

    public ArtworkCache Artwork { get; }
    public BattlefieldStage? Stage => _root == null ? null : _table.Table.Stage;
    public ScrollViewer? HandScroll => _table.Table.HandScroll;
    /// <summary>The player's hand.</summary>
    public HandFan? Hand => _table.Table.Hand;
    /// <summary>Where everything on the table is, as last laid out: the snapshot the stage, the hand and the panels draw from.</summary>
    public TableGeometry? Geometry => _root == null ? null : _table.Table.Geometry;
    public CardInspection? Inspection => _table.Overlay.Inspection;
    internal CardBrowser? CardBrowser => _table.Overlay.Library;
    internal DeckScreen? Decks => _table.Overlay.Decks;
    public BattlefieldPresentation? Presentation => _table.Presentation;
    public ClientSession? Session => _table.Session;
    /// <summary>The scene's lifecycle: surface, match phase and admission (Milestone 4 B2).</summary>
    public SceneStateMachine Scene => _scene.Machine;
    public bool HandExpanded => _table.Table.HandExpanded;
    public bool Dragging => _table.Interaction.Carrying;
    /// <summary>The play zone while it is shown, for checks and captures.</summary>
    public Control? PlayZone => _table.Interaction.PlayZone;
    public Control? PassivePreview => _table.Interaction.PassivePreview;
    /// <summary>The intents the table's input carried out, newest last (at most 64), for checks and diagnostics.</summary>
    public IReadOnlyList<Intent> RecentIntents => _table.Interaction.RecentIntents;
    /// <summary>True while the pending choice is one the table cannot answer (INT-15, OFR-14): it is stated, never edited or submitted.</summary>
    public bool ChoiceUnsupported => _table.Choice.Unsupported;
    /// <summary>The treatment the pending choice is drawn with, or null when there is none.</summary>
    public ChoiceLayout? ChoiceShown => _table.Choice.Shown;
    /// <summary>True while the opening placement is drawn.</summary>
    public bool OpeningShown => _table.Choice.OpeningShown;
    /// <summary>True while the "Waiting for opponent…" pill shows (board R).</summary>
    public bool WaitingShown => _table.Feedback.WaitingShown;
    /// <summary>The revealed cards on screen until the player closes them, or null.</summary>
    public RevealPresentation? RevealShown => _table.Cards.Reveal;
    /// <summary>The cards on the sheet of revealed cards or a discard pile, as drawn; empty while it is closed.</summary>
    public ImmutableArray<CardPresentation> SheetCards => _table.Cards.Cards;
    /// <summary>Whether that sheet is open.</summary>
    public bool CardSheetShown => _table.Cards.Visible;
    /// <summary>Whether the results view is open; false while the player looks at the final board.</summary>
    public bool ResultShown => _table.Results.Visible;
    /// <summary>Whether the New match sheet is open.</summary>
    public bool NewMatchShown => _table.Overlay.NewMatchShown;
    public bool CoinBannerShown => CoinBannerText != null;
    public string? CoinBannerText => _table.Feedback.BannerText(FeedbackBanner.Coin);
    public bool RevealBannerShown => RevealBannerText != null;
    public string? RevealBannerText => _table.Feedback.BannerText(FeedbackBanner.Reveal);
    public bool FirstTurnBannerShown => FirstTurnBannerText != null;
    /// <summary>The first-turn banner's lines while it is on screen: the title, then the limits.</summary>
    public string? FirstTurnBannerText => _table.Feedback.BannerText(FeedbackBanner.FirstTurn);
    /// <summary>The moments on screen now, each with the slot it is drawn on ("p1:active", "p2:bench:0").</summary>
    public IReadOnlyList<(CardMomentPresentation Moment, string Slot)> MomentsShown => _table.Feedback.MomentsShown;
    /// <summary>The error notice's text while it is on screen.</summary>
    public string? ErrorNoticeText => _table.Feedback.NoticeText;
    /// <summary>The language and text size on screen, and how cards move.</summary>
    public ClientSettings Settings => _table.Settings;
    /// <summary>Raised after Settings changes one of them; the app keeps them in <see cref="SettingsStore"/>.</summary>
    public event Action<ClientSettings>? SettingsChanged;

    internal void CoverNearby(Rect covered) => _table.Overlay.Nearby.Cover(covered);
    /// <summary>Whether the sheet for playing with someone nearby is open.</summary>
    internal bool NearbyShown => _table.Overlay is { Drawer: DrawerKind.Nearby, Visible: true };
    public void OpenNewMatch() => _table.Overlay.Open(DrawerKind.NewMatch);
    public void Inspect(CardPresentation card) => _table.Overlay.Inspect(card);
    /// <summary>Checks only: expands or collapses the hand, as a touch hold and a press elsewhere do.</summary>
    internal void ExpandHand(bool expanded) => _table.Table.ExpandHand(expanded);
    public void CloseOverlay() => _table.Overlay.Close();
    internal void ShowOfferChooser(ImmutableArray<ActionPresentation> actions, DisplayStamp stamp) => _table.Overlay.ShowOffers(actions, stamp);
    /// <summary>Draws the table again in English or Spanish, as Settings does.</summary>
    public void SetLanguage(bool spanish) { _table.Spanish = spanish; Redraw(); }
    internal void SetTextScale(double scale) { _table.TextScale = scale; Redraw(); }
    /// <summary>How cards move from now on: nothing on the table changes, only the sheet that offers it.</summary>
    internal void SetMotion(string motion) { _table.MotionChoice = motion; MotionSet(); }
    internal void SetAnimationPace(double pace) { _table.AnimationPace = pace; MotionSet(); }
    private void MotionSet() { SettingsChanged?.Invoke(Settings); _table.Overlay.SettingsChanged(); }
    private void Redraw() { _replaced = true; Render(); SettingsChanged?.Invoke(Settings); }

    // ----- Attach and detach -----

    // Avalonia keeps the system bars' room as the root view's padding; the table is laid out again when that changes.
    static BattlefieldView() => AffectsMeasure<BattlefieldView>(PaddingProperty);
    protected override Size MeasureOverride(Size availableSize)
    {
        availableSize = OnScreen(availableSize, ref _measured);
        return _scene.Diagnostics.Measure(() => { Follow(availableSize.Deflate(Padding)); return base.MeasureOverride(availableSize); });
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        finalSize = OnScreen(finalSize, ref _arranged);
        return _scene.Diagnostics.Arrange(() => base.ArrangeOverride(finalSize));
    }
    private Size _measured, _arranged;
    /// <summary>
    /// The size to lay out for. Android's Avalonia host says one pixel while the app has no surface, and the surface can come back after the app does (a quarter of a second
    /// late in some returns from the camera on the Moto G Power): laid out for that, texts stayed broken into a narrow column. No screen is that small, so the last size holds.
    /// </summary>
    private static Size OnScreen(Size size, ref Size last) => size.Width < 8 || size.Height < 8 ? last == default ? size : last : last = size;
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

    internal PreparedScenes? Scenes { get => _table.Scenes; set => _table.Scenes = value; }
    internal bool Spanish => _table.Spanish;
    internal BattlefieldPresentation? ShownModel => _table.Model;
    /// <summary>Cards are on their way to the published board, which the table does not show yet.</summary>
    public bool Moving => _table.Motion.Playing;
    /// <summary>What moves the cards, for checks.</summary>
    internal CardMotion Motion => _table.Motion;
    internal TableGeometry? GeometryFor(BattlefieldPresentation model) => _table.Table.GeometryFor(model);
    /// <summary>The table is drawn, laid out and on screen, so cards can move on it.</summary>
    internal bool CanMove => _root != null && ReferenceEquals(Content, _root) && IsArranged && _scene.Machine.Surface == SurfaceState.Ready && (_preview != null || _table.Started);
    internal void StopMotion() { _table.Motion.Stop(); _table.Glides.Stop(); _table.Results.Settle(); _table.Cards.Layer.Settle(); _table.Overlay.Settle(); }
    /// <summary>What shows sheets, screens and cards over the table, from the bottom; for checks.</summary>
    internal SheetLayer[] Sheets => [_table.Results.Layer, _table.Cards.Layer, _table.Overlay.Layer, .. _table.Overlay.Reader is { } reader ? new[] { reader } : []];
    /// <summary>Where a card on the table grows from when it is read, for checks.</summary>
    internal TableGlides.Pose? PlaceOf(string id) => _table.Table.PlaceOf(id, _table.Overlay.Layer);
    /// <summary>The result still counts its numbers up, for checks.</summary>
    internal bool ResultCounting => _table.Results.Counting;
    /// <summary>Checks only: opens the result, as if it had not been seen yet or as End Turn does on the final board.</summary>
    internal void ShowResult(bool asNew) { _table.Results.LookAtBoard(); _table.Results.Settle(); _table.Results.Open(asNew); }
    /// <summary>What glides on the board on screen, for checks.</summary>
    internal TableGlides Glides => _table.Glides;
    internal bool IsArranged => Stage?.IsArrangeValid == true;
    /// <summary>The surface left Ready or another match came: a carry is cancelled and presses and hovers end (invariant 2).</summary>
    internal void CancelGestures() { _table.Interaction.Input.Interrupt(); _table.Interaction.CancelDrag(); }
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
    private void BackRequested(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e) { if (_table.Interaction.BackRequested()) e.Handled = true; }
    private void HostKeyDown(object? sender, KeyEventArgs e) { if (e.Key is Key.Escape or Key.Enter or Key.Space && _table.Interaction.EndMotion() || _table.Interaction.Input.KeyDown(e)) e.Handled = true; }

    internal void ShowLoadFailed(Exception error) => Replace(new ScrollViewer { Content = SceneText.Prose("Prepared match could not be loaded.\n" + error.Message, 16), Margin = new Thickness(20) });
    /// <summary>The controller is closing: the table shows that the match ended and nothing else.</summary>
    internal void ShowClosed() { _table.Model = null; _table.Overlay.Forget(); Replace(SceneText.Prose(_table.T("match-ended"), 20)); }
    /// <summary>Another match replaced the one on screen: a placeholder until it is drawn.</summary>
    internal void ShowScopeLoading()
    {
        _table.Model = null; _table.Overlay.Forget();
        Replace(SceneText.Prose(_table.T("loading-match"), 18));
        SceneTextBlock.ClearCache();
    }
    /// <summary>The surface is suspended: nothing is drawn and the caches let go of what they can.</summary>
    internal void ShowPaused()
    {
        // The card browser and the decks show no match, so there is nothing to hide, and they stay: drawing them again after every use of the camera stopped the
        // Moto G Power for half a second.
        if (_table.Overlay.PauseScreen()) { StopMotion(); Artwork.CancelSpeculative(); return; }
        Replace(SceneText.Prose(_table.T("paused"), 20), keepStage: true);
        SceneTextBlock.ClearCache();
        Artwork.CancelSpeculative();
    }
    /// <summary>Puts a placeholder where the table was; the next render draws the table from scratch. A pause keeps the stage it will replace.</summary>
    private void Replace(Control content, bool keepStage = false) { StopMotion(); if (!keepStage) _root = null; _replaced = true; Content = content; }
    /// <summary>The view left its window: what lives longer than it must not call it any more.</summary>
    internal void Leave() => _table.Overlay.Nearby.Leave();
    internal void ShowOperationFailure() => _table.Overlay.Open(DrawerKind.Status);
    internal void ShowErrorNotice(string reference) => _table.Feedback.ShowNotice(reference);
    internal void CheckWaiting() => _table.Feedback.CheckWaiting();
    internal void PreviewAway((string Other, bool MayEnd)? away) { _table.Feedback.PreviewAway = away; CheckWaiting(); }
    internal void LaidOutWithoutSession() { _table.Choice.Admitted(false); _table.Feedback.Position(); }
    internal void LaidOut() => _table.Interaction.LaidOut();
    internal void ApplyAdmission(bool admitted)
    {
        if (_table.Session is not { } session || _table.Model is not { } model || Stage is not { } stage) return;
        stage.UpdateTargetCues((card, empty) => admitted && (session.IsTargeting ? !session.Targets(card, empty).IsEmpty : card == null && _table.Choice.OpeningSpot(empty)));
        _table.Choice.Admitted(admitted);
        _table.Feedback.Position();
        // The phone frame script's End Turn tap: report the targets again once the opening placement is gone and play is laid out.
        if (_targetsReportedInOpening && admitted && model.Decision?.Opening == null && ClientPerf.FramesEnabled) ReportTargets();
    }
    /// <summary>Diagnostic runs only: where the opening candidates, Start and End Turn are on the screen (see <see cref="TableRenderer.ReportTargets"/>).</summary>
    internal void ReportTargets() => _targetsReportedInOpening = _table.Table.ReportTargets();

    // ----- Rendering -----

    /// <summary>Draws the publication on screen: from scratch for a change of scope, in place otherwise (<see cref="SceneChanges"/>).</summary>
    internal void Render()
    {
        if (_table.Scenes == null) return;
        var perf = ClientPerf.Begin();
        bool rebuilt = false;
        try { rebuilt = Draw(); }
        finally { if (rebuilt) ClientPerf.EndBuild(perf); else ClientPerf.EndUpdate(perf); }
    }

    /// <summary>A same-publication render after a local change (a carry parked its card): cues, choice and parked card follow.</summary>
    internal void RenderInteraction() => Render();

    /// <summary>
    /// Smoke checks only: draws <paramref name="model"/> in place of the prepared preview or the session's match, through the same render path a
    /// publication takes, so a check can change the presentation and see how it is reconciled. Null draws the session's match again.
    /// </summary>
    internal void ShowPreview(BattlefieldPresentation? model) { _preview = model; Render(); }
    private BattlefieldPresentation? _preview;

    private bool Draw()
    {
        var scenes = _table.Scenes!;
        long buildStart = _scene.Diagnostics.BuildStarted();
        var session = _table.Session;
        var model = _preview ?? (session?.Started == true ? session.Project(_table.Spanish) : _table.Spanish ? scenes.Spanish : scenes.English);
        if (model == null) return false;
        // Cards placed for the opening are on the board as soon as they are placed, and the engine hears of them with Start.
        if (_preview == null && session?.Started == true) model = OpeningDraft.Placed(model, session.OpeningPlacement);
        // The table shows the board before until the cards have moved to this one; then it is drawn.
        bool fresh = _replaced || _root == null;
        if (_table.Motion.Takes(model, fresh)) return false;
        // A match that has just been dealt has no board before: the table is drawn with every card in its deck, and the deal starts from there.
        if (fresh && _table.Motion.Opens(model) is { } undealt)
        {
            Draw(undealt, buildStart); UpdateLayout();
            if (_table.Motion.Takes(model, fresh: false)) return true;
            Draw(model, buildStart);
            return true;
        }
        return Draw(model, buildStart);
    }

    /// <returns>Whether the table was drawn from scratch.</returns>
    private bool Draw(BattlefieldPresentation model, long buildStart)
    {
        var stamp = DisplayStamp.Of(model);
        // Invariant 4: the same publication drawn again keeps inspection, the open drawer and the offer chooser; a new one closes them.
        var publication = _scene.BeginRender(stamp);
        if (publication != PublicationChange.Same || _table.Model == null) ClientPerf.Publication();
        if (_table.Model == null && publication == PublicationChange.Same) publication = PublicationChange.NewStamp;
        var change = SceneChanges.Of(publication, _replaced || _root == null);
        _table.Model = model;
        if (change != SceneChange.Interaction) _table.Interaction.PublicationShown(stamp);
        if (change == SceneChange.Rebuild) BuildTable();
        _table.Table.Update(model, newPublication: publication != PublicationChange.Same);
        _table.Panels.Refresh();
        _table.Interaction.Rendered(change == SceneChange.Rebuild);
        _table.Cards.Rendered(newPublication: publication != PublicationChange.Same, rebuilt: change == SceneChange.Rebuild);
        _table.Feedback.Show(model);
        _table.Results.Rendered(model, rebuilt: change == SceneChange.Rebuild);
        _table.Choice.Show();
        _table.Table.Prebake(model);
        _table.Overlay.Rendered(publication);
        _scene.Diagnostics.Built(buildStart, model, _table.Scenes!.ResourceAndProjectionMilliseconds);
        return change == SceneChange.Rebuild;
    }

    /// <summary>A full build: the table's grid, the docks, the stage and hand, and every component's layer in stacking order.</summary>
    private void BuildTable()
    {
        _scene.ClearAdmissions();
        // No app bar and no footer: the board runs from the top edge to the hand. The menu button on the board opens Settings and
        // the Battle Log, and the side panels dock on wide windows or open from edge tabs.
        var root = _root = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        SceneTextBlock.SetLocale(root, _table.Spanish ? "es" : "en");
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("0,*,0") };
        _table.Panels.BuildDocks(columns);
        _board = new Grid { RowDefinitions = new RowDefinitions("*,Auto") }; _under = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        foreach (var part in new[] { _under, _board }) Grid.SetRowSpan(part, 2);
        _under.Children.Add(_board); root.Children.Add(_under);
        _board.Children.Add(columns);
        var hand = _table.Table.Build(columns);
        _table.Panels.BuildTabs(columns);
        _board.Children.Add(hand);
        // The player's points bar lies over the hand, at the bottom of the window.
        var hud = _table.Table.Stage!.PlayerHud;
        Grid.SetRowSpan(hud, 2); _board.Children.Add(hud);
        _table.Choice.Invalidate();
        _table.Feedback.Rebuilt();
        // From the bottom: the choice and the waiting pill, the result, then revealed cards or a discard pile, under previews, the carry and the parked card; the banners under the overlay; the notice on top.
        foreach (var layer in new Control[] { _table.Choice.Layer, _table.Feedback.StatusLayer, _table.Results.Layer, _table.Cards.Layer, _table.Interaction.PreviewLayer, _table.Interaction.DragLayer,
            _table.Interaction.ParkedLayer, _table.Motion.Layer, _table.Feedback.BannerLayer, _table.Overlay.Layer, _table.Feedback.NoticeLayer })
        {
            (layer.Parent as Panel)?.Children.Remove(layer);
            Grid.SetRowSpan(layer, 2);
            var over = ReferenceEquals(layer, _table.Choice.Layer) || ReferenceEquals(layer, _table.Feedback.StatusLayer) ? _board
                : ReferenceEquals(layer, _table.Overlay.Layer) || ReferenceEquals(layer, _table.Feedback.NoticeLayer) ? root : _under;
            over.Children.Add(layer);
        }
        _replaced = false;
        Content = root;
    }

    /// <summary>
    /// Works out the table's geometry for the usable area it is being measured at (the window without the system bars and cutouts, whose room
    /// the host gives this view as padding on Android; the table's background runs beneath them), before anything on it is measured, and gives the rows, docks and
    /// layers their room from it.
    /// </summary>
    private void Follow(Size size)
    {
        _table.Motion.Follow(size);
        if (_root == null || _table.Table.Measure(size) is not { } geometry) return;
        foreach (var part in new[] { _root, _under!, _board! }) part.RowDefinitions[1].Height = new GridLength(geometry.HandRow);
        PlateBox.SetGrowth(_root, geometry.PlateGrowth);
        _table.Panels.Follow(geometry); _table.Overlay.Follow(size); _table.Cards.Follow(size); _table.Results.Follow(size); _table.Choice.Fit.Follow(geometry.StageArea.Width);
        var margin = new Thickness(geometry.Dock, 0, geometry.Dock, 0);
        _table.Choice.Layer.Margin = margin; _table.Feedback.StatusLayer.Margin = margin;
    }
}
