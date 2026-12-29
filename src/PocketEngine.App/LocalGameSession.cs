using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;
using PocketEngine.App.Presentation;
using System.Diagnostics;

namespace PocketEngine.App;

public enum SeatController { Human, Heuristic, Mcts }

public sealed record LocalSeat(PlayerSetup Setup, SeatController Controller);

public sealed record OpeningPlacement(IReadOnlyList<CardView> Candidates, int BenchLimit);

public sealed record LocalDecision(DecisionToken Token, DecisionRequest Request, OpeningPlacement? Opening = null)
{
    public long Id => Token.DecisionId;
    /// <summary>For an action decision: the moves on the player's own cards the engine refuses right now, and why (<see cref="PocketEngine.Engine.RulesEngine.UnavailableMoves"/>).</summary>
    public IReadOnlyList<PocketEngine.Engine.UnavailableMove> Unavailable { get; init; } = [];
}

/// <summary>A rejected submission. A stale request requires a fresh decision from the session.</summary>
public sealed record DecisionRefusal(string Message, bool IsStale = false)
{
    public ResponseValidation? Validation { get; init; }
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
public sealed partial class LocalGameSession : IMatchSession, ILegacyActionSubmission
{
    private readonly RulesEngine _engine;
    private readonly EventBus _events;
    private readonly Dictionary<string, ITwoPhaseAgent> _agents;
    private readonly string[] _players;
    private readonly SemaphoreSlim _mutations = new(1);
    private readonly object _closeGate = new();
    private CancellationReason _closeReason;
    private DecisionToken? _activeAiToken;
    private readonly int _benchLimit;
    private readonly SeatController[] _controllers;
    private readonly MctsOptions? _searchOptions;
    private readonly HashSet<string> _seatIds;
    private readonly List<Determinizer> _determinizers = new();
    private readonly SemaphoreSlim _commands = new(1);
    private readonly CancellationTokenSource _closing = new();
    /// <summary>The unanswered decisions, by seat: one at a time, or both opening placements with <see cref="PeoplePlaceTogether"/>.</summary>
    private readonly Dictionary<string, LocalDecision> _waiting = new(StringComparer.Ordinal);
    private long _requestId;
    private long _revision = 1;
    private volatile bool _disposed;
    private volatile bool _aiThinking;

    public bool IsAiThinking => _aiThinking;
    public SessionId SessionId { get; } = SessionIdentity.Create();
    public OperationMetrics? Metrics { get; set; }

    private ValueTask EnterCommandAsync(bool allowClosed = false, CancellationToken cancellation = default)
    {
        if (!allowClosed && _closeRequested) return ValueTask.FromException(ClosedFailure());
        return Metrics?.Enabled == true ? EnterTimedCommandAsync(cancellation) : new ValueTask(_commands.WaitAsync(cancellation));
    }

    private async ValueTask EnterTimedCommandAsync(CancellationToken cancellation)
    {
        using var timing = Metrics?.Measure("session.queue_wait") ?? default;
        await _commands.WaitAsync(cancellation).ConfigureAwait(false);
    }

    public LocalGameSession(Ruleset ruleset, CardDatabase cards, string gameId, long seed,
        LocalSeat first, LocalSeat second, MctsOptions? searchOptions = null)
        : this(ruleset, cards, seed, [first, second], searchOptions, new EventBus(), gameId)
    {
    }

    /// <summary>Starts a local match. A search seat plays with <paramref name="search"/>; without it, with the defaults and randomness seeded from the match seed.</summary>
    public static IMatchSession Start(Ruleset ruleset, CardDatabase cards, string gameId, long seed, LocalSeat first, LocalSeat second, bool aiPlacesFirst = false, MctsOptions? search = null) =>
        new LocalGameSession(ruleset, cards, gameId, seed, first, second, search ?? new MctsOptions { Seed = seed }) { AiPlacesFirst = aiPlacesFirst };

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
        _players = seats.Select(seat => seat.Setup.PlayerId).ToArray();
        _agents = new(StringComparer.Ordinal);
        foreach (var seat in seats)
        {
            if (seat.Controller == SeatController.Heuristic)
                _agents.Add(seat.Setup.PlayerId, new HeuristicAgent(seat.Setup.PlayerId, cards, agentRng).AsTwoPhase());
            else if (seat.Controller == SeatController.Mcts)
                _agents.Add(seat.Setup.PlayerId, CreateSearchAgent(seat.Setup.PlayerId, cards, searchOptions, restored != null));
            else if (seat.Controller != SeatController.Human) throw new ArgumentOutOfRangeException(nameof(seats));
        }
        if (restored == null) _engine.StartGame(gameId!, seats.Select(seat => seat.Setup).ToList(), seed);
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


