using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using PocketEngine.Client.DeckCodes;

namespace PocketEngine.Client.Smoke;

/// <summary>Every deck code picture in the repository (the SVGs aside, which Avalonia does not draw) reads as a deck, straight and as a camera would see it at an angle.</summary>
internal static class DeckCodeChecks
{
    public static void Run()
    {
        string folder = Path.Combine(ProjectRoot(), "data", "images", "deck-codes");
        var files = Directory.GetFiles(folder).Where(f => !f.EndsWith(".svg", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        if (files.Count < 23) throw new InvalidOperationException($"Only {files.Count} deck code pictures found in {folder}.");
        int dotted = 0;
        foreach (string file in files)
        {
            var (gray, width, height) = Load(file);
            var straight = DeckCodeReader.Read(gray, width, height);
            if (straight.Text is not { } text || !DeckCodePayload.TryParse(text, out _))
                throw new InvalidOperationException($"{Path.GetFileName(file)} does not read as a deck ({straight.Stage}).");
            if (straight.Dotted) dotted++;
            const int side = 1080;
            foreach (var (yaw, roll) in ((double, double)[])[(25, 5), (-30, 100)])
                if (DeckCodeReader.Read(Tilted(gray, width, height, side, yaw, roll), side, side).Text != text)
                    throw new InvalidOperationException($"{Path.GetFileName(file)} does not read turned {roll} degrees and seen at {yaw}.");
        }
        if (DeckCodeReader.Read(new byte[400 * 400], 400, 400).Stage != DeckCodeStage.NoMarks) throw new InvalidOperationException("A blank picture has a code.");
        if (DeckCodePayload.TryParse("https://example.com", out _) || DeckCodePayload.TryParse("", out _)) throw new InvalidOperationException("Text that is no deck parses as one.");
        Console.WriteLine($"Deck codes: {files.Count} pictures read as decks, straight and at two angles; {dotted} by the dotted-code reader.");
    }

    private static string ProjectRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "PocketEngine.sln"))) return folder.FullName;
        throw new InvalidOperationException("PocketEngine.sln was not found above the smoke harness.");
    }

    private static (byte[] Gray, int Width, int Height) Load(string file)
    {
        using var bitmap = new Bitmap(file);
        int width = bitmap.PixelSize.Width, height = bitmap.PixelSize.Height;
        bool redFirst = bitmap.Format == PixelFormat.Rgba8888;
        var pixels = new byte[width * height * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), handle.AddrOfPinnedObject(), pixels.Length, width * 4); }
        finally { handle.Free(); }
        var gray = new byte[width * height];
        for (int p = 0; p < gray.Length; p++)
        {
            int first = pixels[p * 4], green = pixels[p * 4 + 1], third = pixels[p * 4 + 2];
            gray[p] = (byte)(((redFirst ? first : third) * 77 + green * 150 + (redFirst ? third : first) * 29) >> 8);
        }
        return (gray, width, height);
    }

    /// <summary>The picture 700 pixels wide in a dark frame, turned and then seen from the side, by looking up each pixel of the frame.</summary>
    private static byte[] Tilted(byte[] gray, int width, int height, int side, double yaw, double roll)
    {
        const double distance = 1400;
        double scale = 700.0 / Math.Max(width, height);
        var (sinYaw, cosYaw) = Math.SinCos(yaw * Math.PI / 180);
        var (sinRoll, cosRoll) = Math.SinCos(roll * Math.PI / 180);
        var frame = new byte[side * side];
        for (int py = 0; py < side; py++)
            for (int px = 0; px < side; px++)
            {
                // The point of the tilted plane (u, v) that lands on this pixel: px = d·u·cos / (d - u·sin), py = d·v / (d - u·sin).
                double sx = px - side / 2.0, sy = py - side / 2.0;
                double u = sx * distance / (distance * cosYaw + sx * sinYaw), v = sy * (distance - u * sinYaw) / distance;
                double x = (u * cosRoll + v * sinRoll) / scale + width / 2.0, y = (v * cosRoll - u * sinRoll) / scale + height / 2.0;
                int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
                if (x0 < 0 || y0 < 0 || x0 >= width - 1 || y0 >= height - 1) { frame[py * side + px] = 60; continue; }
                double fx = x - x0, fy = y - y0;
                int at = y0 * width + x0;
                frame[py * side + px] = (byte)((gray[at] * (1 - fx) + gray[at + 1] * fx) * (1 - fy) + (gray[at + width] * (1 - fx) + gray[at + width + 1] * fx) * fy);
            }
        return frame;
    }
}
