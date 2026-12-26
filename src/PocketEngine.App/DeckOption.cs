using System.Collections.Immutable;

namespace PocketEngine.App;

/// <summary>One thing that stops a deck being played under a ruleset, with the engine's stable code (`INVALID_DECK_SIZE`, `TOO_MANY_COPIES`, ...).</summary>
public sealed record DeckProblem(string Code, string Message)
{
    /// <summary>The names of the cards the problem is about, for a client that words it itself; empty when it names none.</summary>
    public string Cards { get; init; } = "";
    /// <summary>The key of the card the problem is about, when it is one this version has: <see cref="PreparedMatchCatalog.CardName"/> says it in the player's language.</summary>
    public string? CardKey { get; init; }
}

/// <summary>What a ruleset asks of a deck, for a deck builder to show and offer. Whether a deck keeps to it, the engine's checks say (<see cref="DeckOption.Problems"/>).</summary>
/// <param name="EnergyTypes">The types an Energy Zone can make, by the engine's names.</param>
public sealed record DeckLimits(int Size, int MaxCopies, int MaxEnergyTypes, ImmutableArray<string> EnergyTypes);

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
    /// <summary>What a deck builder points out although it stops no match, the same under every ruleset: `NOTHING_TO_EVOLVE_FROM`.</summary>
    public ImmutableArray<DeckProblem> Warnings { get; init; } = [];
    /// <summary>Whether this deck can start a match under <paramref name="rulesetId"/>: false for a ruleset the catalog does not carry.</summary>
    public bool IsPlayableUnder(string rulesetId) => Problems.TryGetValue(rulesetId, out var problems) && problems.IsEmpty;
}
