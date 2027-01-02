using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>How the engine pauses and resumes. Anything that has to wait - for a player's answer, or for something earlier to finish - is a plain-data <see cref="Continuation"/> on <c>State.Continuations</c>; this class is the only place that knows how to run each kind.
///   Defer(frame)   "do this next, in the order deferred".   Suspend(...)   raise a PendingChoice whose answer is received by a frame.   Drain()   run frames until a choice is outstanding or nothing is left.
/// Nothing runs while a choice is outstanding, so one pause can never be overtaken by work that was supposed to wait for it.</summary>
internal sealed class EffectRuntime : IWorkScheduler, IFrameRunner
{
    private readonly IGameStateSource _game;
    private readonly CardDatabase _cardDB;
    private readonly EventBus _events;
    private readonly IRandomProvider _rng;
    private readonly ContextFactory _contexts;
    
    // The runtime knows no peers. Each part registers the frames and follow-ups it owns (EngineContext wires them), and what to do when nothing is left to run.
    private readonly Dictionary<Type, Action<Continuation, ChoiceResponse?>> _frameHandlers = new();
    private readonly Dictionary<FollowUpKind, Action<FollowUp, ResolutionContext, EffectListRef>> _followUps = new();
    private Action _whenIdle = () => { };

    public EffectRuntime(IGameStateSource game, CardDatabase cardDB, EventBus events, IRandomProvider rng, ContextFactory contexts)
    { _game = game; _cardDB = cardDB; _events = events; _rng = rng; _contexts = contexts; }

    private GameState State => _game.State;

    /// <summary>`handler` runs a frame of type T; its answer is non-null only for the frame that was waiting on a choice.</summary>
    internal void RegisterFrame<T>(Action<T, ChoiceResponse?> handler) where T : Continuation =>
        _frameHandlers.Add(typeof(T), (frame, answer) => handler((T)frame, answer));

    /// <summary>`handler` is what happens when an effect list's follow-up of this kind comes due (the list has run to the end).</summary>
    internal void RegisterFollowUp(FollowUpKind kind, Action<FollowUp, ResolutionContext, EffectListRef> handler) => _followUps.Add(kind, handler);

    /// <summary>Called by Drain when everything that was running is done: now the board can decide the game.</summary>
    internal void WhenIdle(Action handler) => _whenIdle = handler;

    internal ContinuationStack Stack => State.Continuations;

    public void Defer(Continuation frame) => Stack.Deferred.Add(frame);

    public void CommitDeferred() => Stack.Commit();

    /// <summary>Raises `pending` and records the frame that will receive its answer. Only one choice can be outstanding.</summary>
    public void Suspend(PocketEngine.Actions.PendingChoice pending, Continuation receiver)
    {
        if (Stack.Awaiting != null || State.PendingChoice != null)
            throw new InvalidOperationException("A choice was raised while another is still outstanding.");
        State.PendingChoice = pending;
        Stack.Awaiting = receiver;
        EmitChoicePending();
    }

    internal void EmitChoicePending()
    {
        var pending = State.PendingChoice;
        if (pending == null) return;
        // Hidden information (deck contents): only the chooser may see what is on offer (targeting-schema §14.3).
        // The engine holds the full event; EventRedaction.Project strips these keys for any other viewer.
        bool hidden = pending.Visibility == "chooserOnly";
        _events.Emit(new ChoicePending(pending.PlayerId, pending.ContextId, pending.Kind, pending.Options, CandidatePayload.Of(pending.Candidates), pending.Prompt, pending.Visibility,
            Audience: hidden ? pending.PlayerId : null, Redact: hidden ? new List<string> { "options", "candidates" } : null));
    }

    internal void Drain()
    {
        CommitDeferred();
        while (true)
        {
            if (State.Status == GameStatus.Finished) { Stack.Clear(); return; }
            RecoverImmune();
            if (State.PendingChoice != null) return;
            if (Stack.Frames.Count == 0) { _whenIdle(); return; } // everything that was running is done
            var next = Stack.Frames[^1];
            Stack.Frames.RemoveAt(Stack.Frames.Count - 1);
            Execute(next, null);
            CommitDeferred();
        }
    }

