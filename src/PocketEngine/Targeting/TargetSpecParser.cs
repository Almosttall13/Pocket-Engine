using System.Text.Json;
using PocketEngine.Model;

namespace PocketEngine.Targeting;

/// <summary>
/// Parses the canonical (object) JSON form of a TargetSpec (targeting-schema §3, §5, §7). String
/// shorthands go through TargetSpecs. Throws FormatException with a path-bearing message on
/// malformed input so the card loader can report "card key + where".
/// </summary>
public static class TargetSpecParser
{
    public static TargetSpec Parse(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.String) return TargetSpecs.FromKeyword(e.GetString()!);
        Require(e, JsonValueKind.Object, "target");

        if (e.TryGetProperty("ref", out var r) && e.TryGetProperty("of", out _)) return new ResultReferenceTarget(Str(r, "target.ref"));
        if (e.TryGetProperty("type", out var t))
        {
            return Str(t, "target.type") switch
            {
                "self" => new SelfTarget(),
                "resultReference" => new ResultReferenceTarget(Str(Get(e, "ref", "target"), "target.ref")),
                var other => throw new FormatException($"target.type: unknown '{other}'"),
            };
        }
        if (e.TryGetProperty("query", out var q))
        {
            var sel = Get(e, "selection", "target");
            if (sel.TryGetProperty("query", out _))
                throw new FormatException("target.selection: a SelectionSpec cannot contain a nested query (nested continuation is out of scope; use sequential steps linked by id/ref, schema §11.3)");
            return new QueryTarget(ParseQuery(q, "target.query"), ParseSelection(sel));
        }
        throw new FormatException("target: expected a keyword string, {type}, {ref,of}, or {query,selection}");
    }

    public static TargetQuery ParseQuery(JsonElement q, string path)
    {
        Require(q, JsonValueKind.Object, path);
        if (q.TryGetProperty("controller", out _))
            throw new FormatException($"{path}.controller: retired - Pocket has no control-change effects, so owner == controller (schema §5)");

        var zoneEl = Get(q, "zone", path);
        var loc = Get(zoneEl, "location", path + ".zone");
        var locations = loc.ValueKind == JsonValueKind.Array ? loc.EnumerateArray().Select(x => Str(x, path + ".zone.location")).ToList() : new List<string> { Str(loc, path + ".zone.location") };

        TargetQuery? attachedQuery = null; string? attachedRef = null;
        if (zoneEl.TryGetProperty("attachedTo", out var at))
        {
            if (at.TryGetProperty("resultReference", out var rr)) attachedRef = Str(rr, path + ".zone.attachedTo.resultReference");
            else attachedQuery = ParseQuery(at, path + ".zone.attachedTo");
        }

        return new TargetQuery
        {
            Entity = EntityKinds(Get(q, "entity", path), path + ".entity")[0],
            AlsoEntities = EntityKinds(Get(q, "entity", path), path + ".entity").Skip(1).ToList(),
            Zone = new ZoneSpec(locations, attachedQuery, attachedRef),
            Owner = q.TryGetProperty("owner", out var o) ? Str(o, path + ".owner") : "any",
            Filters = q.TryGetProperty("filters", out var f) ? f.EnumerateArray().Select(ParsePredicate).ToList() : Array.Empty<Predicate>(),
            Relationships = q.TryGetProperty("relationships", out var rel)
                ? rel.EnumerateArray().Select(x => new Relationship(
                    Str(Get(x, "type", path + ".relationships"), "type"),
                    Str(Get(x, "ref", path + ".relationships"), "ref"),
                    x.TryGetProperty("negate", out var n) && n.GetBoolean())).ToList()
                : Array.Empty<Relationship>(),
        };
    }

    /// <summary>`entity` is a string, or a non-empty list of strings (several kinds in one query).</summary>
    private static List<string> EntityKinds(JsonElement el, string path)
    {
        if (el.ValueKind != JsonValueKind.Array) return new() { Str(el, path) };
        var kinds = el.EnumerateArray().Select(x => Str(x, path)).ToList();
        if (kinds.Count == 0) throw new FormatException($"{path}: entity list is empty");
        return kinds;
    }

    public static Predicate ParsePredicate(JsonElement p) => new()
    {
        Subject = p.TryGetProperty("subject", out var s) ? s.GetString() : null,
        Check = Str(Get(p, "check", "predicate"), "predicate.check"),
        Operator = p.TryGetProperty("operator", out var o) ? o.GetString() : null,
        Value = p.TryGetProperty("value", out var v) ? v.Clone() : default,
        EnergyType = p.TryGetProperty("energyType", out var et) ? et.GetString() : null,
        Negate = p.TryGetProperty("negate", out var n) && n.GetBoolean(),
    };

    public static SelectionSpec ParseSelection(JsonElement s)
    {
        var c = Get(s, "cardinality", "selection");
        string mode = Str(Get(c, "mode", "selection.cardinality"), "selection.cardinality.mode");
        Cardinality card = mode switch
        {
            "exactly" => ParseExactly(c),
            "all" => new AllCardinality(),
            "playerChoice" => new PlayerChoiceCardinality(Int(c, "min", 0), c.TryGetProperty("max", out var mx) && mx.ValueKind == JsonValueKind.Number ? mx.GetInt32() : int.MaxValue),
            "distribute" => new DistributeCardinality(
                Int(c, "total", 0),
                c.TryGetProperty("perTargetMax", out var pm) ? pm.GetInt32() : null,
                !c.TryGetProperty("exact", out var ex) || ex.GetBoolean()),
            _ => throw new FormatException($"selection.cardinality.mode: unknown '{mode}'"),
        };
        return new SelectionSpec
        {
            Cardinality = card,
            SelectionMode = s.TryGetProperty("selectionMode", out var sm) ? sm.GetString() : null,
            Chooser = s.TryGetProperty("chooser", out var ch) ? ch.GetString() : null,
            Required = s.TryGetProperty("required", out var rq) && rq.GetBoolean(),
            WithReplacement = s.TryGetProperty("withReplacement", out var wr) && wr.GetBoolean(),
            Prompt = s.TryGetProperty("prompt", out var pr) ? PromptText(pr) : null,
            PromptMessage = s.TryGetProperty("prompt", out var promptLocales) && PromptLocales(promptLocales) is { } locales ? ChoicePrompt.Authored(locales) : null,
        };
    }

    /// <summary>A prompt is presentation text: a plain string, or a locale map like every other player-facing string in card data ({"en": ..., "es": ...}) - English wins, else the first locale.</summary>
    private static string? PromptText(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Null => null,
        JsonValueKind.Object => (e.TryGetProperty("en", out var en) && en.ValueKind == JsonValueKind.String ? en.GetString()
                                 : e.EnumerateObject().Select(p => p.Value.GetString()).FirstOrDefault()),
        _ => throw new FormatException("selection.prompt: expected a string or a locale object"),
    };

    /// <summary>The prompt with every locale it was written in, for a client to show in its own language.</summary>
    private static LocalizedText? PromptLocales(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => LocalizedText.FromPlainString(e.GetString() ?? ""),
        JsonValueKind.Object => new LocalizedText(e.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String)
            .ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.Ordinal)),
        _ => null,
    };

    private static ExactlyCardinality ParseExactly(JsonElement c)
    {
        var v = Get(c, "value", "selection.cardinality");
        if (v.ValueKind == JsonValueKind.Number) return new ExactlyCardinality(v.GetInt32());
        // "for each Pokemon put into your hand in this way" (May): the count an earlier effect produced, `{ "ref": "id" }`.
        if (v.ValueKind == JsonValueKind.Object && v.TryGetProperty("ref", out var refId))
            return new ExactlyCardinality(0, new CountSpec(CountSpec.ResultSubject, Str(refId, "selection.cardinality.value.ref")));
        var per = Get(v, "per", "selection.cardinality.value");
        int minus = per.TryGetProperty("minus", out var m) ? (m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var n) && n >= 0 ? n : throw new FormatException("per.minus: expected a whole number of 0 or more")) : 0;
        return new ExactlyCardinality(0, new CountSpec(Str(Get(per, "subject", "per"), "per.subject"), Str(Get(per, "count", "per"), "per.count"), minus, per.TryGetProperty("filter", out var f) ? ParseFilter(f) : null));
    }

    /// <summary>The same shorthand as an effect's `per.filter`, read by the same converter; which keys it takes is checked with the count (<see cref="TargetSpecValidator"/>).</summary>
    private static Dictionary<string, string>? ParseFilter(JsonElement f)
    {
        var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(f.GetRawText()));
        reader.Read();
        try { return new FilterConverter().Read(ref reader, typeof(Dictionary<string, string>), JsonSerializerOptions.Default); }
        catch (JsonException error) { throw new FormatException("per.filter: " + error.Message, error); }
    }

    private static JsonElement Get(JsonElement e, string name, string path) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : throw new FormatException($"{path}: missing '{name}'");
    private static string Str(JsonElement e, string path) =>
        e.ValueKind == JsonValueKind.String ? e.GetString()! : throw new FormatException($"{path}: expected a string");
    private static int Int(JsonElement e, string name, int fallback) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : fallback;
    private static void Require(JsonElement e, JsonValueKind kind, string path)
    {
        if (e.ValueKind != kind) throw new FormatException($"{path}: expected {kind}");
    }
}
