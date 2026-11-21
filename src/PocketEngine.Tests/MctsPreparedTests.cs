using System.Diagnostics;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

internal sealed class PreparedSearchFixture : IDisposable
{
    internal RulesEngine Engine { get; }
    internal GameDriver Driver { get; }
    private readonly Dictionary<string, Determinizer> _samplers;
    internal string Actor => Engine.State.PendingChoice?.PlayerId ?? Engine.State.ActivePlayerId!;
    internal DecisionRequest Request => new(Engine.State.PendingChoice != null ? DecisionKind.PendingChoice : DecisionKind.Action,
        Engine.ViewFor(Actor), Engine.GenerateLegalActions(Actor));

    internal PreparedSearchFixture(long seed = 1122, bool setup = false)
    {
        var cards = TestData.Released;
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v2.json"));
        Engine = new(rules, cards, new EventBus(), new Rng(seed)) { RecordActions = true, VerifyInvariants = true };
        _samplers = new[] { "A", "B" }.ToDictionary(id => id, id => new Determinizer(Engine, id));
        PlayerSetup Seat(string id, string deckId)
        {
            var deck = DeckList.LoadFromFile(Path.Combine(World.RepoRoot(), "data/decks", deckId + ".json"));
            return new(id, deck.EnergyTypes, deck.Resolve(cards));
        }
        Engine.StartGame("d16-fixture", [Seat("A", "honey-gather"), Seat("B", "mega-greninja-ex")], seed);
        Driver = new(Engine, cards, GameDriver.AgentRng(seed));
        if (!setup) Driver.Setup();
    }
    internal MctsAgent Agent(MctsOptions options, string? player = null, MctsObserver? observer = null) =>
        new(player ?? Actor, TestData.Released, _samplers[player ?? Actor], options, observer);
    public void Dispose() { foreach (var sampler in _samplers.Values) sampler.Dispose(); }
}

