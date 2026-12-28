using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The table's input (Milestone 4 B3, moved out of the view in B4): the input adapter turns pointer, key and Back input into gestures; here each
/// gesture gets its drop hit test, the <see cref="IntentRouter"/> says what it means, and the intent is carried out. Below that, what a carry
/// draws: the ghost under the pointer, the play zone, the parked card and the read-only preview. Nothing in this file reads a pointer.
/// </summary>
internal sealed class TableInteraction : IIntentFacts
{
    private readonly TableContext _table;
    private readonly TableInput _input;
    /// <summary>What is being carried, or <see cref="CarryKind.None"/>.</summary>
    private CarryKind _carry;
    private CardPresentation? _dragCard;
    private DisplayStamp? _dragStamp;
    private Point _dragPoint;
    private Control? _ghost;
    /// <summary>The row of cards being dragged, and where it was when the drag began.</summary>
    private (ScrollViewer List, double Offset)? _row;
    /// <summary>The translucent play zone shown while a card that plays without a board target is held; null for any other drag.</summary>
    private Border? _playZone;
    private ImmutableArray<ActionPresentation> _playOffers = [];
    /// <summary>The read-only preview on screen: the control it was opened from, its card, and the table's size it was placed for.</summary>
    private (Control Tile, CardPresentation Card, Size At)? _preview;
    private Control? _parked;
    /// <summary>The pick slots the choice's tray drew, typed (the hit tester's slot registry).</summary>
    private readonly List<(Control Control, PickSlotKind Kind, int Number)> _pickSlots = [];
    /// <summary>What the last drop found, for the intent that carries it out.</summary>
    private (ImmutableArray<ActionPresentation> Targets, ImmutableArray<ActionPresentation> Plays,
        CardPresentation? Card, PickSlot? Slot, DisplayStamp? Stamp) _drop;
    public bool Dragging => _carry != CarryKind.None;
    /// <summary>The play zone while it is shown, for checks and captures.</summary>
    public Control? PlayZone => _playZone;
    public Control? PassivePreview => PreviewLayer.Children.FirstOrDefault();
    /// <summary>The intents the table's input carried out, newest last (at most 64), for checks and diagnostics.</summary>
    public IReadOnlyList<Intent> RecentIntents => _recentIntents;
    private readonly List<Intent> _recentIntents = [];

    public TableInteraction(TableContext table)
    {
        _table = table;
        _input = new TableInput(table.View, OnGesture)
        {
            AnyPress = () => _table.Results.Counted(),
            // A tap while cards move ends the motion and does nothing else, so nothing is done on a board the player has not seen. The menu opens all the same.
            MotionTap = under =>
            {
                if (!_table.Motion.Playing || OverTable) return false;
                bool menu = under != null && _table.Table.Stage?.MenuButton is { } button && (ReferenceEquals(button, under) || button.IsVisualAncestorOf(under));
                // The board has to be there before the menu opens: a board that is published closes it.
                if (menu) _table.Motion.Finish(); else _table.Motion.Hurry();
                return !menu;
            },
        };
    }

    /// <summary>The table's input adapter (pointer, keys, Back).</summary>
    public TableInput Input => _input;
    /// <summary>A card that plays without a board target is held over the play zone's table.</summary>
    public bool CarryingPlay => _carry != CarryKind.None && !_playOffers.IsEmpty;
    /// <summary>A carry is in progress.</summary>
    /// <summary>Where the table, or a screen over it, was last pressed.</summary>
    public global::Avalonia.Point LastPress => _input.LastPress;
    public bool Carrying => _carry != CarryKind.None;
    /// <summary>Tiles drawn for the carry and the parked card, which take cues like the table's.</summary>
    public IEnumerable<CardTile> CueTiles => new[] { _parked as CardTile, _ghost as CardTile }.OfType<CardTile>();
    /// <summary>The read-only preview's layer and the carry's, over the choice layer.</summary>
    public Grid PreviewLayer { get; } = new() { IsHitTestVisible = false };
    public Canvas DragLayer { get; } = new() { IsHitTestVisible = false };

    // ----- Gestures to intents -----

