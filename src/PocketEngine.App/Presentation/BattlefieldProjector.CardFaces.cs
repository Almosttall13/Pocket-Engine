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
            pokemon?.EvolvesFrom, pokemon?.Weakness, pokemon?.RetreatCost,
            pokemon?.Attacks.Select(attack => new CardRowPresentation("attack:" + attack.Id,
                Resolve(attack.Name), Resolve(attack.Text), attack.Cost.Select(type => PresentationAdapter.ToView(EnergyTypes.Parse(type))).ToImmutableArray(), attack.Damage)).ToImmutableArray() ?? [],
            (pokemon?.Abilities ?? []).Concat(trainer?.Ability is { } ability ? [ability] : [])
                .Select(ability => new CardRowPresentation("ability:" + ability.Id, Resolve(ability.Name),
                    Resolve(ability.Text, ability.Description ?? ""), [], null)).ToImmutableArray(),
            Resolve(trainer?.Text), instance?.AttachedTools.Select(tool =>
            {
                var attached = cards.Get(tool);
                return new ToolFacePresentation(tool, Resolve(attached.DisplayName, attached.Name), Resolve(attached.Trainer?.Text));
            }).ToImmutableArray() ?? [], instance?.Under.Count ?? 0);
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
