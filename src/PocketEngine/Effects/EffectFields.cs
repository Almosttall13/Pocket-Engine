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
        ["KnockoutDestination"] = new[] { "destination" },
        ["ForceNextCoin"] = Array.Empty<string>(),
        ["EndTurn"] = Array.Empty<string>(),
        ["ReturnTrainerToHand"] = Array.Empty<string>(),
        ["Choose"] = new[] { "options" },
        ["RerollNextEnergy"] = Array.Empty<string>(),
        ["ChangeNextEnergy"] = new[] { "target", "energyTypes" },
        ["ShuffleHandIntoDeck"] = new[] { "target" },
        ["ShuffleDeck"] = new[] { "target" },
        ["ShuffleIntoDeck"] = new[] { "target", "public" },
        ["SwapWithDeck"] = new[] { "filter", "target" },
        ["LookAtDeck"] = new[] { "target", "count", "take", "destination", "remainder", "filter" },
        ["CreateCard"] = new[] { "card", "tag", "destination", "target" },
        ["CopyAttack"] = new[] { "copyFrom", "onUnpayable", "requireCost" },
        ["CopySupporter"] = new[] { "source" },
        ["PutOnBench"] = new[] { "target" },
        ["ArrangeDeckTop"] = new[] { "count", "per", "target" },
        ["Devolve"] = new[] { "target" },
        ["RevealHand"] = new[] { "target", "filter", "public" },
        ["RevealDeck"] = new[] { "target", "filter", "public" },
        ["EvolveFromHand"] = new[] { "target", "skipStage" },
        ["ReturnPokemon"] = new[] { "target", "destination" },
        ["KnockOut"] = new[] { "target" },
        ["StatusDamageModifier"] = new[] { "amount", "binding", "status" },
        ["WeaknessMultiplier"] = new[] { "amount", "binding" },
        ["MoveDamage"] = new[] { "target", "destination", "amount" },
        ["AttachTool"] = new[] { "target" },
        ["ChangeEnergyType"] = new[] { "target" },
        // Added in Milestone 3 (plan step 3.1): the primitives that produce or read results and are most often composed. Each row is what the code reads plus what real card data sets.
        ["FlipCoins"] = new[] { "coins", "mode", "onHeads", "onTails", "perHeads", "target" },
        ["Switch"] = new[] { "target", "destination", "chooser" },
        ["Search"] = new[] { "count", "destination", "filter", "source", "target" },
        ["TakeRandomFromOpponentDiscard"] = new[] { "count", "filter" },
        ["SearchRandom"] = new[] { "count", "destination", "filter", "source", "target" },
        ["VariableDamage"] = new[] { "amount", "amounts", "per", "target", "direction" },
        ["Discard"] = new[] { "target", "filter", "destination" },
        ["EvolveFromDeck"] = new[] { "target", "filter" },
        // The standing effects (they produce the Pokemon they stand on, so an id can name it). `binding` is the passive-ability binding; `appliesWhen` the passive's own condition.
        ["ExtraRandomPick"] = new[] { "amount", "attackId", "duration" },
        ["CostModifier"] = new[] { "amount", "appliesWhen", "attackId", "binding", "costType", "duration", "energyType", "target" },
        ["RetreatCost"] = new[] { "amount", "appliesWhen", "attackId", "binding", "costType", "duration", "energyType", "target" },
        ["DamageModifier"] = new[] { "amount", "appliesToBench", "appliesWhen", "attackId", "binding", "direction", "duration", "nonStackingGroup", "target" },
        ["DamagePrevention"] = new[] { "direction", "duration", "includesAbilityDamage", "target" },
        ["EffectPrevention"] = new[] { "direction", "duration", "target" },
        ["Denial"] = new[] { "attackId", "binding", "deny", "duration", "gate", "pick", "scope", "statuses", "target" },
        ["Reaction"] = new[] { "binding", "duration", "on", "target", "then" },
    };

    private static readonly (string Json, PropertyInfo Property)[] Properties = typeof(EffectData).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(p => (JsonNamingPolicy.CamelCase.ConvertName(p.Name), p)).ToArray();

    /// <summary>The JSON names of every field this effect sets (non-null).</summary>
    public static IEnumerable<string> SetFields(EffectData e) => Properties.Where(p => p.Property.GetValue(e) != null).Select(p => p.Json);

    /// <summary>Every JSON field name EffectData has.</summary>
    public static IEnumerable<string> AllFields => Properties.Select(p => p.Json);

    /// <summary>
    /// The fields the primitive named `type` reads, or null when it is not audited. The primitive's own <see cref="EffectPrimitive.Reads"/> wins; a primitive that has none uses its row in
    /// <see cref="Declared"/> (the rows not yet moved onto the descriptors).
    /// </summary>
    public static string[]? RowFor(EffectRegistry registry, string type) =>
        registry.TryGet(type, out var primitive) && primitive.Reads != null ? primitive.Reads
        : primitive != null ? Declared.GetValueOrDefault(type)       // a registered primitive that does not state `Reads` (Replace takes the replacement as it is: see EffectPrimitive.Reads)
        : null;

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
