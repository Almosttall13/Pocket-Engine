using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>Retreating, and the switch of the Active Pokemon it performs.</summary>
public sealed partial class RulesEngine
{
    private Refusal? AdmitRetreat(RetreatAction action)
    {
        if (_ctx.Admission.CheckActing(action.PlayerId) is { } notActing) return notActing;
        var player = State.Player(action.PlayerId);
        if (player.RetreatsThisTurn >= _ruleset.Turn.RetreatsPerTurn) return new Refusal("Already retreated this turn", "ALREADY_RETREATED");
        if (player.Active == null) return new Refusal("No Active Pokemon to retreat");
        if (Legality.IsBlockedFromActing(player.Active)) return new Refusal("Cannot retreat: Active Pokemon is Asleep or Paralyzed", "ASLEEP_OR_PARALYZED");
        if (!_legality.CanRetreatAtAll(player.Active)) return new Refusal("This Pokemon can't retreat", "CANNOT_RETREAT");
        if (_ctx.Admission.CheckNotDenied(DenialKinds.Retreat, action.PlayerId, "retreat", player.Active) is { } denied) return denied;
        int benchIdx = player.Bench.FindIndex(c => c.InstanceId == action.BenchInstanceId);
        if (benchIdx == -1) return new Refusal("Target is not on the Bench", "RETREAT_TARGET");

        var read = _ctx.Contexts.Read(State, action.PlayerId, player.Active.InstanceId);
        int cost = _legality.EffectiveRetreatCost(read, player.Active);
        var energyToDiscard = action.EnergyToDiscard ?? Array.Empty<string>();

        // The Energy discarded must be attached, and must pay the cost EXACTLY: enough units (a Grass Energy under Jungle Totem is worth 2), and nothing
        // that could have been left out. Without any such effect that is simply "exactly `cost` Energy".
        var spare = player.Active.AttachedEnergy.ToList();
        foreach (var energyType in energyToDiscard)
            if (!spare.Remove(energyType)) return new Refusal($"No attached {energyType} Energy to discard");
        if (!EnergyAccounting.PaysExactly(read, player.Active, energyToDiscard, cost))
            return new Refusal($"Retreat requires discarding exactly {cost} attached Energy", "RETREAT_COST");
        return null;
    }

    private void ApplyRetreat(RetreatAction action)
    {
        var player = State.Player(action.PlayerId);
        var energyToDiscard = action.EnergyToDiscard ?? Array.Empty<string>();
        foreach (var energyType in energyToDiscard)
        {
            player.Active!.AttachedEnergy.Remove(energyType);
            player.EnergyDiscard.Add(energyType); // a retreat cost is paid into the Energy Discard Pile
        }

        var retreating = player.Active!;
        int ended = SwitchActive(action.PlayerId, action.BenchInstanceId);
        player.RetreatsThisTurn += 1;
        _events.Emit(new RetreatDeclared(PlayerId: action.PlayerId, NewActiveInstanceId: action.BenchInstanceId));
        Announce(retreating, ended);
        _ctx.Knockouts.RecheckKnockout(action.PlayerId, retreating.InstanceId); // the Energy it paid with may have been giving it HP (Serperior)

        // "When your opponent's Active Pokemon retreats, ..." (Galarian Stunfisk's Snapping Trap): the Pokemon facing it answers, and the one that came in is the cause.
        var facing = State.OpponentOf(action.PlayerId);
        if (facing.Active is { } watching && State.Status != GameStatus.Finished)
            Reactions.Fire(_ctx.Contexts.Read(State, facing.PlayerId, watching.InstanceId), new ReactionEvent(ReactionEvents.OpponentRetreated, watching.InstanceId, action.BenchInstanceId));
    }

    /// <summary>Shared by Retreat and the Switch effect primitive. Not public: only effect code (through <see cref="IEffectHost"/>) and the retreat action change the Active Pokemon.</summary>
    int IEffectHost.SwitchActive(string playerId, string benchInstanceId) => SwitchActive(playerId, benchInstanceId);
    private int SwitchActive(string playerId, string benchInstanceId)
    {
        var player = State.Player(playerId);
        int benchIdx = player.Bench.FindIndex(c => c.InstanceId == benchInstanceId);
        if (benchIdx == -1) throw new InvalidOperationException("SwitchActive: the target is not on the Bench (admission or the effect's own selection should have guaranteed it)");
        var incoming = player.Bench[benchIdx];
        int slot = player.Bench.SlotAt(benchIdx);
        player.Bench.RemoveAt(benchIdx);
        var outgoing = player.Active;
        int ended = 0;
        player.Active = incoming;
        incoming.MovedToActiveOnTurn = State.TurnNumber;
        if (outgoing != null)
        {
            if (_ruleset.StatusConditions.ClearOnBench) outgoing.ClearStatuses();
            // Every effect on it ends too: Deoxys' "Psycho Boost does -50 damage", "can't attack", "until the Defending Pokemon leaves the Active Spot" (Budew).
            ended = outgoing.EndEffects(State.TurnNumber, toBench: true);
            player.Bench.Place(outgoing, slot); // the two trade places: the Pokemon leaving the Active Spot takes the Bench slot of the one coming in
        }
        return ended;
    }
}
