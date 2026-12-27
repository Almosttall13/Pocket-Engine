using ZXing.Common;
using ZXing.QrCode.Internal;

namespace PocketEngine.Client.DeckCodes;

/// <summary>
/// Reads the deck codes the game draws: separate dots, rounded finder marks and an icon in the centre, which ordinary scanners miss.
/// Follows tools/deck-codes/import-deck.mjs, and fits a perspective grid so that a screen filmed at an angle reads too.
/// </summary>
internal static class DottedCodeReader
{
    private sealed class Part
    {
        public int Area, MinX = int.MaxValue, MinY = int.MaxValue, MaxX, MaxY;
        public long SumX, SumY;
        public double X => (double)SumX / Area;
        public double Y => (double)SumY / Area;
        public int Width => MaxX - MinX + 1;
        public int Height => MaxY - MinY + 1;
    }

    /// <summary>A finder mark: the centre of its inner block, and its whole width in pixels, from the block's area, which turning does not change.</summary>
    private readonly record struct Mark(double X, double Y, double Size);
    private readonly record struct Trio(double Score, Mark TopLeft, Mark TopRight, Mark BottomLeft);

    /// <param name="until">The stopwatch's time after which nothing more is tried.</param>
    public static string? Read(ReadOnlySpan<byte> gray, int width, int height, long until, out DeckCodeStage stage)
    {
        stage = DeckCodeStage.NoMarks;
        var integral = Integral(gray, width, height);
        // A wide window keeps the finder marks solid; the narrow one parts dots that blur has joined.
        int side = Math.Min(width, height);
        foreach (int radius in (int[])[Math.Max(8, side / 16), Math.Max(6, side / 40)])
        {
            var parts = Components(Dark(gray, integral, width, height, radius), width, height);
            foreach (var trio in Trios(Marks(parts)))
            {
                stage = DeckCodeStage.NotDecoded;
                var dots = Dots(integral, width, height, trio);
                foreach (int n in Sizes(trio))
                {
                    if (System.Diagnostics.Stopwatch.GetTimestamp() > until) return null;
                    var frame = Refine(trio, dots, n);
                    if (Decode(Sample(gray, width, height, frame, n)) is { } text) { stage = DeckCodeStage.Read; return text; }
                }
            }
        }
        return null;
    }

    private static long[] Integral(ReadOnlySpan<byte> gray, int width, int height)
    {
        var sums = new long[(width + 1) * (height + 1)];
        for (int y = 0; y < height; y++)
        {
            long row = 0;
            for (int x = 0; x < width; x++)
            {
                row += gray[y * width + x];
                sums[(y + 1) * (width + 1) + x + 1] = sums[y * (width + 1) + x + 1] + row;
            }
        }
        return sums;
    }

    /// <summary>Dark where a pixel is below the mean around it by a margin: copes with the blue gradient, glare and the screen's edge.</summary>
    private static bool[] Dark(ReadOnlySpan<byte> gray, long[] sums, int width, int height, int radius)
    {
        const int margin = 10;
        var dark = new bool[width * height];
        for (int y = 0; y < height; y++)
        {
            int top = Math.Max(0, y - radius) * (width + 1), rows = Math.Min(height, y + radius + 1) - Math.Max(0, y - radius);
            int bottom = Math.Min(height, y + radius + 1) * (width + 1);
            for (int x = 0; x < width; x++)
            {
                int left = Math.Max(0, x - radius), right = Math.Min(width, x + radius + 1);
                long total = sums[bottom + right] - sums[top + right] - sums[bottom + left] + sums[top + left];
                dark[y * width + x] = (gray[y * width + x] + margin) * (long)(rows * (right - left)) < total;
            }
        }
        return dark;
    }

    private static List<Part> Components(bool[] dark, int width, int height)
    {
        var seen = new bool[dark.Length];
        var found = new List<Part>();
        var stack = new Stack<int>();
        for (int start = 0; start < dark.Length; start++)
        {
            if (!dark[start] || seen[start]) continue;
            var part = new Part();
            Visit(start);
            while (stack.TryPop(out int p))
            {
                int x = p % width, y = p / width;
                part.Area++; part.SumX += x; part.SumY += y;
                part.MinX = Math.Min(part.MinX, x); part.MaxX = Math.Max(part.MaxX, x);
                part.MinY = Math.Min(part.MinY, y); part.MaxY = Math.Max(part.MaxY, y);
                if (x > 0) Visit(p - 1);
                if (x < width - 1) Visit(p + 1);
                if (y > 0) Visit(p - width);
                if (y < height - 1) Visit(p + width);
            }
            if (part.Area > 1) found.Add(part);
        }
        return found;

        void Visit(int p)
        {
            if (!dark[p] || seen[p]) return;
            seen[p] = true;
            stack.Push(p);
        }
    }

