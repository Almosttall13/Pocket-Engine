using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PocketEngine.App;
using PocketEngine.Lan;
using Table = PocketEngine.Tests.SharedMatchTests.Table;

namespace PocketEngine.Tests;

/// <summary>Hosting and joining a match on the local network: codes, names, who is let in and another match after it (Milestone 11, phase N3).</summary>
public static class LanLobbyTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("LAN code: every address and port comes back as it was, however the code is typed", RoundTrip);
        yield return ("LAN code: one wrong character, or two neighbours swapped, is always found", FindMistakes);
        yield return ("LAN code: a QR code carries every address, and a text that is not a match's names none", QrText);
        yield return ("LAN address: the home network comes first, and never a phone's mobile network", RankAddresses);
        yield return ("LAN name: a name keeps its letters and loses what cannot be shown or would break an id", Names);
        yield return ("LAN host: the guest is asked about by name, let in and plays under both names, then both play again whoever asks first", () => SharedMatchTests.Complete(PlayAndAgain()));
        yield return ("LAN host: another version, an illegal deck, a second visitor and a no are each told apart", () => SharedMatchTests.Complete(TurnedAway()));
        yield return ("LAN host: a code where nobody or something else answers says so", () => SharedMatchTests.Complete(WrongPlace()));
        yield return ("LAN host: a visitor who leaves is no longer asked about, and a host who closes tells the visitor", () => SharedMatchTests.Complete(LeaveEarly()));
        yield return ("LAN host: a guest keeps their connection while the host's player thinks, and plays once they are let in; one who speaks out of turn does not", () => SharedMatchTests.Complete(KeepWaiting()));
        yield return ("LAN host: ends that say nothing or nonsense neither stop it nor keep a guest out", () => SharedMatchTests.Complete(Noise()));
        yield return ("LAN host: a guest who leaves in the middle concedes, and so does a host; a result stays when the other one leaves", () => SharedMatchTests.Complete(LoseGuest()));
    }

    private static readonly Lazy<PreparedMatchCatalog> Content = new(() => ClientCoreTests.Catalog());
    internal static string Deck(string id) => Content.Value.WriteSavedDeck("deck", Content.Value.ContentsOf(id)!);
    internal static LanPlayer Guest(string name = "Ana", string? deck = null) => new(name, deck ?? Deck("mega-greninja-ex"), Content.Value.ContentIdentities());
    private static LanHost Host(string name = "Bo") => LanHost.Open(Content.Value, name, address: IPAddress.Loopback);
    private static IPEndPoint[] At(LanHost host) => [new(IPAddress.Loopback, host.Port)];

    internal static async Task Until(Func<bool> there, string what)
    {
        for (int i = 0; !there(); i++) { if (i > 1500) throw new Exception("Never reached: " + what); await Task.Delay(10); }
    }
    private static async Task Refuses(Task<LanJoined> join, JoinProblem problem)
    {
        try { await using var seat = (await join).Seat; }
        catch (JoinException error) { Check.Eq(problem, error.Problem); return; }
        throw new Exception("The guest was let in instead of: " + problem);
    }

    private static async Task Throws<T>(Func<Task> action) where T : Exception
    {
        try { await action(); } catch (T) { return; }
        throw new Exception("Nothing was thrown instead of " + typeof(T).Name + ".");
    }

    // ---- Codes, addresses and names ----

    private static IEnumerable<IPEndPoint> Hosts()
    {
        var random = new Random(5);
        foreach (int port in LanCode.Ports)
        {
            foreach (string address in new[] { "192.168.1.20", "10.0.0.1", "172.16.255.254", "0.0.0.0", "255.255.255.255" }) yield return new(IPAddress.Parse(address), port);
            for (int i = 0; i < 20; i++) { var bytes = new byte[4]; random.NextBytes(bytes); yield return new(new IPAddress(bytes), port); }
        }
    }

    private static void RoundTrip()
    {
        foreach (var host in Hosts())
        {
            string code = LanCode.Write(host);
            Check.Eq(9, code.Length); Check.Eq('-', code[4]);
            Check.False(code.Any(c => "ILOU".Contains(c)), code);
            foreach (string typed in new[] { code, code.ToLowerInvariant(), code.Replace("-", ""), " " + code.Replace('-', ' ') + " ", code.Replace('0', 'o').Replace('1', 'l') }) Check.Eq(host, LanCode.Read(typed), typed);
        }
        Check.Throws<ArgumentException>(() => LanCode.Write(new(IPAddress.Loopback, 80)));
        Check.Throws<ArgumentException>(() => LanCode.Write(new(IPAddress.IPv6Loopback, LanCode.Ports[0])));
    }

    private static void FindMistakes()
    {
        const string letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        foreach (var host in Hosts())
        {
            string code = LanCode.Write(host).Replace("-", "");
            for (int i = 0; i < code.Length; i++)
            {
                foreach (char other in letters.Where(c => c != code[i])) Check.True(LanCode.Read(code[..i] + other + code[(i + 1)..]) == null, code);
                if (i > 0 && code[i] != code[i - 1]) Check.True(LanCode.Read(code[..(i - 1)] + code[i] + code[i - 1] + code[(i + 1)..]) == null, code);
            }
        }
        foreach (string? bad in new[] { null, "", "ABCD", "00000000", "ABCD-EFGU", LanCode.Write(Hosts().First()) + "0" }) Check.True(LanCode.Read(bad) == null, bad ?? "null");
    }

    private static void QrText()
    {
        var hosts = Hosts().Take(6).ToArray();
        Check.True(LanCode.ReadAll(LanCode.WriteAll(hosts.Take(3))).SequenceEqual(hosts.Take(3)));
        Check.True(LanCode.ReadAll(LanCode.WriteAll(hosts)).SequenceEqual(hosts.Take(LanCode.MostAddresses)));
        Check.True(LanCode.ReadAll(LanCode.Write(hosts[0])).SequenceEqual(hosts.Take(1)), "a typed code");
        string one = LanCode.Write(hosts[0]);
        foreach (string? bad in new[] { null, "", "https://example.com", "POCKETENGINE:", "POCKETENGINE:" + one + "/", "POCKETENGINE:" + string.Join('/', Enumerable.Repeat(one, 5)) }) Check.True(LanCode.ReadAll(bad).IsEmpty, bad ?? "null");
    }

    private static void RankAddresses()
    {
        static LanNetwork.Candidate Of(string name, NetworkInterfaceType type, string address) => new(name, type, IPAddress.Parse(address));
        var wifi = Of("wlan0", NetworkInterfaceType.Wireless80211, "192.168.1.5");
        var cable = Of("Ethernet", NetworkInterfaceType.Ethernet, "192.168.2.5");
        var hyperV = Of("vEthernet (Default Switch)", NetworkInterfaceType.Ethernet, "172.20.0.1");
        var vpn = Of("tun0", NetworkInterfaceType.Tunnel, "10.8.0.2");
        var alone = Of("Ethernet 2", NetworkInterfaceType.Ethernet, "169.254.3.4");
        var mobile = Of("rmnet_data0", NetworkInterfaceType.Ethernet, "10.20.30.40");
        var loop = Of("lo", NetworkInterfaceType.Loopback, "127.0.0.1");
        var six = Of("wlan0", NetworkInterfaceType.Wireless80211, "fe80::1");
        void Ranks(IPAddress? route, LanNetwork.Candidate[] found, params LanNetwork.Candidate[] expected) =>
            Check.Eq(string.Join(" ", expected.Select(c => c.Address)), string.Join(" ", LanNetwork.Rank(found, route)));
        Ranks(null, [loop, six, mobile]);
        Ranks(cable.Address, [alone, hyperV, wifi, mobile, cable, six], cable, wifi, hyperV, alone);
        // A VPN takes the way out, but the other device is not on it.
        Ranks(vpn.Address, [vpn, wifi], wifi, vpn);
        Ranks(null, [wifi, wifi], wifi);
    }

    private static void Names()
    {
        foreach (var (typed, name) in new[] { ("Ana", "Ana"), ("  Ana   María ", "Ana María"), ("a:b/c|d", "abcd"), ("\u200b\u202e", ""), ("", ""), ("\n\t", ""), ("José 🦊", "José 🦊"), ("👨‍👩‍👧", "👨‍👩‍👧"),
            (new string('x', 40), new string('x', LanPlayer.NameLength)), ("abcdefghijklmno pq", "abcdefghijklmno") })
        {
            Check.Eq(name, LanPlayer.CleanName(typed), typed);
            Check.Eq(name, LanPlayer.CleanName(name), "cleaned twice");
        }
        Check.Eq("", LanPlayer.CleanName(null));
    }

    // ---- Hosting and joining ----

    /// <summary>Asks, lets in, and sits both down.</summary>
    private static async Task<(Table Host, Table Guest, LanJoined Joined)> Sit(LanHost host, LanPlayer guest, string? key = null)
    {
        string? asked = null;
        var join = LanGuest.JoinAsync(At(host), guest, key, name => asked = name);
        await Until(() => host.Visitor != null && asked != null, "the question");
        Check.Eq(new LanVisitor(LanPlayer.CleanName(guest.Name), key != null), host.Visitor);
        var seat = await host.AcceptAsync(Deck("honey-gather")) ?? throw new Exception("The visitor left.");
        var joined = await join;
        Check.Eq(asked, joined.HostName);
        Check.True(host.Visitor == null && host.GuestHere);
        return (await Table.SitAsync(seat), await Table.SitAsync(joined.Seat), joined);
    }

    private static async Task PlayAndAgain()
    {
        await using var host = Host();
        string key;
        {
            var (first, second, joined) = await Sit(host, Guest());
            await using var a = first; await using var b = second;
            Check.Eq("Bo", first.Seat.PlayerId); Check.Eq("Ana", second.Seat.PlayerId); Check.Eq("Bo", joined.HostName);
            await Task.WhenAll(first.PlayAsync(), second.PlayAsync());
            Check.Eq(first.Controller.Presentation!.Result!.WinnerId, second.Controller.Presentation!.Result!.WinnerId);
            key = joined.Key;
            Check.True(joined.Seat.Answers.Read() is { Count: > 3 } answers && answers.Median <= answers.Within95 && answers.Within95 <= answers.Longest, "the guest's moves are timed");
            await Until(() => host.Line!.Arrivals.Read() is { Count: > 3, Longest: > 0 }, "the times of the host's moves, which are confirmed as they arrive");
            // Each hears that the other waits: the guest by a word on the old connection, the host by the guest's asking.
            Check.False(joined.Seat.HostWaits);
            await host.WishAsync(true); await Until(() => joined.Seat.HostWaits, "the host's wish");
            await host.WishAsync(false); await Until(() => !joined.Seat.HostWaits, "the wish to be over");
            // Only the same guest may come back.
            await Refuses(LanGuest.JoinAsync(At(host), Guest("Eve")), JoinProblem.Busy);
            await Refuses(LanGuest.JoinAsync(At(host), Guest("Eve"), "a guess"), JoinProblem.Busy);
        }
        // The guest's table was closed, and still another match is dealt; this time they bring another deck and take the host's name.
        {
            var (first, second, joined) = await Sit(host, Guest("bo", Deck("honey-gather")), key);
            await using var a = first; await using var b = second;
            Check.Eq(key, joined.Key);
            Check.Eq("Bo", first.Seat.PlayerId); Check.Eq("bo (2)", second.Seat.PlayerId);
            await second.Controller.ConcedeAsync();
            await first.Until(c => c.Presentation?.Result != null, "the result");
            // The old connection is still open while the guest asks for the next match.
            var (third, fourth, _) = await Sit(host, Guest(), key);
            await using var c = third; await using var d = fourth;
            Check.True(first.Controller.Presentation!.Result != null && !first.Controller.InputBlocked, "the finished match stays at the host's table");
        }
    }

    private static async Task TurnedAway()
    {
        await using var host = Host();
        var other = Content.Value.ContentIdentities().ToDictionary(p => p.Key, p => p.Value + "0");
        await Refuses(LanGuest.JoinAsync(At(host), Guest() with { Content = other }), JoinProblem.Version);
        await Refuses(LanGuest.JoinAsync(At(host), Guest() with { Content = new Dictionary<string, string>() }), JoinProblem.Version);
        var contents = Content.Value.ContentsOf("honey-gather")!;
        string small = Content.Value.WriteSavedDeck("deck", contents with { Cards = [.. contents.Cards.Skip(1)] });
        foreach (string deck in new[] { small, "", "{", "null" }) await Refuses(LanGuest.JoinAsync(At(host), Guest(deck: deck)), JoinProblem.Deck);
        Check.True(host.Visitor == null, "nobody was asked about");

        var waiting = LanGuest.JoinAsync(At(host), Guest());
        await Until(() => host.Visitor != null, "the question");
        await Refuses(LanGuest.JoinAsync(At(host), Guest("Eve")), JoinProblem.Busy);
        await host.DeclineAsync();
        await Refuses(waiting, JoinProblem.Declined);
        Check.True(host.Visitor == null);
        Check.True(await host.AcceptAsync(Deck("honey-gather")) == null, "nobody to let in");

        // A deck of the host's that cannot be played does not cost the visitor their place.
        var again = LanGuest.JoinAsync(At(host), Guest());
        await Until(() => host.Visitor != null, "the question");
        await Throws<ArgumentException>(() => host.AcceptAsync(small));
        Check.True(host.Visitor != null);
        await using var seat = await host.AcceptAsync(Deck("honey-gather"));
        await using var joined = (await again).Seat;
        await Refuses(LanGuest.JoinAsync(At(host), Guest("Eve")), JoinProblem.Busy);
    }

    private static async Task WrongPlace()
    {
        int port;
        using (var free = new LanListener(IPAddress.Loopback)) port = free.Port;
        await Refuses(LanGuest.JoinAsync([new(IPAddress.Loopback, port)], Guest()), JoinProblem.NoAnswer);
        using var listener = new LanListener(IPAddress.Loopback);
        foreach (var (says, problem) in new[] { ("HTTP/1.1 400 Bad Request\r\n\r\n", JoinProblem.NoMatch), ("", JoinProblem.Left) })
        {
            var join = LanGuest.JoinAsync([new(IPAddress.Loopback, port), new(IPAddress.Loopback, listener.Port)], Guest());
            await using (var end = await listener.AcceptAsync())
            {
                // Everything is read first, so that hanging up does not take the answer with it.
                _ = await Wire.ReceiveAsync(end, Wire.GuestLimit);
                await end.WriteAsync(System.Text.Encoding.ASCII.GetBytes(says));
            }
            await Refuses(join, problem);
        }
        // Giving up ends the search at once.
        using var give = new CancellationTokenSource();
        var stopped = LanGuest.JoinAsync([new(IPAddress.Loopback, listener.Port)], Guest(), cancellation: give.Token);
        await give.CancelAsync();
        await Throws<OperationCanceledException>(() => stopped);
    }

    private static async Task LeaveEarly()
    {
        var host = Host();
        await using (host)
        {
            using var give = new CancellationTokenSource();
            var join = LanGuest.JoinAsync(At(host), Guest(), cancellation: give.Token);
            await Until(() => host.Visitor != null, "the question");
            await give.CancelAsync();
            await Throws<OperationCanceledException>(() => join);
            await Until(() => host.Visitor == null, "the visitor to be gone");
            var second = LanGuest.JoinAsync(At(host), Guest());
            await Until(() => host.Visitor != null, "the next one");
            await host.DisposeAsync();
            await Refuses(second, JoinProblem.Left);
        }
        await Refuses(LanGuest.JoinAsync(At(host), Guest()), JoinProblem.NoAnswer);
    }

    private static async Task KeepWaiting()
    {
        await using var host = Host();
        int changes = 0;
        host.Changed += () => Interlocked.Increment(ref changes);
        var join = LanGuest.JoinAsync(At(host), Guest());
        await Until(() => host.Visitor != null && Volatile.Read(ref changes) == 1, "the question");
        // Long enough for a watcher that takes silence for the end to have thrown the guest out.
        for (int i = 0; i < 30; i++)
        {
            await Task.Delay(50);
            Check.True(host.Visitor is { Name: "Ana" } && !join.IsCompleted && Volatile.Read(ref changes) == 1, "still waiting");
        }
        var seat = await host.AcceptAsync(Deck("honey-gather"));
        Check.True(seat != null, "the guest is still there");
        await using (var first = await Table.SitAsync(seat!))
        await using (var second = await Table.SitAsync((await join).Seat))
            await Task.WhenAll(first.PlayAsync(), second.PlayAsync());

        // Whoever sends something while they wait is no guest of this program.
        await using var other = Host();
        await using var loud = await LanConnection.ConnectAsync(IPAddress.Loopback, other.Port);
        await loud.WriteAsync(Wire.Write<VisitorMessage>(new Hello(Wire.Protocol, "Eve", Content.Value.ContentIdentities(), Deck("honey-gather"), null)));
        await Until(() => other.Visitor != null, "the question about the loud one");
        await loud.WriteAsync(new byte[] { 1 });
        await Until(() => other.Visitor == null, "the loud one to be gone");
    }

    private static async Task Noise()
    {
        await using var host = Host();
        var open = new List<Stream>();
        for (int i = 0; i < 4; i++) open.Add(await LanConnection.ConnectAsync(IPAddress.Loopback, host.Port));
        await open[0].WriteAsync(System.Text.Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n\r\n"));
        await open[1].WriteAsync(new byte[] { 0, 0, 0, 3, (byte)'{', (byte)'}', (byte)'x' });
        await open[2].WriteAsync(Wire.Write<VisitorMessage>(new Hello(Wire.Protocol + 1, "Old", Content.Value.ContentIdentities(), "", null)));
        var (first, second, _) = await Sit(host, Guest());
        await using var a = first; await using var b = second;
        await first.Until(c => c.Presentation != null, "the match");
        foreach (var stream in open) await stream.DisposeAsync();
    }

    private static async Task LoseGuest()
    {
        await using var host = Host();
        var (first, second, joined) = await Sit(host, Guest());
        await using (first)
        {
            await second.Controller.ConcedeAsync();
            await first.Until(c => c.Presentation?.Result != null, "the result");
            await second.DisposeAsync();
            await Until(() => !host.GuestHere, "the guest to be gone");
            Check.False(first.Controller.InputBlocked, "a finished match is not stopped");
        }
        (first, second, _) = await Sit(host, Guest(), joined.Key);
        await using (first)
        {
            await first.Until(c => c.Presentation != null, "the match");
            await second.DisposeAsync();
            await first.Until(c => c.Presentation?.Result != null, "the result");
            Check.True(await first.Host.On(() => first.Controller is { InputBlocked: false, Presentation.Result: { Reason: PocketEngine.Presentation.WinReason.Concede, WinnerId: "Bo" } }), "the guest gave up");
            await Until(() => !host.GuestHere, "the guest to be gone");
        }
        (first, second, _) = await Sit(host, Guest(), joined.Key);
        await using (second)
        {
            // The host's table goes first, as when it shows another match.
            await first.DisposeAsync();
            await host.DisposeAsync();
            await second.Until(c => c.Presentation?.Result != null, "the result");
            Check.True(await second.Host.On(() => second.Controller is { InputBlocked: false, Presentation.Result: { Reason: PocketEngine.Presentation.WinReason.Concede, WinnerId: "Ana" } }), "the host gave up");
        }
    }
}