    private bool OnGesture(Gesture gesture)
    {
        // A row that is dragged follows the pointer, and letting it go means nothing more.
        if (_row is { } row && gesture.Kind == GestureKind.DragMove)
        {
            row.List.Offset = row.List.Offset.WithX(Math.Clamp(row.Offset - (gesture.Point.X - gesture.Start.X), 0, Math.Max(0, row.List.Extent.Width - row.List.Viewport.Width)));
            return true;
        }
        if (_row != null && gesture.Kind == GestureKind.Drop) { _row = null; return true; }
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
        // A card that will wait at the edge goes there, not back.
        if (intent.Kind == IntentKind.Park) { _parkedFrom = At(_released); ClearReleased(); }
        bool done = Execute(intent, gesture);
        // What was let go stays under the finger while the engine plays it. Anything else goes back, or on to its spot in setup, from there.
        if (gesture.Kind == GestureKind.Drop && intent.Kind is not (IntentKind.Submit or IntentKind.Play)) SendOn();
        return done;
    }

    /// <summary>
    /// The hit tester's half for drops: the eligible targets and their offers under the point (exact first, then within 24 dp), the play zone,
    /// the pick slot under it, and whether the carry's publication is still admitted. The carry ends here, before the intent is carried out.
    /// </summary>
    private DropHit HitDrop(Gesture gesture)
    {
        var carry = _carry; var stamp = _dragStamp; var plays = _playOffers; var card = _dragCard;
        var stage = _table.Table.Stage; var point = stage == null ? default : _table.View.TranslatePoint(new Point(gesture.Point.X, gesture.Point.Y), stage) ?? default;
        bool admitted = stamp != null && _table.Session?.CanAdmit(stamp.Value) == true;
        bool inside = stage != null && new Rect(stage.Bounds.Size).Contains(point);
        bool inZone = inside && InPlayZone(point);
        ImmutableArray<ActionPresentation> targets = [];
        if (admitted && inside && carry != CarryKind.Pick && _table.Session is { } session)
            targets = [.. stage!.HitTargets(point, target => !session.Targets(target.CardId, target.EmptyBenchNumber).IsEmpty)
                .SelectMany(target => session.Targets(target.CardId, target.EmptyBenchNumber)).DistinctBy(a => a.Id)];
        var slot = carry == CarryKind.Pick ? PickSlotAt(new Point(gesture.Point.X, gesture.Point.Y)) : null;
        _drop = (targets, plays, card, slot, stamp);
        var released = _ghost;
        if (released != null) _released = (released, card?.InstanceId, _dragPoint);
        EndCarry(keep: _released?.Ghost);
        return new DropHit(carry, admitted, inside, targets.Length, inZone, plays.Length, slot != null);
    }

