using PocketEngine.App.Presentation;
using System.Diagnostics;

namespace PocketEngine.App;

/// <summary>Owns installed/preparing sessions and retired raw work independently of a UI message loop.</summary>
internal sealed class MatchSessionLifetime
{
    private readonly object _gate = new();
    private readonly HashSet<DetachedMatchSession> _owners = [];
    private bool _stopped;
    private int _preparing;
    private readonly Action<Exception> _report;
    internal MatchSessionLifetime(Action<Exception>? report = null) => _report = report ?? (error => Trace.TraceError("Retired match cleanup: {0}", error));

    internal Task<IMatchSession> PrepareAsync(Func<IMatchSession> create)
    {
        lock (_gate)
        {
            _owners.RemoveWhere(owner => owner.Cleanup?.IsCompleted == true);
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
                var owner = created as DetachedMatchSession ?? new DetachedMatchSession(created, _report);
                lock (_gate)
                {
                    _owners.Add(owner);
                    if (_stopped) RetireLocked(owner, CancellationReason.ApplicationShutdown);
                }
                return owner;
            }
            finally { lock (_gate) _preparing--; }
        });
        _ = preparation.ContinueWith(failed =>
        {
            // A factory can fail after the UI loop has stopped, before there is a session to retire.
            var error = failed.Exception!;
            try { _report(error); }
            catch (Exception) { /* Reporting must not fault the independent observer. */ }
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return preparation;
    }

    internal void Retire(IMatchSession? session)
    {
        if (session is not DetachedMatchSession owner) return;
        lock (_gate) RetireLocked(owner);
    }

    private void RetireLocked(DetachedMatchSession owner, CancellationReason reason = CancellationReason.MatchReplacement)
    {
        var cleanup = owner.Retire(reason);
        _ = cleanup.ContinueWith(_ => { lock (_gate) _owners.Remove(owner); }, CancellationToken.None,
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

    // Diagnostic/test join only. Window close never waits for this operation.
    internal async Task DrainAsync()
    {
        while (true)
        {
            Task[] pending;
            lock (_gate)
            {
                _owners.RemoveWhere(owner => owner.Cleanup?.IsCompleted == true);
                pending = _owners.Select(owner => (Task?)owner.Cleanup).OfType<Task>().ToArray();
                if (_preparing == 0 && pending.Length == 0) return;
            }
            if (pending.Length > 0) await Task.WhenAll(pending).ConfigureAwait(false);
            else await Task.Delay(1).ConfigureAwait(false);
        }
    }
}
