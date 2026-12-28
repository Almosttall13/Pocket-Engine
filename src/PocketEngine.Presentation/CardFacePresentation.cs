using System.Collections.Immutable;
using System.Globalization;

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
    /// <summary>
    /// For a Pokémon in play: the attacks it may also use right now that are printed on the cards it evolved from (Celebi's Time Recall, Memory Light), most recent
    /// form first, each with <see cref="CardRowPresentation.FromCardKey"/> and <see cref="CardRowPresentation.FromName"/> set. Not printed on this card, so a printed
    /// face leaves them out; the Active's action rows draw them after its own attacks. Empty off the board and when nothing grants any.
    /// </summary>
    public ImmutableArray<CardRowPresentation> GrantedAttacks { get; init; } = [];
}

/// <summary>A printed ability or attack. For an attack of a Pokémon in play, <see cref="EffectiveCost"/> and <see cref="EffectiveDamage"/> are what the engine would use right now.</summary>
public sealed record CardRowPresentation(string Id, string Name, string Text,
    ImmutableArray<EnergyType> Cost, int? PrintedDamage)
{
    /// <summary>The Energy the attack asks for right now, after every cost change; null off the board, where the printed cost is the cost.</summary>
    public ImmutableArray<EnergyType>? EffectiveCost { get; init; }
    /// <summary>The printed damage plus what the attacker's own side adds right now (before Weakness and the defender's reductions); null off the board or when nothing is printed.</summary>
    public int? EffectiveDamage { get; init; }
    /// <summary>For an attack that prints no damage but does this much for each thing it counts ("50 damage for each heads"): that figure; null for every other attack.</summary>
    public int? DamagePer { get; init; }
    /// <summary>The cost to draw: the engine's when it gave one, the printed cost otherwise.</summary>
    public ImmutableArray<EnergyType> ShownCost => EffectiveCost ?? Cost;
    /// <summary>The damage to draw: the engine's when it gave one, the printed damage otherwise. Null for an attack that does none (owner, 2026-12-18); damage that something in play reduced to 0 is still drawn.</summary>
    public int? ShownDamage => (EffectiveDamage ?? PrintedDamage) is { } damage && (damage != 0 || DamageChanged) ? damage : null;
    /// <summary>The damage as a face or an action row writes it: "70", or "50×" for damage that is counted (<see cref="DamagePer"/>). Null for an attack that does none, or that hits other targets than the Defending Pokémon.</summary>
    public string? ShownDamageText => Written(ShownDamage);
    /// <summary>The same for the printed card, which never shows what is in force now.</summary>
    public string? PrintedDamageText => Written(PrintedDamage is 0 ? null : PrintedDamage);
    private string? Written(int? damage) => damage?.ToString(CultureInfo.InvariantCulture) ?? (DamagePer is { } per ? per.ToString(CultureInfo.InvariantCulture) + "×" : null);
    /// <summary>True when the cost drawn differs from the printed one (in amount or types, not order).</summary>
    public bool CostChanged => EffectiveCost is { } live && !live.OrderBy(e => e).SequenceEqual(Cost.OrderBy(e => e));
    /// <summary>True when the damage drawn differs from the printed damage.</summary>
    public bool DamageChanged => EffectiveDamage is { } live && live != (PrintedDamage ?? 0);
    /// <summary>For an attack printed on a card the Pokémon evolved from (<see cref="CardFacePresentation.GrantedAttacks"/>): that card's key; null for a row of the card's own.</summary>
    public string? FromCardKey { get; init; }
    /// <summary>The display name of <see cref="FromCardKey"/>'s card, for "from Larvitar"; null for a row of the card's own.</summary>
    public string? FromName { get; init; }

    /// <summary>
    /// The row id of an attack: "attack:" and its id for an attack on the card's own face, "attack:" + the card it is printed on + "/" + its id for one used from a card
    /// the Pokémon evolved from, so the two never share an id. Action rows, offers (<c>ActionPresentation.DisplayRowId</c>) and refusals (<c>UnavailableRowPresentation.RowId</c>) all use it.
    /// </summary>
    public static string AttackRowId(string attackId, string? fromCardKey) => fromCardKey == null ? "attack:" + attackId : "attack:" + fromCardKey + "/" + attackId;
    /// <summary>The row id of an Ability on the card's face.</summary>
    public static string AbilityRowId(string abilityId) => "ability:" + abilityId;
}

public sealed record ToolFacePresentation(string DefinitionKey, string Name, string Text);
