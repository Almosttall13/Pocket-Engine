using PocketEngine.App.Presentation;
using System.Diagnostics;

namespace PocketEngine.App;

internal enum SessionJoinResult { Joined, TimedOut }

/// <summary>Owns installed/preparing sessions and retired raw work independently of a UI message loop.</summary>
internal sealed class MatchSessionLifetime
{
    private readonly object _gate = new();
    private readonly HashSet<DetachedMatchSession> _owners = [];
    private bool _stopped;
    private int _preparing;
    private int _failures;
    internal int Failures => Volatile.Read(ref _failures);
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Action<Exception>? _report;
    internal event Action<Exception>? FailureObserved;
    internal MatchSessionLifetime(Action<Exception>? report = null) => _report = report;

    internal Task<IMatchSession> PrepareAsync(Func<IMatchSession> create)
    {
        lock (_gate)
        {
            HarvestCompleted();
            if (_stopped) throw new ObjectDisposedException(nameof(MatchSessionLifetime));
            if (_owners.Any(owner => owner.Cleanup != null) || _owners.Count + _preparing >= 2)
                throw MessageErrors.Invalid(MessageRef.Create("controller.cleanup.pending"));
            _preparing++;
        }
        // The factory and ownership handoff finish without requiring a UI continuation, even after Main returns.
        var preparation = Task.Run<IMatchSession>(() =>
        {
            try
            {
                var created = create();
                var owner = created as DetachedMatchSession ?? new DetachedMatchSession(created, Report);
                lock (_gate)
                {
                    _owners.Add(owner);
                    if (_stopped) RetireLocked(owner, CancellationReason.ApplicationShutdown);
                }
                return owner;
            }
            catch (Exception error) { Interlocked.Increment(ref _failures); Report(new AggregateException(error)); throw; }
            finally { lock (_gate) { _preparing--; SignalChanged(); } }
        });
        _ = preparation.ContinueWith(failed =>
        {
            // A factory can fail after the UI loop has stopped, before there is a session to retire.
            _ = failed.Exception; // reporting finished before the preparation completion signal
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return preparation;
    }

    private void Report(Exception error)
    {
        try { _report?.Invoke(error); }
        catch (Exception) { }
        if (FailureObserved is { } observers)
            foreach (Action<Exception> observer in observers.GetInvocationList())
                try { observer(error); } catch (Exception) { }
        else if (_report == null)
            try { Trace.TraceError("Retired match cleanup: {0}", error); } catch (Exception) { }
    }

    internal void Retire(IMatchSession? session)
    {
        if (session is not DetachedMatchSession owner) return;
        lock (_gate) RetireLocked(owner);
    }

    private void RetireLocked(DetachedMatchSession owner, CancellationReason reason = CancellationReason.MatchReplacement)
    {
        var cleanup = owner.Retire(reason);
        _ = cleanup.ContinueWith(_ => { lock (_gate) { HarvestCompleted(); SignalChanged(); } }, CancellationToken.None,
            TaskContinuationOptions.None, TaskScheduler.Default);
    }

    internal void Stop()
    {
        lock (_gate)
        {
            if (_stopped) return;
            _stopped = true;
            foreach (var owner in _owners.ToArray()) RetireLocked(owner, CancellationReason.ApplicationShutdown);
        }
    }

    internal async Task<SessionJoinResult> StopAndJoinAsync(TimeSpan budget)
    {
        if (budget <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(budget));
        Stop(); // Cancellation precedes the first wait, including for late factory results.
        try
        {
            await DrainAsync().WaitAsync(budget).ConfigureAwait(false);
            return SessionJoinResult.Joined;
        }
        catch (TimeoutException) { return SessionJoinResult.TimedOut; }
    }

    private void SignalChanged()
    {
        var changed = _changed;
        _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        changed.TrySetResult();
    }

    private void HarvestCompleted()
    {
        foreach (var owner in _owners.Where(owner => owner.Cleanup?.IsCompleted == true).ToArray())
        {
            var cleanup = owner.Cleanup!;
            Interlocked.Add(ref _failures, cleanup.IsCompletedSuccessfully
                ? cleanup.Result.OperationFailures + cleanup.Result.DisposalFailures : 1);
            _ = cleanup.Exception;
            _owners.Remove(owner);
        }
    }

    internal async Task DrainAsync()
    {
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                HarvestCompleted();
                if (_preparing == 0 && !_owners.Any(owner => owner.Cleanup != null)) return;
                changed = _changed.Task;
            }
            await changed.ConfigureAwait(false);
        }
    }
}
