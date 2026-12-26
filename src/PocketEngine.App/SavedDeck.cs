using System.Collections.Immutable;
using PocketEngine.Engine;

namespace PocketEngine.App;

/// <summary>
/// One line of a deck: the card's definition key ("A1:A1-206", as <see cref="PocketEngine.Presentation.CardPresentation.DefinitionKey"/>), its English name and the
/// number of copies. <see cref="Known"/> is false for a card this version does not have; it is kept, so saving the deck again does not lose it.
/// </summary>
public sealed record DeckCard(string Key, string Name, int Count, bool Known = true);

/// <summary>What a deck holds, for showing and editing it. <see cref="EnergyTypes"/> are the engine's names ("lightning").</summary>
public sealed record DeckContents(string Name, ImmutableArray<string> EnergyTypes, ImmutableArray<DeckCard> Cards);

/// <summary>A deck the player saved: how a picker shows it, and what it holds (null when its file cannot be read).</summary>
public sealed class SavedDeck
{
    internal SavedDeck(DeckOption option, DeckContents? contents, DeckList? definition) { Option = option; Contents = contents; Definition = definition; }
    public DeckOption Option { get; }
    public DeckContents? Contents { get; }
    /// <summary>The definition a match is dealt from; null when the deck cannot be read or a card in it is unknown.</summary>
    internal DeckList? Definition { get; }
}