    private bool Execute(Intent intent, Gesture gesture)
    {
        var target = gesture.Target;
        if (gesture.Kind == GestureKind.Tap && target.IsCard && intent.Kind != IntentKind.None) _input.ControlOf(target)?.Focus();
        var stamp = _table.Model == null ? (DisplayStamp?)null : DisplayStamp.Of(_table.Model);
        switch (intent.Kind)
        {
            case IntentKind.None:
            case IntentKind.Pan:
                return false;
            case IntentKind.Inspect:
                if (_table.Table.FindCard(intent.CardId) is { } inspected) _table.Overlay.Inspect(inspected);
                return true;
            case IntentKind.Preview:
                if (_input.ControlOf(target) is { } shown && _table.Table.FindCard(intent.CardId) is { } previewed) ShowPassivePreview(shown, previewed);
                return true;
            case IntentKind.ClosePreview:
                ClosePreview(intent.CardId);
                return true;
            case IntentKind.Highlight:
                _table.Table.Hand?.Hover(_input.ControlOf(target) as CardTile);
                return true;
            case IntentKind.Unhover:
                if (_table.Table.Hand?.Hovered is { } hovered && hovered.Card.InstanceId == intent.CardId) _table.Table.Hand.Hover(null);
                ClosePreview(intent.CardId);
                return true;
            case IntentKind.ExpandHand:
                _table.Table.ExpandHand(true);
                return true;
            case IntentKind.CollapseHand:
                _table.Table.ExpandHand(false);
                return false; // the press carries on to whatever it landed on
            case IntentKind.SelectSource:
            case IntentKind.SelectSourceAndInspect:
                if (_table.Session is not { } source || stamp is not { } selected || intent.CardId is not { } id) return true;
                Run(intent, () => source.SelectSourceAsync(selected, id));
                if (intent.Kind == IntentKind.SelectSourceAndInspect && _table.Table.FindCard(id) is { } played) _table.Overlay.Inspect(played);
                return true;
            case IntentKind.Target:
                if (stamp is { } aimed) Run(intent, () => TargetAsync(aimed, intent.CardId, intent.Bench));
                return true;
            case IntentKind.CancelTargeting:
                if (_table.Session is { } cancelled) Run(intent, cancelled.CancelTargetAsync);
                return true;
            case IntentKind.PlaceOpening:
                if (intent.CardId is { } opening) _table.Choice.TapOpening(opening);
                return true;
            case IntentKind.PickEntry:
                _table.Choice.Pick(intent.CardId);
                return true;
            case IntentKind.ReturnPick:
                if (intent.Entry is { } entry) _table.Choice.EditChoice(d => d.Toggle(entry));
                return true;
            case IntentKind.CarryCard:
            case IntentKind.CarryPick:
            case IntentKind.CarryEnergy:
                return BeginCarry(intent, gesture);
            case IntentKind.DragRow:
                if (_input.ControlOf(target) is not ScrollViewer list) return false;
                _row = (list, list.Offset.X);
                _input.CaptureCarry();
                return true;
            case IntentKind.Submit:
                if (_table.Session is { } submitting && _drop.Stamp is { } dropped) Run(intent, () => submitting.SubmitAsync(dropped, _drop.Targets[0].Id));
                return true;
            case IntentKind.ChooseOffer:
                if (_drop.Stamp is { } choosing) _table.Overlay.ShowOffers(_drop.Targets, choosing);
                return true;
            case IntentKind.Play:
                if (_table.Session is { } playing && _drop.Stamp is { } play) Run(intent, () => playing.SubmitAsync(play, _drop.Plays[0].Id));
                return true;
            case IntentKind.ChoosePlay:
                if (_drop.Stamp is { } choosingPlay) _table.Overlay.ShowOffers(_drop.Plays, choosingPlay);
                return true;
            case IntentKind.DropPick:
                if (_drop.Card is { } carried && _drop.Slot is { } slot) _table.Choice.Drop(carried, slot);
                return true;
            case IntentKind.Park:
                _table.View.RenderInteraction(); // the drag ghost gives way to the parked draft's visible card
                return true;
            case IntentKind.CancelGesture:
                CancelDrag(back: true);
                return true;
            case IntentKind.Back:
                Back();
                return true;
            case IntentKind.CloseOverlay:
                CloseTop();
                return true;
            case IntentKind.DismissNotice:
                _table.Feedback.HideNotice();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Carries out a session operation for an intent through the coordinator, which gives it a correlation id (TD-17).</summary>
    private void Run(Intent intent, Func<Task> operation) => _table.Run(intent, operation);
    private void Run(IntentKind kind, Func<Task> operation) => _table.Run(kind, operation);

    // ----- The facts the router reads -----

    bool IIntentFacts.Live => _table.Token.IsLive;
    MatchPhase IIntentFacts.Phase => _table.Machine.Phase;
    bool IIntentFacts.Started => _table.Session?.Started == true;
    bool IIntentFacts.Admitted => _table.Model != null && _table.Session != null && _table.Admits(DisplayStamp.Of(_table.Model));
    bool IIntentFacts.Targeting => _table.Session?.IsTargeting == true;
    bool IIntentFacts.OverlayVisible => OverTable;
    bool IIntentFacts.OverlayClosable => Closable;
    bool IIntentFacts.HandExpanded => _table.Table.HandExpanded;
    bool IIntentFacts.HandPick => _table.Choice.Shown == ChoiceLayout.Hand;
    bool IIntentFacts.PicksOnTable => _table.Choice.Shown is ChoiceLayout.Board or ChoiceLayout.Hand && _table.Choice.Draft != null;
    bool IIntentFacts.PicksBySlot => _table.Choice.OpeningShown || _table.Choice.Draft is { Quantity: false } && _table.Choice.Shown is ChoiceLayout.List or ChoiceLayout.Hand;
    bool IIntentFacts.Peeking => _table.Session?.Peeking == true;
    bool IIntentFacts.CanAttachEnergy => _table.Model is { } model && _table.Session?.CanAdmit(DisplayStamp.Of(model)) == true && model.Player.EnergyZone.Next != null
        && model.Decision?.Actions.Any(a => a.Role == ActionRole.AttachEnergy) == true;
    bool IIntentFacts.IsTarget(string? card, int? emptyBench) => _table.Session?.Targets(card, emptyBench).IsEmpty == false;
    bool IIntentFacts.IsCandidate(string card) => _table.Choice.IsCandidate(card);
    bool IIntentFacts.IsPlayable(string card) => _table.Model is { } model && model.Hand.Cards.Any(c => c.InstanceId == card)
        && model.Decision?.Actions.Any(a => a.HandCardId == card) == true;
    bool IIntentFacts.NeedsTarget(string card) => _table.Model?.Decision?.Actions.Any(a => a.HandCardId == card && (a.TargetCardId != null || a.TargetsEmptyBench)) == true;

    private void ClosePreview(string? card)
    {
        if (card != null && _preview?.Card.InstanceId == card) ClearPreview();
    }

    // ----- Drawing a carry -----

    /// <summary>The table was laid out: the parked card, what is carried, its play zone and the read-only preview follow it.</summary>
    public void LaidOut()
    {
        PositionParked();
        if (_carry != CarryKind.None) { SizeGhost(); MoveGhost(); }
        if (_preview is not { } preview || preview.At == _table.View.Bounds.Size) return;
        ClearPreview(); ShowPassivePreview(preview.Tile, preview.Card);
    }
    private void ClearPreview() { PreviewLayer.Children.Clear(); _preview = null; }

    /// <summary>The parked card's layer, over the carry.</summary>
    public Grid ParkedLayer { get; } = new();

    /// <summary>
    /// A render: what a press or hover was tracking is gone and the read-only preview goes with it (the next move hovers afresh). A carry is
    /// kept (the table drew its ghost again after a full build); the parked card follows targeting.
    /// </summary>
    public void Rendered(bool rebuilt)
    {
        _input.Interrupt();
        ClearPreview();
        // The engine did not take what was let go: the board is still the one it was let go on.
        if (_table.Session is not { Busy: true }) { if (_released != null && _drop.Stamp == _table.Stamp) SendOn(); else ClearReleased(); }
        if (_carry != CarryKind.None) { if (rebuilt) DrawGhost(); }
        RefreshParked(rebuilt);
    }

    /// <summary>The card waiting for its target while you aim it (C2): kept while it is the same card, drawn again when it changed, gone without targeting.</summary>
    private void RefreshParked(bool rebuilt)
    {
        var session = _table.Session;
        var model = _table.Model;
        CardPresentation? source = _carry == CarryKind.None && session?.IsTargeting == true && session.TargetingCard is { } id
            ? model?.Hand.Cards.FirstOrDefault(c => c.InstanceId == id) : null;
        if (!rebuilt && _parked is CardTile kept && source != null && CardEquality.Same(kept.Card, source)) return;
        // Its target was not chosen: it goes back to the hand.
        if (!rebuilt && _parked is CardTile { IsVisible: true, Bounds.Width: > 0 } waited && source == null && _carry == CarryKind.None && session is { Busy: false })
            _table.Glides.LetGo(waited.Card.InstanceId, new(waited.Bounds.Center, waited.Bounds.Width));
        ParkedLayer.Children.Clear(); _parked = null;
        if (source == null) _parkedFrom = null;
        if (source == null || model == null || _table.Scenes == null) return;
        var stamp = DisplayStamp.Of(model);
        _parked = new CardTile(source, true, _table.TextScale, _table.Artwork, _table.Art(source),
            () => _table.Model != null && DisplayStamp.Of(_table.Model) == stamp && _table.Session?.IsTargeting == true, _table.Spanish)
        { Kind = TargetKind.ParkedCard, Name = "parked_card", Width = 48, Height = 68, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsVisible = false,
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 16, Spread = 3, Color = Colors.White }) };
        ParkedLayer.Children.Add(_parked);
    }

