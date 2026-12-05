using System.Collections.Immutable;

namespace PocketEngine.Presentation;

/// <summary>Printed display data, not rules or permission to execute an action.</summary>
public sealed record CardFacePresentation(string Name, string Kind, string Stage,
    int? PrintedHp, ImmutableArray<EnergyType> Types, string? EvolvesFrom, string? Weakness,
    int? RetreatCost, ImmutableArray<CardRowPresentation> Attacks, ImmutableArray<CardRowPresentation> Abilities,
    string RulesText, ImmutableArray<ToolFacePresentation> Tools, int EvolutionStackCount);

public sealed record CardRowPresentation(string Id, string Name, string Text,
    ImmutableArray<EnergyType> Cost, int? PrintedDamage);

public sealed record ToolFacePresentation(string DefinitionKey, string Name, string Text);
