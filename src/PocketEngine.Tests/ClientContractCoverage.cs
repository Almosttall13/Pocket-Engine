using System.Globalization;
using System.Text.RegularExpressions;

namespace PocketEngine.Tests;

/// <summary>Reads the contract documents and real registered test names. Plain verification never writes a baseline.</summary>
internal static class ClientContractCoverage
{
    internal const string ArchitecturePath = "docs/client/architecture";
    internal const string BaselineMarker = "<!-- adoption-baseline:generated -->";
    private const string IdPattern = @"\b(?:APP|OFR|SES|INT|PRS|IMG|MFL|LIF)-\d+\b";
    private static readonly string[] Phases = ["P0", "P1a", "P1b", "P2a", "P2b", "P3", "P4", "P5", "P6"];

    internal sealed record Input(IReadOnlyDictionary<string, string> Contracts, string Roadmap, string Decisions,
        string ManualChecks, string Exceptions, IReadOnlyList<string> TestNames);
    internal sealed record Requirement(string Id, string Tag, string? Phase, string[] Gates);
    internal sealed record Report(List<Requirement> Requirements, List<Requirement> Uncovered,
        List<string> Errors, List<string> Warnings)
    {
        internal bool Passed => Errors.Count == 0 && Uncovered.Count == 0;
        internal string Describe() => string.Join("\n", Errors.Concat(Uncovered.Select(r => $"Uncovered {r.Id} [{r.Tag}]")));
    }

    internal static Input ReadRepository(string root) => new(
        Directory.GetFiles(Path.Combine(root, ArchitecturePath, "contracts"), "*.md")
            .Order(StringComparer.Ordinal).ToDictionary(f => Path.GetFileName(f)!, File.ReadAllText),
        File.ReadAllText(Path.Combine(root, "docs/client/roadmap/windows-client-roadmap.md")),
        File.ReadAllText(Path.Combine(root, ArchitecturePath, "decision-register.md")),
        File.ReadAllText(Path.Combine(root, ArchitecturePath, "manual-checks.md")),
        File.ReadAllText(Path.Combine(root, ArchitecturePath, "verification-exceptions.md")),
        TestRunner.RegisteredNames.Concat(Client.Tests.QuickFixCatalog.Names).ToList());

    internal static Report Evaluate(Input input, DateOnly today)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var requirements = new Dictionary<string, Requirement>(StringComparer.Ordinal);
        foreach (var (file, text) in input.Contracts)
            foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
            {
                if (!Regex.IsMatch(line, @"^\*\*(?:APP|OFR|SES|INT|PRS|IMG|MFL|LIF)-\d+\b")) continue;
                var match = Regex.Match(line, @"^\*\*(?<id>" + IdPattern + @") \[(?<tag>now|next P\d[ab]?(?:, [^\]]+)?|gated[^\]]*)\]\*\*");
                if (!match.Success) { errors.Add($"Malformed requirement in {file}: {line}"); continue; }
                string id = match.Groups["id"].Value, tag = match.Groups["tag"].Value;
                string? phase = tag.StartsWith("next ", StringComparison.Ordinal) ? tag[5..].Split(',')[0] : null;
                string[] gates = tag.StartsWith("gated", StringComparison.Ordinal)
                    ? Regex.Matches(tag, @"\bD\d+\b").Select(m => m.Value).Distinct().ToArray() : [];
                if (phase != null && !Phases.Contains(phase)) errors.Add($"{id}: unknown phase {phase}");
                if (tag.StartsWith("gated", StringComparison.Ordinal) && gates.Length == 0) errors.Add($"{id}: gate has no decision ID");
                if (!requirements.TryAdd(id, new Requirement(id, tag, phase, gates))) errors.Add($"Duplicate requirement {id} in {file}");
            }
        if (requirements.Count == 0) errors.Add("No contract requirements found");

