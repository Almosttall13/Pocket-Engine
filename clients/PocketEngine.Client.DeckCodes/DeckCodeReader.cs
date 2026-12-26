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

/// <param name="Text">The code's text. It is not yet known to be a deck: DeckCodePayload.TryParse says.</param>
/// <param name="Dotted">Read by the reader for the game's dotted codes, not as an ordinary QR code.</param>
public readonly record struct DeckCodeRead(DeckCodeStage Stage, string? Text = null, bool Dotted = false);

/// <summary>Reads one QR code from a greyscale image (one byte a pixel, rows without padding): the game's dotted deck codes and ordinary ones.</summary>
public static class DeckCodeReader
{
    // Images with a shorter side of at least this are read at half size first: four times less work, and a camera's code still has dots of 5 pixels or more.
    private const int HalvedFrom = 900;

    /// <param name="quick">For most frames of a camera: a large image in which half size shows no code is not searched again at full size, which
    /// takes most of the time and finds only small or distant codes. Leave some frames thorough.</param>
    public static DeckCodeRead Read(byte[] gray, int width, int height, bool quick = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gray.Length, width * height);
        if (Math.Min(width, height) >= HalvedFrom)
        {
            var half = ReadAt(Halved(gray, width, height), width / 2, height / 2);
            if (half.Stage == DeckCodeStage.Read || (quick && half.Stage == DeckCodeStage.NoMarks)) return half;
        }
        return ReadAt(gray, width, height);
    }

    private static DeckCodeRead ReadAt(byte[] gray, int width, int height)
    {
        if (DottedCodeReader.Read(gray, width, height, out var stage) is { } dotted) return new DeckCodeRead(DeckCodeStage.Read, dotted, Dotted: true);
        var source = new PlanarYUVLuminanceSource(gray, width, height, 0, 0, width, height, false);
        var plain = new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(source)));
        return plain?.Text is { } text ? new DeckCodeRead(DeckCodeStage.Read, text) : new DeckCodeRead(stage);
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
