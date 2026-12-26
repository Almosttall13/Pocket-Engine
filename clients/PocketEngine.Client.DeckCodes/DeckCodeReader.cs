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
    public static DeckCodeRead Read(byte[] gray, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gray.Length, width * height);
        if (DottedCodeReader.Read(gray, width, height, out var stage) is { } dotted) return new DeckCodeRead(DeckCodeStage.Read, dotted, Dotted: true);
        var source = new PlanarYUVLuminanceSource(gray, width, height, 0, 0, width, height, false);
        var plain = new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(source)));
        return plain?.Text is { } text ? new DeckCodeRead(DeckCodeStage.Read, text) : new DeckCodeRead(stage);
    }
}
