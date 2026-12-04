using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>
/// The Energy Preview (ruleset <c>turn.energyPreview</c>) and the only place <see cref="PlayerState.EnergyPreview"/> is written: the type a player's Energy Zone will generate next is
/// rolled when it is first shown, used when the Zone generates, and the one after it is rolled at that moment, never earlier. A roll is one uniform pick among the deck's declared Energy
/// types and one RNG draw, which is the same draw the Zone made when it generated without a preview, so the random stream moves at the same pace under either rule.
/// </summary>
internal static class EnergyZone
{
    internal const string CauseSetup = "setup", CauseGenerated = "generated", CauseRainbowCave = "rainbowCave";

    /// <summary>One uniform pick among the player's deck Energy types (null when the deck declares none).</summary>
    internal static string? Roll(PlayerState player, IRandomProvider rng) => player.EnergyTypes.Count > 0 ? rng.Pick(player.EnergyTypes) : null;

    /// <summary>
    /// The Zone generates: returns the previewed type and rolls the next preview. A preview that was never set (a hand-built scenario) is rolled now, so the Zone still has a type to make.
    /// Does not announce; the caller reports the new preview with <see cref="Announce"/> at the point in the log where it reads best.
    /// </summary>
    internal static string? Take(PlayerState player, IRandomProvider rng)
    {
        var current = player.EnergyPreview ?? Roll(player, rng);
        player.EnergyPreview = Roll(player, rng);
        return current;
    }

    /// <summary>The end of setup: both players' previews are rolled, in turn order, before turn 1.</summary>
    internal static void RollInitial(GameState state, IRandomProvider rng, EventBus events)
    {
        foreach (var id in state.TurnOrder)
        {
            var player = state.Player(id);
            player.EnergyPreview = Roll(player, rng);
            Announce(player, events, CauseSetup);
        }
    }

    /// <summary>"Change the type of the next Energy that will be generated for your opponent" (Porygon-Z), when there is a preview: the preview itself becomes that type. No roll, no draw.</summary>
    internal static void Set(PlayerState player, string energyType) => player.EnergyPreview = energyType;

    internal static void Announce(PlayerState player, EventBus events, string cause)
    {
        if (player.EnergyPreview != null) events.Emit(new EnergyPreviewUpdated(PlayerId: player.PlayerId, EnergyType: player.EnergyPreview, Cause: cause));
    }
}
