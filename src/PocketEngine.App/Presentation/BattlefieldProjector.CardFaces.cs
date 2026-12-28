using System.Collections.Immutable;
using PocketEngine.Model;

namespace PocketEngine.App.Presentation;

public sealed partial class BattlefieldProjector
{
    private CardFacePresentation Face(string key, CardView? instance)
    {
        var definition = cards.Get(key);
        // A Trainer's Pokémon-shaped data applies only while it is in play.
        var pokemon = definition.Pokemon ?? (instance?.MaxHp != null ? definition.Trainer?.PlayAsPokemon : null);
        var trainer = definition.Trainer;
        return new CardFacePresentation(Resolve(definition.DisplayName, definition.Name),
            definition.CardType?.ToString() ?? "Card", pokemon?.Stage.ToString() ?? trainer?.Kind.ToString() ?? "",
            pokemon?.Hp, pokemon?.Types.Select(type => PresentationAdapter.ToView(EnergyTypes.Parse(type))).ToImmutableArray() ?? [],
            pokemon?.EvolvesFrom, pokemon?.Weakness is { } weakness ? PresentationAdapter.ToView(EnergyTypes.Parse(weakness)) : null, pokemon?.RetreatCost,
            pokemon?.Attacks.Select(attack => AttackRow(attack, instance)).ToImmutableArray() ?? [],
            (pokemon?.Abilities ?? []).Concat(trainer?.Ability is { } ability ? [ability] : [])
                .Select(ability => new CardRowPresentation(CardRowPresentation.AbilityRowId(ability.Id), Resolve(ability.Name),
                    Resolve(ability.Text, ability.Description ?? ""), [], null)).ToImmutableArray(),
            Resolve(trainer?.Text), instance?.AttachedTools.Select(tool =>
            {
                var attached = cards.Get(tool);
                return new ToolFacePresentation(tool, Resolve(attached.DisplayName, attached.Name), Resolve(attached.Trainer?.Text));
            }).ToImmutableArray() ?? [], instance?.Under.Count ?? 0)
        {
            WeaknessBonus = pokemon?.Weakness != null ? _weaknessBonus : null,
            Traits = Traits(pokemon),
            EffectiveRetreatCost = pokemon != null ? instance?.RetreatCost : null,
            GrantedAttacks = GrantedAttacks(instance),
        };
    }

    /// <summary>The attacks a Pokémon in play may use from the cards it evolved from, as the engine lists them (Celebi's Time Recall, Memory Light): rows of their own, after its printed attacks.</summary>
    private ImmutableArray<CardRowPresentation> GrantedAttacks(CardView? instance)
    {
        if (instance == null) return [];
        var rows = ImmutableArray.CreateBuilder<CardRowPresentation>();
        foreach (var live in instance.Attacks)
        {
            if (live.FromCardKey is not { } from || !cards.Has(from) || cards.Get(from) is not { } source
                || source.InPlayPokemon?.Attacks.FirstOrDefault(a => a.Id == live.AttackId) is not { } attack) continue;
            rows.Add(AttackRow(attack, instance, from) with { FromName = Resolve(source.DisplayName, source.Name) });
        }
        return rows.ToImmutable();
    }

    /// <summary>An attack row: printed values, and for a Pokémon in play the engine's current cost and damage for it (matched by attack id).</summary>
    private CardRowPresentation AttackRow(AttackDefinition attack, CardView? instance, string? fromCardKey = null)
    {
        var row = new CardRowPresentation(CardRowPresentation.AttackRowId(attack.Id, fromCardKey), Resolve(attack.Name), Resolve(attack.Text),
            attack.Cost.Select(type => PresentationAdapter.ToView(EnergyTypes.Parse(type))).ToImmutableArray(), attack.Damage) { FromCardKey = fromCardKey, DamagePer = DamagePer(attack) };
        if (instance?.Attacks.FirstOrDefault(a => a.AttackId == attack.Id && a.FromCardKey == fromCardKey) is not { } live) return row;
        return row with
        {
            EffectiveCost = live.Cost.Select(PresentationAdapter.ToView).ToImmutableArray(),
            EffectiveDamage = live.Damage,
        };
    }

    /// <summary>
    /// What an attack with no damage of its own does for each thing its effect counts (a heads, an Energy, a Benched Pokémon), when that is one figure: Suicune ex counts both
    /// Benches at 20 each. Null when the attack prints damage, when no effect of it grows its damage, and when the figures differ or come from a table.
    /// </summary>
    private static int? DamagePer(AttackDefinition attack)
    {
        if (attack.Damage is not (null or 0)) return null;
        var rates = attack.Effects.Where(e => e.Type == "VariableDamage").Select(e => e is { Amounts: null, Condition: null or { Count: 0 }, Per: not null } ? e.Amount?.Number : null).Distinct().ToArray();
        return rates is [> 0 and var rate] ? (int)rate : null;
    }

    private static ImmutableArray<string> Traits(PokemonDefinition? pokemon)
    {
        if (pokemon == null) return [];
        var traits = ImmutableArray.CreateBuilder<string>();
        if (pokemon.KnockoutPoints is >= 3) traits.Add("mega-ex");
        else if (pokemon.KnockoutPoints is 2) traits.Add("ex");
        foreach (var tag in pokemon.Tags ?? []) traits.Add(tag);
        return traits.ToImmutable();
    }

    private string Resolve(LocalizedText? text, string fallback = "")
    {
        if (text != null)
        {
            string language = Culture.TwoLetterISOLanguageName;
            if (text.Values.TryGetValue(language, out var localized) && !string.IsNullOrWhiteSpace(localized)) return localized;
            if (text.Values.TryGetValue("en", out var english) && !string.IsNullOrWhiteSpace(english)) return english;
        }
        return fallback;
    }
}
