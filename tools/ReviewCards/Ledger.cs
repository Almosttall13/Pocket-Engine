using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ReviewCards;

/// <summary>One line of the review ledger: the card as it was when a person last signed it off.</summary>
public sealed record LedgerEntry(string Hash, string Reviewed, string By, string? Note, Dictionary<string, string>? Waived);

/// <summary>
/// <c>data/review-ledger.json</c>: for every released card, the hash of the card as it was reviewed, who reviewed it and when. A released card whose hash no longer matches was edited after its review,
/// and a released card with no entry was never reviewed: either fails the tests until <c>ReviewCards accept</c> / <c>promote</c> records a new review. `by: "baseline"` marks the cards that were released
/// before the ledger existed (taken as reviewed at that moment, not re-checked by a person). `waived` lists mechanical checks a reviewer decided to disagree with, each with the reason.
/// </summary>
public static class Ledger
{
    /// <summary>The card in a form that does not depend on layout or key order: keys sorted, compact.</summary>
    public static string Canonical(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject o => "{" + string.Join(",", o.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => JsonSerializer.Serialize(kv.Key) + ":" + Canonical(kv.Value))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Canonical)) + "]",
        _ => node.ToJsonString(),
    };

    public static string Hash(JsonNode card) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(card))))[..16].ToLowerInvariant();

    public static SortedDictionary<string, LedgerEntry> Load(string path)
    {
        var entries = new SortedDictionary<string, LedgerEntry>(StringComparer.Ordinal);
        if (!File.Exists(path)) return entries;
        foreach (var (id, e) in JsonNode.Parse(File.ReadAllText(path))!["entries"]!.AsObject())
            entries[id] = new LedgerEntry(e!["hash"]!.GetValue<string>(), e["reviewed"]!.GetValue<string>(), e["by"]!.GetValue<string>(), e["note"]?.GetValue<string>(),
                e["waived"]?.AsObject().ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<string>()));
        return entries;
    }

    public static void Save(string path, SortedDictionary<string, LedgerEntry> entries)
    {
        var o = new JsonObject();
        foreach (var (id, e) in entries)
        {
            var node = new JsonObject { ["hash"] = e.Hash, ["reviewed"] = e.Reviewed, ["by"] = e.By };
            if (e.Note != null) node["note"] = e.Note;
            if (e.Waived is { Count: > 0 }) node["waived"] = new JsonObject(e.Waived.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
            o[id] = node;
        }
        var root = new JsonObject { ["version"] = 1, ["entries"] = o };
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
    }
}
