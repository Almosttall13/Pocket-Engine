namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The sizes a drawn surface takes from the stage's width (Milestone 5 L4): the slots, candidates, card and answers of an open choice and the
/// opening's slots. Whoever draws one adds how it is sized; it is sized at once, and again whenever the table is measured at another width, so
/// an open choice follows a window as it is resized with nothing drawn again.
/// </summary>
internal sealed class StageFit(TableContext table)
{
    /// <summary>
    /// What is drawn is never sized for less. Android measures a reopened app's table 1 dp wide before it has its size, and what is left of
    /// that after the margins is no width at all.
    /// </summary>
    private const double Narrowest = 160;
    private readonly List<Action<double>> _sizes = [];
    /// <summary>The width everything here is sized for.</summary>
    private double _width;

    /// <summary>What was sized is no longer drawn.</summary>
    public void Clear() => _sizes.Clear();

    /// <summary>Sizes something with <paramref name="size"/>, given the stage's width now and each time it changes.</summary>
    public void Add(Action<double> size)
    {
        if (_sizes.Count == 0) _width = Math.Max(Narrowest, table.Table.StageWidth);
        _sizes.Add(size); size(_width);
    }

    /// <summary>The table is being measured with a stage this wide.</summary>
    public void Follow(double width)
    {
        width = Math.Max(Narrowest, width);
        if (width == _width) return;
        _width = width;
        foreach (var size in _sizes) size(width);
    }
}
