using System.Diagnostics;
using System.Text.Json;
using PocketEngine.App;
using PocketEngine.Presentation;

namespace PocketEngine.Lan;

/// <summary>
/// The host's end of a connection: it plays one seat of a <see cref="SharedMatch"/> for the guest there. Every update of the seat goes out as it comes, and every request
/// is made for this seat's player, whatever the message says. A message that cannot be read is refused and the match goes on.
/// <para>It owns the connection but not the seat: when the connection ends the seat stays open, and what happens to the match is the caller's to decide.</para>
/// </summary>
public sealed class SeatHost : IAsyncDisposable
{
    private readonly ISharedSeat _seat;
    private readonly Stream _connection;
    /// <summary>Held while updates are taken from the seat and sent, and while a move is made, so that the guest gets them in order.</summary>
    private readonly SemaphoreSlim _turn = new(1);
    private readonly SemaphoreSlim _sending = new(1);
    private int _cursor;

    private SeatHost(ISharedSeat seat, Stream connection)
    {
        _seat = seat; _connection = connection;
        Ended = Task.Run(RunAsync);
    }

    /// <summary>Starts to play <paramref name="seat"/> for the guest at the other end of <paramref name="connection"/>. The seat must be new: no table may have read it.</summary>
    public static SeatHost Serve(ISharedSeat seat, Stream connection) => new(seat, connection);

    /// <summary>Completes, without an error, when the connection has ended for any reason.</summary>
    public Task Ended { get; }

    private async Task RunAsync()
    {
        try
        {
            await _turn.WaitAsync().ConfigureAwait(false);
            try
            {
                _seat.Arrived += Push;
                await SendAsync(new Welcome(Wire.Protocol, _seat.PlayerId, _seat.RulesetId, await ReadSeatAsync().ConfigureAwait(false))).ConfigureAwait(false);
            }
            finally { _turn.Release(); }
            Push(); // what came before this listened
            while (await Wire.ReceiveAsync(_connection, Wire.GuestLimit).ConfigureAwait(false) is { } message)
                await AnswerAsync(message).ConfigureAwait(false);
        }
        catch (Exception error) { Trace.TraceWarning("The connection to the guest ended: {0}", error.Message); }
        finally
        {
            _seat.Arrived -= Push;
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void Push() => _ = PushAsync(Stopwatch.GetTimestamp());

    /// <summary>Sends the guest what the seat has and the guest has not.</summary>
    /// <param name="since">When it was there to be sent, to time its way.</param>
    internal async Task PushAsync(long? since = null)
    {
        try
        {
            await _turn.WaitAsync().ConfigureAwait(false);
            try
            {
                var (updates, stopped) = await TakeAsync().ConfigureAwait(false);
                foreach (var update in updates) await SendAsync(new Moved(update), since).ConfigureAwait(false);
                if (stopped != null) await SendAsync(new Stopped(stopped)).ConfigureAwait(false);
            }
            finally { _turn.Release(); }
        }
        catch (Exception error)
        {
            // The guest missed an update, so it cannot go on from here: ending the connection also ends the loop that reads it.
            Trace.TraceWarning("An update did not reach the guest: {0}", error.Message);
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Every update the seat has and the guest has not.</summary>
    private async Task<(List<WireUpdate> Updates, OperationOutcome? Stopped)> TakeAsync()
    {
        var updates = new List<WireUpdate>();
        while (_seat.HasNews)
        {
            var advanced = await _seat.AdvanceResultAsync().ConfigureAwait(false);
            if (!advanced.Outcome.Succeeded) return (updates, advanced.Outcome);
            updates.Add(await ReadSeatAsync().ConfigureAwait(false));
        }
        return (updates, null);
    }

    private async Task<WireUpdate> ReadSeatAsync()
    {
        var read = await _seat.ReadResultAsync(_seat.PlayerId, _cursor).ConfigureAwait(false);
        if (read.Value is not { } update) throw new InvalidOperationException("The seat could not be read (" + read.Outcome.Code + ").");
        _cursor = update.NextEventSequence;
        return WireUpdate.Of(update);
    }

    private async Task AnswerAsync(byte[] message)
    {
        GuestMessage request; MatchIntent? intent;
        try
        {
            request = Wire.Read<GuestMessage>(message);
            intent = request switch { Submit submit => submit.Answer?.ToIntent(), Validate validate => validate.Answer?.ToIntent(), _ => null };
        }
        catch (JsonException) { await SendAsync(new Reply(0, SeatFeed.Refused<object>().Outcome)).ConfigureAwait(false); return; }
        switch (request)
        {
            case Validate validate:
                var validation = await _seat.ValidateResponseResultAsync(Token(validate.Decision), intent).ConfigureAwait(false);
                await SendAsync(new Reply(validate.Id, validation.Outcome, Validation: validation.Value)).ConfigureAwait(false);
                break;
            case Submit submit:
                // Checked before it is made. When the check itself fails the match stops (SharedMatch), and the guest hears that from this reply and from the seat.
                var check = await _seat.ValidateResponseResultAsync(Token(submit.Decision), intent).ConfigureAwait(false);
                if (!check.Outcome.Succeeded && check.Outcome.Kind != OutcomeKind.StaleToken) await SendAsync(new Reply(submit.Id, check.Outcome)).ConfigureAwait(false);
                else await MoveAsync(submit.Id, () => _seat.SubmitResponseResultAsync(Token(submit.Decision), intent)).ConfigureAwait(false);
                break;
            default:
                await MoveAsync(request.Id, () => _seat.ConcedeResultAsync(_seat.PlayerId)).ConfigureAwait(false);
                break;
        }
    }

    private DecisionToken Token(long decision) => new(_seat.SessionId, decision, _seat.PlayerId);

    private async Task MoveAsync(long id, Func<Task<SessionResult<DecisionRefusal?>>> move)
    {
        await _turn.WaitAsync().ConfigureAwait(false);
        try
        {
            var result = await move().ConfigureAwait(false);
            if (result.Outcome.Kind is OutcomeKind.Refused or OutcomeKind.StaleToken) { await SendAsync(new Reply(id, result.Outcome, result.Value)).ConfigureAwait(false); return; }
            var (updates, stopped) = await TakeAsync().ConfigureAwait(false);
            // Sent before the turn ends: a later update must not overtake the ones in this reply.
            await SendAsync(new Reply(id, result.Outcome, Updates: updates, Stopped: stopped)).ConfigureAwait(false);
        }
        finally { _turn.Release(); }
    }

    private async Task SendAsync(HostMessage message, long? since = null)
    {
        var bytes = Wire.Write(message);
        await _sending.WaitAsync().ConfigureAwait(false);
        try { await (_connection is LanLine line ? line.Write(bytes, since) : _connection.WriteAsync(bytes)).ConfigureAwait(false); }
        finally { _sending.Release(); }
    }

    /// <summary>Tells the guest whether the host's player waits for another match. A guest who has gone does not hear it.</summary>
    internal async Task WishAsync(bool wanted)
    {
        try { await SendAsync(new Again(wanted)).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or ObjectDisposedException) { Trace.TraceWarning("The guest could not be asked for another match: {0}", error.Message); }
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync().ConfigureAwait(false);
        await Ended.ConfigureAwait(false);
    }
}
