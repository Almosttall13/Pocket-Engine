using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PocketEngine.Client.Avalonia;

/// <summary>How a surface comes in over the table. It goes the same way back.</summary>
internal enum SheetWay
{
    /// <summary>From that edge of the window.</summary>
    Left, Right, Bottom,
    /// <summary>Fades in and rises a little: a screen, or a sheet that belongs to no edge.</summary>
    Rise,
    /// <summary>Fades in where it is.</summary>
    Fade,
    /// <summary>A card that grows from its place on the table or in a list.</summary>
    Card,
}

/// <summary>
/// A layer over the table that shows one surface at a time on a scrim (Milestone 9 E4). The surface is there and takes input from the first frame, and is only seen to
/// come in. One that is closed takes no input any more and is only seen to go: the table or the next surface has the input at once. What is on its way out is taken
/// away when it is gone, or when the layer leaves the screen.
/// </summary>
internal sealed class SheetLayer : Grid
{
    private sealed record Surface(Control Child, Control Sheet, SheetWay Way, Func<TableGlides.Pose?>? Place, double? Time);

    private readonly TableContext _table;
    private readonly Border _scrim = new() { Name = "scrim", IsHitTestVisible = false };
    private readonly SurfaceRides _rides = new();
    private readonly List<Control> _leaving = [];
    private Surface? _shown;
    private Action? _undoArrival;
    private Border? _room;
    private readonly Func<Control?>? _screen;
    private readonly List<Control> _behind = [];
    /// <summary>The table is dimmed, or about to be.</summary>
    private bool _dimmed;

    /// <param name="screen">The screen this lies over, when it is not what stands before it in its panel.</param>
    public SheetLayer(TableContext table, Func<Control?>? screen = null)
    {
        _table = table; _screen = screen; IsVisible = false;
        Background = Brushes.Transparent; // it takes the taps beside the surface
        InputTargets.Set(this, new InputTarget(TargetKind.Backdrop));
        Children.Add(_scrim);
    }

    /// <summary>Whether a surface is open. One that is only seen to go is not.</summary>
    public bool IsOpen => _shown != null;
    /// <summary>What moves here, for checks.</summary>
    internal SurfaceRides Rides => _rides;
    /// <summary>Surfaces that are only seen to go, for checks.</summary>
    internal int Leaving => _leaving.Count;

    /// <summary>Shows a surface in place of the one that is open.</summary>
    /// <param name="child">What is put on the layer.</param>
    /// <param name="sheet">The part of it that comes in.</param>
    /// <param name="again">The surface that is open is drawn again: nothing moves.</param>
    /// <param name="place">Where a card grows from, in this layer's coordinates, asked for again when it goes back; null when that is not on screen.</param>
    /// <param name="time">How long it takes to come in, when that is not the usual time.</param>
    public void Show(Control child, Control sheet, SheetWay way, string scrim = "scrim", bool again = false, Func<TableGlides.Pose?>? place = null, double? time = null)
    {
        var styles = Menus; var before = _shown;
        Arrived();
        // Two sheets that belong to the same edge, such as the menu and the question it asks: the second comes in over the first, which fades where it is.
        bool instead = before != null && before.Way == way && way is SheetWay.Left or SheetWay.Right or SheetWay.Bottom;
        if (before != null) { if (styles == null || again) Remove(before.Child); else Leave(before, instead ? SheetWay.Fade : before.Way, styles); }
        if (styles == null || again) Drop();
        _shown = new(child, sheet, way, place, time);
        _scrim.Background = ClientTheme.Brush(scrim);
        double dimmed = _rides.Has(_scrim) ? _rides.Now(_scrim).Opacity : _dimmed ? 1 : 0;
        _dimmed = true;
        Children.Add(child); IsVisible = true; IsHitTestVisible = true;
        if (styles == null || again) { _rides.Return(_scrim); return; }
        Hold();
        if (dimmed < 1) _rides.Start(_scrim, new(default, Opacity: dimmed), SeenAs.Resting, time ?? styles.Sheet, waits: false); // at once: it says that the tap was heard
        // Its place is known once it is laid out, which is before it is drawn for the first time.
        var shown = _shown;
        void LaidOut(object? sender, EventArgs e)
        {
            if (sheet.Bounds.Width <= 0) return;
            Arrived();
            if (ReferenceEquals(_shown, shown)) Enter(shown, _table.ReducedMotion ? SheetWay.Fade : way, styles);
        }
        sheet.LayoutUpdated += LaidOut;
        _undoArrival = () => sheet.LayoutUpdated -= LaidOut;
    }

