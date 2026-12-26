using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>How a <see cref="CardGrid"/> draws its cards. Milestone 8 B3's phone trial chooses one; the others then go.</summary>
public enum CardGridStyle
{
    /// <summary>The small simple card: its type's colour, the name and the art.</summary>
    Simple,
    /// <summary>The printed card, made as its row comes into view.</summary>
    Printed,
    /// <summary>The simple card while the list moves, and the printed one in its place once the list rests.</summary>
    PrintedAtRest,
}

/// <summary>
/// A long list of cards inside a <see cref="ScrollViewer"/>. Only the cards in the rows on screen, and one row before and after, exist as
/// controls: a card that scrolls away gives up its art and its printed picture. Where each card is comes from <see cref="CardGridLayout"/>.
/// </summary>
public sealed class CardGrid : Panel
{
    /// <summary>How long the list has to be still before printed cards are made.</summary>
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(120);
    private readonly ArtworkCache _artwork;
    private readonly Func<string, ArtworkSource?> _art;
    private readonly bool _spanish;
    private readonly double _textScale;
    private readonly Dictionary<int, Tile> _tiles = [];
    private readonly DispatcherTimer _still;
    private IReadOnlyList<LibraryCard> _cards = [];
    private ScrollViewer? _scroll;
    private (int First, int Count) _range;

    public CardGrid(ArtworkCache artwork, Func<string, ArtworkSource?> art, bool spanish, double textScale, CardGridStyle style)
    {
        _artwork = artwork; _art = art; _spanish = spanish; _textScale = textScale; Style = style;
        Name = "card_grid";
        // Taps are taken between the cards too, so that a scroll can start there.
        Background = global::Avalonia.Media.Brushes.Transparent;
        _still = new DispatcherTimer(Rest, DispatcherPriority.Background, (_, _) => PrintNext());
        _still.Stop();
    }

    public CardGridStyle Style { get; }
    public CardGridLayout Layout { get; private set; } = new(0, 0, 1);
    public IReadOnlyList<LibraryCard> Cards => _cards;
    /// <summary>How many cards exist as controls now.</summary>
    public int DrawnCount => _tiles.Count;
    /// <summary>The cards on screen that still lack what they will show: their art or, where the style has one, the printed card.</summary>
    public int Unfinished
    {
        get
        {
            var (first, count) = Visible();
            return Enumerable.Range(first, count).Count(i => !_tiles.TryGetValue(i, out var tile) || !tile.Finished(Style));
        }
    }

    /// <summary>Lists these cards from the top.</summary>
    public void Show(IReadOnlyList<LibraryCard> cards)
    {
        _cards = cards;
        Children.Clear(); _tiles.Clear(); _range = default;
        if (_scroll != null) _scroll.Offset = default;
        InvalidateMeasure();
    }

    /// <summary>The card under a point of the grid, or null.</summary>
    public LibraryCard? At(Point point)
    {
        foreach (var (index, tile) in _tiles)
            if (tile.Bounds.Contains(point)) return _cards[index];
        return null;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scroll = this.FindAncestorOfType<ScrollViewer>() ?? throw new InvalidOperationException("A card grid scrolls inside a ScrollViewer.");
        _scroll.ScrollChanged += Scrolled;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_scroll != null) _scroll.ScrollChanged -= Scrolled;
        _scroll = null; _still.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private void Scrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (Range() != _range) InvalidateMeasure();
        Restart();
    }

    private (int First, int Count) Visible() => _scroll == null ? (0, 0) : Layout.Shown(_scroll.Offset.Y, _scroll.Viewport.Height);
    private (int First, int Count) Range() => _scroll == null ? (0, 0) : Layout.Shown(_scroll.Offset.Y, _scroll.Viewport.Height, spare: 1);

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : 0;
        var paper = CardParts.Default.Size;
        Layout = new(width, _cards.Count, paper.Height / paper.Width);
        _range = Range();
        foreach (int gone in _tiles.Keys.Where(i => i < _range.First || i >= _range.First + _range.Count).ToArray())
        {
            Children.Remove(_tiles[gone]); _tiles.Remove(gone);
        }
        for (int i = _range.First; i < _range.First + _range.Count; i++)
        {
            if (_tiles.ContainsKey(i)) continue;
            var tile = new Tile(this, _cards[i].Card);
            _tiles[i] = tile; Children.Add(tile);
        }
        var cell = new Size(Layout.CardWidth, Layout.CellHeight);
        foreach (var tile in _tiles.Values) tile.Measure(cell);
        Restart();
        return new Size(width, Layout.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (index, tile) in _tiles)
        {
            var (x, y) = Layout.At(index);
            tile.Arrange(new Rect(x, y, Layout.CardWidth, Layout.CellHeight));
        }
        // The first layout knows no viewport yet, and a resize changes it.
        if (Range() != _range) Dispatcher.UIThread.Post(InvalidateMeasure, DispatcherPriority.Loaded);
        return finalSize;
    }

    // ----- The printed card in place of the simple one, once the list rests -----

    private void Restart()
    {
        _still.Stop();
        if (Style == CardGridStyle.PrintedAtRest && _scroll != null) { _still.Interval = Rest; _still.Start(); }
    }

    /// <summary>One card at a time, from the top of the screen, with a turn of the UI thread between them, so that a finger put down meanwhile is served first.</summary>
    private void PrintNext()
    {
        _still.Stop();
        var (first, count) = Visible();
        if (Enumerable.Range(first, count).Select(i => _tiles.GetValueOrDefault(i)).FirstOrDefault(t => t is { Printed: false }) is not { } next) return;
        next.Print();
        _still.Interval = TimeSpan.FromMilliseconds(1); _still.Start();
    }

    private sealed class Tile : Panel
    {
        private readonly CardGrid _grid;
        private readonly CardPresentation _card;
        private CardFace _face;
        public Tile(CardGrid grid, CardPresentation card)
        {
            _grid = grid; _card = card;
            Name = "library_card";
            global::Avalonia.Automation.AutomationProperties.SetName(this, card.Face?.Name ?? card.Name);
            double pixels = grid.Layout.CardWidth * (TopLevel.GetTopLevel(grid)?.RenderScaling ?? 1);
            var art = grid._art(card.ArtworkKey);
            bool printed = PrintedCards.Prints(card) && (grid.Style == CardGridStyle.Printed
                || grid.Style == CardGridStyle.PrintedAtRest && PrintedCards.Holds(card, grid._spanish, PrintedCards.Bucket(pixels), PrintedCards.Artist(art)));
            Children.Add(_face = Face(printed));
        }
        public bool Printed => _face.IsPrinted || !PrintedCards.Prints(_card);
        public bool Finished(CardGridStyle style) => (_face.Artwork?.IsSettled ?? true) && (style == CardGridStyle.Simple || Printed);
        private CardFace Face(bool printed) => new(_card, printed ? "full" : "mini", _grid._spanish, _grid._textScale, _grid._artwork, _grid._art(_card.ArtworkKey), () => true, ArtworkPriority.Hand);
        /// <summary>The printed card over the simple one, which goes once the printed one has its art, so nothing flashes.</summary>
        public void Print()
        {
            var simple = _face; _face = Face(printed: true);
            Children.Add(_face);
            if (_face.Artwork is { } art) art.ResultChanged += Settled; else Children.Remove(simple);
            void Settled()
            {
                if (!art.IsSettled) return;
                art.ResultChanged -= Settled;
                // Not inside the art's own notice, which can come while the tile is laid out.
                Dispatcher.UIThread.Post(() => Children.Remove(simple));
            }
        }
    }
}
