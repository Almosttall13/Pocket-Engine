using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.App;
using PocketEngine.Model;
using PocketEngine.Util;
using PocketEngine.Engine;

namespace PocketEngine.Tests;

/// <summary>Explicit, local Phase 0 measurement harness; not a production session implementation or a timing CI gate.</summary>
internal static class D16Spike
{
    private static MctsOptions Options(int threads, int iterations = 200, TimeSpan? budget = null) =>
        new() { Threads = threads, Iterations = iterations, Determinizations = 8, RolloutDepth = 40, Seed = 17, TimeBudget = budget };

    internal static int Run() => Measure().GetAwaiter().GetResult();
    private static async Task<int> Measure()
    {
        using var process = Process.GetCurrentProcess();
        IntPtr? original = null;
        try
        {
            if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("POCKET_PROFILE_TWO_CPU") == "1")
            {
                original = process.ProcessorAffinity;
                long available = original.Value.ToInt64(), chosen = 0;
                int count = 0;
                for (int bit = 0; bit < 64 && count < 2; bit++)
                    if ((available & (1L << bit)) != 0) { chosen |= 1L << bit; count++; }
                if (count != 2) throw new InvalidOperationException("Two CPUs are required for this profile configuration");
                process.ProcessorAffinity = new IntPtr(chosen);
            }
            var normal = new List<object>();
            var cancellation = new List<object>();
            using (var warm = new PreparedSearchFixture())
            {
                var agent = warm.Agent(MctsPreparedTests.Options());
                using var prepared = agent.Prepare(warm.Request);
                await agent.DecideAsync(prepared);
            }
            foreach (int threads in new[] { 1, 2 })
                for (int sample = 0; sample < 5; sample++)
                {
                    using var fixture = new PreparedSearchFixture(1122 + sample);
                    var request = fixture.Request;
                    var legacy = fixture.Agent(Options(threads));
                    var clock = Stopwatch.StartNew();
                    var expected = legacy.DecideAction(request.View, request.Legal);
                    double legacyMs = clock.Elapsed.TotalMilliseconds;
                    var agent = fixture.Agent(Options(threads));
                    string before = fixture.Engine.Save();
                    clock.Restart();
                    using var prepared = agent.Prepare(request);
                    double preparationMs = clock.Elapsed.TotalMilliseconds;
                    clock.Restart();
                    var actual = await agent.DecideAsync(prepared);
                    double decisionMs = clock.Elapsed.TotalMilliseconds;
                    Assert.Equal(ActionJson.Serialize(expected!), ActionJson.Serialize(actual!));
                    Assert.Equal(legacy.LastSearch!.Stats!.WithoutTiming(), agent.LastSearch!.Stats!.WithoutTiming());
                    Assert.Equal(before, fixture.Engine.Save());
                    normal.Add(new { Threads = threads, Sample = sample, Legal = request.Legal.Count, PreparationMs = preparationMs,
                        DecisionMs = decisionMs, LegacyMs = legacyMs, Iterations = agent.LastSearch.Iterations, Parity = true });

                    var cancellingAgent = fixture.Agent(Options(threads, 1000000));
                    using var cancelPrepared = cancellingAgent.Prepare(request);
                    using var source = new CancellationTokenSource();
                    using var gate = new SemaphoreSlim(1);
                    var worker = cancellingAgent.DecideAsync(cancelPrepared, source.Token);
                    double readMs;
                    try
                    {
                        await MctsPreparedTests.WaitForIteration(cancelPrepared, worker);
                        clock.Restart();
                        await gate.WaitAsync();
                        try { _ = fixture.Engine.ViewFor(fixture.Actor); }
                        finally { gate.Release(); }
                        readMs = clock.Elapsed.TotalMilliseconds;
                    }
                    finally { clock.Restart(); source.Cancel(); }
                    try { await worker; throw new InvalidOperationException("Expected cancellation"); }
                    catch (OperationCanceledException) { }
                    cancelPrepared.Dispose();
                    double cancelToJoinMs = clock.Elapsed.TotalMilliseconds;
                    Assert.Equal(before, fixture.Engine.Save());
                    Assert.True(cancellingAgent.LastSearch == null && cancelPrepared.Searches.Length == 0);
                    cancellation.Add(new { Threads = threads, Sample = sample, ReadDuringSearchMs = readMs,
                        CancelToJoinMs = cancelToJoinMs, LiveStateUnchanged = true, RetainedTrees = cancelPrepared.Searches.Length });
                }
            var legacyClose = await MeasureLegacyClose();
            object timeout;
            using (var fixture = new PreparedSearchFixture())
            {
                var agent = fixture.Agent(Options(2, 1000000, TimeSpan.FromMilliseconds(50)));
                string before = fixture.Engine.Save();
                var clock = Stopwatch.StartNew();
                string phase = "prepare";
                try
                {
                    using var prepared = agent.Prepare(fixture.Request);
                    phase = "decide";
                    await agent.DecideAsync(prepared);
                    throw new InvalidOperationException("Expected timeout");
                }
                catch (TimeoutException)
                { timeout = new { BudgetMs = 50, ElapsedMs = clock.Elapsed.TotalMilliseconds, Phase = phase, LiveStateUnchanged = fixture.Engine.Save() == before }; }
                Assert.Equal(before, fixture.Engine.Save());
            }
            string root = Path.Combine(World.RepoRoot(), "TestResults/d16-spike");
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "measurements.json"), JsonSerializer.Serialize(new
            {
                SchemaVersion = 1, CapturedUtc = DateTimeOffset.UtcNow, OS = RuntimeInformation.OSDescription,
                Runtime = RuntimeInformation.FrameworkDescription, LogicalProcessors = Environment.ProcessorCount,
                CPU = OperatingSystem.IsWindows() ? Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "unknown") : null,
                Affinity = OperatingSystem.IsWindows() ? process.ProcessorAffinity.ToInt64().ToString("X") : null,
                Workload = "pocket-v2 Honey Gather / Mega Greninja; seeds 1122..1126; 200 iterations, 8 determinizations, rollout 40; warm-up precedes samples",
                Normal = normal, Cancellation = cancellation, LegacySessionClose = legacyClose, Timeout = timeout
            }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"D16 spike: {normal.Count} parity samples and {cancellation.Count} cancellation/read samples passed; actual legacy close and timeout measured.");
            Console.WriteLine("Report: " + Path.Combine(root, "measurements.json"));
            return 0;
        }
        finally { if (OperatingSystem.IsWindows() && original is { } affinity) process.ProcessorAffinity = affinity; }
    }

    private static async Task<object> MeasureLegacyClose()
    {
        var cards = TestData.Released;
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v2.json"));
        LocalSeat Seat(string id, string deckId, SeatController controller)
        {
            var deck = DeckList.LoadFromFile(Path.Combine(World.RepoRoot(), "data/decks", deckId + ".json"));
            return new(new PlayerSetup(id, deck.EnergyTypes, deck.Resolve(cards)), controller);
        }
        await using var session = new LocalGameSession(rules, cards, "d16-close", 1122,
            Seat("A", "honey-gather", SeatController.Human), Seat("B", "mega-greninja-ex", SeatController.Mcts), Options(1));
        var human = new HeuristicAgent("A", cards, GameDriver.AgentRng(1122));
        var status = GameStatus.Setup;
        for (int step = 0; step < 100; step++)
        {
            var advance = session.AdvanceAsync();
            while (!advance.IsCompleted && !session.IsAiThinking) await Task.Delay(1);
            if (status == GameStatus.InProgress && session.IsAiThinking && !advance.IsCompleted)
            {
                var clock = Stopwatch.StartNew();
                var read = session.ReadSeatAsync("A");
                var close = session.DisposeAsync().AsTask();
                await advance;
                await read;
                double readMs = clock.Elapsed.TotalMilliseconds;
                await close;
                return new { ReadDuringSearchMs = readMs, CloseWaitMs = clock.Elapsed.TotalMilliseconds,
                    Description = "Actual current LocalGameSession: read and close queue behind the in-flight synchronous MCTS decision" };
            }
            var progress = await advance;
            status = progress.Status;
            if (status == GameStatus.Finished) break;
            if (progress.WaitingPlayerId is not { } viewer) continue;
            var update = await session.ReadSeatAsync(viewer);
            var request = update.Decision!.Request;
            PlayerAction response = request.Kind switch
            {
                DecisionKind.Setup => human.DecideSetup(update.View),
                DecisionKind.PendingChoice => human.DecidePendingChoice(update.View, request.Legal.OfType<SubmitChoiceAction>().ToArray()),
                _ => human.DecideAction(update.View, request.Legal) ?? new EndTurnAction(viewer)
            };
            Assert.True(await session.SubmitDecisionAsync(update.Decision.Token with { ViewerId = viewer }, response) == null);
        }
        throw new InvalidOperationException("Did not observe an in-flight legacy MCTS action");
    }
}
