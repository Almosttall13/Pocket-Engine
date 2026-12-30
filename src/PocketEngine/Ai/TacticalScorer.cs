using PocketEngine.Actions;
using PocketEngine.Model;

namespace PocketEngine.Ai;

/// <summary>
/// <see cref="ActionScorer"/> with better habits: Energy goes where it brings an attack closer, Tools are used, the Active Pokemon steps back when another can fight and it cannot (or is about to be
/// Knocked Out), an attack that Knocks Out comes before one that only hits harder, and a question about a Pokemon is answered by who can fight. It reads printed numbers and what a player can see,
/// nothing else: what a card's text does is left to the game itself.
/// </summary>
public sealed class TacticalScorer : ActionScorer
{
    public const int WeaknessBonus = 20;

    public TacticalScorer(CardDatabase db) : base(db) { }

    public override ScoredAction[] Score(GameView view, string playerId, IReadOnlyList<PlayerAction> legal)
    {
        var scored = base.Score(view, playerId, legal);
        var table = new Table(this, view, playerId);
        for (int i = 0; i < scored.Length; i++)
            scored[i] = legal[i] switch
            {
                AttachEnergyAction attach => scored[i] with { Score = 62 + Math.Min(12, table.AttachGain(attach.TargetInstanceId) / 8) },
                AttackAction attack => scored[i] with { Score = 30 + table.AttackValue(attack) },
                RetreatAction retreat when table.RetreatGain(retreat.BenchInstanceId) is > 0 and var gain => new(legal[i], 36 + gain, ActionTier.Other, true),
                PlayTrainerAction { Choice.TargetInstanceId: { } on } tool when IsTool(view.Player(playerId), tool) => new(legal[i], 44 + table.Worth(on), ActionTier.Other, true),
                PlayTrainerAction play => table.Trainer(play, scored[i], legal),
                _ => scored[i],
            };
        return scored;
    }

    public override PlayerAction? Best(GameView view, string playerId, IReadOnlyList<PlayerAction> legal, out ActionTier tier)
    {
        ScoredAction? best = null;
        foreach (var s in Score(view, playerId, legal))
            if (s.InHeuristic && (best == null || s.Score > best.Value.Score)) best = s;
        tier = best?.Tier ?? ActionTier.EndTurn;
        return best?.Action;
    }

    public override double[] ScoreChoices(GameView view, string playerId, IReadOnlyList<SubmitChoiceAction> legal)
    {
        var scores = base.ScoreChoices(view, playerId, legal);
        if (view.PendingChoice is not { Kind: ChoiceKind.Select or ChoiceKind.Instance }) return scores;
        var table = new Table(this, view, playerId);
        for (int i = 0; i < scores.Length; i++)
        {
            double sum = 0; bool known = false;
            foreach (var id in legal[i].Response.GetInstanceIds())
                if (table.PickValue(id) is { } value) { sum += value; known = true; }
            if (known) scores[i] = sum;
        }
        return scores;
    }

    private enum TrainerUse { Any, PushBack, PullUp, MoreDamage, CheaperRetreat, Heal, NewHandForThem, NewHandForMe }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (TrainerUse Use, int Amount)> _uses = new(StringComparer.Ordinal);

    /// <summary>What a Trainer card is for, read once from its first effect.</summary>
    private (TrainerUse Use, int Amount) UseOf(string key, TrainerDefinition trainer) => _uses.GetOrAdd(key, static (_, t) =>
    {
        if (t.Effects.FirstOrDefault() is not { } effect) return (TrainerUse.Any, 0);
        string target = System.Text.Json.JsonSerializer.Serialize(effect.Target);
        bool theirs = target.Contains("pponent", StringComparison.Ordinal);
        return effect.Type switch
        {
            "Switch" when theirs => (effect.Chooser == Chooser.Opponent ? TrainerUse.PushBack : TrainerUse.PullUp, 0),
            "DamageModifier" when effect.Direction == Direction.Outgoing && effect.Amount?.Number is { } more => (TrainerUse.MoreDamage, (int)more),
            "CostModifier" when effect.CostType == CostKind.Retreat => (TrainerUse.CheaperRetreat, 0),
            "Heal" => (TrainerUse.Heal, 0),
            "ShuffleHandIntoDeck" => (theirs ? TrainerUse.NewHandForThem : TrainerUse.NewHandForMe, 0),
            _ => (TrainerUse.Any, 0),
        };
    }, trainer);

    private bool IsTool(PlayerView me, PlayTrainerAction play) =>
        me.Hand.FirstOrDefault(c => c.InstanceId == play.HandCardInstanceId) is { } card && Cards.Get(card.DefinitionKey).Trainer?.Kind == TrainerKind.Tool;

