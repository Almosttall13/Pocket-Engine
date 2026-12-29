using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Ai;

/// <summary>
/// How an action ranks in the heuristic's priority list, best first. The numbers are the scores: a tier is worth its number, and an attack adds its printed damage over a thousand so that
/// the harder-hitting attack ranks higher within the tier. `Other` and below are not in the list: the heuristic never plays them.
/// </summary>
public enum ActionTier
{
    /// <summary>Play a Basic Pokemon from the hand to the Bench.</summary>
    PlayBasic = 100,
    /// <summary>Evolve a Pokemon.</summary>
    Evolve = 90,
    /// <summary>Use a once-each-turn Ability (one with no usage limit may be a cost, so it is not in the list).</summary>
    OnceEachTurnAbility = 80,
    /// <summary>Attach this turn's Energy.</summary>
    AttachEnergy = 70,
    /// <summary>Play a Supporter.</summary>
    Supporter = 60,
    /// <summary>Play a Potion while the Active Pokemon is hurt.</summary>
    PotionOnHurtActive = 50,
    /// <summary>Play any other Item (a Potion with an unhurt Active counts here).</summary>
    Item = 40,
    /// <summary>Attack (the harder-hitting first).</summary>
    Attack = 30,
    /// <summary>Use a once-each-turn Ability that ends the turn (Giratina ex): worth more than ending it with nothing, and less than an attack or anything that can still be done first.</summary>
    TurnEndingAbility = 20,
    /// <summary>End the turn: what the heuristic does when nothing above is available.</summary>
    EndTurn = 10,
    /// <summary>Everything the heuristic ignores: retreating, Abilities with no usage limit, Tools, Stadiums, a Fossil.</summary>
    Other = 5,
}

/// <param name="Score">Higher is better. See <see cref="ActionTier"/>.</param>
/// <param name="InHeuristic">Whether the heuristic's priority list contains this kind of action (the end of the turn is the heuristic's fallback, not a pick: false).</param>
public readonly record struct ScoredAction(PlayerAction Action, double Score, ActionTier Tier, bool InHeuristic);

/// <summary>
/// The heuristic's preferences as numbers, for anything that wants to rank actions: <see cref="HeuristicAgent"/> plays the best-scoring action it lists, and a search can use the scores as priors
/// and to answer questions in its rollouts. It holds no game-rule logic and no state: it ranks what it is handed (the legal actions) from what a player can see, and is safe to share between threads.
/// </summary>
public class ActionScorer
{
    private readonly CardDatabase _db;
    protected CardDatabase Cards => _db;

    public ActionScorer(CardDatabase db) => _db = db;

    /// <summary>Scores each legal action for `playerId`, in the order given.</summary>
    public virtual ScoredAction[] Score(GameView view, string playerId, IReadOnlyList<PlayerAction> legal)
    {
        var player = view.Player(playerId);
        var result = new ScoredAction[legal.Count];
        for (int i = 0; i < legal.Count; i++) result[i] = ScoreOne(player, legal[i]);
        return result;
    }

    /// <summary>
    /// The action the heuristic would play: the best-scoring one in its list, the first of equals in the order given; null when none of the legal actions is in the list (it ends the turn).
    /// `tier` is the tier of the action returned.
    /// </summary>
    public virtual PlayerAction? Best(GameView view, string playerId, IReadOnlyList<PlayerAction> legal, out ActionTier tier)
    {
        var player = view.Player(playerId);
        PlayerAction? best = null; double bestScore = double.NegativeInfinity; tier = ActionTier.EndTurn;
        foreach (var action in legal)
        {
            var s = ScoreOne(player, action);
            if (s.InHeuristic && s.Score > bestScore) { best = action; bestScore = s.Score; tier = s.Tier; }
        }
        return best;
    }

