using System.Collections.Concurrent;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

public static class OperationMetricsTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("LIF-15 nearest-rank quantiles omit tails below sufficient sample counts", () =>
        {
            Check.Eq(new MetricQuantiles(null, null, null), MetricQuantiles.From([]));
            Check.Eq(new MetricQuantiles(3, null, null), MetricQuantiles.From([5, 1, 3]));
            Check.Eq(new MetricQuantiles(10, 19, null), MetricQuantiles.From(Enumerable.Range(1, 20).Select(x => (double)x)));
            Check.Eq(new MetricQuantiles(50, 95, 99), MetricQuantiles.From(Enumerable.Range(1, 100).Reverse().Select(x => (double)x)));
        });
        yield return ("LIF-16 disabled instrumentation allocates nothing and can be switched on and off", () =>
        {
            var metrics = new OperationMetrics();
            for (int i = 0; i < 1000; i++) { using var warm = metrics.Measure("warm"); }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) { using var timing = metrics.Measure("disabled"); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0L, allocated, "disabled timing scopes allocate no bytes");
            var samples = new List<OperationMeasurement>();
            metrics.Observer = samples.Add;
            using (metrics.Measure("enabled")) { }
            metrics.Record("cache", 16, MetricUnit.Bytes);
            metrics.Observer = null;
            using (metrics.Measure("disabled again")) { }
            Assert.Equal(2, samples.Count);
            Assert.Equal(MetricUnit.Milliseconds, samples[0].Unit);
            Assert.True(samples[0].Value >= 0);
            Assert.Equal(MetricUnit.Bytes, samples[1].Unit);
        });

        yield return ("instrumentation separates session, agent and engine stages without changing recordings, including a failing sink", () =>
        {
            var samples = new ConcurrentQueue<OperationMeasurement>();
            var observed = new OperationMetrics { Observer = samples.Enqueue };
            string plain = Play(null).GetAwaiter().GetResult();
            string instrumented = Play(observed).GetAwaiter().GetResult();
            Assert.Equal(plain, instrumented, "recording identity and actions are independent of diagnostics");
            foreach (string stage in new[] { "session.queue_wait", "agent.decision", "engine.apply", "session.snapshot_read", "session.event_projection", "session.shutdown" })
                Assert.True(samples.Any(s => s.Stage == stage), "missing stage " + stage);
            var failing = new OperationMetrics { Observer = _ => throw new InvalidOperationException("injected sink error") };
            Assert.Equal(plain, Play(failing).GetAwaiter().GetResult(), "sink failures cannot affect authoritative play");
            Assert.True(failing.ObserverFailures > 0);
        });
    }

    private static async Task<string> Play(OperationMetrics? metrics)
    {
        const long seed = 1122;
        var cards = TestData.Released;
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v2.json"));
        rules.Turn.MaxTurns = 4;
        LocalSeat Seat(string deckId, string id, SeatController controller)
        {
            var deck = DeckList.LoadFromFile(Path.Combine(World.RepoRoot(), "data/decks", deckId + ".json"));
            return new(new PlayerSetup(id, deck.EnergyTypes, deck.Resolve(cards)), controller);
        }
        await using var session = new LocalGameSession(rules, cards, "metrics-parity", seed,
            Seat("honey-gather", "A", SeatController.Human), Seat("mega-greninja-ex", "B", SeatController.Heuristic)) { Metrics = metrics };
        var script = new HeuristicAgent("A", cards, GameDriver.AgentRng(seed));
        for (int step = 0; step < 200; step++)
        {
            var progress = await session.AdvanceAsync();
            if (progress.Status == GameStatus.Finished) return (await session.CaptureAsync()).RecordingJson;
            if (progress.WaitingPlayerId is not { } viewer) continue;
            var update = await session.ReadSeatAsync(viewer);
            var request = update.Decision!.Request;
            PlayerAction action = request.Kind switch
            {
                DecisionKind.Setup => script.DecideSetup(update.View),
                DecisionKind.PendingChoice => script.DecidePendingChoice(update.View, request.Legal.OfType<SubmitChoiceAction>().ToArray()),
                _ => script.DecideAction(update.View, request.Legal) ?? new EndTurnAction(viewer)
            };
            Assert.True(await session.SubmitDecisionAsync(update.Decision.Token with { ViewerId = viewer }, action) == null);
        }
        throw new InvalidOperationException("The metrics fixture did not finish");
    }
}
