using PocketEngine.Events;

namespace PocketEngine.Engine;

public sealed partial class RulesEngine
{
    /// <summary>
    /// Calls `handler` with every event this engine emits from now on, each as `viewerId` may see it (<see cref="GameEvent.ProjectFor"/>: what is hidden from them is removed). For a
    /// client that follows a game from one player's seat - a UI, a log, an AI that keeps track of what it has been shown. The handler runs inside the action that made the event, so it only
    /// reads (a call back into the engine is refused like any call from a listener). Dispose the result to stop.
    /// </summary>
    /// <param name="includeHistory">Deliver the existing projected log before subscribing. Use at a quiet decision boundary.</param>
    public IDisposable Observe(string viewerId, Action<GameEvent> handler, bool includeHistory = false)
    {
        ArgumentNullException.ThrowIfNull(viewerId);
        ArgumentNullException.ThrowIfNull(handler);
        if (includeHistory)
            foreach (var evt in _events.GetLogFor(viewerId)) handler(evt);
        return _events.OnAny(evt => handler(evt.ProjectFor(viewerId)));
    }
}
