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
    /// <summary>For a Pokémon in play: the Retreat Cost the engine would charge right now (a Tool, Ability, Stadium or effect may change it); null off the board, where the printed cost is the cost.</summary>
    public int? EffectiveRetreatCost { get; init; }
    /// <summary>The Retreat Cost to draw: the engine's when it gave one, the printed cost otherwise.</summary>
    public int? ShownRetreatCost => EffectiveRetreatCost ?? RetreatCost;
    /// <summary>True when something in play changed the Retreat Cost from the printed one, so a face marks it as changed.</summary>
    public bool RetreatCostChanged => EffectiveRetreatCost is { } live && live != (RetreatCost ?? 0);
}

/// <summary>A printed ability or attack. For an attack of a Pokémon in play, <see cref="EffectiveCost"/> and <see cref="EffectiveDamage"/> are what the engine would use right now.</summary>
public sealed record CardRowPresentation(string Id, string Name, string Text,
    ImmutableArray<EnergyType> Cost, int? PrintedDamage)
{
    /// <summary>The Energy the attack asks for right now, after every cost change; null off the board, where the printed cost is the cost.</summary>
    public ImmutableArray<EnergyType>? EffectiveCost { get; init; }
    /// <summary>The printed damage plus what the attacker's own side adds right now (before Weakness and the defender's reductions); null off the board or when nothing is printed.</summary>
    public int? EffectiveDamage { get; init; }
    /// <summary>The cost to draw: the engine's when it gave one, the printed cost otherwise.</summary>
    public ImmutableArray<EnergyType> ShownCost => EffectiveCost ?? Cost;
    /// <summary>The damage to draw: the engine's when it gave one, the printed damage otherwise. Null for an attack that does none (owner, 2026-12-18); damage that something in play reduced to 0 is still drawn.</summary>
    public int? ShownDamage => (EffectiveDamage ?? PrintedDamage) is { } damage && (damage != 0 || DamageChanged) ? damage : null;
    /// <summary>True when the cost drawn differs from the printed one (in amount or types, not order).</summary>
    public bool CostChanged => EffectiveCost is { } live && !live.OrderBy(e => e).SequenceEqual(Cost.OrderBy(e => e));
    /// <summary>True when the damage drawn differs from the printed damage.</summary>
    public bool DamageChanged => EffectiveDamage is { } live && live != (PrintedDamage ?? 0);
}

public sealed record ToolFacePresentation(string DefinitionKey, string Name, string Text);
