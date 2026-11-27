namespace PocketEngine.Effects;

/// <summary>
/// What each primitive asks of a player when it pauses, as docs/engine/effect-contract.md prints it. The pause table in that page is GENERATED from the primitives' own
/// <see cref="EffectPrimitive.PauseDoc"/> (<c>POCKET_UPDATE_DOCS=1</c> rewrites it), and DocsTests checks every built-in primitive has one that agrees with its <c>MayPause</c>:
/// a new primitive that can pause states what it asks on its descriptor, and the page follows.
/// </summary>
internal static class PauseDocs
{
    public sealed record Row((string Name, string? Note)[] Primitives, bool CanPause, string Asks);

    /// <summary>
    /// The rows worked out from the primitives' own <see cref="EffectPrimitive.PauseDoc"/>: primitives in table order, neighbours with the same `Asks` sharing a row, those that never pause
    /// (no `Asks`) in the last row. A primitive with no `PauseDoc` (registered from outside the engine) is not part of the page.
    /// </summary>
    public static IReadOnlyList<Row> RowsFrom(EffectRegistry registry)
    {
        var rows = new List<Row>();
        var ordered = registry.All.Where(p => p.PauseDoc != null).OrderBy(p => p.PauseDoc!.Order).ToList();
        for (int i = 0; i < ordered.Count;)
        {
            var asks = ordered[i].PauseDoc!.Asks;
            int j = i;
            while (j < ordered.Count && ordered[j].PauseDoc!.Asks == asks) j++;
            rows.Add(new(ordered.Skip(i).Take(j - i).Select(p => (p.Type, p.PauseDoc!.Note)).ToArray(), asks != null, asks ?? "-"));
            i = j;
        }
        return rows;
    }

    /// <summary>The markdown table, header first, from the primitives' own <see cref="EffectPrimitive.PauseDoc"/>.</summary>
    public static string Markdown(EffectRegistry registry) => Markdown(RowsFrom(registry));

    private static string Markdown(IEnumerable<Row> rows)
    {
        var lines = new List<string> { "| Primitive | Can pause? | What it asks |", "|---|---|---|" };
        foreach (var (primitives, canPause, asks) in rows)
            lines.Add($"| {string.Join(", ", primitives.Select(p => p.Note == null ? $"`{p.Name}`" : $"`{p.Name}` ({p.Note})"))} | {(canPause ? "yes" : "no")} | {asks} |");
        return string.Join("\n", lines);
    }
}
