using System.Collections.Concurrent;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class ControllerHostTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("INT-8 controller render refresh initializes once per token and preserves explicit empty drafts across validation recovery", () => Complete(CheckDraftInitialization()));
        yield return ("controller shutdown joins after a throwing notification and shares reentrant close failure", () => Complete(CheckCloseNotificationFailure()));
        yield return ("SES-24 explicit controller diagnostics capture an engine fault without exposing it through player views", () => Complete(CheckDiagnosticCapture()));
        yield return ("APP-6 portable controller host plays a match through offered intents and verifies its saved replay", () => Complete(PlayMatch()));
        yield return ("Concede (controller): the seat on screen concedes at its opening placement; the result shows the AI's win by concede and Concede is no longer offered", () => Complete(CheckConcede()));
        yield return ("Concede (controller, paced): with opponent pacing on, as in the app, a concede leaves the match finished and Concede no longer offered", () => Complete(CheckConcede(TimeSpan.FromMilliseconds(50))));
        yield return ("New match (catalog): two decks start a live match under the named ruleset; the AI places first and its board stays face down while the human places, then both reveal into turn 1", () => Complete(CheckCatalogStart()));
        yield return ("New match (catalog): an unknown ruleset or deck, or a deck that cannot be played under the ruleset, is refused before anything starts; each default controller deals a new seed", () => Complete(CheckCatalogStartRefusals()));
        yield return ("SES-2 SES-3 controller accepts copied tokens, uses current offers and rejects tokens from a replaced match", () => Complete(CheckTokens()));
        yield return ("LIF-8 SES-16 SES-20 a delayed read from the preceding viewer cannot overwrite a replacement publication", () => Complete(CheckLateRead()));
        yield return ("SES-16 SES-20 obsolete replacement preparation cannot install after a newer session", () => Complete(CheckLateReplacement()));
        yield return ("SES-14 SES-16 an older read in the same viewer scope cannot rewind state history or cursor", () => Complete(CheckOlderRead()));
        yield return ("SES-18 PRS-17 projection failure commits no history or cursor, marks only the last good view stale and recovers from a fresh read", () => Complete(CheckProjectionFailure()));
        yield return ("SES-18 PRS-17 projection failure before the first frame exposes nothing and explicit retry never advances the engine", () => Complete(CheckInitialProjectionFailure()));
        yield return ("SES-18 SES-26 a projection failure during handoff cannot resurrect the previous viewer's private presentation", () => Complete(CheckHandoffProjectionFailure()));
        yield return ("SES-25 SES-22 SES-23 SES-26 an agent-only timeout keeps the match savable and retries only on explicit recovery", () => Complete(CheckAgentRecovery()));
        yield return ("APP-8 worker commands and delayed host completions publish on the captured serialized context", () => Complete(CheckAffinity()));
        yield return ("APP-8 busy rejection and close interleave safely while a host command is awaiting completion", () => Complete(CheckClose()));
        yield return ("APP-8 missing and plain synchronization contexts are rejected", CheckMissingContext);
        yield return ("APP-8 a host that dispatches on a foreign thread fails before controller mutation", () => Complete(CheckInvalidDispatch()));
        yield return ("APP-8 an asynchronously failed command clears busy and reports on its owner context", () => Complete(CheckCommandFailure()));
        yield return ("OFR-13 every decision and choice enum member has an explicit App renderer treatment", () =>
        {
            Check.True(Enum.GetValues<DecisionKind>().ToHashSet().SetEquals(DecisionTreatments.Decisions.Keys));
            Check.True(Enum.GetValues<ChoiceKind>().ToHashSet().SetEquals(DecisionTreatments.Choices.Keys));
            foreach (var entry in DecisionTreatments.Decisions.Values.Concat(DecisionTreatments.Choices.Values))
                Check.True(Enum.IsDefined(entry.Treatment) && !string.IsNullOrWhiteSpace(entry.Renderer));
            Check.Eq(RendererTreatment.Dedicated, DecisionTreatments.Decisions[DecisionKind.Setup].Treatment);
            Check.Eq(RendererTreatment.Generic, DecisionTreatments.Decisions[DecisionKind.PendingChoice].Treatment);
        });
    }

    private static async Task CheckDraftInitialization()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122));
        try
        {
            await controller.StartAsync(decks[0], decks[1], SeatController.Heuristic);
            var decision = await host.On(() => controller.Presentation!.Decision!);
            var initial = new PlaceOpeningIntent(decision.Opening!.Candidates[0].InstanceId, []);
            Check.True(await host.On(() => !controller.Interaction.HasInitializedDraft));
            await controller.RefreshDraftAsync(decision.Token, initial);
            Check.True(await host.On(() => controller.Interaction.CanSubmit && controller.Interaction.HasInitializedDraft));
            await controller.UpdateDraftAsync(decision.Token, null);
            var generation = await host.On(() => controller.Interaction.Generation);
            await controller.RefreshDraftAsync(decision.Token, initial); // Supply a valid fallback deliberately; it must be ignored.
            Check.True(await host.On(() => controller.Interaction.DraftState == DraftLifecycle.Edited
                && controller.Interaction.Draft == null && !controller.Interaction.CanSubmit && controller.Interaction.Generation == generation));
            await host.On(() => { controller.Interaction.SuspendValidation(); return true; });
            await controller.RefreshDraftAsync(decision.Token, initial);
            Check.True(await host.On(() => controller.Interaction.Draft == null && !controller.Interaction.CanSubmit
                && controller.Interaction.Validation?.Status == ResponseStatus.Incomplete));
            await controller.UpdateDraftAsync(decision.Token, initial);
            Check.True(await host.On(() => controller.Interaction.CanSubmit));
            await host.On(() => { controller.Interaction.Cancel(); return true; });
            await controller.RefreshDraftAsync(decision.Token, initial);
            Check.True(await host.On(() => controller.Interaction.IsDraftCancelled && controller.Interaction.Draft == null));
            await controller.UpdateDraftAsync(decision.Token, null);
            await controller.RefreshDraftAsync(decision.Token, initial);
            Check.True(await host.On(() => controller.Interaction.DraftState == DraftLifecycle.Edited
                && controller.Interaction.Draft == null && !controller.Interaction.CanSubmit));
            await controller.StartAsync(decks[0], decks[1], SeatController.Heuristic);
            var next = await host.On(() => controller.Presentation!.Decision!);
            Check.True(next.Token != decision.Token && await host.On(() => !controller.Interaction.HasInitializedDraft));
            await controller.RefreshDraftAsync(next.Token, new PlaceOpeningIntent(next.Opening!.Candidates[0].InstanceId, []));
            Check.True(await host.On(() => controller.Interaction.CanSubmit));
        }
        finally { await controller.CloseAsync(); }
    }

    private static async Task CheckCloseNotificationFailure()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, deck) = Fixture();
        IMatchSession? session = null;
        Task? reentrant = null;
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122)
            { SessionTransformForSpike = value => session = value });
        await controller.RunAsync(() => controller.StartAsync(deck[0], deck[1], SeatController.Human));
        await host.On(() =>
        {
            controller.ViewChanged += () =>
            {
                if (!controller.Closing) return;
                reentrant = controller.CloseAsync();
                throw new InvalidOperationException("shutdown notification failure");
            };
            return true;
        });
        try { await controller.CloseAsync(); throw new Exception("Expected notification failure"); }
        catch (InvalidOperationException error) { Check.Eq("shutdown notification failure", error.Message); }
        // The reentrant close shares the first close's completion, whose continuations run asynchronously (and InvokeAsync wraps it in one more async step),
        // so it finishes just after the outer await resumes rather than at that instant: wait for it, bounded, instead of reading IsCompleted at once.
        Check.True(reentrant != null);
        Check.True(await Task.WhenAny(reentrant!, Task.Delay(TimeSpan.FromSeconds(10))) == reentrant, "the reentrant close completes with the first one");
        try { await reentrant!; throw new Exception("Expected shared notification failure"); }
        catch (InvalidOperationException error) { Check.Eq("shutdown notification failure", error.Message); }
        Check.Eq(SessionJoinResult.Joined, (await host.On(() => controller.CloseJoinResult))!.Value);
        Check.Eq(OutcomeKind.Closed, (await session!.CaptureResultAsync()).Outcome.Kind);
    }

    private static async Task CheckConcede(TimeSpan pacing = default)
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        // With pacing the finished match is shown before the advance that confirms it, which then has nothing newer to publish (Moto G:
        // Concede stayed live after the result showed).
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122) { AiPacing = pacing });
        try
        {
            Check.False(await host.On(() => controller.CanConcede), "no match, nothing to concede");
            await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Heuristic));
            Check.True(await host.On(() => controller.CanConcede && controller.Presentation?.Decision != null));
            await controller.ConcedeAsync();
            Check.True(await host.On(() => controller.Presentation?.Result is { } result && result.WinnerId == "Player 2"
                && result.Reason == PocketEngine.Presentation.WinReason.Concede), "the result shows the other seat winning by concede");
            Check.True(await host.On(() => controller.Presentation!.Decision == null && !controller.CanConcede && !controller.HasActiveMatch && !controller.Faulted
                && controller.LastOutcome!.Succeeded && !controller.Busy));
            await controller.ConcedeAsync(); // nothing to concede any more: ignored, never a failure
            Check.True(await host.On(() => !controller.Faulted && controller.Presentation?.Result != null));
            Check.True(await controller.ReadFinishedMatchAsync() is { } finished && finished.Recording.ToJson().Contains("\"type\":\"concede\""));
        }
        finally { await controller.CloseAsync(); }
    }

    private static PreparedMatchCatalog Catalog(IReadOnlyDictionary<string, string>? extraDecks = null)
    {
        string root = World.RepoRoot(), directory = Path.Combine(root, "data/cards");
        var sets = Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(directory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0]
                is not (CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder))
            .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
        var rulesets = Directory.GetFiles(Path.Combine(root, "data/rulesets"), "*.json").Order(StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
        var decks = Directory.GetFiles(Path.Combine(root, "data/decks"), "*.json")
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText, StringComparer.Ordinal);
        foreach (var (id, json) in extraDecks ?? new Dictionary<string, string>()) decks[id] = json;
        return PreparedMatchCatalog.Load(sets, rulesets, "pocket-v4", new Dictionary<string, string>(), decks: decks);
    }

    private static async Task CheckCatalogStart()
    {
        using var host = new SingleThreadHost();
        var catalog = Catalog();
        Check.Eq("pocket-v4", catalog.DefaultRulesetId);
        var controller = await host.On(() => catalog.CreateController(() => 2024));
        try
        {
            await catalog.StartAsync(controller, "pikachu-ex", "honey-gather", "pocket-v1");
            var opening = await host.On(() => (controller.ActiveRuleset.RulesetId, controller.Seed, controller.Presentation!));
            Check.Eq("pocket-v1", opening.RulesetId);
            Check.Eq(2024L, opening.Seed);
            var view = opening.Item3;
            Check.Eq(PocketEngine.Presentation.MatchStatusView.Setup, view.Turn.Status);
            Check.Eq("Player 1", view.ViewerId);
            Check.True(view.Table is { RulesetId: "pocket-v1", BenchCapacity: 3 });
            Check.Eq(5, view.Hand.Cards.Length);
            var decision = view.Decision ?? throw new Exception("Expected the opening placement");
            var candidates = decision.Opening?.Candidates ?? throw new Exception("Expected opening candidates");
            Check.True(candidates.Length > 0 && candidates.All(c => view.Hand.Cards.Any(h => h.InstanceId == c.InstanceId)), "candidates come from the hand");
            Check.Eq(3, decision.Opening.BenchLimit);
            Check.False(view.Player.SetupReady);
            Check.True(view.Player.Active.Pokemon == null, "you have not placed yet");
            // The AI places first: its board is face down, counted from its hand, and marked Ready while you place.
            Check.True(view.Opponent.OpeningHidden && view.Opponent.SetupReady && view.Opponent.Active.Pokemon == null, "the AI's opening is placed but hidden");
            Check.True(view.Opponent.HiddenOpeningCount is >= 1 and <= 4, "the AI's face-down count covers its Active and at most 3 Bench");
            Check.Eq(5 - view.Opponent.HiddenOpeningCount, view.Opponent.HandCount);
            Check.True(view.Turn.FirstPlayerId is "Player 1" or "Player 2");

            string active = candidates[0].InstanceId;
            var bench = candidates.Skip(1).Take(decision.Opening.BenchLimit).Select(c => c.InstanceId).ToArray();
            await controller.RunAsync(() => controller.SubmitIntentAsync(decision, new PlaceOpeningIntent(active, [.. bench])));
            PocketEngine.Presentation.BattlefieldPresentation? live = null;
            for (int wait = 0; wait < 1000; wait++)
            {
                live = await host.On(() => controller.Presentation);
                if (live is { Turn.Status: PocketEngine.Presentation.MatchStatusView.InProgress, Decision: not null } && !await host.On(() => controller.Busy)) break;
                await Task.Delay(20);
            }
            Check.True(live is { Turn.Status: PocketEngine.Presentation.MatchStatusView.InProgress, Decision: not null }, "the match reaches the human's turn");
            Check.Eq(active, live!.Player.Active.Pokemon?.InstanceId);
            Check.Seq(bench, live.Player.Bench.Where(slot => slot.Pokemon != null).Select(slot => slot.Pokemon!.InstanceId));
            Check.True(live.Opponent.Active.Pokemon != null && !live.Opponent.OpeningHidden, "the AI's board is revealed");
            Check.True(live.Turn.Number is 1 or 2 && live.Turn.ActivePlayerId == "Player 1");
            Check.Eq(live.Turn.Number == 1 ? "Player 1" : "Player 2", live.Turn.FirstPlayerId);
        }
        finally { await controller.CloseAsync(); }

        // The same seed deals the same match.
        var again = await host.On(() => catalog.CreateController(() => 2024));
        try
        {
            await catalog.StartAsync(again, "pikachu-ex", "honey-gather", "pocket-v1");
            var first = await host.On(() => again.Presentation!);
            var replay = await host.On(() => catalog.CreateController(() => 2024));
            try
            {
                await catalog.StartAsync(replay, "pikachu-ex", "honey-gather", "pocket-v1");
                var second = await host.On(() => replay.Presentation!);
                Check.Seq(first.Hand.Cards.Select(c => c.DefinitionKey), second.Hand.Cards.Select(c => c.DefinitionKey));
                Check.Eq(first.Turn.FirstPlayerId, second.Turn.FirstPlayerId);
            }
            finally { await replay.CloseAsync(); }
        }
        finally { await again.CloseAsync(); }
    }

    private static async Task CheckCatalogStartRefusals()
    {
        using var host = new SingleThreadHost();
        var shortDeck = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(World.RepoRoot(), "data/decks/pikachu-ex.json")))!.AsObject();
        var entry = shortDeck["cards"]!.AsArray().First(c => (int)c!["count"]! > 1)!;
        entry["count"] = (int)entry["count"]! - 1;
        var catalog = Catalog(new Dictionary<string, string> { ["short"] = shortDeck.ToJsonString() });
        var controller = await host.On(() => catalog.CreateController());
        try
        {
            Check.Throws<ArgumentException>(() => catalog.StartAsync(controller, "pikachu-ex", "honey-gather", "no-such-ruleset"));
            Check.Throws<ArgumentException>(() => catalog.StartAsync(controller, "no-such-deck", "honey-gather"));
            var refused = Check.Throws<ArgumentException>(() => catalog.StartAsync(controller, "pikachu-ex", "short"));
            Check.True(refused.Message.Contains("19 cards"), refused.Message);
            Check.True(await host.On(() => controller.Presentation == null && !controller.Busy), "nothing started");
            await catalog.StartAsync(controller, "pikachu-ex", "honey-gather");
            long seed = await host.On(() => controller.Seed);
            Check.Eq("pocket-v4", await host.On(() => controller.ActiveRuleset.RulesetId));
            await catalog.StartAsync(controller, "pikachu-ex", "honey-gather");
            Check.True(seed != await host.On(() => controller.Seed), "a new match deals a new seed");
        }
        finally { await controller.CloseAsync(); }
    }

    private static void Complete(Task task) => task.WaitAsync(TimeSpan.FromSeconds(40)).GetAwaiter().GetResult();
    private static async Task CheckTokens()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122));
        try
        {
            await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Heuristic));
            var old = await host.On(() => controller.Presentation!.Decision!);
            await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Heuristic));
            var current = await host.On(() => controller.Presentation!.Decision!);
            Check.Eq(old.RequestId, current.RequestId);
            Check.True(old.Token.SessionId != current.Token.SessionId);
            string CurrentState() => System.Text.Json.JsonSerializer.Serialize(new { controller.Update!.View, Token = controller.Update.Decision!.Token, controller.Update.NextEventSequence });
            var before = await host.On(CurrentState);
            await controller.RunAsync(() => controller.SubmitIntentAsync(old, new PlaceOpeningIntent(old.Opening!.Candidates[0].InstanceId, [])));
            Check.Eq(before, await host.On(CurrentState));
            Check.True(await host.On(() => controller.MessageReference.Key == "controller.stale.current" && !controller.Faulted));
            // Copied presentation metadata is not authoritative; the controller resolves the current decision by token.
            var copy = current with { Opening = null, Actions = [] };
            await controller.RunAsync(() => controller.SubmitIntentAsync(copy, new PlaceOpeningIntent(current.Opening!.Candidates[0].InstanceId, [])));
            Check.True(await host.On(() => controller.Presentation?.Decision?.Token != current.Token && !controller.Faulted));
        }
        finally { await controller.CloseAsync(); }
    }
    private static async Task CheckInitialProjectionFailure()
    {
        using var host = new SingleThreadHost(); var (cards, rules, decks) = Fixture();
        IMatchSession? session = null; int advances = 0;
        var controller = await host.On(() =>
        {
            var c = new MatchController(cards, rules, () => 1122, s => { session = s; advances++; return s.AdvanceAsync(); });
            c.ProjectForTest = (_, _, _) => throw new InvalidOperationException("private projection details");
            return c;
        });
        try
        {
            await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Heuristic));
            Check.True(await host.On(() => controller.Presentation == null && controller.Update == null && controller.ProjectionStale
                && controller.InputBlocked && controller.CanRetry && !controller.Faulted && controller.LastOutcome!.Domain == FailureDomain.Projection));
            string recording = (await session!.CaptureAsync()).ToJson(); int before = advances;
            await host.On(() => { controller.ProjectForTest = null; return true; });
            await controller.RunAsync(controller.RecoverAsync);
            Check.True(await host.On(() => controller.Presentation is { IsStale: false, Decision: not null } && !controller.InputBlocked));
            Check.Eq(recording, (await session!.CaptureAsync()).ToJson()); Check.Eq(before, advances);
            Check.True(await host.On(() => !controller.Message.Contains("private", StringComparison.Ordinal)));
        }
        finally { await controller.CloseAsync(); }
    }
    private static async Task CheckAgentRecovery()
    {
        using var host = new SingleThreadHost(); var (cards, rules, decks) = Fixture(); LocalGameSession? session = null; int attempts = 0;
        var controller = await host.On(() =>
        {
            var c = new MatchController(cards, rules, () => 1122);
            c.SessionTransformForSpike = s =>
            {
                session = (LocalGameSession)s;
                session.AiPlacesFirst = false; // the AI's first decision follows the human's opening placement
                session.BeforeAgentDecisionForTest = () => { attempts++; return Task.FromException(new TimeoutException("private opponent hand")); };
                return s;
            };
            return c;
        });
        try
        {
            await controller.StartAsync(decks[0], decks[1], SeatController.Heuristic);
            var opening = await host.On(() => controller.Presentation!.Decision!);
            await controller.SubmitIntentAsync(opening, new PlaceOpeningIntent(opening.Opening!.Candidates[0].InstanceId, []));
            Check.Eq(1, attempts);
            Check.True(await host.On(() => !controller.Faulted && controller.CanSave && controller.CanRetry && controller.InputBlocked
                && controller.LastOutcome!.Domain == FailureDomain.Agent && controller.LastOutcome.Kind == OutcomeKind.TimedOut
                && !controller.Message.Contains("private", StringComparison.Ordinal)));
            Check.Eq(1, (await session!.CaptureAsync()).ReadRecording().Actions.Count);
            await host.On(() => { session.BeforeAgentDecisionForTest = null; return true; });
            await controller.RecoverAsync();
            Check.True(await host.On(() => !controller.InputBlocked && !controller.Faulted && controller.Presentation?.Decision != null));
            Check.Eq(1, attempts);
            var current = await host.On(() => controller.Presentation!.Decision!);
            await host.On(() =>
            {
                session!.BeforeAgentDecisionForTest = () => Task.FromException(new TimeoutException("another agent timeout"));
                controller.ProjectForTest = (_, _, _) => throw new OutOfMemoryException("simulated projection resource failure");
                return true;
            });
            await controller.SubmitIntentAsync(current, new SelectActionIntent(current.Actions.First(action => action.Role == ActionRole.EndTurn).Id));
            Check.True(await host.On(() => controller.ProjectionStale && !controller.CanRetry && controller.InputBlocked && !controller.Faulted
                && controller.LastOutcome!.Domain == FailureDomain.Infrastructure), "an unsafe display failure takes precedence over an otherwise retryable agent failure");
        }
        finally { await controller.CloseAsync(); }
    }
    private static async Task CheckProjectionFailure()
    {
        using var host = new SingleThreadHost(); var (cards, rules, decks) = Fixture(); IMatchSession? session = null;
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122, s => { session = s; return s.AdvanceAsync(); })
            { SessionTransformForSpike = s => { ((LocalGameSession)s).AiPlacesFirst = false; return s; } });
        try
        {
            await controller.StartAsync(decks[0], decks[1], SeatController.Heuristic);
            var old = await host.On(() => controller.Presentation!);
            var update = await host.On(() => controller.Update!);
            await host.On(() => { controller.ProjectForTest = (_, _, _) => throw new InvalidOperationException("projection failed after history staging"); return true; });
            await controller.SubmitIntentAsync(old.Decision!, new PlaceOpeningIntent(old.Decision!.Opening!.Candidates[0].InstanceId, []));
            Check.True(await host.On(() => controller.Presentation!.IsStale && controller.Update!.NextEventSequence == update.NextEventSequence
                && controller.Presentation.EventCursor == old.EventCursor && controller.Presentation.Events.History.SequenceEqual(old.Events.History)
                && controller.InputBlocked && !controller.Faulted));
            string recording = (await session!.CaptureAsync()).ToJson();
            await controller.SubmitIntentAsync(old.Decision!, new PlaceOpeningIntent("missing", []));
            Check.Eq(recording, (await session!.CaptureAsync()).ToJson(), "stale controls cannot submit");
            await host.On(() => { controller.ProjectForTest = null; return true; });
            await controller.RecoverAsync();
            Check.Eq(recording, (await session!.CaptureAsync()).ToJson(), "projection retry is a read, not an engine advance");
            var repaired = await host.On(() => controller.Presentation!);
            Check.True(!repaired.IsStale && repaired.EventCursor > old.EventCursor);
            Check.Eq(repaired.Events.PresentedEvents.Length, repaired.Events.PresentedEvents.Select(e => e.EventSequence).Distinct().Count());
            Check.True(await host.On(() => controller.CanRetry)); // Explicit Continue resumes a paused AI loop only after view repair.
            await controller.RecoverAsync();
            Check.True(await host.On(() => !controller.InputBlocked && controller.Presentation?.Decision != null));
        }
        finally { await controller.CloseAsync(); }
    }
    private static async Task CheckHandoffProjectionFailure()
    {
        using var host = new SingleThreadHost(); var (cards, rules, decks) = Fixture();
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122));
        try
        {
            await controller.StartAsync(decks[0], decks[1], SeatController.Human); await controller.RevealAsync();
            var old = await host.On(() => controller.Presentation!);
            await controller.SubmitIntentAsync(old.Decision!, new PlaceOpeningIntent(old.Decision!.Opening!.Candidates[0].InstanceId, []));
            await host.On(() => { controller.ProjectForTest = (_, _, _) => throw new InvalidOperationException("private handoff error"); return true; });
            await controller.RevealAsync();
            Check.True(await host.On(() => controller.ProjectionStale && controller.Presentation == null && controller.Update == null
                && controller.ViewScope.ViewerId != old.ViewerId && !controller.Faulted));
        }
        finally { await controller.CloseAsync(); }
    }

    private sealed class HeldReadSession(IMatchSession inner) : IMatchSession, ILegacyActionSubmission
    {
        public SessionId SessionId => inner.SessionId;
        internal bool Hold;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<SessionResult<SessionProgress>> AdvanceResultAsync() => inner.AdvanceResultAsync();
        public async Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0)
        {
            var update = await inner.ReadResultAsync(viewer, cursor);
            if (Hold) { Entered.TrySetResult(); await Release.Task; }
            return update;
        }
        public Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(DecisionToken token, PlayerAction action) => inner.SubmitResultAsync(token, action);
        public Task<SessionResult<ResponseValidation>> ValidateResponseResultAsync(DecisionToken token, MatchIntent? draft) => inner.ValidateResponseResultAsync(token, draft);
        public Task<SessionResult<DecisionRefusal?>> SubmitResponseResultAsync(DecisionToken token, MatchIntent? response) => inner.SubmitResponseResultAsync(token, response);
        public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => inner.CaptureResultAsync();
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
    private static async Task CheckLateRead()
    {
        using var host = new SingleThreadHost(); var (cards, rules, decks) = Fixture();
        HeldReadSession? held = null;
        var controller = await host.On(() =>
        {
            var c = new MatchController(cards, rules, () => 1122);
            c.SessionTransformForSpike = s => held == null ? held = new(s) : s;
            return c;
        });
        Task? read = null;
        try
        {
            await controller.StartAsync(decks[0], decks[1], SeatController.Human);
            var before = await host.On(() => { held!.Hold = true; return controller.ViewScope; });
            read = controller.RevealAsync(); await held!.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await controller.StartAsync(decks[0], decks[1], SeatController.Heuristic);
            var current = await host.On(() => controller.Presentation!);
            await controller.StartAsync(decks[0], decks[1], SeatController.Heuristic);
            Check.True(await host.On(() => controller.Presentation!.SessionId == current.SessionId
                && controller.Message.Contains("still closing")), "retired work blocks another replacement without changing the current match");
            held.Release.TrySetResult(); await read;
            Check.True(await host.On(() => controller.Presentation!.Scope == current.Scope && controller.Update!.SessionId == current.SessionId
                && controller.ViewScope.Generation > before.Generation && !controller.Faulted));
            long generation = await host.On(() => controller.ViewScope.Generation);
            await controller.CloseAsync();
            Check.True(await host.On(() => controller.Presentation == null && controller.ViewScope.Generation > generation));
        }
        finally { held?.Release.TrySetResult(); if (read != null) await read; await controller.CloseAsync(); }
    }
    private static async Task CheckLateReplacement()
    {
        using var host = new SingleThreadHost(); var (cards, rules, decks) = Fixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IMatchSession? obsolete = null;
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122, async session =>
        {
            if (obsolete == null) { obsolete = session; entered.TrySetResult(); await release.Task; }
            return await session.AdvanceAsync();
        }));
        Task first = controller.StartAsync(decks[0], decks[1], SeatController.Heuristic);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await controller.StartAsync(decks[0], decks[1], SeatController.Heuristic);
            var current = await host.On(() => controller.Presentation!.SessionId);
            release.TrySetResult(); await first;
            Check.True(await host.On(() => controller.Presentation!.SessionId == current && current != obsolete!.SessionId));
            bool disposed = false; try { await obsolete!.CaptureAsync(); } catch (ObjectDisposedException) { disposed = true; }
            Check.True(disposed, "an obsolete unpublished candidate releases its resources");
        }
        finally { release.TrySetResult(); await first; await controller.CloseAsync(); }
    }
    private static async Task CheckOlderRead()
    {
        using var host = new SingleThreadHost(); var (cards, rules, decks) = Fixture();
        HeldReadSession? held = null;
        var controller = await host.On(() =>
        {
            var c = new MatchController(cards, rules, () => 1122);
            c.SessionTransformForSpike = s => held = new(s);
            return c;
        });
        Task? oldRead = null;
        try
        {
            await controller.StartAsync(decks[0], decks[1], SeatController.Heuristic);
            var opening = await host.On(() => controller.Presentation!.Decision!);
            await host.On(() => { held!.Hold = true; return true; });
            oldRead = controller.SubmitIntentAsync(opening with { Token = opening.Token with { DecisionId = 999 } }, new SelectActionIntent(default));
            await held!.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await host.On(() => { held.Hold = false; return true; });
            await controller.SubmitIntentAsync(opening, new PlaceOpeningIntent(opening.Opening!.Candidates[0].InstanceId, []));
            string Current() => System.Text.Json.JsonSerializer.Serialize(new { controller.Update, controller.Presentation });
            string newer = await host.On(Current);
            held.Release.TrySetResult(); await oldRead;
            Check.Eq(newer, await host.On(Current));
        }
        finally { held?.Release.TrySetResult(); if (oldRead != null) await oldRead; await controller.CloseAsync(); }
    }
    private static (CardDatabase Cards, Ruleset Rules, DeckList[] Decks) Fixture()
    {
        string root = World.RepoRoot();
        return (CardDatabase.FromDirectory(Path.Combine(root, "data/cards")),
            Ruleset.LoadFromFile(Path.Combine(root, "data/rulesets/pocket-v2.json")),
            new[] { "honey-gather", "mega-greninja-ex" }.Select(id =>
                DeckList.LoadFromFile(Path.Combine(root, "data/decks", id + ".json"))).ToArray());
    }

    private static async Task CheckDiagnosticCapture()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        IDisposable? injection = null;
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122)
        {
            SessionTransformForSpike = session =>
            {
                ((LocalGameSession)session).AiPlacesFirst = false;
                ((LocalGameSession)session).ConfigureEngineForTest(engine => injection = engine.Observe("Player 1",
                    _ => throw new InvalidOperationException("private diagnostic marker")));
                return session;
            },
        });
        try
        {
            await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Heuristic));
            var decision = await host.On(() => controller.Presentation!.Decision!);
            await controller.RunAsync(() => controller.SubmitIntentAsync(decision,
                new PlaceOpeningIntent(decision.Opening!.Candidates[0].InstanceId, [])));
            Check.True(await host.On(() => controller.Faulted && !controller.CanSave && !controller.Message.Contains("private diagnostic marker")));
            var capture = await ((ISessionDiagnostics)controller).CaptureDiagnosticResultAsync();
            Check.True(capture.Outcome.Succeeded && capture.Value!.ContainsPrivateInformation && capture.Value.Redaction == "none");
            using var json = System.Text.Json.JsonDocument.Parse(capture.Value!.Json);
            Check.Eq("Faulted", json.RootElement.GetProperty("attempt").GetProperty("outcome").GetString());
            Check.True(capture.Value.Json.Contains("private diagnostic marker"));
            var capturedToken = System.Text.Json.JsonSerializer.Deserialize<DecisionToken>(json.RootElement.GetProperty("attempt")
                .GetProperty("submission").GetProperty("token").GetProperty("decisionToken"), ActionJson.Options);
            Check.Eq(decision.Token, capturedToken);
            Check.True(await host.On(() => !System.Text.Json.JsonSerializer.Serialize(controller.Presentation).Contains("private diagnostic marker")));
        }
        finally
        {
            injection?.Dispose();
            await controller.CloseAsync();
            await controller.DrainRetiredSessionsAsync();
        }
        Check.Eq(OutcomeKind.Closed, (await ((ISessionDiagnostics)controller).CaptureDiagnosticResultAsync()).Outcome.Kind);
    }
    private static async Task PlayMatch()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122));
        var publications = new List<int>();
        await host.On(() => { controller.ViewChanged += () => publications.Add(Environment.CurrentManagedThreadId); return true; });
        string path = Path.Combine(Path.GetTempPath(), "pocket-controller-" + Guid.NewGuid().ToString("N") + ".pocketmatch");
        try
        {
            await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Human));
            var rng = GameDriver.AgentRng(1122);
            var players = new Dictionary<string, HeuristicAgent>
            {
                ["Player 1"] = new("Player 1", cards, rng), ["Player 2"] = new("Player 2", cards, rng),
            };
            bool finished = false, saved = false;
            int submits = 0, choices = 0;
            for (int step = 0; step < 400; step++)
            {
                var state = await host.On(() => (controller.NextViewer, controller.Update, controller.Presentation));
                if (state.NextViewer != null) { await controller.RunAsync(controller.RevealAsync); continue; }
                var update = state.Update ?? throw new Exception("Expected a seat publication");
                if (update.View.Status == GameStatus.Finished)
                {
                    Check.True(state.Presentation?.Result != null);
                    finished = true;
                    break;
                }
                var request = update.Decision ?? throw new Exception("Expected an offered decision");
                var decision = state.Presentation!.Decision!;
                var script = players[update.View.ViewerId!];
                PlayerAction action = request.Request.Kind switch
                {
                    DecisionKind.Setup => script.DecideSetup(update.View),
                    DecisionKind.PendingChoice => script.DecidePendingChoice(update.View, request.Request.Legal.OfType<SubmitChoiceAction>().ToArray()),
                    _ => script.DecideAction(update.View, request.Request.Legal) ?? new EndTurnAction(update.View.ViewerId!),
                };
                MatchIntent intent = action switch
                {
                    SetupPlacementAction setup => new PlaceOpeningIntent(setup.ActiveInstanceId, [.. setup.BenchInstanceIds]),
                    SubmitChoiceAction choice => new AnswerChoiceIntent(PresentationAdapter.ToView(choice.Response)),
                    _ => new SelectActionIntent(ActionIdentity.For(action)),
                };
                int before = await host.On(() => publications.Count);
                await controller.RunAsync(() => controller.SubmitIntentAsync(decision, intent));
                Check.True(await host.On(() => publications.Count > before && !controller.Faulted));
                submits++;
                if (intent is AnswerChoiceIntent) choices++;
                if (!saved)
                {
                    await controller.RunAsync(() => controller.SaveAsync(path));
                    await controller.RunAsync(() => controller.RestoreAsync(path));
                    saved = true;
                }
            }
            Check.True(finished && saved && submits > 10 && choices > 0, "host covers setup, actions, choices, save/resume and completion");
            await controller.RunAsync(() => controller.SaveAsync(path));
            var replay = await controller.ReadReplayAsync(path);
            Check.True(replay.Recording.Actions.Count > 10);
            await host.On(() => { Check.True(publications.All(id => id == host.ThreadId)); return true; });
        }
        finally { await controller.CloseAsync(); File.Delete(path); }
    }

    private static async Task CheckAffinity()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new List<(int Thread, bool Current)>();
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122, async session =>
        {
            entered.TrySetResult();
            await release.Task.ConfigureAwait(false);
            return await session.AdvanceAsync().ConfigureAwait(false);
        }));
        await host.On(() =>
        {
            void Observe() => events.Add((Environment.CurrentManagedThreadId, controller.ExecutionContext.IsCurrent));
            controller.ViewChanged += Observe; controller.CommandStateChanged += Observe;
            return true;
        });
        Task start = Task.Run(() => controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Human)));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Run(() => controller.RunAsync(() => throw new Exception("busy command must not execute")));
            Check.True(await host.On(() => controller.Busy && controller.Message.Contains("Another command")));
        }
        finally { release.TrySetResult(); await start; }
        await controller.RunAsync(controller.RevealAsync);
        Check.True(await host.On(() => !controller.Busy && controller.Presentation != null
            && events.Count > 3 && events.All(e => e.Thread == host.ThreadId && e.Current)));
        await controller.CloseAsync();
    }

    private static async Task CheckClose()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IMatchSession? candidate = null;
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122, async session =>
        {
            candidate = session; entered.TrySetResult();
            await release.Task.ConfigureAwait(false);
            return await session.AdvanceAsync().ConfigureAwait(false);
        }));
        Task start = controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Human));
        Task? close = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            close = controller.CloseAsync(); // already off-owner; enqueue before the following observation
            await host.On(() => { Check.True(controller.Closing); return true; });
            await close.WaitAsync(TimeSpan.FromSeconds(2));
            Check.True(!start.IsCompleted, "close completes independently of the held command");
        }
        finally { release.TrySetResult(); await start; if (close != null) await close; else await controller.CloseAsync(); }
        await controller.DrainRetiredSessionsAsync();
        Check.True(await host.On(() => controller.Closing && !controller.Busy && controller.Presentation == null));
        bool disposed = false;
        try { await candidate!.CaptureAsync(); } catch (ObjectDisposedException) { disposed = true; }
        Check.True(disposed, "the unpublished candidate was disposed after close");
    }

    private static void CheckMissingContext()
    {
        var original = SynchronizationContext.Current;
        try
        {
            foreach (var context in new SynchronizationContext?[] { null, new() })
            {
                SynchronizationContext.SetSynchronizationContext(context);
                bool rejected = false;
                try { ControllerExecutionContext.CaptureCurrent(); } catch (InvalidOperationException) { rejected = true; }
                Check.True(rejected);
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(original); }
    }

    private static async Task CheckCommandFailure()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, _) = Fixture();
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122));
        var events = new List<bool>();
        await host.On(() => { controller.CommandStateChanged += () => events.Add(controller.ExecutionContext.IsCurrent); return true; });
        await controller.RunAsync(() => Task.Run(() => throw new InvalidOperationException("expected command failure")));
        Check.True(await host.On(() => !controller.Busy && controller.MessageReference.Key == "failure.infrastructure"
            && !controller.Message.Contains("expected command failure", StringComparison.Ordinal) && controller.LastOutcome?.CorrelationId != null
            && events.Count >= 3 && events.All(current => current)));
        await controller.CloseAsync();
    }

    private sealed class ForeignThreadContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => ThreadPool.QueueUserWorkItem(_ => callback(state));
    }
    private static async Task CheckInvalidDispatch()
    {
        var original = SynchronizationContext.Current;
        ControllerExecutionContext execution;
        try { SynchronizationContext.SetSynchronizationContext(new ForeignThreadContext()); execution = ControllerExecutionContext.CaptureCurrent(); }
        finally { SynchronizationContext.SetSynchronizationContext(original); }
        bool ran = false, rejected = false;
        try { await Task.Run(() => execution.InvokeAsync(() => { ran = true; return Task.CompletedTask; })); }
        catch (InvalidOperationException) { rejected = true; }
        Check.True(rejected && !ran);
    }

    private sealed class SingleThreadHost : IDisposable
    {
        private sealed class HostContext(BlockingCollection<Action> queue) : SynchronizationContext
        {
            public override void Post(SendOrPostCallback callback, object? state) => queue.Add(() => callback(state));
        }
        private readonly BlockingCollection<Action> _queue = new();
        private readonly Thread _thread;
        private readonly ControllerExecutionContext _execution;
        public int ThreadId => _thread.ManagedThreadId;
        public SingleThreadHost()
        {
            var ready = new TaskCompletionSource<ControllerExecutionContext>(TaskCreationOptions.RunContinuationsAsynchronously);
            _thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new HostContext(_queue));
                ready.SetResult(ControllerExecutionContext.CaptureCurrent());
                foreach (var action in _queue.GetConsumingEnumerable()) action();
            }) { IsBackground = true, Name = "Portable controller host" };
            _thread.Start();
            _execution = ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
        public Task<T> On<T>(Func<T> read) => _execution.InvokeAsync(() => Task.FromResult(read()));
        public void Dispose()
        {
            _queue.CompleteAdding();
            if (!_thread.Join(TimeSpan.FromSeconds(5))) throw new Exception("Controller host did not drain");
            _queue.Dispose();
        }
    }
}
