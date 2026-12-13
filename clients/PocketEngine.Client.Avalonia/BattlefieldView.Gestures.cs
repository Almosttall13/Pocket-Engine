using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The table's input (Milestone 4 B3): the input adapter turns pointer, key and Back input into gestures; here each gesture gets its drop hit
/// test, the <see cref="IntentRouter"/> says what it means, and the intent is carried out. Below that, what a carry draws: the ghost under the
/// pointer, the play zone, the parked card and the read-only preview. Nothing in this file reads a pointer.
/// </summary>
public sealed partial class BattlefieldView : IIntentFacts
{
    private TableInput _input = null!;
    /// <summary>What is being carried, or <see cref="CarryKind.None"/>.</summary>
    private CarryKind _carry;
    private CardPresentation? _dragCard;
    private DisplayStamp? _dragStamp;
    private Point _dragPoint;
    private Canvas? _dragLayer;
    private Control? _ghost;
    /// <summary>The translucent play zone shown while a card that plays without a board target is held; null for any other drag.</summary>
    private Border? _playZone;
    private System.Collections.Immutable.ImmutableArray<ActionPresentation> _playOffers = [];
    private Grid? _previewLayer;
    private string? _previewCard;
    private bool _handExpanded;
    private Control? _parked;
    /// <summary>The pick slots the choice or opening tray drew, typed (the hit tester's slot registry).</summary>
    private readonly List<(Control Control, PickSlotKind Kind, int Number)> _pickSlots = [];
    /// <summary>What the last drop found, for the intent that carries it out.</summary>
    private (System.Collections.Immutable.ImmutableArray<ActionPresentation> Targets, System.Collections.Immutable.ImmutableArray<ActionPresentation> Plays,
        CardPresentation? Card, PickSlot? Slot, DisplayStamp? Stamp) _drop;
    public bool HandExpanded => _handExpanded;
    public bool Dragging => _carry != CarryKind.None;
    /// <summary>The play zone while it is shown, for checks and captures.</summary>
    public Control? PlayZone => _playZone;
    public Control? PassivePreview => _previewLayer?.Children.FirstOrDefault();
    /// <summary>The intents the table's input carried out, newest last (at most 64), for checks and diagnostics.</summary>
    public IReadOnlyList<Intent> RecentIntents => _recentIntents;
    private readonly List<Intent> _recentIntents = [];

    private void InitializeGestures() => _input = new TableInput(this, OnGesture);

    // ----- Gestures to intents -----

    private bool OnGesture(Gesture gesture)
    {
        if (gesture.Kind == GestureKind.DragMove)
        {
            _dragPoint = new Point(gesture.Point.X, gesture.Point.Y); MoveGhost();
            return true;
        }
        if (gesture.Kind == GestureKind.Drop) gesture = gesture with { Drop = HitDrop(gesture) };
        var intent = IntentRouter.Route(gesture, this);
        if (intent.Kind != IntentKind.None)
        {
            _recentIntents.Add(intent);
            if (_recentIntents.Count > 64) _recentIntents.RemoveAt(0);
        }
        return Execute(intent, gesture);
    }

    /// <summary>
    /// The hit tester's half for drops: the eligible targets and their offers under the point (exact first, then within 24 dp), the play zone,
    /// the pick slot under it, and whether the carry's publication is still admitted. The carry ends here, before the intent is carried out.
    /// </summary>
    private DropHit HitDrop(Gesture gesture)
    {
        var carry = _carry; var stamp = _dragStamp; var plays = _playOffers; var card = _dragCard;
        var stage = Stage; var point = stage == null ? default : this.TranslatePoint(new Point(gesture.Point.X, gesture.Point.Y), stage) ?? default;
        bool admitted = stamp != null && _session?.CanAdmit(stamp.Value) == true;
        bool inside = stage != null && new Rect(stage.Bounds.Size).Contains(point);
        bool inZone = inside && InPlayZone(point);
        System.Collections.Immutable.ImmutableArray<ActionPresentation> targets = [];
        if (admitted && inside && carry != CarryKind.Pick && _session is { } session)
            targets = [.. stage!.HitTargets(point, target => !session.Targets(target.CardId, target.EmptyBenchNumber).IsEmpty)
                .SelectMany(target => session.Targets(target.CardId, target.EmptyBenchNumber)).DistinctBy(a => a.Id)];
        var slot = carry == CarryKind.Pick ? PickSlotAt(new Point(gesture.Point.X, gesture.Point.Y)) : null;
        _drop = (targets, plays, card, slot, stamp);
        EndCarry();
        return new DropHit(carry, admitted, inside, targets.Length, inZone, plays.Length, slot != null);
    }

