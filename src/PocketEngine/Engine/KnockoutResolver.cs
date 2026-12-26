using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>Damage, knockouts and what follows them: removing a Pokemon from the board, points, the promotion choice (it never decides the game: see <see cref="GameEndResolver"/>).</summary>
internal sealed class KnockoutResolver : IDamageSink, IPromotions
{
    private readonly IGameStateSource _game;
    private readonly Ruleset _ruleset;
    private readonly CardDatabase _cardDB;
    private readonly EventBus _events;
    private readonly IRandomProvider _rng;
    private readonly ContextFactory _contexts;
    private readonly IWorkScheduler _work;
    private readonly IChoiceIds _choiceIds;
    private readonly IGameEnd _end;

    public KnockoutResolver(IGameStateSource game, Ruleset ruleset, CardDatabase cardDB, EventBus events, IRandomProvider rng, ContextFactory contexts,
        IWorkScheduler work, IChoiceIds choiceIds, IGameEnd end)
    { _game = game; _ruleset = ruleset; _cardDB = cardDB; _events = events; _rng = rng; _contexts = contexts; _work = work; _choiceIds = choiceIds; _end = end; }

    private GameState State => _game.State;

    /// <summary>
    /// Central damage application - used by attacks and by the Damage effect primitive. `fromAttack` says the damage is an ATTACK's (as opposed to an
    /// ability's, a Trainer's or a status tick), which is what makes it something a Pokemon can REACT to ("if this Pokemon is damaged by an attack") and what
    /// counts for "Knocked Out by damage from an attack" (Marshadow). The reaction runs BEFORE the knockout is processed, so a Pokemon that is Knocked Out
    /// still answers (Pyukumuku, Rocky Helmet). Returns true if the damage Knocked the Pokemon Out.
    /// </summary>
    public bool ApplyDamage(string playerId, string instanceId, int amount, string? sourceInstanceId = null, bool fromAttack = false, DamageReason reason = DamageReason.Other, int weaknessBonus = 0)
    {
        // Only a Pokemon that is IN PLAY takes damage. (PlayerState.FindInstance also finds cards in the hand, deck and discard pile: a Poisoned Pokemon the
        // Poison just Knocked Out would otherwise take its Burn damage in the discard pile, and a stale target could "damage" a card that is not on the board.)
        var player = State.Player(playerId);
        var instance = player.AllBoardPokemon().FirstOrDefault(p => p.InstanceId == instanceId);
        if (instance == null) return false;

        // Damage from an OPPONENT's attack (a Pokemon's own recoil is not "damaged by an attack from your opponent's Pokemon").
        bool opponentAttack = fromAttack && amount > 0 && sourceInstanceId != null && State.OpponentOf(playerId).AllBoardPokemon().Any(p => p.InstanceId == sourceInstanceId);

        // The hit is announced BEFORE it lands, so a Reaction can change it ("takes -100 damage", "prevent that damage"). A hit cut to nothing is not damage: nothing lands, nothing
        // reacts to it - but it still counts as the Pokemon's first hit (Mimikyu ex's Disguise is used up).
        if (opponentAttack)
        {
            var incoming = new ReactionEdit { Damage = amount };
            Reactions.Fire(_contexts.Read(State, playerId, instanceId), new ReactionEvent(ReactionEvents.DamageIncoming, instanceId, sourceInstanceId, amount, Edit: incoming));
            instance.AttackHitsTaken++;
            if (incoming.Damage != amount)
            {
                _events.Emit(new DamageIntercepted(PlayerId: playerId, InstanceId: instanceId, Before: amount, After: incoming.Damage));
                amount = incoming.Damage;
            }
            if (amount <= 0 || State.Status == GameStatus.Finished) return false;
        }

        instance.Damage += amount;
        var read = _contexts.Read(State, playerId, instanceId);
        int maxHp = Modifiers.MaxHp(read, instance);
        _events.Emit(new DamageApplied(PlayerId: playerId, InstanceId: instanceId, Amount: amount, SourceInstanceId: sourceInstanceId, Reason: reason, WeaknessBonus: weaknessBonus > 0 ? weaknessBonus : null,
            HpBefore: Math.Max(0, maxHp - (instance.Damage - amount)), HpAfter: Math.Max(0, maxHp - instance.Damage)));
        bool knockedOut = Modifiers.IsKnockedOut(read, instance);

        // "If this Pokemon would be Knocked Out by damage from an attack": last chance to stay in play (Conkeldurr's Guts, Hala).
        if (opponentAttack && knockedOut)
        {
            var edit = new ReactionEdit { Damage = amount };
            Reactions.Fire(read, new ReactionEvent(ReactionEvents.WouldBeKnockedOut, instanceId, sourceInstanceId, amount, KnockedOut: true, Edit: edit));
            if (edit.SurviveWithHp is { } hp)
            {
                int max = Modifiers.MaxHp(read, instance);
                instance.Damage = Math.Max(0, max - Math.Min(hp, max));
                knockedOut = false;
                _events.Emit(new KnockoutAvoided(PlayerId: playerId, InstanceId: instanceId, RemainingHp: max - instance.Damage));
            }
        }

        bool asked = false;
        if (opponentAttack)
        {
            if (knockedOut)
            {
                if (player.KnockedOutByAttackOnTurn != State.TurnNumber) player.KnockedOutByAttackTypes.Clear();
                player.KnockedOutByAttackOnTurn = State.TurnNumber;
                player.KnockedOutByAttackTypes.AddRange(_cardDB.Get(instance.DefinitionKey).InPlayPokemon?.Types ?? new());
            }
            else if (player.Active?.InstanceId == instanceId) instance.DamagedByAttackOnTurn = State.TurnNumber;
            var damaged = new ReactionEvent(ReactionEvents.Damaged, instanceId, sourceInstanceId, amount, knockedOut);
            // A standing Reaction that asks its player to choose (Jellicent) waits in a frame of its own; a Knockout from this damage waits behind it, so the Pokemon still answers. It is
            // collected first, like the others: what they do must not change who answers.
            var asking = Reactions.AskingDue(read, damaged);
            Reactions.Fire(read, damaged);
            foreach (var (list, run) in asking) _work.Defer(new EffectsFrame(list, 0, FollowUp.None, ResolutionSnapshot.Of(run)));
            asked = asking.Count > 0;
        }

        if (knockedOut && State.Status != GameStatus.Finished)
        {
            // A reaction may itself have Knocked Out the attacker, whose owner now has a promotion to make: the knockout of THIS Pokemon waits its turn.
            string? killedBy = opponentAttack ? sourceInstanceId : null; // "Knocked Out by damage from this Pokemon's attacks"
            if (asked || State.PendingChoice != null) _work.Defer(new KnockoutFrame(playerId, instanceId, killedBy));
            else HandleKnockout(playerId, instanceId, killedBy);
        }
        return knockedOut;
    }

