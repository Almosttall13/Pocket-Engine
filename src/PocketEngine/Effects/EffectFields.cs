using System.Reflection;
using System.Text.Json;
using PocketEngine.Model;

namespace PocketEngine.Effects;

/// <summary>
/// Which fields of <see cref="EffectData"/> each primitive reads, stated by the primitive itself as <see cref="EffectPrimitive.Reads"/>. EffectData is one flexible record for every primitive (on purpose: a new effect's shape is a JSON decision, not a type), so
/// nothing in the type says that `Draw` has no `energyType`. Without a declared list a field a primitive ignores loads fine and quietly does nothing - the card reads as correct and plays wrong.
///
/// A primitive that states `Reads` accepts the fields <see cref="Common"/> plus the ones named; the loader refuses any other field on it, naming the ones it does take. A primitive with no `Reads`
/// (null) is not checked (nobody has audited it yet; this is also the default for a primitive registered from outside the engine), so stating `Reads` is how a primitive is brought under the rule.
/// `FieldAuditTests` keeps the lists honest from the other side: every field real card data sets on an audited primitive must be in its `Reads`, and every `Reads` names only fields that exist.
///
/// The names are the JSON names (camelCase). To use a new field on an audited primitive, add it to its `Reads` in the same change that makes the primitive read it.
/// </summary>
public static class EffectFields
{
    /// <summary>What every effect may carry whatever its type: its name, the `id` its result is stored under (the toolkit does that) and the `condition` the engine checks before running it.</summary>
    public static readonly IReadOnlySet<string> Common = new HashSet<string> { "type", "id", "condition" };

    private static readonly (string Json, PropertyInfo Property)[] Properties = typeof(EffectData).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(p => (JsonNamingPolicy.CamelCase.ConvertName(p.Name), p)).ToArray();

    /// <summary>The JSON names of every field this effect sets (non-null).</summary>
    public static IEnumerable<string> SetFields(EffectData e) => Properties.Where(p => p.Property.GetValue(e) != null).Select(p => p.Json);

    /// <summary>Every JSON field name EffectData has.</summary>
    public static IEnumerable<string> AllFields => Properties.Select(p => p.Json);

    /// <summary>The fields the primitive named `type` reads (its <see cref="EffectPrimitive.Reads"/>), or null when it is not registered or not audited.</summary>
    public static string[]? RowFor(EffectRegistry registry, string type) => registry.TryGet(type, out var primitive) ? primitive.Reads : null;

    /// <summary>The fields this effect sets that its primitive does not read (empty if the primitive is not audited).</summary>
    public static List<string> Unread(EffectRegistry registry, EffectData e)
    {
        if (RowFor(registry, e.Type) is not { } allowed) return new();
        return SetFields(e).Where(f => !Common.Contains(f) && !allowed.Contains(f)).ToList();
    }

    /// <summary>The table for docs/authoring-cards-and-effects.md, one row per primitive (rewritten by `POCKET_UPDATE_DOCS=1`, checked by DocsTests).</summary>
    public static string Markdown(EffectRegistry registry, IEnumerable<string> primitives)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("| Primitive | Fields it reads (besides `type`, `id`, `condition`) |").AppendLine("|---|---|");
        foreach (var type in primitives.OrderBy(t => t, StringComparer.Ordinal))
            sb.AppendLine(RowFor(registry, type) is { } f
                ? $"| `{type}` | {(f.Length == 0 ? "none" : string.Join(", ", f.Select(x => $"`{x}`")))} |"
                : $"| `{type}` | not audited yet: any field loads, so check its section of this guide |");
        return sb.ToString().ReplaceLineEndings("\n"); // AppendLine writes CRLF on Windows; the docs and the check are LF
    }

    public static string TakenBy(EffectRegistry registry, string type) => RowFor(registry, type) is { Length: > 0 } allowed ? string.Join(", ", allowed.Select(a => $"`{a}`")) : "no fields beyond `id` and `condition`";
}
