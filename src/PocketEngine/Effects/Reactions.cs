using PocketEngine.Continuations;
using PocketEngine.Events;
using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>The things a Reaction can answer. Each has exactly one place in the engine where it is fired (<see cref="Reactions.Fire"/>).</summary>
public static class ReactionEvents
{
    /// <summary>The Pokemon was damaged by an attack of the opponent's. Fired from RulesEngine.ApplyDamage, after the damage lands and BEFORE a knockout is processed (so a Pokemon that is Knocked Out still answers - Pyukumuku, Rocky Helmet).</summary>
    public const string Damaged = "damaged";
    /// <summary>An Energy was attached to the Pokemon from its owner's Energy Zone (the turn's attachment, or an effect such as Electabuzz's Charge). Darkrai.</summary>
    public const string EnergyAttachedFromZone = "energyAttachedFromZone";
    /// <summary>A Pokemon Tool was attached to the Pokemon (played from the hand onto it): fired for the host right after the attachment, so a Tool on it (the new one included) can answer. "...recovers from all Special Conditions" (Steel Apron).</summary>
    public const string ToolAttached = "toolAttached";
    /// <summary>A turn has ended: fired for every Pokemon in play BEFORE the Pokemon Checkup ("At the end of each turn, before the Pokemon Checkup step, ..." - Lum Berry).</summary>
    public const string EndOfTurn = "endOfTurn";
    /// <summary>The Pokemon Checkup between turns (after Poison, Burn, Sleep and Paralysis are dealt with), fired for every Pokemon in play after EVERY turn, whoever's it was: "During Pokemon Checkup, ..." (Glaceon ex, Garganacl). `eventTurn` says whose turn just ended.</summary>
    public const string PokemonCheckup = "pokemonCheckup";
    /// <summary>A turn has just started (Energy generated, card drawn): fired for every Pokemon in play. "At the beginning of your turn, ..." (Meloetta) is this plus `eventTurn: own`.</summary>
    public const string StartOfTurn = "startOfTurn";

    /// <summary>
    /// An opponent's attack is about to damage the Pokemon: fired BEFORE the damage lands, after weakness and every modifier, with the damage as it now stands. `ReduceDamage` in `then` changes it
    /// ("takes -100 damage", "prevent that damage"); a coin flip around it is an ordinary FlipCoins. Damage cut to 0 is not damage: no `damaged` reaction follows. Bastiodon, Hisuian Goodra, Togekiss, Mimikyu ex.
    /// </summary>
    public const string DamageIncoming = "damageIncoming";
    /// <summary>The damage from an opponent's attack WOULD Knock the Pokemon Out: fired before the Knockout is processed. `SurviveKnockout` in `then` leaves it standing with some HP. Conkeldurr, Ursaluna, Hala.</summary>
    public const string WouldBeKnockedOut = "wouldBeKnockedOut";
    /// <summary>The Pokemon IS Knocked Out (it is still in play, its points not yet awarded): `KnockoutPoints` in `then` changes what the Knockout is worth to the opponent. Dusknoir, Glimmora.</summary>
    public const string KnockedOut = "knockedOut";
    /// <summary>The Pokemon's own attack damage Knocked an opponent's Pokemon Out ("Knocked Out by damage from this Pokemon's attacks"): fired for the ATTACKER, which is the holder; `attacker` inside `then` is the Pokemon that was Knocked Out. Garchomp, Zoroark, Lucky Mittens, Iris.</summary>
    public const string KnockedOutOpponent = "knockedOutOpponent";

    /// <summary>
    /// The opponent's Active Pokemon retreated: fired for the Pokemon in the Active Spot facing it, once the replacement is in place. `attacker` inside `then` is the Pokemon that came in. Only a retreat:
    /// a switch made by an effect, or a promotion after a Knockout, is not one. Galarian Stunfisk.
    /// </summary>
    public const string OpponentRetreated = "opponentRetreated";

    public static bool IsKnown(string? name) => name is Damaged or EnergyAttachedFromZone or ToolAttached or EndOfTurn or PokemonCheckup or StartOfTurn or DamageIncoming or WouldBeKnockedOut or KnockedOut or KnockedOutOpponent or OpponentRetreated;
    public static readonly string[] Names = { Damaged, EnergyAttachedFromZone, ToolAttached, EndOfTurn, PokemonCheckup, StartOfTurn, DamageIncoming, WouldBeKnockedOut, KnockedOut, KnockedOutOpponent, OpponentRetreated };
}

