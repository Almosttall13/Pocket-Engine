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

    public static IEnumerable<(string, Action)> All()
    {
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
            var path = Path.Combine(World.RepoRoot(), "docs", "effect-contract.md");
            var text = File.ReadAllText(path);
            int from = text.IndexOf(Begin, StringComparison.Ordinal), to = text.IndexOf(End, StringComparison.Ordinal);
            Check.True(from >= 0 && to > from, "effect-contract.md has the pause-table markers");
            int bodyStart = text.IndexOf('\n', from) + 1;
            var generated = PauseDocs.Markdown() + "\n";
            if (text.Substring(bodyStart, to - bodyStart) != generated)
            {
                if (Environment.GetEnvironmentVariable("POCKET_UPDATE_DOCS") == "1") File.WriteAllText(path, text[..bodyStart] + generated + text[to..]);
                else Check.True(false, "the pause table in docs/effect-contract.md is stale; run the tests with POCKET_UPDATE_DOCS=1 to rewrite it");
            }
        });

        yield return ("Docs: the field table in authoring-cards-and-effects.md matches EffectFields (POCKET_UPDATE_DOCS=1 rewrites it)", () =>
        {
            const string Begin = "<!-- field-table:begin", End = "<!-- field-table:end -->";
            var path = Path.Combine(World.RepoRoot(), "docs", "authoring-cards-and-effects.md");
            var text = File.ReadAllText(path);
            int from = text.IndexOf(Begin, StringComparison.Ordinal), to = text.IndexOf(End, StringComparison.Ordinal);
            Check.True(from >= 0 && to > from, "authoring-cards-and-effects.md has the field-table markers");
            int bodyStart = text.IndexOf('\n', from) + 1;
            var generated = EffectFields.Markdown(new CardDatabase().Registries.Effects.Types);
            if (text.Substring(bodyStart, to - bodyStart) != generated)
            {
                if (Environment.GetEnvironmentVariable("POCKET_UPDATE_DOCS") == "1") File.WriteAllText(path, text[..bodyStart] + generated + text[to..]);
                else Check.True(false, "the field table in docs/authoring-cards-and-effects.md is stale; run the tests with POCKET_UPDATE_DOCS=1 to rewrite it");
            }
        });

        yield return ("Docs: save-format.md states the save version the code writes", () =>
        {
            var doc = Doc("docs/save-format.md");
            Check.True(doc.Contains($"# Save format (schema v{SaveGame.CurrentVersion})"), $"the title says schema v{SaveGame.CurrentVersion}");
            Check.True(doc.Contains($"(currently {SaveGame.CurrentVersion})"), $"the Version row says currently {SaveGame.CurrentVersion}");
            for (int old = 1; old < SaveGame.CurrentVersion; old++) Check.True(doc.Contains($"v{old} "), $"the Version row says what version {old} lacked");
        });

        yield return ("Docs: architecture.md has a row for every part the composition root builds", () =>
        {
            var rows = Table(Doc("docs/architecture.md"), "| Part | Owns");
            var named = rows.SelectMany(r => Ticks(r[0])).ToHashSet();
            var skip = new[] { typeof(GameState), typeof(ContextFactory), typeof(IGameStateSource) };
            var parts = typeof(EngineContext).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic).Where(p => !skip.Contains(p.PropertyType)).Select(p => p.PropertyType.Name).ToList();
            var missing = parts.Where(p => !named.Contains(p)).ToList();
            Check.True(missing.Count == 0, "parts built by EngineContext but missing from the parts table: " + string.Join(", ", missing));
        });

        yield return ("Docs: every effect primitive is described in some page of docs/", () =>
        {
            var registry = new CardDatabase().Registries.Effects;
            var text = string.Concat(Directory.GetFiles(Path.Combine(World.RepoRoot(), "docs"), "*.md").Select(File.ReadAllText));
            var missing = registry.Types.Where(t => !text.Contains($"`{t}`")).ToList();
            Check.True(missing.Count == 0, "primitives no page in docs/ names: " + string.Join(", ", missing));
        });

        yield return ("Docs: the README links every page in docs/", () =>
        {
            var readme = Doc("README.md");
            var missing = Directory.GetFiles(Path.Combine(World.RepoRoot(), "docs"), "*.md").Select(Path.GetFileName).Where(f => !readme.Contains(f!)).ToList();
            Check.True(missing.Count == 0, "docs the README does not mention: " + string.Join(", ", missing));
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
            var text = Doc("docs/save-format.md");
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
