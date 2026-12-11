using PocketEngine.Model;

namespace PocketEngine.Engine;

/// <summary>
/// The ruleset's first-turn rules (`turn` block), in one place: the engine enforces each through these checks (the Energy Zone, the draw, attack admission,
/// evolving) and reports the same checks through <see cref="RulesEngine.FirstTurnLimits"/>, so what a client is told always matches what the engine does.
/// </summary>
public static class FirstTurnLimits
{
    /// <summary>The Energy Zone makes no Energy on the game's first turn (`turn.firstTurnGeneratesEnergy` false).</summary>
    public const string NoEnergy = "FIRST_TURN_NO_ENERGY";
    /// <summary>The player going first does not draw on the game's first turn (`turn.firstPlayerDrawsOnFirstTurn` false).</summary>
    public const string NoDraw = "FIRST_TURN_NO_DRAW";
    /// <summary>The player going first cannot attack on the game's first turn (`turn.firstPlayerCanAttack` false). Also attack admission's refusal code.</summary>
    public const string NoAttack = "FIRST_TURN_NO_ATTACK";
    /// <summary>A player cannot evolve on their own first turn (`turn.canEvolveOnOwnFirstTurn` false), whoever goes first.</summary>
    public const string NoEvolve = "FIRST_TURN_NO_EVOLVE";

    internal static bool BlocksEnergy(TurnConfig turn, int turnNumber) => turnNumber == 1 && !turn.FirstTurnGeneratesEnergy;
    internal static bool BlocksDraw(TurnConfig turn, int turnNumber) => turnNumber == 1 && !turn.FirstPlayerDrawsOnFirstTurn;
    internal static bool BlocksAttack(TurnConfig turn, int turnNumber) => turnNumber == 1 && !turn.FirstPlayerCanAttack;
    /// <summary>Counted per player (`TurnsTaken` includes the turn being played), so it holds whoever goes first.</summary>
    internal static bool BlocksEvolve(TurnConfig turn, PlayerState owner) => !turn.CanEvolveOnOwnFirstTurn && owner.TurnsTaken <= 1;

    /// <summary>The limits in force on the turn being played, for the player whose turn it is; empty when none.</summary>
    internal static IReadOnlyList<TurnLimitView> For(TurnConfig turn, int turnNumber, PlayerState active)
    {
        var limits = new List<TurnLimitView>();
        if (BlocksEnergy(turn, turnNumber)) limits.Add(new(NoEnergy, "The Energy Zone makes no Energy on the first turn"));
        if (BlocksDraw(turn, turnNumber)) limits.Add(new(NoDraw, "The player going first does not draw on the first turn"));
        if (BlocksAttack(turn, turnNumber)) limits.Add(new(NoAttack, "The player going first cannot attack on the first turn"));
        if (BlocksEvolve(turn, active)) limits.Add(new(NoEvolve, "A player cannot evolve on their own first turn"));
        return limits;
    }
}
