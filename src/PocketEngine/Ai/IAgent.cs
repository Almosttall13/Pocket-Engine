using PocketEngine.Actions;
using PocketEngine.Model;

namespace PocketEngine.Ai;

/// <summary>
/// One player's decision-maker: what <see cref="GameDriver"/> asks, and everything it asks. A stronger AI, a search-based player, a scripted opponent or a networked human
/// is an <see cref="IAgent"/>; <see cref="HeuristicAgent"/> and <see cref="UniformRandomAgent"/> are the ones the engine ships with. A decision-maker that has to WAIT (a person
/// clicking, a message from the network) implements <see cref="IAsyncAgent"/> instead; this interface is for one that answers at once.
///
/// An agent is handed everything a decision needs, and nothing more: the table as ITS player may see it (<see cref="GameView"/>, from <c>RulesEngine.ViewFor(PlayerId)</c>) and the
/// engine's own list of what is legal. So it cannot read the opponent's hand or either deck, it holds no reference to the engine, and a remote player is handed exactly what a local
/// one is. It does not judge legality: it picks among what the engine offers and the engine's admission has the last word, so an illegal pick is refused, not played.
/// (The one thing it composes itself is the opening placement, which is a choice among combinations of the hand and not a short list.)
/// </summary>
public interface IAgent
{
    /// <summary>The player this agent plays.</summary>
    string PlayerId { get; }

    /// <summary>The opening placement: an Active Pokemon and up to three Benched, all Basic, from the hand in `view`.</summary>
    SetupPlacementAction DecideSetup(GameView view);

    /// <summary>
    /// The answer to the choice `view` shows as pending for this player (<see cref="GameView.PendingChoice"/>): promotion after a knockout, a target, a search pick, a yes / no.
    /// `legal` is every answer the engine accepts right now; the return value is one of them.
    /// </summary>
    SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal);

    /// <summary>
    /// The next action of this player's turn: one of `legal` (<c>RulesEngine.GenerateLegalActions</c>, which includes ending the turn), or null to end the turn. An action may also be
    /// `legal`'s element with extra choice data filled in (a Trainer's target, say), because what an effect needs is the player's to say.
    /// </summary>
    PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal);
}

/// <summary>
/// <see cref="IAgent"/> for a decision-maker that has to wait: a UI that is waiting for a click, a network player whose message has not arrived, a search that runs on another thread.
/// <see cref="GameDriver.StepAsync"/> awaits it; nothing in the engine is blocked meanwhile, because the engine is only called once the agent has answered. Same inputs, same contract as
/// <see cref="IAgent"/>, and a cancelled token ends the wait (<see cref="OperationCanceledException"/>), which leaves the game exactly where it was.
/// </summary>
public interface IAsyncAgent
{
    string PlayerId { get; }
    ValueTask<SetupPlacementAction> DecideSetupAsync(GameView view, CancellationToken cancellation = default);
    ValueTask<SubmitChoiceAction> DecidePendingChoiceAsync(GameView view, IReadOnlyList<SubmitChoiceAction> legal, CancellationToken cancellation = default);
    ValueTask<PlayerAction?> DecideActionAsync(GameView view, IReadOnlyList<PlayerAction> legal, CancellationToken cancellation = default);
}

/// <summary>An <see cref="IAgent"/> as an <see cref="IAsyncAgent"/>: it answers at once, so every call is already complete.</summary>
public static class AgentExtensions
{
    public static IAsyncAgent AsAsync(this IAgent agent) => agent as IAsyncAgent ?? new SyncAgentAdapter(agent);

    private sealed class SyncAgentAdapter : IAsyncAgent
    {
        private readonly IAgent _agent;
        public SyncAgentAdapter(IAgent agent) => _agent = agent;
        public string PlayerId => _agent.PlayerId;
        public ValueTask<SetupPlacementAction> DecideSetupAsync(GameView view, CancellationToken cancellation = default) => new(_agent.DecideSetup(view));
        public ValueTask<SubmitChoiceAction> DecidePendingChoiceAsync(GameView view, IReadOnlyList<SubmitChoiceAction> legal, CancellationToken cancellation = default) => new(_agent.DecidePendingChoice(view, legal));
        public ValueTask<PlayerAction?> DecideActionAsync(GameView view, IReadOnlyList<PlayerAction> legal, CancellationToken cancellation = default) => new(_agent.DecideAction(view, legal));
    }
}