    /// <summary>
    /// "Each of your Pokemon that has any Energy attached recovers from all Special Conditions and can't be affected by any" (Comfey, Teal Mask Ogerpon ex): a Pokemon that has just become immune to a
    /// Special Condition it has recovers from it. Whatever made it immune (an Energy, the Pokemon with the Ability, a Tool) has happened by the time a frame is over, so it is looked at between frames.
    /// </summary>
    private void RecoverImmune()
    {
        foreach (var player in State.Players.Values)
        {
            if (player.Active is not { StatusConditions.Count: > 0 } mon) continue; // only the Active Pokemon has Special Conditions
            var read = _contexts.Read(State, player.PlayerId, mon.InstanceId);
            var over = mon.StatusConditions.Where(c => Denials.ImmuneTo(read, mon, c)).ToList();
            if (over.Count == 0) continue;
            foreach (var c in over) mon.RemoveStatus(c);
            _events.Emit(new StatusRemoved(PlayerId: player.PlayerId, InstanceId: mon.InstanceId, Status: over.Select(c => c.Camel()).ToList()));
        }
    }

    /// <summary>Runs one frame. `answer` is non-null only for the frame that was waiting on a choice.</summary>
    public void Execute(Continuation frame, ChoiceResponse? answer)
    {
        if (frame is EffectsFrame f) { RunEffectsFrame(f, answer); return; }
        if (!_frameHandlers.TryGetValue(frame.GetType(), out var handler)) throw new InvalidOperationException($"Unknown continuation {frame.GetType().Name}");
        handler(frame, answer);
    }

    /// <summary>
    /// Runs an effect list from the frame's index. If it finishes, runs its follow-up. If it stops, the rest becomes a new frame: the one that raised its own
    /// choice receives the answer (it re-runs the effect that paused, with the answer as its Choice); one stopped by a side effect (a knockout needing a
    /// promotion) simply waits, keeping its original Choice - the promotion's answer is not an answer to anything these effects ask.
    /// Resuming is equivalent to never having paused, because:
    ///   - the frame carries the context's data (Results, Outcome, ...), so nothing that completed before the pause is lost or repeated;
    ///   - the effect that paused re-runs from the start, and every primitive that can pause resolves its choice FIRST (before any state change, RNG
    ///     draw or event), so re-entering it with the answer equals having had the answer all along;
    ///   - the follow-up runs exactly where it would have run inline, once the list is exhausted.
    /// </summary>
    internal void RunEffectsFrame(EffectsFrame f, ChoiceResponse? answer)
    {
        var ctx = ContextFrom(f.Context);
        if (answer != null) ctx = ctx with { Choice = ChoiceResolver.ToChoiceData(answer), ChoiceConsumed = new ChoiceConsumption() };

        var effects = f.List.Resolve(_cardDB);
        var (last, remaining) = EffectRunner.RunEffectsResumable(ctx, effects, f.StartIndex);
        if (remaining != null)
        {
            var next = f with { StartIndex = effects.Count - remaining.Count, Context = ResolutionSnapshot.Of(ctx) };
            if (last.IsPaused) Suspend(last.PendingChoice!, next);
            else Defer(next);
            return;
        }
        // A game won while the list ran stops here: nothing is copied or dealt after the final point. (The housekeeping follow-ups - the Trainer card to the discard pile, the
        // Ability marked used - still happen below, so every card stays in exactly one place.)
        if (State.Status == GameStatus.Finished) { RunFollowUp(f.FollowUp, ctx, f.List); return; }
        // An attack that "uses another attack as this attack" has just chosen which (CopyAttack): the copied attack's own before-damage effects run now, in their own frame
        // with the copied attack's cost and id, and the follow-up (its damage, then its after-damage effects) comes after them.
        if (f.List.Kind == EffectListKind.AttackBeforeDamage && ctx.Outcome.CopiedAttackId is { } copiedId && ctx.Outcome.CopiedFromKey is { } copiedKey
            && !(f.List.DefinitionKey == copiedKey && f.List.Id == copiedId))
        {
            var copied = new EffectListRef(EffectListKind.AttackBeforeDamage, copiedKey, copiedId);
            var attack = copied.Attack(_cardDB);
            Defer(new EffectsFrame(copied, 0, f.FollowUp, ResolutionSnapshot.Of(ctx) with { CurrentAttackId = attack.Id, CurrentAttackCardKey = copiedKey, CurrentAttackCost = attack.Cost.ToList() }));
            return;
        }
        // "Choose 1: ① ... ②" (Choose, the last effect of a Supporter or Item): the picked option's effects run now, in a frame of their own, and the follow-up (discarding the Trainer card)
        // comes after them. An option may ask the player to choose; that is an ordinary pause of an ordinary frame, so nothing is nested.
        if (ctx.Outcome.ChosenOption is { } option)
        {
            var snapshot = ResolutionSnapshot.Of(ctx);
            snapshot.Outcome.ChosenOption = null;
            // In an attack the Choose is the last effect of the attack's own list (it is Immediate, so it sits last in the after-damage list too): its option runs after the damage.
            var optionList = f.List.Kind == EffectListKind.AttackAfterDamage
                ? new EffectListRef(EffectListKind.AttackChooseOption, f.List.DefinitionKey, EffectListRef.MoveChooseOptionId(f.List.Id!, f.List.Attack(_cardDB).Effects.Count - 1, option))
                : f.List.Kind == EffectListKind.Ability
                ? new EffectListRef(EffectListKind.AbilityChooseOption, f.List.DefinitionKey, EffectListRef.MoveChooseOptionId(f.List.Id!, effects.Count - 1, option))
                : new EffectListRef(EffectListKind.ChooseOption, f.List.DefinitionKey, $"{effects.Count - 1}:{option}");
            Defer(new EffectsFrame(optionList, 0, f.FollowUp, snapshot));
            return;
        }
        // "Use the effect of that card as the effect of this card / this Ability" (CopySupporter): the chosen Supporter's effects run now, in a frame of their own, and the follow-up
        // (discarding the Trainer card, marking the Ability used) comes after them.
        if (ctx.Outcome.CopiedCardKey is { } copiedCard)
        {
            // The copied Supporter's `playCondition` is judged on the COPIER's board; when it fails the copy does nothing, and the follow-up (discarding the card, marking the Ability used) still happens.
            if (_cardDB.Get(copiedCard).Trainer?.PlayCondition is { Count: > 0 } copiedCondition && !ConditionEvaluator.EvaluateConditions(ctx, copiedCondition))
            {
                RunFollowUp(f.FollowUp, ctx, f.List);
                return;
            }
            var snapshot = ResolutionSnapshot.Of(ctx);
            snapshot.Outcome.CopiedCardKey = null; // (the copied card cannot copy again)
            Defer(new EffectsFrame(new EffectListRef(EffectListKind.Trainer, copiedCard), 0, f.FollowUp, snapshot));
            return;
        }
        RunFollowUp(f.FollowUp, ctx, f.List);
    }

