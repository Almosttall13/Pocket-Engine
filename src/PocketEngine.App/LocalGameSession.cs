using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;
using PocketEngine.App.Presentation;

namespace PocketEngine.App;

public enum SeatController { Human, Heuristic, Mcts }

public sealed record LocalSeat(PlayerSetup Setup, SeatController Controller);

public sealed record OpeningPlacement(IReadOnlyList<CardView> Candidates, int BenchLimit);

public sealed record LocalDecision(DecisionToken Token, DecisionRequest Request, OpeningPlacement? Opening = null)
{
    public long Id => Token.DecisionId;
}

/// <summary>A rejected submission. A stale request requires a fresh decision from the session.</summary>
public sealed record DecisionRefusal(string Message, bool IsStale = false)
{
    public MessageRef? MessageReference { get; init; }
    internal static DecisionRefusal FromMessage(string key, bool stale = false)
    {
        var message = MessageRef.Create(key);
        return new(new EnglishTextResolver(System.Globalization.CultureInfo.InvariantCulture).Resolve(message), stale) { MessageReference = message };
    }
}

/// <summary>Public match progress. Use the waiting player's ID to route a human decision before reading either seat's view.</summary>
public sealed record SessionProgress(GameStatus Status, string? WaitingPlayerId);

/// <summary>A seat's snapshot and events starting at the caller's cursor. Decision is present only for the human being asked.</summary>
public sealed record SeatUpdate(GameView View, IReadOnlyList<GameEvent> Events, int NextEventSequence, LocalDecision? Decision)
{
    public SessionId SessionId { get; init; }
    public long Revision { get; init; }
}

/// <summary>Owns one local match. Callers read updates between steps and answer only through the waiting human seat.</summary>
public sealed partial class LocalGameSession : IMatchSession
{
    private readonly RulesEngine _engine;
    private readonly EventBus _events;
    private readonly GameDriver _driver;
    private readonly int _benchLimit;
    private readonly SeatController[] _controllers;
    private readonly MctsOptions? _searchOptions;
    private readonly HashSet<string> _seatIds;
    private readonly List<Determinizer> _determinizers = new();
    private readonly SemaphoreSlim _commands = new(1);
    private readonly CancellationTokenSource _closing = new();
    private TaskCompletionSource<(ExternalAgent, DecisionRequest)>? _requestSignal;
    private Task? _step;
    private (ExternalAgent Agent, LocalDecision Decision)? _waiting;
    private long _requestId;
    private long _revision = 1;
    private volatile bool _disposed;
    private volatile bool _aiThinking;

    public bool IsAiThinking => _aiThinking;
    public SessionId SessionId { get; } = SessionIdentity.Create();
    public OperationMetrics? Metrics { get; set; }

    private ValueTask EnterCommandAsync() => Metrics?.Enabled == true
        ? EnterTimedCommandAsync() : new ValueTask(_commands.WaitAsync());

    private async ValueTask EnterTimedCommandAsync()
    {
        using var timing = Metrics?.Measure("session.queue_wait") ?? default;
        await _commands.WaitAsync().ConfigureAwait(false);
    }

    public LocalGameSession(Ruleset ruleset, CardDatabase cards, string gameId, long seed,
        LocalSeat first, LocalSeat second, MctsOptions? searchOptions = null)
        : this(ruleset, cards, seed, [first, second], searchOptions, new EventBus(), gameId)
    {
    }

    /// <summary>Starts a local match with search randomness seeded from the match seed.</summary>
    public static IMatchSession Start(Ruleset ruleset, CardDatabase cards, string gameId, long seed, LocalSeat first, LocalSeat second) =>
        new LocalGameSession(ruleset, cards, gameId, seed, first, second, new MctsOptions { Seed = seed });

    private LocalGameSession(Ruleset ruleset, CardDatabase cards, long seed, LocalSeat[] seats,
        MctsOptions? searchOptions, EventBus events, string? gameId, RulesEngine? restored = null)
    {
        _events = events;
        _seatIds = seats.Select(seat => seat.Setup.PlayerId).ToHashSet(StringComparer.Ordinal);
        _benchLimit = ruleset.Board.BenchSize;
        _controllers = seats.Select(seat => seat.Controller).ToArray();
        _searchOptions = searchOptions;
        _engine = restored ?? new RulesEngine(ruleset, cards, _events, new Rng(seed)) { RecordActions = true };
        var agentRng = GameDriver.AgentRng(seed);
        var agents = seats.Select<LocalSeat, IAsyncAgent>(seat => seat.Controller switch
        {
            SeatController.Human => CreateHumanAgent(seat.Setup.PlayerId),
            SeatController.Heuristic => new ObservedAi(this, new HeuristicAgent(seat.Setup.PlayerId, cards, agentRng).AsAsync()),
            SeatController.Mcts => ObserveSearch(CreateSearchAgent(seat.Setup.PlayerId, cards, searchOptions, restored != null)),
            _ => throw new ArgumentOutOfRangeException(nameof(seat.Controller)),
        }).ToArray();
        if (restored == null) _engine.StartGame(gameId!, seats.Select(seat => seat.Setup).ToList(), seed);
        _driver = GameDriver.WithAsyncAgents(_engine, agents);
        _driver.Submission = ApplySubmission;
        var origin = _engine.ExportRecording();
        _journal = new SubmissionJournal(origin);
        _journalControllers = seats.ToDictionary(seat => seat.Setup.PlayerId, seat => seat.Controller, StringComparer.Ordinal);
    }

