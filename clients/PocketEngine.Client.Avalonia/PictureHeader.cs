using System.Buffers.Binary;

namespace PocketEngine.Client.Avalonia;

/// <summary>What a picture file says of itself before anything is decoded.</summary>
/// <param name="Sampled">The decoder can make a smaller picture straight from the file, without the memory for all of it: a JPEG that comes in one pass from top to bottom.</param>
internal readonly record struct PictureHeader(int Width, int Height, bool Sampled)
{
    public long PixelCount => (long)Width * Height;

    /// <summary>Reads the header and goes back to the start. Throws <see cref="InvalidDataException"/> or <see cref="EndOfStreamException"/> for anything but a PNG, JPEG, WebP, GIF or BMP.</summary>
    public static PictureHeader Read(Stream stream)
    {
        Span<byte> header = stackalloc byte[30];
        stream.ReadExactly(header); stream.Position = 0;
        int w, h;
        bool sampled = false;
        if (header[0] == 0xff && header[1] == 0xd8)
        {
            stream.Position = 2; w = h = 0;
            int parts = 0;
            while (stream.Position < stream.Length)
            {
                if (stream.ReadByte() != 0xff) throw new InvalidDataException("Invalid JPEG marker.");
                int marker; do { marker = stream.ReadByte(); } while (marker == 0xff);
                if (marker is 0xd9 or -1) break;
                if (marker is >= 0xd0 and <= 0xd8 or 0x01) continue;
                int length = (stream.ReadByte() << 8) | stream.ReadByte();
                if (length < 2 || stream.Position + length - 2 > stream.Length) throw new InvalidDataException("Invalid JPEG segment.");
                // The picture itself starts here. Several passes, as in a progressive JPEG, keep all of it in memory whatever size is asked for.
                if (marker == 0xda) { sampled &= stream.ReadByte() == parts; break; }
                if (marker is 0xc0 or 0xc1 or 0xc2)
                { stream.ReadByte(); h = (stream.ReadByte() << 8) | stream.ReadByte(); w = (stream.ReadByte() << 8) | stream.ReadByte(); parts = stream.ReadByte(); sampled = marker != 0xc2; stream.Seek(length - 8, SeekOrigin.Current); continue; }
                stream.Seek(length - 2, SeekOrigin.Current);
            }
            stream.Position = 0;
        }
        else if (header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
        { w = BinaryPrimitives.ReadInt32BigEndian(header.Slice(16, 4)); h = BinaryPrimitives.ReadInt32BigEndian(header.Slice(20, 4)); }
        else if (header[..4].SequenceEqual("GIF8"u8))
        { w = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(6, 2)); h = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(8, 2)); }
        else if (header[..2].SequenceEqual("BM"u8))
        {
            // The oldest kind has short sides. A negative height is a picture stored from the top down.
            if (BinaryPrimitives.ReadInt32LittleEndian(header.Slice(14, 4)) == 12)
            { w = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(18, 2)); h = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(20, 2)); }
            else
            { w = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(18, 4)); h = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(22, 4)); h = h == int.MinValue ? 0 : Math.Abs(h); }
        }
        else if (!header[..4].SequenceEqual("RIFF"u8) || !header.Slice(8, 4).SequenceEqual("WEBP"u8)) throw new InvalidDataException("Not a known kind of picture.");
        else if (header.Slice(12, 4).SequenceEqual("VP8X"u8))
        { w = 1 + header[24] + (header[25] << 8) + (header[26] << 16); h = 1 + header[27] + (header[28] << 8) + (header[29] << 16); }
        else if (header.Slice(12, 4).SequenceEqual("VP8 "u8))
        { w = (header[26] | header[27] << 8) & 0x3fff; h = (header[28] | header[29] << 8) & 0x3fff; }
        else if (header.Slice(12, 4).SequenceEqual("VP8L"u8) && header[20] == 0x2f)
        { w = 1 + header[21] + ((header[22] & 0x3f) << 8); h = 1 + (header[22] >> 6) + (header[23] << 2) + ((header[24] & 0xf) << 10); }
        else throw new InvalidDataException("Unsupported WebP header.");
        if (w < 1 || h < 1) throw new InvalidDataException("The picture has no size.");
        return new(w, h, sampled);
    }
}
