using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// A long list of cards inside a <see cref="ScrollViewer"/>. Only the cards in the rows on screen, and one row before and after, exist as
/// controls, and a control whose card scrolls away draws the next one that comes. Where each card is comes from <see cref="CardGridLayout"/>.
/// </summary>
public sealed class CardGrid : Panel
{
    private readonly ArtworkCache _artwork;
    private readonly Func<string, ArtworkSource?> _art;
    private readonly double _textScale;
    private readonly Dictionary<int, CardThumb> _tiles = [];
    private IReadOnlyList<LibraryCard> _cards = [];
    private ScrollViewer? _scroll;
    private (int First, int Count) _range;
    private int _askPosted;

    public CardGrid(ArtworkCache artwork, Func<string, ArtworkSource?> art, double textScale)
    {
        _artwork = artwork; _art = art; _textScale = textScale;
        Name = "card_grid";
        // Taps are taken between the cards too, so that a scroll can start there.
        Background = Brushes.Transparent;
    }

    public CardGridLayout Layout { get; private set; } = new(0, 0, 1);
    public IReadOnlyList<LibraryCard> Cards => _cards;
    /// <summary>For a deck editor: how many copies of a card the deck has. A card it has says so, and has a minus to take one out.</summary>
    public Func<LibraryCard, int>? Copies { get; init; }
    /// <summary>How many cards exist as controls now.</summary>
    public int DrawnCount => _tiles.Count;
    /// <summary>The cards on screen that still lack their art.</summary>
    public int Unfinished
    {
        get
        {
            var (first, count) = _scroll == null ? default : Layout.Shown(_scroll.Offset.Y, _scroll.Viewport.Height);
            int unfinished = 0;
            for (int i = first; i < first + count; i++) if (!_tiles.TryGetValue(i, out var tile) || !tile.Finished) unfinished++;
            return unfinished;
        }
    }
    /// <summary>The cards drawn now whose name did not fit.</summary>
    public IEnumerable<string> NamesCut => _tiles.Values.Where(t => t.NameCut).Select(t => t.Card!.Face!.Name);

    /// <summary>Lists these cards from the top.</summary>
    public void Show(IReadOnlyList<LibraryCard> cards)
    {
        _cards = cards;
        Clear();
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

    /// <summary>The card under a point of the grid, and whether the point is on its minus.</summary>
    public (LibraryCard Card, bool Minus)? Hit(Point point) =>
        At(point) is { } card && _tiles.Values.First(t => t.Bounds.Contains(point)) is { } tile ? (card, tile.OnMinus(point - tile.Bounds.Position)) : null;

    /// <summary>The deck changed: the cards on screen show their copies again.</summary>
    public void CopiesChanged() { foreach (var (index, tile) in _tiles) tile.Copies = Copies?.Invoke(_cards[index]) ?? 0; }

    private void Clear()
    {
        foreach (var tile in _tiles.Values) tile.Release();
        Children.Clear(); _tiles.Clear(); _range = default;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scroll = this.FindAncestorOfType<ScrollViewer>() ?? throw new InvalidOperationException("A card grid scrolls inside a ScrollViewer.");
        _scroll.ScrollChanged += Scrolled;
        _artwork.CapacityChanged += CapacityChanged;
        InvalidateMeasure();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_scroll != null) _scroll.ScrollChanged -= Scrolled;
        _artwork.CapacityChanged -= CapacityChanged;
        _scroll = null;
        base.OnDetachedFromVisualTree(e);
        // The art goes back while the list is not shown. Not now: the children are being detached too.
        Dispatcher.UIThread.Post(() => { if (_scroll == null) Clear(); });
    }

    private void Scrolled(object? sender, ScrollChangedEventArgs e) { if (Range() != _range) InvalidateMeasure(); }

    /// <summary>There is room for art again: the cards that were refused it ask once more. This comes from any thread.</summary>
    private void CapacityChanged()
    {
        if (Interlocked.Exchange(ref _askPosted, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _askPosted, 0);
            if (_scroll != null) foreach (var tile in _tiles.Values) tile.Ask(Cell);
        }, DispatcherPriority.Background);
    }

    private Size Cell => new(Layout.CardWidth, Layout.CellHeight);
    private (int First, int Count) Range() => _scroll == null ? default : Layout.Shown(_scroll.Offset.Y, _scroll.Viewport.Height, spare: 1);

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : 0;
        var paper = CardParts.Default.Size;
        Layout = new(width, _cards.Count, paper.Height / paper.Width);
        _range = Range();
        var (first, end) = (_range.First, _range.First + _range.Count);
        var free = new Stack<CardThumb>();
        foreach (int gone in _tiles.Keys.Where(i => i < first || i >= end).ToArray()) { free.Push(_tiles[gone]); _tiles.Remove(gone); }
        var cell = Cell;
        for (int i = first; i < end; i++)
        {
            if (_tiles.TryGetValue(i, out var there)) { there.Ask(cell); continue; }
            if (!free.TryPop(out var tile)) Children.Add(tile = new CardThumb(_artwork, _art, _textScale));
            _tiles[i] = tile;
            tile.Show(_cards[i].Card, cell); tile.Copies = Copies?.Invoke(_cards[i]) ?? 0;
        }
        foreach (var spare in free) { spare.Release(); Children.Remove(spare); }
        foreach (var tile in _tiles.Values) tile.Measure(cell);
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
}
