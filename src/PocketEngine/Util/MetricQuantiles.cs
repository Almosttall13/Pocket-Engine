namespace PocketEngine.Util;

/// <summary>Nearest-rank summaries; omit unsupported tail estimates instead of reporting zero.</summary>
public sealed record MetricQuantiles(double? P50, double? P95, double? P99)
{
    public static MetricQuantiles From(IEnumerable<double> samples)
    {
        var sorted = samples.Order().ToArray();
        double? At(double p, int minimum) => sorted.Length < minimum ? null : sorted[(int)Math.Ceiling(sorted.Length * p) - 1];
        return new(At(.5, 1), At(.95, 20), At(.99, 100));
    }
}
