using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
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

    public DeckStrip(TableContext table, Action<LibraryCard, bool> tapped, Action<LibraryCard> held)
    {
        Name = "deck_strip";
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
        _row.Show(cards);
        if (changed != null) Dispatcher.UIThread.Post(() => Cards.FirstOrDefault(c => c.Card.Key == changed).Tile?.BringIntoView(), DispatcherPriority.Loaded);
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

        public void Show(IReadOnlyList<(LibraryCard Card, int Copies)> cards)
        {
            var before = _tiles.ToDictionary(t => t.Card.Key, t => t.Tile, StringComparer.Ordinal);
            _tiles = [.. cards.Select(c => (c.Card, before.Remove(c.Card.Key, out var tile) ? tile : new CardThumb(_table.Artwork, _table.Art, _table.TextScale)))];
            foreach (var gone in before.Values) { gone.Release(); Children.Remove(gone); }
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
            return new Size(Math.Max(0, _tiles.Count * (CardWidth + Gap) - Gap), CardHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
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
        }

        /// <summary>There is room for art again: the cards that were refused it ask once more. This comes from any thread.</summary>
        private void CapacityChanged()
        {
            if (Interlocked.Exchange(ref _askPosted, 1) != 0) return;
            Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref _askPosted, 0); InvalidateMeasure(); }, DispatcherPriority.Background);
        }
    }
}