    private MctsAgent CreateSearchAgent(string playerId, CardDatabase cards, MctsOptions? options, bool includeHistory)
    {
        var determinizer = new Determinizer(_engine, playerId, includeHistory);
        _determinizers.Add(determinizer);
        return new MctsAgent(playerId, cards, determinizer, options);
    }

    private IAsyncAgent ObserveSearch(MctsAgent agent) => new ObservedAi(this, agent.AsAsync(), () => agent.Metrics = Metrics);

    /// <summary>Rebuilds the recorded state and its event log before creating a fresh set of agents.</summary>
    public static LocalGameSession Restore(Ruleset ruleset, CardDatabase cards, LocalMatchFile file) =>
        Restore(ruleset, cards, file, out _);

    /// <summary>Restores the match and returns the validated recording used to rebuild it.</summary>
    public static LocalGameSession Restore(Ruleset ruleset, CardDatabase cards, LocalMatchFile file, out RecordedGame recording)
    {
        recording = file.ReadRecording();
        var seats = recording.Players!.Select((setup, index) => new LocalSeat(setup, file.Controllers[index])).ToArray();
        var events = new EventBus();
        var engine = GameReplay.Begin(recording, ruleset, cards, events: events, recordActions: true).Finish();
        return new LocalGameSession(ruleset, cards, recording.Seed, seats, file.SearchOptions, events, null, engine);
    }

    /// <summary>Captures a match at a decision boundary, including an unanswered choice.</summary>
    private async Task<LocalMatchFile> CaptureCoreAsync()
    {
        using var timing = Metrics?.Measure("session.capture") ?? default;
        await EnterCommandAsync().ConfigureAwait(false);
        try
        {
            RequireOperation(mutation: false, capture: true);
            return new LocalMatchFile(LocalMatchFile.CurrentVersion, _controllers.ToArray(),
                _searchOptions, _engine.ExportRecording().ToJson());
        }
        catch (Exception error) { throw Classify(error, mutation: false, FailureDomain.Persistence); }
        finally { _commands.Release(); }
    }

    /// <summary>Performs one AI decision or opens a human request. No-op while awaiting a response or after the game finishes.</summary>
    private async Task<SessionProgress> AdvanceCoreAsync()
    {
        using var timing = Metrics?.Measure("session.advance") ?? default;
        await EnterCommandAsync().ConfigureAwait(false);
        try
        {
            RequireOperation(mutation: true);
            GameStatus status = _engine.ViewFor(_seatIds.First()).Status;
            if (_waiting is { } waiting) return new SessionProgress(status, waiting.Agent.PlayerId);
            if (status == GameStatus.Finished) { _state = SessionState.Completed; return new SessionProgress(status, null); }

            _submissionAttempted = false;
            var requested = new TaskCompletionSource<(ExternalAgent, DecisionRequest)>(TaskCreationOptions.RunContinuationsAsynchronously);
            _requestSignal = requested;
            _revision = checked(_revision + 1);
            _step = Task.Run(async () =>
            {
                _driver.Metrics = Metrics;
                if (status == GameStatus.Setup)
                    await _driver.SetupStepAsync(_closing.Token).ConfigureAwait(false);
                else
                    await _driver.StepAsync(cancellation: _closing.Token).ConfigureAwait(false);
            });

            if (await Task.WhenAny(_step, requested.Task).ConfigureAwait(false) == requested.Task)
            {
                var (agent, request) = await requested.Task.ConfigureAwait(false);
                OpeningPlacement? opening = null;
                if (request.Kind == DecisionKind.Setup)
                {
                    var candidates = request.View.Player(agent.PlayerId).Hand.Where(card => _engine.WouldAdmit(
                        new SetupPlacementAction(agent.PlayerId, card.InstanceId, Array.Empty<string>()), out _)).ToArray();
                    opening = new OpeningPlacement(candidates, _benchLimit);
                }
                _waiting = (agent, new LocalDecision(new(SessionId, checked(++_requestId), agent.PlayerId), request, opening));
                _state = SessionState.WaitingForDecision;
                return new SessionProgress(request.View.Status, agent.PlayerId);
            }
            await FinishStepAsync().ConfigureAwait(false);
            _state = _engine.State.Status == GameStatus.Finished ? SessionState.Completed : SessionState.Running;
            return new SessionProgress(_engine.ViewFor(_seatIds.First()).Status, null);
        }
        catch (Exception error) { throw Classify(error, mutation: true, FailureDomain.Infrastructure); }
        finally
        {
            _requestSignal = null;
            _commands.Release();
        }
    }

    private ExternalAgent CreateHumanAgent(string playerId)
    {
        var agent = new ExternalAgent(playerId);
        agent.Requested += request => _requestSignal!.SetResult((agent, request));
        return agent;
    }