    /// <summary>Runs what comes after an effect list: the handler its owner registered for the follow-up's kind (<see cref="RegisterFollowUp"/>). The runtime knows none of them by name.</summary>
    internal void RunFollowUp(FollowUp followUp, ResolutionContext ctx, EffectListRef list)
    {
        if (followUp.Kind == FollowUpKind.None) return;
        if (!_followUps.TryGetValue(followUp.Kind, out var handler)) throw new InvalidOperationException($"No handler for follow-up {followUp.Kind}");
        handler(followUp, ctx, list);
    }

    /// <summary>Re-attaches the engine services to saved resolution data. Shared mutable cells are fresh copies.</summary>
    internal ResolutionContext ContextFrom(ResolutionSnapshot s) => _contexts.Read(State, s.ActingPlayerId, s.SourceInstanceId) with
    {
        DeclaredOrigin = s.DeclaredOrigin,
        Choice = s.Choice,
        ChoiceConsumed = new ChoiceConsumption { Value = s.ChoiceConsumed },
        CurrentAttackCost = s.CurrentAttackCost?.ToList(),
        CurrentAttackId = s.CurrentAttackId,
        CurrentAttackCardKey = s.CurrentAttackCardKey,
        AttackWeakness = ResolutionSnapshot.CopyOf(s.AttackWeakness),
        OutgoingDamageVoided = new OutgoingDamageVoid { Value = s.OutgoingDamageVoided },
        Results = new Dictionary<string, PocketEngine.Targeting.ResolvedResult>(s.Results),
        Outcome = ResolutionSnapshot.CopyOf(s.Outcome),
    };
}
