namespace PocketEngine.Events;

/// <summary>
/// Viewer-based projection of events that carry hidden information (targeting-schema §14.3). The
/// engine holds the FULL event; an event whose payload carries `audience` (a player id) and `redact`
/// (a list of payload keys) is projected for a viewer by removing those keys for everyone except the
/// audience (a player id, or a list of them). A viewer sees THAT a search happened but not WHAT was on offer or found, nor how many candidates there were
/// (that would say how many matching cards a hand or deck holds). Applies to ChoicePending and TargetsSelected.
/// </summary>
public static class EventRedaction
{
    public static IReadOnlyDictionary<string, object?> Project(IReadOnlyDictionary<string, object?> payload, string viewerId)
    {
        if (!payload.TryGetValue("redact", out var r) || r is not IEnumerable<string> keys) return payload;
        // One player (`"audience": "p1"`) or several (`"audience": ["p1", "p2"]`: the chooser and the owner of the hand chosen from).
        if (payload.TryGetValue("audience", out var a) && (a is string audience ? audience == viewerId : a is IEnumerable<string> many && many.Contains(viewerId))) return payload;
        var hidden = keys.ToHashSet();
        return payload.Where(kv => !hidden.Contains(kv.Key) && kv.Key != "redact")
                      .ToDictionary(kv => kv.Key, kv => kv.Value);
    }
}
