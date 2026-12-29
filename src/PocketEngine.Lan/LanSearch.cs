using System.Collections.Immutable;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace PocketEngine.Lan;

/// <summary>A match someone on this network hosts and waits for a guest at.</summary>
/// <param name="Id">Tells two hosts with the same name apart.</param>
/// <param name="Code">Every address it answered from, for <see cref="LanCode.ReadAll"/>.</param>
public sealed record LanMatch(string Id, string HostName, string Code);

/// <summary>
/// The two packets that find a match without a code (Milestone 11, phase N5). A guest asks the whole network and hosts answer that guest alone, so a player who only joins
/// never listens, and Windows asks them nothing. A question goes to each of <see cref="LanCode.Ports"/>, and a host answers from the one it hosts on: where an answer comes
/// from is where the match is. The packets do not change between versions, so that an old host is still found, and joining it says to update.
/// </summary>
internal static class LanBeacon
{
    private static readonly byte[] Question = "PocketEngine:who"u8.ToArray(), Reply = "PocketEngine:me "u8.ToArray();
    /// <summary>The bytes of the search's own mark, which an answer repeats, and of the host's.</summary>
    public const int MarkLength = 16;
    /// <summary>Longer than any answer: a name has at most <see cref="LanPlayer.NameLength"/> letters of at most 12 characters.</summary>
    public const int MostBytes = 1024;

    public static byte[] Ask(byte[] search) => [.. Question, .. search];
    /// <summary>The mark of the search that asks, or null for anything else.</summary>
    public static byte[]? Asked(ReadOnlySpan<byte> packet) => packet.Length == Question.Length + MarkLength && packet.StartsWith(Question) ? packet[Question.Length..].ToArray() : null;
    public static byte[] Answer(byte[] search, byte[] host, string name) => [.. Reply, .. search, .. host, .. Encoding.UTF8.GetBytes(name)];
    /// <summary>The host that answers this search, or null for anything else.</summary>
    public static (string Id, string Name)? Answered(ReadOnlySpan<byte> packet, byte[] search)
    {
        int start = Reply.Length + MarkLength;
        if (packet.Length < start + MarkLength || !packet.StartsWith(Reply) || !packet[Reply.Length..start].SequenceEqual(search)) return null;
        string name = LanPlayer.CleanName(Encoding.UTF8.GetString(packet[(start + MarkLength)..]));
        return (Convert.ToHexString(packet.Slice(start, MarkLength)), name.Length == 0 ? "?" : name);
    }

    /// <summary>Takes packets until it is cancelled or the socket is closed.</summary>
    public static async Task ReceiveAsync(Socket socket, Func<ReadOnlyMemory<byte>, IPEndPoint, Task> take, CancellationToken cancellation)
    {
        var buffer = new byte[MostBytes];
        while (!cancellation.IsCancellationRequested)
            try
            {
                var got = await socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), cancellation).ConfigureAwait(false);
                await take(buffer.AsMemory(0, got.ReceivedBytes), (IPEndPoint)got.RemoteEndPoint).ConfigureAwait(false);
            }
            catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException) { return; }
            // Windows says here that an earlier packet found nobody, or that one was too long. The pause is for an error that stays.
            catch (SocketException) { try { await Task.Delay(20, cancellation).ConfigureAwait(false); } catch (OperationCanceledException) { return; } }
    }
}

/// <summary>Answers guests who look for a match, on the port it is hosted on, until it is disposed.</summary>
internal sealed class LanAnswers : IAsyncDisposable
{
    private readonly byte[] _id = RandomNumberGenerator.GetBytes(LanBeacon.MarkLength);
    private readonly CancellationTokenSource _closing = new();
    private readonly Socket _socket;
    private readonly Task _answering;

    private LanAnswers(Socket socket, string name, Func<bool> open)
    {
        _socket = socket;
        _answering = Task.Run(() => LanBeacon.ReceiveAsync(socket, async (packet, from) =>
        {
            if (LanBeacon.Asked(packet.Span) is { } search && open()) await socket.SendToAsync(LanBeacon.Answer(search, _id, name), SocketFlags.None, from, _closing.Token).ConfigureAwait(false);
        }, _closing.Token));
    }

    /// <summary>Null when something else has the port: the match is then not in the list, and its code still works.</summary>
    /// <param name="open">Whether someone could join now.</param>
    public static LanAnswers? Open(IPAddress address, int port, string name, Func<bool> open)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try { socket.Bind(new IPEndPoint(address, port)); }
        catch (SocketException error) { socket.Dispose(); Trace.TraceWarning("The match cannot be found without its code: {0}", error.Message); return null; }
        return new(socket, name, open);
    }

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync().ConfigureAwait(false);
        _socket.Dispose();
        await _answering.ConfigureAwait(false);
    }
}

