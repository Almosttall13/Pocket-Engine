using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Ai.Mcts;

/// <summary>
/// The value of a position nobody has won yet, from one player's side: a number in (0, 1), 0.5 for an even game. It is used where a rollout is cut short, so it only has to rank positions sensibly:
/// the points lead first (it is what wins), then the Pokemon's remaining HP and the Energy on the board.
/// </summary>
public static class MctsEvaluation
{
    /// <summary>The result of a finished game for `player`: 1 for a win, 0 for a loss, 0.5 for a draw.</summary>
    public static double Result(GameState state, string player) => state.WinnerId == null ? 0.5 : state.WinnerId == player ? 1.0 : 0.0;

    public static double Of(GameState state, string player, CardDatabase db, int pointsToWin)
    {
        if (state.Status == GameStatus.Finished) return Result(state, player);
        var (me, them) = (state.Player(player), state.OpponentOf(player));
        double lead = (me.Points - them.Points) / (double)pointsToWin;                       // -1 .. 1: a point is a third of the way to winning
        double hp = (Hp(me, db) - Hp(them, db)) / 300.0;                                       // a few hundred HP is on the board in a normal game
        double energy = (Energy(me) - Energy(them)) * 0.04;
        return 1.0 / (1.0 + Math.Exp(-(2.5 * lead + 1.0 * hp + energy)));
    }

    private static int Hp(PlayerState p, CardDatabase db)
    {
        int total = 0;
        foreach (var mon in p.AllBoardPokemon()) total += Math.Max(0, (db.Get(mon.DefinitionKey).Pokemon?.Hp ?? 0) - mon.Damage);
        return total;
    }

    private static int Energy(PlayerState p)
    {
        int total = 0;
        foreach (var mon in p.AllBoardPokemon()) total += mon.AttachedEnergy.Count;
        return total;
    }
}
