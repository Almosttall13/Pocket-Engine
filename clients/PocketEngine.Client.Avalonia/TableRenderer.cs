using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The stage and the hand (Milestone 4 B4, TD-02 and TD-03). <see cref="Build"/> makes them for a match (a scope change: another match, the
/// language or the text size); <see cref="Update"/> draws each publication of that match into them, keeping every card tile whose card draws
/// the same (reconciled by instance id) and drawing only what changed. Every card tile on the table is registered here as it is drawn, so cues,
/// the choice's dim and anchored inspection find tiles without walking the visual tree.
/// </summary>
internal sealed class TableRenderer(TableContext table)
{
    private HandFan? _hand;
    private Border? _handPill;
    private SceneToken _build = SceneToken.None;
    private bool _handExpanded;
    private int _handLimit;

    public BattlefieldStage? Stage { get; private set; }
    public HandFan? Hand => _hand;
    public ScrollViewer? HandScroll { get; private set; }
    /// <summary>The hand with its "Hand N" pill, along the bottom edge.</summary>
    public Control? HandArea { get; private set; }
    public bool HandExpanded => _handExpanded;

    /// <summary>Every card tile on the stage and in the hand.</summary>
    public IEnumerable<CardTile> Tiles => Stage == null ? [] : _hand == null ? Stage.Tiles : Stage.Tiles.Concat(_hand.Children.OfType<CardTile>());

    /// <summary>
    /// Makes the stage and the hand for a match. Their controls live until the next build; their buttons and artwork requests hold a token that
    /// this build owns, so they keep working across the match's publications and stop with the next build.
    /// </summary>
    /// <returns>The hand area, for the table's lower row.</returns>
    public Control Build(Grid columns)
    {
        _build.Revoke();
        table.Glides.Forget();
        var build = _build = table.Machine.SurfaceToken.Child();
        bool Authorized() => build.IsLive;
        var session = table.Session;
        var stage = Stage = new BattlefieldStage(table.Spanish, table.TextScale, table.Artwork, table.Scenes!.Artwork, Authorized,
            session == null ? null : EndTurn, session == null ? null : SelectEnergy,
            menu: () => table.Overlay.Open(DrawerKind.Menu), effects: () => table.Overlay.Open(DrawerKind.Status), discard: table.Cards.OpenPile);
        Grid.SetColumn(stage, 1); columns.Children.Add(stage);
        // The hand fans along the bottom edge under the stage. Its overlap comes from the ruleset's hand limit; the first touch hold
        // expands it and shows the "Hand N" pill. A hand larger than the limit planned for pans sideways.
        var style = PackagedLayout.Default.Hand;
        _handLimit = table.Presentation?.Table?.HandLimit ?? style.FallbackLimit;
        _hand = new HandFan(style) { Name = "hand_fan", HorizontalAlignment = HorizontalAlignment.Center };
        HandScroll = new ScrollViewer { Content = _hand, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _handPill = new Border { Name = "hand_pill", Background = ClientTheme.Brush("surface"), BorderBrush = ClientTheme.Brush("surfaceLine"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 1), HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        var handArea = new StackPanel { Name = "hand_area", Children = { _handPill, HandScroll } };
        HandArea = handArea;
        InputTargets.Set(handArea, new InputTarget(TargetKind.HandArea));
        Grid.SetRow(handArea, 1);
        return handArea;
    }

    /// <summary>
    /// Draws <paramref name="model"/> into the stage and the hand: unchanged tiles are kept, changed ones drawn again, gone ones removed. A new
    /// publication collapses the hand (the first touch hold expands it again).
    /// </summary>
    public void Update(BattlefieldPresentation model, bool newPublication)
    {
        if (Stage == null || _hand == null || _handPill == null) return;
        if (newPublication) _handExpanded = false;
        Stage.Update(model, start: table.Session is { Started: false } || model.Decision?.Opening != null, result: ResultSheet.Finished(table, model));
        var build = _build;
        bool Authorized() => build.IsLive;
        var current = _hand.Children.OfType<CardTile>().ToDictionary(t => t.Card.InstanceId, StringComparer.Ordinal);
        var wanted = new List<CardTile>(model.Hand.Cards.Length);
        foreach (var card in model.Hand.Cards)
        {
            if (current.Remove(card.InstanceId, out var kept) && CardEquality.Same(kept.Card, card)) { ClientPerf.TileReconciled(); wanted.Add(kept); continue; }
            wanted.Add(new CardTile(card, true, table.TextScale, table.Artwork, table.Art(card), Authorized, table.Spanish) { Kind = TargetKind.HandCard });
        }
        _hand.Reconcile(wanted);
        _handPill.Child = SceneText.Name(table.T("hand") + " " + model.Hand.Cards.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), 11 * table.TextScale);
        ShowHandExpansion();
        // End Turn and the Energy orb follow admission (the coordinator refreshes it on every change and layout acknowledgement).
        table.ClearAdmissions(this);
        var stage = Stage;
        table.AddAdmission(this, () => stage.EndTurnButton.IsEnabled = table.Session is { Started: false, Busy: false } || table.Model is { } shown && ResultSheet.Finished(table, shown)
            || table.Stamp is { } stamp && table.Admits(stamp) && (table.Model?.Decision is { Opening: not null } ? table.Session is { OpeningDraft: not null, CanSubmit: true }
                : table.Model?.Decision?.Actions.Any(a => a.Role == ActionRole.EndTurn) == true));
        if (stage.EnergyButton is { } energy)
            table.AddAdmission(this, () => energy.IsEnabled = table.Stamp is { } stamp && table.Admits(stamp)
                && table.Model?.Decision?.Actions.Any(a => a.Role == ActionRole.AttachEnergy) == true);
    }

    /// <summary>
    /// End Turn on the publication on screen; in the opening placement, Start sends it; before any match, Start opens New match (prepared matches are under Settings > Developer); after one, Result
    /// opens the results view again.
    /// </summary>
    private void EndTurn()
    {
        if (table.Session is not { } session) return;
        if (!session.Started) { table.Overlay.Open(DrawerKind.NewMatch); return; }
        if (table.Model is { } model && ResultSheet.Finished(table, model)) { table.Results.Open(); return; }
        if (table.Stamp is not { } stamp) return;
        if (table.Model?.Decision?.Opening != null) { table.Run(IntentKind.SubmitOpening, () => session.SubmitOpeningAsync(stamp)); return; }
        var offered = table.Model?.Decision?.Actions.Where(a => a.Role == ActionRole.EndTurn).ToArray() ?? [];
        if (offered.Length == 1) table.Run(IntentKind.EndTurn, () => session.SubmitAsync(stamp, offered[0].Id));
    }

    private void SelectEnergy()
    {
        if (table.Session is { } session && table.Stamp is { } stamp) table.Run(IntentKind.SelectEnergy, () => session.SelectEnergyAsync(stamp));
    }

    /// <summary>Shows the hand whole with its "Hand N" pill after the first touch hold, or collapsed to the top of each card.</summary>
    public void ExpandHand(bool expanded)
    {
        _handExpanded = expanded;
        ShowHandExpansion();
    }

    private void ShowHandExpansion()
    {
        if (_hand != null) _hand.Expanded = _handExpanded;
        if (_handPill != null) _handPill.IsVisible = _handExpanded;
        table.View.InvalidateMeasure(); // the hand's cards or its height changed, and with them the table's geometry
    }

    /// <summary>Where everything on the table is, as last measured; null before the first layout.</summary>
    public TableGeometry? Geometry { get; private set; }

    /// <summary>
    /// The table is being measured at <paramref name="size"/>: works out its geometry (Milestone 5 L1) and passes it to everything that draws from
    /// it. Nothing is laid out again when it is the geometry they already have.
    /// </summary>
    /// <returns>The geometry; its hand row is the height of the table's lower row.</returns>
    public TableGeometry? Measure(Size size)
    {
        if (Stage == null || _hand == null || _handPill == null || HandScroll == null || HandArea == null) return null;
        _handPill.Measure(Size.Infinity);
        var input = _input = new(double.IsFinite(size.Width) ? size.Width : 360, double.IsFinite(size.Height) ? size.Height : 640)
        {
            RenderScale = table.TopLevel?.RenderScaling ?? 1, BenchCapacity = Stage.BenchCapacity, Stage = Stage.Placed,
            Hand = [.. _hand.Children.OfType<CardTile>().Select(t => t.Card.InstanceId)], HandLimit = _handLimit, HandExpanded = _handExpanded,
            HandPillHeight = _handPill.DesiredSize.Height, OpponentHand = Stage.OpponentHand.Children.Count,
            HandCardAspect = HandFan.CardAspect, CardBackAspect = OpponentHandFan.BackAspect,
        };
        var geometry = TableGeometry.Create(PackagedLayout.Default, input);
        geometry = Geometry = Geometry?.SameAs(geometry) == true ? Geometry : geometry;
        var docks = new Thickness(geometry.Dock, 0, geometry.Dock, 0);
        HandScroll.Margin = docks; Stage.PlayerHud.Margin = docks;
        // The hand reaches up over the stage's bottom edge, so it stands higher without taking room from the board.
        HandArea.Margin = new Thickness(0, -geometry.HandLap, 0, 0);
        Stage.Follow(geometry); _hand.Follow(geometry);
        table.Glides.Follow(geometry, () => TableGeometry.Create(PackagedLayout.Default, input with { HandExpanded = false, HandPillHeight = 0 }), size, _handExpanded);
        return geometry;
    }

    private TableGeometryInput? _input;
    /// <summary>
    /// Where the cards in both hands will be once <paramref name="model"/> is drawn at the size the table has. The zones of the stage do not depend on the match, so
    /// they are as they are now.
    /// </summary>
    public TableGeometry? GeometryFor(BattlefieldPresentation model)
    {
        if (_input is not { } input) return null;
        return TableGeometry.Create(PackagedLayout.Default, input with
        {
            Hand = [.. model.Hand.Cards.Select(c => c.InstanceId)], HandExpanded = false, HandPillHeight = 0, OpponentHand = OpponentHandFan.Drawn(model.Opponent.HandCount),
        });
    }

    /// <summary>The stage's width before it is laid out: the middle column, capped at the 3:4 portrait stage.</summary>
    public double StageWidth
    {
        get
        {
            if (Stage is { Bounds.Width: > 0 } stage) return stage.Bounds.Width;
            var bounds = table.View.Bounds.Deflate(table.View.Padding);
            return Math.Max(240, Math.Min(bounds.Width - 2 * TableGeometry.DockFor(bounds.Width, bounds.Height), bounds.Height * .75));
        }
    }

    /// <summary>The card with this instance on the table: in the hand, in play, in a discard pile, the Stadium, a choice's candidates, or cards being shown.</summary>
    public CardPresentation? FindCard(string? id, string? definition = null)
    {
        if (id == null || table.Presentation is not { } model) return null;
        return model.Hand.Cards.Concat(model.Player.Discard).Concat(model.Opponent.Discard)
            .Concat(model.Player.Bench.Select(s => s.Pokemon).Prepend(model.Player.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Opponent.Bench.Select(s => s.Pokemon).Prepend(model.Opponent.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Stadium is { } stadium ? [stadium.Card] : [])
            // A malformed choice (INT-15) offers no cards of its own; the rest of the table stays inspectable.
            .Concat(model.Decision?.Choice is { } choice && ChoiceDraft.IsSupported(choice)
                ? choice.Candidates.Select(c => c.Card).Concat(choice.Options.Select(o => o.Card)).OfType<CardPresentation>() : [])
            .Concat(table.Cards.Cards)
            .FirstOrDefault(c => c.InstanceId == id && (definition == null || c.DefinitionKey == definition));
    }

    /// <summary>The centre of the board card with this instance, in <paramref name="relative"/>'s coordinates (from the stage's registered tiles).</summary>
    public Point? TileCenter(string id, Visual relative) =>
        Stage?.TileOf(id) is { } tile ? tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), relative) : null;

    /// <summary>Where a card on the table, or on the sheet of shown cards over it, is seen in a visual's coordinates; null when it is nowhere.</summary>
    public TableGlides.Pose? PlaceOf(string id, Visual relative)
    {
        bool shown = table.Cards.Visible;
        var tile = shown ? table.Cards.TileOf(id) : Hand?.Children.OfType<CardTile>().FirstOrDefault(t => t.Card.InstanceId == id) ?? Stage?.TileOf(id);
        if (tile is not { IsEffectivelyVisible: true, Bounds.Width: > 0 } || tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), relative) is not { } centre) return null;
        return new(centre, tile.Bounds.Width, tile.Parent is HandFan ? table.Glides.Place(id)?.Angle ?? 0 : 0);
    }

    /// <summary>
    /// Bakes the printed cards of every Pokémon in view while the app is idle. The simplified board card comes first, for the Pokémon in
    /// play and the ones in your hand (which may be played to the Bench), at each width a board card is shown at here
    /// (<see cref="PrintedCards.BoardWidths"/>); then the Full card of every Pokémon in view (your hand, both boards and any choice), at the
    /// width a Full card is shown at, so the hold preview and inspection open on a card that is already built. The two keep separate cache
    /// entries and share one budget. Cards already baked are skipped, so a publication that brings no new card bakes nothing.
    /// </summary>
    public void Prebake(BattlefieldPresentation model)
    {
        var inPlay = model.Player.Bench.Select(s => s.Pokemon).Prepend(model.Player.Active.Pokemon)
            .Concat(model.Opponent.Bench.Select(s => s.Pokemon).Prepend(model.Opponent.Active.Pokemon)).OfType<CardPresentation>().ToArray();
        PrintedCards.PrebakeAnew();
        Func<CardPresentation, string?> artist = card => PrintedCards.Artist(table.Art(card));
        foreach (int boardWidth in PrintedCards.BoardWidths.ToArray())
            PrintedCards.Prebake(inPlay.Concat(model.Hand.Cards), table.Spanish, boardWidth, artist, board: true);
        int width = PrintedCards.PreferredWidth;
        if (width <= 0)
        {
            double scaling = table.TopLevel?.RenderScaling ?? TopLevel.GetTopLevel(table.View)?.RenderScaling ?? 1;
            double shown = table.View.Bounds.Width > 0 ? Math.Min(OverlaySurface.FullCardMaxWidth, table.View.Bounds.Width) : 360;
            width = PrintedCards.Bucket(shown * scaling);
        }
        // The printed card holds printed values only, so a card is baked once however the match changes it.
        var cards = (model.Player.Active.Pokemon is { } own ? new[] { CardInspection.UnderPlates(own) } : []).Concat(model.Hand.Cards)
            .Concat(model.Player.Bench.Select(s => s.Pokemon).Prepend(model.Player.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Opponent.Bench.Select(s => s.Pokemon).Prepend(model.Opponent.Active.Pokemon).OfType<CardPresentation>())
            // A malformed choice (INT-15) may carry no candidate or option lists at all; it has no cards of its own to bake.
            .Concat(model.Decision?.Choice is { } choice && ChoiceDraft.IsSupported(choice) ? choice.Candidates.Select(c => c.Card).Concat(choice.Options.Select(o => o.Card)).OfType<CardPresentation>() : []);
        PrintedCards.Prebake(cards, table.Spanish, width, artist);
    }

    /// <summary>
    /// Diagnostic runs only: where the opening candidates (the visible strip of each in the hand), the opening's Start and End Turn are now, in
    /// the screen's physical pixels (<see cref="ClientPerf.ScreenOffset"/>), so the phone frame script taps the right card whatever the deal.
    /// Returns whether the opening placement was on the table, since End Turn is reported again once play starts.
    /// </summary>
    public bool ReportTargets()
    {
        if (table.TopLevel is not { } top || table.Model is not { } model) return false;
        double scale = top.RenderScaling;
        var (offsetX, offsetY) = ClientPerf.ScreenOffset;
        (int, int)? At(Visual? control, Point? local = null) => control != null && control.IsEffectivelyVisible
            && control.TranslatePoint(local ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), top) is { } p
            ? ((int)Math.Round(p.X * scale) + offsetX, (int)Math.Round(p.Y * scale) + offsetY) : null;
        var candidates = new List<(int, int)>();
        if (model.Decision?.Opening is { } opening && _hand != null)
        {
            var ids = opening.Candidates.Select(c => c.InstanceId).ToHashSet(StringComparer.Ordinal);
            foreach (var tile in _hand.Children.OfType<CardTile>().Where(t => ids.Contains(t.Card.InstanceId)))
                if (At(tile, _hand.VisiblePoint(tile)) is { } point) candidates.Add(point);
        }
        var end = At(Stage?.EndTurnButton); // Start while the opening is placed
        ClientPerf.Targets(candidates, model.Decision?.Opening != null ? end : null, end);
        return model.Decision?.Opening != null;
    }
}
