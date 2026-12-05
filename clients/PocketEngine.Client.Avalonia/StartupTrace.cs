using System.Diagnostics;
using System.Text.Json;

namespace PocketEngine.Client.Avalonia;

/// <summary>Startup diagnostics only. Never changes session admission or starts a fixture.</summary>
public static class StartupTrace
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double _processOffset;
    public static void Initialize(double millisecondsSinceProcessStart = 0)
    {
        _processOffset = millisecondsSinceProcessStart - Clock.Elapsed.TotalMilliseconds;
        Mark("host-entry");
    }
    public static void Stage(string stage, double milliseconds) => Write(new { Stage = stage, Milliseconds = milliseconds });
    public static void Mark(string milestone) => Write(new { Milestone = milestone, ProcessMilliseconds = Clock.Elapsed.TotalMilliseconds + _processOffset });
    private static void Write<T>(T value) => Console.WriteLine("PocketEngine.Startup " + JsonSerializer.Serialize(value));
}
