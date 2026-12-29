using System.Buffers.Binary;
using System.IO.Compression;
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
        return Read(Encoder.encode(text, ErrorCorrectionLevel.H, new Dictionary<EncodeHintType, object> { [EncodeHintType.QR_VERSION] = GameVersion }).Matrix);
    }

    /// <summary>The modules of an ordinary code, as few as the text needs, so that each is large on a small screen.</summary>
    public static bool[,] SmallModules(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        return Read(Encoder.encode(text, ErrorCorrectionLevel.M).Matrix);
    }

    private static bool[,] Read(ByteMatrix matrix)
    {
        var modules = new bool[matrix.Height, matrix.Width];
        for (int y = 0; y < matrix.Height; y++) for (int x = 0; x < matrix.Width; x++) modules[y, x] = matrix[x, y] == 1;
        return modules;
    }

    /// <summary>A PNG file of a code, black on white with its quiet zone, <paramref name="scale"/> pixels to a module.</summary>
    public static byte[] Png(bool[,] modules, int scale)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentOutOfRangeException.ThrowIfLessThan(scale, 1);
        int height = (modules.GetLength(0) + 2 * QuietZone) * scale, width = (modules.GetLength(1) + 2 * QuietZone) * scale;
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            // Each row is a filter byte (none) and one byte of gray a pixel.
            var row = new byte[1 + width];
            for (int y = 0; y < height; y++)
            {
                int j = y / scale - QuietZone;
                for (int x = 0; x < width; x++)
                {
                    int i = x / scale - QuietZone;
                    row[1 + x] = j >= 0 && i >= 0 && j < modules.GetLength(0) && i < modules.GetLength(1) && modules[j, i] ? (byte)0 : (byte)255;
                }
                zip.Write(row);
            }
        }
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bits a pixel; the rest is 0: gray, deflate, the standard filters, not interlaced
        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(file, "IHDR"u8, header);
        Chunk(file, "IDAT"u8, packed.ToArray());
        Chunk(file, "IEND"u8, []);
        return file.ToArray();
    }

    private static void Chunk(MemoryStream file, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        file.Write(number); file.Write(type); file.Write(data);
        uint crc = Crc(Crc(uint.MaxValue, type), data) ^ uint.MaxValue;
        BinaryPrimitives.WriteUInt32BigEndian(number, crc);
        file.Write(number);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
        }
        return crc;
    }
}
