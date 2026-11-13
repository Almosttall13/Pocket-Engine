namespace PocketEngine.Simulation;

/// <summary>Wins, losses and draws with the score they give (a draw is half a win) and its 95% Wilson interval: how much to trust it.</summary>
public sealed record Tally(int Games, int Wins, int Losses, int Draws, double Score, double Low, double High)
{
    public static Tally Of(int wins, int losses, int draws)
    {
        int n = wins + losses + draws;
        if (n == 0) return new Tally(0, 0, 0, 0, double.NaN, 0, 1);
        double score = (wins + draws / 2.0) / n;
        var (lo, hi) = Stats.Wilson(score, n);
        return new Tally(n, wins, losses, draws, score, lo, hi);
    }

    /// <summary>From per-game scores in {0, 0.5, 1}.</summary>
    public static Tally OfScores(IEnumerable<double> scores)
    {
        int w = 0, l = 0, d = 0;
        foreach (var s in scores) { if (s >= 1) w++; else if (s <= 0) l++; else d++; }
        return Of(w, l, d);
    }
}

/// <summary>Small statistics, written out so the repository needs no packages and the numbers are the same on every platform.</summary>
public static class Stats
{
    /// <summary>The 95% Wilson interval of a proportion `p` over `n` trials (the arena's formula: the score of a run with draws is treated as a proportion).</summary>
    public static (double Low, double High) Wilson(double p, int n, double z = 1.96)
    {
        if (n <= 0) return (0, 1);
        double z2 = z * z, centre = (p + z2 / (2.0 * n)) / (1 + z2 / n), half = z * Math.Sqrt(p * (1 - p) / n + z2 / (4.0 * n * n)) / (1 + z2 / n);
        return (centre - half, centre + half);
    }

    public static double Mean(IReadOnlyList<double> xs) => xs.Count == 0 ? double.NaN : xs.Sum() / xs.Count;

    /// <summary>The sample variance (n - 1 in the denominator); 0 for fewer than two values.</summary>
    public static double Variance(IReadOnlyList<double> xs)
    {
        if (xs.Count < 2) return 0;
        double m = Mean(xs), ss = 0;
        foreach (var x in xs) ss += (x - m) * (x - m);
        return ss / (xs.Count - 1);
    }

    /// <summary>The q-quantile (0 to 1) of an ascending list by linear interpolation between the two nearest values.</summary>
    public static double Quantile(IReadOnlyList<double> sorted, double q)
    {
        if (sorted.Count == 0) return double.NaN;
        double pos = q * (sorted.Count - 1);
        int lo = (int)Math.Floor(pos), hi = (int)Math.Ceiling(pos);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
    }
}

/// <summary>A small generator (SplitMix64) with a fixed algorithm, for resampling: `System.Random` does not promise the same numbers across .NET versions, and a report must be reproducible.</summary>
public sealed class SplitMix64
{
    private ulong _state;
    public SplitMix64(ulong seed) => _state = seed;

    public ulong Next()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>A number in [0, n).</summary>
    public int NextInt(int n) => (int)(Next() % (ulong)n);

    /// <summary>A uniform number in [0, 1).</summary>
    public double NextDouble() => (Next() >> 11) * (1.0 / (1UL << 53));
}

/// <summary>
/// Bradley-Terry strengths from head-to-head points. Each game gives one point split between the two agents (a win 1-0, a draw half each); agent i beats agent j with probability g_i / (g_i + g_j).
/// The fit is the maximum-likelihood one (the minorisation-maximisation iteration). Each pair of agents that met gets one pseudo-game (half a point each) so that an agent that never won or never lost
/// has a finite rating; with hundreds of games the pseudo-game moves nothing worth reading. Ratings are in rating points, 400 x log10(g), so a difference of 400 is 10 to 1 odds, with their mean at 0.
/// </summary>
public static class BradleyTerry
{
    /// <summary>`points[i, j]` is agent i's total score against agent j. Returns null when the agents that have played are not all connected through games (their strengths cannot be compared) or some agent has no games.</summary>
    public static double[]? Fit(double[,] points)
    {
        int k = points.GetLength(0);
        var p = (double[,])points.Clone();
        var parent = Enumerable.Range(0, k).ToArray();
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        for (int i = 0; i < k; i++)
            for (int j = i + 1; j < k; j++)
                if (p[i, j] + p[j, i] > 0)
                {
                    p[i, j] += 0.5; p[j, i] += 0.5;
                    parent[Find(i)] = Find(j);
                }
        for (int i = 1; i < k; i++) if (Find(i) != Find(0)) return null;
        var g = Enumerable.Repeat(1.0, k).ToArray();
        for (int iter = 0; iter < 20000; iter++)
        {
            var next = new double[k];
            for (int i = 0; i < k; i++)
            {
                double num = 0, den = 0;
                for (int j = 0; j < k; j++)
                {
                    if (i == j) continue;
                    num += p[i, j];
                    den += (p[i, j] + p[j, i]) / (g[i] + g[j]);
                }
                next[i] = num / den;
            }
            double logMean = next.Sum(Math.Log) / k, change = 0;
            for (int i = 0; i < k; i++)
            {
                next[i] /= Math.Exp(logMean);
                change = Math.Max(change, Math.Abs(Math.Log(next[i]) - Math.Log(g[i])));
            }
            g = next;
            if (change < 1e-11) break;
        }
        return g.Select(x => 400 * Math.Log10(x)).ToArray();
    }
}
