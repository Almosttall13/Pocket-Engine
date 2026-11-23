using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class SubmissionJournalTests
{
    private sealed class BrokenDetailException : Exception
    {
        public override string ToString() => throw new InvalidOperationException("detail formatting failed");
    }

    private sealed class Fixture : IAsyncDisposable
    {
        internal Ruleset Rules { get; } = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v2.json"));
        internal LocalGameSession Session { get; }
        internal RulesEngine Engine { get; private set; } = null!;
        private readonly Dictionary<string, HeuristicAgent> _scripts;

        internal Fixture(SeatController mode = SeatController.Human, LocalMatchFile? restored = null)
        {
            LocalSeat Seat(string id, string deck)
            {
                var list = DeckList.LoadFromFile(Path.Combine(World.RepoRoot(), "data/decks", deck + ".json"));
                return new(new(id, list.EnergyTypes, list.Resolve(TestData.Released)), mode);
            }
            Session = restored == null
                ? new(Rules, TestData.Released, "d18-spike", 1122, Seat("A", "honey-gather"), Seat("B", "mega-greninja-ex"),
                    new MctsOptions { Iterations = 12, Determinizations = 3, RolloutDepth = 8, Seed = 17 })
                : LocalGameSession.Restore(Rules, TestData.Released, restored);
            Session.ConfigureEngineForTest(engine => { Engine = engine; engine.VerifyInvariants = true; });
            var rng = GameDriver.AgentRng(1122);
            _scripts = new[] { "A", "B" }.ToDictionary(id => id, id => new HeuristicAgent(id, TestData.Released, rng));
        }

        internal PlayerAction Answer(LocalDecision decision) => decision.Request.Kind switch
        {
            DecisionKind.Setup => _scripts[decision.Request.View.ViewerId!].DecideSetup(decision.Request.View),
            DecisionKind.PendingChoice => _scripts[decision.Request.View.ViewerId!].DecidePendingChoice(decision.Request.View,
                decision.Request.Legal.OfType<SubmitChoiceAction>().ToArray()),
            _ => _scripts[decision.Request.View.ViewerId!].DecideAction(decision.Request.View, decision.Request.Legal)
                ?? new EndTurnAction(decision.Request.View.ViewerId!),
        };

        internal async Task Step()
        {
            var progress = await Session.AdvanceAsync();
            if (progress.WaitingPlayerId is { } id)
            {
                var decision = (await Session.ReadSeatAsync(id)).Decision!;
                Check.Eq<string?>(null, await Session.SubmitAsync(decision.Token with { ViewerId = id }, Answer(decision)));
            }
        }

        internal async Task CheckParity()
        {
            var actual = (await Session.CaptureAsync()).ReadRecording();
            var journal = await Session.CaptureJournalSpikeAsync();
            var captured = await ((ISessionDiagnostics)Session).CaptureDiagnosticResultAsync();
            Check.True(captured.Outcome.Succeeded && captured.Value!.ContainsPrivateInformation && captured.Value.Redaction == "none");
            Check.Eq(journal.ToJson(), captured.Value!.Json);
            var origin = RecordedGame.FromJson(journal.OriginRecordingJson);
            Check.Seq(actual.Actions.Select(ActionJson.Serialize), origin.Actions.Select(ActionJson.Serialize).Concat(journal.Successful.Select(e => e.ActionJson)));
            Check.Eq(actual.Compatibility, origin.Compatibility);
            var replay = ReplayPrefix(journal, Rules);
            Check.Eq(Engine.Save(), replay.Save(), "journal prefix reproduces state, RNG and counters");
            Check.True(journal.Attempt == null);
        }

        public ValueTask DisposeAsync() => Session.DisposeAsync();
    }

    private static RulesEngine ReplayPrefix(JournalSnapshot snapshot, Ruleset rules)
    {
        var origin = RecordedGame.FromJson(snapshot.OriginRecordingJson);
        var engine = GameReplay.Begin(origin, rules, TestData.Released, verifyInvariants: true).Finish();
        foreach (var entry in snapshot.Successful) engine.PerformAction(ActionJson.Deserialize(entry.ActionJson));
        return engine;
    }

    public static IEnumerable<(string, Action)> All()
    {
        foreach (var mode in Enum.GetValues<SeatController>())
            yield return ($"SES-24 D18 journal matches the engine recorder and replay across {mode} setup and live decisions", () => Healthy(mode).GetAwaiter().GetResult());
        foreach (var mode in Enum.GetValues<SeatController>())
            yield return ($"SES-24 D18 separately captures and reproduces a resolution fault submitted by {mode}", () => Fault(mode).GetAwaiter().GetResult());
        yield return ("SES-24 diagnostic formatting failure preserves the original fault, failed action and typed outcome", () => BrokenDetail().GetAwaiter().GetResult());
        yield return ("SES-24 D18 post-resolution invariant failures stay outside the successful prefix", () => Fault(SeatController.Human, invariant: true).GetAwaiter().GetResult());
        yield return ("SES-24 D18 human opening-placement failure retains the uncommitted setup action", () => Fault(SeatController.Human, prefixSteps: 0).GetAwaiter().GetResult());
        yield return ("SES-24 D18 AI opening-placement failure retains the uncommitted setup action", () => Fault(SeatController.Mcts, prefixSteps: 0).GetAwaiter().GetResult());

        yield return ("SES-24 D18 restored sessions retain the original recording prefix without duplicating it", () => Restored().GetAwaiter().GetResult());
        yield return ("SES-24 D18 human refusals and stale/foreign requests never enter the successful prefix", () => Refusals().GetAwaiter().GetResult());
        yield return ("SES-24 D18 direct boundary refusal is unchanged and retryable; an ambiguous exception stops capture", () => Outcomes().GetAwaiter().GetResult());
        yield return ("SES-24 D18 diagnostic JSON is isolated, sensitive and rejected as a match or replay recording", () => Isolation().GetAwaiter().GetResult());
        yield return ("SES-24 D18 pending-choice failure retains the exact submitted response outside the successful prefix", () => PendingChoice().GetAwaiter().GetResult());
        yield return ("SES-24 D18 cancellation while awaiting an agent never creates a submission", () => CancelledAgent().GetAwaiter().GetResult());
    }

    private static async Task BrokenDetail()
    {
        await using var fixture = new Fixture();
        using var injection = fixture.Engine.Observe("A", _ => throw new BrokenDetailException());
        var progress = await fixture.Session.AdvanceResultAsync();
        var decision = (await fixture.Session.ReadResultAsync(progress.Value!.WaitingPlayerId!)).Value!.Decision!;
        var failed = await fixture.Session.SubmitResultAsync(decision.Token, fixture.Answer(decision));
        Check.Eq(FailureDomain.Engine, failed.Outcome.Domain);
        Check.True(failed.Diagnostic is EngineFault);
        var captured = await fixture.Session.CaptureDiagnosticResultAsync();
        Check.True(captured.Outcome.Succeeded);
        var snapshot = await fixture.Session.CaptureJournalSpikeAsync();
        Check.Eq(JournalOutcome.Faulted, snapshot.Attempt!.Outcome);
        Check.Eq("Exception detail unavailable.", snapshot.Attempt.Detail);
        Check.Eq(failed.Outcome.CorrelationId, snapshot.LastOutcome!.CorrelationId);
    }
    private static async Task Healthy(SeatController mode)
    {
        await using var fixture = new Fixture(mode);
        for (int i = 0; i < 400 && fixture.Engine.State.Status != GameStatus.Finished; i++)
        { await fixture.Step(); await fixture.CheckParity(); }
        Check.Eq(GameStatus.Finished, fixture.Engine.State.Status);
        var snapshot = await fixture.Session.CaptureJournalSpikeAsync();
        Check.True(snapshot.Successful.Any(e => ActionJson.Deserialize(e.ActionJson) is SetupPlacementAction));
        Check.True(snapshot.Successful.Any(e => ActionJson.Deserialize(e.ActionJson) is not SetupPlacementAction));
        Check.True(snapshot.Successful.All(e => e.Token.Controller == mode.ToString() && e.Token.SessionId == fixture.Session.SessionId));
        Check.Seq(Enumerable.Range(1, snapshot.Successful.Length).Select(i => (long)i), snapshot.Successful.Select(e => e.Token.SubmissionId));
        Check.True(snapshot.Successful.All(e => mode == SeatController.Human ? e.Token.HumanRequestId > 0 : e.Token.HumanRequestId == null));
        Console.WriteLine($"# D18 {mode}: {snapshot.Successful.Length} successful actions; {System.Text.Encoding.UTF8.GetByteCount(snapshot.ToJson())} diagnostic JSON bytes");
    }

    private static async Task Fault(SeatController mode, bool invariant = false, int prefixSteps = 6)
    {
        await using var fixture = new Fixture(mode);
        for (int i = 0; i < prefixSteps; i++) await fixture.Step();
        await fixture.CheckParity();
        JournalSnapshot? inFlight = null;
        // The listener throws DURING real resolution, not before submission or after the recorder commits.
        using var injection = fixture.Engine.Observe("A", _ =>
        {
            // SubmissionJournal.Snapshot is safe here; it never reads the changing engine.
            inFlight = GetJournalInsideAction(fixture.Session);
            if (invariant) fixture.Engine.State.Player("A").Points = -1;
            else throw new InvalidOperationException("d18 injected resolution failure");
        });
        Exception error = invariant
            ? Check.Throws<InvariantViolation>(() => fixture.Step().GetAwaiter().GetResult())
            : Check.Throws<EngineFault>(() => fixture.Step().GetAwaiter().GetResult());
        var snapshot = await fixture.Session.CaptureJournalSpikeAsync();
        var diagnostic = await ((ISessionDiagnostics)fixture.Session).CaptureDiagnosticResultAsync();
        Check.True(diagnostic.Outcome.Succeeded);
        Check.Eq(snapshot.ToJson(), diagnostic.Value!.Json);
        Check.True(snapshot.LastOutcome?.Domain == FailureDomain.Engine && snapshot.LastOutcome.CorrelationId != null);
        Check.Eq(fixture.Session.SessionId, snapshot.Attempt!.Submission.Token.SessionId);
        Check.True(!(await fixture.Session.CaptureResultAsync()).Outcome.Succeeded, "fault diagnostics cannot become a resumable save");
        Check.True(fixture.Engine.IsFaulted);
        Check.Throws<EngineFault>(() => fixture.Engine.ExportRecording());
        Check.Throws<EngineFault>(() => fixture.Engine.Save());
        Check.Eq(JournalOutcome.InFlight, inFlight!.Attempt!.Outcome);
        Check.Eq(JournalOutcome.Faulted, snapshot.Attempt!.Outcome);
        Check.Eq(JournalAdmission.Unknown, snapshot.Attempt.Admission);
        Check.Eq(JournalStateChange.MayHaveChanged, snapshot.Attempt.StateChange);
        Check.Eq(inFlight.Attempt.Submission, snapshot.Attempt.Submission);
        Check.Eq(mode.ToString(), snapshot.Attempt.Submission.Token.Controller);
        var replay = ReplayPrefix(snapshot, fixture.Rules);
        using var replayInjection = replay.Observe("A", _ =>
        {
            if (invariant) replay.State.Player("A").Points = -1;
            else throw new InvalidOperationException("d18 injected resolution failure");
        });
        Exception reproduced = invariant
            ? Check.Throws<InvariantViolation>(() => replay.PerformAction(ActionJson.Deserialize(snapshot.Attempt.Submission.ActionJson)))
            : Check.Throws<EngineFault>(() => replay.PerformAction(ActionJson.Deserialize(snapshot.Attempt.Submission.ActionJson)));
        Check.Eq(error.Message, reproduced.Message);
        Check.Eq(JsonSerializer.Serialize(fixture.Engine.State), JsonSerializer.Serialize(replay.State), "same partial state at the injected failure");
        Check.Eq(snapshot.ToJson(), (await fixture.Session.CaptureJournalSpikeAsync()).ToJson(), "repeated diagnostic export is stable after fault");
    }

    // Tests deliberately inspect the journal without taking the session gate held by the applying step.
    // The dedicated internal accessor returns owned diagnostic data only, never the engine or journal itself.
    private static JournalSnapshot GetJournalInsideAction(LocalGameSession session) => session.ReadJournalSpikeAtSubmissionBoundary();

    private static async Task Restored()
    {
        await using var original = new Fixture();
        for (int i = 0; i < 8; i++) await original.Step();
        var file = await original.Session.CaptureAsync();
        await using var restored = new Fixture(restored: file);
        Check.Eq(file.ReadRecording().Actions.Count, RecordedGame.FromJson((await restored.Session.CaptureJournalSpikeAsync()).OriginRecordingJson).Actions.Count);
        for (int i = 0; i < 6; i++) { await restored.Step(); await restored.CheckParity(); }
    }

    private static async Task Refusals()
    {
        await using var fixture = new Fixture();
        var progress = await fixture.Session.AdvanceAsync();
        var id = progress.WaitingPlayerId!;
        var decision = (await fixture.Session.ReadSeatAsync(id)).Decision!;
        var before = await fixture.Session.CaptureJournalSpikeAsync();
        Check.True((await fixture.Session.SubmitDecisionAsync(decision.Token with { ViewerId = id, DecisionId = decision.Id + 1 }, fixture.Answer(decision)))!.IsStale);
        Check.True(await fixture.Session.SubmitAsync(decision.Token with { ViewerId = id == "A" ? "B" : "A" }, fixture.Answer(decision)) != null);
        Check.True(await fixture.Session.SubmitAsync(decision.Token with { ViewerId = id }, new SetupPlacementAction(id, "missing", [])) != null);
        Check.Eq(before.ToJson(), (await fixture.Session.CaptureJournalSpikeAsync()).ToJson());
        await fixture.Step();
        await fixture.CheckParity();
    }

    private static async Task Outcomes()
    {
        await using var fixture = new Fixture();
        var journal = new SubmissionJournal(fixture.Engine.ExportRecording());
        var token = new JournalToken(SessionIdentity.Create(), 1, "A", "test", null);
        string before = fixture.Engine.Save();
        Check.Throws<RuleViolation>(() => journal.Apply(fixture.Engine, new SetupPlacementAction("A", "missing", []), token));
        Check.Eq(JournalOutcome.Refused, journal.Snapshot().Attempt!.Outcome);
        Check.Eq(JournalStateChange.Unchanged, journal.Snapshot().Attempt!.StateChange);
        Check.Eq(JournalAdmission.NotAdmitted, journal.Snapshot().Attempt!.Admission);
        Check.Eq(before, fixture.Engine.Save());
        var setup = new HeuristicAgent("A", TestData.Released, GameDriver.AgentRng(1122)).DecideSetup(fixture.Engine.ViewFor("A"));
        journal.Apply(fixture.Engine, setup, token with { SubmissionId = 2 });
        Check.Eq(1, journal.Snapshot().Successful.Length);
        Check.True(journal.Snapshot().Attempt == null);
        // Engine misuse outside the host's serialization contract: no admission/state guarantee is inferred from its exception type.
        var unstarted = new RulesEngine(fixture.Rules, TestData.Released, new PocketEngine.Events.EventBus(), new PocketEngine.Util.Rng(1));
        Check.Throws<InvalidOperationException>(() => journal.Apply(unstarted, new EndTurnAction("A"), token with { SubmissionId = 3 }));
        Check.Eq(JournalOutcome.Uncertain, journal.Snapshot().Attempt!.Outcome);
        Check.Eq(JournalStateChange.MayHaveChanged, journal.Snapshot().Attempt!.StateChange);
        Check.Throws<InvalidOperationException>(() => journal.Apply(fixture.Engine, setup, token));
    }

    private static async Task Isolation()
    {
        await using var fixture = new Fixture();
        await fixture.Step();
        var snapshot = await fixture.Session.CaptureJournalSpikeAsync();
        string json = snapshot.ToJson();
        Check.True(typeof(IMatchSession).GetMethods().All(method => !method.Name.Contains("Diagnostic")));
        Check.True(snapshot.ContainsPrivateInformation && snapshot.Redaction == "none");
        Check.Throws<InvalidDataException>(() => LocalMatchFile.FromJson(json));
        Check.Throws<InvalidDataException>(() => RecordedGame.FromJson(json));
        snapshot.Successful[0] = snapshot.Successful[0] with { ActionJson = "tampered" };
        Check.Eq(json, (await fixture.Session.CaptureJournalSpikeAsync()).ToJson());
        await fixture.Step();
        Check.True(json != (await fixture.Session.CaptureJournalSpikeAsync()).ToJson());
    }

    private static async Task PendingChoice()
    {
        await using var fixture = new Fixture();
        for (int step = 0; step < 400; step++)
        {
            var progress = await fixture.Session.AdvanceAsync();
            if (progress.Status == GameStatus.Finished) break;
            var id = progress.WaitingPlayerId!;
            var decision = (await fixture.Session.ReadSeatAsync(id)).Decision!;
            var answer = fixture.Answer(decision);
            if (decision.Request.Kind == DecisionKind.PendingChoice)
            {
                await fixture.CheckParity();
                int prefixCount = (await fixture.Session.CaptureJournalSpikeAsync()).Successful.Length;
                long priorRevision = (await fixture.Session.ReadSeatAsync(id)).Revision;
                using var injection = fixture.Engine.Observe("A", _ => throw new InvalidOperationException("d18 choice failure"));
                Check.Throws<EngineFault>(() => fixture.Session.SubmitAsync(decision.Token with { ViewerId = id }, answer).GetAwaiter().GetResult());
                Check.True((await fixture.Session.ReadSeatAsync(id)).Revision > priorRevision,
                    "an admitted submission that faults cannot retain the preceding revision");
                var snapshot = await fixture.Session.CaptureJournalSpikeAsync();
                Check.Eq(prefixCount, snapshot.Successful.Length);
                Check.Eq(ActionJson.Serialize(answer), snapshot.Attempt!.Submission.ActionJson);
                Check.Eq(decision.Id, snapshot.Attempt.Submission.Token.HumanRequestId!.Value);
                var replay = ReplayPrefix(snapshot, fixture.Rules);
                using var replayInjection = replay.Observe("A", _ => throw new InvalidOperationException("d18 choice failure"));
                Check.Throws<EngineFault>(() => replay.PerformAction(ActionJson.Deserialize(snapshot.Attempt.Submission.ActionJson)));
                return;
            }
            await fixture.Session.SubmitAsync(decision.Token with { ViewerId = id }, answer);
        }
        throw new InvalidOperationException("Expected a real pending choice");
    }

    private static async Task CancelledAgent()
    {
        await using var fixture = new Fixture();
        var journal = new SubmissionJournal(fixture.Engine.ExportRecording());
        var external = new ExternalAgent("A");
        var driver = GameDriver.WithAsyncAgents(fixture.Engine, [external]);
        driver.Submission = action => journal.Apply(fixture.Engine, action, new(SessionIdentity.Create(), 1, "A", "Human", 1));
        using var cancellation = new CancellationTokenSource();
        string before = fixture.Engine.Save();
        var pending = driver.SetupStepAsync(cancellation.Token).AsTask();
        Check.True(!pending.IsCompleted, "the external agent really waits before a submission exists");
        cancellation.Cancel();
        Check.Throws<OperationCanceledException>(() => pending.GetAwaiter().GetResult());
        Check.Eq(before, fixture.Engine.Save());
        Check.Eq(0, journal.Snapshot().Successful.Length);
        Check.True(journal.Snapshot().Attempt == null);
    }
}
