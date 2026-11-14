using System.Diagnostics;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client;

internal sealed class MatchController(CardDatabase cards, Ruleset ruleset, Func<long> nextSeed,
    Func<IMatchSession, Task<SessionProgress>>? advance = null, Ruleset? previousRuleset = null)
{
    private const string FirstPlayer = "Player 1";
    private const string SecondPlayer = "Player 2";

    private readonly Dictionary<string, int> _eventCursors = new();
    private readonly Dictionary<string, MatchHistory> _histories = new();
    private readonly BattlefieldProjector _projector = new(cards, ruleset.Board.BenchSize, ruleset.Board.EffectiveToolsPerPokemon);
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
    public event Action? CommandStateChanged;

    public SeatUpdate? Update { get; private set; }
    public BattlefieldPresentation? Presentation { get; private set; }
    public string? NextViewer { get; private set; }
    public long Seed { get; private set; }
    public bool Busy => _command != null;
    public bool Closing { get; private set; }
    public bool Faulted { get; private set; }
    public bool CanSave => _session != null && !Faulted;
    public bool IsAiThinking => !Closing && _advancing?.IsAiThinking == true;
    public bool HasActiveMatch => CanSave && _status != GameStatus.Finished;
    public string Message { get; private set; } = "Choose a play mode and two decks.";
    public string? DecisionRefusal { get; private set; }

    public async Task RunAsync(Func<Task> command)
    {
        if (Busy || Closing) return;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _command = completion;
        try
        {
            CommandStateChanged?.Invoke();
            await command();
        }
        catch (Exception error)
        {
            Trace.TraceWarning("Match command failed: {0}", error);
            if (!Closing) SetMessage(error.Message);
        }
        finally
        {
            _command = null;
            completion.SetResult();
            CommandStateChanged?.Invoke();
        }
    }

    public async Task StartAsync(DeckList first, DeckList second, SeatController opponent)
    {
        long seed = nextSeed();
        SetMessage("Preparing new match…");
        try
        {
            var candidate = await Task.Run(() => LocalGameSession.Start(ruleset, cards, $"local-{seed}", seed,
                Seat(first, FirstPlayer, SeatController.Human), Seat(second, SecondPlayer, opponent)));
            await ReplaceAsync(candidate, seed, FirstPlayer, opponent == SeatController.Human ? null : FirstPlayer);
        }
        catch (Exception error)
        {
            throw new InvalidOperationException($"Could not start a match with '{first.DisplayName}' and '{second.DisplayName}'. "
                + error.Message, error);
        }
    }

    public async Task SaveAsync(string path)
    {
        if (_session is not { } session || Faulted) return;
        SetMessage("Saving match…");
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
            throw new IOException($"Could not save '{Path.GetFileName(path)}'. Choose a writable location and try again.", error);
        }
        SetMessage("Match saved.");
    }

    public async Task RestoreAsync(string path)
    {
        SetMessage("Checking match file…");
        var (restored, recording, viewer) = await ReadMatchAsync(path, file =>
        {
            var session = LocalGameSession.Restore(RulesFor(file.ReadRecording()), cards, file, out var recorded);
            bool hotSeat = file.Controllers.All(controller => controller == SeatController.Human);
            return (session, recorded, hotSeat ? null : ReplayViewer(file, recorded));
        });
        try { await ReplaceAsync(restored, recording.Seed, recording.Players![0].PlayerId, viewer); }
        catch (Exception error)
        {
            throw MatchFileError(path, "Could not prepare the next decision. Try another save or start a new match.", error);
        }
        if (!Closing) SetMessage("Match resumed.");
    }

    public async Task<(RecordedGame Recording, string Viewer)> ReadReplayAsync(string path)
    {
        SetMessage("Verifying recording…");
        var result = await ReadMatchAsync(path, file =>
        {
            var recording = file.ReadRecording();
            LocalMatchReplay.Verify(recording, RulesFor(recording), cards);
            return (recording, ReplayViewer(file, recording));
        });
        if (!Closing) SetMessage("");
        return result;
    }

    public async Task<(RecordedGame Recording, string Viewer)?> ReadFinishedMatchAsync()
    {
        if (_session is not { } session || _status != GameStatus.Finished || Closing || Faulted) return null;
        SetMessage("Preparing replay…");
        var (file, recording) = await Task.Run(async () =>
        {
            var captured = await session.CaptureAsync();
            return (captured, captured.ReadRecording());
        });
        if (Closing) return null;
        SetMessage("");
        return (recording, _viewer ?? ReplayViewer(file, recording));
    }

    public Ruleset RulesFor(RecordedGame recording) =>
        previousRuleset is { } previous && recording.Compatibility.RulesetId == previous.RulesetId ? previous : ruleset;

    private static async Task<T> ReadMatchAsync<T>(string path, Func<LocalMatchFile, T> validate)
    {
        try
        {
            var file = await LocalMatchFile.ReadAsync(path);
            return await Task.Run(() => validate(file));
        }
        catch (SaveIncompatibleException error)
        {
            throw MatchFileError(path, "Use the engine, rules, and card data that recorded this match. "
                + string.Join(". ", error.Differences), error);
        }
        catch (ReplayDivergedException error)
        {
            throw MatchFileError(path, $"The recording diverged after {error.ActionIndex} verified actions. "
                + "Try another copy of the match file.", error);
        }
        catch (InvalidDataException error)
        {
            throw MatchFileError(path, error.InnerException is System.Text.Json.JsonException
                ? "The match file or recording has invalid JSON or fields. Try another copy of the file."
                : error.Message, error);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw MatchFileError(path, "Check that the file exists and can be read, then try again.", error);
        }
        catch (Exception error)
        {
            throw MatchFileError(path, "The match could not be reconstructed. Try another copy of the file.", error);
        }
    }

    private static InvalidDataException MatchFileError(string path, string message, Exception error)
    {
        Trace.TraceWarning("Could not open {0}: {1}", path, error);
        return new InvalidDataException($"Could not open '{Path.GetFileName(path)}'. {message}", error);
    }

    public Task RevealAsync() => RunSessionOperationAsync("revealing the next seat", async () =>
    {
        if (Faulted || NextViewer is not { } next) return;
        var update = await ReadSeatAsync(next);
        if (Closing) return;
        Update = update;
        _viewer = next;
        NextViewer = null;
        SetMessage("");
        PublishView();
    });

    public async Task SubmitIntentAsync(DecisionPresentation decision, MatchIntent intent)
    {
        if (Closing || Faulted || _viewer is not { } viewer || _session == null) return;
        if (!ReferenceEquals(Presentation?.Decision, decision) || Update?.Decision is not { } request)
        {
            await RefreshDecisionAsync(viewer);
            return;
        }

        PlayerAction? action = intent switch
        {
            SelectActionIntent selection when decision.Actions.Any(action => action.Index == selection.Index) =>
                request.Request.Legal[selection.Index],
            AttachToolIntent tool when decision.Actions.Any(action => action.Index == tool.Index && action.ToolTargets.Contains(tool.TargetCardId))
                && request.Request.Legal[tool.Index] is PlayTrainerAction trainer =>
                trainer with { Choice = new ChoiceData { TargetInstanceId = tool.TargetCardId } },
            PlaceOpeningIntent placement when decision.Opening != null =>
                new SetupPlacementAction(viewer, placement.ActiveId, placement.BenchIds),
            AnswerChoiceIntent answer when decision.Choice != null => new SubmitChoiceAction(viewer, answer.Response),
            _ => null,
        };
        if (action != null) await SubmitAsync(request, action);
    }

    public Task SubmitAsync(LocalDecision decision, PlayerAction action) => RunSessionOperationAsync("applying a response", async () =>
    {
        if (Closing || Faulted || _viewer is not { } viewer || _session == null) return;
        if (!ReferenceEquals(Update?.Decision, decision))
        {
            await RefreshDecisionAsync(viewer);
            return;
        }
        ClearDecisionRefusal();
        if (Message.Length != 0) SetMessage("");
        var refusal = await _session.SubmitDecisionAsync(viewer, decision.Id, action);
        if (Closing) return;
        if (refusal != null)
        {
            if (refusal.IsStale) await RefreshDecisionAsync(viewer);
            else SetDecisionRefusal(refusal.Message);
            return;
        }
        Update = _hotSeat ? null : Update with { Decision = null };
        PublishView();
        await ReachDecisionAsync();
    });

    private async Task RefreshDecisionAsync(string viewer)
    {
        ClearDecisionRefusal();
        await ReachDecisionAsync();
        if (!Closing && !Faulted && _viewer == viewer)
            SetMessage(Update?.Decision != null
                ? "This decision is no longer available. Use the current decision."
                : "This decision is no longer available.");
    }

    public void ClearDecisionRefusal()
    {
        if (DecisionRefusal != null) SetDecisionRefusal(null);
    }

    private void SetDecisionRefusal(string? message)
    {
        DecisionRefusal = message;
        CommandStateChanged?.Invoke();
    }

    public async Task CloseAsync()
    {
        Closing = true;
        SetMessage("Closing match…");
        if (_command is { } command) await command.Task;
        var session = _session;
        _session = null;
        await DisposeSessionAsync(session);
    }

    private async Task ReplaceAsync(IMatchSession candidate, long seed, string firstSeatId, string? viewer)
    {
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

        var previous = _session;
        _session = candidate;
        _status = progress.Status;
        Faulted = false;
        Seed = seed;
        _firstSeatId = firstSeatId;
        _viewer = viewer;
        _hotSeat = viewer == null;
        NextViewer = null;
        Update = null;
        _eventCursors.Clear();
        _histories.Clear();
        ClearDecisionRefusal();
        try
        {
            if (update != null) AddSeatUpdate(viewer!, update);
            PublishProgress(progress, update);
        }
        finally { await DisposeSessionAsync(previous); }
    }

    private Task ReachDecisionAsync() => RunSessionOperationAsync("advancing the match or running an AI decision", async () =>
    {
        var session = _session!;
        SetMessage("Advancing match…");
        while (!Closing)
        {
            var progress = await AdvanceAsync(session);
            if (Closing) return;
            var update = _viewer is { } viewer && (progress.WaitingPlayerId == null || progress.WaitingPlayerId == viewer)
                ? await ReadSeatAsync(viewer) : null;
            if (Closing) return;
            _status = progress.Status;
            PublishProgress(progress, update);
            if (IsBoundary(progress)) return;
        }
    });

    private async Task<SessionProgress> AdvanceAsync(IMatchSession session)
    {
        long started = Stopwatch.GetTimestamp();
        _advancing = session;
        try { return await (advance?.Invoke(session) ?? session.AdvanceAsync()); }
        finally
        {
            _advancing = null;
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
            if (!ReferenceEquals(Update?.Decision, update?.Decision)) ClearDecisionRefusal();
            Update = update;
            if (IsBoundary(progress)) SetMessage("");
            PublishView();
        }
    }

    private async Task RunSessionOperationAsync(string operation, Func<Task> work)
    {
        try { await work(); }
        catch (Exception error)
        {
            Trace.TraceError("Match failed while {0}: {1}", operation, error);
            if (Closing) return;
            Faulted = true;
            ClearDecisionRefusal();
            NextViewer = null;
            if (Update != null) Update = Update with { Decision = null };
            SetMessage($"The match stopped while {operation}. Start a new match or resume a saved match.");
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
        ClearDecisionRefusal();
        _viewer = null;
        Update = null;
        SetMessage("");
        PublishView();
    }

    private void PublishView()
    {
        long started = Stopwatch.GetTimestamp();
        var previous = Presentation?.Decision;
        Presentation = Update is { } update
            ? _projector.Project(update, _histories.GetValueOrDefault(update.View.ViewerId!)?.Snapshot())
            : null;
        if (previous != null && Presentation is { Decision: not null } && ReferenceEquals(_projectedDecision, Update?.Decision))
            Presentation = Presentation with { Decision = previous };
        _projectedDecision = Update?.Decision;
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
        _eventCursors[viewer] = update.NextEventSequence;
        if (!_histories.TryGetValue(viewer, out var history))
            _histories[viewer] = history = new MatchHistory(cards);
        history.Add(update);
    }

    private void SetMessage(string message)
    {
        Message = message;
        CommandStateChanged?.Invoke();
    }

    private LocalSeat Seat(DeckList deck, string id, SeatController controller) =>
        new(new PlayerSetup(id, deck.EnergyTypes, deck.Resolve(cards)), controller);

    private static string ReplayViewer(LocalMatchFile file, RecordedGame recording)
    {
        int humanIndex = Array.IndexOf(file.Controllers, SeatController.Human);
        return recording.Players![Math.Max(0, humanIndex)].PlayerId;
    }
}
