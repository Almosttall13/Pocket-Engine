using System.Collections.Concurrent;
using System.Diagnostics;
using PocketEngine.App;

namespace PocketEngine.Client;

internal enum ProcessCloseResult { Complete, Faulted, Deferred }
internal sealed record ShutdownStage(string Name, long Tick);

/// <summary>Composition-root shutdown: match, process services, preferences, diagnostics, then window.</summary>
internal sealed class ClientProcessLifetime(MatchController controller,
    IReadOnlyList<(string Name, Func<ValueTask> Dispose)> services, Action<Exception, string> report,
    Action? saveSettings = null, Action? disposeDiagnostics = null)
{
    private static readonly HashSet<Task> Pending = [];
    private readonly object _gate = new();
    private TaskCompletionSource? _close;
    private int _failures;
    internal TimeSpan ServiceJoinBudget { get; init; } = TimeSpan.FromMilliseconds(250);
    internal ConcurrentQueue<string> Stages { get; } = new();
    internal ConcurrentQueue<ShutdownStage> Timeline { get; } = new();
    internal Task? Cleanup { get; private set; }
    internal ProcessCloseResult? Result { get; private set; }
    internal int Failures => Volatile.Read(ref _failures) + (controller.ShutdownStatus?.CleanupFailures ?? 0);

    internal void Mark(string stage)
    {
        Timeline.Enqueue(new(stage, Stopwatch.GetTimestamp()));
        Stages.Enqueue(stage);
    }

    internal Task CloseAsync()
    {
        lock (_gate)
        {
            if (_close != null) return _close.Task;
            var completion = _close = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = CloseCoreAsync(completion);
            return completion.Task;
        }
    }

    private async Task CloseCoreAsync(TaskCompletionSource completion)
    {
        try
        {
            Mark("match.close");
            ((IShutdownDiagnostics)controller).CleanupFailure += OnMatchFailure;
            try { await controller.CloseAsync(); }
            catch (Exception error) { Record(error, "closing the match"); }
            bool deferred = controller.ShutdownStatus?.Joined != true;
            Mark(deferred ? "match.deferred" : "match.joined");
            // A single shutdown worker must not queue behind the agent thread pool it is joining.
            Cleanup = Task.Factory.StartNew(async () =>
            {
                if (deferred)
                {
                    await controller.DrainShutdownAsync().ConfigureAwait(false);
                    Mark("match.drained");
                }
                foreach (var service in services)
                {
                    Mark("service." + service.Name + ".start");
                    try { await service.Dispose().ConfigureAwait(false); Mark("service." + service.Name + ".done"); }
                    catch (Exception error) { Record(error, "disposing " + service.Name); Mark("service." + service.Name + ".failed"); }
                }
                try { saveSettings?.Invoke(); Mark(saveSettings == null ? "settings.absent" : "settings.saved"); }
                catch (Exception error) { Record(error, "saving settings"); Mark("settings.failed"); }
                ((IShutdownDiagnostics)controller).CleanupFailure -= OnMatchFailure;
                try { disposeDiagnostics?.Invoke(); Mark("diagnostics.disposed"); }
                catch (Exception error) { Record(error, "disposing diagnostics"); }
                Mark("cleanup.complete");
            }, CancellationToken.None, TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default).Unwrap();
            lock (Pending) Pending.Add(Cleanup);
            _ = Cleanup.ContinueWith(task =>
            {
                if (task.Exception != null) Record(task.Exception, "completing shutdown");
                lock (Pending) Pending.Remove(task);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            if (deferred)
            {
                Record(new TimeoutException("Match cleanup exceeded the shutdown wait budget."), "joining the match");
                Result = ProcessCloseResult.Deferred;
                Mark("window.ready");
                completion.TrySetResult();
                return;
            }
            try
            {
                await Cleanup.WaitAsync(ServiceJoinBudget);
                Result = deferred ? ProcessCloseResult.Deferred : Failures == 0 ? ProcessCloseResult.Complete : ProcessCloseResult.Faulted;
            }
            catch (TimeoutException)
            {
                Record(new TimeoutException("Process services exceeded the shutdown wait budget."), "joining process services");
                Result = ProcessCloseResult.Deferred;
                Mark("services.deferred");
            }
            Mark("window.ready");
            completion.TrySetResult();
        }
        catch (Exception error) { Record(error, "closing the application"); Result = ProcessCloseResult.Faulted; completion.TrySetResult(); }
    }

    private void Record(Exception error, string operation)
    {
        Interlocked.Increment(ref _failures);
        try { report(error, operation); }
        catch (Exception) { /* Diagnostics cannot stall or abort remaining cleanup. */ }
    }

    private void OnMatchFailure(Exception error)
    {
        // The match lifetime counts this failure. Retain its detail without counting it twice.
        Mark("match.failure.observed");
        try { report(error, "cleaning up the match"); } catch (Exception) { }
    }

    // If startup or the host loop fails, keep dispatching until bounded shutdown finishes.
    // This pumps messages rather than synchronously waiting on an asynchronous UI task.
    internal void CompleteAfterMessageLoop()
    {
        if (_close?.Task.IsCompleted == true) return;
        using var context = new ApplicationContext();
        async void OnIdle(object? sender, EventArgs args)
        {
            Application.Idle -= OnIdle;
            try { await CloseAsync(); }
            finally { context.ExitThread(); }
        }
        Application.Idle += OnIdle;
        Application.Run(context);
    }
}
