using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>
/// Which effects can ask a player for a decision, worked out from the card's data alone, so the places the engine CANNOT pause (a FlipCoins branch, a Reaction's
/// `then` list) and the effects that would need two dependent decisions are rejected when the card is LOADED - not discovered by whoever plays it, mid-game, as a
/// NotSupportedException. Deliberately judges what an effect DECLARES (a `choose` selection, a player-chosen distribution, ...), not what happens to be on the
/// board: an effect that asks only when the board allows it is still an effect that asks.
///
/// The runtime keeps its own guards (RunEffects and RejectDependentChoice throw), as the backstop for primitives registered from outside the engine.
/// </summary>
public static class PauseAnalysis
{
    private static bool IsSingleHost(EffectTarget? target, string defaultKeyword = "self") =>
        target == null || target.IsRef || EffectTargets.TryFor(target, defaultKeyword) switch
        {
            null => false,
            SelfTarget or ResultReferenceTarget => true,
            QueryTarget { Selection.Cardinality: ExactlyCardinality { Value: 1, Per: null } } => true,
            _ => false,
        };

    /// <summary>True when the target names a selection the player (or opponent) makes.</summary>
    public static bool Chooses(EffectTarget? target, string defaultKeyword = "self") =>
        EffectTargets.TryFor(target, defaultKeyword) is QueryTarget q && q.Selection.SelectionMode == SelectionModes.Choose;

    /// <summary>True when the target names a selection the ENGINE makes at random.</summary>
    public static bool PicksAtRandom(EffectTarget? target, string defaultKeyword = "self") =>
        EffectTargets.TryFor(target, defaultKeyword) is QueryTarget q && q.Selection.SelectionMode == SelectionModes.Random;

    /// <summary>True if the effect, by its own fields, can ask a player something: its target or destination is a choice, or its primitive says it asks.</summary>
    public static bool Asks(Registries reg, EffectData effect) =>
        (effect.Target != null && Chooses(effect.Target)) || (effect.Destination != null && Chooses(effect.Destination))
        || (reg.Effects.TryGet(effect.Type, out var primitive) && primitive.AsksPlayer?.Invoke(effect) == true);

    // ---------------------------------------------------------------- per-primitive knowledge (referenced from BuiltInPrimitives)

    /// <summary>One named Energy type (not "all" / "any" / "random", not several): the Energy picked is the same whichever is chosen, so naming it makes the Energy stage a non-decision.</summary>
    private static bool NamesOneEnergyType(EffectData e) =>
        e.EnergyTypes is { Count: > 0 } many ? many.Count == 1 : e.EnergyType is { IsType: true };

    /// <summary>AttachEnergy: a player-chosen distribution, or Energy taken from the discard pile when the pile may offer several types.</summary>
    public static bool AttachEnergyAsks(EffectData e) => e.DifferentTypes == true || e.Distribution == Distribution.PlayerChoice || (e.Source == "discardPile" && !NamesOneEnergyType(e));

    /// <summary>EnergyDiscard: asks when its Pokemon are chosen, or when it must choose Energy that may differ.</summary>
    public static bool EnergyDiscardAsks(EffectData e) => Chooses(e.Target) || EnergyDiscardChoosesEnergy(e, IsSingleHost(e.Target));

    private static bool EnergyDiscardChoosesEnergy(EffectData e, bool singleHost)
    {
        bool noEnergy = e.EnergyType == null && e.EnergyTypes is not { Count: > 0 };
        bool amountAll = e.Amount?.IsKeyword("all") == true, amountChoice = e.Amount?.IsKeyword("playerChoice") == true;
        if (noEnergy || e.EnergyType is { IsAll: true } or { IsRandom: true } || amountAll) return false;     // everything, or the engine's pick
        return amountChoice || !(NamesOneEnergyType(e) && singleHost);
    }

    /// <summary>MoveEnergy: asks when its destination is chosen, or when it must choose which Energy moves.</summary>
    public static bool MoveEnergyAsks(EffectData e) => e.Distribution == Distribution.PlayerChoice || (e.Destination != null && Chooses(e.Destination)) || MoveEnergyChoosesEnergy(e);

    private static bool MoveEnergyChoosesEnergy(EffectData e) =>
        e.Amount?.IsKeyword("all") != true && e.EnergyType is not { IsRandom: true } && !(NamesOneEnergyType(e) && e.Source is "self" or "activeSelf" or "activeOpponent");

    private const string Split = "split it into two effects linked by id/ref (targeting-schema section 11.3)";

    // The pause contract allows one decision per primitive. Each primitive that could need a second one after a first - which the engine can only discover while playing
    // (RejectDependentChoice) - declares it as its EffectPrimitive.DependentChoices: a sentence when this effect would, or null when it is fine. The advice mirrors the runtime's.

    /// <summary>EnergyDiscard: choosing the Pokemon (or drawing one at random) and then maybe which Energy.</summary>
    public static string? EnergyDiscardDependentChoices(EffectData e)
    {
        if ((Chooses(e.Target) || PicksAtRandom(e.Target)) && EnergyDiscardChoosesEnergy(e, IsSingleHost(e.Target)))
            return $"EnergyDiscard {(Chooses(e.Target) ? "chooses a Pokemon and then" : "picks a Pokemon at random and then")} may need to choose which Energy ({Split}; or name one `energyType`, `amount: \"all\"`, or `\"random\"`, and a single Pokemon)";
        return null;
    }

    /// <summary>AttachEnergy from the Energy Discard Pile: choosing the Pokemon and then maybe which Energy.</summary>
    public static string? AttachEnergyDependentChoices(EffectData e)
    {
        if (e.DifferentTypes != true && e.Source == "discardPile" && e.Distribution == null && (Chooses(e.Target) || PicksAtRandom(e.Target)) && !NamesOneEnergyType(e) && e.EnergyType is not { IsRandom: true })
            return $"AttachEnergy from the Energy Discard Pile chooses a Pokemon and then may need to choose which Energy ({Split}; or name the Energy type, or write `energyType: \"random\"`, so only the Pokemon is a decision)";
        return null;
    }

    /// <summary>MoveEnergy: choosing the receiving Pokemon and then maybe which Energy moves.</summary>
    public static string? MoveEnergyDependentChoices(EffectData e)
    {
        if (e.Destination != null && (Chooses(e.Destination) || PicksAtRandom(e.Destination)) && MoveEnergyChoosesEnergy(e))
            return $"MoveEnergy chooses the receiving Pokemon and then may need to choose which Energy moves ({Split}; or fix the destination with a keyword, or use `amount: \"all\"`)";
        return null;
    }
}
