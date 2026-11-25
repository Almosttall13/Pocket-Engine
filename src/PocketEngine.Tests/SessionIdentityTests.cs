using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class SessionIdentityTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("SES-7 delivered snapshot collections are detached from engine state and subsequent reads", () => Run(DetachedSnapshot()));
        yield return ("SES-5 repeated seat queries and captures preserve snapshot, events, decision and recording RNG state", () => Run(QueryPurity()));
        yield return ("SES-1 session identities are process-unique under concurrency and restore never reuses an identity", () => Run(Identity()));
        yield return ("SES-2 decision tokens round-trip by value, remain stable on reads and change across decisions and viewers", () => Run(Decisions()));
        yield return ("SES-3 stale, foreign-session, wrong-viewer, default and consumed tokens leave state events and recording unchanged", () => Run(Refusals()));
        yield return ("SES-3 concurrent duplicate tokens consume exactly one decision and an illegal response leaves the token usable", () => Run(Concurrent()));
        yield return ("SES-3 decision staleness in App and Client never relies on object reference equality", () =>
        {
            string root = World.RepoRoot();
            foreach (string file in new[] { "PocketEngine.App/MatchController.cs", "PocketEngine.Client/MatchForm.cs", "PocketEngine.Client/DecisionPanel.cs", "PocketEngine.Client/ContextualActionPanel.cs" })
                Check.True(!File.ReadAllText(Path.Combine(root, "src", file)).Contains("ReferenceEquals", StringComparison.Ordinal), file);
        });
    }

    private static async Task DetachedSnapshot()
    {
        await using var session = Start();
        var seat = await Waiting(session);
        string before = (await session.CaptureAsync()).ToJson();
        string snapshot = JsonSerializer.Serialize(seat.View);
        if (seat.View.Players is IDictionary<string, PocketEngine.Model.PlayerView> players && !players.IsReadOnly) players.Clear();
        if (seat.Events is Array events) Array.Clear(events);
        Check.Eq(snapshot, JsonSerializer.Serialize((await session.ReadSeatAsync("A")).View));
        Check.Eq(before, (await session.CaptureAsync()).ToJson());
    }

    private static async Task QueryPurity()
    {
        await using var session = Start();
        var seat = await Waiting(session);
        string before = (await session.CaptureAsync()).ToJson();
        string snapshot = JsonSerializer.Serialize(seat.View);
        string events = JsonSerializer.Serialize(seat.Events);
        for (int i = 0; i < 20; i++)
        {
            var read = await session.ReadSeatAsync(seat.View.ViewerId!);
            Check.Eq(snapshot, JsonSerializer.Serialize(read.View));
            Check.Eq(events, JsonSerializer.Serialize(read.Events));
            Check.Eq(seat.NextEventSequence, read.NextEventSequence);
            Check.Eq(seat.Decision!.Token, read.Decision!.Token);
            Check.Eq(before, (await session.CaptureAsync()).ToJson());
        }
    }

    private static void Run(Task task) => task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
    private static readonly Ruleset Rules = new()
    {
        RulesetId = "token-fixture",
        Deck = new DeckConfig { Size = 1, MaxCopiesPerCard = 1, StartingHandSize = 1 },
    };
    private static readonly CardDatabase Cards = new CardDatabase().Add(World.Mon("Token Basic", "fire", 50));
    private static LocalGameSession Start() => new(Rules, Cards, "same-game-id", 17,
        new(new("A", ["fire"], [new("t:Token Basic", 1)]), SeatController.Human),
        new(new("B", ["fire"], [new("t:Token Basic", 1)]), SeatController.Human));
    private static async Task<SeatUpdate> Waiting(LocalGameSession session)
    {
        var progress = await session.AdvanceAsync();
        Check.True(progress.WaitingPlayerId != null);
        return await session.ReadSeatAsync(progress.WaitingPlayerId!);
    }
    private static PlayerAction Answer(SeatUpdate update) => new SetupPlacementAction(update.View.ViewerId!,
        update.Decision!.Opening!.Candidates[0].InstanceId, []);
    private static async Task<string> State(LocalGameSession session, string viewer) => JsonSerializer.Serialize(new
    {
        Update = await session.ReadSeatAsync(viewer),
        Recording = (await session.CaptureAsync()).ToJson(),
    });

    private static async Task Identity()
    {
        var ids = await Task.WhenAll(Enumerable.Range(0, 64).Select(_ => Task.Run(async () =>
        {
            await using var session = Start();
            return session.SessionId;
        })));
        Check.Eq(ids.Length, ids.Distinct().Count());
        Check.True(ids.All(id => id != default));
        await using var original = Start();
        var first = await Waiting(original);
        var file = await original.CaptureAsync();
        await using var restored = LocalGameSession.Restore(Rules, Cards, file);
        var resumed = await Waiting(restored);
        Check.True(original.SessionId != restored.SessionId);
        Check.Eq(first.Decision!.Id, resumed.Decision!.Id);
        Check.True(first.Decision.Token != resumed.Decision.Token);
        Check.Eq(file.ToJson(), (await restored.CaptureAsync()).ToJson(), "process identity must not enter the save/recording");
        Check.True((await restored.SubmitDecisionAsync(first.Decision.Token, Answer(resumed)))?.IsStale == true);
    }

    private static async Task Decisions()
    {
        await using var session = Start();
        var first = await Waiting(session);
        var token = first.Decision!.Token;
        Check.Eq(session.SessionId, token.SessionId);
        Check.Eq(first.View.ViewerId, token.ViewerId);
        Check.Eq(token, (await Waiting(session)).Decision!.Token);
        var copy = JsonSerializer.Deserialize<DecisionToken>(JsonSerializer.Serialize(token));
        Check.Eq(token, copy);
        Check.True(await session.SubmitDecisionAsync(copy, Answer(first)) == null);
        var next = await Waiting(session);
        Check.True(next.Decision!.Id > token.DecisionId);
        Check.True(next.Decision.Token != token && next.Decision.Token.ViewerId != token.ViewerId);
        Check.Eq(token.SessionId, next.Decision.Token.SessionId);
        Check.Eq(next.Decision.Token, new BattlefieldProjector(Cards, 3).Project(next).Decision!.Token);
    }

    private static async Task Refusals()
    {
        await using var session = Start();
        await using var foreign = Start();
        var current = await Waiting(session);
        var other = await Waiting(foreign);
        var token = current.Decision!.Token;
        Check.Eq(token.DecisionId, other.Decision!.Token.DecisionId);
        var invalid = new[] { default, other.Decision.Token, token with { DecisionId = token.DecisionId + 1 }, token with { ViewerId = "B" }, token with { ViewerId = null! } };
        foreach (var rejected in invalid)
        {
            string before = await State(session, "A");
            Check.True((await session.SubmitDecisionAsync(rejected, Answer(current)))?.IsStale == true);
            Check.Eq(before, await State(session, "A"));
        }
        Check.True(await session.SubmitDecisionAsync(token, Answer(current)) == null);
        await Waiting(session);
        string after = await State(session, "A");
        Check.True((await session.SubmitDecisionAsync(token, Answer(current)))?.IsStale == true);
        Check.Eq(after, await State(session, "A"));
    }

    private static async Task Concurrent()
    {
        await using var session = Start();
        var current = await Waiting(session);
        var token = current.Decision!.Token;
        string before = await State(session, "A");
        Check.True((await session.SubmitDecisionAsync(token, new SetupPlacementAction("A", "missing", [])))?.IsStale == false);
        Check.True((await session.SubmitDecisionAsync(token, new SetupPlacementAction("B", "missing", [])))?.IsStale == false);
        Check.Eq(before, await State(session, "A"));
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => session.SubmitDecisionAsync(token, Answer(current)))));
        Check.Eq(1, results.Count(r => r == null));
        Check.True(results.Where(r => r != null).All(r => r!.IsStale));
        Check.Eq(1, (await session.CaptureAsync()).ReadRecording().Actions.Count);
    }
}
