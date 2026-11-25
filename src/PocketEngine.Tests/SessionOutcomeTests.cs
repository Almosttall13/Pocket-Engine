using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class SessionOutcomeTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("SES-4 SES-21 every typed operation after disposal returns closed without throwing", () => Run(Closed()));
        yield return ("SES-21 SES-23 typed refusals distinguish incomplete, stale and illegal while preserving the current token and recording", () => Run(Refusals()));
        yield return ("SES-22 SES-23 SES-26 agent failure, cancellation, timeout and a misleading exception type are unchanged and safe for explicit retry", () => Run(Agent()));
        yield return ("SES-22 SES-23 engine resolution faults latch read-only state but preserve typed reads", () => Run(Engine()));
        yield return ("SES-25 SES-22 SES-23 ambiguous submission failure is never retryable or automatically resubmitted", () => Run(Ambiguous()));
        yield return ("SES-17 SES-21 SES-23 invalid read requests return scoped refusals without faulting the live match", () => Run(InvalidRead()));
    }
    private static void Run(Task task) => task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
    private static readonly Ruleset Rules = new() { RulesetId = "outcome-fixture", Deck = new DeckConfig { Size = 1, MaxCopiesPerCard = 1, StartingHandSize = 1 } };
    private static readonly CardDatabase Cards = new CardDatabase().Add(World.Mon("Outcome Basic", "fire", 50));
    private static LocalGameSession Start(SeatController first = SeatController.Human) => new(Rules, Cards, "outcome", 17,
        new(new("A", ["fire"], [new("t:Outcome Basic", 1)]), first), new(new("B", ["fire"], [new("t:Outcome Basic", 1)]), SeatController.Human));
    private static async Task<SeatUpdate> Waiting(LocalGameSession session)
    {
        var advanced = await session.AdvanceResultAsync();
        Check.True(advanced.Outcome.Succeeded);
        return (await session.ReadResultAsync("A")).Value!;
    }
    private static PlayerAction Answer(SeatUpdate update) => new SetupPlacementAction("A", update.Decision!.Opening!.Candidates[0].InstanceId, []);
    private static async Task Closed()
    {
        foreach (var operation in typeof(IMatchSession).GetMethods().Where(method => !method.IsSpecialName))
        {
            Check.True(operation.ReturnType.IsGenericType && operation.ReturnType.GetGenericTypeDefinition() == typeof(Task<>));
            Check.Eq(typeof(SessionResult<>), operation.ReturnType.GetGenericArguments()[0].GetGenericTypeDefinition());
        }
        var session = Start(); await session.DisposeAsync();
        var outcomes = new[] { (await session.AdvanceResultAsync()).Outcome, (await session.ReadResultAsync("A")).Outcome,
            (await session.SubmitResultAsync(default, new EndTurnAction("A"))).Outcome, (await session.CaptureResultAsync()).Outcome,
            (await session.CaptureDiagnosticResultAsync()).Outcome };
        Check.True(outcomes.All(r => r.Kind == OutcomeKind.Closed && r.StateChange == StateChange.Unchanged && !r.RetrySafe));
        Check.Eq(SessionState.Disposed, session.State);
        await session.DisposeAsync();
        await using var held = Start(SeatController.Heuristic);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        held.BeforeAgentDecisionForTest = () => { entered.TrySetResult(); return release.Task; };
        var active = held.AdvanceResultAsync();
        await entered.Task;
        var closing = held.DisposeAsync().AsTask();
        Check.True(held.State is SessionState.Closing or SessionState.Disposed, "cancellation may already have joined the worker");
        var queuedRead = held.ReadResultAsync("A");
        release.TrySetResult(); var stopped = await active; await closing;
        Check.Eq(SessionState.Disposed, held.State);
        Check.Eq(CancellationReason.ApplicationShutdown, stopped.Outcome.Cancellation);
        Check.Eq(OutcomeKind.Closed, (await queuedRead).Outcome.Kind);
    }
    private static async Task Refusals()
    {
        await using var session = Start(); var update = await Waiting(session); var token = update.Decision!.Token;
        string before = (await session.CaptureResultAsync()).Value!.ToJson();
        var missing = await session.SubmitResultAsync(token, null!);
        Check.Eq("response.incomplete", missing.Outcome.Code);
        var stale = await session.SubmitResultAsync(token with { DecisionId = 42 }, Answer(update));
        Check.Eq(OutcomeKind.StaleToken, stale.Outcome.Kind); Check.Eq(TokenValidity.Invalid, stale.Outcome.TokenValidity);
        var refused = await session.SubmitResultAsync(token, new SetupPlacementAction("A", "missing", []));
        Check.Eq(OutcomeKind.Refused, refused.Outcome.Kind); Check.Eq(TokenValidity.Valid, refused.Outcome.TokenValidity);
        Check.Eq(before, (await session.CaptureResultAsync()).Value!.ToJson());
        Check.Eq(token, (await session.ReadResultAsync("A")).Value!.Decision!.Token);
        Check.True((await session.SubmitResultAsync(token, Answer(update))).Outcome.Succeeded);
    }
    private static async Task Agent()
    {
        foreach (var error in new Exception[] { new InvalidOperationException("secret hand and stack"), new OperationCanceledException("secret hand and stack"),
            new TimeoutException("secret hand and stack"), new EngineFault("secret hand and stack") })
        {
            await using var session = Start(SeatController.Heuristic);
            string before = (await session.CaptureResultAsync()).Value!.ToJson();
            int attempts = 0;
            session.BeforeAgentDecisionForTest = () => { attempts++; return Task.FromException(error); };
            var failed = await session.AdvanceResultAsync();
            Check.Eq(FailureDomain.Agent, failed.Outcome.Domain); Check.Eq(StateChange.Unchanged, failed.Outcome.StateChange);
            Check.Eq(error is TimeoutException ? OutcomeKind.TimedOut : error is OperationCanceledException ? OutcomeKind.Cancelled : OutcomeKind.InfrastructureFailure, failed.Outcome.Kind);
            Check.True(failed.Outcome.RetrySafe && failed.Outcome.CorrelationId != null && session.State != SessionState.Faulted);
            Check.Eq(1, attempts); Check.Eq(before, (await session.CaptureResultAsync()).Value!.ToJson());
            var resolver = new EnglishTextResolver(System.Globalization.CultureInfo.GetCultureInfo("es"));
            Check.True(!resolver.Resolve(failed.Outcome.Message!).Contains("secret", StringComparison.Ordinal));
            Check.True(!JsonSerializer.Serialize(failed).Contains("secret", StringComparison.Ordinal));
            session.BeforeAgentDecisionForTest = null;
            Check.True((await session.AdvanceResultAsync()).Outcome.Succeeded, "explicit retry from the unchanged decision succeeds");
        }
    }
    private static async Task Engine()
    {
        await using var session = Start(); IDisposable? monitor = null;
        session.ConfigureEngineForTest(engine => monitor = engine.Observe("A", _ => throw new InvalidOperationException("private engine details")));
        using (monitor)
        {
            var update = await Waiting(session);
            var failed = await session.SubmitResultAsync(update.Decision!.Token, Answer(update));
            Check.Eq(FailureDomain.Engine, failed.Outcome.Domain); Check.Eq(OutcomeKind.Faulted, failed.Outcome.Kind);
            Check.Eq(StateChange.MayHaveChanged, failed.Outcome.StateChange); Check.True(!failed.Outcome.RetrySafe);
            Check.Eq(SessionState.Faulted, session.State);
            Check.True((await session.ReadResultAsync("A")).Outcome.Succeeded);
            var again = await session.AdvanceResultAsync();
            Check.Eq("session.readonly", again.Outcome.Code); Check.Eq(StateChange.Unchanged, again.Outcome.StateChange);
            Check.True(!(await session.CaptureResultAsync()).Outcome.Succeeded, "a faulted session does not masquerade as a resumable match");
        }
    }
    private static async Task Ambiguous()
    {
        await using var session = Start(); var update = await Waiting(session); int submissions = 0;
        session.BeforeSubmissionForTest = () => { submissions++; throw new IOException("private infrastructure details"); };
        var failed = await session.SubmitResultAsync(update.Decision!.Token, Answer(update));
        Check.Eq(FailureDomain.Infrastructure, failed.Outcome.Domain); Check.Eq(StateChange.MayHaveChanged, failed.Outcome.StateChange);
        Check.Eq(TokenValidity.Unknown, failed.Outcome.TokenValidity); Check.True(!failed.Outcome.RetrySafe);
        Check.True(!(await session.SubmitResultAsync(update.Decision.Token, Answer(update))).Outcome.Succeeded);
        Check.Eq(1, submissions); Check.True((await session.ReadResultAsync("A")).Outcome.Succeeded);
        var diagnostic = await session.CaptureDiagnosticResultAsync();
        Check.True(diagnostic.Outcome.Succeeded && diagnostic.Value!.Json.Contains("private infrastructure details"));
        var snapshot = await session.CaptureJournalSpikeAsync();
        Check.Eq(JournalOutcome.Uncertain, snapshot.Attempt!.Outcome);
        Check.Eq(failed.Outcome.CorrelationId, snapshot.LastOutcome!.CorrelationId);
        Check.Eq(update.Decision.Token, snapshot.Attempt.Submission.Token.DecisionToken!.Value);
    }
    private static async Task InvalidRead()
    {
        await using var session = Start(); var update = await Waiting(session);
        foreach (var outcome in new[] { (await session.ReadResultAsync("foreign")).Outcome, (await session.ReadResultAsync("A", -1)).Outcome, (await session.ReadResultAsync("A", int.MaxValue)).Outcome })
        {
            Check.Eq(OutcomeKind.Refused, outcome.Kind); Check.Eq(FailureDomain.Request, outcome.Domain); Check.Eq(StateChange.Unchanged, outcome.StateChange);
        }
        Check.Eq(update.Decision!.Token, (await session.ReadResultAsync("A")).Value!.Decision!.Token);
        Check.Throws<ArgumentException>(() => session.ReadSeatAsync("foreign").GetAwaiter().GetResult());
    }
}
