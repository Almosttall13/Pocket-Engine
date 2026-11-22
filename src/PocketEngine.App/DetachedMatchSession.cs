using PocketEngine.Actions;
using PocketEngine.App;

namespace PocketEngine.App;

internal sealed record DetachedCleanupResult(int OperationFailures, int DisposalFailures, long CompletedTick);

/// <summary>Interim-close spike only. Retires a session now; owns and observes its raw operations until disposal completes.</summary>
internal sealed class DetachedMatchSession(IMatchSession inner, Action<Exception> report) : IMatchSession
{
    private readonly object _gate = new();
    private IMatchSession? _inner = inner;
    private readonly HashSet<Task> _active = [];
    internal Task<DetachedCleanupResult>? Cleanup { get; private set; }
    public SessionId SessionId { get; } = inner.SessionId;

    public bool IsAiThinking { get { lock (_gate) return _inner?.IsAiThinking == true; } }
    public Task<SessionProgress> AdvanceAsync() => Run(s => s.AdvanceAsync());
    public Task<SeatUpdate> ReadSeatAsync(string playerId, int eventSequence = 0) => Run(s => s.ReadSeatAsync(playerId, eventSequence));
    public Task<DecisionRefusal?> SubmitDecisionAsync(DecisionToken token, PlayerAction action) => Run(s => s.SubmitDecisionAsync(token, action));
    public Task<LocalMatchFile> CaptureAsync() => Run(s => s.CaptureAsync());

    private Task<T> Run<T>(Func<IMatchSession, Task<T>> operation)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_inner == null, this);
            Task<T> task = Observe(operation(_inner!));
            _active.Add(task);
            _ = task.ContinueWith(completed =>
            {
                lock (_gate) _active.Remove(completed);
                _ = completed.Exception; // also observe when the UI continuation can no longer run
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }

    private async Task<T> Observe<T>(Task<T> operation)
    {
        try { return await operation.ConfigureAwait(false); }
        catch (Exception error) { Report(error); throw; }
    }

    public async ValueTask DisposeAsync() => await Retire().ConfigureAwait(false);

    internal Task<DetachedCleanupResult> Retire()
    {
        lock (_gate)
        {
            if (Cleanup != null) return Cleanup;
            IMatchSession? owned = _inner;
            _inner = null; // no new submissions or reads; the cleanup worker alone owns the retired session
            Task[] active = _active.ToArray();
            _active.Clear();
            Cleanup = Task.Run(async () =>
            {
                int operations = 0, disposals = 0;
                try
                {
                    try { await Task.WhenAll(active).ConfigureAwait(false); }
                    catch
                    {
                        foreach (var task in active)
                            if (task.Exception != null) operations++;
                    }
                    try { await owned!.DisposeAsync().ConfigureAwait(false); }
                    catch (Exception error) { disposals++; Report(error); }
                }
                finally { owned = null; active = []; }
                return new DetachedCleanupResult(operations, disposals, System.Diagnostics.Stopwatch.GetTimestamp());
            });
            return Cleanup;
        }
    }

    private void Report(Exception error)
    {
        try { report(error); }
        catch (Exception) { /* A diagnostic sink must not escape the observed cleanup path. */ }
    }
}
