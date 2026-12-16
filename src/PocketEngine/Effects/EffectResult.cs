using PocketEngine.Actions;

namespace PocketEngine.Effects;

/// <summary>
/// The value an effect primitive returns after resolving. Three things use
/// this:
///   1. EffectRunner.RunEffectsResumable checks IsPaused after every
///      primitive call - a non-null PendingChoice means resolution cannot
///      proceed synchronously and must be suspended (see docs/continuations.md).
///   2. If this primitive resolved its target via ResolveSpec/ResolveSingleTarget
///      with the effect's "id", that target is already in
///      ResolutionContext.Results by the time this returns; RunEffectsResumable
///      additionally stashes any Count this result carries there too, so a
///      LATER effect in the same chain can pull either back out via a
///      {"ref": id, "of": "target"|"count"} target - see Misty (pins a chosen
///      Pokemon) and the energy-sacrifice pattern (reads back how many were
///      discarded).
///   3. Any caller of RunEffects gets the last effect's result back
///      directly, without needing to inspect Results itself for the common
///      case of "what did that effect resolve to".
/// Primitives that don't produce a meaningful result return EffectResult.None.
/// </summary>
public sealed class EffectResult
{
    public bool Success { get; init; } = true;
    public string? TargetInstanceId { get; init; }
    public int? Count { get; init; }
    /// <summary>Set by FlipCoins: whether its condition held (see <see cref="Targeting.ResolvedResult.Triggered"/>).</summary>
    public bool? Triggered { get; init; }

    /// <summary>Non-null means this primitive could not complete without a decision - resolution must pause here.</summary>
    public PendingChoice? PendingChoice { get; init; }

    public bool IsPaused => PendingChoice != null;

    public static readonly EffectResult None = new();
    /// <summary>The effect was reached but could not do what it says (Switch with nobody on the Bench to switch in, or an Active protected from effects). The runner then does not
    /// mark it as ran, so a later "if you do" (`{"check": "ran", "ref": ...}`) reads false: Sandy Shocks's Pull In and Pound does no damage when no Pokemon was switched in.</summary>
    public static readonly EffectResult DidNothing = new() { Success = false };

    public static EffectResult ForTarget(string instanceId) => new() { TargetInstanceId = instanceId };
    /// <summary>A result that is both a target and a count (Damage: the Pokemon hit and the damage dealt).</summary>
    public static EffectResult ForTarget(string instanceId, int count) => new() { TargetInstanceId = instanceId, Count = count };
    public static EffectResult ForCount(int count) => new() { Count = count };
    public static EffectResult Pause(PendingChoice choice) => new() { Success = false, PendingChoice = choice };
}
