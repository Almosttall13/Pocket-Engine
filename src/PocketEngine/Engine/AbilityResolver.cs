using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>
/// Abilities: a Pokemon's or a Stadium's activated ability, and triggered abilities ("Once during your turn, when you play this Pokemon from your hand to evolve 1 of your Pokemon, you
/// may ..."). A triggered ability's moment is part of the action that caused it: the action schedules a <see cref="TriggerOfferFrame"/>, which asks the controller a yes/no question
/// (<c>Kind: "confirm"</c>, options "yes" and "no") and, on "yes", starts the ability's effects through the same path an activated ability takes - so a choice inside them (a Supporter
/// from the discard pile, a Pokemon to heal) pauses and resumes like any other. An ability that cannot do anything at that moment (its own condition fails, an Ability denial applies, a
/// required selection has no candidate) is not offered.
/// </summary>
internal sealed class AbilityResolver
{
    private readonly IGameStateSource _game;
    private readonly CardDatabase _cardDB;
    private readonly EventBus _events;
    private readonly IRandomProvider _rng;
    private readonly Legality _legality;
    private readonly AdmissionChecks _admission;
    private readonly ContextFactory _contexts;
    private readonly IEffectHost _host;
    private readonly IWorkScheduler _work;
    private readonly IChoiceIds _choiceIds;
    private readonly ITurnFlow _turns;

    public AbilityResolver(IGameStateSource game, CardDatabase cardDB, EventBus events, IRandomProvider rng, Legality legality, AdmissionChecks admission, ContextFactory contexts,
        IEffectHost host, IWorkScheduler work, IChoiceIds choiceIds, ITurnFlow turns)
    { _game = game; _cardDB = cardDB; _events = events; _rng = rng; _legality = legality; _admission = admission; _contexts = contexts; _host = host; _work = work; _choiceIds = choiceIds; _turns = turns; }

    private GameState State => _game.State;

    private AbilityDefinition? StadiumAbilityOf(string instanceId) =>
        State.StadiumInPlay is { } st && st.InstanceId == instanceId ? _cardDB.Get(st.DefinitionKey).Trainer?.Ability : null;

    internal Refusal? AdmitUseAbility(UseAbilityAction action)
    {
        if (_admission.CheckActing(action.PlayerId) is { } notActing) return notActing;
        if (StadiumAbilityOf(action.SourceInstanceId) is { } stadiumAbility)
        {
            if (stadiumAbility.Id != action.AbilityId) return new Refusal("Unknown ability");
            if (State.StadiumInPlay!.AbilityUsedOnTurn?.GetValueOrDefault(action.PlayerId) == State.TurnNumber) return new Refusal("This Stadium has already been used this turn", "ABILITY_USED");
            if (stadiumAbility.Condition != null && !ConditionEvaluator.EvaluateConditions(_contexts.Read(State, action.PlayerId), stadiumAbility.Condition))
                return new Refusal("This ability can't be used right now: its condition is not met", "CONDITION_NOT_MET");
            return _admission.CheckEffectsSatisfiable(action.SourceInstanceId, action.PlayerId, stadiumAbility.Effects, feasibility: true);
        }
        var player = State.Player(action.PlayerId);
        var instance = player.OnBoard(action.SourceInstanceId);
        if (instance == null) return new Refusal("Source Pokemon not in play");
        var def = _cardDB.Get(instance.DefinitionKey);
        var ability = def.InPlayPokemon?.Abilities.FirstOrDefault(a => a.Id == action.AbilityId);
        if (ability == null) return new Refusal("Unknown ability");
        if (ability.Usage == AbilityUsage.Passive) return new Refusal("A passive ability is always on and cannot be activated");
        if (ability.Trigger != null) return new Refusal("A triggered ability is offered when its trigger happens (when the Pokemon is played from hand); it cannot be activated at other times");
        if (_admission.CheckNotDenied(DenialKinds.Abilities, player.PlayerId, "use an Ability: this Pokemon has no Abilities", instance) is { } denied) return denied;

        if (ability.Usage == AbilityUsage.OnceEachTurn && instance.AbilitiesUsedThisTurn.Contains(ability.Id))
            return new Refusal("This ability has already been used this turn", "ABILITY_USED");
        if (!_legality.AbilityConditionHolds(State, instance, ability))
            return new Refusal("This ability can't be used right now: its condition is not met", "CONDITION_NOT_MET");
        return _admission.CheckEffectsSatisfiable(instance.InstanceId, player.PlayerId, ability.Effects, feasibility: true);
    }

    internal void ApplyUseAbility(UseAbilityAction action)
    {
        if (StadiumAbilityOf(action.SourceInstanceId) is { } stadiumAbility)
        {
            var st = State.StadiumInPlay!;
            var sctx = new ResolutionContext { State = State, CardDB = _cardDB, Events = _events, Rng = _rng, Engine = _host, ActingPlayerId = action.PlayerId, Choice = action.Choice ?? ChoiceData.Empty, DeclaredOrigin = EffectOrigin.Ability };
            _events.Emit(new StadiumAbilityUsed(PlayerId: action.PlayerId, InstanceId: st.InstanceId, AbilityId: stadiumAbility.Id));
            _work.Defer(new EffectsFrame(new EffectListRef(EffectListKind.StadiumAbility, st.DefinitionKey, stadiumAbility.Id), 0, new FollowUp(FollowUpKind.MarkStadiumUsed, st.InstanceId), ResolutionSnapshot.Of(sctx)));
            return;
        }
        var player = State.Player(action.PlayerId);
        var instance = player.OnBoard(action.SourceInstanceId)!;
        var ability = _cardDB.Get(instance.DefinitionKey).InPlayPokemon!.Abilities.First(a => a.Id == action.AbilityId);
        var followUp = ability.Usage == AbilityUsage.OnceEachTurn
            ? new FollowUp(FollowUpKind.MarkAbilityUsed, instance.InstanceId, AbilityId: ability.Id)
            : FollowUp.None;
        StartAbility(instance, ability, action.Choice ?? ChoiceData.Empty, followUp);
    }

