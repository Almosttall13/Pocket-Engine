namespace PocketEngine.Client.Core;

/// <summary>The edge or corner of a window that is being dragged, numbered as Windows numbers them in WM_SIZING.</summary>
public enum SizingEdge { Left = 1, Right, Top, TopLeft, TopRight, Bottom, BottomLeft, BottomRight }

/// <summary>
/// The shapes a desktop window may have (Milestone 5 L4): always portrait, between the narrowest and the widest window the table's layout covers
/// (<see cref="TableLayout.MinAspect"/>, <see cref="TableLayout.MaxAspect"/>), and never under 360 × 640. The height is the player's to choose and
/// the width gives way. The host asks here and does the moving.
/// </summary>
public sealed class PortraitWindow(TableLayout layout)
{
    public const double MinWidth = 360, MinHeight = 640;
    /// <summary>A first window is 9:16, where the two table forms meet, takes this share of the screen's height and is at most twice a phone's size.</summary>
    private const double OpeningAspect = 9d / 16, OpeningShare = .85, OpeningMaxHeight = 2 * MinHeight;

    /// <summary>The size a window opens at on a screen with this much room beside its task bar, all in dp.</summary>
    public (double Width, double Height) Opening(double screenWidth, double screenHeight)
    {
        double height = Math.Min(Math.Min(screenHeight * OpeningShare, OpeningMaxHeight), screenWidth * OpeningShare / OpeningAspect);
        height = Math.Max(MinHeight, Math.Floor(height));
        return (Math.Max(MinWidth, Math.Floor(height * OpeningAspect)), height);
    }

    /// <summary>The width nearest to <paramref name="width"/> that a window this high may have.</summary>
    public double WidthFor(double width, double height) => Math.Clamp(width, height * layout.MinAspect, height * layout.MaxAspect);

    /// <summary>
    /// The outline a window gets while its <paramref name="edge"/> is dragged to <paramref name="outline"/>: the height stays where the pointer put
    /// it and the width is held to it. The side that is dragged gives way, the right one when only the top or bottom is dragged.
    /// </summary>
    /// <param name="frameWidth">How much wider the outline is than the table in it, in the outline's units.</param>
    /// <param name="frameHeight">How much higher it is (the title bar and borders).</param>
    public InputRect Sizing(InputRect outline, SizingEdge edge, double frameWidth, double frameHeight)
    {
        double width = Math.Round(WidthFor(outline.Width - frameWidth, outline.Height - frameHeight)) + frameWidth;
        bool left = edge is SizingEdge.Left or SizingEdge.TopLeft or SizingEdge.BottomLeft;
        return outline with { X = left ? outline.Right - width : outline.X, Width = width };
    }
}