/// <summary>What happened, as a Reaction's conditions and effects see it. `SubjectInstanceId` is the Pokemon the event happened TO; `SourceInstanceId`, when there is one, the Pokemon that caused it (the attacker).</summary>
public sealed record ReactionEvent(string Name, string SubjectInstanceId, string? SourceInstanceId = null, int Amount = 0, bool KnockedOut = false, string? EnergyType = null, string? TurnPlayerId = null, ReactionEdit? Edit = null);

/// <summary>
/// What the Reactions to an event may CHANGE about it, for the events that happen before their outcome is settled (damageIncoming, wouldBeKnockedOut, knockedOut, knockedOutOpponent). The engine
/// reads it back once every reaction has run. It is transient: it lives for one event and is never saved.
/// </summary>
public sealed class ReactionEdit
{
    /// <summary>damageIncoming: the damage that will land. `ReduceDamage` lowers it.</summary>
    public int Damage { get; set; }
    /// <summary>wouldBeKnockedOut: when set, the Pokemon is not Knocked Out and is left with this much HP (`SurviveKnockout`).</summary>
    public int? SurviveWithHp { get; set; }
    /// <summary>knockedOut / knockedOutOpponent: points added to (or, negative, taken from) what the Knockout is worth (`KnockoutPoints`).</summary>
    public int PointsDelta { get; set; }
    /// <summary>knockedOut: the opponent gets no points for it (`KnockoutPoints` with amount "all"). Wins over any added points.</summary>
    public bool NoPoints { get; set; }
    /// <summary>knockedOut: the Knocked Out Pokemon (the card, and every evolution card under it) goes to its owner's HAND instead of the discard pile (`KnockoutDestination`: Rescue Scarf). The Knockout still counts and its Energy and Tools are still discarded.</summary>
    public bool ToHand { get; set; }
}

/// <summary>
/// Reactions: effects that run BECAUSE something happened, rather than because a player did something - "if this Pokemon is damaged by an attack,
/// do 20 damage to the Attacking Pokemon". The rules never ask "which cards react?": they announce the event (<see cref="Fire"/>) and every standing
/// source answers, exactly like the modifier channels:
///   - a PASSIVE ability's `Reaction` effects (Poliwrath, Druddigon, Pyukumuku, Darkrai),
///   - the `Reaction` effects of the Pokemon Tool attached to the Pokemon (Rocky Helmet, Poison Barb, Lum Berry),
///   - a timed Reaction left on the Pokemon by an attack (Alolan Sandslash's Spike Armor: `duration: opponentNextTurn`).
/// All three are the same effect, `Reaction`, and differ only in where it lives and how long it lasts. A reaction's `binding` says whose events it hears
/// (instance, the default: only its holder's; team; global) and its `condition` gates it from the holder's point of view, plus the event checks
/// (`eventKnockedOut`, `eventEnergyType`). Inside `then`, `{"ref": "holder"}` is the Pokemon the reaction belongs to and `{"ref": "attacker"}` the
/// Pokemon that caused the event - ordinary result references, so no effect needs a special target keyword.
/// A reaction may not ask anyone to choose: it runs in the middle of another action, with nothing to resume into. The exceptions are standing Reactions on a Knockout (`on: "knockedOut"`) and on damage from an attack (`on: "damaged"`): the engine runs them as effect frames of their own, ahead of the Knockout (<see cref="AskingDue"/>).
/// </summary>
public static class Reactions
{
    /// <summary>
    /// Results the ENGINE defines, so that effects can refer to them like any other result: `holder` (inside a Reaction or a Tool: the Pokemon it belongs to),
    /// `attacker` (inside a Reaction: the Pokemon that caused the event), `attached` (inside a Reaction on `energyAttachedFromZone`: the Pokemon the Energy was attached to,
    /// which is not the holder when the `binding` reaches further - Jolteon ex) and `attackDamage` (after an attack's damage step: the damage it did, as a count).
    /// Authors cannot use these as their own effect ids.
    /// </summary>
    public const string HolderId = "holder", AttackerId = "attacker", AttachedId = "attached", AttackDamageId = "attackDamage";
    public static readonly string[] Reserved = { HolderId, AttackerId, AttachedId, AttackDamageId };

