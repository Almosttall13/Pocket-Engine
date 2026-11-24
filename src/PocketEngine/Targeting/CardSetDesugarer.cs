using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PocketEngine.Targeting;

/// <summary>
/// Rewrites a card-set JSON file so every effect `target` is in its canonical TargetSpec object form
/// (targeting-schema §16), using the SAME desugaring the engine applies at run time (TargetSpecs) - so the output
/// is, by construction, what the engine already resolves the shorthand to.
///
/// What is rewritten:
///   - keyword targets ("chooseOwnWater", "activeOpponent", ...)            -> {"query": ..., "selection": ...} / {"type": "self"}
///   - {"ref": id, "of": "target"}                                          -> {"type": "resultReference", "ref": id}
///   - an OMITTED target on an effect whose primitive has a default target  -> that default, made explicit
///     (Heal -> self, ApplyStatus -> activeOpponent, CostModifier -> activeSelf, ...; benchSelf for a distribution)
/// What is deliberately left alone: {"ref", "of": "count"} (a count, not a target); targets that are already objects;
/// MoveEnergy `source`/`destination` and every `condition`/`per` subject (they are not `target` fields, and the engine has no
/// canonical form for them yet); ArrangeDeckTop's player keyword (it names a deck's owner, not a Pokemon selection);
/// and everything that is not a target (text, costs, damage, ...).
/// Idempotent: desugaring already-desugared text returns it unchanged.
/// </summary>
public static class CardSetDesugarer
{
    /// <summary>The target each primitive falls back to when the card omits one (the defaults in the effect primitives).</summary>
    public static readonly IReadOnlyDictionary<string, string> DefaultTargets = new Dictionary<string, string>
    {
        ["Damage"] = "defendingActive", ["ApplyStatus"] = "defendingActive", ["RemoveStatus"] = "activeSelf",
        ["Heal"] = "self", ["AttachEnergy"] = "self", ["DamageModifier"] = "self", ["DamagePrevention"] = "self", ["FlipCoins"] = "self",
        ["EnergyDiscard"] = "self", ["Discard"] = "handOpponent", ["Switch"] = "self", ["Draw"] = "self", ["CostModifier"] = "activeSelf",
    };

    private static readonly JsonSerializerOptions Output = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string DesugarText(string json)
    {
        var root = JsonNode.Parse(json) ?? throw new FormatException("Empty card set");
        foreach (var card in root["cards"]?.AsArray() ?? new JsonArray())
        {
            if (card is not JsonObject c) continue;
            Effects(c["trainer"]?["effects"], standing: c["trainer"]?["kind"]?.GetValue<string>() is "tool" or "stadium"); // a Tool's or a Stadium's effects are standing: read, never run
            Effects(c["trainer"]?["ability"]?["effects"]);
            Effects(c["trainer"]?["endOfTurn"]);
            foreach (var attack in c["pokemon"]?["attacks"]?.AsArray() ?? new JsonArray()) Effects(attack?["effects"]);
            foreach (var ability in c["pokemon"]?["abilities"]?.AsArray() ?? new JsonArray()) Effects(ability?["effects"], standing: ability?["usage"]?.GetValue<string>() == "passive");
        }
        // System.Text.Json (.NET 8, which has no newline option) indents with the PLATFORM's line ending: CRLF on Windows. The generated files are LF everywhere
        // (data/cards-desugared is committed, and compared byte for byte by a test and by tools/ci.sh), so the output is pinned to LF here, whatever the platform
        // - and whatever line endings the input had.
        var text = root.ToJsonString(Output).Replace("\r\n", "\n");
        return json.EndsWith('\n') ? text + "\n" : text;
    }

    /// <param name="standing">A passive ability / Tool: its effects are read, not run, and act on their holder, so omitted targets are NOT made explicit.</param>
    private static void Effects(JsonNode? list, bool standing = false)
    {
        if (list is not JsonArray effects) return;
        foreach (var node in effects)
        {
            if (node is not JsonObject e) continue;
            string type = e["type"]?.GetValue<string>() ?? "";

            switch (e["target"])
            {
                case JsonValue when type == "ArrangeDeckTop":
                    break; // The primitive validates a player keyword, not a Pokemon TargetSpec.
                case JsonValue v when v.TryGetValue<string>(out var keyword):
                    e["target"] = TargetSpecWriter.Write(TargetSpecs.FromKeyword(keyword));
                    break;
                case JsonObject r when r.ContainsKey("ref"):
                    string of = r["of"]?.GetValue<string>() ?? "target";
                    if (of == "target") e["target"] = TargetSpecWriter.Write(new ResultReferenceTarget(r["ref"]!.GetValue<string>()));
                    break; // "of": "count" is a count, not a target
                case null when standing: break;
                case null:
                    string? fallback = type == "AttachEnergy" && e["distribution"] != null ? "benchSelf"
                        : DefaultTargets.GetValueOrDefault(type);
                    if (fallback != null) InsertAfterType(e, "target", TargetSpecWriter.Write(TargetSpecs.FromKeyword(fallback)));
                    break;
            }

            foreach (var nested in new[] { "onHeads", "onTails", "perHeads", "then" }) Effects(e[nested], standing: false);
        }
    }

    /// <summary>JsonObject in .NET 8 can only append, so rebuild the property order to put the new key right after "type".</summary>
    private static void InsertAfterType(JsonObject e, string key, JsonNode value)
    {
        var props = e.Select(kv => (kv.Key, kv.Value)).ToList();
        foreach (var (k, _) in props) e.Remove(k);
        foreach (var (k, v) in props)
        {
            e[k] = v;
            if (k == "type") e[key] = value;
        }
        if (!e.ContainsKey(key)) e[key] = value;
    }
}
