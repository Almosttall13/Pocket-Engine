using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The player's hand: Mini-tier cards fanned along the bottom edge, where the table's <see cref="TableGeometry"/> puts them. They overlap by an
/// amount that follows the hand size and the ruleset's hand limit, with a minimum visible strip per card. Collapsed, only the top of each
/// card shows; expanded (after the first touch hold) the whole card shows. A card under the mouse rises. When the hand holds more cards than
/// the limit planned for, the fan grows wider than its viewport and the scroll viewer around it pans.
/// </summary>
public sealed class HandFan(HandStyle style) : Panel
{
    private readonly HandStyle _style = style;
    private TableGeometry? _geometry;
    private CardTile? _hovered;

    /// <summary>A hand card's height as a multiple of its width.</summary>
    public static double CardAspect { get { var mini = CardTemplates.Default.Tier("mini").Size; return mini.Height / mini.Width; } }

    /// <summary>True when every card shows whole (the first touch hold expands the hand).</summary>
    public bool Expanded { get; set; }

    /// <summary>The table's geometry changed: the fan draws its cards where it says.</summary>
    internal void Follow(TableGeometry geometry)
    {
        if (ReferenceEquals(geometry, _geometry)) return;
        _geometry = geometry; InvalidateMeasure();
    }

    /// <summary>The size of one card as last laid out.</summary>
    public Size CardSize => _geometry is { } geometry ? new(geometry.HandCardWidth, geometry.HandCardHeight) : default;

    /// <summary>The distance between neighbouring cards as last laid out.</summary>
    public double CardStep => _geometry?.HandStep ?? 0;

    /// <summary>
    /// Makes the hand <paramref name="tiles"/>, in order (Milestone 4 B4): tiles already in the fan stay (moved only if the order changed), new ones
    /// are inserted, the rest removed.
    /// </summary>
    public void Reconcile(IReadOnlyList<CardTile> tiles)
    {
        var keep = new HashSet<Control>(tiles);
        foreach (var gone in Children.Where(c => !keep.Contains(c)).ToArray())
        {
            Children.Remove(gone);
            if (ReferenceEquals(gone, _hovered)) _hovered = null;
        }
        for (int index = 0; index < tiles.Count; index++)
        {
            var tile = tiles[index];
            if (index < Children.Count && ReferenceEquals(Children[index], tile)) continue;
            int at = Children.IndexOf(tile);
            if (at >= 0) Children.Move(at, index);
            else
            {
                tile.RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative);
                Children.Insert(index, tile);
            }
        }
        InvalidateMeasure();
    }

    /// <summary>The card the mouse is over rises above its neighbours; null lowers it again. Called by the table's input (hover).</summary>
    public CardTile? Hovered => _hovered;
    public void Hover(CardTile? tile)
    {
        if (ReferenceEquals(tile, _hovered)) return;
        if (_hovered != null) _hovered.ZIndex = 0;
        _hovered = tile;
        if (tile != null) tile.ZIndex = 1;
        InvalidateArrange();
    }

    /// <summary>A point inside the part of <paramref name="tile"/> that no other card covers, in the tile's own coordinates.</summary>
    public Point VisiblePoint(CardTile tile)
    {
        int index = Children.IndexOf(tile);
        var size = CardSize;
        double strip = index == Children.Count - 1 || CardStep <= 0 ? size.Width : Math.Min(size.Width, CardStep);
        double shown = Expanded ? size.Height : size.Height * _style.Peek;
        return new(strip / 2, shown / 2);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(CardSize);
        return _geometry is { } geometry ? new(geometry.HandFan.Width, geometry.HandFan.Height) : default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_geometry is not { } geometry) return finalSize;
        foreach (var child in Children)
        {
            if (child is not CardTile tile || geometry.Find(GeometryIds.HandCard(tile.Card.InstanceId)) is not { } place) continue;
            double lift = ReferenceEquals(child, _hovered) ? place.Bounds.Height * _style.Raise : 0;
            child.RenderTransform = new RotateTransform(place.Angle);
            child.Arrange(new Rect(place.Bounds.X - geometry.HandFan.X, place.Bounds.Y - geometry.HandFan.Y - lift, place.Bounds.Width, place.Bounds.Height));
        }
        return finalSize;
    }
}

/// <summary>
/// The opponent's hand: card backs fanned from the top edge, built from the public count only. The backs hang above the zone and only
/// their lower part shows. The table's <see cref="TableGeometry"/> places them.
/// </summary>
public sealed class OpponentHandFan : Panel
{
    private TableGeometry? _geometry;

    /// <summary>A card back's height as a multiple of its width.</summary>
    public static double BackAspect { get { var back = CardTemplates.Default.Tier("back").Size; return back.Height / back.Width; } }

    public OpponentHandFan(int count, string label, double textScale)
    {
        ClipToBounds = true;
        Count = count;
        // Backs carry no identity. Past a few dozen the fan is a solid strip, so more backs would add nothing.
        for (int i = 0; i < Drawn(count); i++)
        {
            var face = CardFace.Back(textScale);
            face.RenderTransformOrigin = new RelativePoint(0.5, 0, RelativeUnit.Relative);
            face.IsHitTestVisible = false;
            Children.Add(face);
        }
        AutomationProperties.SetName(this, label);
        ToolTip.SetTip(this, label);
    }

    /// <summary>How many backs are drawn for a hand of <paramref name="count"/>.</summary>
    public static int Drawn(int count) => Math.Min(count, 40);

    /// <summary>The public hand count this fan was built from.</summary>
    public int Count { get; }

    /// <summary>The table's geometry changed: the backs are drawn where it says.</summary>
    internal void Follow(TableGeometry geometry)
    {
        if (ReferenceEquals(geometry, _geometry)) return;
        _geometry = geometry; InvalidateMeasure();
    }

    private Placement? Back(int index) => _geometry?.Find(GeometryIds.OpponentBack(index));

    protected override Size MeasureOverride(Size availableSize)
    {
        for (int i = 0; i < Children.Count; i++)
            if (Back(i) is { } back) Children[i].Measure(new Size(back.Bounds.Width, back.Bounds.Height));
        return availableSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (int i = 0; i < Children.Count; i++)
        {
            if (Back(i) is not { } back || _geometry is not { } geometry) continue;
            Children[i].RenderTransform = new RotateTransform(back.Angle);
            Children[i].Arrange(new Rect(back.Bounds.X - geometry.OpponentHand.X, back.Bounds.Y - geometry.OpponentHand.Y, back.Bounds.Width, back.Bounds.Height));
        }
        return finalSize;
    }
}
