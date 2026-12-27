using System.Globalization;
using System.Text.RegularExpressions;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace PocketEngine.Client.DeckCodes;

/// <summary>How far a read got.</summary>
public enum DeckCodeStage
{
    /// <summary>No code in sight.</summary>
    NoMarks,
    /// <summary>The corner marks of a code were found, but not its contents: blurred, too small or partly covered.</summary>
    NotDecoded,
    Read,
}

/// <param name="Text">The code's text. It is not yet known to be a deck: the caller finds out.</param>
/// <param name="Dotted">Read by the reader for the game's dotted codes, not as an ordinary QR code.</param>
public readonly record struct DeckCodeRead(DeckCodeStage Stage, string? Text = null, bool Dotted = false);

/// <summary>Reads one QR code from a greyscale image (one byte a pixel, rows without padding): the game's dotted deck codes and ordinary ones.</summary>
public static partial class DeckCodeReader
{
    // Images with a shorter side of at least this are read at half size first: four times less work, and a camera's code still has dots of 5 pixels or more.
    private const int HalvedFrom = 900;

    /// <param name="quick">For most frames of a camera: a large image is searched at half size only. Full size takes most of the time, and finds little more: codes that are
    /// small, distant or seen at a steep angle. Leave some frames thorough.</param>
    /// <param name="limit">For a camera's thorough frames: the search for a dotted code gives up after this long, so that a cluttered picture does not hold up the next.</param>
    public static DeckCodeRead Read(byte[] gray, int width, int height, bool quick = false, TimeSpan? limit = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gray.Length, width * height);
        long until = limit is { } most ? System.Diagnostics.Stopwatch.GetTimestamp() + (long)(most.TotalSeconds * System.Diagnostics.Stopwatch.Frequency) : long.MaxValue;
        if (Math.Min(width, height) >= HalvedFrom)
        {
            var half = ReadAt(Halved(gray, width, height), width / 2, height / 2, until);
            if (half.Stage == DeckCodeStage.Read || quick) return half;
        }
        return ReadAt(gray, width, height, until);
    }

    /// <summary>
    /// Reads a dotted code saved as an SVG (the kind in data/images/deck-codes): its modules are circles on a 61 x 61 field with four modules of quiet space, so they are
    /// taken from the text. Null for any other drawing.
    /// </summary>
    public static string? ReadSvg(string svg)
    {
        const int size = 53;
        const double first = 4.5;
        if (!SvgField().IsMatch(svg)) return null;
        var modules = new bool[size, size];
        int dots = 0;
        foreach (Match circle in SvgCircle().Matches(svg))
        {
            if (Number(circle.Value, "r") is not 0.35 || Number(circle.Value, "cx") is not { } x || Number(circle.Value, "cy") is not { } y) continue;
            (x, y) = (x - first, y - first);
            if (x != Math.Floor(x) || y != Math.Floor(y) || x is < 0 or >= size || y is < 0 or >= size) return null;
            modules[(int)y, (int)x] = true;
            dots++;
        }
        return dots < 500 ? null : DottedCodeReader.Decode(modules);

        static double? Number(string tag, string name) =>
            Regex.Match(tag, "\\s" + name + "\\s*=\\s*[\"']([^\"']*)[\"']") is { Success: true } found
            && double.TryParse(found.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;
    }

    [GeneratedRegex("<svg\\b[^>]*\\sviewBox\\s*=\\s*[\"']0 0 61 61[\"']", RegexOptions.IgnoreCase)]
    private static partial Regex SvgField();
    [GeneratedRegex("<circle\\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex SvgCircle();

    private static DeckCodeRead ReadAt(byte[] gray, int width, int height, long until)
    {
        if (DottedCodeReader.Read(gray, width, height, until, out var stage) is { } dotted) return new DeckCodeRead(DeckCodeStage.Read, dotted, Dotted: true);
        var source = new PlanarYUVLuminanceSource(gray, width, height, 0, 0, width, height, false);
        string? plain = Decoded(() => new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(source)))?.Text);
        return plain is { } text ? new DeckCodeRead(DeckCodeStage.Read, text) : new DeckCodeRead(stage);
    }

    /// <summary>
    /// The library's answer, or null. A code that is whole but whose contents make no text, as a misread grid can be, it answers with one of these exceptions.
    /// </summary>
    internal static string? Decoded(Func<string?> decode)
    {
        try { return decode(); }
        catch (Exception error) when (error is NullReferenceException or ReaderException or System.FormatException) { return null; }
    }

    private static byte[] Halved(byte[] gray, int width, int height)
    {
        int columns = width / 2, rows = height / 2;
        var half = new byte[columns * rows];
        for (int y = 0; y < rows; y++)
        {
            int above = 2 * y * width, below = above + width, at = y * columns;
            for (int x = 0; x < columns; x++)
                half[at + x] = (byte)((gray[above + 2 * x] + gray[above + 2 * x + 1] + gray[below + 2 * x] + gray[below + 2 * x + 1] + 2) >> 2);
        }
        return half;
    }
}
