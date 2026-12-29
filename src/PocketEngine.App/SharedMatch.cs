using PocketEngine.Engine;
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

    /// <summary>Why the match cannot go on, once it cannot. Set while <see cref="_moves"/> is held.</summary>
    private OperationOutcome? _stopped;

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

    /// <summary>Whether the match has a result.</summary>
    public bool IsOver => _over;
    private volatile bool _over;

    /// <summary>Ends a match without a result that cannot go on for a reason outside it, such as a player who is gone. Both tables are told. One that is over stays as it is.</summary>
    public async Task StopAsync(OperationOutcome outcome)
    {
        await _moves.WaitAsync().ConfigureAwait(false);
        try { if (_over) return; Stop(outcome); }
        finally { _moves.Release(); }
        _first.Announce(); _second.Announce();
    }

    /// <summary>The player at this seat has left, which counts as conceding, also when their table has closed the seat already. A match that is over or stopped stays as it is.</summary>
    public async Task LeaveAsync(ISharedSeat seat)
    {
        if (_over) return;
        var leaving = seat == _first ? _first : seat == _second ? _second : throw new ArgumentException("Not a seat of this match.", nameof(seat));
        await MoveAsync(leaving, session => session.ConcedeResultAsync(leaving.PlayerId), concede: true).ConfigureAwait(false);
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
            if (_stopped is { } stopped) return new(stopped);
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

    /// <summary>
    /// Checks a draft. A draft that is wrong or late is refused, and changes nothing. When the check itself fails, the session can no longer be relied on to judge an answer, so
    /// the match stops at both tables, the one that asked included.
    /// </summary>
    private async Task<SessionResult<ResponseValidation>> CheckAsync(DecisionToken token, MatchIntent? draft)
    {
        var result = await _session.ValidateResponseResultAsync(token, draft).ConfigureAwait(false);
        if (result.Outcome.Succeeded || result.Outcome.Kind is OutcomeKind.Refused or OutcomeKind.StaleToken or OutcomeKind.Closed) return result;
        OperationOutcome stopped;
        await _moves.WaitAsync().ConfigureAwait(false);
        try { stopped = Stop(result.Outcome); }
        finally { _moves.Release(); }
        _first.Announce(); _second.Announce();
        return new(stopped);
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
        _over = first.Value!.View.Status == GameStatus.Finished;
        _first.Add(first.Value!); _second.Add(second.Value!);
        return null;
    }

    /// <summary>The move may have been made without both tables knowing: neither can go on, and trying again could not repair it.</summary>
    private OperationOutcome Stop(OperationOutcome outcome)
    {
        if (_stopped != null) return _stopped;
        var stopped = _stopped = outcome with { StateChange = StateChange.MayHaveChanged, TokenValidity = TokenValidity.Invalid, RetrySafe = false };
        _first.Fail(stopped); _second.Fail(stopped);
        return stopped;
    }

    private sealed class SharedSeat(SharedMatch match, string rulesetId, string playerId, string opponentId) : ISharedSeat
    {
        private readonly SeatFeed _feed = new(playerId, opponentId);

        public SessionId SessionId => match._session.SessionId;
        public string PlayerId => playerId;
        public string RulesetId => rulesetId;
        public event Action? Arrived;
        public bool HasNews => _feed.HasNews;
        internal int EventCount => _feed.EventCount;

        internal void Add(SeatUpdate update) => _feed.Add(update);
        internal void Accepted(bool concede) => _feed.Accepted(concede);
        internal void Fail(OperationOutcome outcome) => _feed.Fail(outcome);
        internal void Announce() => Arrived?.Invoke();
        internal bool Close() => _feed.Close();

        public Task<SessionResult<SessionProgress>> AdvanceResultAsync() => Task.FromResult(_feed.Advance());
        public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0) => Task.FromResult(_feed.Read(viewer, cursor));

        public Task<SessionResult<DecisionRefusal?>> SubmitOfferResultAsync(DecisionToken token, ActionId actionId) =>
            SubmitAsync(token, session => session.SubmitOfferResultAsync(token, actionId));
        public Task<SessionResult<DecisionRefusal?>> SubmitResponseResultAsync(DecisionToken token, MatchIntent? response) =>
            SubmitAsync(token, session => session.SubmitResponseResultAsync(token, response));
        public Task<SessionResult<DecisionRefusal?>> ConcedeResultAsync(string viewer) => _feed.IsClosed ? Task.FromResult(SeatFeed.Closed<DecisionRefusal?>())
            : viewer != playerId ? Task.FromResult(SeatFeed.Refused<DecisionRefusal?>()) : match.MoveAsync(this, session => session.ConcedeResultAsync(playerId), concede: true);
        public Task<SessionResult<ResponseValidation>> ValidateResponseResultAsync(DecisionToken token, MatchIntent? draft) =>
            _feed.IsClosed ? Task.FromResult(SeatFeed.Closed<ResponseValidation>()) : token.ViewerId != playerId ? Task.FromResult(SeatFeed.Refused<ResponseValidation>())
            : match.CheckAsync(token, draft);
        /// <summary>Refused: a recording holds both players' cards. The program that holds the match captures it (<see cref="SharedMatch.CaptureResultAsync"/>).</summary>
        public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => Task.FromResult(_feed.IsClosed ? SeatFeed.Closed<LocalMatchFile>() : SeatFeed.Refused<LocalMatchFile>());

        private Task<SessionResult<DecisionRefusal?>> SubmitAsync(DecisionToken token, Func<IMatchSession, Task<SessionResult<DecisionRefusal?>>> submit) =>
            _feed.IsClosed ? Task.FromResult(SeatFeed.Closed<DecisionRefusal?>())
            : token.ViewerId == playerId ? match.MoveAsync(this, submit) : Task.FromResult(SeatFeed.Foreign());

        public async ValueTask DisposeAsync()
        {
            if (Close() && match.Other(this)._feed.IsClosed) await match._session.DisposeAsync().ConfigureAwait(false);
        }
    }
}
