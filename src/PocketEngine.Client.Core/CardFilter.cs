using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>
/// What the card browser is asked to list (Milestone 8 B3). Choices of one group widen each other (Fire or Water), and the groups narrow each other
/// (Fire, and Basic). The choices a player gets come from the cards themselves (<see cref="CardFacets"/>), so a new set or type needs nothing here.
/// </summary>
public sealed record CardFilter
{
    public static readonly CardFilter None = new();
    /// <summary>Part of the name, in the language of the list. Every word has to be in it, in any order; accents and capitals don't matter.</summary>
    public string Text { get; init; } = "";
    /// <summary>"Pokemon", "Trainer", as the face's kind says.</summary>
    public ImmutableHashSet<string> Kinds { get; init; } = [];
    public ImmutableHashSet<EnergyType> Types { get; init; } = [];
    /// <summary>A Pokémon's stage or a Trainer's kind, as the face says it: "Basic", "Supporter".</summary>
    public ImmutableHashSet<string> Stages { get; init; } = [];
    /// <summary>Only Pokémon ex, Mega ex included.</summary>
    public bool Ex { get; init; }
    public ImmutableHashSet<string> Sets { get; init; } = [];

    /// <summary>How many choices are made, the text left out.</summary>
    public int Choices => Kinds.Count + Types.Count + Stages.Count + (Ex ? 1 : 0) + Sets.Count;

    public ImmutableArray<LibraryCard> Apply(IEnumerable<LibraryCard> cards)
    {
        string[] words = Plain(Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return [.. cards.Where(card => Matches(card, words))];
    }

    private bool Matches(LibraryCard card, string[] words)
    {
        if (card.Card.Face is not { } face) return false;
        if (!Kinds.IsEmpty && !Kinds.Contains(face.Kind) || !Stages.IsEmpty && !Stages.Contains(face.Stage) || !Sets.IsEmpty && !Sets.Contains(card.SetId)) return false;
        if (!Types.IsEmpty && !face.Types.Any(Types.Contains) || Ex && !IsEx(face)) return false;
        if (words.Length == 0) return true;
        string name = Plain(face.Name);
        return words.All(word => name.Contains(word, StringComparison.Ordinal));
    }

    internal static bool IsEx(CardFacePresentation face) => face.Traits.Any(trait => trait is "ex" or "mega-ex");

    /// <summary>Small letters without accents, and the two kinds of apostrophe as one.</summary>
    internal static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (char letter in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark) plain.Append(letter == '’' ? '\'' : char.ToLowerInvariant(letter));
        return plain.ToString();
    }

    /// <summary>The set with <paramref name="item"/> put in, or taken out when it was in.</summary>
    public static ImmutableHashSet<T> Toggle<T>(ImmutableHashSet<T> set, T item) => set.Contains(item) ? set.Remove(item) : set.Add(item);
}

/// <summary>What there is to filter a list of cards by, each in the order it is offered in.</summary>
public sealed record CardFacets(ImmutableArray<EnergyType> Types, ImmutableArray<string> PokemonStages, ImmutableArray<string> TrainerKinds, ImmutableArray<string> Sets)
{
    public const string Pokemon = "Pokemon", Trainer = "Trainer";
    public static CardFacets Of(IReadOnlyCollection<LibraryCard> cards)
    {
        var faces = cards.Select(c => c.Card.Face).OfType<CardFacePresentation>().ToArray();
        return new([.. faces.SelectMany(f => f.Types).Distinct().Order()],
            [.. faces.Where(f => f.Kind == Pokemon).Select(f => f.Stage).Distinct().Order(StringComparer.Ordinal)],
            [.. faces.Where(f => f.Kind == Trainer).Select(f => f.Stage).Distinct().Order(StringComparer.Ordinal)],
            [.. cards.Select(c => c.SetId).Distinct(StringComparer.Ordinal)]);
    }
}
