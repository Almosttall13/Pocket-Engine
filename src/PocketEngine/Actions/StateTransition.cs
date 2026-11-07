using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.Actions;

/// <summary>
/// The explicit result of submitting one PlayerAction to RulesEngine.PerformAction:
///
///   GameState + PlayerAction -> RulesEngine -> StateTransition -> GameState
///
/// Bundles the action that was performed, the resulting GameState, and the
/// slice of the event log this specific action produced - so a caller (UI,
/// AI, LAN peer, replay recorder) can react to exactly what just happened
/// without separately wiring up a global EventBus subscription and manually
/// figuring out which events belonged to which action.
///
/// Illegal actions still throw RuleViolation (see RulesEngine.PerformAction)
/// rather than returning a failed StateTransition - that keeps the existing
/// exception-based contract intact for direct callers (tests, simple bots).
/// Success is always true on a returned StateTransition; it exists so a
/// future non-throwing entry point (e.g. a LAN-facing TryPerformAction) can
/// reuse this same shape for a rejected action without a breaking change.
/// </summary>
public sealed class StateTransition
{
    public required PlayerAction Action { get; init; }
    /// <summary>
    /// The game after the action, read-only, as the player who submitted it sees it (<see cref="PocketEngine.Engine.RulesEngine.ViewFor"/> for that player) - never the whole table,
    /// so a server that forwards a transition as-is leaks nothing to its submitter. For the other player, ask <c>ViewFor</c> with their id; the host's whole-table view is <c>ViewFor(null)</c>.
    /// </summary>
    public required GameView ResultingState { get; init; }
    /// <summary>The events this action produced, projected for the submitter (<see cref="PocketEngine.Events.GameEvent.ProjectFor"/>): what is hidden from them is removed. The full log is the host's, in the <c>EventBus</c>.</summary>
    public required IReadOnlyList<GameEvent> Events { get; init; }
    public bool Success { get; init; } = true;
    public string? FailureReason { get; init; }

    /// <summary>
    /// True if this action's effect resolution stopped at a PendingChoice
    /// rather than completing. The action was still legal (Success is still
    /// true) - it just isn't finished. Check ResultingState.PendingChoice for
    /// what's being asked, and submit a SubmitChoiceAction to continue.
    /// </summary>
    public bool IsPaused { get; init; }
}
