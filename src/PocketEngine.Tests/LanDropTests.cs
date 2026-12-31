using System.Net;
using System.Net.Sockets;
using PocketEngine.App;
using PocketEngine.Lan;
using static PocketEngine.Tests.LanLobbyTests;
using Table = PocketEngine.Tests.SharedMatchTests.Table;

namespace PocketEngine.Tests;

/// <summary>Matches whose connection is lost and found again (Milestone 11, phase N4).</summary>
public static class LanDropTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ($"LAN drop: the same {SharedMatchTests.Matches} matches end the same with the connection cut again and again at any byte, and nothing is lost or played twice", PlayThroughCuts);
        yield return ("LAN drop: with the network gone both ends notice, moves and a concede made meanwhile arrive once it is back", () => SharedMatchTests.Complete(ComeBack()));
        yield return ("LAN drop: a match the host's player ends has no winner, and the guest who comes back hears it", () => SharedMatchTests.Complete(EndWaiting()));
        yield return ("LAN drop: a guest who loses the connection as they are let in still gets to the match", () => SharedMatchTests.Complete(LoseTheYes()));
        yield return ("LAN drop: nobody else can take the guest's place, and the match goes on", () => SharedMatchTests.Complete(Strangers()));
        yield return ("LAN drop: a line carries long messages both ways through cuts, ends with a farewell, and a line given up ends without one", () => SharedMatchTests.Complete(Lines()));
    }

    /// <summary>Quick enough to lose a connection often, and slow enough for a busy computer.</summary>
    private static readonly LanTiming Quick = new(Alive: TimeSpan.FromMilliseconds(100), Silence: TimeSpan.FromMilliseconds(700), Retry: TimeSpan.FromMilliseconds(20),
        Patience: TimeSpan.FromSeconds(2), Farewell: TimeSpan.FromMilliseconds(500));

    /// <summary>The network between two devices: every connection to the host goes through it, and it can cut them after some bytes, fall silent, or be off.</summary>
    private sealed class Network : IAsyncDisposable
    {
        private readonly LanListener _listener = new(IPAddress.Loopback);
        private readonly CancellationTokenSource _closing = new();
        private readonly List<CancellationTokenSource> _open = [];
        private readonly int _host;
        private volatile bool _off;
        private int _connections;
        /// <summary>For each connection, the bytes that pass before it is lost, and whether it is lost without a word.</summary>
        public Func<int, (long Bytes, bool Silent)> Lasts { get; init; } = _ => (long.MaxValue, false);
        public int Connections => Volatile.Read(ref _connections);
        public IPEndPoint[] Address => [new(IPAddress.Loopback, _listener.Port)];

        public Network(int host) { _host = host; _ = Task.Run(AcceptAsync); }

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    var guest = await _listener.AcceptAsync(_closing.Token);
                    if (_off) { await guest.DisposeAsync(); continue; }
                    _ = CarryAsync(guest, Interlocked.Increment(ref _connections) - 1);
                }
            }
            catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException or SocketException) { }
        }

        private async Task CarryAsync(Stream guest, int number)
        {
            using var cut = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
            lock (_open) _open.Add(cut);
            var (left, silent) = Lasts(number);
            Stream? host = null;
            try
            {
                host = await LanConnection.ConnectAsync(IPAddress.Loopback, _host, cut.Token);
                await await Task.WhenAny(Pass(guest, host), Pass(host, guest));
            }
            catch (Exception error) when (error is OperationCanceledException or IOException or SocketException or ObjectDisposedException) { }
            finally
            {
                // Silent: both ends keep a connection on which nothing comes, as when the Wi-Fi is switched off.
                if (silent) try { await Task.Delay(TimeSpan.FromSeconds(3), _closing.Token); } catch (OperationCanceledException) { }
                await guest.DisposeAsync(); if (host != null) await host.DisposeAsync();
                lock (_open) _open.Remove(cut);
            }
            async Task Pass(Stream from, Stream to)
            {
                var buffer = new byte[4096];
                while (await from.ReadAsync(buffer, cut.Token) is > 0 and var count)
                {
                    long before = Interlocked.Add(ref left, -count) + count;
                    if (before > 0) await to.WriteAsync(buffer.AsMemory(0, (int)Math.Min(before, count)), cut.Token);
                    if (before <= count) { await cut.CancelAsync(); return; }
                }
            }
        }

        /// <summary>Off, every connection is cut and no new one gets through.</summary>
        public void Switch(bool on)
        {
            _off = !on;
            if (!on) lock (_open) foreach (var cut in _open) cut.Cancel();
        }
        public async ValueTask DisposeAsync() { await _closing.CancelAsync(); _listener.Dispose(); }
    }

    /// <summary>The host's end of one line without the lobby around it: takes the guest's first connection and every later one.</summary>
    private sealed class Door : IAsyncDisposable
    {
        private readonly LanListener _listener = new(IPAddress.Loopback);
        private readonly CancellationTokenSource _closing = new();
        public int Port => _listener.Port;

        public async Task<LanLine> OpenAsync(string id)
        {
            var line = LanLine.ForHost(id, await _listener.AcceptAsync(), Quick);
            _ = Task.Run(async () =>
            {
                try { while (true) _ = ReturnAsync(await _listener.AcceptAsync(_closing.Token)); }
                catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException or SocketException) { }
            });
            return line;

            async Task ReturnAsync(Stream connection)
            {
                using var patience = new CancellationTokenSource(Quick.Patience);
                bool taken = false;
                try
                {
                    if (await Wire.ReceiveAsync(connection, Wire.GuestLimit, patience.Token) is { } message && Wire.Read<VisitorMessage>(message) is Back back && back.Line == id)
                    {
                        taken = await line.ReturnAsync(connection, back.Received, patience.Token);
                        if (!taken) await connection.WriteAsync(Wire.Write<HostMessage>(new Refused(JoinProblem.Left)), patience.Token);
                    }
                }
                catch (Exception error) when (error is IOException or ObjectDisposedException or OperationCanceledException) { }
                finally { if (!taken) await connection.DisposeAsync(); }
            }
        }
        public async ValueTask DisposeAsync() { await _closing.CancelAsync(); _listener.Dispose(); }
    }

    private static async Task<(LanLine Host, LanLine Guest)> Connect(Door door, Network network)
    {
        var host = door.OpenAsync("line");
        var guest = LanLine.ForGuest("line", await LanConnection.ConnectAsync(network.Address[0].Address, network.Address[0].Port), network.Address, Quick);
        return (await host, guest);
    }

    private static void PlayThroughCuts()
    {
        var expected = SharedMatchTests.Endings.Value;
        int cuts = 0;
        var endings = SharedMatchTests.PlayAll(async seed =>
        {
            var random = new Random((int)seed); var door = new Door();
            // From a cut inside the first few bytes to several moves; now and then without a word, which takes the ends a while to notice.
            var network = new Network(door.Port) { Lasts = _ => { lock (random) return (random.Next(4) == 0 ? random.Next(1, 200) : random.Next(200, 40_000), random.Next(100) == 0); } };
            LanLine? host = null; SeatHost? seat = null;
            await using (door) await using (network)
            {
                var ending = await SharedMatchTests.PlayMatch(seed, async second =>
                {
                    (host, var guest) = await Connect(door, network);
                    seat = SeatHost.Serve(second, host);
                    return await RemoteSeat.JoinAsync(guest);
                });
                await seat!.DisposeAsync();
                Interlocked.Add(ref cuts, network.Connections - 1);
                return ending;
            }
        });
        for (int i = 0; i < endings.Length; i++)
        {
            Check.Eq(expected[i].First, endings[i].First, "the host's table ends as in one program, match " + i);
            Check.Eq(expected[i].Second, endings[i].Second, "the guest's table ends as in one program, match " + i);
        }
        Check.True(cuts > SharedMatchTests.Matches * 5, "the connection was lost often: " + cuts);
    }

    // ---- With the lobby ----

    private sealed record Match(LanHost Host, Network Network, Table First, Table Second, LanJoined Joined) : IAsyncDisposable
    {
        public static async Task<Match> SitAsync(Func<int, (long, bool)>? lasts = null)
        {
            var host = LanHost.Open(ClientCoreTests.Catalog(), "Bo", address: IPAddress.Loopback, timing: Quick);
            var network = lasts == null ? new Network(host.Port) : new Network(host.Port) { Lasts = lasts };
            var join = LanGuest.JoinAsync(network.Address, Guest(), timing: Quick);
            await Until(() => host.Visitor != null, "the question");
            var seat = await host.AcceptAsync(Deck("honey-gather")) ?? throw new Exception("The visitor left.");
            var joined = await join;
            return new(host, network, await Table.SitAsync(seat), await Table.SitAsync(joined.Seat), joined);
        }
        public async Task LoseAsync() { Network.Switch(on: false); await Until(() => Host.Line!.Away != null && Joined.Line.Away != null, "both ends to notice"); }
        public async Task ReturnAsync() { Network.Switch(on: true); await Until(() => Host.Line!.Away == null && Joined.Line.Away == null, "both ends to be back"); }
        public async ValueTask DisposeAsync() { await Second.DisposeAsync(); await First.DisposeAsync(); await Host.DisposeAsync(); await Network.DisposeAsync(); }
    }

    private static async Task ComeBack()
    {
        await using var match = await Match.SitAsync();
        var (first, second) = (match.First, match.Second);
        int changes = 0; match.Host.Changed += () => Interlocked.Increment(ref changes);
        await match.LoseAsync();
        // The line is away a moment before it says so.
        await Until(() => Volatile.Read(ref changes) > 0, "the host to be told");
        Check.True(match.Host.GuestHere && !match.Joined.Line.Over, "nobody has left");
        // Both place while neither hears of the other; the guest's answer waits for the host's word.
        await first.AnswerAsync();
        var placing = second.AnswerAsync();
        await Task.Delay(300);
        Check.True(!placing.IsCompleted && await first.Host.On(() => first.Controller is { InputBlocked: false, HasActiveMatch: true }), "the match waits");
        await match.ReturnAsync();
        await placing;
        foreach (var table in new[] { first, second })
            await table.Until(c => c.Presentation is { Turn.Status: PocketEngine.Presentation.MatchStatusView.InProgress }, "the first turn");
        // Without a network the guest gives up, and the host hears it when it is back.
        await match.LoseAsync();
        int timed = match.Joined.Seat.Answers.Read().Count;
        var conceding = second.Controller.ConcedeAsync();
        await Task.Delay(100);
        Check.True(await first.Host.On(() => first.Controller.Presentation!.Result == null));
        match.Network.Switch(on: true); match.Joined.Line.Nudge();
        await conceding;
        Check.Eq(timed, match.Joined.Seat.Answers.Read().Count, "the wait for the network is not taken for the way of a move");
        Check.True(match.Host.Line!.Losses == 2 && match.Joined.Line.Losses == 2, "each loss is counted once");
        foreach (var table in new[] { first, second })
        {
            await table.Until(c => c.Presentation?.Result != null, "the result");
            Check.Eq("Bo", await table.Host.On(() => table.Controller.Presentation!.Result!.WinnerId));
        }
    }

    private static async Task EndWaiting()
    {
        await using var match = await Match.SitAsync();
        await match.Host.EndAsync();
        Check.True(match.Host.GuestHere, "a guest who is there is not sent away");
        await match.LoseAsync();
        await match.Host.EndAsync();
        await match.First.Until(c => c.InputBlocked, "the stop");
        Check.Eq(LanConnection.LostCode, match.First.Controller.LastOutcome?.Code);
        await Until(() => !match.Host.GuestHere, "the end of the line");
        Check.True(await match.Second.Host.On(() => !match.Second.Controller.InputBlocked), "the guest cannot know yet");
        match.Network.Switch(on: true);
        await match.Second.Until(c => c.InputBlocked, "the stop at the guest's table");
        Check.True(await match.Second.Host.On(() => match.Second.Controller is { Presentation.Result: null } c && c.LastOutcome?.Code == LanConnection.LostCode), "nobody won");
    }

    private static async Task LoseTheYes()
    {
        // The first connection carries the question and no more than the start of the yes.
        long question = Wire.Write<VisitorMessage>(new Hello(Wire.Protocol, "Ana", Guest().Content, Guest().Deck)).Length
            + Wire.Write<HostMessage>(new Asked("Bo", new('0', 32), new('0', 32))).Length;
        foreach (int more in new[] { 1, 10, 25, 60 })
        {
            await using var match = await Match.SitAsync(number => (number == 0 ? question + more : long.MaxValue, false));
            Check.True(match.Network.Connections > 1, "the first connection was lost");
            await Task.WhenAll(match.First.PlayAsync(), match.Second.PlayAsync());
        }
    }

    private static async Task Strangers()
    {
        await using var match = await Match.SitAsync();
        foreach (var message in new[] { new Back(Wire.Protocol, "a guess", 0), new Back(Wire.Protocol, match.Joined.Line.Id, long.MaxValue), new Back(Wire.Protocol, match.Joined.Line.Id, -1),
            new Back(Wire.Protocol + 1, match.Joined.Line.Id, 0) })
        {
            await using var stranger = await LanConnection.ConnectAsync(IPAddress.Loopback, match.Host.Port);
            await stranger.WriteAsync(Wire.Write<VisitorMessage>(message));
            Check.True(Wire.Read<HostMessage>((await Wire.ReceiveAsync(stranger, Wire.GuestLimit))!) is Refused, message.ToString());
        }
        await Task.WhenAll(match.First.PlayAsync(), match.Second.PlayAsync());
        Check.Eq(await match.First.Host.On(() => match.First.Controller.Presentation!.Result!.WinnerId), await match.Second.Host.On(() => match.Second.Controller.Presentation!.Result!.WinnerId));
    }

    private static async Task Lines()
    {
        foreach (bool hostLeaves in new[] { true, false })
        {
            var random = new Random(3);
            await using var door = new Door();
            await using var network = new Network(door.Port) { Lasts = number => (number < 12 ? 300_000 : long.MaxValue, false) };
            var (host, guest) = await Connect(door, network);
            // More than either end reads ahead, so that one has to wait for the other.
            byte[] down = new byte[5_000_000], up = new byte[2_000_000];
            random.NextBytes(down); random.NextBytes(up);
            await Task.WhenAll(Write(host, down), Write(guest, up), Read(guest, down), Read(host, up));
            Check.True(network.Connections > 5, "the connection was lost: " + network.Connections);
            var (leaves, stays) = hostLeaves ? (host, guest) : (guest, host);
            await leaves.WriteAsync(new byte[] { 7 });
            await leaves.DisposeAsync();
            var last = new byte[2];
            Check.Eq(1, await stays.ReadAsync(last)); Check.Eq(0, await stays.ReadAsync(last));
            Check.True(stays is { Farewell: true, Over: true, Away: null } && leaves is { Farewell: false, Over: true });
            await stays.DisposeAsync();
        }
        {
            await using var door = new Door();
            await using var network = new Network(door.Port);
            var (host, guest) = await Connect(door, network);
            network.Switch(on: false);
            await Until(() => host.Away != null && guest.Away != null, "the loss");
            await host.DisposeAsync();
            Check.Eq(0, await host.ReadAsync(new byte[1]));
            network.Switch(on: true);
            Check.Eq(0, await guest.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
            Check.True(guest is { Farewell: false, Over: true });
        }

        static async Task Write(LanLine line, byte[] all)
        {
            for (int at = 0; at < all.Length; at += 50_000) { await line.WriteAsync(all.AsMemory(at, 50_000)); if (at % 500_000 == 0) await Task.Delay(1); }
        }
        static async Task Read(LanLine line, byte[] all)
        {
            var read = new byte[all.Length];
            await line.ReadExactlyAsync(read);
            Check.True(read.AsSpan().SequenceEqual(all), "every byte arrived once and in order");
        }
    }
}