    /// <summary>Knocks a Pokemon out if it now has at least as much damage as maximum HP - needed when something that raised its HP (a Tool) goes away.</summary>
    public void RecheckKnockout(string playerId, string instanceId)
    {
        if (State.Continuations.Frames.Concat(State.Continuations.Deferred).Any(f => f is KnockoutFrame k && k.InstanceId == instanceId)) return; // it is Knocked Out already, and that waits its turn
        var instance = State.Player(playerId).AllBoardPokemon().FirstOrDefault(i => i.InstanceId == instanceId);
        if (instance != null && State.Status != GameStatus.Finished && Modifiers.IsKnockedOut(_contexts.Read(State, playerId, instanceId), instance)) HandleKnockout(playerId, instanceId);
    }

    /// <summary>
    /// Knocks out every Pokemon in play that now has at least as much damage as its maximum HP: for when something that raised maximum HP table-wide goes away (a Stadium
    /// is replaced or discarded).
    /// </summary>
    public void RecheckAllKnockouts() => Recheck(State.Players.Values.SelectMany(p => p.AllBoardPokemon()).ToList());

    /// <summary>Works from a copy of the board, because each knockout changes it. The Benches come first, so that a promotion never offers a Pokemon that is about to be Knocked Out too.</summary>
    private void Recheck(IReadOnlyList<CardInstance> pokemon)
    {
        foreach (var mon in pokemon.OrderBy(m => State.Player(m.OwnerId).Active?.InstanceId == m.InstanceId).ToList()) RecheckKnockout(mon.OwnerId, mon.InstanceId);
    }

