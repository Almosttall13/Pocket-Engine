using System.Diagnostics;

namespace PocketEngine.Client;

internal sealed record ClientDiagnostic(string CorrelationId, string Operation, Exception Error);

/// <summary>Process-owned, bounded in-memory diagnostics. User messages never include exception text.</summary>
internal sealed class ClientErrorReporter : IDisposable
{
    private readonly Action<string> _notify;
    private readonly Queue<ClientDiagnostic> _entries = new();
    private readonly int _uiThread = Environment.CurrentManagedThreadId;
    private SynchronizationContext? _context;
    private bool _disposed;

    internal ClientErrorReporter(Action<string> notify)
    {
        _notify = notify;
        Application.ThreadException += OnThreadException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
    }

    internal ClientDiagnostic[] Entries { get { lock (_entries) return _entries.ToArray(); } }
    internal void BindContext(SynchronizationContext context) => _context = context;

    internal void Report(Exception error, string operation) => Record(error, operation, notify: true);
    internal void ReportShutdown(Exception error, string operation) => Record(error, operation, notify: false);

    private void Record(Exception error, string operation, bool notify)
    {
        string id = Guid.NewGuid().ToString("N");
        lock (_entries)
        {
            if (_disposed) return;
            if (_entries.Count == 64) _entries.Dequeue();
            _entries.Enqueue(new(id, operation, error));
        }
        try
        {
            if (notify) Trace.TraceError("Client error {0}, operation {1}: {2}", id, operation, error);
            else Trace.TraceError("Client shutdown error {0}, operation {1}, type {2}", id, operation, error.GetType().Name);
        }
        catch (Exception) { /* A failing diagnostic listener must not escape an exception boundary. */ }
        if (!notify) return; // Shutdown diagnostics must not open a modal dialog that stalls close.
        string message = operation == "starting the application"
            ? $"Pocket Engine could not start. Check that this release's data folder is available, then relaunch. Reference: {id}"
            : $"Pocket Engine encountered a problem while {operation}. Restart the application if the problem continues. Reference: {id}";
        void Notify()
        {
            lock (_entries) { if (_disposed) return; }
            try { _notify(message); }
            catch (Exception) { /* Do not recursively report a failing error dialog. */ }
        }
        if (Environment.CurrentManagedThreadId == _uiThread) Notify();
        else
        {
            try { _context?.Post(_ => Notify(), null); }
            catch (Exception) { /* The UI may already have shut down; the diagnostic is retained. */ }
        }
    }

    private void OnThreadException(object sender, ThreadExceptionEventArgs args) => Report(args.Exception, "handling input");
    internal void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        args.SetObserved();
        Report(args.Exception, "completing background work");
    }
    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs args) =>
        Report(args.ExceptionObject as Exception ?? new InvalidOperationException("Unhandled runtime failure"), "running the application");

    public void Dispose()
    {
        lock (_entries) { if (_disposed) return; _disposed = true; }
        Application.ThreadException -= OnThreadException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
    }
}