    /// <summary>
    /// <see cref="Best"/> for a list that may hold actions the engine would refuse: hands them to `play`, best first (the first of equals first), until it says one was played. Returns false when none was.
    /// A Potion for the hurt Active is aimed at it, as <see cref="HeuristicAgent"/> aims it.
    /// </summary>
    internal bool PlayBest(GameView view, string playerId, IReadOnlyList<PlayerAction> candidates, Func<PlayerAction, bool> play)
    {
        var scored = Score(view, playerId, candidates);
        while (true)
        {
            int best = -1;
            for (int i = 0; i < scored.Length; i++)
                if (scored[i].InHeuristic && (best < 0 || scored[i].Score > scored[best].Score)) best = i;
            if (best < 0) return false;
            if (play(Aimed(view, playerId, scored[best].Action, scored[best].Tier))) return true;
            scored[best] = scored[best] with { InHeuristic = false };
        }
    }

    /// <summary>A Potion played because the Active is hurt is aimed at it.</summary>
    internal static PlayerAction Aimed(GameView view, string playerId, PlayerAction action, ActionTier tier) =>
        tier == ActionTier.PotionOnHurtActive && action is PlayTrainerAction potion && view.Player(playerId).Active is { } active
            ? potion with { Choice = new ChoiceData { TargetInstanceId = active.InstanceId } } : action;

    private ScoredAction ScoreOne(PlayerView player, PlayerAction action)
    {
        switch (action)
        {
            case PlayBasicPokemonAction:
                return Listed(action, ActionTier.PlayBasic);
            case EvolvePokemonAction:
                return Listed(action, ActionTier.Evolve);
            case UseAbilityAction ability:
                return player.AllBoardPokemon().FirstOrDefault(p => p.InstanceId == ability.SourceInstanceId) is { } holder
                       && _db.Get(holder.DefinitionKey).InPlayPokemon?.Abilities.FirstOrDefault(x => x.Id == ability.AbilityId) is { Usage: AbilityUsage.OnceEachTurn } used
                    ? Listed(action, _db.Registries.Effects.EndsTurn(used.Effects) ? ActionTier.TurnEndingAbility : ActionTier.OnceEachTurnAbility) : Unlisted(action);
            case AttachEnergyAction:
                return Listed(action, ActionTier.AttachEnergy);
            case PlayTrainerAction trainer:
            {
                var def = _db.Get(player.Hand.First(c => c.InstanceId == trainer.HandCardInstanceId).DefinitionKey);
                string kind = def.Trainer?.Kind.Wire() ?? "";
                if (kind == "supporter") return Listed(action, ActionTier.Supporter);
                if (def.Name == "Potion" && player.Active?.Damage > 0) return Listed(action, ActionTier.PotionOnHurtActive);
                if (kind == "item") return Listed(action, ActionTier.Item);
                return Unlisted(action);
            }
            case AttackAction attack when player.Active != null:
            {
                int damage = _db.Get(attack.FromCardKey ?? player.Active.DefinitionKey).InPlayPokemon!.Attacks.First(def => def.Id == attack.AttackId).Damage ?? 0;
                return new ScoredAction(action, (int)ActionTier.Attack + damage / 1000.0, ActionTier.Attack, true);
            }
            case EndTurnAction:
                return new ScoredAction(action, (int)ActionTier.EndTurn, ActionTier.EndTurn, false);
            default:
                return Unlisted(action);
        }
    }

    // ---- Pending choices ----

    /// <summary>
    /// How good each answer to the pending choice is, where there is a clear way to tell, in the order given; all equal (0) where there is not. The rules are few and about what is visible:
    /// a promotion (the chooser has no Active) prefers the Pokemon with the most Energy, then the most HP left; an opponent's Pokemon picked as a target prefers the weakest; "yes" to an offer; the hardest-hitting attack
    /// of a copied-attack choice. Any other choice (which card to discard, how to divide Energy, which of my own Pokemon to heal) says nothing here, and the caller treats the answers as equal.
    /// </summary>
    public virtual double[] ScoreChoices(GameView view, string playerId, IReadOnlyList<SubmitChoiceAction> legal)
    {
        var scores = new double[legal.Count];
        var pending = view.PendingChoice;
        if (pending == null || legal.Count < 2) return scores;
        var me = view.Player(playerId);
        for (int i = 0; i < legal.Count; i++)
        {
            var response = legal[i].Response;
            switch (pending.Kind)
            {
                case ChoiceKind.Confirm:
                    scores[i] = response.GetInstanceIds().FirstOrDefault() == RulesEngine.ConfirmYes ? 1 : 0;
                    break;
                case ChoiceKind.Attack:
                    scores[i] = AttackOptionDamage(view, response.GetInstanceIds().FirstOrDefault());
                    break;
                case ChoiceKind.Select or ChoiceKind.Instance:
                    foreach (var id in response.GetInstanceIds())
                        scores[i] += PokemonValue(view, me, id);
                    break;
            }
        }
        return scores;
    }