    /// <summary>
    /// The Pokemon in play, other than the one that is leaving, whose HP covers their damage. Taken before a Pokemon leaves play and rechecked after: when it was raising the
    /// maximum HP of others (Lilligant's Toughness Aroma), those the bonus was keeping in play are Knocked Out. A Pokemon that already has no HP left is not in the list: its own
    /// knockout is under way and knows what did it.
    /// </summary>
    private List<CardInstance> StandingBeside(string leavingInstanceId) =>
        State.Players.Values.SelectMany(p => p.AllBoardPokemon())
            .Where(m => m.InstanceId != leavingInstanceId && !Modifiers.IsKnockedOut(_contexts.Read(State, m.OwnerId, m.InstanceId), m)).ToList();

    /// <summary>
    /// Removes a Pokemon from Active or Bench and moves it to its owner's discard pile - shared by
    /// HandleKnockout (awardPointToOpponent: true) and a Pokemon discarding ITSELF outside of combat, e.g.
    /// a Fossil card leaving play (awardPointToOpponent: false, via the Discard effect). Either way, if it
    /// was Active, a replacement must be promoted the same way a knockout's would be; if the Bench is also
    /// empty, the owner has no Pokemon left in play and the game ends regardless of why the Pokemon left -
    /// that consequence isn't specific to knockouts, it follows from there being no Active Pokemon at all.
    /// </summary>
    public void RemovePokemonFromBoard(string playerId, string instanceId, bool awardPointToOpponent, string? killedByInstanceId = null)
    {
        var player = State.Player(playerId);
        // What the Knockout is worth is settled while the Pokemon is still in play, so that it (Dusknoir) and the Pokemon that Knocked it Out (Iris) can answer.
        bool toHand = false;
        int? settledWorth = awardPointToOpponent && player.AllBoardPokemon().Any(p => p.InstanceId == instanceId) ? SettleKnockoutPoints(playerId, instanceId, killedByInstanceId, out toHand) : null;
        bool wasActive = player.Active?.InstanceId == instanceId;
        int benchIdx = player.Bench.FindIndex(c => c.InstanceId == instanceId);
        string spot = wasActive ? "active" : "bench " + (player.Bench.SlotOf(instanceId) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        var standing = StandingBeside(instanceId);
        CardInstance instance;
        if (wasActive)
        {
            instance = player.Active!;
            player.Active = null;
        }
        else if (benchIdx != -1)
        {
            instance = player.Bench[benchIdx];
            player.Bench.RemoveAt(benchIdx);
        }
        else
        {
            return;
        }

        // A Pokemon that leaves play is just a card again: its damage, Special Conditions and every tag its effects left on it stay behind (they would otherwise
        // come back with it - to the hand, or onto the board again - and, in the discard pile, make an "all cards accounted for" check see a damaged card).
        instance.ResetOnLeavingPlay();

        // Energy attached to a Pokemon that leaves play goes to its owner's Energy Discard Pile (it can be recovered); the card itself goes to the discard.
        player.EnergyDiscard.AddRange(instance.AttachedEnergy);
        instance.AttachedEnergy.Clear();
        while (instance.AttachedTools.Count > 0) player.Discard.Add(instance.DetachTool()); // a Tool goes to the discard pile with its Pokemon, as the same card
        // An evolved Pokemon goes to the discard pile as the separate cards it is made of (a Charmander and a Charmeleon, not one "Charmeleon" with a Charmander
        // inside): an effect that looks for a Basic in the discard pile (Pokemon Flute) must find the Charmander, and the discard pile's size counts both.
        var stack = SplitStack(instance, playerId);
        // "Put it into your hand instead of the discard pile" (Rescue Scarf): the whole stack goes to the hand if it ALL fits under the hand limit; a Pokemon that cannot come back whole is discarded like any other Knocked Out Pokemon.
        bool toHandNow = toHand && player.HandRoom(_ruleset.HandLimit) >= stack.Count;
        if (toHandNow) player.AddToHand(stack, _ruleset.HandLimit); else player.Discard.AddRange(stack);
        int worth = settledWorth ?? _cardDB.Get(instance.DefinitionKey).InPlayPokemon?.KnockoutPoints ?? _ruleset.Win.PointsPerKnockout; // what the card says it is worth, else the ruleset's (after any Reaction changed it)
        _events.Emit(awardPointToOpponent
            ? new PokemonKnockedOut(PlayerId: playerId, InstanceId: instanceId, DefinitionKey: instance.DefinitionKey, Spot: spot, Destination: toHandNow ? "hand" : "discard",
                CardIds: stack.Select(c => c.InstanceId).ToList())
            : new PokemonDiscarded(PlayerId: playerId, InstanceId: instanceId, DefinitionKey: instance.DefinitionKey));
        if (toHandNow) _events.Emit(new KnockedOutToHand(PlayerId: playerId, InstanceId: instanceId, CardIds: stack.Select(c => c.InstanceId).ToList()));

        if (awardPointToOpponent)
        {
            var opponent = State.OpponentOf(playerId);
            opponent.Points += worth;
            if (opponent.PointsGainedTurn != State.TurnNumber) { opponent.PointsGainedTurn = State.TurnNumber; opponent.PointsGainedOnThatTurn = 0; }
            opponent.PointsGainedOnThatTurn += worth;
            player.KnockedOutCount++;
            player.PointsConceded += worth; // the ledger: whose knockout the point came from
            _events.Emit(new PointAwarded(PlayerId: opponent.PlayerId, Points: opponent.Points));
        }

        Recheck(standing);
        if (player.Active == null && player.Bench.Count == 0) player.LostLastPokemon = true;

        // Nothing here ends the game: a knockout only changes the board and the points. Whether that decides the game - and for whom, or as a draw - is
        // settled once whatever is running (an attack with its recoil, a Checkup, an effect) has finished, by SettleGameEnd.
        if (wasActive) ReplaceActive(playerId);
    }

    /// <summary>
    /// Takes a Pokemon off the board without a knockout - "put it into your hand", "shuffle it into your deck". It stops being a Pokemon: its damage, Special
    /// Conditions and tags are wiped, its Energy goes to the Energy Discard Pile and its Tools to the discard pile (same as when it is Knocked Out), and the cards it is made
    /// of - the Pokemon and every form it evolved from - become separate cards again, each keeping its own id, in the hand or (shuffled) in the deck. No point is awarded.
    /// If it was the Active Pokemon a replacement is requested exactly as after a knockout; with nothing on the Bench the owner has lost their last Pokemon.
    /// </summary>
    public bool ReturnPokemonFromBoard(string playerId, string instanceId, bool toDeck)
    {
        var player = State.Player(playerId);
        bool wasActive = player.Active?.InstanceId == instanceId;
        int benchIdx = player.Bench.FindIndex(c => c.InstanceId == instanceId);
        var found = wasActive ? player.Active : benchIdx != -1 ? player.Bench[benchIdx] : null;
        if (found == null) return false;
        // The hand limit: the whole stack must fit in the hand, or nothing happens. Decided BEFORE anything below changes (the Energy and Tools stay on a Pokemon that stays in play).
        if (!toDeck && player.HandRoom(_ruleset.HandLimit) < StackSize(found)) return false;
        var standing = StandingBeside(instanceId);
        CardInstance instance = found;
        if (wasActive) player.Active = null; else player.Bench.RemoveAt(benchIdx);

        instance.ResetOnLeavingPlay();
        player.EnergyDiscard.AddRange(instance.AttachedEnergy);
        instance.AttachedEnergy.Clear();
        while (instance.AttachedTools.Count > 0) player.Discard.Add(instance.DetachTool());

        var cards = SplitStack(instance, playerId);
        var ids = cards.Select(c => c.InstanceId).ToList();
        if (toDeck) { player.Deck.AddRange(cards); player.Deck = _rng.Shuffle(player.Deck); }
        else player.AddToHand(cards, _ruleset.HandLimit); // (room for all of them was checked above)
        _events.Emit(new PokemonReturned(PlayerId: playerId, InstanceId: instanceId, Destination: toDeck ? "deck" : "hand", CardIds: ids));
        if (toDeck) _events.Emit(new DeckShuffled(PlayerId: playerId));

        Recheck(standing);
        if (player.Active == null && player.Bench.Count == 0) player.LostLastPokemon = true;
        if (wasActive) ReplaceActive(playerId);
        return true;
    }

    /// <summary>How many cards a Pokemon is made of (the Pokemon and every evolution card on it): what <see cref="SplitStack"/> will return.</summary>
    private static int StackSize(CardInstance pokemon) => pokemon.Under.Count == 0 ? 1 : pokemon.Under.Count + 1;

    /// <summary>
    /// The cards a Pokemon that is leaving play is made of, bottom to top, each its own card again with its own id: the Basic (which keeps the Pokemon's id) and every
    /// evolution card on it. A Pokemon that never evolved is just itself. Call after <see cref="CardInstance.ResetOnLeavingPlay"/> and after its Energy and Tools are off.
    /// </summary>
    private static List<CardInstance> SplitStack(CardInstance pokemon, string ownerId)
    {
        if (pokemon.Under.Count == 0) return new List<CardInstance> { pokemon };
        var cards = pokemon.Under.Select(under => CardInstance.Restore(under.InstanceId, under.DefinitionKey, ownerId)).ToList();
        cards.Add(CardInstance.Restore(pokemon.TopCardId, pokemon.DefinitionKey, ownerId));
        return cards;
    }

    // --- Nested effect lists (FlipCoins branches) ---
    // A nested list cannot pause, so a promotion that a knockout inside one raises is HELD until the outermost nested list has run to its end, then requested
    // like any other: it becomes the pending choice (or, if one is already outstanding, a PromotionRequestFrame behind it), and everything after the effect that
    // held the list waits for it, exactly as after a knockout in a top-level effect. State here is transient: it is empty whenever the engine is at rest or saved.
    private int _nestedDepth;
    private readonly List<string> _heldPromotions = new();

    public bool InNestedEffects => _nestedDepth > 0;
    public void BeginNestedEffects() => _nestedDepth++;

    public void EndNestedEffects(bool completed)
    {
        if (_nestedDepth == 0) throw new InvalidOperationException("EndNestedEffects without a BeginNestedEffects");
        if (--_nestedDepth > 0) return;
        var held = _heldPromotions.ToList();
        _heldPromotions.Clear();
        if (!completed) return;
        foreach (var playerId in held) ReplaceActive(playerId);
    }

    // --- When a replacement is promoted ---

    /// <summary>
    /// An attack is under way: its <see cref="AttackOverFrame"/> is still waiting. Everything the attack does - all of its damage, to the Active Spot and to the Bench - lands
    /// before anyone promotes, so a Benched Pokemon is still on the Bench when "10 damage to each of your opponent's Benched Pokemon" is dealt. Read from the frames, so it
    /// survives a save in the middle of the attack.
    /// </summary>
    private bool AttackUnderWay => State.Continuations.Frames.Concat(State.Continuations.Deferred).Any(f => f is AttackOverFrame);

    private bool NeedsPromotion(PlayerState player) => player.Active == null && player.Bench.Count > 0 && !_end.GameEndDecided(); // a game that is already decided needs no replacement

    /// <summary>The Active Pokemon has left play: its owner promotes now, or once the nested effect list (<see cref="EndNestedEffects"/>) or the attack (<see cref="IPromotions"/>) it happened in is over.</summary>
    private void ReplaceActive(string playerId)
    {
        if (AttackUnderWay) return;
        if (_nestedDepth > 0) { if (!_heldPromotions.Contains(playerId)) _heldPromotions.Add(playerId); return; }
        if (NeedsPromotion(State.Player(playerId))) RequestPromotionChoice(playerId);
    }

    public bool PromoteAfterAttack(string attackingPlayerId)
    {
        foreach (var player in new[] { State.Player(attackingPlayerId), State.OpponentOf(attackingPlayerId) })
            if (NeedsPromotion(player)) RequestPromotionChoice(player.PlayerId);
        return State.PendingChoice != null;
    }

    /// <summary>
    /// A Pokemon is Knocked Out. First, any standing Reaction to that Knockout that asks the player to choose (Electrical Cord) runs, as its own effect frame while the Pokemon is still in play
    /// with its Energy and Tool; the Knockout itself (the Pokemon and its Tool leaving play, the point, the promotion) waits behind it in a frame that remembers the reactions were asked.
    /// </summary>
    internal void HandleKnockout(string playerId, string instanceId, string? killedByInstanceId = null, bool reactionsAsked = false)
    {
        if (!reactionsAsked && State.Player(playerId).AllBoardPokemon().Any(p => p.InstanceId == instanceId))
        {
            var ev = new ReactionEvent(ReactionEvents.KnockedOut, instanceId, killedByInstanceId, 0, KnockedOut: true);
            var asking = Reactions.AskingDue(_contexts.Read(State, playerId, instanceId), ev);
            if (asking.Count > 0)
            {
                foreach (var (list, run) in asking) _work.Defer(new EffectsFrame(list, 0, FollowUp.None, ResolutionSnapshot.Of(run)));
                _work.Defer(new KnockoutFrame(playerId, instanceId, killedByInstanceId, ReactionsAsked: true));
                return;
            }
        }
        RemovePokemonFromBoard(playerId, instanceId, awardPointToOpponent: true, killedByInstanceId);
    }

    /// <summary>
    /// What a Knockout is worth, after the Reactions to it: `knockedOut` for the Pokemon that was Knocked Out (Dusknoir: "your opponent can't get any points for it") and, when an attack's damage did
    /// it, `knockedOutOpponent` for the Pokemon that attacked (Iris: one more point). Both run while the Knocked Out Pokemon is still in play.
    /// </summary>
    private int SettleKnockoutPoints(string playerId, string instanceId, string? killedByInstanceId, out bool toHand)
    {
        var instance = State.Player(playerId).AllBoardPokemon().First(p => p.InstanceId == instanceId);
        int baseWorth = _cardDB.Get(instance.DefinitionKey).InPlayPokemon?.KnockoutPoints ?? _ruleset.Win.PointsPerKnockout;
        var edit = new ReactionEdit();
        var read = _contexts.Read(State, playerId, instanceId);
        Reactions.Fire(read, new ReactionEvent(ReactionEvents.KnockedOut, instanceId, killedByInstanceId, 0, KnockedOut: true, Edit: edit));
        if (killedByInstanceId != null) Reactions.Fire(read, new ReactionEvent(ReactionEvents.KnockedOutOpponent, killedByInstanceId, instanceId, 0, KnockedOut: true, Edit: edit));
        toHand = edit.ToHand;
        int worth = edit.NoPoints ? 0 : Math.Max(0, baseWorth + edit.PointsDelta);
        if (worth != baseWorth) _events.Emit(new KnockoutPointsChanged(PlayerId: playerId, InstanceId: instanceId, Before: baseWorth, After: worth));
        return worth;
    }

    /// <summary>
    /// Promotes a replacement after a knockout. This is an ordinary selection - "exactly 1 of your Bench,
    /// chosen by you" - so it follows the same runtime rule as every other (targeting-schema §7.3): a
    /// PendingChoice is raised only if more than one distinct valid selection exists. With exactly one
    /// Benched Pokemon there is no decision, so it is promoted immediately with no pause.
    /// </summary>
    internal void RequestPromotionChoice(string playerId)
    {
        if (State.PendingChoice != null) { _work.Defer(new PromotionRequestFrame(playerId)); return; } // one choice at a time: this one waits its turn
        var env = new SelectionEnv { State = State, CardDB = _cardDB, ActingPlayerId = playerId, Rng = _rng };
        var spec = TargetSpecs.BenchChoice("self", SelectionModes.Controller, "Choose a new Active Pokemon", ChoicePrompt.Of("prompt.new-active"));
        var candidates = TargetSelector.Evaluate(spec.Query, env);
        var outcome = TargetSelector.Select(spec, candidates, env);

        if (!outcome.IsPending)
        {
            var only = CandidateIds.ToRaw(outcome.Targets!.Targets.Single().Id);
            EmitTargetsSelected(null, "auto", playerId, candidates.Size, new[] { only });
            SwitchActiveFromKnockout(playerId, only);
            return;
        }

        var request = outcome.Request!;
        var pending = new PendingChoice
        {
            ContextId = _choiceIds.NextChoiceContextId(),
            PlayerId = playerId,
            Kind = request.Kind,
            Options = request.Candidates.Candidates.Select(c => CandidateIds.ToRaw(c.Id)).ToList(),
            MinCount = request.EffectiveMin,
            MaxCount = request.EffectiveMax,
            Prompt = request.Prompt ?? "",
            PromptMessage = request.PromptMessage,
            Candidates = request.Candidates.Candidates.ToList(),
            Cardinality = new PlayerChoiceCardinality(request.EffectiveMin, request.EffectiveMax),
            Visibility = request.Visibility,
        };
        _work.Suspend(pending, new PromotionFrame(playerId, pending.ContextId, candidates.Size));
    }

    /// <summary>The answer to a promotion request arrives: that Pokemon becomes Active.</summary>
    internal void OnPromotionAnswered(PromotionFrame p, ChoiceResponse? answer)
    {
        var chosen = (answer ?? throw new InvalidOperationException("A promotion needs its answer")).GetInstanceIds().Single();
        EmitTargetsSelected(p.ContextId, "supplied", p.PlayerId, p.CandidateCount, new[] { chosen });
        SwitchActiveFromKnockout(p.PlayerId, chosen);
    }

    /// <summary>TargetsSelected for engine-raised selections (promotion); effect selections emit theirs from EffectToolkit.</summary>
    internal void EmitTargetsSelected(string? contextId, string resolution, string chooserId, int candidateCount, IEnumerable<string> selectedInstanceIds) =>
        _events.Emit(new TargetsSelected(ContextId: contextId, EffectId: null, Mode: "exactly", Resolution: resolution, Chooser: chooserId, CandidateCount: candidateCount, Selected: CandidatePayload.Of(selectedInstanceIds.Select(id => new Candidate(CandidateIds.Pokemon(id))))));

    public void SwitchActiveFromKnockout(string playerId, string benchInstanceId)
    {
        var player = State.Player(playerId);
        int idx = player.Bench.FindIndex(c => c.InstanceId == benchInstanceId);
        if (idx == -1) throw new InvalidOperationException("SwitchActiveFromKnockout: the chosen Pokemon is not on the Bench (the answer was validated against the offered options)");
        var incoming = player.Bench[idx];
        player.Bench.RemoveAt(idx);
        player.Active = incoming;
        incoming.MovedToActiveOnTurn = State.TurnNumber;
        _events.Emit(new ActivePromoted(PlayerId: playerId, InstanceId: benchInstanceId));
    }
}
