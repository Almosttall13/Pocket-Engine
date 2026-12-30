using System.Diagnostics;

namespace PocketEngine.Lan;

/// <summary>How long something took each time in one match, in milliseconds, for the targets of Milestone 11. Safe from any thread.</summary>
public sealed class LanTimes
{
    /// <summary>More than any match has. Past it nothing is added.</summary>
    private const int Most = 4096;
    private readonly List<double> _times = [];

    /// <param name="since">When it began, a <see cref="Stopwatch"/> timestamp.</param>
    internal void Add(long since)
    {
        double time = Stopwatch.GetElapsedTime(since).TotalMilliseconds;
        lock (_times) if (_times.Count < Most) _times.Add(time);
    }

    /// <summary>The median, what 95% are within, and the longest; zeros without any.</summary>
    public (int Count, double Median, double Within95, double Longest) Read()
    {
        double[] sorted;
        lock (_times) sorted = [.. _times.Order()];
        double At(double share) => sorted[(int)Math.Ceiling(share * sorted.Length) - 1];
        return sorted.Length == 0 ? default : (sorted.Length, At(0.5), At(0.95), sorted[^1]);
    }
}
