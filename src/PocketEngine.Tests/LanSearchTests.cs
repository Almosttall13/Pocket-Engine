using System.Net;
using System.Net.Sockets;
using PocketEngine.App;
using PocketEngine.Lan;

namespace PocketEngine.Tests;

/// <summary>Finding a hosted match on the local network without its code (Milestone 11, phase N5). Each test looks on this computer alone.</summary>
public static class LanSearchTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("LAN search: a hosted match is found within 3 seconds under its host's name, and can be joined as it was found", () => SharedMatchTests.Complete(FindAndJoin()));
        yield return ("LAN search: a match is listed only while someone new could ask, and goes when its host closes", () => SharedMatchTests.Complete(ComeAndGo()));
        yield return ("LAN search: two hosts with one name are two matches, and one host at two addresses is one", () => SharedMatchTests.Complete(TellApart()));
        yield return ("LAN search: a match hosted while its port is taken for answers can still be joined by its code", () => SharedMatchTests.Complete(PortTaken()));
        yield return ("LAN search: only questions are answered, and only answers to this search count", () => SharedMatchTests.Complete(Strangers()));
    }

    private static readonly Lazy<PreparedMatchCatalog> Content = new(() => ClientCoreTests.Catalog());
    private static string Deck(string id) => Content.Value.WriteSavedDeck("deck", Content.Value.ContentsOf(id)!);
    private static LanPlayer Guest(string name = "Ana") => new(name, Deck("mega-greninja-ex"), Content.Value.ContentIdentities());
    private static LanHost Host(string name) => LanHost.Open(Content.Value, name, address: IPAddress.Loopback);

    private static async Task Until(Func<bool> there, string what, double seconds = 10)
    {
        for (var timer = System.Diagnostics.Stopwatch.StartNew(); !there(); await Task.Delay(10)) if (timer.Elapsed.TotalSeconds > seconds) throw new Exception("Never reached: " + what);
    }
    /// <summary>Other hosts may be open on this computer, so every test looks for its own names.</summary>
    private static LanMatch[] Of(LanSearch search, string name) => [.. search.Matches.Where(match => match.HostName == name)];

    private static async Task FindAndJoin()
    {
        await using var search = LanSearch.Start(IPAddress.Loopback);
        int changes = 0; search.Changed += () => Interlocked.Increment(ref changes);
        await using var host = Host("Finder 🦊");
        await Until(() => Of(search, "Finder 🦊").Length == 1, "the match", seconds: 3);
        Check.True(Volatile.Read(ref changes) > 0);
        var match = Of(search, "Finder 🦊").Single();
        Check.True(LanCode.ReadAll(match.Code).SequenceEqual([new IPEndPoint(IPAddress.Loopback, host.Port)]), match.Code);
        var join = LanGuest.JoinAsync(LanCode.ReadAll(match.Code), Guest());
        await Until(() => host.Visitor != null, "the question");
        await using var seat = await host.AcceptAsync(Deck("honey-gather"));
        await using var other = (await join).Seat;
        Check.True(seat != null);
    }

    private static async Task ComeAndGo()
    {
        await using var search = LanSearch.Start(IPAddress.Loopback);
        bool Listed() => Of(search, "Comer").Length == 1;
        await using (var host = Host("Comer"))
        {
            await Until(Listed, "the match");
            // The answers go on, so it stays.
            await Task.Delay(LanSearch.Patience + LanSearch.Every);
            Check.True(Listed(), "still there");
            var first = LanGuest.JoinAsync([new(IPAddress.Loopback, host.Port)], Guest());
            await Until(() => host.Visitor != null, "the question");
            await Until(() => !Listed(), "nobody else to ask");
            await host.DeclineAsync();
            try { await first; throw new Exception("Let in."); } catch (JoinException) { }
            await Until(Listed, "the match again");
            var second = LanGuest.JoinAsync([new(IPAddress.Loopback, host.Port)], Guest());
            await Until(() => host.Visitor != null, "the second question");
            await using var seat = await host.AcceptAsync(Deck("honey-gather"));
            await using var other = (await second).Seat;
            await Until(() => !Listed(), "the match to have begun");
            await other.HangUpAsync();
            await Until(() => !host.GuestHere, "the guest to be gone");
            await Task.Delay(LanSearch.Every * 2);
            Check.False(Listed(), "only its guest may come back");
        }
        await using (Host("Comer")) await Until(Listed, "another match");
        await Until(() => !Listed(), "the closed one to go");
    }

    private static async Task TellApart()
    {
        await using var one = Host("Twin"); await using var two = Host("Twin");
        await using var search = LanSearch.Start(IPAddress.Loopback);
        await Until(() => Of(search, "Twin").Length == 2, "both");
        Check.Eq(2, Of(search, "Twin").Select(match => match.Code).Distinct().Count());

        // The same host's answers from two of its addresses; here, two of its ports.
        byte[] mark = new byte[LanBeacon.MarkLength]; mark[0] = 7;
        var sockets = new List<Socket>();
        try
        {
            foreach (int port in LanCode.Ports)
            {
                if (sockets.Count == 2) break;
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                try { socket.Bind(new IPEndPoint(IPAddress.Loopback, port)); sockets.Add(socket); } catch (SocketException) { socket.Dispose(); }
            }
            Check.Eq(2, sockets.Count);
            using var closing = new CancellationTokenSource();
            var answering = sockets.Select(socket => LanBeacon.ReceiveAsync(socket, async (packet, from) =>
            {
                if (LanBeacon.Asked(packet.Span) is { } asked) await socket.SendToAsync(LanBeacon.Answer(asked, mark, "Wide"), SocketFlags.None, from);
            }, closing.Token)).ToArray();
            await Until(() => Of(search, "Wide") is [var wide] && LanCode.ReadAll(wide.Code).Length == 2, "one match with two addresses");
            await closing.CancelAsync();
            await Task.WhenAll(answering);
        }
        finally { foreach (var socket in sockets) socket.Dispose(); }
    }

    private static async Task PortTaken()
    {
        var taken = new List<Socket>();
        try
        {
            foreach (int port in LanCode.Ports)
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                taken.Add(socket);
                try { socket.Bind(new IPEndPoint(IPAddress.Loopback, port)); } catch (SocketException) { /* Taken already, which will do. */ }
            }
            await using var host = Host("Hidden");
            var join = LanGuest.JoinAsync(LanCode.ReadAll(host.Code), Guest());
            await Until(() => host.Visitor != null, "the question");
            await host.DeclineAsync();
            try { await join; } catch (JoinException error) { Check.Eq(JoinProblem.Declined, error.Problem); }
        }
        finally { foreach (var socket in taken) socket.Dispose(); }
    }

    private static async Task Strangers()
    {
        byte[] mark = new byte[LanBeacon.MarkLength], other = [.. mark.Select(_ => (byte)9)];
        byte[] answer = LanBeacon.Answer(mark, other, "Ana");
        Check.Eq(("09090909090909090909090909090909", "Ana"), LanBeacon.Answered(answer, mark));
        Check.True(LanBeacon.Answered(answer, other) == null, "an answer to someone else");
        Check.True(LanBeacon.Answered(LanBeacon.Ask(mark), mark) == null, "a question");
        for (int length = 0; length < answer.Length - 3; length++) Check.True(LanBeacon.Answered(answer.AsSpan(0, length), mark) == null, "cut off at " + length);
        Check.Eq("?", LanBeacon.Answered(LanBeacon.Answer(mark, other, "\u202e:"), mark)!.Value.Name);
        Check.True(LanBeacon.Answer(mark, other, string.Concat(Enumerable.Repeat("👨‍👩‍👧‍👦", LanPlayer.NameLength))).Length <= LanBeacon.MostBytes);
        Check.True(LanBeacon.Asked(LanBeacon.Ask(mark)) is { } asked && asked.SequenceEqual(mark));
        Check.True(LanBeacon.Asked(answer) == null && LanBeacon.Asked([.. LanBeacon.Ask(mark), 0]) == null && LanBeacon.Asked([]) == null);

        await using var host = Host("Quiet");
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var end = new IPEndPoint(IPAddress.Loopback, host.Port);
        var buffer = new byte[LanBeacon.MostBytes];
        // Longer than the host reads at once, nothing at all, nonsense and an answer: the first thing it says is to the real question after them.
        foreach (var packet in new[] { new byte[4000], [], [1, 2, 3], answer, LanBeacon.Ask(mark) }) await socket.SendToAsync(packet, SocketFlags.None, end);
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var got = await socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), patience.Token);
        Check.Eq("Quiet", LanBeacon.Answered(buffer.AsSpan(0, got.ReceivedBytes), mark)?.Name);
        await Task.Delay(200);
        Check.Eq(0, socket.Available, "nothing else was said");
    }
}
