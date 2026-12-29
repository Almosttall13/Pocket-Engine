using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using PocketEngine.Presentation;

namespace PocketEngine.Lan;

/// <summary>Waits for guests on this device. It listens from when it is made until it is disposed; the connections it accepted live on.</summary>
public sealed class LanListener : IDisposable
{
    private readonly TcpListener _listener;

    /// <summary>Listens on one of this device's addresses, or on all of them (<see cref="IPAddress.Any"/>). Port 0 takes any free one.</summary>
    public LanListener(IPAddress address, int port = 0)
    {
        _listener = new(address, port);
        _listener.Start();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>The next guest's connection, for <see cref="SeatHost.Serve"/>.</summary>
    public async Task<Stream> AcceptAsync(CancellationToken cancellation = default) =>
        LanConnection.Open(await _listener.AcceptSocketAsync(cancellation).ConfigureAwait(false));

    public void Dispose() => _listener.Stop();
}

public static class LanConnection
{
    /// <summary>A connection to a host, for <see cref="RemoteSeat.JoinAsync"/>. Throws <see cref="SocketException"/> when nobody answers there.</summary>
    public static async Task<Stream> ConnectAsync(IPAddress address, int port, CancellationToken cancellation = default)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try { await socket.ConnectAsync(address, port, cancellation).ConfigureAwait(false); }
        catch { socket.Dispose(); throw; }
        return Open(socket);
    }

    /// <summary>Tries a host's addresses at the same time and takes the one that answers first. Throws <see cref="SocketException"/> when nobody does before this is cancelled.</summary>
    internal static async Task<(Stream Connection, IPEndPoint Host)> ConnectAsync(IReadOnlyList<IPEndPoint> hosts, CancellationToken cancellation)
    {
        using var search = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var tries = hosts.Select(host => (Host: host, Connection: ConnectAsync(host.Address, host.Port, search.Token))).ToList();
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
                    if (first == null) { first = (connection, done.Host); await search.CancelAsync().ConfigureAwait(false); }
                    else await connection.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception error) when (error is SocketException or OperationCanceledException) { /* Another address may answer. */ }
            }
        }
        return first ?? throw new SocketException((int)SocketError.HostUnreachable);
    }

    /// <summary>The code of the outcome a table stops with when its connection is gone.</summary>
    public const string LostCode = "connection.lost";
    /// <summary>The match may have moved on without the table, so nothing on it counts any more.</summary>
    internal static OperationOutcome Lost() => new(OutcomeKind.InfrastructureFailure, LostCode, FailureDomain.Infrastructure, StateChange.MayHaveChanged, TokenValidity.Invalid, false,
        MessageRef.Create("failure.infrastructure"), Guid.NewGuid().ToString("N"));

    internal static NetworkStream Open(Socket socket)
    {
        socket.NoDelay = true; // each message is a whole move: send it now instead of waiting for more
        // While the host's player thinks about a visitor nothing is sent, and a device that is gone would never be noticed. The match itself has its own watch (LanLine).
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 5);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 2);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 4);
        }
        catch (SocketException error) { Trace.TraceWarning("The connection is not watched by the system: {0}", error.Message); }
        return new(socket, ownsSocket: true);
    }
}