    /// <summary>Closes the surface that is open.</summary>
    /// <param name="fades">It is not put away by the player, but over: it fades instead of going back where it came from.</param>
    public void Close(bool fades = false)
    {
        // Every new publication closes what is open, the start screen too: nothing is, and the start would wait while motion.json is read for it.
        if (_shown == null && !_dimmed && _leaving.Count == 0 && !_rides.Has(_scrim)) { Arrived(); IsHitTestVisible = false; return; }
        var styles = Menus;
        Arrived(); IsHitTestVisible = false;
        if (_shown is { } shown) { _shown = null; if (styles == null) Remove(shown.Child); else Leave(shown, fades ? SheetWay.Fade : shown.Way, styles); }
        if (styles == null) { Settle(); return; }
        if (_dimmed) Hold(); // the table may have been made anew under it
        if (_dimmed) _rides.Start(_scrim, _rides.Now(_scrim), new(default, Opacity: 0), styles.Leave, over: Gone, stays: true);
        _dimmed = false;
    }

    /// <summary>Whatever moves is where it goes, and what was leaving is gone.</summary>
    public void Settle() { Arrived(); Drop(); _rides.Stop(); (_shown?.Sheet as CardInspection)?.Face.Sharpen(); Gone(); }

    private MenuStyles? Menus => TopLevel.GetTopLevel(this) == null ? null : _table.Glides.Styles?.Menus;

    private void Enter(Surface surface, SheetWay way, MenuStyles styles)
    {
        var sheet = surface.Sheet;
        if (sheet.TranslatePoint(default, this) is not { } corner) return;
        // A tap beside a surface closes it, but not one where it is about to be.
        Children.Insert(Children.IndexOf(surface.Child), _room = new Border { Name = "arriving", Background = Brushes.Transparent, Width = sheet.Bounds.Width, Height = sheet.Bounds.Height,
            Margin = new Thickness(corner.X, corner.Y, 0, 0), HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top });
        void There() { if (ReferenceEquals(_shown, surface)) Arrived(); (sheet as CardInspection)?.Face.Sharpen(); }
        if (way == SheetWay.Card && sheet is CardInspection card)
        {
            if (Away(card, surface.Place) is var (small, about))
            {
                _rides.Start(card.CardOnly, small, SeenAs.Resting, styles.Card, about, over: There, large: true, fresh: true);
                foreach (var part in card.Beside) _rides.Start(part, new(default, Opacity: 0), SeenAs.Resting, styles.Card, holds: .4, fresh: true);
                return;
            }
            way = SheetWay.Rise;
        }
        _rides.Start(sheet, Off(sheet, corner, way, styles), SeenAs.Resting, surface.Time ?? (way is SheetWay.Rise or SheetWay.Fade ? styles.Screen : styles.Sheet), over: There, large: true, fresh: true);
    }

    private void Leave(Surface surface, SheetWay way, MenuStyles styles)
    {
        var (child, sheet) = (surface.Child, surface.Sheet);
        child.IsHitTestVisible = false;
        if (child.IsKeyboardFocusWithin) TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
        (sheet as Border)?.Child?.GetSelfAndVisualDescendants().OfType<IOverlayScreen>().FirstOrDefault()?.Pause(); // what it does not keep yet
        _leaving.Add(child);
        void Over() { _leaving.Remove(child); Children.Remove(child); Gone(); }
        if (_table.ReducedMotion) way = SheetWay.Fade;
        if (way == SheetWay.Card && sheet is CardInspection card)
        {
            if (Away(card, surface.Place) is var (small, about))
            {
                foreach (var part in card.Beside) _rides.Start(part, _rides.Now(part), new(default, Opacity: 0), styles.Card * .4, stays: true);
                _rides.Start(card.CardOnly, _rides.Now(card.CardOnly), small with { Opacity = 0 }, styles.Card, about, holds: .6, over: Over, stays: true, large: true);
                return;
            }
            // Its place has gone: it goes where it is. Its own way in may not be over yet.
            foreach (var part in card.Beside.Append(card.CardOnly)) _rides.Start(part, _rides.Now(part), _rides.Now(part) with { Opacity = 0 }, styles.Leave, stays: true);
            _rides.Start(card, _rides.Now(card), new(default, Opacity: 0), styles.Leave, over: Over, stays: true);
            return;
        }
        var corner = sheet.TranslatePoint(default, this) ?? default;
        _rides.Start(sheet, _rides.Now(sheet), Off(sheet, corner, way, styles), styles.Leave, over: Over, stays: true, large: true);
    }

