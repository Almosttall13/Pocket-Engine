using System.Text.Json;
using System.Text.Json.Nodes;

namespace PocketEngine.Targeting;

/// <summary>
/// Writes a TargetSpec in its canonical JSON object form - the exact inverse of TargetSpecParser
/// (targeting-schema §3, §5, §7). Defaults are omitted (owner "any", exact:true, required:false, a
/// playerChoice with no max), so a spec is written the way an author would write it by hand.
/// Round-trip property, tested: Parse(Write(spec)) writes back to identical JSON.
/// </summary>
public static class TargetSpecWriter
{
    public static JsonNode Write(TargetSpec spec) => spec switch
    {
        SelfTarget => new JsonObject { ["type"] = "self" },
        ResultReferenceTarget r => new JsonObject { ["type"] = "resultReference", ["ref"] = r.Ref },
        QueryTarget q => new JsonObject { ["query"] = WriteQuery(q.Query), ["selection"] = WriteSelection(q.Selection) },
        _ => throw new InvalidOperationException($"Unknown TargetSpec {spec.GetType().Name}"),
    };

    public static JsonObject WriteQuery(TargetQuery q)
    {
        var zone = new JsonObject
        {
            ["location"] = q.Zone.Locations.Count == 1 ? JsonValue.Create(q.Zone.Locations[0]) : new JsonArray(q.Zone.Locations.Select(l => (JsonNode?)JsonValue.Create(l)).ToArray()),
        };
        if (q.Zone.AttachedToQuery != null) zone["attachedTo"] = WriteQuery(q.Zone.AttachedToQuery);
        else if (q.Zone.AttachedToRef != null) zone["attachedTo"] = new JsonObject { ["resultReference"] = q.Zone.AttachedToRef };

        var o = new JsonObject { ["entity"] = q.AlsoEntities.Count == 0 ? JsonValue.Create(q.Entity) : new JsonArray(q.Kinds.Select(k => (JsonNode?)JsonValue.Create(k)).ToArray()), ["zone"] = zone };
        if (q.Owner != "any") o["owner"] = q.Owner;
        if (q.Filters.Count > 0) o["filters"] = new JsonArray(q.Filters.Select(f => (JsonNode?)WritePredicate(f)).ToArray());
        if (q.Relationships.Count > 0)
            o["relationships"] = new JsonArray(q.Relationships.Select(r =>
            {
                var rel = new JsonObject { ["type"] = r.Type, ["ref"] = r.Ref };
                if (r.Negate) rel["negate"] = true;
                return (JsonNode?)rel;
            }).ToArray());
        return o;
    }

    public static JsonObject WritePredicate(Predicate p)
    {
        var o = new JsonObject();
        if (p.Subject != null) o["subject"] = p.Subject;
        o["check"] = p.Check;
        if (p.Operator != null) o["operator"] = p.Operator;
        if (p.Value.ValueKind != JsonValueKind.Undefined) o["value"] = JsonNode.Parse(p.Value.GetRawText());
        if (p.EnergyType != null) o["energyType"] = p.EnergyType;
        if (p.Negate) o["negate"] = true;
        return o;
    }

    public static JsonObject WriteSelection(SelectionSpec s)
    {
        var card = s.Cardinality switch
        {
            ExactlyCardinality { Per: { } per } => new JsonObject
            {
                ["mode"] = "exactly",
                ["value"] = new JsonObject { ["per"] = Counted(per) },
            },
            ExactlyCardinality e => new JsonObject { ["mode"] = "exactly", ["value"] = e.Value },
            AllCardinality => new JsonObject { ["mode"] = "all" },
            PlayerChoiceCardinality pc => Bounded(pc),
            DistributeCardinality d => Distribute(d),
            _ => throw new InvalidOperationException($"Unknown cardinality {s.Cardinality.GetType().Name}"),
        };
        var o = new JsonObject { ["cardinality"] = card };
        if (s.SelectionMode != null) o["selectionMode"] = s.SelectionMode;
        if (s.Chooser != null) o["chooser"] = s.Chooser;
        if (s.Required) o["required"] = true;
        if (s.WithReplacement) o["withReplacement"] = true;
        if (s.Prompt != null) o["prompt"] = s.Prompt;
        return o;

        static JsonObject Counted(CountSpec per)
        {
            var o = new JsonObject { ["subject"] = per.Subject, ["count"] = per.Count };
            if (per.Minus != 0) o["minus"] = per.Minus;
            if (per.Filter is { Count: > 0 })
            {
                var filter = new JsonObject();
                foreach (var (key, value) in per.Filter)
                    filter[key] = PocketEngine.Model.FilterConverter.Split(value) is { Count: > 1 } many ? new JsonArray([.. many.Select(v => (JsonNode)v)]) : value;
                o["filter"] = filter;
            }
            return o;
        }
        static JsonObject Bounded(PlayerChoiceCardinality pc)
        {
            var o = new JsonObject { ["mode"] = "playerChoice", ["min"] = pc.Min };
            if (pc.Max != int.MaxValue) o["max"] = pc.Max;
            return o;
        }
        static JsonObject Distribute(DistributeCardinality d)
        {
            var o = new JsonObject { ["mode"] = "distribute", ["total"] = d.Total };
            if (d.PerTargetMax != null) o["perTargetMax"] = d.PerTargetMax;
            if (!d.Exact) o["exact"] = false;
            return o;
        }
    }
}
