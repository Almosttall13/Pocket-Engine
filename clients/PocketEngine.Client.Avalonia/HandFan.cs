using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// How a hand fans out, from the "hand" block of Assets/Layout/table.json. Widths are fractions of the hand's reference width (the
/// stage width on a phone); <see cref="Step"/> and <see cref="MinStrip"/> are fractions of one card's width; heights are fractions of
/// one card's height.
/// </summary>
/// <param name="Span">How much of the reference width the fan may cover.</param>
/// <param name="CardWidth">Card width while the hand is collapsed.</param>
/// <param name="ExpandedWidth">Card width once the first touch hold has expanded the hand.</param>
/// <param name="Step">The distance between neighbouring cards when the fan has room: below 1, so cards always overlap a little.</param>
/// <param name="MinStrip">The smallest strip of a card that stays visible. A full hand (the ruleset's hand limit) fits the span at this strip.</param>
/// <param name="FallbackLimit">The hand limit to plan for when the ruleset has none.</param>
/// <param name="Peek">How much of a collapsed card shows above the bottom edge.</param>
/// <param name="Lap">How much of a card's height the hand reaches up over the stage's bottom edge, so raising the hand leaves the board its size.</param>
/// <param name="Tilt">Degrees each card turns per place away from the middle.</param>
/// <param name="MaxTilt">The most any card turns.</param>
/// <param name="Arc">How far the outermost cards drop below the middle one.</param>
/// <param name="Raise">How far a card under the mouse rises.</param>
/// <param name="MaxSpanPerHeight">The reference width never exceeds this share of the window height, so a wide window gets a phone-sized hand.</param>
/// <param name="BackPeek">How much of each opponent card back shows below the top edge.</param>
public sealed record HandStyle(double Span, double CardWidth, double ExpandedWidth, double Step, double MinStrip, int FallbackLimit, double Peek, double Lap,
    double Tilt, double MaxTilt, double Arc, double Raise, double MaxSpanPerHeight, double BackPeek)
{
    /// <summary>Used when table.json has no "hand" block.</summary>
    public static HandStyle Default { get; } = new(0.92, 0.16, 0.22, 0.62, 0.22, 10, 0.92, 0.18, 3, 8, 0.05, 0.12, 0.6, 0.62);

    /// <summary>Card width for a fan of up to <paramref name="limit"/> cards across <paramref name="span"/>: the preferred width, or
    /// narrower when a full hand would otherwise show less than <see cref="MinStrip"/> of each card.</summary>
    public double FitWidth(double preferred, double span, int limit) => Math.Min(preferred, span / (1 + (Math.Max(1, limit) - 1) * MinStrip));

    /// <summary>The distance between neighbouring cards for <paramref name="count"/> cards of <paramref name="width"/> across <paramref name="span"/>.</summary>
    public double StepFor(int count, double width, double span, bool floor = true)
    {
        if (count <= 1) return 0;
        double step = Math.Min(width * Step, (span - width) / (count - 1));
        return floor ? Math.Max(step, width * MinStrip) : Math.Max(0, step);
    }

    /// <summary>Turn (degrees) and drop (fraction of card height) of card <paramref name="index"/> of <paramref name="count"/>.</summary>
    public (double Angle, double Drop) Pose(int index, int count)
    {
        double middle = (count - 1) / 2d;
        double place = index - middle;
        double t = middle < 1 ? 0 : place / middle;
        return (Math.Clamp(place * Tilt, -MaxTilt, MaxTilt), Arc * t * t);
    }
}

/// <summary>
/// The player's hand: Mini-tier cards fanned along the bottom edge, overlapping by an amount computed from the hand size and the
/// ruleset's hand limit, with a minimum visible strip per card. Collapsed, only the top of each card shows; expanded (after the first
/// touch hold) the whole card shows. A card under the mouse rises. When the hand holds more cards than the limit planned for, the fan
/// grows wider than its viewport and the scroll viewer around it pans.
/// </summary>
public sealed class HandFan : Panel
{
    private readonly HandStyle _style;
    private readonly double _aspect;
    private int _limit;
    private bool _expanded;
    private double _viewport, _referenceHeight;
    private CardTile? _hovered;
    private double _width, _step;
    /// <summary>Room above the cards for a raised card and the availability ring.</summary>
    private const double RingPad = 6;

    public HandFan(HandStyle style, int limit)
    {
        _style = style; _limit = limit;
        var mini = CardTemplates.Default.Tier("mini").Size;
        _aspect = mini.Height / mini.Width;
        Background = Brushes.Transparent;
    }

    /// <summary>True when every card shows whole (the first touch hold expands the hand).</summary>
    public bool Expanded
    {
        get => _expanded;
        set { if (_expanded == value) return; _expanded = value; InvalidateMeasure(); }
    }

    /// <summary>The width the hand is laid out against, and the window height that caps it on wide windows.</summary>
    public void SetReference(double viewport, double height)
    {
        if (viewport == _viewport && height == _referenceHeight) return;
        _viewport = viewport; _referenceHeight = height; InvalidateMeasure();
    }

    /// <summary>The size of one card as last laid out.</summary>
    public Size CardSize => new(_width, _width * _aspect);