    /// <summary>A finder mark is a hollow, squarish ring whose centre holds a solid block about 3/7 of its width.</summary>
    private static List<Mark> Marks(List<Part> parts)
    {
        var blocks = parts.Where(p => p.Area >= 9 && Squarish(p, 1.9) && p.Area > 0.45 * p.Width * p.Height).ToList();
        var marks = new List<Mark>();
        foreach (var ring in parts)
        {
            if (ring.Width < 14 || ring.Height < 14 || !Squarish(ring, 1.9) || ring.Area > 0.75 * ring.Width * ring.Height) continue;
            double x = ring.MinX + ring.Width / 2.0, y = ring.MinY + ring.Height / 2.0;
            var block = blocks.Find(b => b != ring && Math.Abs(b.X - x) < ring.Width * 0.12 && Math.Abs(b.Y - y) < ring.Height * 0.12 &&
                (double)b.Width / ring.Width is > 0.25 and < 0.6);
            if (block != null) marks.Add(new Mark(block.X, block.Y, Math.Sqrt(block.Area) * 7 / 3));
        }
        return marks;
    }

    private static bool Squarish(Part part, double limit) => part.Width < part.Height * limit && part.Height < part.Width * limit;

    /// <summary>Threes of similar marks that could be a code's corners seen at up to about 40 degrees, the squarest first.</summary>
    private static IEnumerable<Trio> Trios(List<Mark> marks)
    {
        const int most = 12;
        if (marks.Count > most) marks = marks.OrderByDescending(m => m.Size).Take(most).ToList();
        var trios = new List<Trio>();
        for (int c = 0; c < marks.Count; c++)
            for (int a = 0; a < marks.Count; a++)
                for (int b = a + 1; b < marks.Count; b++)
                {
                    if (a == c || b == c) continue;
                    Mark corner = marks[c], p = marks[a], q = marks[b];
                    double large = Math.Max(corner.Size, Math.Max(p.Size, q.Size)), small = Math.Min(corner.Size, Math.Min(p.Size, q.Size));
                    if (large > small * 1.7) continue;
                    double ux = p.X - corner.X, uy = p.Y - corner.Y, vx = q.X - corner.X, vy = q.Y - corner.Y;
                    double u = Math.Sqrt(ux * ux + uy * uy), v = Math.Sqrt(vx * vx + vy * vy);
                    if (Math.Min(u, v) < large * 1.8) continue;
                    double score = Math.Abs(u - v) / Math.Max(u, v) + Math.Abs(ux * vx + uy * vy) / (u * v);
                    if (score > 0.8) continue;
                    // Image y points down, so top right to bottom left turns clockwise.
                    trios.Add(ux * vy - uy * vx > 0 ? new Trio(score, corner, p, q) : new Trio(score, corner, q, p));
                }
        return trios.OrderBy(t => t.Score).Take(3);
    }

    /// <summary>QR sizes (modules along a side) near the one the marks suggest, the nearest first. A wrong size never decodes.</summary>
    private static IEnumerable<int> Sizes(Trio trio)
    {
        double across = Distance(trio.TopLeft, trio.TopRight), down = Distance(trio.TopLeft, trio.BottomLeft);
        double estimate = (across + down) / 2 / ((trio.TopLeft.Size + trio.TopRight.Size + trio.BottomLeft.Size) / 3 / 7) + 7;
        return Enumerable.Range(0, 20).Select(v => 21 + 4 * v).Where(n => Math.Abs(n - estimate) <= Math.Max(4, estimate * 0.2))
            .OrderBy(n => Math.Abs(n - estimate));
    }

