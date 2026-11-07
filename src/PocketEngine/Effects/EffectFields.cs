using System.Reflection;
using System.Text.Json;
using PocketEngine.Model;

namespace PocketEngine.Effects;

/// <summary>
/// Which fields of <see cref="EffectData"/> each primitive reads. EffectData is one flexible record for every primitive (on purpose: a new effect's shape is a JSON decision, not a type), so
/// nothing in the type says that `Draw` has no `energyType`. Without this table a field a primitive ignores loads fine and quietly does nothing - the card reads as correct and plays wrong.
///
/// A primitive listed here accepts the fields <see cref="Common"/> plus the ones named; the loader refuses any other field on it, naming the ones it does take. A primitive NOT listed is not
/// checked (nobody has audited it yet), so adding an entry is how a primitive is brought under the rule. `FieldAuditTests` keeps the table honest from the other side: every field real card
/// data sets on a listed primitive must be in its row, and every row names only primitives and fields that exist.
///
/// The names are the JSON names (camelCase). To use a new field on a listed primitive, add it to its row in the same change that makes the primitive read it.
/// </summary>
public static class EffectFields
{
    /// <summary>What every effect may carry whatever its type: its name, the `id` its result is stored under (the toolkit does that) and the `condition` the engine checks before running it.</summary>
    public static readonly IReadOnlySet<string> Common = new HashSet<string> { "type", "id", "condition" };

    public static readonly IReadOnlyDictionary<string, string[]> Declared = new Dictionary<string, string[]>
    {
        ["Damage"] = new[] { "amount", "target", "chance" },
        ["Heal"] = new[] { "amount", "target", "filter", "chance" },
        ["Draw"] = new[] { "amount", "per", "target" },
        ["ApplyStatus"] = new[] { "target", "status", "statuses", "pick", "recoveryCoins", "chance" },
        ["RemoveStatus"] = new[] { "target", "status", "pick" },
        ["ReduceDamage"] = new[] { "amount" },
        ["SurviveKnockout"] = new[] { "amount" },
        ["KnockoutPoints"] = new[] { "amount" },
        ["ForceNextCoin"] = Array.Empty<string>(),
        ["RerollNextEnergy"] = Array.Empty<string>(),
        ["ChangeNextEnergy"] = new[] { "target", "energyTypes" },
        ["ShuffleHandIntoDeck"] = new[] { "target" },
        ["ShuffleIntoDeck"] = new[] { "target", "public" },
        ["CreateCard"] = new[] { "card", "tag", "destination", "target" },
        ["CopyAttack"] = new[] { "copyFrom", "onUnpayable", "requireCost" },
        ["CopySupporter"] = new[] { "source" },
        ["PutOnBench"] = new[] { "target" },
        ["ArrangeDeckTop"] = new[] { "count" },
        ["Devolve"] = new[] { "target" },
        ["RevealHand"] = new[] { "target", "filter", "public" },
        ["EvolveFromHand"] = new[] { "target", "skipStage" },
        ["ReturnPokemon"] = new[] { "target", "destination" },
        ["MoveDamage"] = new[] { "target", "destination" },
        ["AttachTool"] = new[] { "target" },
        ["ChangeEnergyType"] = new[] { "target" },
    };

    private static readonly (string Json, PropertyInfo Property)[] Properties = typeof(EffectData).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(p => (JsonNamingPolicy.CamelCase.ConvertName(p.Name), p)).ToArray();

    /// <summary>The JSON names of every field this effect sets (non-null).</summary>
    public static IEnumerable<string> SetFields(EffectData e) => Properties.Where(p => p.Property.GetValue(e) != null).Select(p => p.Json);

    /// <summary>Every JSON field name EffectData has.</summary>
    public static IEnumerable<string> AllFields => Properties.Select(p => p.Json);

    /// <summary>The fields this effect sets that its primitive does not read (empty if the primitive is not in the table).</summary>
    public static List<string> Unread(EffectData e)
    {
        if (!Declared.TryGetValue(e.Type, out var allowed)) return new();
        return SetFields(e).Where(f => !Common.Contains(f) && !allowed.Contains(f)).ToList();
    }

    /// <summary>The table for docs/authoring-cards-and-effects.md, one row per primitive (rewritten by `POCKET_UPDATE_DOCS=1`, checked by DocsTests).</summary>
    public static string Markdown(IEnumerable<string> primitives)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("| Primitive | Fields it reads (besides `type`, `id`, `condition`) |").AppendLine("|---|---|");
        foreach (var type in primitives.OrderBy(t => t, StringComparer.Ordinal))
            sb.AppendLine(Declared.TryGetValue(type, out var f)
                ? $"| `{type}` | {(f.Length == 0 ? "none" : string.Join(", ", f.Select(x => $"`{x}`")))} |"
                : $"| `{type}` | not audited yet: any field loads, so check its section of this guide |");
        return sb.ToString().ReplaceLineEndings("\n"); // AppendLine writes CRLF on Windows; the docs and the check are LF
    }

    public static string TakenBy(string type) => Declared.TryGetValue(type, out var allowed) && allowed.Length > 0 ? string.Join(", ", allowed.Select(a => $"`{a}`")) : "no fields beyond `id` and `condition`";
}