    /// <summary>Announces that `instance` uses `ability` and schedules its effects (shared by an activated ability and an accepted trigger offer).</summary>
    private void StartAbility(CardInstance instance, AbilityDefinition ability, ChoiceData choice, FollowUp followUp)
    {
        var ctx = new ResolutionContext
        {
            State = State,
            CardDB = _cardDB,
            Events = _events,
            Rng = _rng,
            Engine = _host,
            ActingPlayerId = instance.OwnerId,
            SourceInstanceId = instance.InstanceId,
            Choice = choice,
            DeclaredOrigin = EffectOrigin.Ability,
        };
        _events.Emit(new AbilityUsed(PlayerId: instance.OwnerId, InstanceId: instance.InstanceId, AbilityId: ability.Id));
        _work.Defer(new EffectsFrame(new EffectListRef(EffectListKind.Ability, instance.DefinitionKey, ability.Id), 0, followUp, ResolutionSnapshot.Of(ctx)));
    }

    /// <summary>
    /// The follow-up of a once-each-turn ability: it is marked used when its effects are done. "If you use this Ability, your turn ends" (Giratina ex) happens here too, after everything
    /// else the Ability does, unless the game is already over.
    /// </summary>
    internal void MarkUsed(FollowUp followUp, ResolutionContext ctx, EffectListRef list)
    {
        State.Player(ctx.ActingPlayerId).FindInstance(followUp.CardInstanceId)?.AbilitiesUsedThisTurn.Add(followUp.AbilityId!);
        if (State.Status == GameStatus.InProgress && list.Move().AbilityId is { } used
            && _cardDB.Registries.Effects.EndsTurn(new EffectListRef(EffectListKind.Ability, list.DefinitionKey, used).Resolve(_cardDB))) _turns.ScheduleEndTurn(ctx.ActingPlayerId);
    }

    /// <summary>The follow-up of a Stadium's ability: the player who used it has used it this turn (each player may use it once a turn).</summary>
    internal void MarkStadiumUsed(FollowUp followUp, ResolutionContext ctx, EffectListRef list)
    {
        if (State.StadiumInPlay is { } st && st.InstanceId == followUp.CardInstanceId) (st.AbilityUsedOnTurn ??= new())[ctx.ActingPlayerId] = State.TurnNumber;
    }

    // ---- triggered abilities ----

    /// <summary>Schedules the offers for every ability of `pokemon` that is triggered by `trigger`. Called by the action that put the Pokemon into play, after its own changes are complete.</summary>
    internal void OfferTriggered(CardInstance pokemon, string trigger)
    {
        foreach (var ability in _cardDB.Get(pokemon.DefinitionKey).InPlayPokemon?.Abilities ?? new())
            if (ability.Trigger == trigger)
                _work.Defer(new TriggerOfferFrame(pokemon.OwnerId, pokemon.InstanceId, ability.Id));
    }

    /// <summary>Why a triggered ability cannot be offered (or used) right now; null when it can. Shared by the offer and by nothing else: a triggered ability has no other way in.</summary>
    private Refusal? TriggerBlock(CardInstance instance, AbilityDefinition ability)
    {
        if (_admission.CheckNotDenied(DenialKinds.Abilities, instance.OwnerId, "use an Ability: this Pokemon has no Abilities", instance) is { } denied) return denied;
        if (!_legality.AbilityConditionHolds(State, instance, ability)) return new Refusal("This ability can't be used right now: its condition is not met", "CONDITION_NOT_MET");
        return _admission.CheckEffectsSatisfiable(instance.InstanceId, instance.OwnerId, ability.Effects, feasibility: true);
    }

    internal void OnTriggerOffer(TriggerOfferFrame frame, ChoiceResponse? answer)
    {
        var instance = State.Player(frame.PlayerId).OnBoard(frame.InstanceId);
        var ability = instance == null ? null : _cardDB.Get(instance.DefinitionKey).InPlayPokemon?.Abilities.FirstOrDefault(a => a.Id == frame.AbilityId);
        if (instance == null || ability == null) return; // it left play (or changed) while the offer waited

        if (answer == null)
        {
            if (TriggerBlock(instance, ability) != null) return; // nothing to offer
            var name = ability.Name.English;
            _work.Suspend(new PendingChoice
            {
                ContextId = _choiceIds.NextChoiceContextId(),
                PlayerId = frame.PlayerId,
                Kind = RulesEngine.ConfirmKind,
                Options = new[] { RulesEngine.ConfirmYes, RulesEngine.ConfirmNo },
                Prompt = string.IsNullOrEmpty(name) ? "Use this Ability?" : $"Use {name}?",
                PromptMessage = string.IsNullOrEmpty(name) ? ChoicePrompt.Of("prompt.ability") : ChoicePrompt.Of("prompt.ability.named", PromptArg.Named("ability", ability.Name)),
            }, frame);
            return;
        }

        if (answer.GetInstanceIds().FirstOrDefault() != RulesEngine.ConfirmYes) return;
        StartAbility(instance, ability, ChoiceData.Empty, FollowUp.None);
    }
}
