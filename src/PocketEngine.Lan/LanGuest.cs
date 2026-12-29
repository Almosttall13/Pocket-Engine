using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace PocketEngine.Lan;

/// <summary>A match this player was let into.</summary>
/// <param name="Key">Says to the same host that this is the same guest, for another match.</param>
/// <param name="Line">The way to the host, which comes back by itself when the connection is lost.</param>
public sealed record LanJoined(RemoteSeat Seat, string HostName, string Key, IPEndPoint Host, LanLine Line);

/// <summary>Asks a host for a seat (<see cref="LanHost"/>).</summary>
public static class LanGuest
{
    /// <summary>How long a host has to answer, twice: to take the connection, and to say that it was asked. How long its player then thinks is up to them.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(6);

    /// <summary>
    /// Tries the host's addresses at the same time and asks the one that answers first. Throws <see cref="JoinException"/>.
    /// </summary>
    /// <param name="key">From the last match with this host, for another one.</param>
    /// <param name="asked">Called with the host's name once its player has been asked. From any thread.</param>
    public static async Task<LanJoined> JoinAsync(IReadOnlyList<IPEndPoint> hosts, LanPlayer player, string? key = null, Action<string>? asked = null, CancellationToken cancellation = default,
        LanTiming? timing = null)
    {
        var (connection, host) = await ConnectAsync(hosts, cancellation).ConfigureAwait(false);
        Asked said;
        try
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            patience.CancelAfter(Patience);
            await connection.WriteAsync(Wire.Write<VisitorMessage>(new Hello(Wire.Protocol, player.Name, player.Content, player.Deck, key)), patience.Token).ConfigureAwait(false);
            var answer = await Wire.ReceiveAsync(connection, Wire.GuestLimit, patience.Token).ConfigureAwait(false) ?? throw new JoinException(JoinProblem.Left);
            said = Wire.Read<HostMessage>(answer) switch
            {
                Refused refused => throw new JoinException(refused.Problem),
                Asked { Key: not null, Line: not null } message => message,
                _ => throw new InvalidDataException("The host did not answer the question."),
            };
        }
        catch (Exception error)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw error switch
            {
                OperationCanceledException when cancellation.IsCancellationRequested => error,
                JoinException => error,
                IOException or ObjectDisposedException when error is not InvalidDataException => new JoinException(JoinProblem.Left, error),
                _ => new JoinException(JoinProblem.NoMatch, error),
            };
        }
        string name = LanPlayer.CleanName(said.HostName);
        asked?.Invoke(name);
        LanLine? line = null;
        try
        {
            line = await HearAsync(connection, said.Line, [host, .. hosts.Where(other => !other.Equals(host))], timing ?? LanTiming.Default, cancellation).ConfigureAwait(false);
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            // Without a connection it is not known whether there is a match to wait for.
            if (line.Away != null) patience.CancelAfter(Patience);
            return new(await RemoteSeat.JoinAsync(line, patience.Token).ConfigureAwait(false), name, said.Key, host, line);
        }
        catch (JsonException error) { throw new JoinException(JoinProblem.NoMatch, error); }
        catch (OperationCanceledException error) when (!cancellation.IsCancellationRequested) { throw new JoinException(JoinProblem.Left, error); }
        catch (InvalidDataException error) { throw new JoinException(JoinProblem.NoMatch, error); }
        catch (Exception error) when (error is IOException or ObjectDisposedException) { throw new JoinException(JoinProblem.Left, error); }
    }

    private static async Task<(Stream, IPEndPoint)> ConnectAsync(IReadOnlyList<IPEndPoint> hosts, CancellationToken cancellation)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        patience.CancelAfter(Patience);
        (Stream Connection, IPEndPoint) found;
        try { found = await LanConnection.ConnectAsync(hosts, patience.Token).ConfigureAwait(false); }
        catch (SocketException error) { cancellation.ThrowIfCancellationRequested(); throw new JoinException(JoinProblem.NoAnswer, error); }
        if (!cancellation.IsCancellationRequested) return found;
        await found.Connection.DisposeAsync().ConfigureAwait(false);
        throw new OperationCanceledException(cancellation);
    }

    /// <summary>
    /// Waits for the host's player, and opens the match's line once they said yes. When the connection is lost meanwhile the answer may have been lost with it: the line then
    /// finds out whether there is a match.
    /// </summary>
    private static async Task<LanLine> HearAsync(Stream connection, string line, IReadOnlyList<IPEndPoint> hosts, LanTiming timing, CancellationToken cancellation)
    {
        try
        {
            switch (await Wire.ReceiveAsync(connection, Wire.GuestLimit, cancellation).ConfigureAwait(false) is { } answer ? Wire.Read<HostMessage>(answer) : null)
            {
                case LetIn: return LanLine.ForGuest(line, connection, hosts, timing);
                case Refused refused: throw new JoinException(refused.Problem);
                case null: throw new JoinException(JoinProblem.Left); // hung up, not lost
                default: throw new InvalidDataException("The host did not answer the question.");
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException && error is not InvalidDataException) { /* Lost. */ }
        catch { await connection.DisposeAsync().ConfigureAwait(false); throw; }
        await connection.DisposeAsync().ConfigureAwait(false);
        return LanLine.ForGuest(line, null, hosts, timing);
    }
}