    /// <summary>Something opened over the table: the read-only preview goes and the parked card hides until it closes.</summary>
    public void HidePreviewAndParked()
    {
        ClearPreview();
        if (_parked != null) _parked.IsVisible = false;
    }

    /// <summary>The pick slots the tray drew are gone (it is drawn again).</summary>
    public void ClearPickSlots() => _pickSlots.Clear();

    /// <summary>Another publication: a carry that started on an older one is cancelled.</summary>
    public void PublicationShown(DisplayStamp stamp)
    {
        if (_dragStamp.HasValue && _dragStamp != stamp) CancelDrag();
    }

    /// <summary>Back or Escape: one step, in the state machine's order (invariant 3). A required engine choice is never abandoned.</summary>
    public void Back()
    {
        ClearPreview();
        switch (_table.Machine.Back(gesture: Gesturing, overlay: Closable, choicePending: _table.Model?.Decision?.Choice != null))
        {
            case BackStep.CancelGesture: CancelDrag(back: true); return;
            case BackStep.CloseOverlay: CloseTop(); return;
            case BackStep.CancelTargeting: if (_table.Session is { } session) Run(IntentKind.CancelTargeting, session.CancelTargetAsync); _table.Overlay.Close(); return;
            case BackStep.LeavePeek: _table.Session?.Peek(false); return;
            case BackStep.KeepChoice: return; // Back can only close the choice's passive inspection or local picker, handled above.
            default: _table.Overlay.Close(); return;
        }
    }

