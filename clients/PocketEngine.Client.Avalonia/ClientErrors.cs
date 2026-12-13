using System.Diagnostics;
using Avalonia.Threading;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// One unexpected failure: a short reference the player can quote, when and where it happened, the full exception, and for a failed player
/// action the intent's correlation id and kind (Milestone 4 B3, TD-17).
/// </summary>
public sealed record ClientErrorRecord(string Reference, DateTimeOffset Utc, string Source, Exception Error, long? Correlation = null, string? Intent = null);

/// <summary>
/// The process-owned error reporter (LIF-4). The hosts install it once, before the first window: the UI thread's unhandled
/// exceptions, unobserved task exceptions and the terminal AppDomain handler all come here, as do failed table operations. The full
/// exception stays in a 64-record in-memory ring and diagnostic Trace output; the console line and the table's notice carry only the
/// reference and the exception's type, never a stack trace or a message that could hold card text. The notice is raised on the UI
/// thread. Nothing is written to disk or sent anywhere, and the records last for the process. A terminal failure can end the process
/// before its notice is shown.
/// </summary>
public static class ClientErrors
{
    public const int Capacity = 64;
    private static readonly object Gate = new();
    private static readonly Queue<ClientErrorRecord> Ring = new();
    private static int _installed;
    /// <summary>Raised on the UI thread with the reference of each reported failure.</summary>
    public static event Action<string>? Shown;
    /// <summary>The newest records, oldest first.</summary>
    public static IReadOnlyList<ClientErrorRecord> Recent { get { lock (Gate) return [.. Ring]; } }
    public static bool Installed => Volatile.Read(ref _installed) != 0;

    public static void Install()
    {
        if (Interlocked.Exchange(ref _installed, 1) != 0) return;
        Dispatcher.UIThread.UnhandledException += (_, e) => { Report("ui", e.Exception); e.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, e) => { Report("task", e.Exception); e.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Report(e.IsTerminating ? "process-terminal" : "process", e.ExceptionObject as Exception ?? new InvalidOperationException("Non-exception failure object."));
    }

    /// <summary>Records a failure and shows its safe notice. Returns the reference.</summary>
    public static string Report(string source, Exception error) => Report(source, error, null, null);

    /// <summary>Records a failed intent with its correlation id and kind, and shows the safe notice. Returns the reference.</summary>
    public static string Report(string source, Exception error, long? correlation, string? intent)
    {
        string reference = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var record = new ClientErrorRecord(reference, DateTimeOffset.UtcNow, source, error, correlation, intent);
        string tag = correlation is long id ? " #" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + intent : "";
        lock (Gate)
        {
            Ring.Enqueue(record);
            while (Ring.Count > Capacity) Ring.Dequeue();
        }
        Trace.WriteLine("PocketEngine.Error " + reference + " " + source + tag + Environment.NewLine + error);
        Console.WriteLine("PocketEngine.Error " + reference + " " + source + tag + " " + error.GetType().Name);
        try { Dispatcher.UIThread.Post(() => Raise(reference)); }
        catch (Exception) { /* The dispatcher is gone (process shutdown): the record and trace remain. */ }
        return reference;
    }

    private static void Raise(string reference)
    {
        if (Shown is not { } handlers) return;
        foreach (Action<string> handler in handlers.GetInvocationList())
            try { handler(reference); } catch (Exception) { Console.WriteLine("PocketEngine.Error notice observer failed."); }
    }
}
