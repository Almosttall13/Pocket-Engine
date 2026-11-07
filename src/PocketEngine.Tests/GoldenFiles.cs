namespace PocketEngine.Tests;

/// <summary>
/// Golden files: what the engine produced once and a change must not alter by accident. A golden that is MISSING fails (a golden that is written when absent
/// pins nothing - a deleted file would silently re-bless whatever the engine does now); it is created only on purpose, with POCKET_UPDATE_GOLDEN=1, and the
/// result is committed and reviewed like code. A golden that differs fails with the FIRST line that differs, and the lines before it, not a hash.
/// </summary>
internal static class GoldenFiles
{
    public static bool Updating => Environment.GetEnvironmentVariable("POCKET_UPDATE_GOLDEN") == "1";

    public static string Dir => Path.Combine(World.RepoRoot(), "src", "PocketEngine.Tests", "golden");

    /// <summary>Checks `actual` against the golden file `name` (lines), or writes it when updating. Throws, naming the first difference, when they differ or the golden is missing.</summary>
    public static void Verify(string name, IReadOnlyList<string> actual, string what)
    {
        var path = Path.Combine(Dir, name);
        if (Updating) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllLines(path, actual); return; }
        if (!File.Exists(path))
            throw new Exception($"the golden file golden/{name} is missing, so nothing is pinned. If it should exist, restore it; to create it on purpose run with POCKET_UPDATE_GOLDEN=1 and commit the result.");
        var golden = File.ReadAllLines(path);
        var diff = FirstDifference(golden, actual);
        if (diff != null) throw new Exception($"{what} changed (golden/{name}). {diff}\nIf that is intended, rerun with POCKET_UPDATE_GOLDEN=1 and review the diff of the golden file.");
    }

    /// <summary>Null when the two are the same; otherwise the first line that differs, with the lines before it.</summary>
    public static string? FirstDifference(IReadOnlyList<string> golden, IReadOnlyList<string> actual)
    {
        int i = 0; while (i < golden.Count && i < actual.Count && golden[i] == actual[i]) i++;
        if (i == golden.Count && i == actual.Count) return null;
        var sb = new System.Text.StringBuilder($"First difference at line {i + 1} (golden has {golden.Count} lines, now {actual.Count}).");
        for (int k = Math.Max(0, i - 2); k < i; k++) sb.Append($"\n      {k + 1,6}  {Clip(golden[k])}");
        sb.Append("\n" + Diff.Strings(i < golden.Count ? golden[i] : "<golden ends here>", i < actual.Count ? actual[i] : "<nothing more>").Replace("\n", "\n  "));
        return sb.ToString();
    }

    private static string Clip(string s) => s.Length <= 200 ? s : s[..200] + "...";

    /// <summary>
    /// A log with few distinct lines (the refusals), written as a legend and then ONE SHORT LINE PER ENTRY: the legend lists each distinct line once ("L12 text"), a game is a "== header" line
    /// and then, for each of its lines in order, the number of its legend entry. Every line is short, a change shows in a diff as the lines that changed, and nothing is run-length coded.
    /// </summary>
    public static void WriteLegendLog(string path, IEnumerable<(string Header, IReadOnlyList<string> Lines)> games)
    {
        var legend = new List<string>(); var ids = new Dictionary<string, int>();
        var body = new List<string>();
        foreach (var (header, lines) in games)
        {
            body.Add("== " + header);
            foreach (var line in lines)
            {
                if (!ids.TryGetValue(line, out var id)) { id = legend.Count; ids[line] = id; legend.Add(line); }
                body.Add(id.ToString());
            }
        }
        File.WriteAllLines(path, legend.Select((l, i) => $"L{i} {l}").Concat(body));
    }

    /// <summary>Reads what <see cref="WriteLegendLog"/> wrote back into the full lines: each "== header", then its entries as text.</summary>
    public static List<string> ReadLegendLog(string path)
    {
        var legend = new List<string>(); var lines = new List<string>();
        foreach (var raw in File.ReadAllLines(path))
        {
            if (raw.Length > 1 && raw[0] == 'L' && char.IsDigit(raw[1])) legend.Add(raw[(raw.IndexOf(' ') + 1)..]);
            else if (raw.StartsWith("== ", StringComparison.Ordinal)) lines.Add(raw);
            else if (int.TryParse(raw, out var id) && id >= 0 && id < legend.Count) lines.Add(legend[id]);
            else throw new InvalidDataException($"{path}: a line that is neither a legend entry, a header nor a legend number: '{raw}'");
        }
        return lines;
    }
}
