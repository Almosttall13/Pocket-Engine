using System.Collections.Immutable;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>
/// Whether two projections of a card draw the same (Milestone 4 B4): the table keeps a card's tile across publications while this holds, and
/// draws a new one when it does not. Records compare their arrays by reference, and every publication projects new arrays, so this compares
/// them by content. Every property that a face or tile can show is compared; a portable test fails when a property is added to these records
/// without being compared here. <see cref="CardPresentation.DescriptionMessage"/> is not: it is where <see cref="CardPresentation.Description"/>
/// came from, and the faces draw the text, which is compared.
/// </summary>
public static class CardEquality
{
    public static bool Same(CardPresentation? a, CardPresentation? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        return a.InstanceId == b.InstanceId && a.DefinitionKey == b.DefinitionKey && a.Name == b.Name && a.ArtworkKey == b.ArtworkKey
            && a.Description == b.Description && a.MaxHp == b.MaxHp && a.Damage == b.Damage
            && Seq(a.AttachedEnergy, b.AttachedEnergy) && Seq(a.StatusConditions, b.StatusConditions) && Seq(a.AttachedTools, b.AttachedTools)
            && Seq(a.StandingEffects, b.StandingEffects) && Same(a.Face, b.Face);
    }

    public static bool Same(CardFacePresentation? a, CardFacePresentation? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        return a.Name == b.Name && a.Kind == b.Kind && a.Stage == b.Stage && a.PrintedHp == b.PrintedHp && Seq(a.Types, b.Types)
            && a.EvolvesFrom == b.EvolvesFrom && a.Weakness == b.Weakness && a.RetreatCost == b.RetreatCost
            && Seq(a.Attacks, b.Attacks, Same) && Seq(a.GrantedAttacks, b.GrantedAttacks, Same) && Seq(a.Abilities, b.Abilities, Same) && a.RulesText == b.RulesText
            && Seq(a.Tools, b.Tools, (x, y) => x == y) && a.EvolutionStackCount == b.EvolutionStackCount
            && a.WeaknessBonus == b.WeaknessBonus && Seq(a.Traits, b.Traits) && a.EffectiveRetreatCost == b.EffectiveRetreatCost;
    }

    public static bool Same(CardRowPresentation? a, CardRowPresentation? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        return a.Id == b.Id && a.Name == b.Name && a.Text == b.Text && Seq(a.Cost, b.Cost) && a.PrintedDamage == b.PrintedDamage && a.DamagePer == b.DamagePer
            && (a.EffectiveCost is { } x ? b.EffectiveCost is { } y && Seq(x, y) : b.EffectiveCost is null) && a.EffectiveDamage == b.EffectiveDamage
            && a.FromCardKey == b.FromCardKey && a.FromName == b.FromName;
    }

    private static bool Seq<T>(ImmutableArray<T> a, ImmutableArray<T> b) => Seq(a, b, (x, y) => EqualityComparer<T>.Default.Equals(x, y));

    private static bool Seq<T>(ImmutableArray<T> a, ImmutableArray<T> b, Func<T, T, bool> same)
    {
        if (a.IsDefaultOrEmpty || b.IsDefaultOrEmpty) return a.IsDefaultOrEmpty == b.IsDefaultOrEmpty;
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (!same(a[i], b[i])) return false;
        return true;
    }
}
