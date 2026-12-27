using Avalonia.Media.Imaging;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.DeckCodes;

namespace PocketEngine.Client.Smoke;

/// <summary>Every deck code picture in the repository (the SVGs aside, which Avalonia does not draw) reads as a deck, straight and as a camera would see it at an angle.</summary>
internal static class DeckCodeChecks
{
    public static void Run()
    {
        string folder = Folder();
        var files = Directory.GetFiles(folder).Where(f => !f.EndsWith(".svg", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        if (files.Count < 23) throw new InvalidOperationException($"Only {files.Count} deck code pictures found in {folder}.");
        int dotted = 0;
        foreach (string file in files)
        {
            var (gray, width, height) = Load(file);
            var straight = DeckCodeReader.Read(gray, width, height);
            if (straight.Text is not { } text || DeckCode.Parse(text) == null)
                throw new InvalidOperationException($"{Path.GetFileName(file)} does not read as a deck ({straight.Stage}).");
            if (straight.Dotted) dotted++;
            const int side = 1080;
            foreach (var (yaw, roll) in ((double, double)[])[(25, 5), (-30, 100)])
                if (DeckCodeReader.Read(Tilted(gray, width, height, side, yaw, roll), side, side).Text != text)
                    throw new InvalidOperationException($"{Path.GetFileName(file)} does not read turned {roll} degrees and seen at {yaw}.");
        }
        // As the app opens them, the SVGs too.
        var all = Directory.GetFiles(folder).Order(StringComparer.Ordinal).ToList();
        foreach (string file in all)
        {
            using var picture = File.OpenRead(file);
            if (DeckCodeHost.ReadAsync(picture).GetAwaiter().GetResult() is not { } text || DeckCode.Parse(text) == null)
                throw new InvalidOperationException($"The app does not read {Path.GetFileName(file)}.");
        }
        foreach (string junk in (string[])["", "not a picture", "<svg></svg>"])
        {
            using var picture = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(junk));
            if (DeckCodeHost.ReadAsync(picture).GetAwaiter().GetResult() != null) throw new InvalidOperationException("A file that is no picture has a code.");
        }
        // Whole codes whose contents make no text. The library throws on them, which ended the game during a scan (Moto G Power, 2026-12-27).
        foreach (string packed in (string[])["f9M/6At2Vd0uqNtFdYOS4F/1B1gAXPO8NzB4AbYLjSGUlwH62J+sCJJ6XXG8ayF1DdAg5/2nMgE=", "f8g/aAp2ed0up9uFdYOm4F/1B9gA8NCIBCWRmXAXD5nPrAFG0V9NCJoJXR+mS1B2oYEgDvjHvgE="])
        {
            var bits = Convert.FromBase64String(packed);
            var modules = new bool[21, 21];
            for (int k = 0; k < 441; k++) modules[k / 21, k % 21] = (bits[k / 8] >> k % 8 & 1) != 0;
            using var picture = new MemoryStream(DeckCodeWriter.Png(modules, 16));
            if (DeckCodeHost.ReadAsync(picture).GetAwaiter().GetResult() != null) throw new InvalidOperationException("A code without text has one.");
        }
        if (DeckCodeReader.Read(new byte[400 * 400], 400, 400).Stage != DeckCodeStage.NoMarks) throw new InvalidOperationException("A blank picture has a code.");
        Console.WriteLine($"Deck codes: all {all.Count} pictures in the repository read as decks, {files.Count} of them also at two angles; {dotted} by the dotted-code reader.");
    }

    /// <summary>The pictures of codes in the repository.</summary>
    public static string Folder() => Path.Combine(ProjectRoot(), "data", "images", "deck-codes");

    private static string ProjectRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "PocketEngine.sln"))) return folder.FullName;
        throw new InvalidOperationException("PocketEngine.sln was not found above the smoke harness.");
    }

    private static (byte[] Gray, int Width, int Height) Load(string file)
    {
        using var bitmap = new Bitmap(file);
        return DeckCodeHost.Gray(bitmap);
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
