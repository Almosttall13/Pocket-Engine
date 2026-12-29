using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Model;

namespace PocketEngine.App;

public sealed partial class LocalGameSession
{
    private BoundaryFailure ClosedFailure() => new(SessionResults.Failure(OutcomeKind.Closed, "session.closed", FailureDomain.None,
        StateChange.Unchanged, TokenValidity.Invalid, false, "failure.closed") with { Cancellation = _closeReason },
        new ObjectDisposedException(nameof(LocalGameSession)));

    private async Task EnterMutationAsync()
    {
        using var timing = Metrics?.Measure("session.mutation_queue_wait") ?? default;
        CancellationToken cancellation;
        lock (_closeGate)
        {
            if (_closeRequested) throw ClosedFailure();
            cancellation = _closing.Token;
        }
        try { await _mutations.WaitAsync(cancellation).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw ClosedFailure(); }
    }

    private async Task<T> RunMutationAsync<T>(Func<Task<T>> operation)
    {
        await EnterMutationAsync().ConfigureAwait(false);
        try
        {
            // Reserve queue order before dispatching. Preparation/admission never run on a caller's UI thread.
            return await Task.Run(operation).ConfigureAwait(false);
        }
        catch (BoundaryFailure) { throw; }
        catch (Exception error)
        {
            await EnterCommandAsync(allowClosed: true).ConfigureAwait(false);
            try { throw Classify(error, mutation: true, FailureDomain.Infrastructure); }
            finally { _commands.Release(); }
        }
        finally { _mutations.Release(); }
    }
    /// <summary>Concedes waiting for the mutation gate, and the AI decision (its preparation included) that holds it; both under <see cref="_closeGate"/>.</summary>
    private int _concedesWaiting;
    private CancellationTokenSource? _thinking;

    private async Task<DecisionRefusal?> ConcedeNowAsync(string viewer)
    {
        // Only a seat that may concede stops the AI; ConcedeCoreAsync refuses the others.
        bool interrupts = viewer != null && _seatIds.Contains(viewer) && !_agents.ContainsKey(viewer);
        if (interrupts) lock (_closeGate) { _concedesWaiting++; _thinking?.Cancel(); }
        try { return await RunMutationAsync(() => ConcedeCoreAsync(viewer!)).ConfigureAwait(false); }
        finally { if (interrupts) lock (_closeGate) _concedesWaiting--; }
    }

    private CancellationTokenSource BeginThinking()
    {
        lock (_closeGate)
        {
            if (_closeRequested) throw ClosedFailure();
            _thinking = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
            if (_concedesWaiting > 0) _thinking.Cancel();
            return _thinking;
        }
    }

    private void EndThinking()
    {
        lock (_closeGate) { _thinking?.Dispose(); _thinking = null; }
    }

    internal void SetAgentForTest(string playerId, ITwoPhaseAgent agent)
    {
        if (_activeAiToken != null || agent.PlayerId != playerId || !_agents.ContainsKey(playerId))
            throw new InvalidOperationException("Replace a known AI only between decisions.");
        _agents[playerId] = agent;
    }