    private static double Distance(Mark a, Mark b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>
    /// The data dots: the darkest points of the smoothed image, at least about a module apart. Unlike connected shapes, these stay apart when blur
    /// joins neighbouring dots and stay whole when noise or a screen's stripes break one up.
    /// </summary>
    private static List<(double X, double Y)> Dots(long[] sums, int width, int height, Trio trio)
    {
        double module = (trio.TopLeft.Size + trio.TopRight.Size + trio.BottomLeft.Size) / 21;
        int small = Math.Max(1, (int)Math.Round(module * 0.3)), wide = Math.Max(3, (int)Math.Round(module * 2.5)), apart = Math.Max(1, (int)Math.Round(module * 0.4));
        // The code's area: the marks and the corner opposite the first one, with room for perspective.
        double fourthX = trio.TopRight.X + trio.BottomLeft.X - trio.TopLeft.X, fourthY = trio.TopRight.Y + trio.BottomLeft.Y - trio.TopLeft.Y;
        double span = Math.Max(Distance(trio.TopLeft, trio.TopRight), Distance(trio.TopLeft, trio.BottomLeft)), room = span * 0.3;
        double[] xs = [trio.TopLeft.X, trio.TopRight.X, trio.BottomLeft.X, fourthX], ys = [trio.TopLeft.Y, trio.TopRight.Y, trio.BottomLeft.Y, fourthY];
        int left = Math.Max(wide, (int)(xs.Min() - room)), right = Math.Min(width - 1 - wide, (int)(xs.Max() + room));
        int top = Math.Max(wide, (int)(ys.Min() - room)), bottom = Math.Min(height - 1 - wide, (int)(ys.Max() + room));
        int columns = right - left + 1, rows = bottom - top + 1;
        if (columns < 3 || rows < 3) return [];
        // Smoothed twice: a single box has flat and ragged minima.
        var once = new long[(columns + 1) * (rows + 1)];
        for (int y = 0; y < rows; y++)
        {
            long row = 0;
            for (int x = 0; x < columns; x++)
            {
                row += Box(left + x, top + y, small);
                once[(y + 1) * (columns + 1) + x + 1] = once[y * (columns + 1) + x + 1] + row;
            }
        }
        double area = Math.Pow(2 * small + 1, 4), wideArea = (2 * wide + 1) * (2 * wide + 1);
        var smooth = new float[columns * rows];
        Array.Fill(smooth, 255);
        for (int y = small; y < rows - small; y++)
            for (int x = small; x < columns - small; x++)
            {
                int x0 = x - small, x1 = x + small + 1, y0 = (y - small) * (columns + 1), y1 = (y + small + 1) * (columns + 1);
                smooth[y * columns + x] = (float)((once[y1 + x1] - once[y0 + x1] - once[y1 + x0] + once[y0 + x0]) / area);
            }
        var dots = new List<(double, double)>();
        int edge = small + apart;
        for (int y = edge; y < rows - edge; y++)
            for (int x = edge; x < columns - edge; x++)
            {
                float here = smooth[y * columns + x];
                if (here > smooth[y * columns + x - 1] || here >= smooth[y * columns + x + 1] ||
                    here > smooth[(y - 1) * columns + x] || here >= smooth[(y + 1) * columns + x]) continue;
                if (here + 3 > Box(left + x, top + y, wide) / wideArea || !Lowest(x, y, here)) continue;
                dots.Add((left + x + Vertex(smooth[y * columns + x - 1], here, smooth[y * columns + x + 1]),
                    top + y + Vertex(smooth[(y - 1) * columns + x], here, smooth[(y + 1) * columns + x])));
            }
        return dots;

        long Box(int x, int y, int radius)
        {
            int y0 = (y - radius) * (width + 1), y1 = (y + radius + 1) * (width + 1), x0 = x - radius, x1 = x + radius + 1;
            return sums[y1 + x1] - sums[y0 + x1] - sums[y1 + x0] + sums[y0 + x0];
        }

        bool Lowest(int x, int y, float here)
        {
            for (int dy = -apart; dy <= apart; dy++)
                for (int dx = -apart; dx <= apart; dx++)
                    if (smooth[(y + dy) * columns + x + dx] < here) return false;
            return true;
        }

        static double Vertex(double before, double here, double after)
        {
            double bend = before + after - 2 * here;
            return bend > 0 ? (before - after) / (2 * bend) : 0;
        }
    }

    /// <summary>
    /// Finds the perspective from the dots. The three marks leave only two numbers open, how much nearer or farther the right and the lower edges
    /// are, and the right pair is the one that puts the dots a whole number of modules apart. The grid is then fitted to the dots, because the
    /// game draws its marks slightly off it.
    /// </summary>
    private static PerspectiveFrame Refine(Trio trio, List<(double X, double Y)> dots, int n)
    {
        PerspectiveFrame Marks(double right, double down) => PerspectiveFrame.FromMarks((trio.TopLeft.X, trio.TopLeft.Y),
            (trio.TopRight.X, trio.TopRight.Y), (trio.BottomLeft.X, trio.BottomLeft.Y), n, right, down);
        if (dots.Count < 60) return Marks(1, 1);
        var some = dots.Where((_, k) => k % Math.Max(1, dots.Count / 120) == 0).ToList();
        double bestRight = 1, bestDown = 1, best = -1;
        void Search(double centreRight, double centreDown, int steps, double step, List<(double X, double Y)> sample)
        {
            best = -1;
            for (int a = -steps; a <= steps; a++)
                for (int b = -steps; b <= steps; b++)
                {
                    double right = centreRight * Math.Exp(a * step), down = centreDown * Math.Exp(b * step);
                    double score = Agreement(Marks(right, down), sample, n).Score;
                    if (score > best) { best = score; bestRight = right; bestDown = down; }
                }
        }
        Search(1, 1, 22, 0.02, some);
        Search(bestRight, bestDown, 4, 0.005, dots);
        var frame = Marks(bestRight, bestDown);
        var (_, di, dj) = Agreement(frame, dots, n);
        frame = frame.Shifted(di, dj);
        var pairs = new List<(double I, double J, double X, double Y)>(dots.Count);
        for (int round = 0; round < 4; round++)
        {
            pairs.Clear();
            foreach (var (x, y) in dots)
            {
                var (i, j) = frame.ToModule(x, y);
                double ri = Math.Round(i), rj = Math.Round(j);
                if (ri < 0 || rj < 0 || ri >= n || rj >= n || (i - ri) * (i - ri) + (j - rj) * (j - rj) > 0.09) continue;
                pairs.Add((ri, rj, x, y));
            }
            if (pairs.Count < 60 || PerspectiveFrame.Fit(pairs, n) is not { } better) return frame;
            frame = better;
        }
        return frame;
    }

    // One turn and a quarter of sines: the search asks for a few hundred thousand, which took most of a read on the phone.
    private const int Turn = 1024;
    private static readonly double[] Sines = Enumerable.Range(0, Turn * 5 / 4).Select(k => Math.Sin(2 * Math.PI * (k + 0.5) / Turn)).ToArray();

    /// <summary>How well the dots sit a whole number of modules apart (0 to 2), and their common distance from whole modules.</summary>
    private static (double Score, double I, double J) Agreement(PerspectiveFrame frame, List<(double X, double Y)> dots, int n)
    {
        double sinI = 0, cosI = 0, sinJ = 0, cosJ = 0;
        int count = 0;
        foreach (var (x, y) in dots)
        {
            var (i, j) = frame.ToModule(x, y);
            if (!(i > -1 && j > -1 && i < n && j < n)) continue;
            // i and j are above -1 here, so adding 1 makes the cast round down.
            int turnI = (int)((i + 1) * Turn) & (Turn - 1), turnJ = (int)((j + 1) * Turn) & (Turn - 1);
            sinI += Sines[turnI]; cosI += Sines[turnI + Turn / 4]; sinJ += Sines[turnJ]; cosJ += Sines[turnJ + Turn / 4];
            count++;
        }
        // Dots left outside the code count against the frame, or a frame that holds only a few would win.
        double score = count == 0 ? 0 : (Math.Sqrt(sinI * sinI + cosI * cosI) + Math.Sqrt(sinJ * sinJ + cosJ * cosJ)) / dots.Count;
        return (score, Math.Atan2(sinI, cosI) / (2 * Math.PI), Math.Atan2(sinJ, cosJ) / (2 * Math.PI));
    }

    /// <summary>Each module against the mean of the modules around it, so a shadow or a gradient across the code does not matter.</summary>
    private static bool[,] Sample(ReadOnlySpan<byte> gray, int width, int height, PerspectiveFrame frame, int n)
    {
        var levels = new double[n, n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                double sum = 0;
                int count = 0;
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        var (px, py) = frame.ToImage(i + di * 0.18, j + dj * 0.18);
                        int x = (int)Math.Round(px), y = (int)Math.Round(py);
                        if (x < 0 || y < 0 || x >= width || y >= height) continue;
                        sum += gray[y * width + x];
                        count++;
                    }
                levels[j, i] = count > 0 ? sum / count : 255;
            }
        var modules = new bool[n, n];
        const int reach = 4;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                double low = 255, high = 0;
                for (int y = Math.Max(0, j - reach); y <= Math.Min(n - 1, j + reach); y++)
                    for (int x = Math.Max(0, i - reach); x <= Math.Min(n - 1, i + reach); x++)
                    { low = Math.Min(low, levels[y, x]); high = Math.Max(high, levels[y, x]); }
                modules[j, i] = levels[j, i] < (low + high) / 2;
            }
        return modules;
    }

    /// <summary>The finder and timing patterns are fixed structure, not deck data, and the game's rounded marks do not sample cleanly: they are redrawn.</summary>
    public static string? Decode(bool[,] modules)
    {
        int n = modules.GetLength(0);
        var bits = new BitMatrix(n);
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) bits[i, j] = modules[j, i];
        foreach (var (left, top) in ((int, int)[])[(0, 0), (n - 7, 0), (0, n - 7)])
            for (int dy = -1; dy <= 7; dy++)
                for (int dx = -1; dx <= 7; dx++)
                {
                    int x = left + dx, y = top + dy;
                    if (x < 0 || y < 0 || x >= n || y >= n) continue;
                    int ring = Math.Max(Math.Abs(dx - 3), Math.Abs(dy - 3));
                    bits[x, y] = ring is 3 or <= 1;
                }
        for (int i = 8; i < n - 8; i++) bits[6, i] = bits[i, 6] = i % 2 == 0;
        return DeckCodeReader.Decoded(() => new Decoder().decode(bits, null)?.Text);
    }
}