/// <summary>Looks for matches on this device's networks from when it is started until it is disposed, asking again every second.</summary>
public sealed class LanSearch : IAsyncDisposable
{
    /// <summary>How often it asks, and how long a host who no longer answers stays: three questions may get lost.</summary>
    internal static readonly TimeSpan Every = TimeSpan.FromSeconds(1), Patience = TimeSpan.FromSeconds(3.5);
    /// <summary>The most addresses remembered, whatever a network sends.</summary>
    private const int Most = 32;

    private sealed record Way(IPAddress From, IPAddress To, Socket Socket, Task Hearing);
    private sealed class Heard(string id, IPEndPoint host) { public string Id => id; public IPEndPoint Host => host; public string Name = ""; public long At; }

    private readonly Func<IEnumerable<(IPAddress From, IPAddress To)>> _ways;
    private readonly byte[] _mark = RandomNumberGenerator.GetBytes(LanBeacon.MarkLength);
    private readonly CancellationTokenSource _closing = new();
    private readonly object _gate = new();
    /// <summary>In the order they were first heard, so that the list does not jump about.</summary>
    private readonly List<Heard> _heard = [];
    private readonly Task _asking;
    private ImmutableArray<LanMatch> _matches = [];

    private LanSearch(Func<IEnumerable<(IPAddress From, IPAddress To)>> ways) { _ways = ways; _asking = Task.Run(AskAsync); }

    /// <summary>Asks everyone on every network this device is on.</summary>
    public static LanSearch Start() => new(() => LanNetwork.Addresses().Select(own => (own, IPAddress.Broadcast)));
    /// <summary>Asks one of this device's own addresses alone, for the checks.</summary>
    public static LanSearch Start(IPAddress only) => new(() => [(only, only)]);

    /// <summary>The matches found, the longest known first.</summary>
    public ImmutableArray<LanMatch> Matches { get { lock (_gate) return _matches; } }
    /// <summary><see cref="Matches"/> changed. From any thread.</summary>
    public event Action? Changed;

    private async Task AskAsync()
    {
        var open = new List<Way>();
        byte[] question = LanBeacon.Ask(_mark);
        try
        {
            while (true)
            {
                // The device may join or leave a network meanwhile.
                var ways = _ways().Distinct().ToArray();
                foreach (var gone in open.Where(way => !ways.Contains((way.From, way.To))).ToArray()) { open.Remove(gone); await CloseAsync(gone).ConfigureAwait(false); }
                foreach (var (from, to) in ways.Where(way => !open.Any(have => (have.From, have.To) == way)))
                    if (Open(from, to) is { } way) open.Add(way);
                foreach (var way in open.ToArray())
                    try { foreach (int port in LanCode.Ports) await way.Socket.SendToAsync(question, SocketFlags.None, new IPEndPoint(way.To, port), _closing.Token).ConfigureAwait(false); }
                    // That network is gone, or takes no such question: it is opened anew next time.
                    catch (SocketException error) { Trace.TraceWarning("Matches cannot be looked for from {0}: {1}", way.From, error.Message); open.Remove(way); await CloseAsync(way).ConfigureAwait(false); }
                await Task.Delay(Every, _closing.Token).ConfigureAwait(false);
                Update(() => _heard.RemoveAll(host => Stopwatch.GetElapsedTime(host.At) > Patience));
            }
        }
        catch (OperationCanceledException) { /* Nobody looks any more. */ }
        finally { foreach (var way in open) await CloseAsync(way).ConfigureAwait(false); }
    }

    private Way? Open(IPAddress from, IPAddress to)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            socket.EnableBroadcast = true;
            // Bound to one address, the question leaves by that address's network.
            socket.Bind(new IPEndPoint(from, 0));
        }
        catch (SocketException) { socket.Dispose(); return null; }
        return new(from, to, socket, Task.Run(() => LanBeacon.ReceiveAsync(socket, (packet, host) => { Hear(packet.Span, host); return Task.CompletedTask; }, _closing.Token)));
    }
    private static async Task CloseAsync(Way way) { way.Socket.Dispose(); await way.Hearing.ConfigureAwait(false); }

    private void Hear(ReadOnlySpan<byte> packet, IPEndPoint from)
    {
        if (LanBeacon.Answered(packet, _mark) is not var (id, name) || !LanCode.Ports.Contains(from.Port)) return;
        Update(() =>
        {
            var host = _heard.Find(known => known.Id == id && known.Host.Equals(from));
            if (host == null) { if (_heard.Count >= Most) return; _heard.Add(host = new(id, from)); }
            (host.Name, host.At) = (name, Stopwatch.GetTimestamp());
        });
    }

    private void Update(Action change)
    {
        lock (_gate)
        {
            change();
            ImmutableArray<LanMatch> now = [.. _heard.GroupBy(host => host.Id).Select(host => new LanMatch(host.Key, host.First().Name, LanCode.WriteAll(host.Select(one => one.Host))))];
            if (now.SequenceEqual(_matches)) return;
            _matches = now;
        }
        if (!_closing.IsCancellationRequested) Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync().ConfigureAwait(false);
        await _asking.ConfigureAwait(false);
    }
}
