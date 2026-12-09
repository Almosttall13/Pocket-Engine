using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public sealed partial class BattlefieldView
{
    private IPointer? _dragPointer;
    private CardPresentation? _dragCard;
    /// <summary>True while the dragged thing is this turn's Energy from the orb rather than a hand card.</summary>
    private bool _dragEnergy;
    private DisplayStamp? _dragStamp;
    private Point _dragPoint;
    private Canvas? _dragLayer;
    private Control? _ghost;
    private Grid? _previewLayer;
    private string? _previewCard;
    private bool _handExpanded;
    private Control? _parked;
    private readonly HashSet<CardTile> _gestureTiles = [];
    private readonly HashSet<int> _suppressedPointers = [];
    public bool HandExpanded => _handExpanded;
    public bool Dragging => _dragPointer != null;
    public Control? PassivePreview => _previewLayer?.Children.FirstOrDefault();

    private void InitializeGestures()
    {
        AddHandler(PointerMovedEvent, DragMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, DragReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (_suppressedPointers.Contains(e.Pointer.Id)) { e.Handled = true; return; }
            if (_dragPointer != null && _dragPointer.Id != e.Pointer.Id)
            { _suppressedPointers.Add(_dragPointer.Id); _suppressedPointers.Add(e.Pointer.Id); CancelDrag(); e.Handled = true; }
            if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) { CancelLocal(); e.Handled = true; }
            // A press anywhere but the hand collapses an expanded hand; the press itself carries on to whatever it landed on.
            if (_handExpanded && _dragPointer == null && _choiceLayout != ChoiceLayout.Hand && !(e.Source is Visual pressed && _handArea != null && (ReferenceEquals(pressed, _handArea) || _handArea.IsVisualAncestorOf(pressed))))
            { _handExpanded = false; ShowHandExpansion(); }
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (_session?.IsTargeting == true && _overlay?.IsVisible != true)
            { RunFlow(_session.CancelTargetAsync); e.Handled = true; }
        }, RoutingStrategies.Bubble);
        PointerCaptureLost += (_, e) => { if (_dragPointer?.Id == e.Pointer.Id && e.Pointer.Captured != this) CancelDrag(); };
        LostFocus += (_, e) => { if (ReferenceEquals(e.Source, this) && _dragPointer != null) CancelDrag(); };
    }
    private void BuildGestureLayers(Grid root)
    {
        _gestureTiles.Clear();
        _previewLayer = new Grid { IsHitTestVisible = false };
        Grid.SetRowSpan(_previewLayer, 4); root.Children.Add(_previewLayer);
        _dragLayer = new Canvas { IsHitTestVisible = false };
        Grid.SetRowSpan(_dragLayer, 4); root.Children.Add(_dragLayer);
        BindCardGestures(root);
        if (_dragPointer != null) DrawGhost();
        else if (_session?.IsTargeting == true && _session.TargetingCard is { } id && _model?.Hand.Cards.FirstOrDefault(c => c.InstanceId == id) is { } source && _scenes != null)
        {
            var stamp = DisplayStamp.Of(_model);
            _parked = new CardTile(source, true, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(source.ArtworkKey),
                () => _model != null && DisplayStamp.Of(_model) == stamp && _session.IsTargeting, Inspect, _spanish)
            { Name = "parked_card", Width = 48, Height = 68, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsVisible = false,
                BoxShadow = new BoxShadows(new BoxShadow { Blur = 16, Spread = 3, Color = Colors.White }) };
            Grid.SetRowSpan(_parked, 4); root.Children.Add(_parked);
        }
        else _parked = null;
    }
    private void BindCardGestures(Grid root)
    {
        foreach (var tile in root.GetVisualDescendants().OfType<CardTile>().ToArray())
        {
            if (!_gestureTiles.Add(tile)) continue;
            bool hand = tile.Name != "parked_card" && _model?.Hand.Cards.Any(c => c.InstanceId == tile.Card.InstanceId) == true;
            long generation = _generation;
            tile.CanDrag = () => hand && generation == _generation && _model != null && _session?.CanAdmit(DisplayStamp.Of(_model)) == true
                && _model.Decision?.Actions.Any(a => a.HandCardId == tile.Card.InstanceId) == true;
            tile.PreferHorizontalScroll = hand;
            tile.DragRequested += BeginDrag;
            tile.PreviewRequested += (card, open, touch) =>
            {
                if (generation != _generation && open) return;
                if (!open) { if (_previewCard == card.Card.InstanceId) { _previewLayer?.Children.Clear(); _previewCard = null; } return; }
                if (touch && hand && !_handExpanded) { _handExpanded = true; ShowHandExpansion(); return; }
                ShowPassivePreview(card);
            };
        }
    }
    private void PositionParked()
    {
        if (_parked == null || Stage == null) return;
        if (_overlay?.IsVisible == true || _suspended || _session?.Peeking == true) { _parked.IsVisible = false; return; }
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
    private void ShowPassivePreview(CardTile tile)
    {
        var card = tile.Card;
        if (_previewLayer == null || _scenes == null || Stage == null || _suspended || _dragPointer != null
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
        long generation = _generation; _previewCard = card.InstanceId;
        var preview = new CardInspection(card, _spanish, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(card.ArtworkKey),
            () => _attached && generation == _generation, () => { }, passive: true)
        { IsHitTestVisible = false, Width = area.Width, Height = area.Height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(area.X, area.Y, 0, 0) };
        _previewLayer.Children.Clear(); _previewLayer.Children.Add(preview);
    }
    private void BeginDrag(CardTile tile, PointerEventArgs e)
    {
        if (_session == null || _model == null || !_session.CanAdmit(DisplayStamp.Of(_model))) return;
        _dragPointer = e.Pointer; _dragCard = tile.Card; _dragEnergy = false; _dragStamp = DisplayStamp.Of(_model); _dragPoint = e.GetPosition(this);
        e.Pointer.Capture(this); _previewLayer?.Children.Clear();
        RunFlow(() => _session.SelectSourceAsync(_dragStamp.Value, tile.Card.InstanceId));
        DrawGhost();
    }
    /// <summary>
    /// Lets the orb be dragged as well as tapped: a press on it that moves past the drag threshold, while attaching Energy is offered,
    /// picks this turn's Energy up and drags it onto a recipient. A press that does not move stays a tap (orb, then recipient).
    /// </summary>
    private void BindEnergyDrag(Button source)
    {
        Point? start = null; int pointer = -1;
        source.AddHandler(PointerPressedEvent, (_, e) => { start = e.GetPosition(this); pointer = e.Pointer.Id; }, RoutingStrategies.Tunnel, handledEventsToo: true);
        source.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (start is not { } from || e.Pointer.Id != pointer || _dragPointer != null) return;
            var at = e.GetPosition(this);
            double threshold = e.Pointer.Type == PointerType.Mouse ? Math.Max(6, Application.Current?.PlatformSettings?.GetTapSize(PointerType.Mouse).Width ?? 6) : 10;
            if (Math.Pow(at.X - from.X, 2) + Math.Pow(at.Y - from.Y, 2) < threshold * threshold) return;
            start = null;
            if (_model is { } model && _session?.CanAdmit(DisplayStamp.Of(model)) == true && model.Player.EnergyZone.Next != null
                && model.Decision?.Actions.Any(a => a.Role == ActionRole.AttachEnergy) == true)
            { BeginEnergyDrag(e); e.Handled = true; }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        source.AddHandler(PointerReleasedEvent, (_, _) => start = null, RoutingStrategies.Tunnel, handledEventsToo: true);
    }
    private void BeginEnergyDrag(PointerEventArgs e)
    {
        if (_session == null || _model == null || !_session.CanAdmit(DisplayStamp.Of(_model))) return;
        _dragPointer = e.Pointer; _dragCard = null; _dragEnergy = true; _dragStamp = DisplayStamp.Of(_model); _dragPoint = e.GetPosition(this);
        e.Pointer.Capture(this); _previewLayer?.Children.Clear();
        var stamp = _dragStamp.Value;
        RunFlow(() => _session.SelectEnergyAsync(stamp));
        DrawGhost();
    }
    private void DrawGhost()
    {
        if (_dragLayer == null || _scenes == null) return;
        if (_dragEnergy)
        {
            // The Energy follows the pointer as a disc the size of the orb's large disc.
            if (_model?.Player.EnergyZone.Next is not { } energy) return;
            _dragLayer.Children.Clear();
            double diameter = Stage?.GetVisualDescendants().OfType<BattlefieldStage.OrbPanel>().FirstOrDefault(o => o.Diameter > 0
                && Stage.EnergyButton?.IsVisualAncestorOf(o) == true)?.Diameter ?? 40;
            _ghost = new Grid { Name = "energy_ghost", Width = diameter, Height = diameter, IsHitTestVisible = false, Children = { SemanticIcons.EnergyDisc(energy) } };
            _dragLayer.Children.Add(_ghost); MoveGhost();
            return;
        }
        if (_dragCard == null) return;
        _dragLayer.Children.Clear();
        _ghost = new CardTile(_dragCard, true, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(_dragCard.ArtworkKey),
            () => _dragStamp.HasValue && _model != null && _dragStamp == DisplayStamp.Of(_model), _ => { }, _spanish) { IsHitTestVisible = false };
        // The ghost is the size of a whole hand card.
        var size = _handFan is { CardSize.Width: > 0 } fan ? fan.CardSize : new Size(72, 100);
        _ghost.Width = size.Width; _ghost.Height = size.Height;
        _dragLayer.Children.Add(_ghost); MoveGhost();
    }
    private void MoveGhost()
    {
        if (_ghost == null) return;
        Canvas.SetLeft(_ghost, _dragPoint.X - _ghost.Width / 2); Canvas.SetTop(_ghost, _dragPoint.Y - _ghost.Height / 2);
    }
    private void DragMoved(object? sender, PointerEventArgs e)
    {
        if (_dragPointer?.Id != e.Pointer.Id) return;
        _dragPoint = e.GetPosition(this); MoveGhost(); e.Handled = true;
    }
    private void DragReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_suppressedPointers.Remove(e.Pointer.Id)) { e.Handled = true; return; }
        if (_dragPointer?.Id != e.Pointer.Id) return;
        var stamp = _dragStamp; var stage = Stage; var point = stage == null ? default : e.GetPosition(stage);
        bool energy = _dragEnergy;
        var pointer = _dragPointer; _dragPointer = null; _dragCard = null; _dragEnergy = false; _dragStamp = null; _ghost = null; _dragLayer?.Children.Clear(); pointer.Capture(null); e.Handled = true;
        if (stamp == null || stage == null || _session?.CanAdmit(stamp.Value) != true) { if (_session != null) RunFlow(_session.CancelTargetAsync); return; }
        if (!new Rect(stage.Bounds.Size).Contains(point)) { RunFlow(_session.CancelTargetAsync); return; }
        var targets = stage.HitTargets(point, target => !_session.Targets(target.CardId, target.EmptyBenchNumber).IsEmpty)
            .SelectMany(target => _session.Targets(target.CardId, target.EmptyBenchNumber)).DistinctBy(a => a.Id).ToArray();
        if (targets.Length == 1) RunFlow(() => _session.SubmitAsync(stamp.Value, targets[0].Id));
        else if (targets.Length > 1) ShowOfferChooser([.. targets], stamp.Value);
        else if (energy) RunFlow(_session.CancelTargetAsync); // Energy dropped off a recipient goes back to the orb.
        else Build(); // Replace the drag ghost with the parked draft's visible Mini.
    }
    private void CancelDrag()
    {
        var pointer = _dragPointer; var stamp = _dragStamp;
        _dragPointer = null; _dragCard = null; _dragEnergy = false; _dragStamp = null; _ghost = null;
        _dragLayer?.Children.Clear(); pointer?.Capture(null);
        if (pointer != null && stamp.HasValue && _session?.Project(_spanish)?.Scope == stamp.Value.Scope) RunFlow(_session.CancelTargetAsync);
    }
}
