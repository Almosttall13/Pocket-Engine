using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>
/// IActionGenerator: "what's legal right now". It does not know a single rule. It ENUMERATES candidates - every hand card to play, every board Pokemon to evolve
/// or attach to, every attack, ability and bench slot - and keeps the ones the engine's own admission (<c>RulesEngine.Admit</c>, handed in as `admit`) accepts. So what
/// is offered cannot drift from what <c>PerformAction</c> allows: they are the same calls. What the enumeration itself decides is only which actions are worth
/// naming (it does not list choice-bearing variants, nor every Energy payment of a retreat: one canonical payment). The test that the candidates are a superset of
/// everything admissible - nothing legal is missing - is the other half of the parity sweep.
/// </summary>
internal sealed class ActionGenerator : IActionGenerator
{
    private readonly IGameStateSource _game;
    private readonly Ruleset _ruleset;
    private readonly CardDatabase _cardDB;
    private readonly Legality _legality;
    private readonly Func<PlayerAction, Refusal?> _admit;

    public ActionGenerator(IGameStateSource game, Ruleset ruleset, CardDatabase cardDB, Legality legality, Func<PlayerAction, Refusal?> admit)
    {
        _game = game;
        _ruleset = ruleset;
        _cardDB = cardDB;
        _legality = legality;
        _admit = admit;
    }

