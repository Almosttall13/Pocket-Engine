namespace PocketEngine.Events;

/// <summary>
/// A single emitted event. Payload is a loosely-typed bag (mirroring the JS
/// engine's plain-object payloads) so new event fields never require a type
/// change here - only at the (few) call sites that read them.
/// </summary>
public sealed class GameEvent
{
    public string Type { get; init; } = "";
    private IReadOnlyDictionary<string, object?>? _payload;
    /// <summary>Made from <see cref="Data"/> the first time it is read, unless it was given: a simulated game emits thousands of events whose payload nobody reads.</summary>
    public IReadOnlyDictionary<string, object?> Payload { get => _payload ??= Data?.ToPayload() ?? new Dictionary<string, object?>(); init => _payload = value; }
    /// <summary>The same event as a typed record (<c>evt.Data is DamageApplied d</c>). Null in a projection that had hidden information removed: that one is only its <see cref="Payload"/>.</summary>
    public GameEventData? Data { get; init; }
    public int Seq { get; init; }

    /// <summary>
    /// This event as `viewerId` may see it. Events whose payload carries `audience` + `redact` (deck/hand contents in
    /// ChoicePending / TargetsSelected, targeting-schema §14.3) have those keys removed for everyone but the audience.
    /// The engine and the log always hold the full event; this is a projection, never a mutation.
    /// </summary>
    public GameEvent ProjectFor(string viewerId)
    {
        var projected = EventRedaction.Project(Payload, viewerId);
        return new() { Type = Type, Seq = Seq, Payload = projected, Data = ReferenceEquals(projected, Payload) ? Data : null };
    }
}