    public static void Fire(ResolutionContext baseCtx, ReactionEvent ev)
    {
        var subject = baseCtx.State.OnBoard(ev.SubjectInstanceId);
        if (subject == null) return;
        var ctx = baseCtx with { TriggerEvent = ev };

        // Collect first, then run: running one reaction can change the board (a knockout) and must not change who answers.
        var due = new List<(CardInstance Holder, EffectData Reaction)>();
        due.AddRange(Modifiers.PassiveSources(ctx, ModifierChannel.Reaction, (holder, e) => e.On?.Camel() == ev.Name && Modifiers.Reaches(e.Binding, holder, subject)));

        int turn = ctx.State.TurnNumber;
        foreach (var tag in subject.Reactions)
        {
            if (tag.Effect.On?.Camel() != ev.Name || !tag.Lifetime.IsValidNow(turn)) continue;
            var holderView = ctx with { ActingPlayerId = subject.OwnerId, SourceInstanceId = subject.InstanceId };
            if (ConditionEvaluator.EvaluateConditions(holderView, tag.Effect.Condition)) due.Add((subject, tag.Effect));
        }

        // A reaction that asks the player to choose runs in a frame of its own (AskingDue), so it is not run again here.
        if (MayAsk.Contains(ev.Name)) due.RemoveAll(d => AsksPlayer(ctx, d.Reaction));

        foreach (var (holder, reaction) in due)
        {
            if (ctx.State.Status == GameStatus.Finished) return;
            Run(ctx, holder, reaction, ev);
        }
    }

    /// <summary>The turn-boundary events a Reaction left on a spot (`anchor: "spot"`) may answer: they are announced to the whole board, not to one Pokemon, so a spot can hear them whoever is in it.</summary>
    public static readonly string[] SpotEvents = { ReactionEvents.EndOfTurn, ReactionEvents.PokemonCheckup, ReactionEvents.StartOfTurn };

    /// <summary>
    /// Runs the Reactions left on SPOTS (`anchor: "spot"`) that answer this turn-boundary event: each acts on the Pokemon in its spot NOW, as `holder`, and runs as the player who left it
    /// (Meowscarada ex: "at the end of your opponent's next turn, do 70 damage to the Pokemon in the spot you chose"). An empty spot does nothing. Called by the turn manager after the
    /// Pokemon have answered, players in turn order; a tag whose turn has passed is dropped here.
    /// </summary>
    public static void FireSpots(ResolutionContext baseCtx, string eventName, string turnPlayerId)
    {
        int turn = baseCtx.State.TurnNumber;
        foreach (var playerId in baseCtx.State.TurnOrder)
        {
            var player = baseCtx.State.Players[playerId];
            player.SpotReactions.RemoveAll(t => t.Lifetime.IsExpired(turn));
            // Collect first, then run: a reaction can Knock a Pokemon Out and must not change which reactions answer.
            foreach (var tag in player.SpotReactions.Where(t => t.Effect.On?.Camel() == eventName && t.Lifetime.IsValidNow(turn)).ToList())
            {
                if (baseCtx.State.Status == GameStatus.Finished) return;
                var occupant = tag.Position == "active" ? player.Active : player.Bench.InSlot(tag.BenchIndex);
                if (occupant == null)
                {
                    baseCtx.Events.Emit(new SpotReactionTriggered(PlayerId: playerId, Spot: tag.SpotName, InstanceId: null, Event: eventName, SourcePlayerId: tag.SourcePlayerId));
                    continue;
                }
                var ev = new ReactionEvent(eventName, occupant.InstanceId, TurnPlayerId: turnPlayerId);
                var ctx = baseCtx with { TriggerEvent = ev, ActingPlayerId = tag.SourcePlayerId, SourceInstanceId = tag.SourceInstanceId };
                if (!ConditionEvaluator.EvaluateConditions(ctx, tag.Effect.Condition)) continue;
                if (_depth >= MaxReactionDepth) throw new InvalidOperationException($"Reactions are nested more than {MaxReactionDepth} deep (last: '{eventName}' on {playerId}'s {tag.SpotName} spot).");
                _depth++;
                try
                {
                    baseCtx.Events.Emit(new SpotReactionTriggered(PlayerId: playerId, Spot: tag.SpotName, InstanceId: occupant.InstanceId, Event: eventName, SourcePlayerId: tag.SourcePlayerId));
                    var run = ctx with
                    {
                        DeclaredOrigin = EffectOrigin.Ability, Choice = ChoiceData.Empty, ChoiceConsumed = new ChoiceConsumption(),
                        Results = new Dictionary<string, ResolvedResult> { [HolderId] = Seed(occupant) },
                        CurrentAttackCost = null, CurrentAttackId = null, CurrentAttackCardKey = null, AttackWeakness = null, Outcome = new AttackOutcome(),
                    };
                    EffectResult last; IReadOnlyList<EffectData>? remaining;
                    run.Engine.BeginNestedEffects();
                    try { (last, remaining) = EffectRunner.RunEffectsResumable(run, tag.Effect.Then ?? new List<EffectData>()); }
                    catch { run.Engine.EndNestedEffects(completed: false); throw; }
                    run.Engine.EndNestedEffects(completed: true);
                    if (last.IsPaused || remaining is { Count: > 0 })
                        throw new NotSupportedException("A Reaction left on a spot cannot ask for a choice: it runs between turns. Use fixed or random targets.");
                }
                finally { _depth--; }
            }
        }
    }

