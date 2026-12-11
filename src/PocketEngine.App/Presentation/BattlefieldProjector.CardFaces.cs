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
                .Select(ability => new CardRowPresentation("ability:" + ability.Id, Resolve(ability.Name),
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
        };
    }

    /// <summary>An attack row: printed values, and for a Pokémon in play the engine's current cost and damage for it (matched by attack id).</summary>
    private CardRowPresentation AttackRow(AttackDefinition attack, CardView? instance)
    {
        var row = new CardRowPresentation("attack:" + attack.Id, Resolve(attack.Name), Resolve(attack.Text),
            attack.Cost.Select(type => PresentationAdapter.ToView(EnergyTypes.Parse(type))).ToImmutableArray(), attack.Damage);
        if (instance?.Attacks.FirstOrDefault(a => a.AttackId == attack.Id) is not { } live) return row;
        return row with
        {
            EffectiveCost = live.Cost.Select(PresentationAdapter.ToView).ToImmutableArray(),
            EffectiveDamage = live.Damage,
        };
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
