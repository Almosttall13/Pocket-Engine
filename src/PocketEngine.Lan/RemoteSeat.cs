using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using PocketEngine.App;
using PocketEngine.Presentation;

namespace PocketEngine.Lan;

/// <summary>
/// The guest's end of a connection: a seat of a match that is played in another program (<see cref="SeatHost"/>). A table joins it like a seat in its own program. It has no
/// engine and no cards but the ones its player may see; every choice is sent to the host, which decides.
/// <para>When the connection is lost the table stops as it does for an engine failure, unless the match was already over.</para>
/// </summary>
public sealed class RemoteSeat : ISharedSeat
{
    private sealed record Request(TaskCompletionSource<Reply?> Answered, bool Move, bool Concede, long Since, int Losses);

    private readonly Stream _connection;
    private readonly SeatFeed _feed;
    private readonly SemaphoreSlim _sending = new(1);
    private readonly ConcurrentDictionary<long, Request> _requests = new();
    private readonly Task _receiving;
    private long _lastRequest, _revision;
    private bool _over;
    private volatile OperationOutcome? _lost;

    public SessionId SessionId { get; } = SessionIdentity.Create();
    public string PlayerId { get; }
    public string RulesetId { get; }
    public bool HasNews => _feed.HasNews;
    public event Action? Arrived;
    /// <summary>How long it took until the host had accepted each of this player's moves. One during which the connection was lost does not count.</summary>
    public LanTimes Answers { get; } = new();
    /// <summary>The match is over and the host's player waits for another one.</summary>
    public bool HostWaits { get; private set; }
    /// <summary><see cref="HostWaits"/> changed. From any thread.</summary>
    public event Action? HostWaitsChanged;

    private RemoteSeat(Stream connection, Welcome welcome)
    {
        _connection = connection;
        PlayerId = welcome.PlayerId; RulesetId = welcome.RulesetId;
        _feed = new(PlayerId, welcome.Update.View.OpponentOf(PlayerId).PlayerId);
        Add(welcome.Update);
        _receiving = Task.Run(ReceiveAsync);
    }

