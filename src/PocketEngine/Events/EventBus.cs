namespace PocketEngine.Events;

/// <summary>
/// Standardized game events. Anything (abilities, UI, audio, AI, replay
/// logging) can subscribe without coupling to the RulesEngine internals.
///
/// Every event is a typed record in GameEvents.cs (<c>Emit(new TurnStarted(...))</c>): its class name is the event name and its properties are its payload,
/// so there is one place that says what an event is called and what it carries. Listeners subscribe by name (<c>On("DamageApplied", ...)</c>) and may read
/// either the typed <c>evt.Data</c> or the loose <c>evt.Payload</c>.
///
/// An event carries its type, payload and sequence number and NOTHING from the outside world (no wall-clock time): the same game
/// replays to a byte-identical log. A client that wants times stamps events as it receives them.
/// </summary>
public sealed class EventBus
{
    private readonly Dictionary<string, List<Action<GameEvent>>> _listeners = new();
    private readonly List<GameEvent> _log = new();

    public IDisposable On(string eventName, Action<GameEvent> handler)
    {
        if (!_listeners.TryGetValue(eventName, out var list))
        {
            list = new List<Action<GameEvent>>();
            _listeners[eventName] = list;
        }
        list.Add(handler);
        return new Unsubscriber(() => list.Remove(handler));
    }

    public IDisposable OnAny(Action<GameEvent> handler) => On("*", handler);

    /// <summary>
    /// Emit is synchronous and ordered: '*' wildcard listeners run after the
    /// specific listeners for the event. This keeps ability/trigger
    /// resolution deterministic, which matters for replay reproducibility.
    /// </summary>
    public GameEvent Emit(GameEventData data)
    {
        var eventName = data.EventType();
        var evt = new GameEvent
        {
            Type = eventName,
            Data = data,
            Payload = data.ToPayload(),
            Seq = _log.Count,
        };
        _log.Add(evt);
        if (_listeners.TryGetValue(eventName, out var specific))
            foreach (var handler in specific.ToArray()) handler(evt);
        if (_listeners.TryGetValue("*", out var wildcard))
            foreach (var handler in wildcard.ToArray()) handler(evt);
        return evt;
    }

    /// <summary>How many events have been emitted. O(1): use it (and <see cref="GetLogSince"/>) instead of <c>GetLog().Count</c> on a hot path.</summary>
    public int Count => _log.Count;

    /// <summary>A snapshot copy of the whole log (O(n); later events do not appear in it). The engine itself never calls this per action - it uses <see cref="Count"/> and <see cref="GetLogSince"/>.</summary>
    public IReadOnlyList<GameEvent> GetLog() => _log.ToList();

    /// <summary>The events emitted at or after sequence number `seq` (a copy of just that slice: O(slice), not O(log)). `seq` = an earlier <see cref="Count"/>.</summary>
    public IReadOnlyList<GameEvent> GetLogSince(int seq)
    {
        if (seq < 0) throw new ArgumentOutOfRangeException(nameof(seq), "A sequence number cannot be negative");
        return seq >= _log.Count ? Array.Empty<GameEvent>() : _log.GetRange(seq, _log.Count - seq);
    }

    /// <summary>The log as `viewerId` may see it: hidden information (deck/hand contents) is redacted for everyone but its audience.</summary>
    public IReadOnlyList<GameEvent> GetLogFor(string viewerId) => _log.Select(e => e.ProjectFor(viewerId)).ToList();

    private sealed class Unsubscriber : IDisposable
    {
        private readonly Action _unsubscribe;
        public Unsubscriber(Action unsubscribe) => _unsubscribe = unsubscribe;
        public void Dispose() => _unsubscribe();
    }
}
