using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>The Check* helpers that turn a <see cref="Legality"/> answer into a <see cref="Refusal"/> (null: allowed). Admission code only; they read and never throw.</summary>
internal sealed class AdmissionChecks
{
    private readonly IGameStateSource _game;
    private readonly Legality _legality;

    public AdmissionChecks(IGameStateSource game, Legality legality) { _game = game; _legality = legality; }

    private GameState State => _game.State;

    internal Refusal? CheckEffectsSatisfiable(string sourceInstanceId, string playerId, IEnumerable<EffectData> effects, bool feasibility = false) =>
        _legality.EffectsSatisfiable(State, playerId, sourceInstanceId, effects, feasibility) ? null : new Refusal("No valid target exists for a required selection", "NO_VALID_TARGET");

    internal Refusal? CheckEnergyCost(CardInstance instance, AttackDefinition attack) =>
        _legality.HasSufficientEnergy(State, instance, attack) ? null : new Refusal("Not enough Energy attached for attack", "NOT_ENOUGH_ENERGY");

    internal Refusal? CheckNotDenied(string kind, string playerId, string what, CardInstance? pokemon = null, string? attackId = null) =>
        _legality.DenialFor(State, kind, playerId, pokemon, attackId).Blocked ? new Refusal($"Cannot {what}: a Denial effect forbids it ({kind})", "DENIED") : null;

    /// <summary>Admission check shared by every in-turn action: it is this player's turn, in the action phase.</summary>
    internal Refusal? CheckActing(string playerId)
    {
        if (playerId != State.ActivePlayerId) return new Refusal("Not this player's turn", "NOT_YOUR_TURN");
        if (State.Phase != TurnPhase.Action) return new Refusal("Not in the action phase", "NOT_ACTION_PHASE");
        return null;
    }
}
