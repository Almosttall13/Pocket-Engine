using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>
/// The read-only rules predicates behind BOTH admission (<see cref="RulesEngine.PerformAction"/> refuses with them) and the legal-action generator (which filters
/// with them): energy costs, Evolve timing, retreat cost, blocked Pokemon, denials, whether an effect list can be carried out. Every method takes the state it is
/// asked about and changes nothing, so the engine and the generator share one source of truth for what is legal - and it can be tested without playing a game.
/// Throwing a <see cref="RuleViolation"/> is NOT done here: admission (the engine's Admit* / Assert* methods) turns an answer into a refusal.
/// </summary>
internal sealed class Legality
{
    private readonly Ruleset _ruleset;
    private readonly CardDatabase _cardDB;
    private readonly Func<GameState, string, string?, ResolutionContext> _read;

    public Legality(Ruleset ruleset, CardDatabase cardDB, Func<GameState, string, string?, ResolutionContext> read)
    {
        _ruleset = ruleset;
        _cardDB = cardDB;
        _read = read;
    }

    /// <summary>A context for asking questions about a state (never for running effects).</summary>
    internal ResolutionContext Read(GameState state, string playerId, string? sourceInstanceId = null) => _read(state, playerId, sourceInstanceId);

    /// <summary>
    /// Shared by PerformAction (throws) and GenerateLegalActions (filters), like HasSufficientEnergy: an effect whose
    /// target declares `required` makes the action illegal while TargetSelector.CanSatisfy is false (targeting-schema §14.2).
    /// Effects without `required` are always considered legal, as before.
    /// </summary>
    internal bool EffectsSatisfiable(GameState state, string playerId, string sourceInstanceId, IEnumerable<EffectData> effects, bool feasibility = false)
    {
        var env = new SelectionEnv { State = state, CardDB = _cardDB, ActingPlayerId = playerId, SourceInstanceId = sourceInstanceId, ToolsPerPokemon = _ruleset.Board.EffectiveToolsPerPokemon };
        var read = Read(state, playerId, sourceInstanceId);
        foreach (var effect in effects)
        {
            // `feasibility` (Trainer cards and Abilities, never attacks): each primitive may say it cannot do anything in this state - Dawn with no Benched Energy.
            if (feasibility && !_cardDB.Registries.Effects.CanResolve(read, effect)) return false;
            foreach (var target in new[] { effect.Target, effect.Destination })
            {
                if (target == null) continue; // defaults are fixed keywords, never `required`
                var spec = EffectTargets.TryFor(target, "self");
                if (spec != null && !TargetSelector.CanSatisfy(spec, env)) return false;
            }
        }
        return true;
    }

    /// <summary>An attack a Pokemon may use, and the card it is printed on (`CardKey`: its own card, or - when <see cref="Granted"/> - a form it evolved from).</summary>
    internal readonly record struct UsableAttack(string CardKey, AttackDefinition Attack, bool Granted);

    /// <summary>
    /// Every attack `pokemon` may declare: those on its own card, then - if a standing effect grants it (Celebi's Time Recall, Memory Light: the `AttackGrant` channel) - those printed
    /// on the cards underneath it, each once. A granted attack is used exactly like its own: the Pokemon still needs the Energy the attack asks for. This is the ONE place that
    /// list is made - admission, the action generator and resolution all ask here.
    /// </summary>
    internal List<UsableAttack> UsableAttacks(GameState state, CardInstance pokemon)
    {
        var own = _cardDB.Get(pokemon.DefinitionKey);
        var list = (own.InPlayPokemon?.Attacks ?? new()).Select(a => new UsableAttack(pokemon.DefinitionKey, a, false)).ToList();
        if (pokemon.Under.Count == 0 || !Modifiers.IsActive(Read(state, pokemon.OwnerId, pokemon.InstanceId), pokemon, ModifierChannel.AttackGrant)) return list;
        foreach (var under in pokemon.Under.AsEnumerable().Reverse()) // the most recent form first
        {
            if (under.DefinitionKey == pokemon.DefinitionKey || !_cardDB.Has(under.DefinitionKey)) continue;
            foreach (var attack in _cardDB.Get(under.DefinitionKey).InPlayPokemon?.Attacks ?? new())
                if (!list.Any(u => u.CardKey == under.DefinitionKey && u.Attack.Id == attack.Id)) list.Add(new UsableAttack(under.DefinitionKey, attack, true));
        }
        return list;
    }

    /// <summary>The attack an AttackAction names, if the Pokemon may use it right now.</summary>
    internal UsableAttack? FindUsableAttack(GameState state, CardInstance pokemon, string attackId, string? fromCardKey)
    {
        var key = fromCardKey ?? pokemon.DefinitionKey;
        foreach (var u in UsableAttacks(state, pokemon)) if (u.CardKey == key && u.Attack.Id == attackId) return u;
        return null;
    }

