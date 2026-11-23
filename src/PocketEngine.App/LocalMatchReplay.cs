using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.App;

/// <summary>Read-only desktop replay with the same seat projection as live play.</summary>
public sealed class LocalMatchReplay
{
    public static void Verify(RecordedGame recording, Ruleset ruleset, CardDatabase cards) =>
        GameReplay.Run(recording, ruleset, cards);

    private readonly EventBus _events = new();
    private readonly ReplaySession _replay;
    private int _cursor;
    public SessionId SessionId { get; } = SessionIdentity.Create();
    private long _revision = 1;

    public string ViewerId { get; }
    public int Position => _replay.Position;
    public int Count => _replay.Count;
    public bool AtEnd => _replay.AtEnd;

    public LocalMatchReplay(RecordedGame recording, Ruleset ruleset, CardDatabase cards, string viewerId)
    {
        ViewerId = viewerId;
        _replay = GameReplay.Begin(recording, ruleset, cards, events: _events);
        if (!_replay.Engine.ViewFor(viewerId).Players.ContainsKey(viewerId))
            throw new ArgumentException("Unknown replay seat.", nameof(viewerId));
        if (_replay.AtEnd) _replay.VerifyOutcome();
    }

    public SeatUpdate Read()
    {
        var events = _events.GetLogSince(_cursor).Select(evt => evt.ProjectFor(ViewerId)).ToArray();
        _cursor = _events.Count;
        return new SeatUpdate(_replay.Engine.ViewFor(ViewerId), events, _cursor, null) { SessionId = SessionId, Revision = _revision };
    }

    public SeatUpdate Next()
    {
        _replay.Next();
        _revision = checked(_revision + 1);
        if (_replay.AtEnd) _replay.VerifyOutcome();
        return Read();
    }
}
