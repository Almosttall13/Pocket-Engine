using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>
/// The composition root: it builds the engine's parts, hands each the capabilities it asks for (<c>Ports.cs</c>) and wires the runtime's frame and follow-up handlers.
/// Only the facade (<see cref="RulesEngine"/>) holds it; no part receives it. Reading it top to bottom is reading who depends on whom:
/// the runtime depends on nobody, the end of the game on state alone, and knockouts, turns, attacks and choices schedule their work through the runtime.
/// </summary>
internal sealed class EngineContext
{
    private readonly GameStateHolder _holder = new();

    /// <summary>The CURRENT game (which StartGame and Load replace).</summary>
    public GameState State { get => _holder.State; set => _holder.State = value; }

    /// <summary>The same current game as <see cref="State"/>, as a source parts can read it from.</summary>
    internal IGameStateSource Game => _holder;

    public ContextFactory Contexts { get; }
    public Legality Legality { get; }
    public EffectRuntime Runtime { get; }
    public GameEndResolver GameEnd { get; }
    public KnockoutResolver Knockouts { get; }
    public ChoiceManager Choices { get; }
    public TurnManager Turns { get; }
    public AttackResolver Attacks { get; }
    public AdmissionChecks Admission { get; }
    public TrainerResolver Trainers { get; }
    public AbilityResolver Abilities { get; }

    public EngineContext(IEffectHost host, Ruleset ruleset, CardDatabase cardDB, EventBus events, IRandomProvider rng)
    {
        Contexts = new ContextFactory(cardDB, events, rng, host);
        Legality = new Legality(ruleset, cardDB, Contexts.Read);
        Runtime = new EffectRuntime(_holder, cardDB, events, rng, Contexts);
        GameEnd = new GameEndResolver(_holder, ruleset, events);
        Choices = new ChoiceManager(_holder, Runtime, Runtime);
        Knockouts = new KnockoutResolver(_holder, ruleset, cardDB, events, rng, Contexts, Runtime, Choices, GameEnd);
        Turns = new TurnManager(_holder, ruleset, events, rng, Contexts, Runtime, Knockouts, GameEnd);
        Admission = new AdmissionChecks(_holder, Legality);
        Attacks = new AttackResolver(_holder, ruleset, cardDB, events, rng, Legality, Admission, host, Runtime, Turns, Knockouts, Knockouts, GameEnd);

        Trainers = new TrainerResolver(_holder, ruleset, cardDB, events, rng, Legality, Admission, host, Runtime, Turns);
        Abilities = new AbilityResolver(_holder, cardDB, events, rng, Legality, Admission, Contexts, host, Runtime, Choices, Turns);

        // Each part owns the frames and follow-ups of its own kind of work; the runtime only dispatches.
        Runtime.RegisterFrame<PromotionFrame>(Knockouts.OnPromotionAnswered);
        Runtime.RegisterFrame<PromotionRequestFrame>((f, _) => Knockouts.RequestPromotionChoice(f.PlayerId));
        Runtime.RegisterFrame<KnockoutFrame>((f, _) => Knockouts.HandleKnockout(f.PlayerId, f.InstanceId, f.KilledByInstanceId, f.ReactionsAsked));
        Runtime.RegisterFrame<AttackOverFrame>((f, _) => Attacks.OnAttackOver(f));
        Runtime.RegisterFrame<SecondAttackFrame>((f, _) => Attacks.RunSecondAttack(f));
        Runtime.RegisterFrame<TurnEndFrame>((f, _) => Turns.RunTurnEnd(f.PlayerId));
        Runtime.RegisterFrame<StartTurnFrame>((f, _) => Turns.OnStartTurnFrame(f.PlayerId));
        Runtime.RegisterFrame<TriggerOfferFrame>(Abilities.OnTriggerOffer);
        Runtime.RegisterFollowUp(FollowUpKind.DiscardTrainerCard, Trainers.DiscardResolved);
        Runtime.RegisterFollowUp(FollowUpKind.MarkAbilityUsed, Abilities.MarkUsed);
        Runtime.RegisterFollowUp(FollowUpKind.MarkStadiumUsed, Abilities.MarkStadiumUsed);
        Runtime.RegisterFollowUp(FollowUpKind.AttackDealDamage, (_, ctx, list) => Attacks.AttackDealDamage(ctx, list));
        Runtime.RegisterFollowUp(FollowUpKind.AttackEndTurn, (_, ctx, _) => Attacks.AttackEnded(ctx));
        Runtime.WhenIdle(() => GameEnd.SettleGameEnd());
    }
}
