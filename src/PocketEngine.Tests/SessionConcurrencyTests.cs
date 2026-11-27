using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Util;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class SessionConcurrencyTests
{
    private static readonly Ruleset Rules = new() { RulesetId = "concurrency", Deck = new DeckConfig { Size = 1, MaxCopiesPerCard = 1, StartingHandSize = 1 } };
    private static readonly CardDatabase Cards = new CardDatabase().Add(World.Mon("Concurrent Basic", "fire", 50));
    private static LocalGameSession Start() => new(Rules, Cards, "concurrent", 17,
        new(new("A", ["fire"], [new("t:Concurrent Basic", 1)]), SeatController.Heuristic),
        new(new("B", ["fire"], [new("t:Concurrent Basic", 1)]), SeatController.Human));

    private sealed class HeldAgent(bool cooperate = true) : ITwoPhaseAgent
    {
        public string PlayerId => "A";
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Exited, Disposed;
        internal Func<DecisionRequest, PlayerAction?>? Proposal;
        private sealed class Input(HeldAgent owner, DecisionRequest request) : IPreparedAgentDecision
        {
            internal DecisionRequest Request => request;
            public void Dispose() { Check.True(owner.Exited, "join precedes prepared-input disposal"); owner.Disposed = true; }
        }
        public IPreparedAgentDecision Prepare(DecisionRequest request, CancellationToken cancellation = default) => new Input(this, request);
        public async Task<PlayerAction?> DecideAsync(IPreparedAgentDecision prepared, CancellationToken cancellation = default)
        {
            Entered.TrySetResult();
            try
            {
                if (cooperate) await Release.Task.WaitAsync(cancellation); else await Release.Task;
                var request = ((Input)prepared).Request;
                return Proposal != null ? Proposal(request) : new HeuristicAgent("A", Cards, GameDriver.AgentRng(17)).DecideSetup(request.View);
            }
            finally { Exited = true; }
        }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("OFR-11 SES-8 SES-9 SES-12 real production MCTS permits private reads and cancels a searched decision without submission", () => Run(RealSearch()));
        yield return ("SES-12 production MCTS end-to-end timeout is classified separately from close cancellation", () => Run(Budget()));
        yield return ("SES-8 SES-9 OFR-12 live session releases its engine gate while an agent decides and serializes competing mutations", () => Run(ReadsAndFairness()));
        yield return ("SES-11 reads are not starved by continuously queued AI mutations", () => Run(MutationStream()));
        yield return ("SES-11 pending mutations and snapshots progress under a continuous stream of queries", () => Run(ReadsAndFairness(flood: true)));
        yield return ("SES-9 invalid AI proposals are revalidated without mutation or journal admission", () => Run(RejectProposal()));
        yield return ("SES-12 read cancellation is typed and does not cancel an agent or mutate its game", () => Run(CancelRead()));
        yield return ("SES-12 application shutdown cancels before admission and joins before releasing prepared resources", () => Run(Close(CancellationReason.ApplicationShutdown)));
        yield return ("SES-12 match replacement has its own reason and drops the unadmitted proposal", () => Run(Close(CancellationReason.MatchReplacement)));
        yield return ("SES-9 SES-12 a noncooperative late proposal is rejected and resources remain owned until its worker joins", () => Run(LateProposal()));
        yield return ("SES-12 cancellation after admission does not roll back a committed action or its journal", () => Run(Admitted()));
    }
    private static void Run(Task task) => task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();

    private static async Task RealSearch()
    {
        var realRules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v2.json"));
        realRules.Deck = new DeckConfig { Size = 4, MaxCopiesPerCard = 4, StartingHandSize = 1 };
        var session = new LocalGameSession(realRules, Cards, "real-cancel", 17,
            new(new("A", ["fire"], [new("t:Concurrent Basic", 4)]), SeatController.Mcts),
            new(new("B", ["fire"], [new("t:Concurrent Basic", 4)]), SeatController.Mcts),
            new MctsOptions { Iterations = 1_000_000, Determinizations = 2, RolloutDepth = 8, Seed = 17 });
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Metrics = new OperationMetrics { Observer = metric => { if (metric.Stage == "agent.mcts_iteration") entered.TrySetResult(); } };
        Task<SessionResult<SessionProgress>>? work = null;
        try
        {
            for (int i = 0; i < 10; i++)
            {
                work = session.AdvanceResultAsync();
                if (await Task.WhenAny(work, entered.Task).WaitAsync(TimeSpan.FromSeconds(5)) == entered.Task) break;
                Check.True((await work).Outcome.Succeeded);
            }
            Check.True(entered.Task.IsCompleted && !work!.IsCompleted && session.IsAiThinking,
                string.Join(" | ", (await session.CaptureAsync()).ReadRecording().Actions.Select(ActionJson.Serialize)));
            var a = (await session.ReadResultAsync("A").WaitAsync(TimeSpan.FromSeconds(2))).Value!;
            var b = (await session.ReadResultAsync("B").WaitAsync(TimeSpan.FromSeconds(2))).Value!;
            Check.Eq(a.Revision, b.Revision);
            Check.Eq(0, a.View.Player("B").Hand.Count);
            var prefix = (await session.CaptureAsync()).ReadRecording().Actions.Count;
            await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            Check.Eq(OutcomeKind.Closed, (await work!).Outcome.Kind);
            Check.Eq(prefix, session.ReadJournalSpikeAtSubmissionBoundary().Successful.Length);
            Check.True(!session.IsAiThinking);
        }
        finally { await session.DisposeAsync(); if (work != null) await work; }
    }

    private static async Task Budget()
    {
        await using var session = new LocalGameSession(Rules, Cards, "budget", 17,
            new(new("A", ["fire"], [new("t:Concurrent Basic", 1)]), SeatController.Mcts),
            new(new("B", ["fire"], [new("t:Concurrent Basic", 1)]), SeatController.Human),
            new MctsOptions { TimeBudget = TimeSpan.FromMilliseconds(1), Seed = 17 });
        session.BeforeAgentDecisionForTest = async () =>
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            while (System.Diagnostics.Stopwatch.GetElapsedTime(started) < TimeSpan.FromMilliseconds(20)) await Task.Delay(5);
        };
        var result = await session.AdvanceResultAsync();
        Check.Eq(OutcomeKind.TimedOut, result.Outcome.Kind);
        Check.Eq(CancellationReason.AgentTimeBudget, result.Outcome.Cancellation);
        Check.Eq(StateChange.Unchanged, result.Outcome.StateChange);
        Check.True(result.Outcome.RetrySafe);
        Check.Eq(0, (await session.CaptureAsync()).ReadRecording().Actions.Count);
    }
    private static async Task ReadsAndFairness(bool flood = false)
    {
        await using var session = Start(); var agent = new HeldAgent(); session.SetAgentForTest("A", agent);
        var advance = session.AdvanceResultAsync(); await agent.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        using var stop = new CancellationTokenSource();
        Task[] queries = [];
        try
        {
            var first = (await session.ReadResultAsync("A").WaitAsync(TimeSpan.FromSeconds(2))).Value!;
            string original = JsonSerializer.Serialize(first);
            for (int i = 0; i < 16; i++)
                Check.Eq(original, JsonSerializer.Serialize((await session.ReadResultAsync("A")).Value!), "queries preserve the thinking snapshot and revision");
            Check.True(!advance.IsCompleted && session.IsAiThinking);
            Check.Eq(0, (await session.CaptureAsync()).ReadRecording().Actions.Count);
            var outsider = (await session.ReadResultAsync("B")).Value!;
            Check.Eq(0, outsider.View.Player("A").Hand.Count);
            var stale = session.SubmitResultAsync(default, new EndTurnAction("A"));
            var next = session.AdvanceResultAsync();
            Check.True(!stale.IsCompleted && !next.IsCompleted);
            if (flood) queries = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    Check.True((await session.ReadResultAsync("B")).Outcome.Succeeded);
                    await Task.Yield();
                }
            })).ToArray();
            agent.Release.TrySetResult();
            Check.True((await advance.WaitAsync(TimeSpan.FromSeconds(3))).Outcome.Succeeded);
            Check.Eq(OutcomeKind.StaleToken, (await stale.WaitAsync(TimeSpan.FromSeconds(3))).Outcome.Kind);
            Check.Eq("B", (await next.WaitAsync(TimeSpan.FromSeconds(3))).Value!.WaitingPlayerId);
            Check.True((await session.ReadResultAsync("B")).Value!.Revision > first.Revision);
            Check.Eq(1, (await session.CaptureAsync()).ReadRecording().Actions.Count);
            Check.True(agent.Exited && agent.Disposed);
        }
        finally { stop.Cancel(); agent.Release.TrySetResult(); await Task.WhenAll(queries); }
    }

    private static async Task MutationStream()
    {
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v2.json"));
        rules.Deck = new DeckConfig { Size = 4, MaxCopiesPerCard = 4, StartingHandSize = 1 };
        rules.Turn.MaxTurns = 100_000; rules.Win.DrawingFromEmptyDeckIsLoss = false; rules.Win.MillingIsLoss = false;
        await using var session = new LocalGameSession(rules, Cards, "stream", 17,
            new(new("A", ["fire"], [new("t:Concurrent Basic", 4)]), SeatController.Heuristic),
            new(new("B", ["fire"], [new("t:Concurrent Basic", 4)]), SeatController.Heuristic));
        using var stop = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mutations = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                var result = await session.AdvanceResultAsync();
                if (result.Outcome.Kind == OutcomeKind.Closed) break;
                Check.True(result.Outcome.Succeeded);
                started.TrySetResult();
                await Task.Yield();
            }
        });
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            int cursor = 0;
            for (int i = 0; i < 32; i++)
            {
                var result = await session.ReadResultAsync("A", cursor).WaitAsync(TimeSpan.FromSeconds(2));
                Check.True(result.Outcome.Succeeded);
                cursor = result.Value!.NextEventSequence;
            }
            Check.True(!mutations.IsCompleted, "the mutation stream is still live while the reads complete");
        }
        finally { stop.Cancel(); await mutations.WaitAsync(TimeSpan.FromSeconds(3)); }
    }
    private static async Task RejectProposal()
    {
        foreach (string who in new[] { "A", "B" })
        {
            await using var session = Start();
            var agent = new HeldAgent { Proposal = _ => new SetupPlacementAction(who, "missing", []) };
            session.SetAgentForTest("A", agent);
            var advance = session.AdvanceResultAsync(); await agent.Entered.Task; agent.Release.TrySetResult();
            var result = await advance;
            Check.Eq(FailureDomain.Agent, result.Outcome.Domain);
            Check.Eq(StateChange.Unchanged, result.Outcome.StateChange);
            Check.True(result.Outcome.RetrySafe);
            Check.Eq(0, (await session.CaptureAsync()).ReadRecording().Actions.Count);
            Check.Eq(0, session.ReadJournalSpikeAtSubmissionBoundary().Successful.Length);
        }
    }
    private static async Task CancelRead()
    {
        await using var session = Start(); var agent = new HeldAgent(); session.SetAgentForTest("A", agent);
        var advance = session.AdvanceResultAsync(); await agent.Entered.Task;
        try
        {
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            var read = await ((IMatchSession)session).ReadResultAsync("A", 0, cancellation.Token);
            Check.Eq(OutcomeKind.Cancelled, read.Outcome.Kind);
            Check.Eq(CancellationReason.ReadCancellation, read.Outcome.Cancellation);
            Check.True(session.IsAiThinking && !advance.IsCompleted);
            Check.Eq(0, session.ReadJournalSpikeAtSubmissionBoundary().Successful.Length);
        }
        finally { agent.Release.TrySetResult(); await advance; }
    }

    private static async Task Close(CancellationReason reason)
    {
        var session = Start(); var agent = new HeldAgent(); session.SetAgentForTest("A", agent);
        var advance = session.AdvanceResultAsync(); await agent.Entered.Task;
        session.RequestClose(reason);
        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        var result = await advance;
        Check.Eq(OutcomeKind.Closed, result.Outcome.Kind); Check.Eq(reason, result.Outcome.Cancellation);
        Check.Eq(StateChange.Unchanged, result.Outcome.StateChange);
        Check.True(agent.Exited && agent.Disposed);
        Check.Eq(0, session.ReadJournalSpikeAtSubmissionBoundary().Successful.Length);
        Check.Eq(OutcomeKind.Closed, (await session.ReadResultAsync("A")).Outcome.Kind);
        await session.DisposeAsync();
    }

    private static async Task LateProposal()
    {
        var session = Start(); var agent = new HeldAgent(cooperate: false); session.SetAgentForTest("A", agent);
        var advance = session.AdvanceResultAsync(); await agent.Entered.Task;
        var close = session.DisposeAsync().AsTask();
        Check.True(!close.IsCompleted && !agent.Disposed);
        Check.Eq(OutcomeKind.Closed, (await session.ReadResultAsync("A")).Outcome.Kind);
        agent.Release.TrySetResult(); await close.WaitAsync(TimeSpan.FromSeconds(3));
        Check.Eq(OutcomeKind.Closed, (await advance).Outcome.Kind);
        Check.True(agent.Exited && agent.Disposed);
        Check.Eq(0, session.ReadJournalSpikeAtSubmissionBoundary().Successful.Length);
    }

    private static async Task Admitted()
    {
        var session = Start(); var agent = new HeldAgent(); session.SetAgentForTest("A", agent);
        session.BeforeSubmissionForTest = () => session.RequestClose(CancellationReason.ApplicationShutdown);
        var advance = session.AdvanceResultAsync(); await agent.Entered.Task; agent.Release.TrySetResult();
        Check.True((await advance).Outcome.Succeeded);
        await session.DisposeAsync();
        Check.Eq(1, session.ReadJournalSpikeAtSubmissionBoundary().Successful.Length);
    }
}
