using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.Targeting;

namespace PocketEngine.Model;

/// <summary>
/// Refuses a MEMBER the loader does not know in a card's conditions and filters, instead of dropping it silently (Trainer Coverage F2).
/// The deserializer ignores what it does not read, so a misspelt or misplaced member (`filter` inside an `energyAttached` condition, where the member is `energyType`; `quantifer`) used to load and
/// leave a condition that checks something other than what the card says. Applies to every `condition` array (and the `anyOf` / `allOf` inside it) and every query `filters` array in a set file.
/// A member whose name starts with `_` or `x-` is a NOTE for the person who wrote the card (`"_note": "try +60?"`): it is allowed and ignored. A host that wants to experiment may load
/// leniently (<see cref="CardDatabase.LenientMembers"/>): each such member then becomes a warning in <see cref="CardDatabase.Warnings"/> instead of a refusal.
/// The known names come from the model classes themselves (<see cref="EffectCondition"/>, <see cref="Predicate"/>), so adding a member to one needs no change here.
/// </summary>
internal static class CardMemberCheck
{
    private static readonly HashSet<string> ConditionMembers = NamesOf(typeof(EffectCondition));
    private static readonly HashSet<string> FilterMembers = NamesOf(typeof(Predicate));

    private static HashSet<string> NamesOf(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always } && p.GetCustomAttribute<JsonExtensionDataAttribute>() == null)
        .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(p.Name))
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>One message per unknown member, each saying where it is and what was probably meant.</summary>
    public static List<string> Problems(string rawJson)
    {
        var problems = new List<string>();
        using var doc = JsonDocument.Parse(rawJson, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        Walk(doc.RootElement, "$", problems);
        return problems;
    }

    private static void Walk(JsonElement e, string path, List<string> problems)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var member in e.EnumerateObject())
                {
                    var at = $"{path}.{member.Name}";
                    if (member.Name is "condition" or "playCondition" && member.Value.ValueKind == JsonValueKind.Array) Entries(member.Value, at, ConditionMembers, "condition", problems);
                    else if (member.Name == "filters" && member.Value.ValueKind == JsonValueKind.Array) Entries(member.Value, at, FilterMembers, "filter", problems);
                    Walk(member.Value, at, problems);
                }
                break;
            case JsonValueKind.Array:
                int i = 0;
                foreach (var item in e.EnumerateArray()) Walk(item, $"{path}[{i++}]", problems);
                break;
        }
    }

    private static void Entries(JsonElement array, string path, HashSet<string> known, string kind, List<string> problems)
    {
        int i = 0;
        foreach (var entry in array.EnumerateArray())
        {
            Entry(entry, $"{path}[{i++}]", known, kind, problems);
        }
    }

    private static void Entry(JsonElement entry, string path, HashSet<string> known, string kind, List<string> problems)
    {
        if (entry.ValueKind != JsonValueKind.Object) return;
        string? check = entry.TryGetProperty("check", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        foreach (var member in entry.EnumerateObject())
        {
            if (known.Contains(member.Name) || IsNote(member.Name)) continue;
            problems.Add($"{path}: unknown {kind} member '{member.Name}'{Hint(member.Name, check, known)}");
        }
        if (known == ConditionMembers)
            foreach (var group in new[] { "anyOf", "allOf" })
                if (entry.TryGetProperty(group, out var list) && list.ValueKind == JsonValueKind.Array) Entries(list, $"{path}.{group}", known, kind, problems);
    }

    /// <summary>A note for the card's author: ignored by the loader.</summary>
    public static bool IsNote(string name) => name.StartsWith('_') || name.StartsWith("x-", StringComparison.Ordinal);

    private static string Hint(string name, string? check, HashSet<string> known)
    {
        if (check is "energyAttached" or "energyAttachedBeyondCost" && name is "filter" or "type" or "energy") return " (did you mean 'energyType'?)";
        var near = known.OrderBy(k => Distance(name.ToLowerInvariant(), k.ToLowerInvariant())).First();
        var tail = $". Known members: {string.Join(", ", known.OrderBy(k => k, StringComparer.Ordinal))}. A member starting with '_' or 'x-' is a note and is ignored";
        return Distance(name.ToLowerInvariant(), near.ToLowerInvariant()) <= 2 ? $" (did you mean '{near}'?){tail}" : tail;
    }

    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
