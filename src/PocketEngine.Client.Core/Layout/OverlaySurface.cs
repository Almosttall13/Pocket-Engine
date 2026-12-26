using System.Collections.Immutable;

namespace PocketEngine.Client.Core;

/// <summary>Where an overlay surface sits across or down the window: at one edge, in the middle, or filling it.</summary>
public enum SurfaceAlign { Start, Centre, End, Stretch }

/// <summary>
/// The room a surface over the table may take: a margin to the window's edges, the widest it gets on a phone, and where it sits when its content needs
/// less than that. How tall a surface is within it depends on its content.
/// </summary>
public sealed record OverlaySurface(string Id, double Margin, double MinWidth, double MaxWidth, SurfaceAlign Horizontal, SurfaceAlign Vertical)
{
    /// <summary>The Battle Log, match status and Settings.</summary>
    public static readonly OverlaySurface Drawer = new("overlay:drawer", 10, 0, 440, SurfaceAlign.Stretch, SurfaceAlign.Stretch);
    /// <summary>The menu and Concede's confirmation: a sheet over the board's lower left, by the menu button.</summary>
    public static readonly OverlaySurface Menu = new("overlay:menu", 10, 260, 320, SurfaceAlign.Start, SurfaceAlign.End);
    /// <summary>New match: a sheet from the bottom edge.</summary>
    public static readonly OverlaySurface NewMatch = new("overlay:new-match", 10, 0, 440, SurfaceAlign.Stretch, SurfaceAlign.End);
    /// <summary>The card browser: a screen of its own, as large as the window up to a tablet's.</summary>
    public static readonly OverlaySurface Library = new("overlay:library", 0, 0, 800, SurfaceAlign.Stretch, SurfaceAlign.Stretch);
    /// <summary>The offer chooser.</summary>
    public static readonly OverlaySurface Offers = new("overlay:offers", 8, 0, 440, SurfaceAlign.Stretch, SurfaceAlign.Centre);
    /// <summary>Revealed cards or a discard pile.</summary>
    public static readonly OverlaySurface Cards = new("overlay:cards", 10, 0, 440, SurfaceAlign.Stretch, SurfaceAlign.Centre);
    /// <summary>The finished match's result.</summary>
    public static readonly OverlaySurface Result = new("overlay:result", 10, 0, 440, SurfaceAlign.Stretch, SurfaceAlign.Centre);
    /// <summary>An inspected card with its notes. It may sit anywhere in this room: the Active enlarges where it is.</summary>
    public static readonly OverlaySurface Inspection = new("overlay:inspection", 8, 0, double.PositiveInfinity, SurfaceAlign.Centre, SurfaceAlign.Centre);

    public static ImmutableArray<OverlaySurface> All { get; } = [Drawer, Menu, NewMatch, Library, Offers, Cards, Result, Inspection];

    /// <summary>The widest a Full card is drawn, in inspection and in previews.</summary>
    public const double FullCardMaxWidth = 420;

    /// <summary>The widest the surface gets in a window this wide: <see cref="MaxWidth"/> up to the large scale's 600 dp, then with the window up to 1.4 times that.</summary>
    public double MaxWidthIn(double width) => MaxWidth * Math.Clamp(width / LargeWidth, 1, 1.4);
    internal const double LargeWidth = 600;

    /// <summary>The most room the surface may take in a window of this size.</summary>
    public InputRect Within(double width, double height)
    {
        double room = Math.Max(0, width - 2 * Margin), wide = Math.Min(room, MaxWidthIn(width));
        double x = Horizontal switch { SurfaceAlign.Start => Margin, SurfaceAlign.End => Margin + room - wide, _ => Margin + (room - wide) / 2 };
        return new(x, Margin, wide, Math.Max(0, height - 2 * Margin));
    }
}
