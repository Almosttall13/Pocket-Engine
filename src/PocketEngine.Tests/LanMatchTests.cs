using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Lan;
using PocketEngine.Model;
using PocketEngine.Presentation;
using Table = PocketEngine.Tests.SharedMatchTests.Table;

namespace PocketEngine.Tests;

/// <summary>The shared match with its second seat at the other end of a real connection on this computer (Milestone 11, phase N2).</summary>
public static class LanMatchTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ($"LAN match: the same {SharedMatchTests.Matches} matches finish over a connection with the same results, and nothing sent to the guest names a card its player may not see", PlayMatches);
        yield return ("LAN match: the scan for hidden cards finds them in what is sent to the other player", () => Complete(ScanFinds()));
        yield return ("LAN match: whole matches finish with damaged, oversized and repeated messages between the guest's own", PlayThroughNoise);
        yield return ("LAN match: each message that is damaged, oversized, late or for another player is refused, and the guest's next answer still counts", () => Complete(RefuseMessages()));
        yield return ("LAN match: an answer with bytes changed at random never stops the match", () => Complete(RandomDamage()));
        yield return ("LAN match: a concede on either side ends the match at both tables, and the result stays when the host closes", () => Complete(Concede()));
        yield return ("LAN match: a lost connection stops the guest's table and leaves the host's match open", () => Complete(LoseConnection()));
        yield return ("LAN match: an engine fault stops the guest's table too, and says nothing of what went wrong", () => Complete(Fault()));
        yield return ("LAN match: a failure while the host checks an answer stops both tables, whichever asked, and no move is made after it", () => Complete(FailCheck()));
        yield return ("LAN match: a guest turns away an end that is no host, or speaks another protocol, and can give up waiting", () => Complete(NoHost()));
        yield return ("LAN match: a second copy of the program joins and plays a match to the same end", () => Complete(TwoPrograms()));
        yield return ("APP-14 only the LAN project uses the network, and only the client the hosts share and the test project depend on it", NetworkBoundary);
    }

    private static void Complete(Task test) => SharedMatchTests.Complete(test);

    /// <summary>A seat served over a loopback connection.</summary>
    private sealed class Link : IAsyncDisposable
    {
        public SeatHost Host { get; private init; } = null!;
        public Stream Guest { get; private init; } = null!;
        public MemoryStream Sent { get; } = new();

        public static async Task<Link> OpenAsync(ISharedSeat seat)
        {
            using var listener = new LanListener(IPAddress.Loopback);
            var accepted = listener.AcceptAsync();
            var guest = await LanConnection.ConnectAsync(IPAddress.Loopback, listener.Port);
            var sent = new MemoryStream();
            return new(sent) { Host = SeatHost.Serve(seat, new Tap(await accepted) { Sending = bytes => { sent.Write(bytes.Span); return []; } }), Guest = guest };
        }
        private Link(MemoryStream sent) => Sent = sent;
        /// <summary>Every message the host sent.</summary>
        public async Task<List<byte[]>> MessagesAsync()
        {
            await DisposeAsync();
            Sent.Position = 0;
            var messages = new List<byte[]>();
            while (await Wire.ReceiveAsync(Sent, Wire.HostLimit) is { } message) messages.Add(message);
            return messages;
        }
        public async ValueTask DisposeAsync() { await Host.DisposeAsync(); await Guest.DisposeAsync(); }
    }

    /// <summary>A connection that shows each message on its way out, and may send others around it.</summary>
    private sealed class Tap(Stream inner) : Stream
    {
        /// <summary>Sees a message that is about to be sent, and returns what to send after it.</summary>
        public Func<ReadOnlyMemory<byte>, byte[]> Sending { get; init; } = _ => [];
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var after = Sending(buffer);
            await inner.WriteAsync(buffer, cancellationToken);
            if (after.Length > 0) await inner.WriteAsync(after, cancellationToken);
        }
        public override ValueTask DisposeAsync() => inner.DisposeAsync();
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static void PlayMatches()
    {
        var expected = SharedMatchTests.Endings.Value;
        int messages = 0;
        var endings = SharedMatchTests.PlayAll(async seed =>
        {
            Link? link = null; RecordedGame recording = null!; Ruleset rules = null!;
            var ending = await SharedMatchTests.PlayMatch(seed, async seat => await RemoteSeat.JoinAsync((link = await Link.OpenAsync(seat)).Guest), (r, u) => { recording = r; rules = u; });
            var sent = await link!.MessagesAsync();
            Interlocked.Add(ref messages, sent.Count);
            Check.Seq([], HiddenCards(sent, recording, rules, "Player 2"), "hidden cards sent to the guest");
            return ending;
        });
        for (int i = 0; i < endings.Length; i++)
        {
            Check.Eq(expected[i].First, endings[i].First, "the host's table ends as in one program, match " + i);
            Check.Eq(expected[i].Second, endings[i].Second, "the guest's table ends as in one program, match " + i);
        }
        Check.True(messages > SharedMatchTests.Matches * 20, "the matches went over the connection");
    }

    private static async Task ScanFinds()
    {
        var match = await SharedMatchTests.Deal(77);
        await using var _ = match;
        var link = await Link.OpenAsync(match.First);
        await using var first = await Table.SitAsync(await RemoteSeat.JoinAsync(link.Guest));
        await using var second = await Table.SitAsync(match.Second);
        await Task.WhenAll(first.PlayAsync(), second.PlayAsync());
        var recording = (await match.CaptureResultAsync()).Value!.ReadRecording();
        var rules = await second.Host.On(() => second.Controller.ActiveRuleset);
        var sent = await link.MessagesAsync();
        Check.Seq([], HiddenCards(sent, recording, rules, "Player 1"), "its own player may see all of it");
        Check.True(HiddenCards(sent, recording, rules, "Player 2").Count > 20, "the other player may not");
    }

    /// <summary>
    /// Goes through everything sent, whatever field it is in, and lists each card, by its id in the match or its key in the card data, that <paramref name="viewer"/> had not been shown by then. What
    /// they had been shown comes from playing the recording again with every card face up: what has been on a board or in a discard pile, in their own
    /// hand, or in an event that is for everyone or for them.
    /// </summary>
    private static List<string> HiddenCards(List<byte[]> messages, RecordedGame recording, Ruleset rules, string viewer)
    {
        var bus = new EventBus(); int read = 0;
        var replay = GameReplay.Begin(recording, rules, TestData.Released, events: bus);
        var seen = new HashSet<string>(StringComparer.Ordinal); var found = new List<string>();
        var names = replay.Engine.State.Players.Values.SelectMany(p => p.CardRegister).ToDictionary(card => card.InstanceId, card => card.DefinitionKey);
        var keys = TestData.Released.All().Select(card => card.Key).ToHashSet(StringComparer.Ordinal); // every card there is: an effect can make one that is in neither deck
        foreach (var card in replay.Engine.State.Player(viewer).CardRegister) seen.Add(card.DefinitionKey); // they know their own deck list, but not its order
        Look();
        foreach (var message in messages)
        {
            using var json = JsonDocument.Parse(message);
            var ends = new List<int>(); var said = new HashSet<string>(StringComparer.Ordinal);
            Walk(json.RootElement, null);
            while (ends.Count > 0 && bus.Count < ends.Max()) { replay.Next(); Look(); }
            Check.True(ends.Count == 0 || bus.Count == ends.Max(), "the recording and the messages are the same match");
            found.AddRange(said.Where(word => !seen.Contains(word)).Select(word => word + " in " + Regex.Match(Encoding.UTF8.GetString(message), ".{0,150}" + Regex.Escape(word) + ".{0,80}").Value));

            void Walk(JsonElement element, string? name)
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.Object: foreach (var property in element.EnumerateObject()) { Say(property.Name); Walk(property.Value, property.Name); } break;
                    case JsonValueKind.Array:
                        if (name == "deck") Check.Eq(0, element.GetArrayLength(), "a deck is only counted");
                        foreach (var item in element.EnumerateArray()) Walk(item, name);
                        break;
                    case JsonValueKind.String: Say(element.GetString()!); break;
                    case JsonValueKind.Number:
                        if (name == "nextEventSequence") ends.Add(element.GetInt32());
                        // A small seed is also a number of events or of damage.
                        if (recording.Seed >= 9000 && element.TryGetInt64(out long number)) Check.False(number == recording.Seed, "the seed is not sent");
                        break;
                }
            }
            void Say(string text)
            {
                if (keys.Contains(text)) said.Add(text);
                foreach (Match id in Regex.Matches(text, @"\bci-\d+\b")) said.Add(id.Value);
            }
        }
        return found;

        void Look()
        {
            foreach (var player in replay.Engine.State.Players.Values)
            {
                bool own = player.PlayerId == viewer, placed = own || replay.Engine.State.Status != GameStatus.Setup;
                foreach (var card in player.Discard.Concat(own ? player.Hand : []).Concat(placed ? player.AllBoardPokemon() : []))
                {
                    Show(card.InstanceId);
                    seen.Add(card.DefinitionKey); // an evolved Pokémon keeps the id of the Basic under it
                    foreach (var with in card.Under.Concat(card.AttachedTools)) Show(with.InstanceId);
                }
            }
            if (replay.Engine.State.StadiumInPlay is { } stadium) Show(stadium.InstanceId);
            foreach (var evt in bus.GetLogSince(read))
            {
                var audience = evt.Payload.GetValueOrDefault("audience");
                bool mine = audience == null || audience as string == viewer || audience is IEnumerable<string> many && many.Contains(viewer);
                var open = evt.Payload.Where(field => mine || evt.Payload.GetValueOrDefault("redact") is not IEnumerable<string> hidden || !hidden.Contains(field.Key));
                foreach (Match id in Regex.Matches(string.Join(" ", open.Select(field => JsonSerializer.Serialize(field.Value))), @"\bci-\d+\b|[^""\s]+:[^""\s]+")) Show(id.Value);
            }
            read = bus.Count;
        }
        void Show(string id) { seen.Add(id); if (names.TryGetValue(id, out var key)) seen.Add(key); }
    }

    private static byte[] Framed(byte[] body)
    {
        var message = new byte[4 + body.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(message, body.Length);
        body.CopyTo(message, 4);
        return message;
    }

    /// <summary>Messages no guest would send, while <paramref name="decision"/> is asked.</summary>
    private static IEnumerable<byte[]> Noise(long decision)
    {
        string submit = "{\"type\":\"submit\",\"id\":900,\"decision\":" + decision + ",\"answer\":";
        foreach (string text in new[]
        {
            "", " ", "null", "0", "[]", "{}", "\"concede\"", "{\"type\":\"concede\"", "{\"type\":\"concede\"}", "{\"type\":\"leave\",\"id\":900}", "{\"id\":900,\"type\":\"concede\"}x",
            "{\"type\":\"concede\",\"id\":900,\"playerId\":\"Player 1\"}", "{\"type\":\"concede\",\"id\":\"900\"}", "{\"type\":\"welcome\",\"protocol\":1}", "{\"type\":\"submit\",\"id\":900}",
            "{\"type\":\"submit\",\"id\":900,\"decision\":99999999999999999999,\"answer\":null}", new string('[', 5000),
            "{\"type\":\"submit\",\"id\":900,\"decision\":0,\"answer\":{\"kind\":\"Action\",\"action\":\"x\"}}", "{\"type\":\"validate\",\"id\":900,\"decision\":-1,\"answer\":null}",
            submit + "null}", submit + "{}}", submit + "{\"kind\":\"Action\"}}", submit + "{\"kind\":7}}", submit + "{\"kind\":\"Action\",\"action\":\"x\"}}", submit + "{\"kind\":\"Action\",\"action\":\"x\",\"playerId\":\"Player 1\"}}",
            submit + "{\"kind\":\"Opening\"}}", submit + "{\"kind\":\"Opening\",\"active\":\"ci-1\",\"bench\":[null]}}", submit + "{\"kind\":\"Opening\",\"active\":\"\",\"bench\":[\"\",\"\"]}}",
            submit + "{\"kind\":\"Opening\",\"bench\":[\"ci-1\",\"ci-1\",\"ci-2\"]}}",
            submit + "{\"kind\":\"Choice\"}}", submit + "{\"kind\":\"Choice\",\"choice\":{}}}", submit + "{\"kind\":\"Choice\",\"choice\":{\"contextId\":null}}}", submit + "{\"kind\":\"Choice\",\"choice\":{\"contextId\":\"choice-1\"}}}",
            submit + "{\"kind\":\"Choice\",\"choice\":{\"contextId\":\"choice-1\",\"selected\":[{\"id\":\"ci-1\",\"count\":2147483647},{\"id\":\"ci-2\",\"count\":2147483647}]}}}",
            submit + "{\"kind\":\"Choice\",\"choice\":{\"contextId\":\"choice-1\",\"allocations\":[{\"id\":null,\"count\":1}]}}}",
        }) yield return Framed(Encoding.UTF8.GetBytes(text));
        yield return Framed([0xff, 0xfe, 0x00, 0x80]);
        yield return Framed(new byte[Wire.GuestLimit + 1]);
        yield return Framed(new byte[2_000_000]);
    }

    /// <summary>
    /// After a guest checks an answer, checks of answers a changed guest could send to the same decision: well-formed, and wrong in every way the message allows. The host has
    /// to judge each one. One that made the check itself fail would stop the match.
    /// </summary>
    private static byte[] OddAnswers(ReadOnlySpan<byte> message)
    {
        if (Wire.Read<GuestMessage>(message.ToArray()) is not Validate { Answer: { } answer } asked) return [];
        string context = answer.Choice?.ContextId ?? "choice-1";
        string[] real = [.. answer.Choice?.InstanceIds ?? [], .. (answer.Choice?.Selected ?? []).Select(pick => pick.Id), .. (answer.Choice?.Allocations ?? []).Select(pick => pick.Id), .. answer.Bench ?? []];
        string[] ids = [.. real, "", "x", "ci-1", "pokemon:", "pokemon:ci-1", "card:ci-1", "energy:", "energy::", "energy:ci-1:nothing", "energy:discard:Player 1:fire", "assign:ci-1:", "tool:/", "tool:ci-1/", "yes"];
        var odd = new List<Answer> { new(AnswerKind.Action, Action: ""), new(AnswerKind.Choice), new(AnswerKind.Opening, Active: "", Bench: ids) };
        void Choose(ChoiceAnswer choice) => odd.Add(new(AnswerKind.Choice, Choice: choice));
        Choose(new() { ContextId = "" }); Choose(new() { ContextId = context });
        Choose(ChoiceAnswer.ForInstances(context, [])); Choose(ChoiceAnswer.ForInstances(context, ids)); Choose(ChoiceAnswer.ForInstances(context, [.. real, .. real]));
        Choose(ChoiceAnswer.ForEnergyType(context, "")); Choose(ChoiceAnswer.ForEnergyType(context, "nothing"));
        foreach (string id in ids) Choose(ChoiceAnswer.ForInstance(context, id));
        foreach (int count in new[] { 0, 1, 1000 })
        {
            Choose(ChoiceAnswer.ForSelected(context, ids.Select(id => new ChoiceQuantity(id, count)))); Choose(ChoiceAnswer.ForAllocations(context, ids.Select(id => new ChoiceQuantity(id, count))));
            foreach (string id in ids) { Choose(ChoiceAnswer.ForSelected(context, [new(id, count)])); Choose(ChoiceAnswer.ForAllocations(context, [new(id, count)])); }
        }
        return [.. odd.SelectMany(wrong => Wire.Write<GuestMessage>(new Validate(900, asked.Decision, wrong)))];
    }

    private static void PlayThroughNoise()
    {
        Parallel.For(0, 12, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 4) }, index =>
        {
            long seed = 9000 + index;
            Link? link = null; int next = index;
            var ending = SharedMatchTests.PlayMatch(seed, async seat => await RemoteSeat.JoinAsync(new Tap((link = await Link.OpenAsync(seat)).Guest)
            {
                // After each message: the same one again, which is late by then, and one that no guest would send.
                Sending = message =>
                {
                    var noise = Noise(0).ToArray();
                    return [.. message.Span, .. noise[next++ % noise.Length], .. OddAnswers(message.Span[4..])];
                },
            })).WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
            link!.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Check.Eq(SharedMatchTests.Endings.Value[index].Second, ending.Second, "seed " + seed);
        });
    }

    /// <summary>A guest that writes its own messages.</summary>
    private static async Task<HostMessage> Hear(Stream guest) => Wire.Read<HostMessage>((await Wire.ReceiveAsync(guest, Wire.HostLimit))!);
    private static async Task<Reply> Ask(Stream guest, byte[] message) { await guest.WriteAsync(message); return (Reply)await Hear(guest); }

    private static async Task RefuseMessages()
    {
        await using var match = await SharedMatchTests.Deal(31);
        await using var link = await Link.OpenAsync(match.Second);
        await using var first = await Table.SitAsync(match.First);
        var welcome = (Welcome)await Hear(link.Guest);
        Check.Eq("Player 2", welcome.PlayerId);
        long decision = welcome.Update.Decision!.Id;
        long theirs = await first.Host.On(() => first.Controller.Presentation!.Decision!.RequestId);
        var place = new Answer(AnswerKind.Opening, Active: welcome.Update.Decision.Opening![0], Bench: []);
        foreach (var message in Noise(decision).Append(Wire.Write<GuestMessage>(new Submit(900, theirs, place))))
        {
            var reply = await Ask(link.Guest, message);
            string what = Encoding.UTF8.GetString(message.AsSpan(4, Math.Min(message.Length - 4, 200)));
            Check.True(reply.Outcome.Kind is OutcomeKind.Refused or OutcomeKind.StaleToken || reply.Validation is { CanSubmit: false }, what + " is refused, not " + reply.Outcome.Kind);
            Check.True(reply.Updates == null && reply.Stopped == null, what);
        }
        Check.True((await Ask(link.Guest, Wire.Write<GuestMessage>(new Validate(1, decision, place)))).Validation!.CanSubmit);
        var accepted = await Ask(link.Guest, Wire.Write<GuestMessage>(new Submit(2, decision, place)));
        Check.True(accepted.Id == 2 && accepted.Outcome.Succeeded && accepted.Updates!.Count == 1, "the guest's own answer still counts");
        Check.Eq(OutcomeKind.StaleToken, (await Ask(link.Guest, Wire.Write<GuestMessage>(new Submit(3, decision, place)))).Outcome.Kind, "but only once");
        await first.AnswerAsync();
        Check.True(await first.Host.On(() => first.Controller is { Faulted: false, Presentation.Opponent.OpeningHidden: false }), "the match goes on at the host's table");

        // A length that is none: the connection ends, and the match does not.
        await link.Guest.WriteAsync(new byte[] { 0xff, 0xff, 0xff, 0xff });
        await link.Host.Ended;
        Check.True(await first.Host.On(() => !first.Controller.Faulted && first.Controller.HasActiveMatch) && !match.First.HasNews, "the host's match is still there");
    }

    private static async Task RandomDamage()
    {
        var random = new Random(4);
        for (int sent = 0, matches = 0; sent < 2000; matches++)
        {
            Check.True(matches < 50, "damage is hardly ever a good answer");
            await using var match = await SharedMatchTests.Deal(31);
            await using var link = await Link.OpenAsync(match.Second);
            var asked = ((Welcome)await Hear(link.Guest)).Update.Decision!;
            var good = Wire.Write<GuestMessage>(new Submit(5, asked.Id, new Answer(AnswerKind.Opening, Active: asked.Opening![0], Bench: [])));
            bool placed = false;
            while (!placed && sent < 2000)
            {
                var bad = good.ToArray();
                for (int changes = random.Next(1, 4); changes > 0; changes--) bad[random.Next(4, bad.Length)] = (byte)random.Next(256);
                var reply = await Ask(link.Guest, bad); sent++;
                // A change to the message's own number, or one that names another card, can still be an answer: then this match is past its opening.
                placed = reply.Outcome.Succeeded;
                Check.True(reply.Stopped == null && (placed || reply.Outcome.Kind is OutcomeKind.Refused or OutcomeKind.StaleToken), Encoding.UTF8.GetString(bad));
            }
            if (!placed) Check.True((await Ask(link.Guest, good)).Outcome.Succeeded, "the undamaged one is accepted");
            Check.False(match.First.HasNews && !(await match.First.AdvanceResultAsync()).Outcome.Succeeded, "the match goes on");
        }
    }

    private static async Task Concede()
    {
        foreach (bool guestGivesUp in new[] { true, false })
        {
            await using var match = await SharedMatchTests.Deal(5);
            await using var link = await Link.OpenAsync(match.Second);
            await using var first = await Table.SitAsync(match.First);
            await using var second = await Table.SitAsync(await RemoteSeat.JoinAsync(link.Guest));
            await SharedMatchTests.Open(first, second);
            await (guestGivesUp ? second : first).Controller.ConcedeAsync();
            foreach (var table in new[] { first, second }) await table.Until(c => c.Presentation!.Result != null, "the result");
            await link.Host.DisposeAsync();
            Check.Eq("connection.lost", (await second.Seat.ConcedeResultAsync("Player 2")).Outcome.Code, "the guest knows that the host is gone");
            Check.True(await second.Host.On(() => second.Controller is { Faulted: false } c && c.Presentation!.Result is { Reason: PocketEngine.Presentation.WinReason.Concede } result
                && result.WinnerId == (guestGivesUp ? "Player 1" : "Player 2")), "the result stays");
        }
    }

    private static async Task LoseConnection()
    {
        await using var match = await SharedMatchTests.Deal(77);
        await using var link = await Link.OpenAsync(match.Second);
        await using var first = await Table.SitAsync(match.First);
        var seat = await RemoteSeat.JoinAsync(link.Guest);
        await using var second = await Table.SitAsync(seat);
        await SharedMatchTests.Open(first, second);
        await link.Guest.DisposeAsync();
        await second.Until(c => c.Faulted, "the stop");
        Check.True(await second.Host.On(() => second.Controller is { AwaitingOpponent: false } c && c.Presentation is { IsReadOnly: true, Decision: null, Result: null }));
        Check.Eq("connection.lost", (await seat.ConcedeResultAsync(seat.PlayerId)).Outcome.Code, "a request without a connection is answered");
        await link.Host.Ended;
        Check.True(await first.Host.On(() => first.Controller is { Faulted: false, HasActiveMatch: true }));
        Check.True((await match.Second.ReadResultAsync("Player 2")).Outcome.Succeeded, "the seat is still open");
        await seat.DisposeAsync();
        Check.Eq(OutcomeKind.Closed, (await seat.ConcedeResultAsync(seat.PlayerId)).Outcome.Kind);
    }

    private static async Task Fault()
    {
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v4.json"));
        var session = new LocalGameSession(rules, TestData.Released, "shared-fault", 3, new(SharedMatchTests.Setup("Player 1", "honey-gather"), SeatController.Human),
            new(SharedMatchTests.Setup("Player 2", "mega-greninja-ex"), SeatController.Human)) { PeoplePlaceTogether = true };
        await using var match = await SharedMatch.OpenAsync(session, rules.RulesetId, "Player 1", "Player 2");
        var link = await Link.OpenAsync(match.Second);
        await using var second = await Table.SitAsync(await RemoteSeat.JoinAsync(link.Guest));
        IDisposable? injection = null;
        session.ConfigureEngineForTest(engine => injection = engine.Observe("Player 1", _ => throw new InvalidOperationException("private marker")));
        using (injection)
        {
            var (update, decision) = await second.Host.On(() => (second.Controller.Update!, second.Controller.Presentation!.Decision!));
            await second.Controller.SubmitIntentAsync(decision, second.Answer(update));
            await second.Until(c => c.Faulted, "the stop");
        }
        Check.False((await link.MessagesAsync()).Any(message => Encoding.UTF8.GetString(message).Contains("private marker")));
    }

    /// <summary>A session whose check of an answer can be made to fail.</summary>
    private sealed class Checks(IMatchSession inner) : IMatchSession
    {
        public bool Fail { get; set; }
        public SessionId SessionId => inner.SessionId;
        public Task<SessionResult<SessionProgress>> AdvanceResultAsync() => inner.AdvanceResultAsync();
        public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0) => inner.ReadResultAsync(viewer, cursor);
        public Task<SessionResult<DecisionRefusal?>> SubmitOfferResultAsync(DecisionToken token, ActionId actionId) => inner.SubmitOfferResultAsync(token, actionId);
        public Task<SessionResult<DecisionRefusal?>> SubmitResponseResultAsync(DecisionToken token, MatchIntent? response) => inner.SubmitResponseResultAsync(token, response);
        public Task<SessionResult<ResponseValidation>> ValidateResponseResultAsync(DecisionToken token, MatchIntent? draft) => !Fail ? inner.ValidateResponseResultAsync(token, draft)
            : Task.FromResult(new SessionResult<ResponseValidation>(new(OutcomeKind.InfrastructureFailure, "operation.failed", FailureDomain.Request, StateChange.Unchanged, TokenValidity.Valid, true,
                MessageRef.Create("failure.read"), "test")));
        public Task<SessionResult<DecisionRefusal?>> ConcedeResultAsync(string viewer) => inner.ConcedeResultAsync(viewer);
        public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => inner.CaptureResultAsync();
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private static async Task FailCheck()
    {
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v4.json"));
        foreach (string way in new[] { "guest's draft", "guest's answer", "host's draft" })
        {
            var session = new Checks(new LocalGameSession(rules, TestData.Released, "shared-check", 3, new(SharedMatchTests.Setup("Player 1", "honey-gather"), SeatController.Human),
                new(SharedMatchTests.Setup("Player 2", "mega-greninja-ex"), SeatController.Human)) { PeoplePlaceTogether = true });
            await using var match = await SharedMatch.OpenAsync(session, rules.RulesetId, "Player 1", "Player 2");
            await using var link = await Link.OpenAsync(match.Second);
            await using var first = await Table.SitAsync(match.First);
            var seat = await RemoteSeat.JoinAsync(link.Guest);
            await using var second = await Table.SitAsync(seat);
            var asking = way == "host's draft" ? first : second;
            var (update, decision) = await asking.Host.On(() => (asking.Controller.Update!, asking.Controller.Presentation!.Decision!));
            var answer = asking.Answer(update);
            session.Fail = true;
            if (way == "guest's answer")
            {
                var outcome = (await seat.SubmitResponseResultAsync(decision.Token, answer)).Outcome;
                Check.True(outcome is { Kind: OutcomeKind.InfrastructureFailure, RetrySafe: false, TokenValidity: TokenValidity.Invalid }, "the guest is told that it is final, not that the answer is wrong");
            }
            else await asking.Controller.UpdateDraftAsync(decision.Token, answer);
            foreach (var table in new[] { first, second })
            {
                await table.Until(c => c.Faulted, "the stop after the " + way);
                Check.True(await table.Host.On(() => table.Controller is { CanRetry: false, AwaitingOpponent: false } c && c.Presentation is { IsReadOnly: true, Decision: null, Result: null }), way);
            }
            session.Fail = false;
            Check.Eq(OutcomeKind.InfrastructureFailure, (await asking.Seat.SubmitResponseResultAsync(decision.Token, answer)).Outcome.Kind, "no move is made in a match that has stopped");
            Check.Eq(OutcomeKind.InfrastructureFailure, (await match.First.ConcedeResultAsync("Player 1")).Outcome.Kind);
        }
    }

    private static async Task NoHost()
    {
        foreach (var (offer, what) in new (byte[], string)[]
        {
            (Encoding.ASCII.GetBytes("SSH-2.0-OpenSSH_9.6\r\n"), "another program"), (Framed(Encoding.UTF8.GetBytes("{\"type\":\"concede\",\"id\":1}")), "a guest"),
            (Framed(Encoding.UTF8.GetBytes("{\"type\":\"welcome\"}")), "an empty welcome"),
        })
            await Refuses<InvalidDataException>(() => RemoteSeat.JoinAsync(new MemoryStream(offer)), what);

        await using var match = await SharedMatchTests.Deal(5);
        var link = await Link.OpenAsync(match.Second);
        await Hear(link.Guest);
        var welcome = Wire.Read<HostMessage>((await link.MessagesAsync())[0]) as Welcome;
        await Refuses<InvalidDataException>(() => RemoteSeat.JoinAsync(new MemoryStream(Wire.Write<HostMessage>(welcome! with { Protocol = Wire.Protocol + 1 }))), "another protocol");

        using var silent = new LanListener(IPAddress.Loopback);
        using var patience = new CancellationTokenSource(50);
        var connection = await LanConnection.ConnectAsync(IPAddress.Loopback, silent.Port);
        await Refuses<OperationCanceledException>(() => RemoteSeat.JoinAsync(connection, patience.Token), "a host that says nothing");
    }

    private static async Task Refuses<T>(Func<Task> join, string what) where T : Exception
    {
        try { await join(); }
        catch (T) { return; }
        throw new Exception(what + " is not turned away");
    }

    private static async Task TwoPrograms()
    {
        const long seed = 9003;
        using var listener = new LanListener(IPAddress.Loopback);
        string program = Environment.ProcessPath!;
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true };
        if (Path.GetFileNameWithoutExtension(program) == "dotnet") start.ArgumentList.Add(typeof(LanMatchTests).Assembly.Location);
        start.ArgumentList.Add("--lan-guest"); start.ArgumentList.Add(listener.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var guest = Process.Start(start)!;
        try
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            await using var match = await SharedMatchTests.Deal(seed);
            await using var host = SeatHost.Serve(match.Second, await listener.AcceptAsync(patience.Token));
            await using var first = await Table.SitAsync(match.First);
            await first.PlayAsync();
            string said = await guest.StandardOutput.ReadToEndAsync(patience.Token);
            await guest.WaitForExitAsync(patience.Token);
            Check.Eq(0, guest.ExitCode, said);
            var ending = (await match.Second.ReadResultAsync("Player 2")).Value!;
            Check.Eq(GameStatus.Finished, ending.View.Status);
            Check.Eq(Digest(ending.View), said.Trim(), "the other program ends on the same board");
        }
        finally { if (!guest.HasExited) guest.Kill(); }
    }

    private static string Digest(GameView view) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(SharedMatchTests.Json(view))));

    /// <summary>The second program of <see cref="TwoPrograms"/>: joins the host on this port, plays the match and prints a digest of the board it ends on.</summary>
    internal static int PlayAsGuest(int port)
    {
        Complete(PlayAsync());
        return 0;
        async Task PlayAsync()
        {
            await using var table = await Table.SitAsync(await RemoteSeat.JoinAsync(await LanConnection.ConnectAsync(IPAddress.Loopback, port)), scriptSeed: 2);
            await table.PlayAsync();
            Console.WriteLine(Digest(table.Shown[^1].View));
        }
    }

    private static void NetworkBoundary()
    {
        string root = World.RepoRoot();
        foreach (string file in new[] { "src", "clients", "tools" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs*", SearchOption.AllDirectories)))
        {
            var parts = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar);
            if (parts.Any(part => part is "bin" or "obj") || parts[1] is "PocketEngine.Lan" or "PocketEngine.Tests") continue;
            string text = File.ReadAllText(file);
            // The client both hosts share plays through one class, and its checks reach into that.
            bool may = Path.GetFileName(file) is "PocketEngine.Client.Avalonia.csproj" or "LanPlay.cs" || parts[1] == "PocketEngine.Client.Smoke" && file.EndsWith(".cs", StringComparison.Ordinal);
            if (!may) Check.False(Regex.IsMatch(text, @"\bPocketEngine\.Lan\b"), file);
            // Asking for a page (ReviewCards fetches its card list) is not a connection between two devices.
            Check.False(Regex.IsMatch(text, @"\bSystem\.Net\.Sockets\b|\b(?:TcpClient|TcpListener|UdpClient|NetworkStream)\b"), file);
        }
    }
}
