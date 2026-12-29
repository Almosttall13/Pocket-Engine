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

    /// <summary>The code of the outcome a table stops with when its connection is gone.</summary>
    public const string LostCode = "connection.lost";
    /// <summary>The match may have moved on without the table, so nothing on it counts any more.</summary>
    internal static OperationOutcome Lost() => new(OutcomeKind.InfrastructureFailure, LostCode, FailureDomain.Infrastructure, StateChange.MayHaveChanged, TokenValidity.Invalid, false,
        MessageRef.Create("failure.infrastructure"), Guid.NewGuid().ToString("N"));

    internal static NetworkStream Open(Socket socket)
    {
        socket.NoDelay = true; // each message is a whole move: send it now instead of waiting for more
        return new(socket, ownsSocket: true);
    }
}
