using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The cards of the deck being changed, in one row that scrolls sideways: a tap adds a copy, the minus takes one out, and a hold opens the card to read. A finger scrolls
/// it as any list; a mouse turns its wheel over it, a card a notch, or drags it (<see cref="TargetKind.CardRow"/>), which the toolkit does not do for a row.
/// </summary>
internal sealed class DeckStrip : ScrollViewer
{
    /// <summary>A card's width on a phone, and from the large scale's width on.</summary>
    private const double PhoneCard = 72, LargeCard = 96;
    private readonly Row _row;
    private readonly TableContext _table;

    public DeckStrip(TableContext table, Action<LibraryCard, bool> tapped, Action<LibraryCard> held)
    {
        Name = "deck_strip"; _table = table;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden; VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Content = _row = new Row(table) { Name = "deck_strip_cards" };
        CardTaps.Watch(_row, this, _row.Hit, tapped, held);
        InputTargets.Set(this, new InputTarget(TargetKind.CardRow));
    }

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    /// <summary>The cards as they are drawn, in order, with their copies.</summary>
    public IReadOnlyList<(LibraryCard Card, CardThumb Tile)> Cards => _row.Tiles;

    /// <summary>Draws the deck; the card named by <paramref name="changed"/> is scrolled into view.</summary>
    public void Show(IReadOnlyList<(LibraryCard Card, int Copies)> cards, string? changed = null)
    {
        if (changed != null && IsEffectivelyVisible && _row.Bounds.Height > 0 && _table.Glides.Styles?.Menus is { } styles) { Move(cards, changed, styles); return; }
        _row.Show(cards);
        if (changed != null) Dispatcher.UIThread.Post(() => Cards.FirstOrDefault(c => c.Card.Key == changed).Tile?.BringIntoView(), DispatcherPriority.Loaded);
    }

    /// <summary>What moves here, for checks.</summary>
    internal SurfaceRides Rides { get; } = new();
    /// <summary>Cards that have been taken out and are only seen to go, for checks.</summary>
    internal int Going => _row.Going.Count;

    /// <summary>
    /// Draws the deck, and lets it be seen how it got there: a card that is new pops in, one that is gone shrinks away, one with another number of copies gives a little,
    /// and all others go from where they were seen to where they are, however far the row had to scroll for that.
    /// </summary>
    private void Move(IReadOnlyList<(LibraryCard Card, int Copies)> cards, string changed, MenuStyles styles)
    {
        double Seen(Control tile) => tile.Bounds.X - Offset.X + Rides.Now(tile).By.X;
        var before = Cards.ToDictionary(c => c.Tile, c => (X: Seen(c.Tile), c.Tile.Copies));
        bool reduced = _table.ReducedMotion;
        _row.Show(cards, stay: !reduced);
        // It is laid out now, and not with the next frame, because that one has to show the cards on their way already.
        UpdateLayout();
        var tile = Cards.FirstOrDefault(c => c.Card.Key == changed).Tile;
        if (tile != null) { tile.BringIntoView(); UpdateLayout(); }
        foreach (var (thumb, was) in before)
        {
            bool gone = !Cards.Any(c => ReferenceEquals(c.Tile, thumb));
            if (reduced) continue;
            var from = Rides.Now(thumb) with { By = new(was.X - (thumb.Bounds.X - Offset.X), 0) };
            if (gone) Rides.Start(thumb, from, new(from.By, .3, Opacity: 0), styles.Row, over: () => _row.Forget(thumb), stays: true);
            else if (was.Copies != thumb.Copies) Rides.Start(thumb, from, SeenAs.Resting, styles.Row, peak: styles.Pop);
            else if (Math.Abs(from.By.X) > .5) Rides.Start(thumb, from, SeenAs.Resting, styles.Row);
        }
        if (tile != null && !before.ContainsKey(tile)) Rides.Start(tile, new(default, reduced ? 1 : .4, Opacity: 0), SeenAs.Resting, styles.Row, peak: reduced ? null : styles.Pop, fresh: true);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        // A card that pops is a little higher than the row for a moment. The row is still cut off at its ends.
        if (e.NameScope.Find<ScrollContentPresenter>("PART_ContentPresenter") is { } window) window.ClipToBounds = false;
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        Clip = new RectangleGeometry(new Rect(finalSize).Inflate(new Thickness(0, 12)));
        return base.ArrangeOverride(finalSize);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = availableSize.Width >= OverlaySurface.Library.MaxWidthIn(0) * .75 ? LargeCard : PhoneCard;
        if (_row.CardWidth != width) { _row.CardWidth = width; _row.InvalidateMeasure(); }
        return base.MeasureOverride(availableSize).WithHeight(_row.CardHeight);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        // A wheel that turns sideways has already scrolled the row.
        if (e.Handled || e.Delta.Y == 0 || Extent.Width <= Viewport.Width) return;
        double x = Offset.X - e.Delta.Y * (_row.CardWidth + Row.Gap);
        Offset = new Vector(Math.Clamp(x, 0, Extent.Width - Viewport.Width), 0);
        e.Handled = true;
    }

