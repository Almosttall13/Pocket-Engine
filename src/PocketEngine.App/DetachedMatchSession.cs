using PocketEngine.Actions;
using PocketEngine.App;

namespace PocketEngine.App;

internal sealed record DetachedCleanupResult(int OperationFailures, int DisposalFailures, long CompletedTick);

/// <summary>Production interim close owner. Retires a session now; owns and observes its raw operations until disposal completes.</summary>
internal sealed class DetachedMatchSession(IMatchSession inner, Action<Exception> report) : IMatchSession, ILegacyActionSubmission, ISessionDiagnostics
{
    private static readonly HashSet<Task> Retired = [];
    private readonly object _gate = new();
    private IMatchSession? _inner = inner;
    private readonly HashSet<Task> _active = [];
    internal Task<DetachedCleanupResult>? Cleanup { get; private set; }
    public SessionId SessionId { get; } = inner.SessionId;

    public bool IsAiThinking { get { lock (_gate) return _inner?.IsAiThinking == true; } }
    public Task<SessionProgress> AdvanceAsync() => Run(s => s.AdvanceAsync());
    public Task<SeatUpdate> ReadSeatAsync(string playerId, int eventSequence = 0) => Run(s => s.ReadSeatAsync(playerId, eventSequence));
    internal Task<DecisionRefusal?> SubmitDecisionAsync(DecisionToken token, PlayerAction action) => Run(s => s.SubmitDecisionAsync(token, action));
    public Task<LocalMatchFile> CaptureAsync() => Run(s => s.CaptureAsync());
    public Task<SessionResult<SessionProgress>> AdvanceResultAsync() => Typed(s => s.AdvanceResultAsync());
    public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0) => Typed(s => s.ReadResultAsync(viewer, cursor));
    public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor, CancellationToken cancellation) =>
        Typed(s => s.ReadResultAsync(viewer, cursor, cancellation));
    internal Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(DecisionToken token, PlayerAction action) => Typed(s => s.SubmitResultAsync(token, action));
    Task<SessionResult<DecisionRefusal?>> ILegacyActionSubmission.SubmitResultAsync(DecisionToken token, PlayerAction action) => SubmitResultAsync(token, action);
    public Task<SessionResult<DecisionRefusal?>> SubmitOfferResultAsync(DecisionToken token, ActionId actionId) => Typed(s => s.SubmitOfferResultAsync(token, actionId));
    public Task<SessionResult<ResponseValidation>> ValidateResponseResultAsync(DecisionToken token, MatchIntent? draft) => Typed(s => s.ValidateResponseResultAsync(token, draft));
    public Task<SessionResult<DecisionRefusal?>> SubmitResponseResultAsync(DecisionToken token, MatchIntent? response) => Typed(s => s.SubmitResponseResultAsync(token, response));
    public Task<SessionResult<DecisionRefusal?>> ConcedeResultAsync(string viewer) => Typed(s => s.ConcedeResultAsync(viewer));
    public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => Typed(s => s.CaptureResultAsync());
    public Task<SessionResult<DiagnosticJournal>> CaptureDiagnosticResultAsync() => Typed(s => s is ISessionDiagnostics diagnostics
        ? diagnostics.CaptureDiagnosticResultAsync() : Task.FromResult(new SessionResult<DiagnosticJournal>(SessionResults.Failure(
            OutcomeKind.Refused, "diagnostics.unavailable", FailureDomain.Request, StateChange.Unchanged, TokenValidity.NotApplicable, false, "failure.request"))));
    private Task<SessionResult<T>> Typed<T>(Func<IMatchSession, Task<SessionResult<T>>> operation)
    {
        lock (_gate)
        {
            if (_inner == null) return Task.FromResult(new SessionResult<T>(SessionResults.Failure(OutcomeKind.Closed, "session.closed",
                FailureDomain.None, StateChange.Unchanged, TokenValidity.Invalid, false, "failure.closed")));
            return Run(async session =>
            {
                var result = await operation(session).ConfigureAwait(false);
                if (result.Diagnostic is { } error) Report(error);
                return result;
            });
        }
    }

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

    public async ValueTask DisposeAsync() => await Retire(CancellationReason.ApplicationShutdown).ConfigureAwait(false);

    internal Task<DetachedCleanupResult> Retire(CancellationReason reason = CancellationReason.MatchReplacement)
    {
        lock (_gate)
        {
            if (Cleanup != null) return Cleanup;
            IMatchSession? owned = _inner;
            if (owned is LocalGameSession local) local.RequestRetirement(reason);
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
            lock (Retired) Retired.Add(Cleanup);
            _ = Cleanup.ContinueWith(completed => { lock (Retired) Retired.Remove(completed); },
                CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            return Cleanup;
        }
    }

    private void Report(Exception error)
    {
        try { report(error); }
        catch (Exception) { /* A diagnostic sink must not escape the observed cleanup path. */ }
    }
}
