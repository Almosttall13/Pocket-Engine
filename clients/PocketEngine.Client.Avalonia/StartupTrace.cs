using System.Diagnostics;
using System.Buffers;
using System.Text;
using System.Text.Json;

namespace PocketEngine.Client.Avalonia;

/// <summary>Startup diagnostics only. Never changes session admission or starts a fixture.</summary>
public static class StartupTrace
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    /// <summary>The startup trace as the client core's diagnostics sink: the app's sessions report Start through it.</summary>
    public static IClientDiagnostics Diagnostics { get; } = new Sink();
    private sealed class Sink : IClientDiagnostics
    {
        public void Mark(string milestone) => StartupTrace.Mark(milestone);
        public void Stage(string stage, double milliseconds) => StartupTrace.Stage(stage, milliseconds);
    }
    private static double _processOffset;
    public static void Initialize(double millisecondsSinceProcessStart = 0)
    {
        _processOffset = millisecondsSinceProcessStart - Clock.Elapsed.TotalMilliseconds;
        Mark("host-entry");
    }
    public static void Stage(string stage, double milliseconds) => Write(writer =>
    {
        writer.WriteString("Stage", stage); writer.WriteNumber("Milliseconds", milliseconds);
    });
    public static void Mark(string milestone) => Write(writer => writer.WriteString("Milestone", milestone));
    public static void Layout(string phase, double measure, double arrange, int measures, int arranges) => Write(writer =>
    {
        writer.WriteString("Layout", phase); writer.WriteNumber("MeasureMilliseconds", measure); writer.WriteNumber("ArrangeMilliseconds", arrange);
        writer.WriteNumber("MeasureCount", measures); writer.WriteNumber("ArrangeCount", arranges);
    });
    private static void Write(Action<Utf8JsonWriter> fields)
    {
        double elapsed = Clock.Elapsed.TotalMilliseconds + _processOffset;
        // Startup diagnostics should not initialize reflection contracts for each
        // anonymous event shape before the actual application has initialized.
        var buffer = new ArrayBufferWriter<byte>(256);
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject(); fields(writer); writer.WriteNumber("ProcessMilliseconds", elapsed); writer.WriteEndObject(); writer.Flush();
        Console.WriteLine("PocketEngine.Startup " + Encoding.UTF8.GetString(buffer.WrittenSpan));
    }
}
