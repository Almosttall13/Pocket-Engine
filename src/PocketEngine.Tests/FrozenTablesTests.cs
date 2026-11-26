using PocketEngine.Effects;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// An independent check on the generated tables. DocsTests compares a table with the page generated from the same data, so once a table is derived from the primitive descriptors
/// it would pass even if the data moved. These tests compare the generated output with a checked-in copy (src/PocketEngine.Tests/frozen/) that nothing regenerates:
/// POCKET_UPDATE_DOCS does not touch it. Changing a frozen file is a deliberate, reviewed edit (it means the generated page changed on purpose).
/// </summary>
public static class FrozenTablesTests
{
    private static string Frozen(string name) =>
        File.ReadAllText(Path.Combine(World.RepoRoot(), "src", "PocketEngine.Tests", "frozen", name)).ReplaceLineEndings("\n");

    /// <summary>The first line that differs, so a failure says where.</summary>
    private static string FirstDifference(string expected, string actual)
    {
        var e = expected.Split('\n'); var a = actual.Split('\n');
        for (int i = 0; i < Math.Max(e.Length, a.Length); i++)
            if (i >= e.Length || i >= a.Length || e[i] != a[i])
                return $"line {i + 1}:\n  frozen:    {(i < e.Length ? e[i] : "(end)")}\n  generated: {(i < a.Length ? a[i] : "(end)")}";
        return "";
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Frozen: the generated field table is the frozen copy (frozen/field-table.md), byte for byte", () =>
        {
            var effects = new CardDatabase().Registries.Effects;
            var generated = EffectFields.Markdown(effects, effects.Types);
            var frozen = Frozen("field-table.md");
            Check.True(generated == frozen, "the field table differs from the frozen copy at " + FirstDifference(frozen, generated));
        });

        yield return ("Frozen: the generated pause table is the frozen copy (frozen/pause-table.md), byte for byte", () =>
        {
            var generated = PauseDocs.Markdown() + "\n";
            var frozen = Frozen("pause-table.md");
            Check.True(generated == frozen, "the pause table differs from the frozen copy at " + FirstDifference(frozen, generated));
        });

        yield return ("Frozen: the pause table generated from the primitives' own PauseDoc is the frozen copy (frozen/pause-table.md), byte for byte", () =>
        {
            var generated = PauseDocs.Markdown(new CardDatabase().Registries.Effects) + "\n";
            var frozen = Frozen("pause-table.md");
            Check.True(generated == frozen, "the pause table built from the descriptors differs from the frozen copy at " + FirstDifference(frozen, generated));
        });

        yield return ("Frozen: the primitives with no field row (\"not audited yet\") are exactly the five passive-only ones, so one leaving or joining that set is a visible change", () =>
        {
            var registry = new CardDatabase().Registries.Effects;
            var unaudited = registry.All.Where(p => EffectFields.RowFor(registry, p.Type) == null).Select(p => p.Type).OrderBy(t => t, StringComparer.Ordinal).ToList();
            var expected = new[] { "CoinModifier", "CoinReroll", "EnergyMultiplier", "HpModifier", "PreviousEvolutionAttacks" };
            Check.True(unaudited.SequenceEqual(expected), "unaudited primitives are now: " + string.Join(", ", unaudited) + " (expected " + string.Join(", ", expected) + ")");
        });
    }
}