public static class MctsPreparedTests
{
    internal static MctsOptions Options(int iterations = 24, int threads = 1, TimeSpan? budget = null) =>
        new() { Iterations = iterations, Determinizations = 4, RolloutDepth = 12, Threads = threads, Seed = 17, TimeBudget = budget };
    internal static async Task WaitForIteration(MctsAgent.PreparedMctsDecision prepared, Task worker)
    {
        var watchdog = Stopwatch.StartNew();
        while (!prepared.Searches.Any(s => s.Iterations > 0))
        {
            if (worker.IsCompleted) { await worker; throw new InvalidOperationException("Expected a running search"); }
            if (watchdog.Elapsed > TimeSpan.FromSeconds(10)) throw new InvalidOperationException("Search did not begin");
            await Task.Delay(1);
        }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("MCTS preparation and iteration metrics preserve actions and non-timing telemetry, including a throwing sink", () =>
        {
            using var fixture = new PreparedSearchFixture();
            var request = fixture.Request;
            var baseline = fixture.Agent(Options());
            var expected = baseline.DecideAction(request.View, request.Legal)!;
            var samples = new List<OperationMeasurement>();
            var measured = fixture.Agent(Options());
            measured.Metrics = new OperationMetrics { Observer = samples.Add };
            var actual = measured.DecideAction(request.View, request.Legal)!;
            Assert.Equal(ActionJson.Serialize(expected), ActionJson.Serialize(actual));
            Assert.Equal(baseline.LastSearch!.Stats!.WithoutTiming(), measured.LastSearch!.Stats!.WithoutTiming());
            Assert.Equal(1, samples.Count(s => s.Stage == "agent.mcts_prepare"));
            Assert.Equal(24, samples.Count(s => s.Stage == "agent.mcts_iteration"));
            var throwing = fixture.Agent(Options());
            throwing.Metrics = new OperationMetrics { Observer = _ => throw new InvalidOperationException("diagnostic failure") };
            Assert.Equal(ActionJson.Serialize(expected), ActionJson.Serialize(throwing.DecideAction(request.View, request.Legal)!));
            Assert.Equal(25L, throwing.Metrics.ObserverFailures);
        });

        yield return ("D16 prepared search preserves legacy actions and non-timing telemetry on one and multiple threads", () =>
        {
            foreach (int threads in new[] { 1, 2 })
            {
                using var fixture = new PreparedSearchFixture();
                var request = fixture.Request;
                Assert.True(request.Legal.Count > 1);
                var legacy = fixture.Agent(Options(threads: threads));
                var expected = legacy.DecideAction(request.View, request.Legal)!;
                var prototype = fixture.Agent(Options(threads: threads));
                string before = fixture.Engine.Save();
                using var prepared = prototype.Prepare(request);
                Assert.Equal(before, fixture.Engine.Save(), "preparation does not consume live RNG or mutate state");
                var actual = prototype.DecideAsync(prepared).GetAwaiter().GetResult();
                Assert.Equal(ActionJson.Serialize(expected), ActionJson.Serialize(actual!));
                Assert.Equal(legacy.LastSearch!.Stats!.WithoutTiming(), prototype.LastSearch!.Stats!.WithoutTiming());
                Assert.Equal(before, fixture.Engine.Save(), "a proposal is not admission");
                Assert.Equal(0, prepared.Searches.Length, "completed handles release tree references");
            }
        });

        yield return ("D16 cancellation during search discards trees, preserves state and telemetry, and leaves the next search reproducible", () =>
        {
            foreach (int threads in new[] { 1, 2 })
            {
                using var fixture = new PreparedSearchFixture();
                int notifications = 0;
                var agent = fixture.Agent(Options(100000, threads), observer: _ => notifications++);
                string before = fixture.Engine.Save();
                using var prepared = agent.Prepare(fixture.Request);
                using var cancellation = new CancellationTokenSource();
                var worker = agent.DecideAsync(prepared, cancellation.Token);
                try
                {
                    WaitForIteration(prepared, worker).GetAwaiter().GetResult();
                    Assert.Throws<InvalidOperationException>(prepared.Dispose, "active data cannot be disposed underneath its worker");
                    Assert.Throws<InvalidOperationException>(() => agent.Prepare(fixture.Request), "no live preparation during a worker on the same agent");
                }
                finally { cancellation.Cancel(); }
                Assert.Throws<OperationCanceledException>(() => worker.GetAwaiter().GetResult());
                Assert.Equal(before, fixture.Engine.Save());
                Assert.Equal(0, notifications);
                Assert.True(agent.LastSearch == null);
                Assert.Equal(0, prepared.Searches.Length);
            }
            using var retryFixture = new PreparedSearchFixture();
            var retryAgent = retryFixture.Agent(Options());
            using var unused = retryAgent.Prepare(retryFixture.Request);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => retryAgent.DecideAsync(unused, cancelled.Token).GetAwaiter().GetResult());
            using var retry = retryAgent.Prepare(retryFixture.Request);
            var action = retryAgent.DecideAsync(retry).GetAwaiter().GetResult();
            var fresh = retryFixture.Agent(Options());
            Assert.Equal(ActionJson.Serialize(fresh.DecideAction(retryFixture.Request.View, retryFixture.Request.Legal)!), ActionJson.Serialize(action!));
        });

