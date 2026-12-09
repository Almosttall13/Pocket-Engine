using PocketEngine.Actions;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.Engine;

/// <summary>
/// The end of the game, and the only place it is decided or finished (<see cref="IGameEnd"/>): who has won as the board stands, a draw, and the empty-deck loss.
/// A knockout only removes the Pokemon and awards points; whether that decides the game is settled here, once whatever is running has finished.
/// </summary>
internal sealed class GameEndResolver : IGameEnd
{
    private readonly IGameStateSource _game;
    private readonly Ruleset _ruleset;
    private readonly Events.EventBus _events;

    public GameEndResolver(IGameStateSource game, Ruleset ruleset, Events.EventBus events) { _game = game; _ruleset = ruleset; _events = events; }

    private GameState State => _game.State;

    /// <summary>The player reached the points that win the game.</summary>
    internal bool ReachedWinningPoints(PlayerState p) => p.Points >= _ruleset.Win.PointsToWin;

    /// <summary>The player's last Pokemon in play has left it: no Active and nothing to promote from the Bench, as the result of a knockout or removal (not a board that never had any).</summary>
    internal static bool HasNoPokemonLeft(PlayerState p) => p.LostLastPokemon && p.Active == null && p.Bench.Count == 0;

    /// <summary>
    /// Who has won, as the board stands now: a player has won by reaching the points that win, or when the opponent has no Pokemon left.
    /// One winner is a win; none is a game still going; both is a draw (both reached the points together, both were left with nothing, or one of each).
    /// </summary>
    internal List<PlayerState> CurrentWinners() =>
        State.Players.Values.Where(p => ReachedWinningPoints(p) || HasNoPokemonLeft(State.OpponentOf(p.PlayerId))).ToList();

    public bool GameEndDecided() => State.Status == GameStatus.InProgress && CurrentWinners().Count > 0;

    /// <summary>
    /// Ends the game if the board decides it. Called where a unit of work is over - after an attack's last effect, after the Checkup, when everything
    /// queued has run - and never in the middle of one, so that things which happen together (damage and recoil, both players' status damage) count together:
    /// both players reaching the points target at once, or both being left with no Pokemon, is a draw.
    /// Returns true when the game is over.
    /// </summary>
    public bool SettleGameEnd()
    {
        if (State.Status == GameStatus.Finished) return true;
        if (State.Status != GameStatus.InProgress) return false;
        var winners = CurrentWinners();
        if (winners.Count == 0) return false;
        bool byPoints = State.Players.Values.Any(ReachedWinningPoints);
        var reason = byPoints ? WinReason.Points : WinReason.NoPokemonToPromote;
        FinishGame(winners.Count == 1 ? winners[0].PlayerId : null, reason);
        return true;
    }

    /// <summary>
    /// A player gives up: the other player wins at once. Not a board result, so nothing is settled or counted (no points change, no Checkup, never a draw);
    /// whatever was waiting - a pending choice, the rest of an effect list - is dropped by <see cref="FinishGame"/>.
    /// </summary>
    internal void Concede(string playerId) => FinishGame(State.OpponentOf(playerId).PlayerId, WinReason.Concede);

    /// <summary>Why a player may not concede now (null: they may). Reads only. Allowed in setup and in progress, on either player's turn, with or without a pending choice.</summary>
    internal Refusal? AdmitConcede(ConcedeAction action)
    {
        if (action.PlayerId == null || !State.Players.ContainsKey(action.PlayerId)) return new Refusal($"Unknown player '{action.PlayerId}'", "UNKNOWN_PLAYER");
        if (State.Status == GameStatus.Finished) return new Refusal("Game is not in progress");
        return null;
    }

    /// <summary>Ends the game. A null winner is a draw.</summary>
    public void FinishGame(string? winnerId, WinReason reason)
    {
        State.Status = GameStatus.Finished;
        State.WinnerId = winnerId;
        State.WinReason = reason;
        State.PendingChoice = null;
        State.Continuations.Clear(); // nothing that was waiting happens after the game is over
        _events.Emit(new GameEnded(WinnerId: winnerId, Reason: reason));
    }
}
