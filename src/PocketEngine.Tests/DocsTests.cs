using System.Reflection;
using System.Text.RegularExpressions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// The docs say things the code knows. Where a doc states a fact that a primitive descriptor, a constant or a type already holds (who can pause, the save version, which parts exist), the doc is checked against it,
/// so drift fails a test instead of waiting for a reader to trip over it. Add a check here whenever a doc starts repeating something the code decides.
/// </summary>
public static class DocsTests
{
    private static string Doc(string rel) => File.ReadAllText(Path.Combine(World.RepoRoot(), rel));

    private static IEnumerable<string> MarkdownFiles() => Directory.EnumerateFiles(
        Path.Combine(World.RepoRoot(), "docs"), "*.md", SearchOption.AllDirectories).Order(StringComparer.Ordinal);

    private static List<string> Ticks(string cell) => Regex.Matches(cell, "`([A-Za-z][A-Za-z0-9]*)`").Select(m => m.Groups[1].Value).ToList();

    /// <summary>The cells of every row of the markdown table whose header starts with `header`.</summary>
    private static List<string[]> Table(string text, string header)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int start = lines.FindIndex(l => l.StartsWith(header));
        Check.True(start >= 0, $"a table headed '{header}' exists");
        var rows = new List<string[]>();
        for (int i = start + 2; i < lines.Count && lines[i].StartsWith("|"); i++)
            rows.Add(lines[i].Trim().Trim('|').Split(" | ").Select(c => c.Trim()).ToArray());
        return rows;
    }

    /// <summary>True when line `i`, or one of the three lines before it, names a register row ("U13") or the register page.</summary>
    private static bool NearRegisterRow(string[] lines, int i) =>
        Enumerable.Range(Math.Max(0, i - 3), Math.Min(i, 3) + 1).Any(j => Regex.IsMatch(lines[j], @"\bU\d\d\b") || lines[j].Contains("unsupported-patterns.md"));

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Docs: every built-in primitive has a PauseDoc, whose `Asks` is set exactly when it MayPause, and the table positions are all different", () =>
        {
            var registry = new CardDatabase().Registries.Effects;
            var wrong = new List<string>();
            foreach (var p in registry.All)
            {
                if (p.PauseDoc == null) { wrong.Add($"{p.Type}: no PauseDoc"); continue; }
                if ((p.PauseDoc.Asks != null) != p.MayPause) wrong.Add($"{p.Type}: MayPause = {p.MayPause}, but PauseDoc.Asks is {(p.PauseDoc.Asks == null ? "not set" : "set")}");
            }
            foreach (var group in registry.All.Where(p => p.PauseDoc != null).GroupBy(p => p.PauseDoc!.Order).Where(g => g.Count() > 1))
                wrong.Add($"table position {group.Key} is used by {string.Join(", ", group.Select(p => p.Type))}");
            Check.True(wrong.Count == 0, "PauseDoc is out of step with the primitives:\n  " + string.Join("\n  ", wrong));
        });

        yield return ("Docs (transitional): the rows built from the primitives' PauseDoc are PauseDocs.Rows, name for name, note for note, ask for ask", () =>
        {
            var built = PauseDocs.RowsFrom(new CardDatabase().Registries.Effects);
            Check.Eq(PauseDocs.Rows.Count, built.Count);
            for (int i = 0; i < built.Count; i++)
            {
                var (expected, actual) = (PauseDocs.Rows[i], built[i]);
                Check.True(expected.CanPause == actual.CanPause && expected.Asks == actual.Asks && expected.Primitives.SequenceEqual(actual.Primitives),
                    $"row {i + 1} differs: expected {string.Join(", ", expected.Primitives.Select(p => p.Name))} / {expected.Asks}; got {string.Join(", ", actual.Primitives.Select(p => p.Name))} / {actual.Asks}");
            }
        });

        yield return ("Docs: the pause table in effect-contract.md is the one PauseDocs generates, and every primitive is in a row that agrees with its MayPause", () =>
        {
            var registry = new CardDatabase().Registries.Effects;
            var documented = new Dictionary<string, bool>();
            foreach (var (primitives, canPause, _) in PauseDocs.Rows)
                foreach (var (name, _) in primitives)
                {
                    Check.True(!documented.ContainsKey(name), $"'{name}' appears once in PauseDocs");
                    documented[name] = canPause;
                }
            var wrong = new List<string>();
            foreach (var type in registry.Types)
            {
                if (!documented.TryGetValue(type, out var yes)) { wrong.Add($"{type}: has no row in PauseDocs"); continue; }
                if (yes != registry.Get(type).MayPause) wrong.Add($"{type}: PauseDocs says {(yes ? "yes" : "no")}, the descriptor says MayPause = {registry.Get(type).MayPause}");
            }
            foreach (var name in documented.Keys.Where(n => !registry.TryGet(n, out _))) wrong.Add($"{name}: in PauseDocs, but no such primitive");
            Check.True(wrong.Count == 0, "PauseDocs is out of step with the primitives:\n  " + string.Join("\n  ", wrong));

            // The page itself: regenerate with POCKET_UPDATE_DOCS=1.
            const string Begin = "<!-- pause-table:begin", End = "<!-- pause-table:end -->";
            var path = Path.Combine(World.RepoRoot(), "docs", "engine", "effect-contract.md");
            var text = File.ReadAllText(path).ReplaceLineEndings("\n");
            int from = text.IndexOf(Begin, StringComparison.Ordinal), to = text.IndexOf(End, StringComparison.Ordinal);
            Check.True(from >= 0 && to > from, "effect-contract.md has the pause-table markers");
            int bodyStart = text.IndexOf('\n', from) + 1;
            var generated = PauseDocs.Markdown() + "\n";
            if (text.Substring(bodyStart, to - bodyStart) != generated)
            {
                if (Environment.GetEnvironmentVariable("POCKET_UPDATE_DOCS") == "1") File.WriteAllText(path, text[..bodyStart] + generated + text[to..]);
                else Check.True(false, "the pause table in docs/engine/effect-contract.md is stale; run the tests with POCKET_UPDATE_DOCS=1 to rewrite it");
            }
        });

        yield return ("Docs: the field table in authoring-cards-and-effects.md matches EffectFields (POCKET_UPDATE_DOCS=1 rewrites it)", () =>
        {
            const string Begin = "<!-- field-table:begin", End = "<!-- field-table:end -->";
            var path = Path.Combine(World.RepoRoot(), "docs", "cards", "authoring-cards-and-effects.md");
            var text = File.ReadAllText(path).ReplaceLineEndings("\n");
            int from = text.IndexOf(Begin, StringComparison.Ordinal), to = text.IndexOf(End, StringComparison.Ordinal);
            Check.True(from >= 0 && to > from, "authoring-cards-and-effects.md has the field-table markers");
            int bodyStart = text.IndexOf('\n', from) + 1;
            var effects = new CardDatabase().Registries.Effects;
            var generated = EffectFields.Markdown(effects, effects.Types);
            if (text.Substring(bodyStart, to - bodyStart) != generated)
            {
                if (Environment.GetEnvironmentVariable("POCKET_UPDATE_DOCS") == "1") File.WriteAllText(path, text[..bodyStart] + generated + text[to..]);
                else Check.True(false, "the field table in docs/cards/authoring-cards-and-effects.md is stale; run the tests with POCKET_UPDATE_DOCS=1 to rewrite it");
            }
        });

        yield return ("Docs: every `distribution` value a page shows is one the loader accepts", () =>
        {
            var allowed = Enum.GetNames<Distribution>().Select(n => char.ToLowerInvariant(n[0]) + n[1..]).ToHashSet();
            var bad = new List<string>();
            foreach (var file in MarkdownFiles().Append(Path.Combine(World.RepoRoot(), "README.md")))
                foreach (var (line, i) in File.ReadAllLines(file).Select((l, i) => (l, i)))
                    foreach (Match m in Regex.Matches(line, "\"distribution\": ?\"([A-Za-z]+)\""))
                        if (!allowed.Contains(m.Groups[1].Value) && !NearRegisterRow(File.ReadAllLines(file), i)) bad.Add($"{Path.GetFileName(file)}:{i + 1}: distribution \"{m.Groups[1].Value}\"");
            Check.True(bad.Count == 0, "a page shows a distribution the loader does not accept, and does not point to a register row (U..) beside it:\n  " + string.Join("\n  ", bad));
        });

        yield return ("Docs: a one-line JSON effect example uses only fields its primitive reads, or sits beside a register row that says it is refused", () =>
        {
            var bad = new List<string>();
            int examples = 0;
            var fieldRegistry = new CardDatabase().Registries.Effects;
            foreach (var file in MarkdownFiles())
            {
                var lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    var t = lines[i].Trim();
                    if (!t.StartsWith("{ \"type\":") || !t.EndsWith("}")) continue;
                    System.Text.Json.JsonDocument doc;
                    try { doc = System.Text.Json.JsonDocument.Parse(t); } catch (System.Text.Json.JsonException) { continue; }
                    using (doc)
                    {
                        var type = doc.RootElement.GetProperty("type").GetString()!;
                        if (EffectFields.RowFor(fieldRegistry, type) is not { } row) continue;
                        examples++;
                        foreach (var key in doc.RootElement.EnumerateObject().Select(p => p.Name))
                            if (!row.Contains(key) && !EffectFields.Common.Contains(key) && !NearRegisterRow(lines, i)) bad.Add($"{Path.GetFileName(file)}:{i + 1}: {type} shows `{key}`, which it does not read");
                    }
                }
            }
            Check.True(examples > 20, $"the check found the examples it is meant to read ({examples})");
            Check.True(bad.Count == 0, "examples with fields the primitive does not read (an F2-style error):\n  " + string.Join("\n  ", bad));
        });

        yield return ("Docs: \"not modeled\" and \"not audited yet\" appear only beside a register row, in the register itself, or in the generated field table", () =>
        {
            string[] phrases = { "not modeled", "not modelled", "not yet modeled", "not audited yet", "not supported yet" };
            var bad = new List<string>();
            foreach (var file in MarkdownFiles().Append(Path.Combine(World.RepoRoot(), "README.md")))
            {
                if (Path.GetFileName(file) == "unsupported-patterns.md") continue;
                var lines = File.ReadAllLines(file);
                bool generated = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Contains("<!-- field-table:begin")) generated = true;
                    if (lines[i].Contains("<!-- field-table:end")) generated = false;
                    if (generated || !phrases.Any(p => lines[i].Contains(p, StringComparison.OrdinalIgnoreCase))) continue;
                    if (!NearRegisterRow(lines, i)) bad.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()[..Math.Min(110, lines[i].Trim().Length)]}");
                }
            }
            Check.True(bad.Count == 0, "a page says something is not modeled / not supported without a register row (U..) or unsupported-patterns.md beside it:\n  " + string.Join("\n  ", bad));
        });

        yield return ("Docs: save-format.md states the save version the code writes", () =>
        {
            var doc = Doc("docs/engine/save-format.md");
            Check.True(doc.Contains($"# Save format (schema v{SaveGame.CurrentVersion})"), $"the title says schema v{SaveGame.CurrentVersion}");
            Check.True(doc.Contains($"(currently {SaveGame.CurrentVersion})"), $"the Version row says currently {SaveGame.CurrentVersion}");
            for (int old = 1; old < SaveGame.CurrentVersion; old++) Check.True(doc.Contains($"v{old} "), $"the Version row says what version {old} lacked");
        });

        yield return ("Docs: architecture.md has a row for every part the composition root builds", () =>
        {
            var rows = Table(Doc("docs/overview/architecture.md"), "| Part | Owns");
            var named = rows.SelectMany(r => Ticks(r[0])).ToHashSet();
            var skip = new[] { typeof(GameState), typeof(ContextFactory), typeof(IGameStateSource) };
            var parts = typeof(EngineContext).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic).Where(p => !skip.Contains(p.PropertyType)).Select(p => p.PropertyType.Name).ToList();
            var missing = parts.Where(p => !named.Contains(p)).ToList();
            Check.True(missing.Count == 0, "parts built by EngineContext but missing from the parts table: " + string.Join(", ", missing));
        });

        yield return ("Docs: every effect primitive is described in some page of docs/", () =>
        {
            var registry = new CardDatabase().Registries.Effects;
            var text = string.Concat(MarkdownFiles().Select(File.ReadAllText));
            var missing = registry.Types.Where(t => !text.Contains($"`{t}`")).ToList();
            Check.True(missing.Count == 0, "primitives no page in docs/ names: " + string.Join(", ", missing));
        });

        yield return ("Docs: the root README links the docs index, which links every nested documentation page", () =>
        {
            var index = Path.Combine(World.RepoRoot(), "docs", "README.md");
            Check.True(DocumentationLinks.LocalTargets(Path.Combine(World.RepoRoot(), "README.md")).Any(l => l.Path == index),
                "the root README links docs/README.md");
            var linked = DocumentationLinks.LocalTargets(index).Select(l => l.Path).ToHashSet(StringComparer.Ordinal);
            var missing = MarkdownFiles().Where(f => f != index && !linked.Contains(f)).ToList();
            Check.True(missing.Count == 0, "docs missing from the documentation index: " + string.Join(", ", missing));
        });

        yield return ("Docs: relative file links in client docs, the docs index and root README resolve", () =>
        {
            var files = Directory.EnumerateFiles(Path.Combine(World.RepoRoot(), "docs", "client"), "*.md", SearchOption.AllDirectories)
                .Append(Path.Combine(World.RepoRoot(), "docs", "README.md")).Append(Path.Combine(World.RepoRoot(), "README.md"));
            var broken = files.SelectMany(file => DocumentationLinks.LocalTargets(file)
                .Where(link => !File.Exists(link.Path) && !Directory.Exists(link.Path))
                .Select(link => $"{Path.GetRelativePath(World.RepoRoot(), file)}: {link.Target}")).ToList();
            Check.True(broken.Count == 0, "broken relative file links:\n" + string.Join("\n", broken));
        });

        yield return ("Docs: the README names every card folder and every ruleset file", () =>
        {
            var readme = Doc("README.md");
            var root = World.RepoRoot();
            var folders = Directory.GetDirectories(Path.Combine(root, "data", "cards")).Select(Path.GetFileName).Where(f => !readme.Contains(f! + "/")).ToList();
            Check.True(folders.Count == 0, "card folders the README layout omits: " + string.Join(", ", folders));
            var rulesets = Directory.GetFiles(Path.Combine(root, "data", "rulesets"), "*.json").Select(Path.GetFileNameWithoutExtension).Where(f => !readme.Contains(f!)).ToList();
            Check.True(rulesets.Count == 0, "rulesets the README does not mention: " + string.Join(", ", rulesets));
        });

        yield return ("Docs: save-format.md names every field a save writes only when set", () =>
        {
            var text = Doc("docs/engine/save-format.md");
            var missing = new List<string>();
            foreach (var type in new[] { typeof(PlayerState), typeof(CardInstance) })
                foreach (var p in type.GetProperties())
                {
                    var ignore = p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>();
                    if (ignore == null || ignore.Condition is not (System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull or System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)) continue;
                    var wire = p.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>()?.Name ?? p.Name;
                    if (!text.Contains(wire)) missing.Add($"{type.Name}.{wire}");
                }
            Check.True(missing.Count == 0, "optional save fields save-format.md does not name: " + string.Join(", ", missing));
        });
    }
}
