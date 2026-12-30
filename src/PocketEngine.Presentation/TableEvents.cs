using System.Collections.Immutable;

namespace PocketEngine.Presentation;

/// <summary>What a <see cref="TableEventPresentation"/> says happened on the table.</summary>
public enum TableEventKind
{
    /// <summary>An event this App has no meaning for on the table: a table that animates shows the final board at once.</summary>
    Unknown,
    Dealt, Placed, Revealed, TurnStarted, TurnEnded, MatchEnded, Point,
    Shuffled, Drawn, DrawnToDiscard, Created, Taken, Found, Looked, HandIntoDeck, CardsIntoDeck, CardsDiscarded,
    TrainerPlayed, ToolPlayed, StadiumPlayed, TrainerReturned, StadiumReplaced, ToolAttached, ToolsReturned,
    PokemonPlayed, Evolved, Devolved, Retreated, Switched, Promoted, KnockedOut, PokemonDiscarded, PokemonReturned,
    EnergyAttached, EnergyDiscarded, EnergyMoved, EnergyChanged,
    Attack, Ability, Hit, KnockoutAvoided, Healed, DamageMoved, Coins, StatusApplied, StatusRemoved,
}

/// <summary>Where something that is not named by its card came from or goes to.</summary>
public enum TablePile { Hand, Deck, Discard, EnergyZone, EnergyDiscard }

/// <summary>
/// One thing that happened on the table, in the engine's order and as this viewer may know it: a card the viewer may not see has no id here. `EventSequence` is
/// the event's own, which a <see cref="CardMomentPresentation"/> of the same event shares.
/// </summary>
/// <param name="PlayerId">Whose cards it is about: the owner of the Pokemon, the player who draws or plays. For coins, who flips.</param>
public sealed record TableEventPresentation(int EventSequence, TableEventKind Kind, string? PlayerId)
{
    /// <summary>The Pokemon or card it is about: the one drawn, played, hit, or switched in.</summary>
    public string? CardId { get; init; }
    /// <summary>The other Pokemon: the one that went to the Bench, that the damage came from, or the card a devolved Pokemon lost.</summary>
    public string? OtherCardId { get; init; }
    /// <summary>What the card is, after this event.</summary>
    public string? DefinitionKey { get; init; }
    /// <summary>The definition of <see cref="OtherCardId"/>'s card when it is not on the board.</summary>
    public string? OtherDefinitionKey { get; init; }
    /// <summary>The player the card was taken from.</summary>
    public string? OtherPlayerId { get; init; }
    /// <summary>The cards it is about when there are several, as far as the viewer may know them.</summary>
    public ImmutableArray<string> CardIds { get; init; } = [];
    /// <summary>What each of <see cref="CardIds"/> is, in the same order, when the event says so (cards shuffled into a deck). Empty otherwise.</summary>
    public ImmutableArray<string> DefinitionKeys { get; init; } = [];
    /// <summary>How many cards, units of Energy or points; also when the cards themselves are hidden.</summary>
    public int Count { get; init; }
    /// <summary>Damage done, healed or moved.</summary>
    public int Amount { get; init; }
    /// <summary>The remaining HP a Pokemon that avoided its Knockout is left with.</summary>
    public int? RemainingHp { get; init; }
    /// <summary>The Energy's type; null when it was of several types.</summary>
    public EnergyType? Energy { get; init; }
    /// <summary>What <see cref="Energy"/> was before it changed.</summary>
    public EnergyType? EnergyBefore { get; init; }
    public ImmutableArray<StatusCondition> Statuses { get; init; } = [];
    public TablePile? From { get; init; }
    public TablePile? To { get; init; }
    /// <summary>An effect did it, not a play from the hand.</summary>
    public bool ByEffect { get; init; }
    /// <summary>For an attack: the row it is on the attacker's face (<see cref="CardRowPresentation.AttackRowId"/>); for an Ability, its row on the Pokémon's (<see cref="CardRowPresentation.AbilityRowId"/>).</summary>
    public string? RowId { get; init; }
}

/// <summary>An Item or Supporter that was played and whose effect is not over (it waits for an answer): it is in no pile until then. Public.</summary>
public sealed record ResolvingTrainerPresentation(string PlayerId, string InstanceId, string DefinitionKey);