    /// <summary>The value of picking this Pokemon, from the chooser's side: a stand-in for a new Active if there is none to fight with, the weakest of the opponent's as a target, nothing for the rest.</summary>
    private double PokemonValue(GameView view, PlayerView me, string instanceId)
    {
        var card = view.Players.Values.Select(p => p.AllBoardPokemon().FirstOrDefault(c => c.InstanceId == instanceId)).FirstOrDefault(c => c != null);
        if (card == null) return 0;
        int hp = (_db.Get(card.DefinitionKey).InPlayPokemon?.Hp ?? 0) - card.Damage;
        if (card.OwnerId != me.PlayerId) return -hp;                       // an opposing Pokemon chosen as a target: the weakest first
        if (me.Active == null) return card.AttachedEnergy.Count * 1000 + hp; // a replacement for the Active Spot: the one that can fight
        return 0;
    }

    private double AttackOptionDamage(GameView view, string? option)
    {
        if (option == null) return 0;
        string? cardKey = null; string attackId = option;
        int bar = option.IndexOf('|');
        if (bar >= 0) { cardKey = option[..bar]; attackId = option[(bar + 1)..]; }
        double best = 0;
        var keys = cardKey != null ? new[] { cardKey } : view.Players.Values.SelectMany(p => p.AllBoardPokemon()).Select(c => c.DefinitionKey).Distinct();
        foreach (var key in keys)
            if (_db.Get(key).InPlayPokemon?.Attacks.FirstOrDefault(a => a.Id == attackId)?.Damage is { } d) best = Math.Max(best, d);
        return best;
    }

    // ---- Priors ----

    /// <summary>
    /// The scores as a probability for each legal action (a softmax of the scores over `temperature`, in the order given): what a search takes as its first guess of which action is best.
    /// Actions are scored by tier (<see cref="ActionTier"/>); the answers to a pending choice by <see cref="ScoreChoices"/>, stretched to the same 0-100 scale so that one temperature serves both (equal answers get equal priors).
    /// A higher temperature flattens the distribution; every action keeps some probability.
    /// </summary>
    public double[] Priors(GameView view, string playerId, IReadOnlyList<PlayerAction> legal, double temperature)
    {
        var scores = new double[legal.Count];
        if (legal.Count > 0 && legal[0] is SubmitChoiceAction)
        {
            var raw = ScoreChoices(view, playerId, legal.Cast<SubmitChoiceAction>().ToList());
            double lo = raw.Min(), hi = raw.Max();
            if (hi > lo) for (int i = 0; i < raw.Length; i++) scores[i] = 100 * (raw[i] - lo) / (hi - lo);
        }
        else
        {
            var scored = Score(view, playerId, legal);
            for (int i = 0; i < scored.Length; i++) scores[i] = scored[i].Score;
        }
        double max = scores.Length == 0 ? 0 : scores.Max(), sum = 0;
        var p = new double[scores.Length];
        for (int i = 0; i < p.Length; i++) { p[i] = Math.Exp((scores[i] - max) / temperature); sum += p[i]; }
        for (int i = 0; i < p.Length; i++) p[i] /= sum;
        return p;
    }

    private static ScoredAction Listed(PlayerAction a, ActionTier tier) => new(a, (int)tier, tier, true);
    private static ScoredAction Unlisted(PlayerAction a) => new(a, (int)ActionTier.Other, ActionTier.Other, false);
}
