using System.Diagnostics;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.App;

public sealed record MatchShutdownStatus(bool Joined, int CleanupFailures);
public interface IShutdownDiagnostics
{
    event Action<Exception> CleanupFailure;
}

public sealed partial class MatchController(CardDatabase cards, Ruleset ruleset, Func<long> nextSeed,
    Func<IMatchSession, Task<SessionProgress>>? advance = null, Ruleset? previousRuleset = null, System.Globalization.CultureInfo? culture = null) : IShutdownDiagnostics
{
    private const string FirstPlayer = "Player 1";
    private const string SecondPlayer = "Player 2";
    private static readonly MessageRef BusyCommandMessage = R("controller.busy");
    private MessageRef? _messageBeforeBusy;
    private readonly ViewPublicationGate _views = new();
    public ViewScope ViewScope => _views.Current;
    private long _replacementAttempt;
    private long _publishedRevision = -1;

    private readonly Dictionary<string, int> _eventCursors = new();
    private readonly Dictionary<string, MatchHistory> _histories = new();
    // The table follows the ruleset of the session on screen, which a restored match can choose (see RulesFor).
    private Ruleset? _shown;
    private BattlefieldProjector _projector = new(cards, ruleset, culture);
    /// <summary>Further rulesets a restored match may name, by id. The constructor's ruleset stays the one new matches use.</summary>
    public IReadOnlyDictionary<string, Ruleset> Rulesets { get; init; } = new Dictionary<string, Ruleset>(StringComparer.Ordinal);
    /// <summary>The ruleset of the match on screen.</summary>
    public Ruleset ActiveRuleset => _shown ?? ruleset;
    private IMatchSession? _session;
    private LocalDecision? _projectedDecision;
    private string? _viewer;
    private string _firstSeatId = FirstPlayer;
    private bool _hotSeat;
    private GameStatus _status;
    private TaskCompletionSource? _command;
    private IMatchSession? _advancing;

    public event Action? ViewChanged;
    internal Action<string, TimeSpan>? ProfileTiming { get; set; }
    private OperationMetrics? _metrics;
    public OperationMetrics? Metrics
    {
        get => _metrics;
        internal set { _metrics = value; ClientMetrics = value is { } metrics ? (ClientMetrics)metrics : null; }
    }
    public ClientMetrics? ClientMetrics { get; private set; }
    internal Func<IMatchSession, IMatchSession>? SessionTransformForSpike { get; set; }
    internal bool WaitForCloseForTest { get; set; }
    // The wait policy is bounded; healthy-close acceptance is measured separately on named hardware.
    internal TimeSpan CloseJoinBudget { get; set; } = TimeSpan.FromMilliseconds(250);
    internal SessionJoinResult? CloseJoinResult { get; private set; }
    private TaskCompletionSource? _closeCompletion;
    private readonly MatchSessionLifetime _lifetime = new();
    internal Task DrainRetiredSessionsAsync() => _lifetime.DrainAsync();
    internal int RetiredCleanupFailures => _lifetime.Failures;
    public MatchShutdownStatus? ShutdownStatus => CloseJoinResult is { } result
        ? new(result == SessionJoinResult.Joined, _lifetime.Failures) : null;
    event Action<Exception> IShutdownDiagnostics.CleanupFailure
    {
        add => _lifetime.FailureObserved += value;
        remove => _lifetime.FailureObserved -= value;
    }
    /// <summary>Observe retained cleanup after CloseAsync; completion never needs a UI continuation.</summary>
    public Task DrainShutdownAsync() => Closing ? _lifetime.DrainAsync()
        : Task.FromException(new InvalidOperationException("Close the controller before draining shutdown cleanup."));
    private IMatchSession ConfigureSession(IMatchSession session)
    {
        if (session is LocalGameSession local) local.Metrics = Metrics;
        try { return SessionTransformForSpike?.Invoke(session) ?? session; }
        catch { _ = DisposeSessionAsync(session); throw; }
    }
    public event Action? CommandStateChanged;

    private SeatUpdate? _update;
    private BattlefieldPresentation? _presentation;
    private string? _nextViewer;
    private long _seed;
    private bool _closing, _faulted;
    private string _message = new EnglishTextResolver(culture ?? System.Globalization.CultureInfo.InvariantCulture).Text("controller.initial");
    private string? _decisionRefusal;
    public SeatUpdate? Update { get => _update; private set => SetOwned(ref _update, value); }
    public BattlefieldPresentation? Presentation { get => _presentation; private set => SetOwned(ref _presentation, value); }
    public string? NextViewer { get => _nextViewer; private set => SetOwned(ref _nextViewer, value); }
    public long Seed { get => _seed; private set => SetOwned(ref _seed, value); }
    public bool Busy => _command != null;
    /// <summary>
    /// How long each AI move stays on screen before the next is shown, so a player can follow the opponent's turn (zero, the default,
    /// shows each move as soon as it is applied). The rules and their timing are unchanged; only publication waits, and input stays
    /// blocked while it does.
    /// </summary>
    public TimeSpan AiPacing { get; set; }
    /// <summary>
    /// Waits until the viewer has seen the board published last, for a table that plays the way to it. With pacing, the next step is not published
    /// before. It says whether there was anything to wait for, and must always end.
    /// </summary>
    public Func<Task<bool>>? ViewSeen { get; set; }
    public bool Closing { get => _closing; private set => SetOwned(ref _closing, value); }
    public bool Faulted { get => _faulted; private set => SetOwned(ref _faulted, value); }
    /// <summary>Whether the match can be written to a file. One shared with another table cannot: the file would hold the other player's cards.</summary>
    public bool CanSave => _session != null && _shared == null && !Faulted;
    public bool IsAiThinking => !Closing && _advancing?.IsAiThinking == true;
    public bool HasActiveMatch => _session != null && !Faulted && _status != GameStatus.Finished;
    /// <summary>
    /// Whether the seat on screen may concede now: a match is running and a person's seat is shown (not the hand-off screen of a hot-seat match). It holds on
    /// either player's turn, with a choice pending and while the AI is thinking; the engine still has the last word (a match that just ended refuses it).
    /// </summary>
    public bool CanConcede => !Closing && !InputBlocked && HasActiveMatch && _viewer != null;
    public string Message { get => _message; private set => SetOwned(ref _message, value); }
    public string? DecisionRefusal { get => _decisionRefusal; private set => SetOwned(ref _decisionRefusal, value); }

    private void SetOwned<T>(ref T field, T value)
    {
        ExecutionContext.VerifyAccess();
        field = value;
    }

    private void NotifyCommandStateChanged()
    {
        ExecutionContext.VerifyAccess();
        CommandStateChanged?.Invoke();
    }

    private async Task RunCoreAsync(Func<Task> command)
    {
        if (Closing) { SetMessage(R("controller.unavailable")); return; }
        if (Busy) { _messageBeforeBusy ??= MessageReference; SetMessage(BusyCommandMessage); return; }
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timing = Metrics?.Measure("client.command") ?? default;
        SetOwned(ref _command, completion);
        try
        {
            NotifyCommandStateChanged();
            await command();
        }
        catch (Exception error)
        {
            Trace.TraceWarning("Match command failed: {0}", error);
            if (!Closing)
            {
                if (MessageErrors.Reference(error) is { } known) SetMessage(known);
                else
                {
                    var failure = await SessionResults.CaptureLegacyAsync<object>(() => Task.FromException<object>(error), _ => SessionResults.Success());
                    if (_session != null) await HandleOutcomeAsync(failure.Outcome, ViewScope);
                    else DisplayFailure(failure.Outcome);
                }
            }
        }
        finally
        {
            if (!Closing && MessageReference.Key == BusyCommandMessage.Key) SetMessage(_messageBeforeBusy ?? MessageRef.Empty);
            SetOwned(ref _messageBeforeBusy, null);
            SetOwned(ref _command, null);
            completion.SetResult();
            NotifyCommandStateChanged();
        }
    }

    private async Task StartCoreAsync(DeckList first, DeckList second, SeatController opponent, OpponentLevel? level, Ruleset rules)
    {
        long attempt = checked(++_replacementAttempt);
        long seed = nextSeed();
        SetMessage(R("controller.preparing"));
        try
        {
            var candidate = await _lifetime.PrepareAsync(() => ConfigureSession(LocalGameSession.Start(rules, cards, $"local-{seed}", seed,
                Seat(first, FirstPlayer, SeatController.Human), Seat(second, SecondPlayer, opponent), aiPlacesFirst: true, search: level?.SearchFor(seed))));
            await ReplaceAsync(candidate, rules, seed, FirstPlayer, opponent == SeatController.Human ? null : FirstPlayer, attempt);
        }
        catch (Exception error) { PreparationFailed(error, attempt); }
    }

    private void PreparationFailed(Exception error, long attempt)
    {
        Trace.TraceError("Match preparation failed: {0}", error);
        if (Closing || attempt != _replacementAttempt) return;
        if (MessageErrors.Reference(error) is { } validation)
        {
            LastOutcome = SessionResults.Failure(OutcomeKind.Refused, "deck.invalid", FailureDomain.Request,
                StateChange.Unchanged, Presentation?.Decision != null ? TokenValidity.Valid : TokenValidity.NotApplicable, false, "failure.request") with { Message = validation };
            SetMessage(validation);
            return;
        }
        LastOutcome = SessionResults.Failure(OutcomeKind.InfrastructureFailure, "prepare.failed", FailureDomain.Infrastructure,
            StateChange.Unchanged, Presentation?.Decision != null ? TokenValidity.Valid : TokenValidity.NotApplicable, false, "failure.prepare");
        SetMessage(R("failure.prepare"));
    }

    private async Task SaveCoreAsync(string path)
    {
        if (_session is not { } session || !CanSave) return;
        var scope = ViewScope;
        SetMessage(R("controller.saving"));
        try
        {
            var outcome = await Task.Run(async () =>
            {
                var captured = await session.CaptureResultAsync();
                if (!captured.Outcome.Succeeded) return captured.Outcome;
                await captured.Value!.WriteAsync(path);
                return SessionResults.Success();
            });
            if (!IsCurrent(session, scope)) return;
            if (!outcome.Succeeded) { await HandleOutcomeAsync(outcome, scope); return; }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            var message = R("controller.save.failed", TextArg("file", Path.GetFileName(path)));
            Trace.TraceWarning("Save failed: {0}", error);
            if (IsCurrent(session, scope)) DisplayFailure(SessionResults.Failure(OutcomeKind.InfrastructureFailure, "save.io",
                FailureDomain.Persistence, StateChange.Unchanged, Update?.Decision != null ? TokenValidity.Valid : TokenValidity.NotApplicable,
                true, "failure.persistence") with { Message = message });
            return;
        }
        catch (Exception error)
        {
            var failure = SessionResults.Failure(OutcomeKind.InfrastructureFailure, "save.failed", FailureDomain.Persistence,
                StateChange.Unchanged, Update?.Decision != null ? TokenValidity.Valid : TokenValidity.NotApplicable,
                error is not OutOfMemoryException, "failure.persistence");
            Trace.TraceError("Save {0} failed: {1}", failure.CorrelationId, error);
            if (IsCurrent(session, scope)) DisplayFailure(failure);
            return;
        }
        if (IsCurrent(session, scope)) SetMessage(R("controller.saved"));
    }

    private async Task RestoreCoreAsync(string path)
    {
        long attempt = checked(++_replacementAttempt);
        SetMessage(R("controller.checking"));
        var (restored, recording, viewer) = await ReadMatchOperationAsync(path, async file =>
        {
            var recorded = file.ReadRecording();
            bool hotSeat = file.Controllers.All(controller => controller == SeatController.Human);
            var session = await _lifetime.PrepareAsync(() => ConfigureSession(LocalGameSession.Restore(RulesFor(recorded), cards, file))).ConfigureAwait(false);
            return (session, recorded, hotSeat ? null : ReplayViewer(file, recorded));
        });
        try { await ReplaceAsync(restored, RulesFor(recording), recording.Seed, recording.Players![0].PlayerId, viewer, attempt); }
        catch (Exception error)
        {
            if (Closing || attempt != _replacementAttempt) return;
            throw MatchFileError(path, R("file.prepare.failed"), error);
        }
        if (!Closing && attempt == _replacementAttempt && _session?.SessionId == restored.SessionId && !ProjectionStale) SetMessage(R("controller.resumed"));
    }

    private async Task<(RecordedGame Recording, string Viewer)> ReadReplayCoreAsync(string path)
    {
        var scope = ViewScope;
        SetMessage(R("controller.verifying"));
        var result = await ReadMatchAsync(path, file =>
        {
            var recording = file.ReadRecording();
            LocalMatchReplay.Verify(recording, RulesFor(recording), cards);
            return (recording, ReplayViewer(file, recording));
        });
        if (!Closing && _views.IsCurrent(scope)) SetMessage(MessageRef.Empty);
        return result;
    }

    private async Task<(RecordedGame Recording, string Viewer)?> ReadFinishedMatchCoreAsync()
    {
        if (_session is not { } session || _status != GameStatus.Finished || Closing || !CanSave) return null;
        var scope = ViewScope;
        SetMessage(R("controller.replay"));
        var captured = await session.CaptureResultAsync();
        if (!IsCurrent(session, scope)) return null;
        if (!captured.Outcome.Succeeded) { await HandleOutcomeAsync(captured.Outcome, scope); return null; }
        var recording = await Task.Run(() =>
        {
            return captured.Value!.ReadRecording();
        });
        if (!IsCurrent(session, scope)) return null;
        SetMessage(MessageRef.Empty);
        return (recording, _viewer ?? ReplayViewer(captured.Value!, recording));
    }

    public Ruleset RulesFor(RecordedGame recording) =>
        previousRuleset is { } previous && recording.Compatibility.RulesetId == previous.RulesetId ? previous
        : recording.Compatibility.RulesetId != ruleset.RulesetId && Rulesets.TryGetValue(recording.Compatibility.RulesetId, out var named) ? named
        : ruleset;

    private Task<T> ReadMatchAsync<T>(string path, Func<LocalMatchFile, T> validate) =>
        ReadMatchOperationAsync(path, file => Task.Run(() => validate(file)));

    private async Task<T> ReadMatchOperationAsync<T>(string path, Func<LocalMatchFile, Task<T>> validate)
    {
        try
        {
            var file = await LocalMatchFile.ReadAsync(path);
            return await validate(file);
        }
        catch (SaveIncompatibleException error)
        {
            throw MatchFileError(path, R("file.incompatible", TextArg("differences", string.Join(". ", error.Differences))), error);
        }
        catch (ReplayDivergedException error)
        {
            throw MatchFileError(path, R("file.diverged", new NumberArgument("count", error.ActionIndex)), error);
        }
        catch (InvalidDataException error)
        {
            throw MatchFileError(path, error.InnerException is System.Text.Json.JsonException
                ? R("file.invalid") : FailureMessage(error), error);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw MatchFileError(path, R("file.unreadable"), error);
        }
        catch (Exception error)
        {
            throw MatchFileError(path, R("file.reconstruction"), error);
        }
    }

    private InvalidDataException MatchFileError(string path, MessageRef message, Exception error)
    {
        Trace.TraceWarning("Could not open {0}: {1}", path, error);
        var reference = R("file.open.failed", TextArg("file", Path.GetFileName(path)), new NestedMessageArgument("reason", message));
        LastOutcome = SessionResults.Failure(OutcomeKind.InfrastructureFailure, "file.open", FailureDomain.Persistence,
            StateChange.Unchanged, Update?.Decision != null ? TokenValidity.Valid : TokenValidity.NotApplicable, false, "failure.persistence") with { Message = reference };
        return WithMessage(new InvalidDataException(_textResolver.Resolve(reference), error), reference);
    }

    private Task RevealCoreAsync()
    {
        if (Closing || Faulted || NextViewer is not { } next || _session is not { } session) return Task.CompletedTask;
        SetOwned(ref _viewer, next);
        ChangeView(session.SessionId, next);
        NextViewer = null;
        PublishView();
        var scope = ViewScope;
        return RunSessionOperationAsync(R("operation.reveal"), async () =>
        {
            var update = await ReadSeatAsync(session, next, scope);
            if (update == null) return;
            SetMessage(MessageRef.Empty);
            PublishView(update);
        });
    }

    private async Task SubmitIntentCoreAsync(DecisionPresentation decision, MatchIntent intent)
    {
        if (Closing || InputBlocked || _viewer is not { } viewer || _session == null) return;
        if (Presentation?.Decision is not { } current || current.Token != decision.Token
            || Update?.Decision is not { } request || request.Token != decision.Token)
        {
            await RefreshDecisionAsync(viewer);
            return;
        }

        long? generation = await ValidateDraftCoreAsync(current.Token, intent);
        if (generation == null || generation != Interaction.Generation || Closing || InputBlocked) return;
        if (!Interaction.BeginSubmit(current.Token)) return;
        await SubmitCoreAsync(request, null, response: intent, typedResponse: true);
    }

    private Task SubmitCoreAsync(LocalDecision decision, PlayerAction? action, ActionId? offer = null, MatchIntent? response = null, bool typedResponse = false) => RunSessionOperationAsync(R("operation.apply"), async () =>
    {
        if (Closing || InputBlocked || _viewer is not { } viewer || _session == null) return;
        if (Update?.Decision?.Token != decision.Token)
        {
            await RefreshDecisionAsync(viewer);
            return;
        }
        ClearDecisionRefusalCore();
        if (MessageReference.Key != "empty") SetMessage(MessageRef.Empty);
        var session = _session;
        var scope = ViewScope;
        var submission = typedResponse ? await session.SubmitResponseResultAsync(decision.Token, response) : offer is { } id
            ? await session.SubmitOfferResultAsync(decision.Token, id)
            : await session.SubmitResultAsync(decision.Token, action!);
        if (!IsCurrent(session, scope)) return;
        LastOutcome = submission.Outcome;
        if (typedResponse) Interaction.Complete(decision.Token, submission.Outcome);
        if (submission.Outcome.Kind is OutcomeKind.Refused or OutcomeKind.StaleToken)
        {
            if (submission.Outcome.Kind == OutcomeKind.StaleToken) await RefreshDecisionAsync(viewer);
            else SetDecisionRefusal(submission.Outcome.Message);
            return;
        }
        if (!submission.Outcome.Succeeded) { await HandleOutcomeAsync(WithOperation(submission.Outcome, R("operation.apply")), scope); return; }
        _shownAt = 0; // the player's own move is shown at once, however soon after the last one
        if (_hotSeat)
        {
            SetOwned(ref _viewer, null);
            ChangeView(session.SessionId, null);
            PublishView();
        }
        await ReachDecisionAsync();
    });

    private async Task ConcedeCoreAsync()
    {
        if (!CanConcede || _viewer is not { } viewer || _session is not { } session) return;
        var scope = ViewScope;
        ClearDecisionRefusalCore();
        // At a shared table moves may still be waiting their turn on screen; they keep their pace, and the result follows them.
        bool caughtUp = _shared is not { HasNews: true } && _showing == null;
        _conceding = true;
        var conceded = await session.ConcedeResultAsync(viewer);
        if (!IsCurrent(session, scope)) return;
        _conceding = conceded.Outcome.Succeeded;
        LastOutcome = conceded.Outcome;
        if (!conceded.Outcome.Succeeded) { await HandleOutcomeAsync(WithOperation(conceded.Outcome, R("operation.concede")), scope); return; }
        if (caughtUp) _shownAt = 0;
        // A running command (the opponent's turn being shown, or a response being applied) advances into the finished match itself; otherwise show it now.
        if (!Busy) await RunCoreAsync(ReachDecisionAsync);
    }

    private async Task RefreshDecisionAsync(string viewer)
    {
        ClearDecisionRefusalCore();
        await ReachDecisionAsync();
        if (!Closing && !Faulted && _viewer == viewer)
            SetMessage(R(Update?.Decision != null ? "controller.stale.current" : "controller.stale"));
    }

    private void ClearDecisionRefusalCore()
    {
        if (DecisionRefusal != null) SetDecisionRefusal(null);
    }

    private void SetDecisionRefusal(MessageRef? message)
    {
        ExecutionContext.VerifyAccess();
        DecisionRefusal = message == null ? null : _textResolver.Resolve(message);
        DecisionRefusalMessage = message;
        NotifyCommandStateChanged();
    }

    private async Task CloseCoreAsync()
    {
        if (Closing) return;
        using var timing = Metrics?.Measure("client.shutdown") ?? default;
        Closing = true;
        _replacementAttempt = checked(_replacementAttempt + 1);
        Follow(null);
        ChangeView(default, null);
        _views.Dispose();
        NextViewer = null;
        if (!WaitForCloseForTest) _lifetime.Stop();
        try
        {
            PublishView();
            SetMessage(R("controller.closing"));
        }
        finally
        {
            if (WaitForCloseForTest && _command is { } command) await command.Task;
            var session = _session;
            SetOwned(ref _session, null);
            if (!WaitForCloseForTest)
            {
                CloseJoinResult = await _lifetime.StopAndJoinAsync(CloseJoinBudget);
                Metrics?.Record("client.shutdown_join_timeout", CloseJoinResult == SessionJoinResult.TimedOut ? CloseJoinBudget.TotalMilliseconds : 0,
                    MetricUnit.Milliseconds);
                if (CloseJoinResult == SessionJoinResult.TimedOut)
                    Trace.TraceWarning("Match shutdown join budget expired; unfinished work remains owned until cleanup completes.");
            }
            else await DisposeSessionAsync(session);
        }
    }

    private async Task ReplaceAsync(IMatchSession candidate, Ruleset rules, long seed, string firstSeatId, string? viewer, long attempt, ISharedSeat? shared = null)
    {
        SessionProgress progress;
        SeatUpdate? update = null;
        bool prepared = false;
        try
        {
            do
            {
                if (Closing || attempt != _replacementAttempt) return;
                var advanced = await AdvanceAsync(candidate);
                if (Closing || attempt != _replacementAttempt) return;
                if (!advanced.Outcome.Succeeded)
                {
                    LastOutcome = advanced.Outcome with { StateChange = StateChange.Unchanged, RetrySafe = false };
                    SetMessage(R("failure.prepare"));
                    return;
                }
                progress = advanced.Value!;
            }
            while (!IsBoundary(progress));
            if (!Closing && attempt == _replacementAttempt && viewer != null && (shared != null || progress.WaitingPlayerId == null || progress.WaitingPlayerId == viewer))
            {
                var read = await candidate.ReadResultAsync(viewer);
                if (Closing || attempt != _replacementAttempt) return;
                if (!read.Outcome.Succeeded) { LastOutcome = read.Outcome; SetMessage(R("failure.prepare")); return; }
                update = read.Value!;
                if (!ValidUpdate(update, candidate.SessionId, viewer)) return;
            }
            prepared = !Closing && attempt == _replacementAttempt;
        }
        finally
        {
            if (!prepared) _lifetime.Retire(candidate);
        }
        if (!prepared) return;

        ChangeView(candidate.SessionId, viewer);
        var previous = _session;
        _lifetime.Retire(previous);
        SetOwned(ref _session, candidate);
        Follow(shared);
        _shown = rules; _projector = new(cards, rules, culture);
        SetOwned(ref _status, progress.Status);
        Faulted = false;
        ResetOutcome();
        Seed = seed;
        SetOwned(ref _firstSeatId, firstSeatId);
        SetOwned(ref _viewer, viewer);
        SetOwned(ref _hotSeat, viewer == null);
        NextViewer = null;
        Update = null;
        _eventCursors.Clear();
        _histories.Clear();
        ClearDecisionRefusalCore();
        try
        {
            PublishProgress(progress, update);
        }
        finally { _lifetime.Retire(previous); }
        ShowNews();
    }

    private Task ReachDecisionAsync() => _shared == null ? ShowStepsAsync() : ShowSharedStepsAsync();

    private Task ShowStepsAsync() => RunSessionOperationAsync(R("operation.advance"), async () =>
    {
        var session = _session!;
        var scope = ViewScope;
        SetMessage(R("controller.advancing"));
        // With pacing, the viewer first sees the result of their own move, then each AI move at least AiPacing after the last.
        bool paced = AiPacing > TimeSpan.Zero && _viewer != null;
        // Another table's moves arrive whenever they are made, so the time of the last step outlives this call; and each is already an update of its own.
        bool shared = _shared != null;
        long shown = shared ? _shownAt : 0;
        if (paced && !shared && _viewer is { } self)
        {
            var current = await ReadSeatAsync(session, self, scope);
            if (!IsCurrent(session, scope)) return;
            if (current != null) { PublishView(current); shown = Stopwatch.GetTimestamp(); }
        }
        while (!Closing)
        {
            var advanced = await AdvanceAsync(session);
            if (!IsCurrent(session, scope)) return;
            if (!advanced.Outcome.Succeeded) { await HandleOutcomeAsync(WithOperation(advanced.Outcome, R("operation.advance")), scope); return; }
            var progress = advanced.Value!;
            // The match's status follows the engine at once, even when this advance has nothing newer to show: with pacing, a move that
            // ends the match (a concede, a winning attack) is already on screen from the read above, so the update below comes back empty
            // and the loop returns early. Concede and HasActiveMatch must still see the match as finished.
            SetOwned(ref _status, progress.Status);
            if (shared && progress.WaitingPlayerId is { } other && other != _viewer)
            {
                SetMessage(MessageRef.Empty); // every move is on screen, and the match waits for the other table (AwaitingOpponent)
                return;
            }
            var update = _viewer is { } viewer && (progress.WaitingPlayerId == null || progress.WaitingPlayerId == viewer)
                ? await ReadSeatAsync(session, viewer, scope) : null;
            if (!IsCurrent(session, scope)) return;
            // Answered since the step was taken (both players place at once): the answer's own update shows it.
            if (shared && !_conceding && progress.WaitingPlayerId != null && update is { Decision: null }) continue;
            // An advance that returns no waiting player applied an AI move, and one of a shared seat shows a move: hold it until the previous step has been on screen long enough.
            bool step = shared || progress.WaitingPlayerId == null;
            if (paced && step && shown != 0 && AiPacing - Stopwatch.GetElapsedTime(shown) is { Ticks: > 0 } remaining)
            {
                await Task.Delay(remaining);
                if (!IsCurrent(session, scope)) return;
            }
            if (_viewer != null && (progress.WaitingPlayerId == null || progress.WaitingPlayerId == _viewer) && update == null)
            {
                if (shared && !InputBlocked) SetMessage(MessageRef.Empty); // the decision on screen is still the current one
                return;
            }
            // The step is worked out while the cards of the last one still move, and published after them.
            if (paced && shown != 0 && ViewSeen is { } seen && await seen())
            {
                // They have just come to rest: a moment to see the board before the opponent's next ones move.
                if (step) await Task.Delay(AiPacing / 3);
                if (!IsCurrent(session, scope)) return;
            }
            PublishProgress(progress, update);
            shown = Stopwatch.GetTimestamp();
            if (shared) _shownAt = shown;
            if (ProjectionStale) return;
            if (IsBoundary(progress)) return;
        }
    });

    private async Task<SessionResult<SessionProgress>> AdvanceAsync(IMatchSession session)
    {
        long started = ProfileTiming == null ? 0 : Stopwatch.GetTimestamp();
        SetOwned(ref _advancing, session);
        try { return await (advance != null
            ? SessionResults.CaptureLegacyAsync(() => advance(session), SessionResults.Progress)
            : session.AdvanceResultAsync()); }
        finally
        {
            SetOwned(ref _advancing, null);
            ProfileTiming?.Invoke("host advance through UI continuation", Stopwatch.GetElapsedTime(started));
        }
    }

    private static bool IsBoundary(SessionProgress progress) =>
        progress.WaitingPlayerId != null || progress.Status == GameStatus.Finished;

    private void PublishProgress(SessionProgress progress, SeatUpdate? update)
    {
        if (progress.WaitingPlayerId is { } waiting && waiting != _viewer && _shared == null)
            ShowHandoff(waiting);
        else if (_viewer == null && progress.Status == GameStatus.Finished)
            ShowHandoff(_firstSeatId);
        else
        {
            if (Update?.Decision?.Token != update?.Decision?.Token) ClearDecisionRefusalCore();
            if (IsBoundary(progress)) SetMessage(MessageRef.Empty);
            PublishView(update);
        }
    }

    private async Task RunSessionOperationAsync(MessageRef operation, Func<Task> work)
    {
        var scope = ViewScope;
        try { await work(); }
        catch (Exception error)
        {
            Trace.TraceError("Match failed while {0}: {1}", operation, error);
            if (Closing || !_views.IsCurrent(scope)) return;
            var failure = await SessionResults.CaptureLegacyAsync<object>(() => Task.FromException<object>(error), _ => SessionResults.Success());
            await HandleOutcomeAsync(WithOperation(failure.Outcome, operation), scope);
        }
    }

    private static async Task DisposeSessionAsync(IMatchSession? session)
    {
        if (session == null) return;
        try { await session.DisposeAsync(); }
        catch (Exception error) { Trace.TraceError("Match cleanup failed: {0}", error); }
    }

    private void ShowHandoff(string viewer)
    {
        NextViewer = viewer;
        ClearDecisionRefusalCore();
        SetOwned(ref _viewer, null);
        ChangeView(_session!.SessionId, null);
        SetMessage(MessageRef.Empty);
        PublishView();
    }

    private void PublishView(SeatUpdate? candidate = null)
    {
        ExecutionContext.VerifyAccess();
        if (candidate == null)
        {
            Interaction.Publish(null);
            Presentation = null;
            ViewChanged?.Invoke();
            return;
        }
        var scope = ViewScope;
        if (Closing || !ValidUpdate(candidate, scope.SessionId, scope.ViewerId!) || candidate.Revision <= _publishedRevision) return;
        long started = ProfileTiming == null ? 0 : Stopwatch.GetTimestamp();
        MatchHistory history;
        BattlefieldPresentation next;
        try
        {
            // Build all mutable projection state in isolation; nothing below commits until the whole frame succeeds.
            using (Metrics?.Measure("presentation.event_projection") ?? default)
            {
                history = _histories.GetValueOrDefault(candidate.View.ViewerId!)?.Fork() ?? new MatchHistory(cards, Culture);
                history.Add(candidate, candidate.Revision);
            }
            using (Metrics?.Measure("presentation.projection") ?? default)
                next = ProjectForTest is { } project ? project(candidate, history.Snapshot(), scope.Generation)
                    : _projector.Project(candidate, history.Snapshot(), viewGeneration: scope.Generation);
            if (!_views.IsCurrent(scope) || Closing) return;
            if (next.Scope != scope || next.Revision != candidate.Revision || next.EventCursor != candidate.NextEventSequence
                || next.Token != candidate.Decision?.Token) throw new InvalidDataException("Projection metadata does not match its snapshot.");
            if (Presentation?.Decision is { } previous && previous.Token == next.Decision?.Token)
                next = next with { Decision = previous };
            if (Faulted) next = next with { Decision = null, Result = null, IsReadOnly = true, DisplayFailure = _readOnlyOutcome };
            // Reserve dictionary capacity before committing any semantic state.
            _histories.EnsureCapacity(_histories.Count + 1);
            _eventCursors.EnsureCapacity(_eventCursors.Count + 1);
        }
        catch (Exception error)
        {
            if (!_views.IsCurrent(scope) || Closing) return;
            var failure = SessionResults.Failure(OutcomeKind.InfrastructureFailure, "projection.failed",
                error is OutOfMemoryException ? FailureDomain.Infrastructure : FailureDomain.Projection,
                StateChange.Unchanged, candidate.Decision != null ? TokenValidity.Valid : TokenValidity.NotApplicable,
                error is not OutOfMemoryException, error is OutOfMemoryException ? "failure.resources" : "failure.projection");
            Trace.TraceError("Projection {0} failed: {1}", failure.CorrelationId, error);
            StaleDisplay(failure);
            return;
        }
        if (!_views.IsCurrent(scope) || Closing) return;
        _histories[candidate.View.ViewerId!] = history;
        _eventCursors[candidate.View.ViewerId!] = candidate.NextEventSequence;
        Update = candidate;
        Presentation = next;
        Interaction.Publish(next.Decision);
        SetOwned(ref _projectedDecision, candidate.Decision);
        _publishedRevision = candidate.Revision;
        bool wasStale = ProjectionStale;
        ProjectionStale = false;
        ProfileTiming?.Invoke("view projection", Stopwatch.GetElapsedTime(started));
        ViewChanged?.Invoke();
        if (wasStale)
        {
            LastOutcome = _readOnlyOutcome ?? SessionResults.Success();
            SetMessage(LastOutcome.Message ?? MessageRef.Empty);
        }
    }

    private bool IsCurrent(IMatchSession session, ViewScope scope) => !Closing
        && _session?.SessionId == session.SessionId && _views.IsCurrent(scope);

    private void ChangeView(SessionId sessionId, string? viewer)
    {
        ExecutionContext.VerifyAccess();
        _views.Advance(sessionId, viewer);
        Interaction.Publish(null);
        _publishedRevision = -1;
        Update = null;
        Presentation = null;
        _projectedDecision = null;
    }

    private async Task<SeatUpdate?> ReadSeatAsync(IMatchSession session, string viewer, ViewScope scope)
    {
        var read = await session.ReadResultAsync(viewer, _eventCursors.GetValueOrDefault(viewer));
        if (!IsCurrent(session, scope)) return null;
        if (!read.Outcome.Succeeded) { await HandleOutcomeAsync(read.Outcome, scope); return null; }
        var update = read.Value!;
        if (!IsCurrent(session, scope) || !ValidUpdate(update, session.SessionId, viewer)
            || update.Revision <= _publishedRevision || update.NextEventSequence < _eventCursors.GetValueOrDefault(viewer)) return null;
        return update;
    }

    private static bool ValidUpdate(SeatUpdate update, SessionId session, string viewer) =>
        update.SessionId == session && update.View.ViewerId == viewer && update.Revision >= 0 && update.NextEventSequence >= 0
        && (update.Decision == null || update.Decision.Token.SessionId == session && update.Decision.Token.ViewerId == viewer
            && update.Decision.Token.DecisionId > 0);

    private void SetMessage(MessageRef message)
    {
        ExecutionContext.VerifyAccess();
        string text = _textResolver.Resolve(message);
        MessageReference = message;
        Message = text;
        NotifyCommandStateChanged();
    }

    private LocalSeat Seat(DeckList deck, string id, SeatController controller)
    {
        List<DeckListEntry> resolved;
        try { resolved = deck.Resolve(cards); }
        catch (InvalidOperationException error)
        {
            var message = R("deck.invalid", TextArg("deck", deck.DisplayName), TextArg("reason", error.Message));
            throw WithMessage(new InvalidDataException(_textResolver.Resolve(message), error), message);
        }
        return new(new PlayerSetup(id, deck.EnergyTypes, resolved), controller);
    }

    private static string ReplayViewer(LocalMatchFile file, RecordedGame recording)
    {
        int humanIndex = Array.IndexOf(file.Controllers, SeatController.Human);
        return recording.Players![Math.Max(0, humanIndex)].PlayerId;
    }
}