    /// <summary>What one player can see of the fight.</summary>
    private readonly struct Table
    {
        private readonly TacticalScorer _scorer;
        private readonly GameView _view;
        private readonly PlayerView _me, _them;

        public Table(TacticalScorer scorer, GameView view, string playerId)
        { _scorer = scorer; _view = view; _me = view.Player(playerId); _them = view.OpponentOf(playerId); }

        private PokemonDefinition? Printed(CardView mon) => _scorer.Cards.Get(mon.DefinitionKey).InPlayPokemon;
        private int Left(CardView mon) => (Printed(mon)?.Hp ?? 0) - mon.Damage;

        /// <summary>How many more Energy the printed cost needs once `extra` (when named) is attached too.</summary>
        private static int Missing(CardView mon, AttackDefinition attack, EnergyType? extra = null)
        {
            int count = mon.AttachedEnergy.Count + (extra == null ? 0 : 1), missing = 0, colorless = 0, spare = count;
            Span<bool> used = stackalloc bool[count];
            foreach (string type in attack.Cost)
            {
                if (type == "colorless") { colorless++; continue; }
                var wanted = EnergyTypes.Parse(type); int found = -1;
                for (int i = 0; i < count && found < 0; i++) if (!used[i] && (i < mon.AttachedEnergy.Count ? mon.AttachedEnergy[i] : extra!.Value) == wanted) found = i;
                if (found < 0) missing++; else { used[found] = true; spare--; }
            }
            return missing + Math.Max(0, colorless - spare);
        }

        private int Damage(PokemonDefinition from, AttackDefinition attack, CardView? to)
        {
            int damage = attack.Damage ?? 0;
            return damage > 0 && !attack.IgnoresWeakness && to != null && Printed(to)?.Weakness is { } weak && from.Types.Contains(weak) ? damage + WeaknessBonus : damage;
        }

        /// <summary>The most `mon` can do to `to` when it still may be short of `short` Energy.</summary>
        private int BestDamage(CardView mon, CardView? to, int @short)
        {
            int best = 0;
            if (Printed(mon) is { } printed)
                foreach (var attack in printed.Attacks) if (Missing(mon, attack) <= @short) best = Math.Max(best, Damage(printed, attack, to));
            return best;
        }

        /// <summary>The opponent's Active, with the Energy of its next turn, can Knock Out `mon` in the Active Spot.</summary>
        private bool InDanger(CardView mon) => _them.Active is { } threat && BestDamage(threat, mon, 1) >= Left(mon);

        private int Points(CardView mon) => Printed(mon)?.KnockoutPoints ?? 1;

        public double AttachGain(string target)
        {
            if (_me.AllBoardPokemon().FirstOrDefault(p => p.InstanceId == target) is not { } mon || Printed(mon) is not { } printed || _me.NextEnergy is not { } energy) return 0;
            bool active = mon.InstanceId == _me.Active?.InstanceId;
            double before = Promise(mon, printed, null, active), gain = Promise(mon, printed, energy, active) - before;
            // What it may still become counts too: an evolution in the hand, at a discount for the turns it takes.
            foreach (var card in _me.Hand)
                if (_scorer.Cards.Get(card.DefinitionKey).Pokemon is { } next && next.EvolvesFrom is { } from && _scorer.Cards.NamesEvolvedFrom(mon.DefinitionKey).Contains(from))
                    gain = Math.Max(gain, .7 * (Promise(mon, next, energy, active) - Promise(mon, next, null, active)));
            if (active)
            {
                bool nowReady = printed.Attacks.Any(a => Missing(mon, a) == 1 && Missing(mon, a, energy) == 0);
                gain *= nowReady ? 1.6 : InDanger(mon) ? .4 : 1.2;
            }
            return Math.Max(0, gain);
        }

        /// <summary>The best attack's damage, halved for each Energy still missing.</summary>
        private double Promise(CardView mon, PokemonDefinition as_, EnergyType? extra, bool active)
        {
            double best = 0;
            foreach (var attack in as_.Attacks) best = Math.Max(best, Math.Max(15, Damage(as_, attack, active ? _them.Active : null)) * Math.Pow(.5, Missing(mon, attack, extra)));
            return best;
        }

        public double AttackValue(AttackAction action)
        {
            if (_me.Active is not { } from || _scorer.Cards.Get(action.FromCardKey ?? from.DefinitionKey).InPlayPokemon is not { } printed
                || printed.Attacks.FirstOrDefault(a => a.Id == action.AttackId) is not { } attack) return 0;
            int damage = Damage(printed, attack, _them.Active);
            // Of the attacks that Knock Out, the cheapest: it may leave more behind.
            if (_them.Active is { } to && damage >= Left(to) && damage > 0) return 2 + Points(to) - attack.Cost.Count * .05 + damage / 100_000.0;
            return damage / 1000.0;
        }

        /// <summary>Above 0 when it is better to fight with this Benched Pokemon than with the Active one.</summary>
        public double RetreatGain(string bench)
        {
            if (_me.Active is not { } from || _them.Active is not { } to || _me.Bench.FirstOrDefault(p => p.InstanceId == bench) is not { } mon) return 0;
            int now = BestDamage(from, to, 0), then = BestDamage(mon, to, 0);
            bool nowKo = now >= Left(to) && now > 0, thenKo = then >= Left(to) && then > 0;
            if (then == 0) return 0;
            if (thenKo && !nowKo) return 3 + then / 1000.0;
            if (nowKo) return 0;
            if (now == 0) return 2 + then / 1000.0;
            // The one in front falls next turn, and another hits as hard and does not.
            return InDanger(from) && !InDanger(mon) && then >= now * .8 ? 1 + then / 1000.0 : 0;
        }

        /// <summary>A Trainer card is held while what it does would be wasted: a swap that brings no Knock Out, more damage that does not make one, a cheaper retreat nobody wants, healing nobody needs.</summary>
        public ScoredAction Trainer(PlayTrainerAction play, ScoredAction usual, IReadOnlyList<PlayerAction> legal)
        {
            if (_me.Hand.FirstOrDefault(c => c.InstanceId == play.HandCardInstanceId) is not { } card || _scorer.Cards.Get(card.DefinitionKey).Trainer is not { } trainer) return usual;
            ScoredAction Hold() => usual with { Score = (int)ActionTier.Other, Tier = ActionTier.Other, InHeuristic = false };
            var (from, to) = (_me.Active, _them.Active);
            int now = from != null && to != null ? BestDamage(from, to, 0) : 0;
            bool kos = now > 0 && now >= Left(to!);
            var view = this;
            var (use, amount) = _scorer.UseOf(card.DefinitionKey, trainer);
            return use switch
            {
                // The opponent picks who comes up: worth it to push back a loaded attacker one cannot Knock Out.
                TrainerUse.PushBack => kos || to == null || to.AttachedEnergy.Count == 0 ? Hold() : usual,
                TrainerUse.PullUp => !kos && from != null && _them.Bench.Any(b => view.BestDamage(from, b, 0) is > 0 and var hit && hit >= view.Left(b)) ? usual with { Score = 61 } : Hold(),
                TrainerUse.MoreDamage => now > 0 && !kos && now + amount >= Left(to!) ? usual with { Score = 61 } : Hold(),
                TrainerUse.CheaperRetreat => !legal.Any(a => a is RetreatAction) && _me.Bench.Any(b => view.RetreatGain(b.InstanceId) > 0) ? usual : Hold(),
                TrainerUse.Heal => _me.AllBoardPokemon().Any(p => p.Damage >= 30) ? usual : Hold(),
                TrainerUse.NewHandForThem => _them.HandCount > 3 ? usual : Hold(),
                TrainerUse.NewHandForMe => _them.HandCount >= _me.Hand.Count ? usual : Hold(),
                _ => usual,
            };
        }

        /// <summary>How much a Pokemon of one's own matters in the fight, 0 to about 4.</summary>
        public double Worth(string id)
        {
            if (_me.AllBoardPokemon().FirstOrDefault(p => p.InstanceId == id) is not { } mon) return 0;
            return Math.Min(2, BestDamage(mon, null, 1) / 100.0) + (mon.InstanceId == _me.Active?.InstanceId ? InDanger(mon) ? .3 : 1 : 0) + .2 * mon.AttachedEnergy.Count;
        }

        /// <summary>The value of answering a question with this Pokemon; null for anything that is not in play.</summary>
        public double? PickValue(string id)
        {
            if (_me.AllBoardPokemon().FirstOrDefault(p => p.InstanceId == id) is { } mine)
            {
                if (_me.Active != null) return Worth(id);
                // Who goes up: one that Knocks Out, then one that can fight, then one that costs little when it falls.
                int damage = BestDamage(mine, _them.Active, 0), soon = BestDamage(mine, _them.Active, 1);
                bool falls = InDanger(mine);
                return (_them.Active is { } to && soon >= Left(to) && soon > 0 ? 100 : 0) + damage * .6 + soon * .4 + (falls ? -30 * Points(mine) : 0) + Left(mine) * .1;
            }
            if (_them.AllBoardPokemon().FirstOrDefault(p => p.InstanceId == id) is { } theirs)
            {
                int hit = _me.Active is { } from ? BestDamage(from, theirs, 0) : 0;
                return (hit > 0 && hit >= Left(theirs) ? 100 * Points(theirs) : 0) + 20 * theirs.AttachedEnergy.Count + 10 * theirs.Under.Count - Left(theirs) * .3;
            }
            return null;
        }
    }
}

/// <summary>A rule-based player with the habits of <see cref="TacticalScorer"/>: what the search player can imagine both sides to be in its playouts, and a cheap way to measure those habits.</summary>
public sealed class TacticalAgent : IAgent
{
    private readonly TacticalScorer _scorer;
    private readonly HeuristicAgent _opening;

    public string PlayerId { get; }

    public TacticalAgent(string playerId, CardDatabase cards, Util.IRandomProvider rng) { PlayerId = playerId; _scorer = new(cards); _opening = new(playerId, cards, rng); }

    public SetupPlacementAction DecideSetup(GameView view) => _opening.DecideSetup(view);

    public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal)
    {
        var scores = _scorer.ScoreChoices(view, PlayerId, legal);
        double top = scores.Max();
        return _opening.DecidePendingChoice(view, legal.Where((_, i) => scores[i] == top).ToList());
    }

    public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        var best = _scorer.Best(view, PlayerId, legal, out var tier);
        return best == null ? null : ActionScorer.Aimed(view, PlayerId, best, tier);
    }
}
