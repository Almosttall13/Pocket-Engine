using System.Collections.Immutable;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using PocketEngine.App;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>What the engine finds wrong with a deck, worded for the player: each of its codes has a text in Assets/Strings.</summary>
internal static class DeckWords
{
    /// <summary>What stops a deck being played under a ruleset, most of it as what is still missing; empty when nothing does.</summary>
    public static IEnumerable<string> Problems(TableContext table, DeckOption deck, string ruleset)
    {
        if (table.Session is not { } session) return [];
        var problems = deck.Problems.GetValueOrDefault(ruleset, []);
        var limits = session.DeckLimits(ruleset);
        return problems.GroupBy(p => p.Code).Select(same => same.Key switch
        {
            "DECK_UNREADABLE" => table.T("deck-damaged"),
            "DECK_UNRESOLVED" when same.First().Cards.Length > 0 => Say(table, "deck-missing-cards", same.First().Cards),
            "INVALID_DECK_SIZE" => Say(table, "deck-size", deck.CardCount, limits.Size),
            "TOO_MANY_COPIES" => Say(table, "deck-copies", limits.MaxCopies, Names(table, same)),
            "NO_BASIC_IN_DECK" => table.T("deck-no-basic"),
            "INVALID_DECK_ENERGY_TYPES" => table.T(deck.EnergyTypes.IsEmpty ? "deck-no-energy" : "deck-much-energy"),
            _ => table.T("deck-unplayable"),
        }).Distinct();
    }

    /// <summary>What is pointed out about a deck although it can be played.</summary>
    public static IEnumerable<string> Warnings(TableContext table, DeckOption deck) =>
        deck.Warnings.GroupBy(w => w.Code).Select(same => Say(table, "deck-no-evolution", Names(table, same)));

    private static string Names(TableContext table, IEnumerable<DeckProblem> problems) =>
        string.Join(", ", problems.Select(p => p.CardKey is { } key ? table.Session!.CardName(key, table.Spanish) : p.Cards));

    public static string Say(TableContext table, string key, params object[] values) => string.Format(CultureInfo.InvariantCulture, table.T(key), values);

    /// <summary>A deck's Energy types, for its icons. What is no Energy type is left out.</summary>
    public static IEnumerable<EnergyType> Energy(IEnumerable<string> types) =>
        types.Select(t => Enum.TryParse<EnergyType>(t, ignoreCase: true, out var type) && Enum.IsDefined(type) ? (EnergyType?)type : null).OfType<EnergyType>();

    /// <summary>The icons in a row.</summary>
    public static StackPanel Icons(IEnumerable<string> types, double size)
    {
        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        foreach (var type in Energy(types)) icons.Children.Add(SemanticIcons.Energy(type, size));
        return icons;
    }
}
