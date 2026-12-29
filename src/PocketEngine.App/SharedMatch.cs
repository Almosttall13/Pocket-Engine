using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.App;

/// <summary>
/// One match played at two tables at once: it owns the session with the rules engine and hands each table its own <see cref="ISharedSeat"/>. Both people place
/// their opening Pokémon at the same time. Each accepted move becomes one update for each seat, redacted for its player and kept until that table takes it, so a
/// table that is still showing one move never gets the next ones merged into it.
/// <para>The match ends when it is disposed, or when both seats are.</para>
/// </summary>
public sealed class SharedMatch : IAsyncDisposable
{
    private readonly IMatchSession _session;
    private readonly SharedSeat _first, _second;
    /// <summary>Held from a move's submission until both seats have its update, so the seats see the same moves in the same order.</summary>
    private readonly SemaphoreSlim _moves = new(1);

    private SharedMatch(IMatchSession session, string rulesetId, string first, string second)
    {
        _session = session;
        _first = new(this, rulesetId, first, second);
        _second = new(this, rulesetId, second, first);
    }

    public ISharedSeat First => _first;
    public ISharedSeat Second => _second;

    /// <summary>
    /// Deals a match for two people. The match's id is visible to both players, so it must not give away <paramref name="seed"/>: whoever knows the
    /// seed knows every shuffle.
    /// </summary>
    public static async Task<SharedMatch> StartAsync(Ruleset ruleset, CardDatabase cards, long seed, PlayerSetup first, PlayerSetup second)
    {
        var session = await Task.Run(() => new LocalGameSession(ruleset, cards, "shared-" + Guid.NewGuid().ToString("N"), seed,
            new(first, SeatController.Human), new(second, SeatController.Human)) { PeoplePlaceTogether = true }).ConfigureAwait(false);
        return await OpenAsync(session, ruleset.RulesetId, first.PlayerId, second.PlayerId).ConfigureAwait(false);
    }

    internal static async Task<SharedMatch> OpenAsync(IMatchSession session, string rulesetId, string first, string second)
    {
        var match = new SharedMatch(session, rulesetId, first, second);
        if (await match.PublishAsync().ConfigureAwait(false) is not { } failure) return match;
        await match.DisposeAsync().ConfigureAwait(false);
        throw new InvalidOperationException("The shared match could not be dealt (" + failure.Code + ", " + failure.CorrelationId + ").");
    }

    /// <summary>The whole match, both hands and decks included: for the program that holds the engine, never for a seat.</summary>
    public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => _session.CaptureResultAsync();

    public async ValueTask DisposeAsync()
    {
        _first.Close(); _second.Close();
        await _session.DisposeAsync().ConfigureAwait(false);
    }

    private SharedSeat Other(SharedSeat seat) => seat == _first ? _second : _first;

    private async Task<SessionResult<DecisionRefusal?>> MoveAsync(SharedSeat seat, Func<IMatchSession, Task<SessionResult<DecisionRefusal?>>> move, bool concede = false)
    {
        SessionResult<DecisionRefusal?> result;
        await _moves.WaitAsync().ConfigureAwait(false);
        try
        {
            result = await move(_session).ConfigureAwait(false);
            if (result.Outcome.Kind is OutcomeKind.Refused or OutcomeKind.StaleToken) return result;
            if (result.Outcome.Succeeded) { seat.Accepted(concede); await PublishAsync().ConfigureAwait(false); }
            else Stop(result.Outcome);
        }
        finally { _moves.Release(); }
        // The mover reads its own result when this returns; only the other table has to be told.
        Other(seat).Announce();
        return result;
    }

    /// <summary>Issues the next decision and gives each seat its update. A failure stops the match at both tables, and is returned.</summary>
    private async Task<OperationOutcome?> PublishAsync()
    {
        var advanced = await _session.AdvanceResultAsync().ConfigureAwait(false);
        if (!advanced.Outcome.Succeeded) return Stop(advanced.Outcome);
        var first = await _session.ReadResultAsync(_first.PlayerId, _first.EventCount).ConfigureAwait(false);
        if (!first.Outcome.Succeeded) return Stop(first.Outcome);
        var second = await _session.ReadResultAsync(_second.PlayerId, _second.EventCount).ConfigureAwait(false);
        if (!second.Outcome.Succeeded) return Stop(second.Outcome);
        _first.Add(first.Value!); _second.Add(second.Value!);
        return null;
    }

    /// <summary>The move may have been made without both tables knowing: neither can go on, and trying again could not repair it.</summary>
    private OperationOutcome Stop(OperationOutcome outcome)
    {
        var stopped = outcome with { StateChange = StateChange.MayHaveChanged, TokenValidity = TokenValidity.Invalid, RetrySafe = false };
        _first.Fail(stopped); _second.Fail(stopped);
        return stopped;
    }

    private sealed class SharedSeat(SharedMatch match, string rulesetId, string playerId, string opponentId) : ISharedSeat
    {
        private readonly object _gate = new();
        // Every event so far as this player may see it. Updates keep only where they end, so a read can start at any earlier cursor.
        private readonly List<GameEvent> _events = [];
        private readonly Queue<SeatUpdate> _unseen = new();
        private SeatUpdate? _shown;
        private OperationOutcome? _failure;
        private bool _failureSeen, _closed;

