using System.Collections.Immutable;

namespace PocketEngine.Presentation;

/// <summary>Printed display data, not rules or permission to execute an action.</summary>
/// <param name="Stage">"Basic", "Stage1" or "Stage2" for a Pokémon; the Trainer kind ("Item", "Supporter", "Tool", "Stadium") for a Trainer.</param>
/// <param name="Weakness">The Energy type this Pokémon is weak to, so a face can draw its symbol; null when it has none.</param>
public sealed record CardFacePresentation(string Name, string Kind, string Stage,
    int? PrintedHp, ImmutableArray<EnergyType> Types, string? EvolvesFrom, EnergyType? Weakness,
    int? RetreatCost, ImmutableArray<CardRowPresentation> Attacks, ImmutableArray<CardRowPresentation> Abilities,
    string RulesText, ImmutableArray<ToolFacePresentation> Tools, int EvolutionStackCount)
{
    /// <summary>Damage the ruleset adds when the Weakness applies (pocket rules: 20); null when the projector was not given a ruleset.</summary>
    public int? WeaknessBonus { get; init; }
    /// <summary>Printed traits that change how the face is framed: "ex" or "mega-ex" (from the card's Knock Out points) and the card's tags.</summary>
    public ImmutableArray<string> Traits { get; init; } = [];
}

public sealed record CardRowPresentation(string Id, string Name, string Text,
    ImmutableArray<EnergyType> Cost, int? PrintedDamage);

public sealed record ToolFacePresentation(string DefinitionKey, string Name, string Text);