    private sealed class Row : Panel
    {
        public const double Gap = 6;
        private readonly TableContext _table;
        private List<(LibraryCard Card, CardThumb Tile)> _tiles = [];
        private int _askPosted;
        public Row(TableContext table) { _table = table; Background = global::Avalonia.Media.Brushes.Transparent; }

        public IReadOnlyList<(LibraryCard Card, CardThumb Tile)> Tiles => _tiles;
        public double CardWidth { get; set; } = PhoneCard;
        public double CardHeight => Math.Round(CardWidth * CardParts.Default.Size.Height / CardParts.Default.Size.Width);

        /// <summary>Cards that are only seen to go, each where it was.</summary>
        public Dictionary<CardThumb, Rect> Going { get; } = [];
        public void Forget(CardThumb gone) { if (Going.Remove(gone)) { gone.Release(); Children.Remove(gone); } }

        /// <param name="stay">Cards that are gone stay until they are forgotten.</param>
        public void Show(IReadOnlyList<(LibraryCard Card, int Copies)> cards, bool stay = false)
        {
            var before = _tiles.ToDictionary(t => t.Card.Key, t => t.Tile, StringComparer.Ordinal);
            _tiles = [.. cards.Select(c => (c.Card, before.Remove(c.Card.Key, out var tile) ? tile : new CardThumb(_table.Artwork, _table.Art, _table.TextScale)))];
            foreach (var gone in before.Values) { if (stay) Going[gone] = gone.Bounds; else { gone.Release(); Children.Remove(gone); } }
            for (int i = 0; i < cards.Count; i++)
            {
                if (_tiles[i].Tile.Parent == null) Children.Add(_tiles[i].Tile);
                _tiles[i].Tile.Copies = cards[i].Copies;
            }
            InvalidateMeasure();
        }

        public (LibraryCard Card, bool Minus)? Hit(Point point)
        {
            foreach (var (card, tile) in _tiles) if (tile.Bounds.Contains(point)) return (card, tile.OnMinus(point - tile.Bounds.Position));
            return null;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var size = new Size(CardWidth, CardHeight);
            foreach (var (card, tile) in _tiles) { tile.Show(card.Card, size); tile.Ask(size); tile.Measure(size); }
            foreach (var (gone, at) in Going) gone.Measure(at.Size);
            return new Size(Math.Max(0, _tiles.Count * (CardWidth + Gap) - Gap), CardHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var (gone, at) in Going) gone.Arrange(at);
            for (int i = 0; i < _tiles.Count; i++) _tiles[i].Tile.Arrange(new Rect(i * (CardWidth + Gap), 0, CardWidth, CardHeight));
            return finalSize;
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _table.Artwork.CapacityChanged += CapacityChanged;
            InvalidateMeasure();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            _table.Artwork.CapacityChanged -= CapacityChanged;
            base.OnDetachedFromVisualTree(e);
            foreach (var (_, tile) in _tiles) tile.Release();
            foreach (var gone in Going.Keys) gone.Release();
        }

        /// <summary>There is room for art again: the cards that were refused it ask once more. This comes from any thread.</summary>
        private void CapacityChanged()
        {
            if (Interlocked.Exchange(ref _askPosted, 1) != 0) return;
            Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref _askPosted, 0); InvalidateMeasure(); }, DispatcherPriority.Background);
        }
    }
}
