using PocketEngine.Model;

namespace PocketEngine.Actions;

/// <summary>
/// Enumerates every PlayerAction currently legal for a given player in a
/// given game. This is the other half of the "no game logic outside
/// the engine" contract: a UI needs to know which buttons to show, an AI
/// needs to know its options, and neither should have to reimplement energy
/// cost math, turn restrictions, or status-condition blocking to find out -
/// they ask the engine.
///
/// RulesEngine implements this directly (rather than a separate class with
/// its own copy of CardDatabase/Ruleset) specifically so the SAME internal
/// helpers back both "is this legal" (here) and "do this" (PerformAction),
/// eliminating the class of bug where a generator and an executor quietly
/// drift apart on what counts as legal.
/// </summary>
public interface IActionGenerator
{
    /// <summary>
    /// Legal actions for `playerId` in the current game right now. Returns an empty
    /// list if the game isn't in progress, if it isn't this player's turn to
    /// act, or if a pending promotion/forced-switch belongs to the other
    /// player. Does not include SetupPlacementAction - pre-game placement is
    /// a single compound choice among a combinatorial set of hand
    /// subsets, not a small enumerable action set.
    /// </summary>
    IReadOnlyList<PlayerAction> GenerateLegalActions(string playerId);
}