    /// <summary>
    /// How a surface is seen before it comes in: beyond its edge on a phone. In a wide window, where the edge is far, it starts its own width from its place and fades in,
    /// because it would be too fast to follow from the edge.
    /// </summary>
    private SeenAs Off(Control sheet, Point corner, SheetWay way, MenuStyles styles)
    {
        double wide = sheet.Bounds.Width, high = sheet.Bounds.Height;
        SeenAs Aside(double edge, int side) => edge <= wide * 1.2 ? new(new(side * edge, 0)) : new(new(side * wide, 0), Opacity: 0);
        return way switch
        {
            SheetWay.Left => Aside(corner.X + wide, -1),
            SheetWay.Right => Aside(Bounds.Width - corner.X, 1),
            SheetWay.Bottom => new(new(0, Bounds.Height - corner.Y)),
            SheetWay.Rise => new(new(0, styles.Rise), Opacity: 0),
            _ => new(default, Opacity: 0),
        };
    }

    /// <summary>How a card that is read is seen while it is in its place on the table or in a list, and the point of it that this is about.</summary>
    private (SeenAs, Point)? Away(CardInspection card, Func<TableGlides.Pose?>? place)
    {
        if (place?.Invoke() is not { Width: > 0 } pose || card.CardBounds.Width <= 0 || card.TranslatePoint(card.CardBounds.Center, this) is not { } centre) return null;
        return (new(pose.Centre - centre, pose.Width / card.CardBounds.Width, pose.Angle), new Point(card.CardBounds.Width / 2, card.CardBounds.Height / 2));
    }

    private void Arrived()
    {
        _undoArrival?.Invoke(); _undoArrival = null;
        if (_room != null) Children.Remove(_room);
        _room = null;
    }
    private void Remove(Control child) { _rides.StopIn(child); Children.Remove(child); }
    private void Drop() { foreach (var child in _leaving.ToArray()) Remove(child); _leaving.Clear(); }
    private void Gone() { if (_shown == null && _leaving.Count == 0 && !_rides.Has(_scrim)) { _rides.Return(_scrim); _dimmed = false; IsVisible = false; Release(); } }

    /// <summary>
    /// While something lies over the table, the table is shown as a picture of itself. Whatever moves over it, and the dimming, would draw all of it again for every
    /// frame, which takes a phone two frames or more. The picture is made again only when something on the table changes. One picture, and not one for each part:
    /// a phone needs a good part of a frame to lay a picture of this size on the screen.
    /// </summary>
    private void Hold()
    {
        IEnumerable<Control> under = _screen != null ? (_screen() as Panel)?.Children.TakeWhile(c => !ReferenceEquals(c, this) && !c.IsVisualAncestorOf(this)) ?? [] : (Parent as Panel)?.Children.TakeWhile(c => !ReferenceEquals(c, this)) ?? [];
        foreach (var control in under)
            if (control.IsVisible && control.CacheMode == null && control is not Panel { Children.Count: 0 }) { SurfaceRides.Picture(control); _behind.Add(control); }
    }
    /// <summary>The table is drawn itself again.</summary>
    internal void Release() { foreach (var control in _behind) SurfaceRides.Redraw(control); _behind.Clear(); }


    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Release();
        // Not now: the children are being detached too.
        if (_leaving.Count > 0 || _rides.Any) Dispatcher.UIThread.Post(Settle, DispatcherPriority.Send);
    }
}
