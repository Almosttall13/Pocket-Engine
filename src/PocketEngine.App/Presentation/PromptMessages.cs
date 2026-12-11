using System.Collections.Immutable;
using PocketEngine.Model;

namespace PocketEngine.App.Presentation;

/// <summary>Turns the engine's <see cref="ChoicePrompt"/> into a <see cref="MessageRef"/> the resolver words in its language.</summary>
internal static class PromptMessages
{
    /// <summary>
    /// The prompt as a message; <paramref name="english"/> (the engine's own sentence) when the engine gave no key, named one the App does not know,
    /// or gave arguments that do not fit the key's template, so a new engine prompt still reads in English instead of failing.
    /// </summary>
    public static MessageRef? Message(ChoicePrompt? prompt, string? english, EnglishTextResolver resolver)
    {
        MessageRef? fallback = string.IsNullOrWhiteSpace(english) ? null : MessageRef.Create("content.text", new TextArgument("text", english));
        if (prompt == null) return fallback;
        if (prompt.Key == ChoicePrompt.TextKey)
            return prompt.Text is { } text && Name("text", text, english ?? "") is { } authored && !string.IsNullOrWhiteSpace(authored.Text)
                ? MessageRef.Create("content.text", authored) : fallback;
        if (!EnglishTextResolver.Templates.ContainsKey(prompt.Key)) return fallback;
        try
        {
            var message = new MessageRef(prompt.Key, [.. (prompt.Args ?? []).Select(arg => Argument(arg, resolver))]);
            resolver.Resolve(message); // the arguments must fit the template
            return message;
        }
        catch (Exception error) when (error is InvalidDataException or FormatException or ArgumentException) { return fallback; }
    }

    public static LocalizedNameArgument Name(string name, LocalizedText text, string fallback) =>
        new(name, text.Values.TryGetValue("en", out var english) && !string.IsNullOrWhiteSpace(english) ? english : text.Values.Values.FirstOrDefault() ?? fallback,
            text.Values.ToImmutableDictionary(StringComparer.Ordinal));

    private static MessageArgument Argument(PromptArg arg, EnglishTextResolver resolver) => arg.Kind switch
    {
        PromptArg.NumberKind => new NumberArgument(arg.Name, long.Parse(arg.Value, System.Globalization.CultureInfo.InvariantCulture)),
        PromptArg.EnergyKind when EnergyTypes.IsKnown(arg.Value) => new EnergyArgument(arg.Name, PresentationAdapter.ToView(EnergyTypes.Parse(arg.Value))),
        PromptArg.KindsKind => new TextArgument(arg.Name, Kinds(arg.Value, resolver)),
        PromptArg.NameKind when arg.Localized is { } localized => Name(arg.Name, localized, arg.Value),
        _ => new TextArgument(arg.Name, arg.Value),
    };

    /// <summary>"pokemon|card" in this language: each kind from the catalog's `kind.*`, joined by its `list.or` (" or ").</summary>
    public static string Kinds(string kinds, EnglishTextResolver resolver) =>
        string.Join(resolver.Named("list.or", " or "), kinds.Split('|').Select(kind => resolver.Named("kind." + kind, kind)));
}
