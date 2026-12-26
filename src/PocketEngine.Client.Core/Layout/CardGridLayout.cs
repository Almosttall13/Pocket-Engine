namespace PocketEngine.Client.Core;

/// <summary>
/// Where the cards of a scrolling grid are, worked out without a window: as many equal columns as fit, never fewer than three, and the rows a
/// scroll position shows. Only those rows have to be drawn, however long the list is.
/// </summary>
/// <param name="Width">The room across, in dp.</param>
/// <param name="Count">How many cards the list has.</param>
/// <param name="CardAspect">A card's height for a width of 1.</param>
/// <param name="Footer">Room under each card, for what the list says about it.</param>
public sealed record CardGridLayout(double Width, int Count, double CardAspect, double Footer = 0)
{
    public const int MinColumns = 3;
    /// <summary>The space between cards and round the grid.</summary>
    public const double Gap = 8;
    /// <summary>The narrowest a card gets once there are more than <see cref="MinColumns"/>: on a phone, and from the large scale's width on.</summary>
    public const double PhoneCard = 112, LargeCard = 136;

    public int Columns { get; } = Math.Max(MinColumns, (int)((Width - Gap) / ((Width >= OverlaySurface.LargeWidth ? LargeCard : PhoneCard) + Gap)));
    public double CardWidth => Math.Max(1, (Width - Gap) / Columns - Gap);
    public double CardHeight => CardWidth * CardAspect;
    public double CellHeight => CardHeight + Footer;
    public double RowHeight => CellHeight + Gap;
    public int Rows => (Count + Columns - 1) / Columns;
    /// <summary>The whole list's height.</summary>
    public double Height => Rows == 0 ? 0 : Gap + Rows * RowHeight;

    /// <summary>The top left corner of a card's cell; the cell is <see cref="CardWidth"/> by <see cref="CellHeight"/>.</summary>
    public (double X, double Y) At(int index) => (Gap + index % Columns * (CardWidth + Gap), Gap + index / Columns * RowHeight);

    /// <summary>The cards in the rows that a window of <paramref name="height"/> at <paramref name="offset"/> shows, with <paramref name="spare"/> more rows before and after.</summary>
    public (int First, int Count) Shown(double offset, double height, int spare = 0)
    {
        if (Count == 0 || height <= 0) return (0, 0);
        int first = Math.Clamp((int)Math.Floor((offset - Gap) / RowHeight) - spare, 0, Rows - 1);
        int last = Math.Clamp((int)Math.Floor((offset + height - Gap) / RowHeight) + spare, first, Rows - 1);
        return (first * Columns, Math.Min(Count, (last + 1) * Columns) - first * Columns);
    }
}
