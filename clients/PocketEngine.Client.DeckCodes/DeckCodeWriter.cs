using ZXing;
using ZXing.QrCode.Internal;

namespace PocketEngine.Client.DeckCodes;

/// <summary>Makes the QR code of a deck's text, of the same size and error correction as the ones the game shares.</summary>
public static class DeckCodeWriter
{
    /// <summary>The empty modules a QR code needs around it.</summary>
    public const int QuietZone = 4;
    // The game's codes are version 9 (53 x 53) with the highest error correction, which holds the longest deck: 88 characters of 98.
    private const int GameVersion = 9;

    /// <summary>The code's modules, true where dark, by row and column and without the quiet zone.</summary>
    public static bool[,] Modules(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        var matrix = Encoder.encode(text, ErrorCorrectionLevel.H, new Dictionary<EncodeHintType, object> { [EncodeHintType.QR_VERSION] = GameVersion }).Matrix;
        var modules = new bool[matrix.Height, matrix.Width];
        for (int y = 0; y < matrix.Height; y++) for (int x = 0; x < matrix.Width; x++) modules[y, x] = matrix[x, y] == 1;
        return modules;
    }
}
