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
    int ToolsPerPokemon, int? MaxTurns);