    /// <summary>Does the reaction's `then` list ask a player to choose something?</summary>
    public static bool AsksPlayer(ResolutionContext ctx, EffectData reaction) => (reaction.Then ?? new List<EffectData>()).Any(t => PauseAnalysis.Asks(ctx.Registries, t));

    /// <summary>
    /// The events whose STANDING Reactions may ask the player to choose: the engine runs those in effect frames of their own (<see cref="AskingDue"/>) - ahead of the Knockout for `knockedOut`,
    /// right after the damage and ahead of any Knockout it causes for `damaged`.
    /// </summary>
    public static readonly string[] MayAsk = { ReactionEvents.KnockedOut, ReactionEvents.Damaged };

    /// <summary>
    /// The standing Reactions (a Tool's, a passive ability's) to a Knockout, or to damage from an attack ("take a [W] Energy ... and attach it to 1 of your Benched Pokemon", Jellicent), whose `then` asks the player to choose - "move 2 [L] Energy ... to 2 of your Benched Pokemon" (Electrical Cord) -
    /// each with the effect list to run and the context to run it in. A reaction in the middle of the Knockout has nothing to resume into, so the engine runs these first, as ordinary
    /// effect frames, BEFORE the Pokemon leaves play (its Energy and Tool are still on it), and only then carries on with the Knockout. The Knockout is already certain at this point:
    /// "would be Knocked Out" reactions (a survival effect) have had their say, so a Pokemon that was saved never gets here.
    /// </summary>
    public static List<(EffectListRef List, ResolutionContext Run)> AskingDue(ResolutionContext baseCtx, ReactionEvent ev)
    {
        var result = new List<(EffectListRef, ResolutionContext)>();
        var subject = baseCtx.State.OnBoard(ev.SubjectInstanceId);
        if (subject == null) return result;
        var ctx = baseCtx with { TriggerEvent = ev };
        foreach (var (holder, reaction) in Modifiers.PassiveSources(ctx, ModifierChannel.Reaction, (h, e) => e.On?.Camel() == ev.Name && Modifiers.Reaches(e.Binding, h, subject)))
        {
            if (!AsksPlayer(ctx, reaction)) continue;
            var list = ListOf(ctx, holder, reaction);
            if (list == null) continue;
            ctx.Events.Emit(new ReactionTriggered(PlayerId: holder.OwnerId, InstanceId: holder.InstanceId, Event: ev.Name, SourceInstanceId: ev.SourceInstanceId));
            result.Add((list, RunContext(ctx, holder, ev)));
        }
        return result;
    }

    private static EffectListRef? ListOf(ResolutionContext ctx, CardInstance holder, EffectData reaction)
    {
        if (ctx.CardDB.Get(holder.DefinitionKey).InPlayPokemon?.Abilities is { } abilities)
            foreach (var ability in abilities)
            {
                int at = IndexOfReference(ability.Effects, reaction);
                if (at >= 0) return new EffectListRef(EffectListKind.ReactionThen, holder.DefinitionKey, EffectListRef.ReactionId(ability.Id, at));
            }
        foreach (var tool in holder.AttachedTools)
            if (ctx.CardDB.Has(tool.DefinitionKey) && ctx.CardDB.Get(tool.DefinitionKey).Trainer is { } card)
            {
                int at = IndexOfReference(card.Effects, reaction);
                if (at >= 0) return new EffectListRef(EffectListKind.ReactionThen, tool.DefinitionKey, EffectListRef.ReactionId(null, at));
            }
        return null;
    }