    /// <summary>Something lies over the table: the overlay, revealed cards or a discard pile, or the result.</summary>
    private bool OverTable => _table.Overlay.Visible || _table.Cards.Visible || _table.Results.Visible;
    /// <summary>Whether what is on top closes with Back or a tap beside it.</summary>
    private bool Closable => _table.Overlay.Visible ? _table.Overlay.Closable : _table.Cards.Visible || _table.Results.Visible;
    /// <summary>Closes what is on top: a card inspected from the sheet first, then the sheet, then the result, which leaves the final board.</summary>
    private void CloseTop()
    {
        if (_table.Overlay.Visible) _table.Overlay.Back();
        else if (_table.Cards.Visible) _table.Cards.Close();
        else _table.Results.LookAtBoard();
    }

    /// <summary>
    /// Android Back reaches the table's input as a gesture, like the pointer (Milestone 4 B3). The table takes it whenever the state machine's
    /// Back order has a step for it, a carried card first; otherwise the platform does.
    /// </summary>
    public bool BackRequested() => EndMotion() || _table.Machine.HandlesBack(Gesturing, OverTable) && _input.Recognizer.Back();

    /// <summary>A key or Back while cards move ends the motion and does nothing else, like a tap. With something open over the table it is for that.</summary>
    public bool EndMotion()
    {
        if (!_table.Motion.Playing || OverTable) return false;
        _table.Motion.Hurry();
        return true;
    }

    /// <summary>True while a card or the Energy orb is carried, or the recognizer tracks a carry that has not reached the table yet.</summary>
    private bool Gesturing => _carry != CarryKind.None || _input.Recognizer.Carrying;