    /// <summary>How far the hand reaches up over the stage's bottom edge, from the collapsed card's height.</summary>
    public double Lap
    {
        get
        {
            double reference = ReferenceWidth(double.PositiveInfinity);
            return _style.FitWidth(reference * _style.CardWidth, reference * _style.Span, _limit) * _aspect * _style.Lap;
        }
    }

    /// <summary>The distance between neighbouring cards as last laid out.</summary>
    public double CardStep => _step;

    public void Add(CardTile tile)
    {
        tile.RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative);
        Children.Add(tile);
    }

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
        double strip = index == Children.Count - 1 || _step <= 0 ? size.Width : Math.Min(size.Width, _step);
        double shown = _expanded ? size.Height : size.Height * _style.Peek;
        return new(strip / 2, shown / 2);
    }

    private double ReferenceWidth(double available)
    {
        double width = _viewport > 0 ? _viewport : double.IsFinite(available) ? available : 360;
        if (_referenceHeight > 0) width = Math.Min(width, _referenceHeight * _style.MaxSpanPerHeight);
        return width;
    }

    private double Headroom(double height) => height * _style.Raise + RingPad;

    protected override Size MeasureOverride(Size availableSize)
    {
        double reference = ReferenceWidth(availableSize.Width), span = reference * _style.Span;
        _width = _style.FitWidth(reference * (_expanded ? _style.ExpandedWidth : _style.CardWidth), span, _limit);
        double height = _width * _aspect;
        int count = Children.Count;
        _step = _style.StepFor(count, _width, span);
        foreach (var child in Children) child.Measure(new Size(_width, height));
        double total = count == 0 ? 0 : _width + (count - 1) * _step;
        double shown = _expanded ? height * (1 + _style.Arc) : height * _style.Peek;
        return new(total + 2 * RingPad, Headroom(height) + shown);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = CardSize;
        int count = Children.Count;
        double total = count == 0 ? 0 : size.Width + (count - 1) * _step;
        double left = Math.Max(RingPad, (finalSize.Width - total) / 2), top = Headroom(size.Height);
        for (int i = 0; i < count; i++)
        {
            var child = Children[i];
            var (angle, drop) = _style.Pose(i, count);
            double lift = ReferenceEquals(child, _hovered) ? size.Height * _style.Raise : 0;
            child.RenderTransform = new RotateTransform(angle);
            child.Arrange(new Rect(left + i * _step, top + drop * size.Height - lift, size.Width, size.Height));
        }
        return finalSize;
    }
}

/// <summary>
/// The opponent's hand: card backs fanned from the top edge, built from the public count only. The backs hang above the zone and only
/// their lower part shows; the overlap follows the same rule as the player's hand, squeezed further when the count passes the limit.
/// </summary>
public sealed class OpponentHandFan : Panel
{
    private readonly HandStyle _style;
    private readonly double _aspect;
    private readonly int _limit;

    public OpponentHandFan(HandStyle style, int count, int limit, string label, double textScale)
    {
        _style = style; _limit = limit;
        var back = CardTemplates.Default.Tier("back").Size;
        _aspect = back.Height / back.Width;
        ClipToBounds = true;
        Count = count;
        // Backs carry no identity. Past a few dozen the fan is a solid strip, so more backs would add nothing.
        for (int i = 0; i < Math.Min(count, 40); i++)
        {
            var face = CardFace.Back(textScale);
            face.RenderTransformOrigin = new RelativePoint(0.5, 0, RelativeUnit.Relative);
            face.IsHitTestVisible = false;
            Children.Add(face);
        }
        AutomationProperties.SetName(this, label);
        ToolTip.SetTip(this, label);
    }

    /// <summary>The public hand count this fan was built from.</summary>
    public int Count { get; }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : 100;
        double height = double.IsFinite(availableSize.Height) ? availableSize.Height : 30;
        var card = Card(width, height);
        foreach (var child in Children) child.Measure(card);
        return new(width, height);
    }

    private Size Card(double width, double height)
    {
        double cardHeight = height / _style.BackPeek;
        double cardWidth = _style.FitWidth(cardHeight / _aspect, width, _limit);
        return new(cardWidth, cardWidth * _aspect);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var card = Card(finalSize.Width, finalSize.Height);
        int count = Children.Count;
        // Never wider than the zone: past the limit the backs squeeze below the minimum strip rather than spill over other zones.
        double step = Math.Min(_style.StepFor(count, card.Width, finalSize.Width), _style.StepFor(count, card.Width, finalSize.Width, floor: false));
        double total = count == 0 ? 0 : card.Width + (count - 1) * step;
        double left = (finalSize.Width - total) / 2;
        for (int i = 0; i < count; i++)
        {
            var child = Children[i];
            var (angle, drop) = _style.Pose(i, count);
            // Turned about the top edge, the mirror of the player's fan: the outer backs rise towards the opponent.
            child.RenderTransform = new RotateTransform(-angle);
            child.Arrange(new Rect(left + i * step, finalSize.Height - card.Height - drop * card.Height, card.Width, card.Height));
        }
        return finalSize;
    }
}