    private async Task<SessionProgress> AdvanceCoreAsync()
    {
        using var timing = Metrics?.Measure("session.advance") ?? default;
        IPreparedAgentDecision? prepared = null;
        ITwoPhaseAgent? agent = null;
        DecisionToken token = default;
        long revision = 0;
        HashSet<string>? offers = null;
        CancellationTokenSource? thinking = null;
        var status = GameStatus.InProgress;
        // The player gave up while the AI was preparing or thinking: it makes no move, and the concede waiting behind this call is applied next.
        bool GaveUp() => thinking is { IsCancellationRequested: true } && !_closing.IsCancellationRequested;
        try
        {
            await EnterCommandAsync().ConfigureAwait(false);
            try
            {
                RequireOperation(mutation: true);
                _submissionAttempted = false;
                status = _engine.State.Status;
                if (FirstWaiting() is { } waiting) return new(status, waiting);
                if (status == GameStatus.Finished) { _state = SessionState.Completed; return new(status, null); }
                string who = Actor();
                var view = _engine.ViewFor(who);
                var kind = status == GameStatus.Setup ? DecisionKind.Setup : view.PendingChoice != null ? DecisionKind.PendingChoice : DecisionKind.Action;
                IReadOnlyList<PlayerAction> legal = kind == DecisionKind.Setup ? [] : _engine.GenerateLegalActions(who);
                var request = new DecisionRequest(kind, view, legal);
                token = new(SessionId, checked(++_requestId), who);
                _revision = checked(_revision + 1);
                if (!_agents.TryGetValue(who, out agent))
                {
                    // A person picks which Energy a retreat costs: each canonical retreat the generator names becomes one offer per way to pay it, each admitted
                    // as it stands. Agents keep the generator's single payment, so search and recorded AI play are unchanged.
                    if (kind == DecisionKind.Action) request = request with { Legal = WithRetreatPayments(who, legal) };
                    _waiting[who] = new(token, request, kind == DecisionKind.Setup ? OpeningFor(who, view) : null)
                        { Unavailable = kind == DecisionKind.Action ? _engine.UnavailableMoves(who) : [] };
                    if (kind == DecisionKind.Setup && PeoplePlaceTogether)
                        foreach (string other in _players.Where(id => id != who && !_agents.ContainsKey(id) && !_engine.State.Player(id).SetupReady))
                        {
                            var hand = _engine.ViewFor(other);
                            _waiting[other] = new(new(SessionId, checked(++_requestId), other), new(DecisionKind.Setup, hand, []), OpeningFor(other, hand));
                        }
                    _state = SessionState.WaitingForDecision;
                    return new(status, who);
                }
                _state = SessionState.Running;
                _activeAiToken = token;
                _aiThinking = true;
                revision = _revision;
                offers = legal.Select(OfferKey).ToHashSet(StringComparer.Ordinal);
                // Before the preparation, so that a concede stops that too: it deals the hidden cards many times over, with the engine gate held.
                thinking = BeginThinking();
                try
                {
                    if (agent is MctsAgent search) search.Metrics = Metrics;
                    using var prepareTiming = Metrics?.Measure("agent.prepare") ?? default;
                    prepared = agent.Prepare(request, thinking.Token);
                }
                catch (OperationCanceledException) when (GaveUp()) { return new(status, null); }
                catch (Exception error) { throw new AgentFailure(error); }
            }
            catch (Exception error) { throw Classify(error, mutation: true, FailureDomain.Infrastructure); }
            finally { _commands.Release(); }

            PlayerAction? proposal;
            try
            {
                using var decisionTiming = Metrics?.Measure("agent.decision") ?? default;
                if (BeforeAgentDecisionForTest is { } before) await before().WaitAsync(thinking!.Token).ConfigureAwait(false);
                proposal = await agent!.DecideAsync(prepared!, thinking.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (GaveUp()) { return new(status, null); }
            catch (Exception error)
            {
                await EnterCommandAsync(allowClosed: true).ConfigureAwait(false);
                try { throw Classify(new AgentFailure(error), mutation: true, FailureDomain.Infrastructure); }
                finally { _commands.Release(); }
            }
            finally { EndThinking(); }

            await EnterCommandAsync(allowClosed: true).ConfigureAwait(false);
            try
            {
                RequireOperation(mutation: true);
                if (_activeAiToken != token || _revision != revision || Actor() != token.ViewerId)
                    throw new AgentFailure(new InvalidOperationException("The agent proposal is obsolete."));
                proposal ??= new EndTurnAction(token.ViewerId);
                // The offers list a few answers to a choice of several things, standing for the rest: any answer is weighed by the engine's admission below.
                if (proposal.PlayerId != token.ViewerId || (proposal is not SubmitChoiceAction && offers!.Count > 0 && !offers.Contains(OfferKey(proposal))))
                    throw new AgentFailure(new InvalidOperationException("The agent proposal is outside its issued offers."));
                if (!_engine.WouldAdmit(proposal, out _))
                    throw new AgentFailure(new InvalidOperationException("The agent proposal was refused by engine admission."));
                // Admission remains the engine's decision; the final application checks it again.
                _revision = checked(_revision + 1);
                using (Metrics?.Measure("engine.apply") ?? default) ApplySubmission(proposal);
                _state = _engine.State.Status == GameStatus.Finished ? SessionState.Completed : SessionState.Running;
                return new(_engine.State.Status, null);
            }
            catch (Exception error) { throw Classify(error, mutation: true, FailureDomain.Infrastructure); }
            finally { _commands.Release(); }
        }
        finally
        {
            // DecideAsync has joined its worker on every completion path. Never dispose a running payload.
            try { EndThinking(); prepared?.Dispose(); }
            finally { _activeAiToken = null; _aiThinking = false; }
        }
    }

    /// <summary>
    /// Whether AI seats place their opening boards before a person does. Their boards then lie face down on the table while the person
    /// chooses, as both players place at once in the real game; the engine accepts the placements in either order. Off by default, so a
    /// session places in seat order, as recorded matches and fixtures expect; a live match started by <see cref="MatchController"/> turns it on.
    /// </summary>
    public bool AiPlacesFirst { get; set; }

    /// <summary>
    /// Whether two people are asked for their opening boards at the same time, each on their own table (<see cref="SharedMatch"/>); they may answer in either
    /// order. Off by default: people who pass one device around place one after the other.
    /// </summary>
    internal bool PeoplePlaceTogether { get; init; }

    private OpeningPlacement OpeningFor(string player, GameView view) => new(view.Player(player).Hand.Where(card => _engine.WouldAdmit(
        new SetupPlacementAction(player, card.InstanceId, []), out _)).ToArray(), _benchLimit);

    /// <summary>The unanswered decision <paramref name="token"/> names; null for a stale, consumed or foreign one.</summary>
    private LocalDecision? WaitingFor(DecisionToken token) =>
        token.ViewerId != null && _waiting.TryGetValue(token.ViewerId, out var decision) && decision.Token == token ? decision : null;

    /// <summary>The first seat, in seat order, with an unanswered decision.</summary>
    private string? FirstWaiting() => _waiting.Count == 0 ? null : _players.First(_waiting.ContainsKey);

    private string Actor() => _engine.State.Status == GameStatus.Setup
        ? _players.Where(id => !_engine.State.Player(id).SetupReady).OrderBy(id => AiPlacesFirst && _agents.ContainsKey(id) ? 0 : 1).First()
        : _engine.State.PendingChoice?.PlayerId ?? _engine.State.ActivePlayerId!;

    /// <summary>
    /// The legal actions with each retreat replaced by one retreat per way to pay it (<see cref="PocketEngine.Engine.RulesEngine.RetreatPayments"/>), the generator's
    /// own payment first, keeping only what admission accepts. With one way to pay, the list is unchanged.
    /// </summary>
    private IReadOnlyList<PlayerAction> WithRetreatPayments(string playerId, IReadOnlyList<PlayerAction> legal)
    {
        if (!legal.Any(action => action is RetreatAction)) return legal;
        var payments = _engine.RetreatPayments(playerId);
        if (payments.Count < 2) return legal;
        var expanded = new List<PlayerAction>(legal.Count + payments.Count);
        foreach (var action in legal)
        {
            if (action is not RetreatAction retreat) { expanded.Add(action); continue; }
            expanded.Add(retreat);
            foreach (var payment in payments.Skip(1))
            {
                var variant = retreat with { EnergyToDiscard = payment.ToArray() };
                if (_engine.WouldAdmit(variant, out _)) expanded.Add(variant);
            }
        }
        return expanded;
    }

    private static string OfferKey(PlayerAction action) => ActionJson.Serialize(action switch
    {
        PlayTrainerAction trainer => trainer with { Choice = null },
        AttackAction attack => attack with { Choice = null },
        UseAbilityAction ability => ability with { Choice = null },
        _ => action,
    });
}
