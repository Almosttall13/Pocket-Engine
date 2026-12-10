namespace PocketEngine.Presentation;

/// <summary>
/// The shape of the table, as the match's ruleset describes it. A client draws its zones and counters from this record instead of
/// assuming one ruleset: the number of Bench slots, the points target, the hand limit and which optional zones exist all come from
/// the ruleset's JSON, so a new ruleset changes the table without a client change.
/// </summary>
/// <param name="RulesetId">The ruleset the match is played under.</param>
/// <param name="BenchCapacity">Bench slots per player (`board.benchSize`).</param>
/// <param name="PointsToWin">Points a player needs to win (`win.pointsToWin`).</param>
/// <param name="HandLimit">The most cards a hand holds, or null for no limit (`hand.maxSize`).</param>
/// <param name="EnergyPreview">Whether each Energy Zone shows the type it generates next turn (`turn.energyPreview`).</param>
/// <param name="HasStadium">Whether Stadium cards can be played, so the table has a Stadium zone (`turn.stadiumsPerTurn` above 0).</param>
/// <param name="ToolsPerPokemon">The most Tools one Pokémon can hold (`board.toolsPerPokemon`).</param>
/// <param name="MaxTurns">The turn limit, or null for none (`turn.maxTurns`).</param>
public sealed record TableShape(string RulesetId, int BenchCapacity, int PointsToWin, int? HandLimit, bool EnergyPreview, bool HasStadium,
    int ToolsPerPokemon, int? MaxTurns)
{
    /// <summary>What the ruleset allows on the first turns (`turn` block); null when the table was made without a ruleset.</summary>
    public FirstTurnRules? FirstTurn { get; init; }
}

/// <summary>
/// The ruleset's first-turn rules, for a client to say what a player cannot do on their first turn. Each is the ruleset's own value; the
/// engine enforces them through what it offers, and these only explain it.
/// </summary>
/// <param name="GeneratesEnergy">Whether the Energy Zone makes Energy on the game's first turn (`turn.firstTurnGeneratesEnergy`).</param>
/// <param name="FirstPlayerCanAttack">Whether the player going first may attack on turn 1 (`turn.firstPlayerCanAttack`).</param>
/// <param name="FirstPlayerDraws">Whether the player going first draws on turn 1 (`turn.firstPlayerDrawsOnFirstTurn`).</param>
/// <param name="CanEvolve">Whether a player may evolve on their own first turn (`turn.canEvolveOnOwnFirstTurn`).</param>
public sealed record FirstTurnRules(bool GeneratesEnergy, bool FirstPlayerCanAttack, bool FirstPlayerDraws, bool CanEvolve);
