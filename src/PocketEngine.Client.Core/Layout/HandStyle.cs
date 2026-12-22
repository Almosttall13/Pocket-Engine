namespace PocketEngine.Client.Core;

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
    /// <summary>Room in dp around the fan for a raised card and the availability ring.</summary>
    public const double RingPad = 6;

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

    /// <summary>How far the outermost of <paramref name="count"/> cards reaches past its own rectangle once it is turned about its bottom middle.</summary>
    public double Lean(int count, double width, double height)
    {
        double angle = Math.Abs(Pose(0, Math.Max(1, count)).Angle) * Math.PI / 180;
        return Math.Max(0, height * Math.Sin(angle) - width / 2 * (1 - Math.Cos(angle)));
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
