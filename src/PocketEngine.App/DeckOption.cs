using System.Collections.Immutable;

namespace PocketEngine.App;

/// <summary>One thing that stops a deck being played under a ruleset, with the engine's stable code (`INVALID_DECK_SIZE`, `TOO_MANY_COPIES`, ...).</summary>
public sealed record DeckProblem(string Code, string Message)
{
    /// <summary>The names of the cards the problem is about, for a client that words it itself; empty when it names none.</summary>
    public string Cards { get; init; } = "";
}

/// <summary>
/// A deck a new match can be started with, as a picker shows it. <see cref="Id"/> is the deck's file name without extension (unique in a catalog; a local
/// deck of the same name replaces the packaged one). <see cref="EnergyTypes"/> are the engine's Energy type names ("lightning"), which the client draws
/// from its theme. <see cref="Problems"/> holds, for every ruleset the catalog carries, what stops the deck being played under it: empty when it can be.
/// </summary>
public sealed record DeckOption(string Id, string DisplayName, ImmutableArray<string> EnergyTypes, int CardCount,
    ImmutableDictionary<string, ImmutableArray<DeckProblem>> Problems)
{
    /// <summary>Whether the player saved this deck on the device; false for one that came with the content.</summary>
    public bool IsSaved { get; init; }
    /// <summary>Whether this deck can start a match under <paramref name="rulesetId"/>: false for a ruleset the catalog does not carry.</summary>
    public bool IsPlayableUnder(string rulesetId) => Problems.TryGetValue(rulesetId, out var problems) && problems.IsEmpty;
}
