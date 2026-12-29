using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.App;

/// <summary>
/// The updates one seat of a shared match has received, and how far its table has read them: the part of an <see cref="ISharedSeat"/> that is the same whether the
/// match is in this program (<see cref="SharedMatch"/>) or at the other end of a connection. Safe from any thread.
/// </summary>
public sealed class SeatFeed(string playerId, string opponentId)
{
    private readonly object _gate = new();
    // Every event so far as this player may see it. Updates keep only where they end, so a read can start at any earlier cursor.
    private readonly List<GameEvent> _events = [];
    private readonly Queue<SeatUpdate> _unseen = new();
    private SeatUpdate? _shown;
    private OperationOutcome? _failure;
    private bool _failureSeen, _closed;

    public bool HasNews { get { lock (_gate) return !_closed && (_unseen.Count > 0 || _failure != null && !_failureSeen); } }
    public int EventCount { get { lock (_gate) return _events.Count; } }
    public bool IsClosed { get { lock (_gate) return _closed; } }

    /// <summary>Queues an update whose events follow the last one's. The first is on show at once.</summary>
    public void Add(SeatUpdate update)
    {
        lock (_gate)
        {
            _events.AddRange(update.Events);
            update = update with { Events = [] };
            if (_shown == null) _shown = update; else _unseen.Enqueue(update);
        }
    }

    /// <summary>
    /// This player's answer or concede was accepted, so no decision this table holds counts any more. An update from before an answer that the table has not
    /// taken yet (the other player's opening placement) would show the board without it; the answer's own update carries those events too. A concede
    /// answers nothing and may come while the table is still catching up: the moves before it stay updates of their own.
    /// </summary>
    public void Accepted(bool concede)
    {
        lock (_gate)
        {
            _shown = _shown! with { Decision = null };
            var before = concede ? _unseen.Select(update => update with { Decision = null }).ToArray() : [];
            _unseen.Clear();
            foreach (var update in before) _unseen.Enqueue(update);
        }
    }

    /// <summary>The match cannot go on: said once the queued updates have been read. The first failure counts.</summary>
    public void Fail(OperationOutcome outcome) { lock (_gate) _failure ??= outcome; }

    /// <summary>Whether this call closed it.</summary>
    public bool Close() { lock (_gate) { bool was = _closed; _closed = true; return !was; } }

    /// <summary>Steps to the next update; see <see cref="ISharedSeat"/>.</summary>
    public SessionResult<SessionProgress> Advance()
    {
        lock (_gate)
        {
            if (_closed) return Closed<SessionProgress>();
            bool stepped = _unseen.TryDequeue(out var next);
            if (stepped) _shown = next;
            else if (_failure is { } failure) { _failureSeen = true; return new(failure); }
            var status = _shown!.View.Status;
            var progress = new SessionProgress(status, _shown.Decision != null ? playerId : stepped || status == GameStatus.Finished ? null : opponentId);
            return new(SessionResults.Progress(progress), progress);
        }
    }

    /// <summary>The update on show, with the events from <paramref name="cursor"/> on.</summary>
    public SessionResult<SeatUpdate> Read(string viewer, int cursor)
    {
        lock (_gate)
        {
            if (_closed) return Closed<SeatUpdate>();
            var update = _shown!;
            if (viewer != playerId || cursor < 0 || cursor > update.NextEventSequence) return Refused<SeatUpdate>();
            return new(SessionResults.Success(), update with { Events = _events.GetRange(cursor, update.NextEventSequence - cursor) });
        }
    }

    /// <summary>The answer of a seat its table has left.</summary>
    public static SessionResult<T> Closed<T>() => new(SessionResults.Failure(OutcomeKind.Closed, "session.closed", FailureDomain.None,
        StateChange.Unchanged, TokenValidity.Invalid, false, "failure.closed"));
    /// <summary>The answer to a request a seat does not take: for another player, for the recording, or one that cannot be read.</summary>
    public static SessionResult<T> Refused<T>() => new(SessionResults.Failure(OutcomeKind.Refused, "request.invalid", FailureDomain.Request,
        StateChange.Unchanged, TokenValidity.NotApplicable, false, "failure.request"));
    /// <summary>The answer to a decision token of another player.</summary>
    public static SessionResult<DecisionRefusal?> Foreign() => Refusal(DecisionRefusal.FromMessage("session.foreign"));
    /// <summary>The answer to a decision token of another match.</summary>
    public static SessionResult<DecisionRefusal?> Stale() => Refusal(DecisionRefusal.FromMessage("session.stale", stale: true));
    private static SessionResult<DecisionRefusal?> Refusal(DecisionRefusal refusal) => new(SessionResults.Refusal(refusal), refusal);
}
