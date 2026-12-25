using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>Actions a player takes from their hand and board during the action phase: playing Basic Pokemon, evolving, attaching Energy (Trainers and abilities live in TrainerResolver and AbilityResolver). Each action is an Admit* / Apply* pair.</summary>
public sealed partial class RulesEngine
{
    /// <summary>Announces that an Energy was taken from `owner`'s Energy Zone and attached to `host`, so Reactions to it (Darkrai's Nightmare Aura) can answer.</summary>
    void IEffectHost.EnergyAttachedFromZone(PlayerState owner, CardInstance host, string energyType) => EnergyAttachedFromZone(owner, host, energyType);
    private void EnergyAttachedFromZone(PlayerState owner, CardInstance host, string energyType) =>
        Reactions.Fire(_ctx.Contexts.Read(State, owner.PlayerId, host.InstanceId), new ReactionEvent(ReactionEvents.EnergyAttachedFromZone, host.InstanceId, EnergyType: energyType));

    void IEffectHost.ToolAttached(PlayerState owner, CardInstance host) =>
        Reactions.Fire(_ctx.Contexts.Read(State, owner.PlayerId, host.InstanceId), new ReactionEvent(ReactionEvents.ToolAttached, host.InstanceId));

    private Refusal? AdmitPlayBasicPokemon(PlayBasicPokemonAction action)
    {
        if (_ctx.Admission.CheckActing(action.PlayerId) is { } notActing) return notActing;
        var player = State.Player(action.PlayerId);
        if (player.Bench.Count >= _ruleset.Board.BenchSize) return new Refusal("Bench is full");
        if (action.BenchSlot != null && player.Active == null) return new Refusal("This Pokemon goes to the empty Active Spot, not to a Bench slot");
        if (BenchSlotRefusal(player, action.BenchSlot, _ruleset.Board.BenchSize) is { } badSlot) return badSlot;
        int idx = player.Hand.FindIndex(c => c.InstanceId == action.InstanceId);
        if (idx == -1) return new Refusal("Card not in hand");
        var def = _cardDB.Get(player.Hand[idx].DefinitionKey);
        if (def.CardType != CardType.Pokemon || def.Pokemon?.Stage != PokemonStage.Basic)
            return new Refusal("Only basic Pokemon can be played this way");
        return null;
    }

    private void ApplyPlayBasicPokemon(PlayBasicPokemonAction action)
    {
        var player = State.Player(action.PlayerId);
        int idx = player.Hand.FindIndex(c => c.InstanceId == action.InstanceId);
        var instance = player.Hand[idx];
        player.Hand.RemoveAt(idx);
        instance.TurnPlayed = State.TurnNumber;
        bool toBench = player.Active != null;
        if (!toBench) player.Active = instance;
        else player.Bench.Place(instance, action.BenchSlot ?? player.Bench.FirstFreeSlot());
        _events.Emit(new PokemonPlayed(PlayerId: action.PlayerId, InstanceId: action.InstanceId, DefinitionKey: instance.DefinitionKey));
        if (toBench) _ctx.Abilities.OfferTriggered(instance, AbilityTriggers.OnBench); // "when you put this Pokemon from your hand onto your Bench"
    }

    /// <summary>
    /// Why a Pokemon cannot go into Bench slot `slot` (null: the first free one, always fine once the Bench has room): the slot is outside the ruleset's Bench or
    /// already taken. Shared by a Basic Pokemon played from the hand and a Trainer played as a Pokemon.
    /// </summary>
    internal static Refusal? BenchSlotRefusal(PlayerState player, int? slot, int benchSize)
    {
        if (slot is not int s) return null;
        if (s < 0 || s >= benchSize) return new Refusal($"There is no Bench slot {s} (the Bench has slots 0 to {benchSize - 1})");
        if (!player.Bench.IsFree(s)) return new Refusal($"Bench slot {s} is taken");
        return null;
    }

    private Refusal? AdmitEvolvePokemon(EvolvePokemonAction action)
    {
        if (_ctx.Admission.CheckActing(action.PlayerId) is { } notActing) return notActing;
        var player = State.Player(action.PlayerId);

        var target = player.AllBoardPokemon().FirstOrDefault(p => p.InstanceId == action.TargetInstanceId);
        if (target == null) return new Refusal("Target Pokemon not in play");
        if (_ctx.Admission.CheckNotDenied(DenialKinds.Evolve, action.PlayerId, "evolve this Pokemon", target) is { } denied) return denied;
        var evolveBlock = _legality.EvolveBlockReason(target, player, State.TurnNumber, State);
        if (evolveBlock != null) return new Refusal($"Cannot evolve a Pokemon {evolveBlock}");

        int handIdx = player.Hand.FindIndex(c => c.InstanceId == action.HandCardInstanceId);
        if (handIdx == -1) return new Refusal("Evolution card not in hand");
        var evoDef = _cardDB.Get(player.Hand[handIdx].DefinitionKey);
        var targetDef = _cardDB.Get(target.DefinitionKey);
        if (evoDef.Pokemon?.EvolvesFrom != targetDef.Name)
            return new Refusal($"{evoDef.Name} does not evolve from {targetDef.Name}");
        return null;
    }

    private void ApplyEvolvePokemon(EvolvePokemonAction action)
    {
        var player = State.Player(action.PlayerId);
        var target = player.AllBoardPokemon().First(p => p.InstanceId == action.TargetInstanceId);
        int handIdx = player.Hand.FindIndex(c => c.InstanceId == action.HandCardInstanceId);
        var evoInstance = player.Hand[handIdx];
        player.Hand.RemoveAt(handIdx);
        ((IEffectHost)this).EvolveInPlace(target, evoInstance, fromEffect: false);
        _ctx.Abilities.OfferTriggered(target, AbilityTriggers.OnEvolve); // "when you play this Pokemon from your hand to evolve 1 of your Pokemon"
    }

    private Refusal? AdmitAttachEnergy(AttachEnergyAction action)
    {
        if (_ctx.Admission.CheckActing(action.PlayerId) is { } notActing) return notActing;
        var player = State.Player(action.PlayerId);
        if (player.EnergyAttachedThisTurn >= _ruleset.Turn.EnergyPerTurn) return new Refusal("Already attached Energy this turn");
        if (player.NextEnergy == null) return new Refusal("No Energy available in the Energy Zone");
        var target = player.AllBoardPokemon().FirstOrDefault(p => p.InstanceId == action.TargetInstanceId);
        if (target == null) return new Refusal("Target Pokemon not in play");
        if (_ctx.Admission.CheckNotDenied(DenialKinds.AttachEnergyFromZone, action.PlayerId, "take Energy from the Energy Zone to attach to this Pokemon", target) is { } denied) return denied;
        return null;
    }

    private void ApplyAttachEnergy(AttachEnergyAction action)
    {
        var player = State.Player(action.PlayerId);
        var target = player.AllBoardPokemon().First(p => p.InstanceId == action.TargetInstanceId);

        target.AttachedEnergy.Add(player.NextEnergy!);
        player.EnergyAttachedThisTurn += 1;
        _events.Emit(new EnergyAttached(PlayerId: action.PlayerId, InstanceId: action.TargetInstanceId, EnergyType: player.NextEnergy, Source: "energyZone"));
        var attachedType = player.NextEnergy!;
        player.NextEnergy = null;
        if (player.QueuedEnergy.Count > 0) { player.NextEnergy = player.QueuedEnergy[0]; player.QueuedEnergy.RemoveAt(0); }
        EnergyAttachedFromZone(player, target, attachedType);
    }
}