    /// <summary>Shared by AssertEnergyCost (throws) and GenerateLegalActions (filters). Colorless slots accept any attached Energy type.</summary>
    internal bool HasSufficientEnergy(GameState state, CardInstance instance, AttackDefinition attack)
    {
        // What the Pokemon can SPEND, not what is merely attached: a passive "provides 2" (Jungle Totem) is applied in EnergyAccounting, in one place.
        return EnergyAccounting.CanPayAttack(Read(state, instance.OwnerId, instance.InstanceId), instance, attack);
    }

    /// <summary>
    /// Shared by EvolvePokemon (throws) and GenerateLegalActions (filters). Three independent timing rules, each a ruleset field
    /// (the Pocket values are all "no"):
    ///   - turn.canEvolveOnOwnFirstTurn: "Neither player can evolve a Pokemon on that player's first turn" (counted per player, so it
    ///     holds whoever goes first).
    ///   - turn.canEvolveSameTurnPlaced: a Pokemon may not evolve the turn it was PLACED (TurnPlayed).
    ///   - turn.canEvolveTwiceInATurn: evolving makes the Pokemon new in play, so it may not evolve AGAIN the turn it last evolved
    ///     (TurnEvolved) - which stops a same-turn Basic -> Stage 1 -> Stage 2 chain.
    /// `state` lets the Pokemon's own Ability lift the first two (Eevee's Boosted Evolution, `EarlyEvolution`); without it only the ruleset speaks.
    /// Returns null when allowed, otherwise the reason (as "why" completing "Cannot evolve a Pokemon ...").
    /// </summary>
    internal string? EvolveBlockReason(CardInstance target, PlayerState owner, int currentTurnNumber, GameState? state = null)
    {
        var turn = _ruleset.Turn;
        string? early = FirstTurnLimits.BlocksEvolve(turn, owner) ? "on that player's first turn"
            : !turn.CanEvolveSameTurnPlaced && target.TurnPlayed == currentTurnNumber ? "the same turn it was played" : null;
        if (early != null && !(state != null && Modifiers.CanEvolveEarly(Read(state, owner.PlayerId, target.InstanceId), target))) return early;
        if (!turn.CanEvolveTwiceInATurn && target.TurnEvolved == currentTurnNumber) return "again the same turn it already evolved";
        return null;
    }

    internal bool CanEvolveNow(CardInstance target, PlayerState owner, int currentTurnNumber, GameState? state = null) => EvolveBlockReason(target, owner, currentTurnNumber, state) == null;

    /// <summary>What the Denial effects in play say about `kind` right now. A pure read: admission uses it to refuse, resolution to learn an attack's gates.</summary>
    internal DenialVerdict DenialFor(GameState state, string kind, string playerId, CardInstance? pokemon, string? attackId = null)
    {
        var read = Read(state, playerId);
        var subject = _cardDB.Registries.Denials.TryGet(kind, out var k) ? k.Subject : DenialSubject.Player;
        return subject == DenialSubject.Pokemon && pokemon != null
            ? Denials.Check(read, kind, pokemon, attackId)
            : Denials.CheckPlayer(read, kind, playerId, pokemon);
    }

    /// <summary>Shared by Retreat (throws) and GenerateLegalActions (filters): a Pokemon whose card says it can't retreat (a Fossil) never can, whatever Energy it has.</summary>
    internal bool CanRetreatAtAll(CardInstance active) => _cardDB.Get(active.DefinitionKey).InPlayPokemon?.CanRetreat ?? true;

    /// <summary>Shared by Attack/Retreat (throw) and GenerateLegalActions (filters): Asleep/Paralyzed block both.</summary>
    internal static bool IsBlockedFromActing(CardInstance active) =>
        active.StatusConditions.Contains(StatusCondition.Asleep) || active.StatusConditions.Contains(StatusCondition.Paralyzed);

    /// <summary>Shared by Retreat (throws if unaffordable) and GenerateLegalActions (filters): base retreat cost plus any valid RetreatCostModifiers (e.g. X-Speed), floored at 0.</summary>
    internal int EffectiveRetreatCost(ResolutionContext read, CardInstance active)
    {
        var def = _cardDB.Get(active.DefinitionKey);
        // The card's cost, tags left by effects (X Speed), and standing contributions (Giratina / Wimpod / Heatran: "no Retreat Cost"), floored at 0.
        return Modifiers.EffectiveRetreatCost(read, active, def.InPlayPokemon!);
    }

    /// <summary>Pocket forbids playing a Stadium whose NAME matches the one already in play, whoever owns it (a reprint or alt-art counts as the same name).</summary>
    internal bool SameNameStadiumInPlay(GameState state, CardDefinition def)
    {
        var inPlay = state.StadiumInPlay;
        return inPlay != null && string.Equals(_cardDB.Get(inPlay.DefinitionKey).Name, def.Name, StringComparison.Ordinal);
    }

    /// <summary>An ability's own `condition` ("if this Pokemon is in the Active Spot"): shared by UseAbility (throws) and GenerateLegalActions (filters).</summary>
    internal bool AbilityConditionHolds(GameState state, CardInstance holder, AbilityDefinition ability) =>
        ability.Condition == null || ConditionEvaluator.EvaluateConditions(Read(state, holder.OwnerId, holder.InstanceId), ability.Condition);
}
