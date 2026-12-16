namespace PocketEngine.Targeting;

/// <summary>
/// Where a stored selection came from. Recorded so revalidation (§9) needs no re-parsing of the
/// query: which entity kind, which zones, and which owner relative to the CONTROLLER.
/// </summary>
public sealed record ResultOrigin(string Entity, IReadOnlyList<string> Locations, string Owner, string ControllerPlayerId)
{
    public static ResultOrigin AnyBoardPokemon(string controllerPlayerId) =>
        new("pokemon", new[] { Zones.Active, Zones.Bench }, "any", controllerPlayerId);
}

/// <summary>
/// What an effect `id` exposes to later effects (§10): the SelectedTargets (snapshotted when the
/// step resolved, never re-evaluated - only revalidated on use), and/or a count.
/// Lives in ResolutionContext.Results, which is carried through pause/resume.
/// </summary>
public sealed record ResolvedResult
{
    public SelectedTargets? Targets { get; init; }
    public ResultOrigin? Origin { get; init; }
    public int? Count { get; init; }
    /// <summary>A FlipCoins' verdict - did its condition hold (`mode: "all"`: every coin heads; otherwise at least one)? Read as `{"ref": id, "of": "triggered"}`, which is 1 or 0 (Kingler: 80 more if both coins are heads).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Triggered { get; init; }
    /// <summary>Set by the effect runner once an effect with an `id` has run to completion (its own `condition` held, it did not stop to ask, and it did not report that it could do nothing). Absent for an effect that was skipped or did nothing. Read by the `ran` condition.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Ran { get; init; }
}
