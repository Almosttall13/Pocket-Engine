namespace PocketEngine.Client.DeckCodes;

/// <summary>Where a code's modules are in the image: module (i, j) has its centre at ToImage(i, j), and a flat code seen at an angle keeps its perspective.</summary>
internal sealed class PerspectiveFrame
{
    // x = (h0·i + h1·j + h2) / (h6·i + h7·j + h8), y = (h3·i + h4·j + h5) / the same.
    private readonly double[] _h;
    private readonly double[] _inverse;

    private PerspectiveFrame(double[] h)
    {
        _h = h;
        _inverse =
        [
            h[4] * h[8] - h[5] * h[7], h[2] * h[7] - h[1] * h[8], h[1] * h[5] - h[2] * h[4],
            h[5] * h[6] - h[3] * h[8], h[0] * h[8] - h[2] * h[6], h[2] * h[3] - h[0] * h[5],
            h[3] * h[7] - h[4] * h[6], h[1] * h[6] - h[0] * h[7], h[0] * h[4] - h[1] * h[3],
        ];
    }

    /// <summary>
    /// The frame that puts the three finder marks' centres (modules (3, 3), (n - 4, 3) and (3, n - 4)) where they are in the image, when the right
    /// mark is `right` times and the lower one `down` times as far from the camera as the first.
    /// </summary>
    public static PerspectiveFrame FromMarks((double X, double Y) topLeft, (double X, double Y) topRight, (double X, double Y) bottomLeft, int n, double right, double down)
    {
        double span = n - 7, g = (right - 1) / span, h = (down - 1) / span;
        double ux = (topRight.X * right - topLeft.X) / span, uy = (topRight.Y * right - topLeft.Y) / span;
        double vx = (bottomLeft.X * down - topLeft.X) / span, vy = (bottomLeft.Y * down - topLeft.Y) / span;
        return new PerspectiveFrame([ux, vx, topLeft.X - 3 * (ux + vx), uy, vy, topLeft.Y - 3 * (uy + vy), g, h, 1 - 3 * (g + h)]);
    }

    public (double X, double Y) ToImage(double i, double j) => Apply(_h, i, j);
    public (double I, double J) ToModule(double x, double y) => Apply(_inverse, x, y);

    /// <summary>The same frame with its modules counted from (di, dj).</summary>
    public PerspectiveFrame Shifted(double di, double dj) => new(
    [
        _h[0], _h[1], _h[2] + di * _h[0] + dj * _h[1],
        _h[3], _h[4], _h[5] + di * _h[3] + dj * _h[4],
        _h[6], _h[7], _h[8] + di * _h[6] + dj * _h[7],
    ]);

    /// <summary>The least-squares perspective through module and image positions, or null when they do not fix one.</summary>
    public static PerspectiveFrame? Fit(List<(double I, double J, double X, double Y)> pairs, int n)
    {
        // Centred and scaled to about ±1, so that the normal equations stay well conditioned.
        double cx = pairs.Average(p => p.X), cy = pairs.Average(p => p.Y), half = n / 2.0;
        double scale = pairs.Max(p => Math.Max(Math.Abs(p.X - cx), Math.Abs(p.Y - cy)));
        if (scale <= 0) return null;
        var m = new double[8, 9];
        Span<double> row = stackalloc double[9];
        foreach (var pair in pairs)
        {
            double i = (pair.I - half) / half, j = (pair.J - half) / half, x = (pair.X - cx) / scale, y = (pair.Y - cy) / scale;
            Add(row, [i, j, 1, 0, 0, 0, -i * x, -j * x, x]);
            Add(row, [0, 0, 0, i, j, 1, -i * y, -j * y, y]);
        }
        for (int c = 0; c < 8; c++)
        {
            int pivot = c;
            for (int r = c + 1; r < 8; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c])) pivot = r;
            if (Math.Abs(m[pivot, c]) < 1e-9) return null;
            for (int k = 0; k < 9; k++) (m[c, k], m[pivot, k]) = (m[pivot, k], m[c, k]);
            for (int r = 0; r < 8; r++)
            {
                if (r == c) continue;
                double f = m[r, c] / m[c, c];
                for (int k = c; k < 9; k++) m[r, k] -= f * m[c, k];
            }
        }
        var s = new double[9];
        for (int k = 0; k < 8; k++) s[k] = m[k, 8] / m[k, k];
        s[8] = 1;
        // Undo the scaling: modules on the right, image on the left.
        var h = new double[9];
        for (int r = 0; r < 3; r++)
        {
            h[3 * r] = s[3 * r] / half;
            h[3 * r + 1] = s[3 * r + 1] / half;
            h[3 * r + 2] = s[3 * r + 2] - s[3 * r] - s[3 * r + 1];
        }
        for (int c = 0; c < 3; c++)
        {
            h[c] = h[c] * scale + h[6 + c] * cx;
            h[3 + c] = h[3 + c] * scale + h[6 + c] * cy;
        }
        return new PerspectiveFrame(h);

        void Add(Span<double> copy, ReadOnlySpan<double> values)
        {
            values.CopyTo(copy);
            for (int a = 0; a < 8; a++) for (int b = 0; b < 9; b++) m[a, b] += copy[a] * copy[b];
        }
    }

    private static (double, double) Apply(double[] h, double a, double b)
    {
        double w = h[6] * a + h[7] * b + h[8];
        return ((h[0] * a + h[1] * b + h[2]) / w, (h[3] * a + h[4] * b + h[5]) / w);
    }
}
