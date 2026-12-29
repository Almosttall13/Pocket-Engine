using System.Globalization;
using System.Text;
using PocketEngine.App;

namespace PocketEngine.Lan;

/// <summary>What a player brings to a match: a name, a deck as its file's text (<see cref="PreparedMatchCatalog.WriteSavedDeck"/>), and which cards and rules this device has.</summary>
public sealed record LanPlayer(string Name, string Deck, IReadOnlyDictionary<string, string> Content)
{
    /// <summary>The most characters of a name.</summary>
    public const int NameLength = 16;

    /// <summary>
    /// A name as it is shown and sent, empty when nothing is left of it. It is the player's id in the match, so it may not hold what ids are put together with
    /// (":", "/" and "|"), and nothing invisible.
    /// </summary>
    public static string CleanName(string? name)
    {
        var text = new StringBuilder();
        int count = 0; bool space = false;
        for (var letters = StringInfo.GetTextElementEnumerator(name ?? ""); letters.MoveNext() && count < NameLength;)
        {
            string letter = letters.GetTextElement();
            if (letter.EnumerateRunes().All(Rune.IsWhiteSpace)) { space = text.Length > 0; continue; }
            // A letter with more marks on it than any language has would be drawn over the table.
            if (letter.Length > 12 || letter is ":" or "/" or "|" || letter.EnumerateRunes().Any(rune => Rune.GetUnicodeCategory(rune)
                is UnicodeCategory.Control or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)
                || letter.EnumerateRunes().All(rune => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format)) continue;
            if (space) { if (count + 1 >= NameLength) break; text.Append(' '); count++; space = false; }
            text.Append(letter); count++;
        }
        return text.ToString();
    }
}

/// <summary>Why a guest did not get to play.</summary>
public enum JoinProblem
{
    /// <summary>Nobody answers at the code's addresses.</summary>
    NoAnswer,
    /// <summary>Something answers there that is not a host this program understands.</summary>
    NoMatch,
    /// <summary>The two devices do not have the same cards, rules or messages.</summary>
    Version,
    /// <summary>The guest's deck cannot be played under the host's rules.</summary>
    Deck,
    /// <summary>The host is playing or talking to someone else.</summary>
    Busy,
    /// <summary>The host said no.</summary>
    Declined,
    /// <summary>The host closed the match, or the connection was lost, before it was dealt.</summary>
    Left,
}

public sealed class JoinException(JoinProblem problem, Exception? inner = null) : Exception("The match could not be joined: " + problem + ".", inner)
{
    public JoinProblem Problem { get; } = problem;
}
