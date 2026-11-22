using System.Diagnostics;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.App;

public sealed partial class MatchController(CardDatabase cards, Ruleset ruleset, Func<long> nextSeed,
    Func<IMatchSession, Task<SessionProgress>>? advance = null, Ruleset? previousRuleset = null, System.Globalization.CultureInfo? culture = null)
{
    private const string FirstPlayer = "Player 1";
    private const string SecondPlayer = "Player 2";
    private static readonly MessageRef BusyCommandMessage = R("controller.busy");
    private MessageRef? _messageBeforeBusy;
    private long _publicationRevision;

    private readonly Dictionary<string, int> _eventCursors = new();
    private readonly Dictionary<string, MatchHistory> _histories = new();
    private readonly BattlefieldProjector _projector = new(cards, ruleset.Board.BenchSize, ruleset.Board.EffectiveToolsPerPokemon, culture);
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
    public OperationMetrics? Metrics { get; internal set; }
    internal Func<IMatchSession, IMatchSession>? SessionTransformForSpike { get; set; }
    internal bool DetachCloseForSpike { get; set; }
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
    public bool Closing { get => _closing; private set => SetOwned(ref _closing, value); }
    public bool Faulted { get => _faulted; private set => SetOwned(ref _faulted, value); }
    public bool CanSave => _session != null && !Faulted;
    public bool IsAiThinking => !Closing && _advancing?.IsAiThinking == true;
    public bool HasActiveMatch => CanSave && _status != GameStatus.Finished;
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
            if (!Closing) SetMessage(FailureMessage(error));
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

    private async Task StartCoreAsync(DeckList first, DeckList second, SeatController opponent)
    {
        long seed = nextSeed();
        SetMessage(R("controller.preparing"));
        try
        {
            var candidate = await Task.Run(() => LocalGameSession.Start(ruleset, cards, $"local-{seed}", seed,
                Seat(first, FirstPlayer, SeatController.Human), Seat(second, SecondPlayer, opponent)));
            await ReplaceAsync(candidate, seed, FirstPlayer, opponent == SeatController.Human ? null : FirstPlayer);
        }
        catch (Exception error)
        {
            var message = R("controller.start.failed", TextArg("first", first.DisplayName), TextArg("second", second.DisplayName), TextArg("error", error.Message));
            throw WithMessage(new InvalidOperationException(_textResolver.Resolve(message), error), message);
        }
    }

    private async Task SaveCoreAsync(string path)
    {
        if (_session is not { } session || Faulted) return;
        SetMessage(R("controller.saving"));
        try
        {
            await Task.Run(async () =>
            {
                var file = await session.CaptureAsync();
                await file.WriteAsync(path);
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            var message = R("controller.save.failed", TextArg("file", Path.GetFileName(path)));
            throw WithMessage(new IOException(_textResolver.Resolve(message), error), message);
        }
        SetMessage(R("controller.saved"));
    }

    private async Task RestoreCoreAsync(string path)
    {
        SetMessage(R("controller.checking"));
        var (restored, recording, viewer) = await ReadMatchAsync(path, file =>
        {
            var session = LocalGameSession.Restore(RulesFor(file.ReadRecording()), cards, file, out var recorded);
            bool hotSeat = file.Controllers.All(controller => controller == SeatController.Human);
            return (session, recorded, hotSeat ? null : ReplayViewer(file, recorded));
        });
        try { await ReplaceAsync(restored, recording.Seed, recording.Players![0].PlayerId, viewer); }
        catch (Exception error)
        {
            throw MatchFileError(path, R("file.prepare.failed"), error);
        }
        if (!Closing) SetMessage(R("controller.resumed"));
    }

    private async Task<(RecordedGame Recording, string Viewer)> ReadReplayCoreAsync(string path)
    {
        SetMessage(R("controller.verifying"));
        var result = await ReadMatchAsync(path, file =>
        {
            var recording = file.ReadRecording();
            LocalMatchReplay.Verify(recording, RulesFor(recording), cards);
            return (recording, ReplayViewer(file, recording));
        });
        if (!Closing) SetMessage(MessageRef.Empty);
        return result;
    }

    private async Task<(RecordedGame Recording, string Viewer)?> ReadFinishedMatchCoreAsync()
    {
        if (_session is not { } session || _status != GameStatus.Finished || Closing || Faulted) return null;
        SetMessage(R("controller.replay"));
        var (file, recording) = await Task.Run(async () =>
        {
            var captured = await session.CaptureAsync();
            return (captured, captured.ReadRecording());
        });
        if (Closing) return null;
        SetMessage(MessageRef.Empty);
        return (recording, _viewer ?? ReplayViewer(file, recording));
    }

    public Ruleset RulesFor(RecordedGame recording) =>
        previousRuleset is { } previous && recording.Compatibility.RulesetId == previous.RulesetId ? previous : ruleset;

    private async Task<T> ReadMatchAsync<T>(string path, Func<LocalMatchFile, T> validate)
    {
        try
        {
            var file = await LocalMatchFile.ReadAsync(path);
            return await Task.Run(() => validate(file));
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
        return WithMessage(new InvalidDataException(_textResolver.Resolve(reference), error), reference);
    }

    private Task RevealCoreAsync() => RunSessionOperationAsync(R("operation.reveal"), async () =>
    {
        if (Faulted || NextViewer is not { } next) return;
        var update = await ReadSeatAsync(next);
        if (Closing) return;
        Update = update;
        SetOwned(ref _viewer, next);
        NextViewer = null;
        SetMessage(MessageRef.Empty);
        PublishView();
    });

    private async Task SubmitIntentCoreAsync(DecisionPresentation decision, MatchIntent intent)
    {
        if (Closing || Faulted || _viewer is not { } viewer || _session == null) return;
        if (Presentation?.Decision is not { } current || current.Token != decision.Token
            || Update?.Decision is not { } request || request.Token != decision.Token)
        {
            await RefreshDecisionAsync(viewer);
            return;
        }

        decision = current;
        PlayerAction? action = intent switch
        {
            SelectActionIntent selection when decision.Actions.Any(action => action.Index == selection.Index) =>
                request.Request.Legal[selection.Index],
            AttachToolIntent tool when decision.Actions.Any(action => action.Index == tool.Index && action.ToolTargets.Contains(tool.TargetCardId))
                && request.Request.Legal[tool.Index] is PlayTrainerAction trainer =>
                trainer with { Choice = new ChoiceData { TargetInstanceId = tool.TargetCardId } },
            PlaceOpeningIntent placement when decision.Opening != null =>
                new SetupPlacementAction(viewer, placement.ActiveId, placement.BenchIds),
            AnswerChoiceIntent answer when decision.Choice != null => new SubmitChoiceAction(viewer, PresentationAdapter.ToEngine(answer.Response)),
            _ => null,
        };
        if (action != null) await SubmitAsync(request, action);
    }

    private Task SubmitCoreAsync(LocalDecision decision, PlayerAction action) => RunSessionOperationAsync(R("operation.apply"), async () =>
    {
        if (Closing || Faulted || _viewer is not { } viewer || _session == null) return;
        if (Update?.Decision?.Token != decision.Token)
        {
            await RefreshDecisionAsync(viewer);
            return;
        }
        ClearDecisionRefusalCore();
        if (MessageReference.Key != "empty") SetMessage(MessageRef.Empty);
        var refusal = await _session.SubmitDecisionAsync(decision.Token, action);
        if (Closing) return;
        if (refusal != null)
        {
            if (refusal.IsStale) await RefreshDecisionAsync(viewer);
            else SetDecisionRefusal(refusal.MessageReference ?? Fallback(refusal.Message));
            return;
        }
        Update = _hotSeat ? null : Update with { Decision = null };
        PublishView();
        await ReachDecisionAsync();
    });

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
        using var timing = Metrics?.Measure("client.shutdown") ?? default;
        Closing = true;
        SetMessage(R("controller.closing"));
        if (!(DetachCloseForSpike && _session is DetachedMatchSession) && _command is { } command) await command.Task;
        var session = _session;
        SetOwned(ref _session, null);
        if (DetachCloseForSpike && session is DetachedMatchSession detached) _ = detached.Retire();
        else await DisposeSessionAsync(session);
    }

    private async Task ReplaceAsync(IMatchSession candidate, long seed, string firstSeatId, string? viewer)
    {
        if (candidate is LocalGameSession local) local.Metrics = Metrics;
        if (SessionTransformForSpike is { } transform) candidate = transform(candidate);
        SessionProgress progress;
        SeatUpdate? update = null;
        bool prepared = false;
        try
        {
            do
            {
                if (Closing) return;
                progress = await AdvanceAsync(candidate);
            }
            while (!IsBoundary(progress));
            if (!Closing && viewer != null && (progress.WaitingPlayerId == null || progress.WaitingPlayerId == viewer))
                update = await candidate.ReadSeatAsync(viewer);
            prepared = !Closing;
        }
        finally
        {
            if (!prepared) await DisposeSessionAsync(candidate);
        }
        if (!prepared) return;

        SetOwned(ref _publicationRevision, 0);
        var previous = _session;
        SetOwned(ref _session, candidate);
        SetOwned(ref _status, progress.Status);
        Faulted = false;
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
            if (update != null) AddSeatUpdate(viewer!, update);
            PublishProgress(progress, update);
        }
        finally { await DisposeSessionAsync(previous); }
    }

    private Task ReachDecisionAsync() => RunSessionOperationAsync(R("operation.advance"), async () =>
    {
        var session = _session!;
        SetMessage(R("controller.advancing"));
        while (!Closing)
        {
            var progress = await AdvanceAsync(session);
            if (Closing) return;
            var update = _viewer is { } viewer && (progress.WaitingPlayerId == null || progress.WaitingPlayerId == viewer)
                ? await ReadSeatAsync(viewer) : null;
            if (Closing) return;
            SetOwned(ref _status, progress.Status);
            PublishProgress(progress, update);
            if (IsBoundary(progress)) return;
        }
    });

    private async Task<SessionProgress> AdvanceAsync(IMatchSession session)
    {
        long started = ProfileTiming == null ? 0 : Stopwatch.GetTimestamp();
        SetOwned(ref _advancing, session);
        try { return await (advance?.Invoke(session) ?? session.AdvanceAsync()); }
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
        if (progress.WaitingPlayerId is { } waiting && waiting != _viewer)
            ShowHandoff(waiting);
        else if (_viewer == null && progress.Status == GameStatus.Finished)
            ShowHandoff(_firstSeatId);
        else
        {
            if (Update?.Decision?.Token != update?.Decision?.Token) ClearDecisionRefusalCore();
            Update = update;
            if (IsBoundary(progress)) SetMessage(MessageRef.Empty);
            PublishView();
        }
    }

    private async Task RunSessionOperationAsync(MessageRef operation, Func<Task> work)
    {
        try { await work(); }
        catch (Exception error)
        {
            Trace.TraceError("Match failed while {0}: {1}", operation, error);
            if (Closing) return;
            Faulted = true;
            ClearDecisionRefusalCore();
            NextViewer = null;
            if (Update != null) Update = Update with { Decision = null };
            SetMessage(R("controller.stopped", new NestedMessageArgument("operation", operation)));
            PublishView();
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
        Update = null;
        SetMessage(MessageRef.Empty);
        PublishView();
    }

    private void PublishView()
    {
        ExecutionContext.VerifyAccess();
        SetOwned(ref _publicationRevision, _publicationRevision + 1);
        long started = ProfileTiming == null ? 0 : Stopwatch.GetTimestamp();
        var previous = Presentation?.Decision;
        using (Metrics?.Measure("presentation.projection") ?? default)
            Presentation = Update is { } update
                ? _projector.Project(update, _histories.GetValueOrDefault(update.View.ViewerId!)?.Snapshot(), _publicationRevision)
                : null;
        if (previous != null && Presentation is { Decision: not null } && _projectedDecision?.Token == Update?.Decision?.Token)
            Presentation = Presentation with { Decision = previous };
        SetOwned(ref _projectedDecision, Update?.Decision);
        ProfileTiming?.Invoke("view projection", Stopwatch.GetElapsedTime(started));
        ViewChanged?.Invoke();
    }

    private async Task<SeatUpdate> ReadSeatAsync(string viewer)
    {
        var update = await _session!.ReadSeatAsync(viewer, _eventCursors.GetValueOrDefault(viewer));
        if (!Closing) AddSeatUpdate(viewer, update);
        return update;
    }

    private void AddSeatUpdate(string viewer, SeatUpdate update)
    {
        ExecutionContext.VerifyAccess();
        using var timing = Metrics?.Measure("presentation.event_projection") ?? default;
        _eventCursors[viewer] = update.NextEventSequence;
        if (!_histories.TryGetValue(viewer, out var history))
            _histories[viewer] = history = new MatchHistory(cards, Culture);
        history.Add(update, _publicationRevision + 1);
    }

    private void SetMessage(MessageRef message)
    {
        ExecutionContext.VerifyAccess();
        string text = _textResolver.Resolve(message);
        MessageReference = message;
        Message = text;
        NotifyCommandStateChanged();
    }

    private LocalSeat Seat(DeckList deck, string id, SeatController controller) =>
        new(new PlayerSetup(id, deck.EnergyTypes, deck.Resolve(cards)), controller);

    private static string ReplayViewer(LocalMatchFile file, RecordedGame recording)
    {
        int humanIndex = Array.IndexOf(file.Controllers, SeatController.Human);
        return recording.Players![Math.Max(0, humanIndex)].PlayerId;
    }
}