    /// <summary>
    /// Takes the seat the host offers over this connection, which belongs to the seat from here on: it is closed with it, and when this fails. Throws
    /// <see cref="InvalidDataException"/> when the other end is not a host this program can play with, and
    /// <see cref="JoinException"/> when the host says no.
    /// </summary>
    public static async Task<RemoteSeat> JoinAsync(Stream connection, CancellationToken cancellation = default)
    {
        try
        {
            var message = await Wire.ReceiveAsync(connection, Wire.HostLimit, cancellation).ConfigureAwait(false) ?? throw new EndOfStreamException();
            var said = Wire.Read<HostMessage>(message);
            if (said is Refused refused) throw new JoinException(refused.Problem);
            if (said is not Welcome { PlayerId: not null, RulesetId: not null, Update.View.Players: not null } welcome)
                throw new InvalidDataException("The host did not offer a seat.");
            if (welcome.Protocol != Wire.Protocol) throw new InvalidDataException("The host speaks protocol " + welcome.Protocol + ", not " + Wire.Protocol + ".");
            return new(connection, welcome);
        }
        catch (Exception error)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            if (error is JsonException) throw new InvalidDataException("The other end is not a host.", error);
            throw;
        }
    }

    private void Add(WireUpdate update)
    {
        _feed.Add(update.ToUpdate(SessionId, PlayerId, _feed.EventCount, _revision));
        _revision = update.Revision;
        _over = update.View.Status == Model.GameStatus.Finished;
    }

    private async Task ReceiveAsync()
    {
        try
        {
            while (await Wire.ReceiveAsync(_connection, Wire.HostLimit).ConfigureAwait(false) is { } message)
                switch (Wire.Read<HostMessage>(message))
                {
                    case Moved moved: Add(moved.Update); Arrived?.Invoke(); break;
                    case Stopped stopped: _feed.Fail(stopped.Outcome); Arrived?.Invoke(); break;
                    case Reply reply: Accept(reply); break;
                    case Again again: HostWaits = again.Wanted; HostWaitsChanged?.Invoke(); break;
                    default: throw new InvalidDataException("The host sent a second welcome.");
                }
            Trace.TraceWarning("The host closed the connection.");
        }
        catch (Exception error) { Trace.TraceWarning("The connection to the host ended: {0}", error.Message); }
        finally
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            var lost = _lost = LanConnection.Lost();
            if (!_over) _feed.Fail(lost);
            foreach (long id in _requests.Keys) if (_requests.TryRemove(id, out var request)) request.Answered.TrySetResult(null);
            Arrived?.Invoke();
            if (HostWaits) { HostWaits = false; HostWaitsChanged?.Invoke(); }
        }
    }

    private void Accept(Reply reply)
    {
        // Id 0 answers a message the host could not read, and this seat waits for none of those.
        if (!_requests.TryRemove(reply.Id, out var request)) return;
        if (request.Move && reply.Outcome.Succeeded)
        {
            _feed.Accepted(request.Concede);
            if (request.Losses == Losses) Answers.Add(request.Since);
        }
        foreach (var update in reply.Updates ?? []) Add(update);
        if (reply.Stopped != null) _feed.Fail(reply.Stopped);
        request.Answered.TrySetResult(reply);
        // The table that asked reads its own move itself; the other player's may have come with it.
        if (reply.Updates?.Count > 1) Arrived?.Invoke();
    }

    /// <summary>The host's reply, or null when the connection is lost: then it is not known whether the request arrived.</summary>
    private async Task<Reply?> AskAsync(Func<long, GuestMessage> message, bool move = false, bool concede = false)
    {
        long id = Interlocked.Increment(ref _lastRequest);
        var request = new Request(new(TaskCreationOptions.RunContinuationsAsynchronously), move, concede, Stopwatch.GetTimestamp(), (_connection as LanLine)?.Away == null ? Losses : -1);
        _requests[id] = request;
        if (_lost != null) { _requests.TryRemove(id, out _); return null; }
        try
        {
            var bytes = Wire.Write(message(id));
            await _sending.WaitAsync().ConfigureAwait(false);
            try { await _connection.WriteAsync(bytes).ConfigureAwait(false); }
            finally { _sending.Release(); }
        }
        // The receiving end notices too, and answers every open request; closing the connection makes sure of it.
        catch (Exception error) when (error is IOException or ObjectDisposedException) { await _connection.DisposeAsync().ConfigureAwait(false); }
        return await request.Answered.Task.ConfigureAwait(false);
    }

    /// <summary>How often the connection was lost. A request made while it is away has no such number to compare with.</summary>
    private int Losses => (_connection as LanLine)?.Losses ?? 0;

    private SessionResult<T> Lost<T>() => _feed.IsClosed ? SeatFeed.Closed<T>() : new(_lost!);

    public Task<SessionResult<SessionProgress>> AdvanceResultAsync() => Task.FromResult(_feed.Advance());
    public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0) => Task.FromResult(_feed.Read(viewer, cursor));

    public Task<SessionResult<DecisionRefusal?>> SubmitOfferResultAsync(DecisionToken token, ActionId actionId) => SubmitResponseResultAsync(token, new SelectActionIntent(actionId));

    public Task<SessionResult<DecisionRefusal?>> SubmitResponseResultAsync(DecisionToken token, MatchIntent? response) =>
        _feed.IsClosed ? Task.FromResult(SeatFeed.Closed<DecisionRefusal?>())
        : token.ViewerId != PlayerId ? Task.FromResult(SeatFeed.Foreign())
        : token.SessionId != SessionId ? Task.FromResult(SeatFeed.Stale())
        : MoveAsync(id => new Submit(id, token.DecisionId, Answer.Of(response)));

    public Task<SessionResult<DecisionRefusal?>> ConcedeResultAsync(string viewer) =>
        _feed.IsClosed ? Task.FromResult(SeatFeed.Closed<DecisionRefusal?>())
        : viewer != PlayerId ? Task.FromResult(SeatFeed.Refused<DecisionRefusal?>())
        : MoveAsync(id => new Concede(id), concede: true);

    private async Task<SessionResult<DecisionRefusal?>> MoveAsync(Func<long, GuestMessage> message, bool concede = false) =>
        await AskAsync(message, move: true, concede).ConfigureAwait(false) is { } reply ? new(reply.Outcome, reply.Refusal) : Lost<DecisionRefusal?>();

    public async Task<SessionResult<ResponseValidation>> ValidateResponseResultAsync(DecisionToken token, MatchIntent? draft)
    {
        if (_feed.IsClosed) return SeatFeed.Closed<ResponseValidation>();
        if (token.ViewerId != PlayerId) return SeatFeed.Refused<ResponseValidation>();
        if (token.SessionId != SessionId) return new(SeatFeed.Stale().Outcome);
        return await AskAsync(id => new Validate(id, token.DecisionId, Answer.Of(draft))).ConfigureAwait(false) is { } reply ? new(reply.Outcome, reply.Validation) : Lost<ResponseValidation>();
    }

    /// <summary>Refused: a recording holds both players' cards, and only the host has it.</summary>
    public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => Task.FromResult(_feed.IsClosed ? SeatFeed.Closed<LocalMatchFile>() : SeatFeed.Refused<LocalMatchFile>());

    /// <summary>After the result: closes the connection, so that the host hears that this player wants no other match. The table keeps the board it shows.</summary>
    public ValueTask HangUpAsync() => _connection.DisposeAsync();

    /// <summary>Leaves: the connection closes, and the host is told nothing more than that.</summary>
    public async ValueTask DisposeAsync()
    {
        _feed.Close();
        await _connection.DisposeAsync().ConfigureAwait(false);
        await _receiving.ConfigureAwait(false);
    }
}