        var phaseStatus = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in TableRows(input.Roadmap, "Phase", "Status"))
        {
            if (row.Length != 2 || !Phases.Contains(row[0]) || !new[] { "Not started", "Started", "Done" }.Contains(row[1]))
            { errors.Add("Invalid phase status row: " + string.Join(" | ", row)); continue; }
            if (!phaseStatus.TryAdd(row[0], row[1])) errors.Add("Duplicate phase status " + row[0]);
        }
        foreach (string phase in Phases)
            if (!phaseStatus.ContainsKey(phase)) errors.Add("Missing phase status " + phase);

        var decisions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in TableRows(input.Decisions, "ID", "Decision", "Recommendation", "Status", "Owner", "Due"))
            if (row.Length == 6 && Regex.IsMatch(row[0], @"^D\d+$")) decisions[row[0]] = row[3];
        foreach (var row in TableRows(input.Decisions, "ID", "Was", "Disposition"))
            if (row.Length == 3 && Regex.IsMatch(row[0], @"^D\d+$")) decisions[row[0]] = row[2];
        foreach (var requirement in requirements.Values)
            foreach (string gate in requirement.Gates)
                if (!decisions.ContainsKey(gate)) errors.Add($"{requirement.Id}: unknown gate decision {gate}");

        var covered = new HashSet<string>(StringComparer.Ordinal);
        void AddReferences(string text, string source, bool counts)
        {
            foreach (string id in Ids(text))
            {
                if (!requirements.ContainsKey(id)) errors.Add($"Undefined requirement {id} referenced by {source}");
                else if (counts) covered.Add(id);
            }
        }
        foreach (string name in input.TestNames) AddReferences(name, "test " + name, true);
        foreach (var row in TableRows(input.ManualChecks, "Check", "Requirement IDs", "Owner", "Environment", "Steps", "Expected result", "Evidence location"))
        {
            if (row.Length != 7) { errors.Add("Malformed manual-check row"); continue; }
            bool complete = row.All(Filled);
            AddReferences(row[1], "manual check " + row[0], complete);
            if (!complete) warnings.Add("Incomplete manual check does not count as coverage: " + row[0]);
        }

        var exceptions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in TableRows(input.Exceptions, "Requirement ID", "Reason", "Owner", "Review by", "Added"))
        {
            if (row.Length == 5 && row[0] == "*(none yet)*") continue;
            if (row.Length != 5 || !row.All(Filled) || !Regex.IsMatch(row[0], "^" + IdPattern + "$"))
            { errors.Add("Malformed exception (ID, reason, named owner and dates required): " + string.Join(" | ", row)); continue; }
            string id = row[0];
            if (!requirements.ContainsKey(id)) errors.Add("Undefined exception requirement " + id);
            if (!exceptions.Add(id)) errors.Add("Duplicate exception " + id);
            if (!DateOnly.TryParseExact(row[3], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var review)
                || !DateOnly.TryParseExact(row[4], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var added)
                || review < added || added > today)
            { errors.Add("Invalid exception dates for " + id); continue; }
            if (review < today) { errors.Add($"Expired exception {id} (review by {review:yyyy-MM-dd})"); continue; }
            if (row[1] == "adoption baseline" && phaseStatus.GetValueOrDefault("P2b") == "Done")
            { errors.Add("Adoption baseline must be retired by P2b completion: " + id); continue; }
            var pendingPhase = Regex.Match(row[1], @"^(P\d[ab]?) implementation pending\b");
            if (pendingPhase.Success && phaseStatus.GetValueOrDefault(pendingPhase.Groups[1].Value) == "Done")
            { errors.Add("Pending " + pendingPhase.Groups[1].Value + " work cannot remain at phase completion: " + id); continue; }
            if (covered.Contains(id)) warnings.Add("Exception is redundant; requirement now covered: " + id);
            covered.Add(id);
        }

        bool Required(Requirement r) => r.Tag == "now"
            || (r.Phase != null && phaseStatus.GetValueOrDefault(r.Phase) is "Started" or "Done")
            || (r.Gates.Length > 0 && r.Gates.All(g => decisions.TryGetValue(g, out string? status)
                && Regex.IsMatch(status.Trim('*', ' '), @"^(?:Accepted|Implementing|Verified)\b", RegexOptions.IgnoreCase)));
        return new Report(requirements.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList(),
            requirements.Values.Where(r => Required(r) && !covered.Contains(r.Id)).OrderBy(r => r.Id, StringComparer.Ordinal).ToList(), errors, warnings);
    }

    private static bool Filled(string value) => value.Length > 0 && !Regex.IsMatch(value,
        @"^(?:TBD|TODO|Unassigned|Pending|[-—])$", RegexOptions.IgnoreCase);
    private static IEnumerable<string> Ids(string text) => Regex.Matches(text, IdPattern).Select(m => m.Value).Distinct();

    private static IEnumerable<string[]> TableRows(string text, params string[] header)
    {
        bool reading = false;
        foreach (string raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = raw.Trim();
            if (!line.StartsWith('|')) { reading = false; continue; }
            var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells.SequenceEqual(header)) { reading = true; continue; }
            if (reading && !cells.All(c => Regex.IsMatch(c, @"^:?-+:?$"))) yield return cells;
        }
    }

    internal static void WriteAdoptionBaseline(string root, Input input, Report report, string owner, DateOnly review, DateOnly today)
    {
        const string placeholder = "| *(none yet)* | | | | |";
        if (report.Errors.Count > 0) throw new InvalidOperationException(report.Describe());
        if (input.Exceptions.Contains(BaselineMarker, StringComparison.Ordinal) || !input.Exceptions.Contains(placeholder, StringComparison.Ordinal))
            throw new InvalidOperationException("The adoption baseline already exists; review exceptions explicitly instead of regenerating it.");
        if (!Filled(owner) || owner.IndexOfAny(['|', '\r', '\n']) >= 0 || review < today)
            throw new InvalidOperationException("Baseline needs a named owner and a non-expired review date.");
        var rows = report.Uncovered.Where(r => r.Tag == "now").Select(r =>
            $"| {r.Id} | adoption baseline | {owner} | {review:yyyy-MM-dd} | {today:yyyy-MM-dd} |").ToList();
        string replacement = (rows.Count == 0 ? placeholder : string.Join("\n", rows)) + "\n\n" + BaselineMarker;
        File.WriteAllText(Path.Combine(root, ArchitecturePath, "verification-exceptions.md"), input.Exceptions.Replace(placeholder, replacement, StringComparison.Ordinal));
    }
}
