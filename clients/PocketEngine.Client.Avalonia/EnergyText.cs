using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Card text with its Energy types drawn as Energy icons, as on a printed card: a bracketed letter ("[G]", "[ L ]"; the letters of
/// energy-types.json) becomes the icon, and so does a type's name next to the word Energy ("a Grass Energy", "Energía Planta", "Energía de tipo Planta"). The word
/// Energy stays. Text the card marks as italic (<see cref="CardMarkup"/>) is drawn in italics.
/// </summary>
public static partial class EnergyText
{
    private static readonly Lazy<Dictionary<string, EnergyType>> Letters = new(() =>
        ClientContent.EnergyTypes.ToDictionary(p => p.Value.Letter, p => p.Key, StringComparer.Ordinal));

    private static Regex Pattern()
    {
        string Names(string locale) => string.Join("|", ClientContent.EnergyTypes.Values
            .Select(s => s.Names.GetValueOrDefault(locale)).OfType<string>().Where(n => n.Length > 0).Select(Regex.Escape));
        string letters = string.Join("", Letters.Value.Keys.Select(Regex.Escape));
        // English names come before "Energy"; Spanish names follow "Energía" or "Energía de tipo". Both are looked for, since a card's text may not be translated.
        string english = @"\b(?<name>" + Names("en") + @")(?=[  ]Energy)", spanish = @"(?<=Energ[íi]as?[  ](?:de[  ]tipo[  ])?)(?<es>" + Names("es") + @")\b";
        return new Regex(@"\[\s*(?<letter>[" + letters + @"])\s*\]|" + english + "|" + spanish, RegexOptions.CultureInvariant);
    }
    private static readonly Lazy<Regex> Matcher = new(Pattern);

    /// <summary>The Energy type a match names, or null.</summary>
    private static EnergyType? TypeOf(Match match, bool spanish)
    {
        if (match.Groups["letter"].Success) return Letters.Value.TryGetValue(match.Groups["letter"].Value, out var type) ? type : null;
        string locale = match.Groups["es"].Success ? "es" : "en", name = match.Groups[locale == "es" ? "es" : "name"].Value;
        foreach (var (type, style) in ClientContent.EnergyTypes)
            if (string.Equals(style.Names.GetValueOrDefault(locale), name, StringComparison.Ordinal)) return type;
        return null;
    }

    /// <summary>Splits text into plain runs and the Energy types it names, in order.</summary>
    public static IEnumerable<(string? Text, EnergyType? Type)> Parts(string text, bool spanish)
    {
        int at = 0;
        foreach (Match match in Matcher.Value.Matches(text))
        {
            if (TypeOf(match, spanish) is not { } type) continue;
            if (match.Index > at) yield return (text[at..match.Index], null);
            yield return (null, type);
            at = match.Index + match.Length;
        }
        if (at < text.Length) yield return (text[at..], null);
    }

    /// <summary>Fills a text block with the text, each Energy type an icon the height of the text and italics where the card has them.</summary>
    public static void Fill(TextBlock block, string text, bool spanish)
    {
        block.Inlines ??= [];
        block.Inlines.Clear();
        double size = block.FontSize * 1.05;
        foreach (var (words, italic) in CardMarkup.Runs(text))
            foreach (var (plain, type) in Parts(words, spanish))
            {
                if (plain != null) { block.Inlines.Add(Words(plain, italic)); continue; }
                var icon = new Grid { Width = size, Height = size, Margin = new Thickness(1, 0), Children = { SemanticIcons.EnergyDisc(type!.Value) } };
                block.Inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
            }
    }

    /// <summary>
    /// Puts card text in a block that writes Energy types as words, with italics where the card has them. Text without italics stays the
    /// block's plain Text, so it keeps its shaped-run cache; a screen reader gets the words without the tags.
    /// </summary>
    public static void SetWords(TextBlock block, string text)
    {
        if (CardMarkup.Plain(text) is var words && words == text) { block.Text = text; return; }
        block.Text = null;
        block.Inlines ??= [];
        block.Inlines.Clear();
        foreach (var (run, italic) in CardMarkup.Runs(text)) block.Inlines.Add(Words(run, italic));
        AutomationProperties.SetName(block, words);
    }

    private static Run Words(string text, bool italic)
    {
        var run = new Run(text);
        if (italic) run.FontStyle = FontStyle.Italic;
        return run;
    }
}
