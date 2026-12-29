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

    /// <summary>
    /// <see cref="Of"/> with what is about to happen (<see cref="EvaluationKind.Board"/>). Printed numbers only: a card's effects, and Abilities, are left to the playouts.
    /// The weights are rounded from how well each part foretold the winner of 3,000 simulated games between two rule-based players (docs/client/roadmap/milestone-10-stronger-opponent.md);
    /// by far the most telling is who can Knock Out the other's Active Pokemon next.
    /// </summary>
    public static double OfBoard(GameState state, string player, CardDatabase db, int pointsToWin)
    {
        if (state.Status == GameStatus.Finished) return Result(state, player);
        var (me, them) = (state.Player(player), state.OpponentOf(player));
        bool myTurn = state.ActivePlayerId == player;
        double value = Side(me, db, pointsToWin) - Side(them, db, pointsToWin)
            + (myTurn ? 1 : -1) * (2.2 * KnockOut(myTurn ? me : them, myTurn ? them : me, onTurn: true) - 0.85 * KnockOut(myTurn ? them : me, myTurn ? me : them, onTurn: false));
        return 1.0 / (1.0 + Math.Exp(-value));

        // What the attacker's Active would score by Knocking Out the other's, as a share of the points it still needs; 0 when it cannot.
        double KnockOut(PlayerState attacker, PlayerState defender, bool onTurn)
        {
            if (attacker.Active is not { } from || defender.Active is not { } to || db.Get(from.DefinitionKey).InPlayPokemon is not { } attacking || db.Get(to.DefinitionKey).InPlayPokemon is not { } defending) return 0;
            int left = defending.Hp - to.Damage, bonus = defending.Weakness != null && attacking.Types.Contains(defending.Weakness) ? WeaknessBonus : 0;
            int toAttach = onTurn && attacker.HasAttachedEnergyThisTurn ? 0 : 1; // the Energy of the turn, if it is still to come
            foreach (var attack in attacking.Attacks)
                if (attack.Damage is > 0 and var damage && damage + bonus >= left && EnergyMissing(from, attack) <= toAttach)
                    return Math.Min(1.0, (defending.KnockoutPoints ?? 1) / (double)Math.Max(1, pointsToWin - attacker.Points));
            return 0;
        }
    }

    private const int WeaknessBonus = 20;

    /// <summary>What one player has, whoever's turn it is.</summary>
    private static double Side(PlayerState p, CardDatabase db, int pointsToWin)
    {
        double value = 2.2 * p.Points / pointsToWin + 0.05 * p.Hand.Count;
        foreach (var mon in p.AllBoardPokemon())
        {
            if (db.Get(mon.DefinitionKey).InPlayPokemon is not { } printed) continue;
            int left = Math.Max(0, printed.Hp - mon.Damage);
            value += 0.7 * left / 300.0 + 0.05 * mon.AttachedEnergy.Count + (mon.Under.Count > 0 ? 0.2 : 0)
                - 1.1 * (printed.KnockoutPoints ?? 1) * Math.Min(1.0, mon.Damage / (double)Math.Max(1, printed.Hp)) / pointsToWin; // a hurt ex gives away more than a hurt Basic
            if (mon == p.Active) value += 0.45 * Readiness(mon, printed);
        }
        return value;
    }

    /// <summary>The damage of the best attack in hundreds (at most 2), halved for each Energy it still needs. An attack without printed damage counts as a weak one.</summary>
    private static double Readiness(CardInstance mon, PokemonDefinition printed)
    {
        double best = 0;
        foreach (var attack in printed.Attacks) best = Math.Max(best, Math.Max(20, attack.Damage ?? 0) / 100.0 * Math.Pow(0.5, EnergyMissing(mon, attack)));
        return Math.Min(best, 2);
    }

    /// <summary>How many more Energy the printed cost needs, whatever their types.</summary>
    private static int EnergyMissing(CardInstance mon, AttackDefinition attack)
    {
        int missing = 0, colorless = 0, spare = mon.AttachedEnergy.Count;
        Span<bool> used = stackalloc bool[spare];
        foreach (string type in attack.Cost)
        {
            if (type == "colorless") { colorless++; continue; }
            int found = -1;
            for (int i = 0; i < used.Length && found < 0; i++) if (!used[i] && mon.AttachedEnergy[i] == type) found = i;
            if (found < 0) missing++; else { used[found] = true; spare--; }
        }
        return missing + Math.Max(0, colorless - spare);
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