    private static int IndexOfReference(IReadOnlyList<EffectData> list, EffectData e)
    {
        for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], e)) return i;
        return -1;
    }

    /// <summary>How many reactions may be running inside one another. A reaction whose effects trigger a reaction whose effects trigger... would otherwise only end with a stack overflow.</summary>
    public const int MaxReactionDepth = 10;

    // The engine runs one action at a time on one thread, and the depth only lives while reactions are on the stack, so it is not game state (nothing to save or restore).
    [ThreadStatic] private static int _depth;

    private static void Run(ResolutionContext ctx, CardInstance holder, EffectData reaction, ReactionEvent ev)
    {
        if (_depth >= MaxReactionDepth)
            throw new InvalidOperationException($"Reactions are nested more than {MaxReactionDepth} deep: a reaction's effects keep triggering reactions (last: '{ev.Name}' on {holder.InstanceId}). A card's reactions must not feed each other without end.");
        _depth++;
        try { RunNow(ctx, holder, reaction, ev); }
        finally { _depth--; }
    }

    private static void RunNow(ResolutionContext ctx, CardInstance holder, EffectData reaction, ReactionEvent ev)
    {
        ctx.Events.Emit(new ReactionTriggered(PlayerId: holder.OwnerId, InstanceId: holder.InstanceId, Event: ev.Name, SourceInstanceId: ev.SourceInstanceId));
        var run = RunContext(ctx, holder, ev);
        // A reaction runs in the middle of something else, with nothing to resume into, so like a FlipCoins branch it runs in nested mode: a knockout inside it
        // HOLDS its promotion until the reaction is over (then asks it, or queues it behind a choice already open) instead of stopping the reaction half-way.
        EffectResult last; IReadOnlyList<EffectData>? remaining;
        ctx.Engine.BeginNestedEffects();
        try { (last, remaining) = EffectRunner.RunEffectsResumable(run, reaction.Then ?? new List<EffectData>()); }
        catch { ctx.Engine.EndNestedEffects(completed: false); throw; }
        ctx.Engine.EndNestedEffects(completed: true);
        if (last.IsPaused || remaining is { Count: > 0 })
            throw new NotSupportedException("A Reaction cannot ask for a choice (or be interrupted by one): it runs in the middle of another action. Use fixed or random targets.");
    }

    /// <summary>The context a reaction's `then` runs in: the holder's side, with `holder` and `attacker` as results.</summary>
    private static ResolutionContext RunContext(ResolutionContext ctx, CardInstance holder, ReactionEvent ev)
    {
        var results = new Dictionary<string, ResolvedResult> { [HolderId] = Seed(holder) };
        if (ev.SourceInstanceId != null)
        {
            var source = ctx.State.OnBoard(ev.SourceInstanceId);
            if (source != null) results[AttackerId] = Seed(source);
        }
        if (ev.Name == ReactionEvents.EnergyAttachedFromZone)
            results[AttachedId] = Seed(ctx.State.OnBoard(ev.SubjectInstanceId)!);
        return ctx with
        {
            ActingPlayerId = holder.OwnerId, SourceInstanceId = holder.InstanceId, DeclaredOrigin = EffectOrigin.Ability, ReasonOverride = DamageReason.Reaction,
            Choice = ChoiceData.Empty, ChoiceConsumed = new ChoiceConsumption(), Results = results,
            CurrentAttackCost = null, CurrentAttackId = null, CurrentAttackCardKey = null, AttackWeakness = null, Outcome = new AttackOutcome(),
        };
    }

    private static ResolvedResult Seed(CardInstance pokemon) => new()
    {
        Targets = new SelectedTargets(new[] { new Candidate(CandidateIds.Pokemon(pokemon.InstanceId)) }),
        Origin = ResultOrigin.AnyBoardPokemon(pokemon.OwnerId),
    };
}
