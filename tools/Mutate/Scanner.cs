using System.Text;

namespace Mutate;

/// <summary>One change to a source file: replace `Length` characters at `Index` with `Replacement`.</summary>
public sealed record Mutant(string File, int Index, int Length, string Replacement, string Operator, int Line, string Before, string After);

/// <summary>
/// Finds the places in a C# file where a small deliberate fault can be made: a comparison flipped, a condition forced, a constant moved by one. Textual, not a parse: it only has to know what is
/// code (not a comment, string or character), which the single pass below tracks. A mutant that does not compile is simply discarded by the runner, so a false site costs a build, never a wrong answer.
/// </summary>
public static class Scanner
{
    /// <summary>For every character: true when it is code, false inside a comment, string or character literal.</summary>
    public static bool[] CodeMask(string text)
    {
        var code = new bool[text.Length];
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '/' && Next(text, i) == '/') { i = SkipTo(text, i, '\n', keep: true); continue; }
            if (c == '/' && Next(text, i) == '*') { int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal); i = end < 0 ? text.Length : end + 2; continue; }
            if (c == '"' || ((c == '$' || c == '@') && IsStringStart(text, i))) { i = SkipString(text, i); continue; }
            if (c == '\'' && IsCharLiteral(text, i, out int len)) { i += len; continue; }
            code[i++] = true;
        }
        return code;
    }

    private static char Next(string text, int i) => i + 1 < text.Length ? text[i + 1] : '\0';

    private static int SkipTo(string text, int i, char stop, bool keep)
    {
        int end = text.IndexOf(stop, i);
        return end < 0 ? text.Length : keep ? end : end + 1;
    }

    private static bool IsStringStart(string text, int i)
    {
        int j = i;
        while (j < text.Length && (text[j] == '$' || text[j] == '@')) j++;
        return j < text.Length && text[j] == '"';
    }

    private static int SkipString(string text, int i)
    {
        bool verbatim = false;
        while (i < text.Length && (text[i] == '$' || text[i] == '@')) { if (text[i] == '@') verbatim = true; i++; }
        int quotes = 0;
        while (i + quotes < text.Length && text[i + quotes] == '"') quotes++;
        if (quotes >= 3) // raw string: ends at the same number of quotes
        {
            var close = new string('"', quotes);
            int end = text.IndexOf(close, i + quotes, StringComparison.Ordinal);
            return end < 0 ? text.Length : end + quotes;
        }
        i++;
        while (i < text.Length)
        {
            char c = text[i];
            if (verbatim) { if (c == '"') { if (Next(text, i) == '"') { i += 2; continue; } return i + 1; } i++; continue; }
            if (c == '\\') { i += 2; continue; }
            if (c == '"') return i + 1;
            if (c == '\n') return i + 1; // an unterminated string: do not swallow the rest of the file
            i++;
        }
        return text.Length;
    }

    private static bool IsCharLiteral(string text, int i, out int length)
    {
        length = 0;
        if (i + 2 < text.Length && text[i + 1] != '\\' && text[i + 2] == '\'') { length = 3; return true; }
        if (i + 1 < text.Length && text[i + 1] == '\\')
        {
            int end = text.IndexOf('\'', i + 2);
            if (end > 0 && end - i <= 10) { length = end - i + 1; return true; }
        }
        return false;
    }

    private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static int LineOf(string text, int index)
    {
        int line = 1;
        for (int i = 0; i < index && i < text.Length; i++) if (text[i] == '\n') line++;
        return line;
    }

    public static List<Mutant> Find(string file, string text)
    {
        var code = CodeMask(text);
        var found = new List<Mutant>();
        // Line starts, so a site's line number costs a lookup, not a scan.
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n') starts.Add(i + 1);
        int LineAt(int index) { int lo = 0, hi = starts.Count - 1; while (lo < hi) { int mid = (lo + hi + 1) / 2; if (starts[mid] <= index) lo = mid; else hi = mid - 1; } return lo + 1; }
        void Add(int index, int length, string replacement, string op)
        {
            for (int k = index; k < index + length; k++) if (!code[k]) return;
            int line = LineAt(index);
            found.Add(new Mutant(file, index, length, replacement, op, line, text.Substring(index, length), replacement));
        }

        for (int i = 0; i < text.Length; i++)
        {
            if (!code[i]) continue;
            char c = text[i];
            bool spaced = i > 0 && text[i - 1] == ' ';

            // Two-character operators first.
            string two = i + 1 < text.Length ? text.Substring(i, 2) : "";
            switch (two)
            {
                case "==" when Next(text, i + 1) != '=': Add(i, 2, "!=", "== to !="); i++; continue;
                case "!=": Add(i, 2, "==", "!= to =="); i++; continue;
                case "&&": Add(i, 2, "||", "&& to ||"); i++; continue;
                case "||": Add(i, 2, "&&", "|| to &&"); i++; continue;
                case "<=" when spaced && Next(text, i + 1) == ' ': Add(i, 2, "<", "<= to <"); i++; continue;
                case ">=" when spaced && Next(text, i + 1) == ' ': Add(i, 2, ">", ">= to >"); i++; continue;
                case "=>" or "->" or "<<" or ">>" or "++" or "--" or "+=" or "-=" or "*=" or "/=" or "??": i++; continue;
            }

            switch (c)
            {
                case '<' when spaced && Next(text, i) == ' ': Add(i, 1, "<=", "< to <="); break;
                case '>' when spaced && Next(text, i) == ' ': Add(i, 1, ">=", "> to >="); break;
                case '+' when spaced && Next(text, i) == ' ': Add(i, 1, "-", "+ to -"); break;
                case '-' when spaced && Next(text, i) == ' ': Add(i, 1, "+", "- to +"); break;
                case '!' when Next(text, i) != '=' && (i == 0 || (!IsIdentChar(text[i - 1]) && text[i - 1] != ')' && text[i - 1] != ']')) && (IsIdentChar(Next(text, i)) || Next(text, i) == '('):
                    Add(i, 1, "", "! removed"); break;
            }

            if (char.IsLetter(c) && (i == 0 || !IsIdentChar(text[i - 1])))
            {
                int j = i;
                while (j < text.Length && IsIdentChar(text[j])) j++;
                var word = text[i..j];
                if (word == "true") Add(i, 4, "false", "true to false");
                else if (word == "false") Add(i, 5, "true", "false to true");
                else if ((word == "if" || word == "while") && j < text.Length)
                {
                    int open = j;
                    while (open < text.Length && text[open] == ' ') open++;
                    if (open < text.Length && text[open] == '(' && code[open])
                    {
                        int depth = 0, close = -1;
                        for (int k = open; k < text.Length; k++)
                        {
                            if (!code[k]) continue;
                            if (text[k] == '(') depth++;
                            else if (text[k] == ')' && --depth == 0) { close = k; break; }
                        }
                        // The whole condition forced either way: the branch that is never taken, and the one that always is. (A `while` is only forced false; forced true would not end.)
                        if (close > open + 1)
                        {
                            Add(open + 1, close - open - 1, "false", word + " condition forced false");
                            if (word == "if") Add(open + 1, close - open - 1, "true", "if condition forced true");
                        }
                    }
                }
                i = j - 1;
                continue;
            }

            if (char.IsDigit(c) && (i == 0 || (!IsIdentChar(text[i - 1]) && text[i - 1] != '.')))
            {
                int j = i;
                while (j < text.Length && char.IsDigit(text[j])) j++;
                bool plain = j >= text.Length || (!IsIdentChar(text[j]) && text[j] != '.');
                if (plain && j - i <= 6 && int.TryParse(text.AsSpan(i, j - i), out int value)) Add(i, j - i, (value + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "number + 1");
                i = j - 1;
            }
        }
        return found;
    }

    /// <summary>The line of source a mutant sits on, for the report.</summary>
    public static string SourceLine(string text, Mutant m)
    {
        int start = text.LastIndexOf('\n', Math.Max(0, m.Index - 1)) + 1;
        int end = text.IndexOf('\n', m.Index);
        return text[start..(end < 0 ? text.Length : end)].Trim();
    }

    public static string Apply(string text, Mutant m) => new StringBuilder(text).Remove(m.Index, m.Length).Insert(m.Index, m.Replacement).ToString();
}