    /// <summary>Rebuilds the recorded state and its event log before creating a fresh set of agents.</summary>
    public static LocalGameSession Restore(Ruleset ruleset, CardDatabase cards, LocalMatchFile file) =>
        Restore(ruleset, cards, file, out _);

    /// <summary>Restores the match and returns the validated recording used to rebuild it.</summary>
    public static LocalGameSession Restore(Ruleset ruleset, CardDatabase cards, LocalMatchFile file, out RecordedGame recording)
        => Restore(ruleset, cards, file, out recording, null);

    /// <summary>Restores with the same validation, optionally reporting startup stage durations.</summary>
    public static LocalGameSession Restore(Ruleset ruleset, CardDatabase cards, LocalMatchFile file, out RecordedGame recording,
        Action<string, double>? timing)
    {
        var clock = timing == null ? null : Stopwatch.StartNew();
        recording = file.ReadRecording();
        timing?.Invoke("restore.recording-json", clock!.Elapsed.TotalMilliseconds); clock?.Restart();
        var seats = recording.Players!.Select((setup, index) => new LocalSeat(setup, file.Controllers[index])).ToArray();
        var events = new EventBus();
        timing?.Invoke("restore.seats", clock!.Elapsed.TotalMilliseconds);
        var engine = GameReplay.Begin(recording, ruleset, cards, rng: null, events: events, verifyInvariants: false,
            recordActions: true, timing: timing).Finish(timing);
        clock?.Restart();
        var session = new LocalGameSession(ruleset, cards, recording.Seed, seats, file.SearchOptions, events, null, engine);
        timing?.Invoke("restore.session", clock!.Elapsed.TotalMilliseconds);
        return session;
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

    /// <summary>Returns a refusal message for an invalid response, or null once the driver has applied it.</summary>
    internal async Task<string?> SubmitAsync(DecisionToken token, PlayerAction action) =>
        (await SubmitDecisionAsync(token, action).ConfigureAwait(false))?.Message;

    /// <summary>Distinguishes a stale request from a refusal of the current decision.</summary>
    private async Task<DecisionRefusal?> SubmitCoreAsync(DecisionToken token, PlayerAction? action, ActionId? offer = null, MatchIntent? response = null, bool typedResponse = false)
    {

        using var timing = Metrics?.Measure("session.submit") ?? default;
        await EnterCommandAsync(allowClosed: true).ConfigureAwait(false);
        try
        {
            _submissionAttempted = false;
            RequireOperation(mutation: true);
            if (WaitingFor(token) is not { } waiting)
                return DecisionRefusal.FromMessage("session.stale", stale: true);
            if (typedResponse)
            {
                action = ResolveResponse(waiting, response);
                if (action == null && response != null) return ResponseValidationAdapter.Refusal(ActionValidation.Illegal("response.selection"));
            }
            if (offer is { } id)
            {
                var matches = waiting.Request.Legal.Where(candidate => candidate.PlayerId == token.ViewerId && ActionIdentity.For(candidate) == id).ToArray();
                if (matches.Length != 1) return DecisionRefusal.FromMessage("session.offer.unknown");
                action = matches[0];
            }
            if (action == null) return ResponseValidationAdapter.Refusal(ActionValidation.Incomplete("response.required"));
            if (action.PlayerId != token.ViewerId) return DecisionRefusal.FromMessage("session.foreign");
            var validation = _engine.DryRun(token.ViewerId, action);
            if (validation.Status != ValidationStatus.Ok) return ResponseValidationAdapter.Refusal(validation);

            _journalHumanRequestId = token.DecisionId;
            _waiting.Remove(token.ViewerId);
            _revision = checked(_revision + 1);
            using (Metrics?.Measure("engine.apply") ?? default) ApplySubmission(action);
            _state = _engine.State.Status == GameStatus.Finished ? SessionState.Completed
                : _waiting.Count > 0 ? SessionState.WaitingForDecision : SessionState.Running;
            return null;
        }
        catch (Exception error) { throw Classify(error, mutation: true, FailureDomain.Infrastructure); }
        finally { _commands.Release(); }
    }

    /// <summary>
    /// A human seat gives up. No decision token: concede is admitted on either turn and whatever is pending, so it is not one of the issued offers. It runs on the
    /// mutation gate like every move, so it is applied between moves, never inside one. An AI that is still thinking stops at once and makes no move (<see cref="ConcedeNowAsync"/>).
    /// Any decision the seat was holding becomes stale.
    /// </summary>
    private async Task<DecisionRefusal?> ConcedeCoreAsync(string playerId)
    {
        using var timing = Metrics?.Measure("session.concede") ?? default;
        await EnterCommandAsync(allowClosed: true).ConfigureAwait(false);
        try
        {
            _submissionAttempted = false;
            RequireOperation(mutation: true);
            // Only a person gives up: an AI seat never concedes, and an unknown seat is not ours to end.
            if (playerId == null || !_seatIds.Contains(playerId) || _agents.ContainsKey(playerId)) return DecisionRefusal.FromMessage("session.concede.seat");
            var action = new ConcedeAction(playerId);
            if (!_engine.WouldAdmit(action, out _)) return DecisionRefusal.FromMessage("session.concede.refused");

            _journalHumanRequestId = null; // not an answer to an issued decision
            _waiting.Clear();
            _revision = checked(_revision + 1);
            using (Metrics?.Measure("engine.apply") ?? default) ApplySubmission(action);
            _state = _engine.State.Status == GameStatus.Finished ? SessionState.Completed : SessionState.Running;
            return null;
        }
        catch (Exception error) { throw Classify(error, mutation: true, FailureDomain.Infrastructure); }
        finally { _commands.Release(); }
    }

    /// <summary>Reads a fresh view and projected events for a known seat. Pass zero on the first read.</summary>
    private async Task<SeatUpdate> ReadCoreAsync(string playerId, int eventSequence, CancellationToken cancellation = default)
    {
        await EnterCommandAsync(cancellation: cancellation).ConfigureAwait(false);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            RequireOperation(mutation: false);
            if (!_seatIds.Contains(playerId)) throw new ArgumentException("Unknown seat.", nameof(playerId));
            if (eventSequence < 0 || eventSequence > _events.Count)
                throw new ArgumentOutOfRangeException(nameof(eventSequence));
            GameEvent[] events;
            using (Metrics?.Measure("session.event_projection") ?? default)
                events = _events.GetLogSince(eventSequence).Select(e => e.ProjectFor(playerId)).ToArray();
            GameView view;
            using (Metrics?.Measure("session.snapshot_read") ?? default) view = _engine.ViewFor(playerId);
            LocalDecision? decision = null;
            if (_waiting.TryGetValue(playerId, out var issued))
            {
                var request = issued.Request with { View = view, Legal = issued.Request.Legal.Select(action => ActionJson.Deserialize(ActionJson.Serialize(action))).ToArray() };
                var opening = issued.Opening is { } setup ? setup with
                {
                    Candidates = setup.Candidates.Select(card => view.Player(playerId).Hand.Single(candidate => candidate.InstanceId == card.InstanceId)).ToArray(),
                } : null;
                decision = issued with { Request = request, Opening = opening };
            }
            return new SeatUpdate(view, events, _events.Count, decision) { SessionId = SessionId, Revision = _revision };
        }
        catch (OperationCanceledException error) when (cancellation.IsCancellationRequested)
        { throw new BoundaryFailure(SessionQueries.CancelledRead(), error); }
        catch (Exception error) { throw Classify(error, mutation: false, FailureDomain.Infrastructure); }
        finally { _commands.Release(); }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    internal void RequestClose(CancellationReason reason)
    {
        lock (_closeGate)
        {
            if (_closeRequested) return;
            _closeReason = reason;
            _closeRequested = true;
            try { _closing.Cancel(); }
            catch (Exception error) { try { System.Diagnostics.Trace.TraceError("Cancellation callback failed: {0}", error); } catch (Exception) { } }
        }
    }

    public async ValueTask DisposeAsync()
    {
        RequestClose(CancellationReason.ApplicationShutdown);
        using var timing = Metrics?.Measure("session.shutdown") ?? default;
        // Join the serialized decision owner before releasing its engine/determinizer resources.
        await _mutations.WaitAsync().ConfigureAwait(false);
        try
        {
            await EnterCommandAsync(allowClosed: true).ConfigureAwait(false);
            try
            {
                if (_disposed) return;
                _disposed = true;
                _waiting.Clear();
                foreach (var determinizer in _determinizers) determinizer.Dispose();
                lock (_closeGate) _closing.Dispose();
            }
            finally { _commands.Release(); }
        }
        finally { _mutations.Release(); }
    }
}
