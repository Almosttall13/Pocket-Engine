using System.Net;
using System.Net.Sockets;

namespace PocketEngine.Lan;

/// <summary>A match this player was let into.</summary>
/// <param name="Key">Says to the same host that this is the same guest, for another match.</param>
public sealed record LanJoined(RemoteSeat Seat, string HostName, string Key, IPEndPoint Host);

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
    public static async Task<LanJoined> JoinAsync(IReadOnlyList<IPEndPoint> hosts, LanPlayer player, string? key = null, Action<string>? asked = null, CancellationToken cancellation = default)
    {
        var (connection, host) = await ConnectAsync(hosts, cancellation).ConfigureAwait(false);
        Asked said;
        try
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            patience.CancelAfter(Patience);
            await connection.WriteAsync(Wire.Write(new Hello(Wire.Protocol, player.Name, player.Content, player.Deck, key)), patience.Token).ConfigureAwait(false);
            var answer = await Wire.ReceiveAsync(connection, Wire.GuestLimit, patience.Token).ConfigureAwait(false) ?? throw new JoinException(JoinProblem.Left);
            said = Wire.Read<HostMessage>(answer) switch
            {
                Refused refused => throw new JoinException(refused.Problem),
                Asked { Key: not null } message => message,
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
        try { return new(await RemoteSeat.JoinAsync(connection, cancellation).ConfigureAwait(false), name, said.Key, host); }
        catch (InvalidDataException error) { throw new JoinException(JoinProblem.NoMatch, error); }
        catch (Exception error) when (error is IOException or ObjectDisposedException) { throw new JoinException(JoinProblem.Left, error); }
    }

    private static async Task<(Stream, IPEndPoint)> ConnectAsync(IReadOnlyList<IPEndPoint> hosts, CancellationToken cancellation)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        patience.CancelAfter(Patience);
        var tries = hosts.Select(host => (Host: host, Connection: LanConnection.ConnectAsync(host.Address, host.Port, patience.Token))).ToList();
        (Stream, IPEndPoint)? first = null;
        while (tries.Count > 0)
        {
            await Task.WhenAny(tries.Select(t => t.Connection)).ConfigureAwait(false);
            foreach (var done in tries.Where(t => t.Connection.IsCompleted).ToArray())
            {
                tries.Remove(done);
                try
                {
                    var connection = await done.Connection.ConfigureAwait(false);
                    if (first == null) { first = (connection, done.Host); await patience.CancelAsync().ConfigureAwait(false); }
                    else await connection.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception error) when (error is SocketException or OperationCanceledException) { /* Another address may answer. */ }
            }
        }
        if (cancellation.IsCancellationRequested)
        {
            if (first is var (unwanted, _)) await unwanted.DisposeAsync().ConfigureAwait(false);
            throw new OperationCanceledException(cancellation);
        }
        return first ?? throw new JoinException(JoinProblem.NoAnswer);
    }
}
