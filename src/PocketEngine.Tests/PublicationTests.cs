using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class PublicationTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("SES-15 snapshot readiness and event prefix remain atomic during competing reads and setup submission", () => Run(AtomicRead()));
        yield return ("SES-17 PRS-14 SES-19 duplicate history is dropped by sequence and contradictory events cannot change snapshot state", () => Run(HistoryTruth()));
        yield return ("SES-14 session revisions advance with decisions and accepted commands, never with queries or refusals", () => Run(Revisions()));
        yield return ("SES-16 apply gate rejects old, duplicate, foreign, wrong-viewer, malformed-token and obsolete-generation frames", Gate);
        yield return ("SES-16 publications are applied only on the gate owner thread", Owner);
        yield return ("SES-20 captured asynchronous completions expire on handoff, replacement, seek and disposal", Lifetimes);
        yield return ("SES-14 SES-20 replay reads preserve revisions, stepping advances them and restart creates a fresh scope", () => Run(Replay()));
    }

    private static async Task AtomicRead()
    {
        await using var session = Start();
        await session.AdvanceAsync();
        var first = await session.ReadSeatAsync("A");
        Check.True(!first.View.Player("A").SetupReady);
        var queries = Enumerable.Range(0, 64).Select(_ => Task.Run(() => session.ReadSeatAsync("A"))).ToArray();
        var submit = session.SubmitDecisionAsync(first.Decision!.Token,
            new SetupPlacementAction("A", first.Decision.Opening!.Candidates[0].InstanceId, []));
        Check.True(await submit == null, "setup mutation must actually be admitted");
        Check.True((await session.ReadSeatAsync("A")).View.Player("A").SetupReady);
        var reads = (await Task.WhenAll(queries)).Append(first).Append(await session.ReadSeatAsync("A"));
        foreach (var read in reads)
        {
            Check.Eq(read.NextEventSequence, read.Events.Count);
            Check.Seq(Enumerable.Range(0, read.NextEventSequence), read.Events.Select(evt => evt.Seq));
            Check.Eq(read.View.Player("A").SetupReady, read.Events.Any(evt => evt.Type == "SetupPlacement"));
        }
    }

    private static async Task HistoryTruth()
    {
        await using var session = Start();
        var read = await session.ReadSeatAsync("A");
        var bus = new PocketEngine.Events.EventBus();
        bus.Emit(new PocketEngine.Events.TurnStarted("A", 999, "fire"));
        read = read with { Events = bus.GetLogFor("A"), NextEventSequence = bus.Count };
        var history = new MatchHistory(Cards);
        history.Add(read); var first = history.Snapshot(); history.Add(read);
        Check.Eq(first.PresentedEvents.Length, history.Snapshot().PresentedEvents.Length);
        var frame = new BattlefieldProjector(Cards, 3).Project(read, history.Snapshot());
        Check.Eq(read.View.TurnNumber, frame.Turn.Number);
        Check.True(frame.Turn.Number != 999);
    }
    private static void Run(Task task) => task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
    private static readonly Ruleset Rules = new() { RulesetId = "publication-fixture", Deck = new DeckConfig { Size = 1, MaxCopiesPerCard = 1, StartingHandSize = 1 } };
    private static readonly CardDatabase Cards = new CardDatabase().Add(World.Mon("Publication Basic", "fire", 50));
    private static LocalGameSession Start() => new(Rules, Cards, "same-game", 17,
        new(new("A", ["fire"], [new("t:Publication Basic", 1)]), SeatController.Human),
        new(new("B", ["fire"], [new("t:Publication Basic", 1)]), SeatController.Human));
    private static async Task Revisions()
    {
        await using var session = Start();
        var initial = await session.ReadSeatAsync("A");
        await session.AdvanceAsync();
        var waiting = await session.ReadSeatAsync("A");
        Check.True(waiting.Revision > initial.Revision);
        Check.Eq(session.SessionId, waiting.SessionId);
        string recording = (await session.CaptureAsync()).ToJson();
        await session.AdvanceAsync();
        Check.Eq(waiting.Revision, (await session.ReadSeatAsync("A")).Revision);
        Check.Eq(recording, (await session.CaptureAsync()).ToJson());
        var token = waiting.Decision!.Token;
        await session.SubmitDecisionAsync(token, new SetupPlacementAction("A", "missing", []));
        Check.Eq(waiting.Revision, (await session.ReadSeatAsync("A")).Revision);
        var accepted = new SetupPlacementAction("A", waiting.Decision.Opening!.Candidates[0].InstanceId, []);
        await session.SubmitDecisionAsync(token, accepted);
        var reads = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => session.ReadSeatAsync("A")));
        Check.True(reads.All(r => r.Revision > waiting.Revision && r.Revision == reads[0].Revision
            && r.NextEventSequence == reads[0].NextEventSequence && r.Decision == null));
        var frame = new BattlefieldProjector(Cards, 3).Project(reads[0], viewGeneration: 4);
        Check.Eq(reads[0].Revision, frame.Revision); Check.Eq(reads[0].NextEventSequence, frame.EventCursor);
        Check.True(frame.Events.PresentedEvents.All(e => e.Revision == frame.Revision));
        var history = new MatchHistory(Cards); history.Add(waiting);
        Check.Throws<ArgumentException>(() => history.Add(waiting with { SessionId = new SessionId(session.SessionId.Value + 1) }));
        Check.Eq(JsonSerializer.Serialize(reads[0].View), JsonSerializer.Serialize((await session.ReadSeatAsync("A")).View));
    }
    private static BattlefieldPresentation Frame()
    {
        using var close = new SyncSession(Start());
        close.Session.AdvanceAsync().GetAwaiter().GetResult();
        return new BattlefieldProjector(Cards, 3).Project(close.Session.ReadSeatAsync("A").GetAwaiter().GetResult(), viewGeneration: 1);
    }
    private sealed record SyncSession(LocalGameSession Session) : IDisposable
    {
        public void Dispose() => Session.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
    private static void Gate()
    {
        var frame = Frame();
        using var gate = new ViewPublicationGate();
        gate.Reset(frame.Scope);
        foreach (var rejected in new[]
        {
            frame with { SessionId = new SessionId(frame.SessionId.Value + 1000) }, frame with { ViewerId = "B" },
            frame with { ViewGeneration = 0 }, frame with { Revision = -1 }, frame with { EventCursor = -1 },
            frame with { Decision = frame.Decision! with { Token = frame.Decision.Token with { ViewerId = "B" } } },
        }) Check.True(!gate.TryApply(rejected));
        Check.True(gate.TryApply(frame));
        Check.True(!gate.TryApply(frame with { }));
        Check.True(gate.TryApply(frame with { Revision = frame.Revision + 2 }));
        Check.True(!gate.TryApply(frame with { Revision = frame.Revision + 1 }));
        gate.Advance(frame.SessionId, frame.ViewerId);
        Check.True(!gate.TryApply(frame with { Revision = frame.Revision + 100 }));
        Check.True(gate.TryApply(frame with { ViewGeneration = gate.Current.Generation }));
    }
    private static void Owner()
    {
        var frame = Frame();
        using var gate = new ViewPublicationGate(); gate.Reset(frame.Scope);
        Check.True(Task.Run(() =>
        {
            try { gate.TryApply(frame); return false; } catch (InvalidOperationException) { return true; }
        }).GetAwaiter().GetResult());
        Check.True(gate.TryApply(frame), "a rejected off-owner attempt cannot consume the revision");
    }
    private static void Lifetimes()
    {
        using var gate = new ViewPublicationGate();
        var current = gate.Advance(new SessionId(8), "A");
        foreach (var next in new[] { (new SessionId(8), (string?)null), (new SessionId(8), "B"), (new SessionId(9), "A"), (new SessionId(9), "A") })
        {
            var completion = new TaskCompletionSource<ViewScope>(TaskCreationOptions.RunContinuationsAsynchronously);
            var captured = current;
            current = gate.Advance(next.Item1, next.Item2);
            Task.Run(() => completion.SetResult(captured)).GetAwaiter().GetResult();
            Check.True(!gate.IsCurrent(completion.Task.GetAwaiter().GetResult()));
            Check.True(current.Generation > captured.Generation && gate.IsCurrent(current));
        }
        gate.Dispose(); Check.True(!gate.IsCurrent(current));
    }
    private static async Task Replay()
    {
        await using var session = Start(); await session.AdvanceAsync();
        var first = await session.ReadSeatAsync("A");
        await session.SubmitDecisionAsync(first.Decision!.Token, new SetupPlacementAction("A", first.Decision.Opening!.Candidates[0].InstanceId, []));
        var recording = (await session.CaptureAsync()).ReadRecording();
        var replay = new LocalMatchReplay(recording, Rules, Cards, "A");
        var before = replay.Read(); Check.Eq(before.Revision, replay.Read().Revision);
        var after = replay.Next(); Check.True(after.Revision > before.Revision);
        var restart = new LocalMatchReplay(recording, Rules, Cards, "A");
        Check.True(restart.SessionId != replay.SessionId);
        Check.Eq(before.Revision, restart.Read().Revision);
    }
}