    public void PositionParked()
    {
        if (_parked == null || _table.Table.Stage == null) return;
        if (OverTable || _table.Machine.Surface == SurfaceState.Suspended || _table.Session?.Peeking == true) { _parked.IsVisible = false; return; }
        // C2: the played card waits at the stage's left edge, level with your Active, in a white glow.
        var ownActive = _table.Table.Stage.LayoutSnapshot.FirstOrDefault(p => p.Id == _table.Model?.Player.PlayerId + ":active");
        double width = Math.Clamp(_table.Table.Stage.Bounds.Width * .17, 48, 110), height = width * 1.4;
        if (_parked.Width != width) { _parked.Width = width; _parked.Height = height; }
        double top = (ownActive?.Bounds.Center.Y ?? _table.Table.Stage.Bounds.Height * .625) - height / 2;
        var point = _table.Table.Stage.TranslatePoint(new Point(0, top), _table.View);
        if (point == null) return;
        _parked.Margin = new Thickness(Math.Max(0, point.Value.X), Math.Max(0, point.Value.Y), 0, 0); _parked.IsVisible = true;
        // It is laid out there on the next pass; until then it is not anywhere else either.
        if (_parkedFrom is not { } from || _parked.Bounds.Width <= 0 || Math.Abs(_parked.Bounds.X - _parked.Margin.Left) > 1 || Math.Abs(_parked.Bounds.Y - _parked.Margin.Top) > 1) return;
        _parkedFrom = null; _table.Glides.Come("parked", _parked, from);
    }
    /// <summary>
    /// The read-only Full card for a hover or hold (board B): over the half of the board that does not hold the card, with no dim,
    /// never focused and never hit-testable. During targeting it also keeps clear of every eligible target.
    /// </summary>
    private void ShowPassivePreview(Control tile, CardPresentation card)
    {
        if (_table.Scenes == null || _table.Table.Stage == null || _table.Machine.Surface == SurfaceState.Suspended || _carry != CarryKind.None
            || _table.Overlay.Visible && _table.Session?.Peeking != true) return;
        var origin = _table.Table.Stage.TranslatePoint(default, PreviewLayer);
        var corner = tile.TranslatePoint(default, PreviewLayer);
        if (origin == null || corner == null) return;
        var held = new Rect(corner.Value, tile.Bounds.Size);
        var stage = new Rect(origin.Value, _table.Table.Stage.Bounds.Size);
        double bottom = PreviewLayer.Bounds.Height;
        // The card goes over the other side of the table from the hovered card, up to its edge: a card in the lower half (or in the
        // hand, below the stage) previews above it, a card in the upper half below it.
        var area = held.Center.Y >= stage.Center.Y ? new Rect(stage.X, 0, stage.Width, Math.Max(0, held.Top))
            : new Rect(stage.X, held.Bottom, stage.Width, Math.Max(0, bottom - held.Bottom));
        var occupied = _table.Table.Stage.TargetSnapshot.Where(t => _table.Session?.IsTargeting == true && !_table.Session.Targets(t.CardId, t.EmptyBenchNumber).IsEmpty)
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
        var token = _table.Token; _preview = (tile, card, _table.View.Bounds.Size);
        var preview = new CardInspection(card, _table.Spanish, _table.TextScale, _table.Artwork, _table.Art(card),
            () => token.IsLive, () => { }, passive: true)
        { IsHitTestVisible = false, Width = area.Width, Height = area.Height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(area.X, area.Y, 0, 0) };
        PreviewLayer.Children.Clear(); PreviewLayer.Children.Add(preview);
    }
    /// <summary>
    /// A drag the router accepted begins: a hand card is selected as the source and carried to a target, a candidate is carried to the pick
    /// slots (tapping it still picks it), or this turn's Energy is carried from the orb. The pointer is captured to the table.
    /// </summary>
    private bool BeginCarry(Intent intent, Gesture gesture)
    {
        if (_table.Session is not { } session || _table.Model == null || !session.CanAdmit(DisplayStamp.Of(_table.Model))) return false;
        var stamp = DisplayStamp.Of(_table.Model);
        CardPresentation? card = null;
        if (intent.Kind != IntentKind.CarryEnergy && (card = _table.Table.FindCard(intent.CardId)) == null) return false;
        _carry = intent.Kind switch { IntentKind.CarryCard => CarryKind.Card, IntentKind.CarryPick => CarryKind.Pick, _ => CarryKind.Energy };
        _dragCard = card; _dragStamp = stamp; _dragPoint = new Point(gesture.Point.X, gesture.Point.Y);
        // A card the engine offers to play without naming a Pokemon or a Bench slot (Professor's Research, a Stadium) gets the play zone.
        _playOffers = _carry == CarryKind.Card ? session.PlayOffers(card!.InstanceId) : [];
        _input.CaptureCarry();
        ClearPreview();
        if (_carry == CarryKind.Card) Run(intent, () => session.SelectSourceAsync(stamp, card!.InstanceId));
        else if (_carry == CarryKind.Energy) Run(intent, () => session.SelectEnergyAsync(stamp));
        DrawGhost();
        return true;
    }
    /// <summary>Registers a pick slot the tray drew (the hit tester's typed slot registry, cleared with the tray).</summary>
    public void RegisterPickSlot(Control control, PickSlotKind kind, int number = 0) => _pickSlots.Add((control, kind, number));
    /// <summary>
    /// The pick slot under a point in this view's coordinates: one slot when the point is on it (a little inflated), or the whole row
    /// of slots when it is near the row but between slots. In the opening placement the slots are the player's spots on the board, and the hand. Null elsewhere.
    /// </summary>
    private PickSlot? PickSlotAt(Point point)
    {
        var at = new InputPoint(point.X, point.Y);
        return _table.Choice.OpeningShown ? TableHitTest.OpeningSpotAt(at, OpeningSpots()) : TableHitTest.PickSlotAt(at, _pickSlots
            .Where(s => s.Control.IsEffectivelyVisible && s.Control.TranslatePoint(default, _table.View) is not null)
            .Select(s => new PickSlot(s.Kind, s.Number, BattlefieldStage.ToInput(new Rect(s.Control.TranslatePoint(default, _table.View)!.Value, s.Control.Bounds.Size)))));
    }
    private List<PickSlot> OpeningSpots()
    {
        var spots = new List<PickSlot>();
        if (_table.Table.Stage is not { } stage || stage.TranslatePoint(default, _table.View) is not { } origin || _table.Model is not { } model) return spots;
        void Add(PickSlotKind kind, int number)
        {
            string id = BattlefieldStage.SlotId(model.Player.PlayerId, number == 0 ? null : number);
            if (stage.LayoutSnapshot.FirstOrDefault(p => p.Id == id) is { } place) spots.Add(new(kind, number, BattlefieldStage.ToInput(place.Bounds.Translate(origin))));
        }
        Add(PickSlotKind.OpeningActive, 0);
        for (int i = 1; i <= model.Player.Bench.Length; i++) Add(PickSlotKind.OpeningBench, i);
        if (_table.Table.HandArea is { } hand && hand.TranslatePoint(default, _table.View) is { } corner)
            spots.Add(new(PickSlotKind.OpeningHand, 0, BattlefieldStage.ToInput(new Rect(0, corner.Y, _table.View.Bounds.Width, Math.Max(0, _table.View.Bounds.Height - corner.Y)))));
        return spots;
    }
    private void DrawGhost()
    {
        if (_table.Scenes == null) return;
        if (_carry == CarryKind.Energy)
        {
            // The Energy follows the pointer as a disc the size of the orb's large disc.
            if (_table.Model?.Player.EnergyZone.Next is not { } energy) return;
            DragLayer.Children.Clear();
            _ghost = new Grid { Name = "energy_ghost", IsHitTestVisible = false, Children = { SemanticIcons.EnergyDisc(energy) } };
            DragLayer.Children.Add(_ghost); SizeGhost(); MoveGhost();
            return;
        }
        if (_dragCard == null) return;
        DragLayer.Children.Clear(); _playZone = null;
        if (!_playOffers.IsEmpty)
        {
            // The play zone: a translucent green panel across the middle of the table, under the held card. Dropping the card inside it plays it.
            _playZone = new Border { Name = "play_zone", IsHitTestVisible = false, Background = ClientTheme.Brush("playZone"), BorderBrush = ClientTheme.Brush("playZoneLine"),
                BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(18) };
            DragLayer.Children.Add(_playZone);
        }
        _ghost = new CardTile(_dragCard, true, _table.TextScale, _table.Artwork, _table.Art(_dragCard),
            () => _dragStamp.HasValue && _table.Model != null && _dragStamp == DisplayStamp.Of(_table.Model), _table.Spanish) { IsHitTestVisible = false };
        DragLayer.Children.Add(_ghost); SizeGhost(); MoveGhost();
    }
    /// <summary>A held card is the size of a whole hand card and held Energy the size of the orb's large disc, at the window's size now.</summary>
    private void SizeGhost()
    {
        if (_ghost == null) return;
        double disc = _table.Table.Stage?.EnergyOrbPanel is { Diameter: > 0 } orb ? orb.Diameter : 40;
        var size = _carry == CarryKind.Energy ? new Size(disc, disc) : _table.Table.Hand is { CardSize.Width: > 0 } fan ? fan.CardSize : new Size(72, 100);
        _ghost.Width = size.Width; _ghost.Height = size.Height;
    }
    private void MoveGhost()
    {
        if (_ghost == null) return;
        ClientPerf.Drag(true);
        Canvas.SetLeft(_ghost, _dragPoint.X - _ghost.Width / 2); Canvas.SetTop(_ghost, _dragPoint.Y - _ghost.Height / 2);
        // Over a slot that takes it the held card glows: letting go here picks or places it.
        if (_carry == CarryKind.Pick && _ghost is CardTile carried)
            carried.BoxShadow = PickSlotAt(_dragPoint) is { } slot && _table.Choice.Takes(carried.Card.InstanceId, slot) ? new BoxShadows(new BoxShadow { Blur = 18, Spread = 4, Color = ClientTheme.ColorOf("playZoneLine") }) : default;
        if (_playZone == null) return;
        if (PlayZoneBounds() is not { } zone || _table.Table.Stage?.TranslatePoint(zone.Position, DragLayer) is not { } corner) { _playZone.IsVisible = false; return; }
        _playZone.IsVisible = true; _playZone.Width = zone.Width; _playZone.Height = zone.Height;
        Canvas.SetLeft(_playZone, corner.X); Canvas.SetTop(_playZone, corner.Y);
        // Over the zone the panel brightens and the held card glows: letting go here plays it.
        bool inside = _table.Table.Stage is { } stage && InPlayZone(_table.View.TranslatePoint(_dragPoint, stage));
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
        if (_table.Table.Stage is not { } stage || _table.Model == null || stage.Bounds.Width <= 0) return null;
        var placements = stage.LayoutSnapshot;
        var theirs = placements.FirstOrDefault(p => p.Id == _table.Model.Opponent.PlayerId + ":active");
        var bench = placements.Where(p => p.Id.StartsWith(_table.Model.Player.PlayerId + ":bench:", StringComparison.Ordinal)).ToArray();
        double width = stage.Bounds.Width, height = stage.Bounds.Height, margin = width * .03;
        double top = theirs?.Bounds.Center.Y ?? height * .3;
        double bottom = bench.Length > 0 ? bench.Max(p => p.Bounds.Center.Y) : height * .75;
        return bottom > top ? new Rect(margin, top, width - 2 * margin, bottom - top) : null;
    }
    private bool InPlayZone(Point? stagePoint) => !_playOffers.IsEmpty && stagePoint is { } point && PlayZoneBounds() is { } zone && zone.Contains(point);
    /// <summary>The carry is over (dropped or cancelled): its drawing goes and the pointer is let go.</summary>
    private void EndCarry(Control? keep = null)
    {
        _carry = CarryKind.None; _dragCard = null; _dragStamp = null; _ghost = null; ClearPlayZone();
        if (keep == null) { DragLayer.Children.Clear(); _released = null; }
        else foreach (var other in DragLayer.Children.Where(c => !ReferenceEquals(c, keep)).ToArray()) DragLayer.Children.Remove(other);
        _input.ReleaseCarry();
    }
    private (Control Ghost, string? Card, Point At)? _released;
    /// <summary>
    /// What was let go over a target and is being played, until the table shows it played: the card, or null for Energy, where its middle is and how wide it is.
    /// </summary>
    public (string? Card, Point Centre, double Width)? Released => _released is { } released ? (released.Card, released.At, released.Ghost.Width) : null;
    private static TableGlides.Pose? At((Control Ghost, string? Card, Point At)? released) => released is { } it ? new(it.At, it.Ghost.Width) : null;
    /// <summary>Where the card that waits for its target was let go, until it is seen to go to the edge from there.</summary>
    private TableGlides.Pose? _parkedFrom;
    /// <summary>What was let go is drawn where it belongs again, and is seen to go there from the finger.</summary>
    private void SendOn()
    {
        if (_released is not { } released || At(_released) is not { } from) return;
        ClearReleased();
        if (released.Card == null) _table.Glides.Come("energy", _table.Table.Stage?.EnergyDiscOf(_table.Model?.Player.PlayerId), from);
        else if (_table.Choice.Candidates.FirstOrDefault(t => t.Card.InstanceId == released.Card) is { } candidate) { if (!_table.Choice.IsPicked(released.Card)) _table.Glides.Come("candidate", candidate, from); }
        else _table.Glides.LetGo(released.Card, from);
    }
    /// <summary>What was let go is no longer drawn where it was: it moves on, or it was not played.</summary>
    public void ClearReleased()
    {
        if (_released is not { } released) return;
        _released = null; DragLayer.Children.Remove(released.Ghost);
    }
    /// <summary>Cancels a carry without a drop; a card or Energy waiting for its target is deselected (a carried candidate selected nothing).</summary>
    /// <param name="back">The player put it down: it is seen to go back.</param>
    public void CancelDrag(bool back = false)
    {
        _row = null;
        var carry = _carry; var stamp = _dragStamp;
        if (carry == CarryKind.None) { _input.ReleaseCarry(); return; }
        if (back && _ghost != null) { _released = (_ghost, _dragCard?.InstanceId, _dragPoint); SendOn(); }
        EndCarry();
        if (carry != CarryKind.Pick && stamp.HasValue && _table.Session?.Project(_table.Spanish)?.Scope == stamp.Value.Scope) Run(IntentKind.CancelTargeting, _table.Session.CancelTargetAsync);
    }
    private void ClearPlayZone() { _playZone = null; _playOffers = []; }

    private async Task TargetAsync(DisplayStamp stamp, string? card, int? empty)
    {
        if (_table.Session is not { } session || !_table.Admits(stamp) || !session.IsTargeting) return;
        var offers = session.Targets(card, empty);
        if (offers.Length == 0) await session.CancelTargetAsync();
        else if (offers.Length == 1) await session.SubmitAsync(stamp, offers[0].Id);
        else if (session.Retreating) await session.SelectRetreatAsync(stamp, card); // which Energy pays is asked with the board in view
        else _table.Overlay.ShowOffers(offers, stamp);
    }
}