    private bool Execute(Intent intent, Gesture gesture)
    {
        var target = gesture.Target;
        if (gesture.Kind == GestureKind.Tap && target.IsCard && intent.Kind != IntentKind.None) _input.ControlOf(target)?.Focus();
        var stamp = _model == null ? (DisplayStamp?)null : DisplayStamp.Of(_model);
        switch (intent.Kind)
        {
            case IntentKind.None:
            case IntentKind.Pan:
                return false;
            case IntentKind.Inspect:
                if (FindCard(intent.CardId) is { } inspected) Inspect(inspected);
                return true;
            case IntentKind.Preview:
                if (_input.ControlOf(target) is { } shown && FindCard(intent.CardId) is { } previewed) ShowPassivePreview(shown, previewed);
                return true;
            case IntentKind.ClosePreview:
                ClosePreview(intent.CardId);
                return true;
            case IntentKind.Highlight:
                _handFan?.Hover(_input.ControlOf(target) as CardTile);
                return true;
            case IntentKind.Unhover:
                if (_handFan?.Hovered is { } hovered && hovered.Card.InstanceId == intent.CardId) _handFan.Hover(null);
                ClosePreview(intent.CardId);
                return true;
            case IntentKind.ExpandHand:
                _handExpanded = true; ShowHandExpansion();
                return true;
            case IntentKind.CollapseHand:
                _handExpanded = false; ShowHandExpansion();
                return false; // the press carries on to whatever it landed on
            case IntentKind.SelectSource:
            case IntentKind.SelectSourceAndInspect:
                if (_session is not { } source || stamp is not { } selected || intent.CardId is not { } id) return true;
                Run(intent, () => source.SelectSourceAsync(selected, id));
                if (intent.Kind == IntentKind.SelectSourceAndInspect && FindCard(id) is { } played) Inspect(played);
                return true;
            case IntentKind.Target:
                if (stamp is { } aimed) Run(intent, () => TargetAsync(aimed, intent.CardId, intent.Bench));
                return true;
            case IntentKind.CancelTargeting:
                if (_session is { } cancelled) Run(intent, cancelled.CancelTargetAsync);
                return true;
            case IntentKind.PlaceOpening:
                if (intent.CardId is { } opening) TapOpening(opening);
                return true;
            case IntentKind.ReturnOpening:
                if (intent.CardId is { } placed) MoveOpening(placed, OpeningPlace.Hand);
                return true;
            case IntentKind.PickEntry:
                PickCard(intent.CardId);
                return true;
            case IntentKind.ReturnPick:
                if (intent.Entry is { } entry) EditChoice(d => d.Toggle(entry));
                return true;
            case IntentKind.CarryCard:
            case IntentKind.CarryPick:
            case IntentKind.CarryEnergy:
                return BeginCarry(intent, gesture);
            case IntentKind.Submit:
                if (_session is { } submitting && _drop.Stamp is { } dropped) Run(intent, () => submitting.SubmitAsync(dropped, _drop.Targets[0].Id));
                return true;
            case IntentKind.ChooseOffer:
                if (_drop.Stamp is { } choosing) ShowOfferChooser(_drop.Targets, choosing);
                return true;
            case IntentKind.Play:
                if (_session is { } playing && _drop.Stamp is { } play) Run(intent, () => playing.SubmitAsync(play, _drop.Plays[0].Id));
                return true;
            case IntentKind.ChoosePlay:
                if (_drop.Stamp is { } choosingPlay) ShowOfferChooser(_drop.Plays, choosingPlay);
                return true;
            case IntentKind.DropPick:
                if (_drop.Card is { } carried && _drop.Slot is { } slot) DropPick(carried, slot);
                return true;
            case IntentKind.Park:
                Build(); // the drag ghost gives way to the parked draft's visible card
                return true;
            case IntentKind.CancelGesture:
                CancelDrag();
                return true;
            case IntentKind.Back:
                CancelLocal();
                return true;
            case IntentKind.CloseOverlay:
                CloseOverlay();
                return true;
            case IntentKind.DismissNotice:
                HideErrorNotice();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Carries out a session operation for an intent through the coordinator, which gives it a correlation id (TD-17).</summary>
    private void Run(Intent intent, Func<Task> operation) => _scene.Dispatch(intent, operation);
    private void Run(IntentKind kind, Func<Task> operation) => _scene.Dispatch(new Intent(kind), operation);

    // ----- The facts the router reads -----

    bool IIntentFacts.Live => _scene.Token.IsLive;
    MatchPhase IIntentFacts.Phase => Scene.Phase;
    bool IIntentFacts.Started => _session?.Started == true;
    bool IIntentFacts.Admitted => _model != null && _session != null && _scene.Admits(DisplayStamp.Of(_model));
    bool IIntentFacts.Targeting => _session?.IsTargeting == true;
    bool IIntentFacts.OverlayVisible => _overlay?.IsVisible == true;
    bool IIntentFacts.OverlayClosable => Inspection != null || _drawerMode > 0;
    bool IIntentFacts.HandExpanded => _handExpanded;
    bool IIntentFacts.HandPick => _choiceLayout == ChoiceLayout.Hand;
    bool IIntentFacts.PicksOnTable => _choiceLayout is ChoiceLayout.Board or ChoiceLayout.Hand && _choiceDraft != null;
    bool IIntentFacts.PicksBySlot => _opening != null || _choiceDraft is { Quantity: false } && _choiceLayout is ChoiceLayout.List or ChoiceLayout.Hand;
    bool IIntentFacts.Peeking => _session?.Peeking == true;
    bool IIntentFacts.CanAttachEnergy => _model is { } model && _session?.CanAdmit(DisplayStamp.Of(model)) == true && model.Player.EnergyZone.Next != null
        && model.Decision?.Actions.Any(a => a.Role == ActionRole.AttachEnergy) == true;
    bool IIntentFacts.IsTarget(string? card, int? emptyBench) => _session?.Targets(card, emptyBench).IsEmpty == false;
    bool IIntentFacts.IsCandidate(string card) => _choiceTargets.Contains(card);
    bool IIntentFacts.IsPlayable(string card) => _model is { } model && model.Hand.Cards.Any(c => c.InstanceId == card)
        && model.Decision?.Actions.Any(a => a.HandCardId == card) == true;
    bool IIntentFacts.NeedsTarget(string card) => _model?.Decision?.Actions.Any(a => a.HandCardId == card && (a.TargetCardId != null || a.TargetsEmptyBench)) == true;

    /// <summary>The card with this instance on the table: in the hand, in play, in a discard pile, the Stadium, or a choice's candidates.</summary>
    private CardPresentation? FindCard(string? id)
    {
        if (id == null || Presentation is not { } model) return null;
        return model.Hand.Cards.Concat(model.Player.Discard).Concat(model.Opponent.Discard)
            .Concat(model.Player.Bench.Select(s => s.Pokemon).Prepend(model.Player.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Opponent.Bench.Select(s => s.Pokemon).Prepend(model.Opponent.Active.Pokemon).OfType<CardPresentation>())
            .Concat(model.Stadium is { } stadium ? [stadium.Card] : [])
            .Concat(model.Decision?.Choice is { } choice && ChoiceDraft.IsSupported(choice)
                ? choice.Candidates.Select(c => c.Card).Concat(choice.Options.Select(o => o.Card)).OfType<CardPresentation>() : [])
            .FirstOrDefault(c => c.InstanceId == id);
    }

    /// <summary>A tapped candidate: it is picked or unpicked. A single target on the board answers the choice once the engine has validated it (C2).</summary>
    private void PickCard(string? id)
    {
        if (_choiceDraft is not { } draft || draft.Entries.FirstOrDefault(e => e.CardId == id) is not { } entry) return;
        bool resolve = _choiceLayout == ChoiceLayout.Board && draft.ResolvesOnPick && !draft.IsSelected(entry.Id);
        EditChoice(d => d.Toggle(entry.Id), resolve);
    }

    private void ClosePreview(string? card)
    {
        if (card == null || _previewCard != card) return;
        _previewLayer?.Children.Clear(); _previewCard = null;
    }

    // ----- Drawing a carry -----

    private void BuildGestureLayers(Grid root)
    {
        _input.Interrupt();
        _previewLayer = new Grid { IsHitTestVisible = false };
        Grid.SetRowSpan(_previewLayer, 4); root.Children.Add(_previewLayer);
        _dragLayer = new Canvas { IsHitTestVisible = false };
        Grid.SetRowSpan(_dragLayer, 4); root.Children.Add(_dragLayer);
        if (_carry != CarryKind.None) DrawGhost();
        else if (_session?.IsTargeting == true && _session.TargetingCard is { } id && _model?.Hand.Cards.FirstOrDefault(c => c.InstanceId == id) is { } source && _scenes != null)
        {
            var stamp = DisplayStamp.Of(_model);
            _parked = new CardTile(source, true, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(source.ArtworkKey),
                () => _model != null && DisplayStamp.Of(_model) == stamp && _session.IsTargeting, _spanish)
            { Kind = TargetKind.ParkedCard, Name = "parked_card", Width = 48, Height = 68, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsVisible = false,
                BoxShadow = new BoxShadows(new BoxShadow { Blur = 16, Spread = 3, Color = Colors.White }) };
            Grid.SetRowSpan(_parked, 4); root.Children.Add(_parked);
        }
        else _parked = null;
    }
    private void PositionParked()
    {
        if (_parked == null || Stage == null) return;
        if (_overlay?.IsVisible == true || Scene.Surface == SurfaceState.Suspended || _session?.Peeking == true) { _parked.IsVisible = false; return; }
        // C2: the played card waits at the stage's left edge, level with your Active, in a white glow.
        var ownActive = Stage.LayoutSnapshot.FirstOrDefault(p => p.Id == _model?.Player.PlayerId + ":active");
        double width = Math.Clamp(Stage.Bounds.Width * .17, 48, 110), height = width * 1.4;
        if (_parked.Width != width) { _parked.Width = width; _parked.Height = height; }
        double top = (ownActive?.Bounds.Center.Y ?? Stage.Bounds.Height * .625) - height / 2;
        var point = Stage.TranslatePoint(new Point(0, top), this);
        if (point == null) return;
        _parked.Margin = new Thickness(Math.Max(0, point.Value.X), Math.Max(0, point.Value.Y), 0, 0); _parked.IsVisible = true;
    }
    /// <summary>
    /// The read-only Full card for a hover or hold (board B): over the half of the board that does not hold the card, with no dim,
    /// never focused and never hit-testable. During targeting it also keeps clear of every eligible target.
    /// </summary>
    private void ShowPassivePreview(Control tile, CardPresentation card)
    {
        if (_previewLayer == null || _scenes == null || Stage == null || Scene.Surface == SurfaceState.Suspended || _carry != CarryKind.None
            || _overlay?.IsVisible == true && _session?.Peeking != true) return;
        var origin = Stage.TranslatePoint(default, _previewLayer);
        var corner = tile.TranslatePoint(default, _previewLayer);
        if (origin == null || corner == null) return;
        var held = new Rect(corner.Value, tile.Bounds.Size);
        var stage = new Rect(origin.Value, Stage.Bounds.Size);
        double bottom = _previewLayer.Bounds.Height;
        // The card goes over the other side of the table from the hovered card, up to its edge: a card in the lower half (or in the
        // hand, below the stage) previews above it, a card in the upper half below it.
        var area = held.Center.Y >= stage.Center.Y ? new Rect(stage.X, 0, stage.Width, Math.Max(0, held.Top))
            : new Rect(stage.X, held.Bottom, stage.Width, Math.Max(0, bottom - held.Bottom));
        var occupied = Stage.TargetSnapshot.Where(t => _session?.IsTargeting == true && !_session.Targets(t.CardId, t.EmptyBenchNumber).IsEmpty)
            .Select(t => t.Bounds.Translate(origin.Value).Inflate(8).Intersect(stage)).Where(r => r.Width > 0 && r.Height > 0).OrderBy(r => r.Top).ToArray();
        if (occupied.Any(r => r.Intersects(area)))
        {
            // That side holds candidates too: use the tallest band of the stage that holds neither a candidate nor the hovered card.
            double cursor = stage.Top, bestTop = stage.Top, bestHeight = 0;
            foreach (var rect in occupied.Append(held).OrderBy(r => r.Top).Append(new Rect(0, stage.Bottom, 0, 0)))
            {
                double gap = rect.Top - cursor;
                if (gap > bestHeight) { bestTop = cursor; bestHeight = gap; }
                cursor = Math.Max(cursor, rect.Bottom);
            }
            area = new Rect(stage.X, bestTop, stage.Width, bestHeight);
        }
        area = area.Deflate(6);
        if (area.Height < 96 || area.Width < 64) return;
        var token = _scene.Token; _previewCard = card.InstanceId;
        var preview = new CardInspection(card, _spanish, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(card.ArtworkKey),
            () => token.IsLive, () => { }, passive: true)
        { IsHitTestVisible = false, Width = area.Width, Height = area.Height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(area.X, area.Y, 0, 0) };
        _previewLayer.Children.Clear(); _previewLayer.Children.Add(preview);
    }
    /// <summary>
    /// A drag the router accepted begins: a hand card is selected as the source and carried to a target, a candidate is carried to the pick
    /// slots (tapping it still picks it), or this turn's Energy is carried from the orb. The pointer is captured to the table.
    /// </summary>
    private bool BeginCarry(Intent intent, Gesture gesture)
    {
        if (_session is not { } session || _model == null || !session.CanAdmit(DisplayStamp.Of(_model))) return false;
        var stamp = DisplayStamp.Of(_model);
        CardPresentation? card = null;
        if (intent.Kind != IntentKind.CarryEnergy && (card = FindCard(intent.CardId)) == null) return false;
        _carry = intent.Kind switch { IntentKind.CarryCard => CarryKind.Card, IntentKind.CarryPick => CarryKind.Pick, _ => CarryKind.Energy };
        _dragCard = card; _dragStamp = stamp; _dragPoint = new Point(gesture.Point.X, gesture.Point.Y);
        // A card the engine offers to play without naming a Pokemon or a Bench slot (Professor's Research, a Stadium) gets the play zone.
        _playOffers = _carry == CarryKind.Card ? session.PlayOffers(card!.InstanceId) : [];
        _input.CaptureCarry();
        _previewLayer?.Children.Clear(); _previewCard = null;
        if (_carry == CarryKind.Card) Run(intent, () => session.SelectSourceAsync(stamp, card!.InstanceId));
        else if (_carry == CarryKind.Energy) Run(intent, () => session.SelectEnergyAsync(stamp));
        DrawGhost();
        return true;
    }
    /// <summary>Registers a pick slot the tray drew (the hit tester's typed slot registry, cleared with the tray).</summary>
    private void RegisterPickSlot(Control control, PickSlotKind kind, int number = 0) => _pickSlots.Add((control, kind, number));
    /// <summary>
    /// The pick slot under a point in this view's coordinates: one slot when the point is on it (a little inflated), or the whole row
    /// of slots when it is near the row but between slots. Null elsewhere.
    /// </summary>
    private PickSlot? PickSlotAt(Point point) => TableHitTest.PickSlotAt(new InputPoint(point.X, point.Y), _pickSlots
        .Where(s => s.Control.IsEffectivelyVisible && s.Control.TranslatePoint(default, this) is not null)
        .Select(s => new PickSlot(s.Kind, s.Number, BattlefieldStage.ToInput(new Rect(s.Control.TranslatePoint(default, this)!.Value, s.Control.Bounds.Size)))));
    /// <summary>A candidate let go over the slots: a choice picks it (a single pick replaces the one before), the opening places it.</summary>
    private void DropPick(CardPresentation card, PickSlot slot)
    {
        if (_opening != null) { DropOpening(card.InstanceId, slot.Kind); return; }
        if (_choiceDraft?.Entries.FirstOrDefault(e => e.CardId == card.InstanceId) is not { } entry) return;
        EditChoice(d => { if (!d.IsSelected(entry.Id) && (d.Choice.MaxCount == 1 || d.Count < d.Choice.MaxCount)) d.Toggle(entry.Id); });
    }
    private void DrawGhost()
    {
        if (_dragLayer == null || _scenes == null) return;
        if (_carry == CarryKind.Energy)
        {
            // The Energy follows the pointer as a disc the size of the orb's large disc.
            if (_model?.Player.EnergyZone.Next is not { } energy) return;
            _dragLayer.Children.Clear();
            ClientPerf.Walk("energy-orb");
            double diameter = Stage?.GetVisualDescendants().OfType<BattlefieldStage.OrbPanel>().FirstOrDefault(o => o.Diameter > 0
                && Stage.EnergyButton?.IsVisualAncestorOf(o) == true)?.Diameter ?? 40;
            _ghost = new Grid { Name = "energy_ghost", Width = diameter, Height = diameter, IsHitTestVisible = false, Children = { SemanticIcons.EnergyDisc(energy) } };
            _dragLayer.Children.Add(_ghost); MoveGhost();
            return;
        }
        if (_dragCard == null) return;
        _dragLayer.Children.Clear(); _playZone = null;
        if (!_playOffers.IsEmpty)
        {
            // The play zone: a translucent green panel across the middle of the table, under the held card. Dropping the card inside it plays it.
            _playZone = new Border { Name = "play_zone", IsHitTestVisible = false, Background = ClientTheme.Brush("playZone"), BorderBrush = ClientTheme.Brush("playZoneLine"),
                BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(18) };
            _dragLayer.Children.Add(_playZone);
        }
        _ghost = new CardTile(_dragCard, true, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(_dragCard.ArtworkKey),
            () => _dragStamp.HasValue && _model != null && _dragStamp == DisplayStamp.Of(_model), _spanish) { IsHitTestVisible = false };
        // The ghost is the size of a whole hand card.
        var size = _handFan is { CardSize.Width: > 0 } fan ? fan.CardSize : new Size(72, 100);
        _ghost.Width = size.Width; _ghost.Height = size.Height;
        _dragLayer.Children.Add(_ghost); MoveGhost();
    }
    private void MoveGhost()
    {
        if (_ghost == null) return;
        ClientPerf.Drag(true);
        Canvas.SetLeft(_ghost, _dragPoint.X - _ghost.Width / 2); Canvas.SetTop(_ghost, _dragPoint.Y - _ghost.Height / 2);
        // Over a pick slot the held card glows: letting go here picks it.
        if (_carry == CarryKind.Pick && _ghost is CardTile carried)
            carried.BoxShadow = PickSlotAt(_dragPoint) != null ? new BoxShadows(new BoxShadow { Blur = 18, Spread = 4, Color = ClientTheme.ColorOf("playZoneLine") }) : default;
        if (_playZone == null || _dragLayer == null) return;
        if (PlayZoneBounds() is not { } zone || Stage?.TranslatePoint(zone.Position, _dragLayer) is not { } corner) { _playZone.IsVisible = false; return; }
        _playZone.IsVisible = true; _playZone.Width = zone.Width; _playZone.Height = zone.Height;
        Canvas.SetLeft(_playZone, corner.X); Canvas.SetTop(_playZone, corner.Y);
        // Over the zone the panel brightens and the held card glows: letting go here plays it.
        bool inside = Stage is { } stage && InPlayZone(this.TranslatePoint(_dragPoint, stage));
        _playZone.Opacity = inside ? 1 : .7;
        if (_ghost is CardTile tile)
            tile.BoxShadow = inside ? new BoxShadows(new BoxShadow { Blur = 18, Spread = 4, Color = ClientTheme.ColorOf("playZoneLine") }) : default;
    }
    /// <summary>
    /// The play zone in stage coordinates: the table's width (less a small margin) from the middle of the opponent's Active down to the
    /// middle of your Bench, read from the zones the layout actually drew, so it follows the ruleset's Bench and the form factor.
    /// </summary>
    private Rect? PlayZoneBounds()
    {
        if (Stage is not { } stage || _model == null || stage.Bounds.Width <= 0) return null;
        var placements = stage.LayoutSnapshot;
        var theirs = placements.FirstOrDefault(p => p.Id == _model.Opponent.PlayerId + ":active");
        var bench = placements.Where(p => p.Id.StartsWith(_model.Player.PlayerId + ":bench:", StringComparison.Ordinal)).ToArray();
        double width = stage.Bounds.Width, height = stage.Bounds.Height, margin = width * .03;
        double top = theirs?.Bounds.Center.Y ?? height * .3;
        double bottom = bench.Length > 0 ? bench.Max(p => p.Bounds.Center.Y) : height * .75;
        return bottom > top ? new Rect(margin, top, width - 2 * margin, bottom - top) : null;
    }
    private bool InPlayZone(Point? stagePoint) => !_playOffers.IsEmpty && stagePoint is { } point && PlayZoneBounds() is { } zone && zone.Contains(point);
    /// <summary>The carry is over (dropped or cancelled): its drawing goes and the pointer is let go.</summary>
    private void EndCarry()
    {
        _carry = CarryKind.None; _dragCard = null; _dragStamp = null; _ghost = null; ClearPlayZone(); _dragLayer?.Children.Clear();
        _input.ReleaseCarry();
    }
    /// <summary>Cancels a carry without a drop; a card or Energy waiting for its target is deselected (a carried candidate selected nothing).</summary>
    private void CancelDrag()
    {
        var carry = _carry; var stamp = _dragStamp;
        if (carry == CarryKind.None) { _input.ReleaseCarry(); return; }
        EndCarry();
        if (carry != CarryKind.Pick && stamp.HasValue && _session?.Project(_spanish)?.Scope == stamp.Value.Scope) Run(IntentKind.CancelTargeting, _session.CancelTargetAsync);
    }
    private void ClearPlayZone() { _playZone = null; _playOffers = []; }
}