        yield return ("D16 search can finish from prepared forks while the live engine is changing", () =>
        {
            using var fixture = new PreparedSearchFixture();
            var agent = fixture.Agent(Options());
            using var prepared = agent.Prepare(fixture.Request);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            using var subscription = fixture.Engine.Observe(fixture.Actor, _ => { entered.Set(); release.Wait(); });
            var mutation = Task.Run(() => fixture.Engine.PerformAction(new EndTurnAction(fixture.Actor)));
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)), "source mutation began");
                var proposal = agent.DecideAsync(prepared).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                Assert.True(proposal != null && agent.LastSearch!.Failed == 0, "search does not try to fork/read the changing source engine");
            }
            finally { release.Set(); mutation.GetAwaiter().GetResult(); }
        });

        yield return ("D16 handles are owned, single-use, stale after another decision and safe to abandon", () =>
        {
            using var fixture = new PreparedSearchFixture();
            var agent = fixture.Agent(Options());
            var other = fixture.Agent(Options());
            using var prepared = agent.Prepare(fixture.Request);
            using var stale = agent.Prepare(fixture.Request);
            Assert.Throws<ArgumentException>(() => other.DecideAsync(prepared).GetAwaiter().GetResult());
            agent.DecideAsync(prepared).GetAwaiter().GetResult();
            Assert.Throws<InvalidOperationException>(() => agent.DecideAsync(prepared).GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => agent.DecideAsync(stale).GetAwaiter().GetResult());
            stale.Dispose(); stale.Dispose();
            Assert.Equal(0, stale.Searches.Length);
        });

        yield return ("D16 budget covers queued time and cancellation is distinct from timeout", () =>
        {
            using var fixture = new PreparedSearchFixture();
            var agent = fixture.Agent(Options(budget: TimeSpan.FromSeconds(10)));
            string before = fixture.Engine.Save();
            using var prepared = agent.Prepare(fixture.Request);
            prepared.Control = prepared.Control with { Started = Stopwatch.GetTimestamp() - Stopwatch.Frequency * 20 };
            Assert.Throws<TimeoutException>(() => agent.DecideAsync(prepared).GetAwaiter().GetResult());
            Assert.Equal(before, fixture.Engine.Save());
            Assert.True(agent.LastSearch == null);
            using var token = new CancellationTokenSource();
            token.Cancel();
            Assert.Throws<OperationCanceledException>(() => agent.Prepare(fixture.Request, token.Token));
        });

        yield return ("D16 opening and forced decisions use prepared responses without searching", () =>
        {
            using var opening = new PreparedSearchFixture(setup: true);
            var agent = opening.Agent(Options(), "A");
            var request = new DecisionRequest(DecisionKind.Setup, opening.Engine.ViewFor("A"), []);
            using var prepared = agent.Prepare(request);
            var action = agent.DecideAsync(prepared).GetAwaiter().GetResult();
            Assert.True(action is SetupPlacementAction && opening.Engine.WouldAdmit(action, out _));
            using var fixture = new PreparedSearchFixture();
            var forcedAgent = fixture.Agent(Options());
            var forced = fixture.Request with { Legal = [fixture.Request.Legal[0]] };
            using var forcedPrepared = forcedAgent.Prepare(forced);
            Assert.Equal(0, forcedPrepared.Searches.Length);
            Assert.Equal(ActionJson.Serialize(forced.Legal[0]), ActionJson.Serialize(forcedAgent.DecideAsync(forcedPrepared).GetAwaiter().GetResult()!));
            Assert.True(forcedAgent.LastSearch == null);
        });

        yield return ("D16 pending-choice responses retain legacy choice selection and search statistics", () =>
        {
            for (long seed = 1; seed <= 12; seed++)
            {
                using var fixture = new PreparedSearchFixture(seed);
                for (int step = 0; step < 200 && fixture.Engine.State.Status == GameStatus.InProgress; step++)
                {
                    var request = fixture.Request;
                    if (request.Kind == DecisionKind.PendingChoice && request.Legal.Count > 1)
                    {
                        var legacy = fixture.Agent(Options());
                        var expected = legacy.DecidePendingChoice(request.View, request.Legal.OfType<SubmitChoiceAction>().ToArray());
                        var prototype = fixture.Agent(Options());
                        string before = fixture.Engine.Save();
                        using var prepared = prototype.Prepare(request);
                        var actual = prototype.DecideAsync(prepared).GetAwaiter().GetResult();
                        Assert.True(actual is SubmitChoiceAction && fixture.Engine.WouldAdmit(actual, out _));
                        Assert.Equal(ActionJson.Serialize(expected), ActionJson.Serialize(actual!));
                        Assert.Equal(legacy.LastSearch!.Stats!.WithoutTiming(), prototype.LastSearch!.Stats!.WithoutTiming());
                        Assert.Equal(before, fixture.Engine.Save());
                        return;
                    }
                    fixture.Driver.Step();
                }
            }
            throw new InvalidOperationException("No multi-answer pending choice was exercised");
        });
    }
}