    /// <summary>Every action worth naming for `playerId` in the current game, before admission. Order matters to agents that take the first of a kind: it is the order of the hand and the board.</summary>
    internal IEnumerable<PlayerAction> Candidates(string playerId)
    {
        var state = _game.State;
        var player = state.Player(playerId);

        // A Pokemon going onto the Bench is named once for each empty slot, so a player can pick where it goes; into the empty Active Spot it has nowhere to choose.
        var freeSlots = player.Active == null ? null : player.Bench.FreeSlots(_ruleset.Board.BenchSize).ToList();
        foreach (var card in player.Hand)
        {
            if (freeSlots == null) yield return new PlayBasicPokemonAction(playerId, card.InstanceId);
            else if (_cardDB.Get(card.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic)
                foreach (int slot in freeSlots) yield return new PlayBasicPokemonAction(playerId, card.InstanceId, slot);
        }

        // Only a card that names this Pokemon as its pre-evolution can ever be admitted (AdmitEvolvePokemon's last check), and nearly every pair of a hand and a board fails it: leaving the
        // rest out saves refusing ~10 candidates a decision, each of which builds a context and a refusal message.
        foreach (var boardCard in player.AllBoardPokemon())
        {
            var boardNames = _cardDB.NamesEvolvedFrom(boardCard.DefinitionKey).ToList(); // more than one for a Pokemon that evolves as another does (Eevee ex)
            foreach (var handCard in player.Hand)
                if (_cardDB.Get(handCard.DefinitionKey).Pokemon?.EvolvesFrom is { } from && boardNames.Contains(from))
                    yield return new EvolvePokemonAction(playerId, boardCard.InstanceId, handCard.InstanceId);
        }

        foreach (var boardCard in player.AllBoardPokemon()) yield return new AttachEnergyAction(playerId, boardCard.InstanceId);

        foreach (var card in player.Hand)
        {
            var trainer = _cardDB.Get(card.DefinitionKey).Trainer;
            if (trainer?.Kind == TrainerKind.Tool)
            {
                foreach (var target in player.AllBoardPokemon())
                    yield return new PlayTrainerAction(playerId, card.InstanceId, new ChoiceData { TargetInstanceId = target.InstanceId });
            }
            else if (trainer?.PlayAsPokemon != null && freeSlots != null)
            {
                foreach (int slot in freeSlots) yield return new PlayTrainerAction(playerId, card.InstanceId, BenchSlot: slot);
            }
            else yield return new PlayTrainerAction(playerId, card.InstanceId);
        }

        foreach (var boardCard in player.AllBoardPokemon())
            foreach (var ability in _cardDB.Get(boardCard.DefinitionKey).InPlayPokemon?.Abilities ?? new())
                yield return new UseAbilityAction(playerId, boardCard.InstanceId, ability.Id);

        if (state.StadiumInPlay is { } stadium && _cardDB.Get(stadium.DefinitionKey).Trainer?.Ability is { } stadiumAbility)
            yield return new UseAbilityAction(playerId, stadium.InstanceId, stadiumAbility.Id);

        if (player.Active != null)
        {
            var retreatRead = _legality.Read(state, playerId, player.Active.InstanceId);
            int cost = _legality.EffectiveRetreatCost(retreatRead, player.Active);
            // One canonical valid payment - Energy is fungible for retreat cost, so this is as good as any (null: the Pokemon cannot pay, so there is nothing to name).
            if (EnergyAccounting.CanonicalPayment(retreatRead, player.Active, cost) is { } discard)
                foreach (var benchCard in player.Bench) yield return new RetreatAction(playerId, benchCard.InstanceId, discard);

            foreach (var usable in _legality.UsableAttacks(state, player.Active)) yield return new AttackAction(playerId, usable.Attack.Id, null, usable.Granted ? usable.CardKey : null);
        }

        yield return new EndTurnAction(playerId);
    }

    // Does not enumerate SetupPlacementAction (see IActionGenerator's doc comment) or choice-bearing variants of an action (e.g. Search's "which cards" or Switch's
    // "which bench Pokemon") - those resolve via ChoiceData's existing headless-default fallback in the effect primitives.
    public IReadOnlyList<PlayerAction> GenerateLegalActions(string playerId)
    {
        var state = _game.State;
        var actions = new List<PlayerAction>();
        if (state.Status != GameStatus.InProgress) return actions;

        if (state.PendingChoice != null)
        {
            if (state.PendingChoice.PlayerId != playerId) return actions; // someone else must act first
            return GenerateChoiceResponses(state.PendingChoice, playerId).Where(a => _admit(a) == null).ToList();
        }
        if (state.ActivePlayerId != playerId || state.Phase != TurnPhase.Action) return actions;

        return Candidates(playerId).Where(a => _admit(a) == null).ToList();
    }

    /// <summary>
    /// Enumerates legal SubmitChoiceActions for an outstanding PendingChoice.
    /// For a single-pick choice (MaxCount == 1, the common case - promotion,
    /// forced switch, "choose one of your own Pokemon"), one action per
    /// option. For a multi-pick choice (Search's "up to N cards"), full
    /// combinatorial enumeration isn't worth it for this milestone: one
    /// action per single-item pick, plus one canonical "take the maximum
    /// allowed, preferring the first options" action - the same "one
    /// canonical valid combination" precedent already used for RetreatAction's
    /// energy-discard set above. A caller wanting fine-grained multi-select
    /// control can always construct a ChoiceResponse directly.
    /// </summary>
    internal static List<PlayerAction> GenerateChoiceResponses(PendingChoice pending, string playerId)
    {
        var actions = new List<PlayerAction>();
        if (pending.Kind == "energyType")
        {
            actions.AddRange(pending.Options.Select(o => (PlayerAction)new SubmitChoiceAction(playerId, ChoiceResponse.ForEnergyType(pending.ContextId, o))));
            return actions;
        }

        if (pending.Kind == "order")
        {
            // Full permutation enumeration is factorial and not worth it here - offer the
            // as-given order and its reverse as two representative legal answers. A caller
            // wanting a specific arrangement always constructs a ChoiceResponse directly.
            actions.Add(new SubmitChoiceAction(playerId, ChoiceResponse.ForInstances(pending.ContextId, pending.Options)));
            if (pending.Options.Count > 1)
                actions.Add(new SubmitChoiceAction(playerId, ChoiceResponse.ForInstances(pending.ContextId, pending.Options.Reverse().ToList())));
            return actions;
        }

        if (pending.Kind == "select") return GenerateSelectResponses(pending, playerId);
        if (pending.Kind == "distribute") return GenerateDistributeResponses(pending, playerId);

        if (pending.MaxCount <= 1)
        {
            actions.AddRange(pending.Options.Select(o => (PlayerAction)new SubmitChoiceAction(playerId, ChoiceResponse.ForInstance(pending.ContextId, o))));
            return actions;
        }

        foreach (var option in pending.Options)
            actions.Add(new SubmitChoiceAction(playerId, ChoiceResponse.ForInstance(pending.ContextId, option)));
        var canonical = pending.Options.Take(pending.MaxCount).ToList();
        if (canonical.Count > 1) actions.Add(new SubmitChoiceAction(playerId, ChoiceResponse.ForInstances(pending.ContextId, canonical)));
        return actions;
    }

    /// <summary>
    /// Legal answers to a "select" choice, canonical rather than exhaustive (the same precedent as the retreat
    /// Energy set): one single-unit pick per candidate when the bounds allow it, the empty selection when the
    /// minimum is 0, and the minimal and maximal "first units in candidate order" selections. A caller wanting
    /// a specific selection constructs a ChoiceResponse directly.
    /// </summary>
    private static List<PlayerAction> GenerateSelectResponses(PendingChoice pending, string playerId)
    {
        var offered = new List<PlayerAction>();
        var seen = new HashSet<string>();
        void Offer(IReadOnlyList<Candidate> picks)
        {
            if (!seen.Add(string.Join("|", picks))) return;
            offered.Add(new SubmitChoiceAction(playerId, ChoiceResponse.ForSelected(pending.ContextId, picks)));
        }

        if (pending.MinCount == 0) Offer(Array.Empty<Candidate>());
        if (pending.MinCount <= 1 && pending.MaxCount >= 1)
            foreach (var c in pending.Candidates) Offer(new[] { new Candidate(c.Id) });
        foreach (var size in new[] { pending.MinCount, pending.MaxCount }.Distinct().Where(sz => sz >= 1))
            Offer(FirstUnits(pending.Candidates, size));
        return offered;
    }

    private static List<Candidate> FirstUnits(IReadOnlyList<Candidate> candidates, int units)
    {
        var picks = new List<Candidate>();
        foreach (var c in candidates)
        {
            if (units <= 0) break;
            int take = Math.Min(c.Count, units);
            picks.Add(new Candidate(c.Id, take));
            units -= take;
        }
        return picks;
    }

    /// <summary>One canonical allocation: fill candidates in order up to their capacity until the total is spent (plus "spend nothing" when the total need not be exact).</summary>
    private static List<PlayerAction> GenerateDistributeResponses(PendingChoice pending, string playerId)
    {
        var offered = new List<PlayerAction>();
        if (pending.Cardinality is not DistributeCardinality d) return offered;
        int remaining = d.Total;
        var allocation = new List<Candidate>();
        var typesUsed = new HashSet<string>();
        foreach (var c in pending.Candidates)
        {
            if (d.DistinctTypes && CandidateIds.TryEnergyAssign(c.Id, out _, out var assignType) && !typesUsed.Add(assignType)) continue; // one Pokemon per type
            int give = Math.Min(remaining, Multisets.Capacity(c, d));
            if (give <= 0) continue;
            allocation.Add(new Candidate(c.Id, give));
            remaining -= give;
        }
        offered.Add(new SubmitChoiceAction(playerId, ChoiceResponse.ForAllocations(pending.ContextId, allocation)));
        if (!d.Exact) offered.Add(new SubmitChoiceAction(playerId, ChoiceResponse.ForAllocations(pending.ContextId, Array.Empty<Candidate>())));
        return offered;
    }
}