        public SessionId SessionId => match._session.SessionId;
        public string PlayerId => playerId;
        public string RulesetId => rulesetId;
        public event Action? Arrived;
        public bool HasNews { get { lock (_gate) return !_closed && (_unseen.Count > 0 || _failure != null && !_failureSeen); } }
        internal int EventCount { get { lock (_gate) return _events.Count; } }

        internal void Add(SeatUpdate update)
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
        internal void Accepted(bool concede)
        {
            lock (_gate)
            {
                _shown = _shown! with { Decision = null };
                var before = concede ? _unseen.Select(update => update with { Decision = null }).ToArray() : [];
                _unseen.Clear();
                foreach (var update in before) _unseen.Enqueue(update);
            }
        }

        internal void Fail(OperationOutcome outcome) { lock (_gate) _failure ??= outcome; }
        internal void Announce() => Arrived?.Invoke();
        internal bool Close() { lock (_gate) { bool was = _closed; _closed = true; return !was; } }
        private bool Closed { get { lock (_gate) return _closed; } }

        public Task<SessionResult<SessionProgress>> AdvanceResultAsync()
        {
            lock (_gate)
            {
                if (_closed) return Task.FromResult(Gone<SessionProgress>());
                bool stepped = _unseen.TryDequeue(out var next);
                if (stepped) _shown = next;
                else if (_failure is { } failure) { _failureSeen = true; return Task.FromResult(new SessionResult<SessionProgress>(failure)); }
                var status = _shown!.View.Status;
                var progress = new SessionProgress(status, _shown.Decision != null ? playerId : stepped || status == GameStatus.Finished ? null : opponentId);
                return Task.FromResult(new SessionResult<SessionProgress>(SessionResults.Progress(progress), progress));
            }
        }

        public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0)
        {
            lock (_gate)
            {
                if (_closed) return Task.FromResult(Gone<SeatUpdate>());
                var update = _shown!;
                if (viewer != playerId || cursor < 0 || cursor > update.NextEventSequence) return Task.FromResult(NotHere<SeatUpdate>());
                return Task.FromResult(new SessionResult<SeatUpdate>(SessionResults.Success(),
                    update with { Events = _events.GetRange(cursor, update.NextEventSequence - cursor) }));
            }
        }

        public Task<SessionResult<DecisionRefusal?>> SubmitOfferResultAsync(DecisionToken token, ActionId actionId) =>
            SubmitAsync(token, session => session.SubmitOfferResultAsync(token, actionId));
        public Task<SessionResult<DecisionRefusal?>> SubmitResponseResultAsync(DecisionToken token, MatchIntent? response) =>
            SubmitAsync(token, session => session.SubmitResponseResultAsync(token, response));
        public Task<SessionResult<DecisionRefusal?>> ConcedeResultAsync(string viewer) => Closed ? Task.FromResult(Gone<DecisionRefusal?>())
            : viewer != playerId ? Task.FromResult(NotHere<DecisionRefusal?>()) : match.MoveAsync(this, session => session.ConcedeResultAsync(playerId), concede: true);
        public Task<SessionResult<ResponseValidation>> ValidateResponseResultAsync(DecisionToken token, MatchIntent? draft) =>
            Closed ? Task.FromResult(Gone<ResponseValidation>()) : token.ViewerId != playerId ? Task.FromResult(NotHere<ResponseValidation>())
            : match._session.ValidateResponseResultAsync(token, draft);
        /// <summary>Refused: a recording holds both players' cards. The program that holds the match captures it (<see cref="SharedMatch.CaptureResultAsync"/>).</summary>
        public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => Task.FromResult(Closed ? Gone<LocalMatchFile>() : NotHere<LocalMatchFile>());

        private Task<SessionResult<DecisionRefusal?>> SubmitAsync(DecisionToken token, Func<IMatchSession, Task<SessionResult<DecisionRefusal?>>> submit)
        {
            if (Closed) return Task.FromResult(Gone<DecisionRefusal?>());
            if (token.ViewerId == playerId) return match.MoveAsync(this, submit);
            var refusal = DecisionRefusal.FromMessage("session.foreign");
            return Task.FromResult(new SessionResult<DecisionRefusal?>(SessionResults.Refusal(refusal), refusal));
        }

        private static SessionResult<T> Gone<T>() => new(SessionResults.Failure(OutcomeKind.Closed, "session.closed", FailureDomain.None,
            StateChange.Unchanged, TokenValidity.Invalid, false, "failure.closed"));
        private static SessionResult<T> NotHere<T>() => new(SessionResults.Failure(OutcomeKind.Refused, "request.invalid", FailureDomain.Request,
            StateChange.Unchanged, TokenValidity.NotApplicable, false, "failure.request"));

        public async ValueTask DisposeAsync()
        {
            if (Close() && match.Other(this).Closed) await match._session.DisposeAsync().ConfigureAwait(false);
        }
    }
}
