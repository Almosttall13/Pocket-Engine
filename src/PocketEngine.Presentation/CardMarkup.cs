using System.Text.RegularExpressions;

namespace PocketEngine.Presentation;

/// <summary>
/// The one piece of markup printed card text carries: reminder text between <c>&lt;i&gt;</c> and <c>&lt;/i&gt;</c> is in italics
/// ("&lt;i&gt;(Your opponent chooses the new Active Pokémon.)&lt;/i&gt;"). The tags stay in the card data and in
/// <see cref="CardFacePresentation"/>; whatever draws the text turns them into italics, and plain text drops them.
/// </summary>
public static partial class CardMarkup
{
    [GeneratedRegex("<i>(?<italic>.*?)</i>", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Italics();

    /// <summary>The text in order, split where italics start and end. Empty pieces are left out.</summary>
    public static IEnumerable<(string Text, bool Italic)> Runs(string text)
    {
        int at = 0;
        foreach (Match match in Italics().Matches(text))
        {
            if (match.Index > at) yield return (text[at..match.Index], false);
            if (match.Groups["italic"].Length > 0) yield return (match.Groups["italic"].Value, true);
            at = match.Index + match.Length;
        }
        if (at < text.Length) yield return (text[at..], false);
    }

    /// <summary>The words alone, for screen readers, logs and the terminal.</summary>
    public static string Plain(string text) => text.Contains("<i>", StringComparison.Ordinal) ? string.Concat(Runs(text).Select(run => run.Text)) : text;
}
