namespace PocketEngine.App;

/// <summary>Owner-thread gate, checked immediately before applying a publication or asynchronous completion.</summary>
public sealed class ViewPublicationGate : IDisposable
{
    private readonly int _owner = Environment.CurrentManagedThreadId;
    private ViewScope _scope;
    private long _revision = -1;
    private bool _disposed;
    public ViewScope Current { get { VerifyAccess(); return _scope; } }
    private void VerifyAccess()
    {
        if (Environment.CurrentManagedThreadId != _owner) throw new InvalidOperationException("Apply view changes on their owner thread.");
    }
    public ViewScope Advance(SessionId sessionId, string? viewerId)
    {
        Reset(new(sessionId, viewerId, checked(Current.Generation + 1)));
        return Current;
    }
    public void Reset(ViewScope scope)
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_scope == scope) return;
        _scope = scope;
        _revision = -1;
    }
    public bool IsCurrent(ViewScope scope)
    {
        VerifyAccess();
        return !_disposed && _scope == scope;
    }
    public bool TryApply(BattlefieldPresentation publication)
    {
        VerifyAccess();
        if (!IsCurrent(publication.Scope) || publication.SessionId == default || publication.Revision < 0
            || publication.Revision <= _revision || publication.EventCursor < 0
            || publication.Decision is { Token: var token } && (token.SessionId != publication.SessionId || token.ViewerId != publication.ViewerId || token.DecisionId <= 0)) return false;
        _revision = publication.Revision;
        return true;
    }
    public void Dispose()
    {
        VerifyAccess();
        if (_disposed) return;
        _scope = new(default, null, checked(_scope.Generation + 1));
        _disposed = true;
    }
}