    private sealed class ObservedAi(LocalGameSession session, IAsyncAgent agent, Action? beforeDecision = null) : IAsyncAgent
    {
        public string PlayerId => agent.PlayerId;

        public ValueTask<SetupPlacementAction> DecideSetupAsync(GameView view, CancellationToken cancellation = default) =>
            Observe(() => agent.DecideSetupAsync(view, cancellation));

        public ValueTask<SubmitChoiceAction> DecidePendingChoiceAsync(GameView view, IReadOnlyList<SubmitChoiceAction> legal,
            CancellationToken cancellation = default) => Observe(() => agent.DecidePendingChoiceAsync(view, legal, cancellation));

        public ValueTask<PlayerAction?> DecideActionAsync(GameView view, IReadOnlyList<PlayerAction> legal,
            CancellationToken cancellation = default) => Observe(() => agent.DecideActionAsync(view, legal, cancellation));

        private async ValueTask<T> Observe<T>(Func<ValueTask<T>> decide)
        {
            using var timing = session.Metrics?.Measure("agent.decision") ?? default;
            session._aiThinking = true;
            try { beforeDecision?.Invoke(); if (session.BeforeAgentDecisionForTest is { } before) await before().ConfigureAwait(false); return await decide().ConfigureAwait(false); }
            catch (Exception error) { throw new AgentFailure(error); }
            finally { session._aiThinking = false; }
        }
    }

    /// <summary>Returns a refusal message for an invalid response, or null once the driver has applied it.</summary>
    public async Task<string?> SubmitAsync(DecisionToken token, PlayerAction action) =>
        (await SubmitDecisionAsync(token, action).ConfigureAwait(false))?.Message;

    /// <summary>Distinguishes a stale request from a refusal of the current decision.</summary>
    private async Task<DecisionRefusal?> SubmitCoreAsync(DecisionToken token, PlayerAction action)
    {

        using var timing = Metrics?.Measure("session.submit") ?? default;
        await EnterCommandAsync().ConfigureAwait(false);
        try
        {
            RequireOperation(mutation: true);
            if (_waiting is not { } waiting || waiting.Decision.Token != token)
                return DecisionRefusal.FromMessage("session.stale", stale: true);
            if (action == null) return DecisionRefusal.FromMessage("session.incomplete");
            if (action.PlayerId != token.ViewerId) return DecisionRefusal.FromMessage("session.foreign");
            if (!_engine.WouldAdmit(action, out var refusal))
                return refusal == null ? DecisionRefusal.FromMessage("session.refused") : new DecisionRefusal(refusal);

            _journalHumanRequestId = token.DecisionId;
            if (!waiting.Agent.Respond(action))
                throw new InvalidOperationException("The driver stopped waiting for this decision.");
            _waiting = null;
            _revision = checked(_revision + 1);
            await FinishStepAsync().ConfigureAwait(false);
            _state = _engine.State.Status == GameStatus.Finished ? SessionState.Completed : SessionState.Running;
            return null;
        }
        catch (Exception error) { throw Classify(error, mutation: true, FailureDomain.Infrastructure); }
        finally { _commands.Release(); }
    }

    /// <summary>Reads a fresh view and projected events for a known seat. Pass zero on the first read.</summary>
    private async Task<SeatUpdate> ReadCoreAsync(string playerId, int eventSequence)
    {
        await EnterCommandAsync().ConfigureAwait(false);
        try
        {
            RequireOperation(mutation: false);
            if (!_seatIds.Contains(playerId)) throw new ArgumentException("Unknown seat.", nameof(playerId));
            if (eventSequence < 0 || eventSequence > _events.Count)
                throw new ArgumentOutOfRangeException(nameof(eventSequence));
            GameEvent[] events;
            using (Metrics?.Measure("session.event_projection") ?? default)
                events = _events.GetLogSince(eventSequence).Select(e => e.ProjectFor(playerId)).ToArray();
            var decision = _waiting is { } waiting && waiting.Agent.PlayerId == playerId ? waiting.Decision : null;
            GameView view;
            using (Metrics?.Measure("session.snapshot_read") ?? default) view = _engine.ViewFor(playerId);
            return new SeatUpdate(view, events, _events.Count, decision) { SessionId = SessionId, Revision = _revision };
        }
        catch (Exception error) { throw Classify(error, mutation: false, FailureDomain.Infrastructure); }
        finally { _commands.Release(); }
    }

    private async Task FinishStepAsync()
    {
        var step = _step!;
        _step = null;
        await step.ConfigureAwait(false);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public async ValueTask DisposeAsync()
    {
        _closeRequested = true;
        using var timing = Metrics?.Measure("session.shutdown") ?? default;
        await EnterCommandAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            _closing.Cancel();
            try
            {
                if (_step != null) await FinishStepAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
            finally
            {
                _waiting = null;
                foreach (var determinizer in _determinizers) determinizer.Dispose();
                _closing.Dispose();
            }
        }
        finally { _commands.Release(); }
    }
}
