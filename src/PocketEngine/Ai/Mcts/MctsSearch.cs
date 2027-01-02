using System.Diagnostics;
using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Ai.Mcts;

/// <summary>What one search found at the root: an action, how often it was tried, and how well it did for the searching player (0..1).</summary>
/// <param name="Prior">With a prior: the probability the prior gave this action at the root (as the first tree saw it); 0 without one.</param>
public sealed record MctsRootStat(PlayerAction Action, int Visits, double MeanValue, double Prior = 0);

/// <summary>What a decision cost and found (<see cref="MctsAgent.LastSearch"/>). `States` is how many different positions the trees held; `Merges` how often two routes met at one position.</summary>
/// <remarks>`Stats` says how the iterations were spent and how the search went (see <see cref="MctsSearchStats"/>).</remarks>
public sealed record MctsSearchReport(int Iterations, int Failed, TimeSpan Elapsed, IReadOnlyList<MctsRootStat> Root, PlayerAction Chosen, int States = 0, int Merges = 0, MctsSearchStats? Stats = null);

/// <summary>
/// ONE search over ONE determinized game: UCT over a TRANSPOSITION TABLE. A position is a node, found by its <see cref="StateFingerprint"/>, and an action is an edge out of it; so the many orders in which a
/// turn's independent moves can be played (attach, then play a Basic, then evolve - or any other order of the same three) arrive at one node and share what has been learned, instead of each order
/// being a branch of its own that is searched from nothing. The table is exact: it merges only positions the save format cannot tell apart (apart from the order of the Bench, the discard pile and the hand, and which Bench slot a Pokemon is in while no reaction waits on one).
///
/// Chance is dealt with by never replaying it: every iteration plays from the root on a fresh copy of the game with its OWN dice, so a coin flip lands differently each time and the outcomes - different
/// positions, different nodes - each build up their own statistics. An action is matched by what it says (its wire form), never by reference.
///
/// Values live on the edges, for the player who chose the action (0..1, a draw 0.5), so each position maximises for whoever is to move there - the opponent included - which is what makes a two-player
/// game minimax-like. Not thread-safe; give each thread its own search (the sampled game it starts from is its own).
/// </summary>
internal sealed partial class MctsSearch
{
    private sealed class Edge
    {
        public required string Key { get; init; }
        public required PlayerAction Action { get; init; }
        /// <summary>Who chose the action: the value below is theirs.</summary>
        public required string Chooser { get; init; }
        public int Visits;
        public double Value;
    }

    private sealed class Position
    {
        public Dictionary<string, Edge> Edges { get; } = new();
        /// <summary>The (position, action) pairs this position has been reached by: more than one means two routes met here.</summary>
        public HashSet<(ulong From, string Action)> Via { get; } = new();
        /// <summary>The prior of each legal action (by key), worked out the first time the position is visited; only with a prior.</summary>
        public Dictionary<string, double>? Priors;
    }

    /// <summary>A guard against a position that does not change under an action (there should be none: the turn counter moves on): the tree part of an iteration is at most this long.</summary>
    private const int MaxTreeDepth = 200;

    private readonly IReadOnlyList<RulesEngine> _origins;
    private int _next;
    private readonly string _root;
    private readonly MctsOptions _options;
    private readonly CardDatabase _db;
    private readonly OperationMetrics? _metrics;
    private readonly Rng _rng;
    private readonly Dictionary<ulong, Position> _table = new();
    private readonly ulong _rootKey;
    private readonly ActionScorer _priorScorer, _rolloutScorer;

    internal TreeStats Stats { get; } = new();
    private IterationStats _it;

    public int Iterations { get; private set; }
    public int Failed { get; private set; }
    /// <summary>How many different positions the search has seen inside its tree.</summary>
    public int States => _table.Count;
    /// <summary>How many times a position was reached by a route it had not been reached by before, while it already had another: orders of the same moves that the table brought together.</summary>
    public int Merges { get; private set; }

    /// <param name="sampledGames">The guesses at the hidden cards this tree plays on, in turn. With more than one (<see cref="MctsOptions.SharedTrees"/>) a position is what the searching player knows of it.</param>
    public MctsSearch(IReadOnlyList<RulesEngine> sampledGames, string rootPlayer, MctsOptions options, CardDatabase db, long seed, OperationMetrics? metrics = null)
    {
        _metrics = metrics;
        _origins = sampledGames; _root = rootPlayer; _options = options; _db = db; _rng = new Rng(seed);
        _priorScorer = options.Prior is PriorKind.Tactical or PriorKind.Effects ? new TacticalScorer(db, options.Prior == PriorKind.Effects) : new ActionScorer(db);
        _rolloutScorer = options.Rollout is RolloutPolicy.Tactical or RolloutPolicy.Effects ? new TacticalScorer(db, options.Rollout == RolloutPolicy.Effects) : _priorScorer.GetType() == typeof(ActionScorer) ? _priorScorer : new ActionScorer(db);
        _rootKey = Fingerprint(sampledGames[0].State);
        _table[_rootKey] = new Position();
    }

    /// <summary>The root's actions with their counts, keyed by <see cref="Key"/>.</summary>
    public IEnumerable<(string Key, PlayerAction Action, int Visits, double Value)> RootStats() => _table[_rootKey].Edges.Values.Select(e => (e.Key, e.Action, e.Visits, e.Value));

    /// <summary>The prior of each of the root's legal actions by key (null without a prior, or before the first iteration).</summary>
    public IReadOnlyDictionary<string, double>? RootPriors() => _table[_rootKey].Priors;

    private ulong Fingerprint(GameState state) => _options.SharedTrees > 0 ? StateFingerprint.Of(state, _root) : StateFingerprint.Of(state);

    private RulesEngine NextGame() => _origins[_next++ % _origins.Count].ForkWith(null, new Rng(_rng.IntRange(int.MaxValue)));

    public static string Key(PlayerAction action) => ActionJson.Serialize(action);

    public void Run(int iterations, TimeSpan? budget, SearchControl control = default, int threads = 1)
    {
        if (_options.RoundSize > 1) { RunRounds(iterations, budget, control, threads); return; }
        var clock = budget == null ? null : System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < iterations && (clock == null || clock.Elapsed < budget); i++)
        {
            using var timing = _metrics?.Measure("agent.mcts_iteration") ?? default;
            control.Check();
            try { Iterate(control); Iterations++; Stats.Add(_it); }
            // A simulated game the engine refused to play on is a bug somewhere (it is the real rules, played from a sampled position): it is counted and shown in the report, not hidden,
            // and the search carries on with the other iterations.
            catch (Exception e) when (e is RuleViolation or EngineFault or InvalidOperationException) { Failed++; }
        }
    }

    private static string Actor(GameState s) => s.PendingChoice?.PlayerId ?? s.ActivePlayerId!;

    /// <summary>
    /// What `who` may do now: the answers to a pending choice, or the actions of their turn. A Pokemon going onto the Bench is searched in one slot only, the first
    /// free one: the engine names every empty slot so a player can pick, but which slot it is changes nothing a search can weigh, and searching each would split
    /// the same move into as many branches as there are empty slots.
    /// </summary>
    private static IReadOnlyList<PlayerAction> Legal(RulesEngine game, string who, bool wideChoices = false)
    {
        var all = game.GenerateLegalActions(who);
        if (game.State.PendingChoice == null) return FirstBenchSlotOnly(all);
        var answers = all.OfType<SubmitChoiceAction>().Cast<PlayerAction>().ToList();
        return wideChoices ? ChoiceAnswers.Widen(game.State, answers) : answers;
    }

    /// <summary>`legal` with each Bench placement (a Basic played, a Trainer played as a Pokemon) kept in the first slot offered for it only.</summary>
    internal static IReadOnlyList<PlayerAction> FirstBenchSlotOnly(IReadOnlyList<PlayerAction> legal)
    {
        HashSet<string>? placed = null;
        List<PlayerAction>? kept = null;
        for (int i = 0; i < legal.Count; i++)
        {
            string? card = legal[i] switch
            {
                PlayBasicPokemonAction { BenchSlot: not null } play => play.InstanceId,
                PlayTrainerAction { BenchSlot: not null } play => play.HandCardInstanceId,
                _ => null,
            };
            if (card != null && !(placed ??= new()).Add(card))
            {
                kept ??= legal.Take(i).ToList();
                continue;
            }
            kept?.Add(legal[i]);
        }
        return kept ?? legal;
    }

    private void Iterate(SearchControl control)
    {
        _it = default;                                         // what this iteration does is counted below; it is added to the totals only when it finishes
        control.Check();
        long t0 = Stopwatch.GetTimestamp();
        var game = NextGame(); // its own dice, so every playout rolls differently
        long t1 = Stopwatch.GetTimestamp();
        _it.ForkTicks = t1 - t0;
        game.VerifyInvariants = _options.VerifyInvariants;
        var path = new List<Edge>();
        (ulong From, string Action)? arrivedBy = null;
        for (int depth = 0; depth < MaxTreeDepth && game.State.Status == GameStatus.InProgress; depth++)
        {
            control.Check();
            var key = depth == 0 ? _rootKey : Fingerprint(game.State);
            if (!_table.TryGetValue(key, out var position)) _table[key] = position = new Position();
            if (arrivedBy is { } via && position.Via.Add(via) && position.Via.Count > 1) Merges++;
            var who = Actor(game.State);
            var legal = Legal(game, who, _options.WideChoices);
            if (legal.Count == 0) { _it.TerminalInTree = true; break; }
            _it.BranchingSum += legal.Count; _it.BranchingCount++;
            var keyed = legal.Select(a => (Action: a, Key: Key(a))).ToList();
            if (_options.Prior != PriorKind.None)
            {
                // PUCT: every legal action competes, tried or not; an untried one is worth a little less than the average, and its prior says how much exploring it deserves.
                var chosen = PickByPrior(game, who, position, keyed);
                if (!position.Edges.TryGetValue(chosen.Key, out var existing))
                {
                    var created = new Edge { Key = chosen.Key, Action = chosen.Action, Chooser = who };
                    position.Edges[chosen.Key] = created;
                    Play(game, chosen.Action);
                    path.Add(created);
                    _it.Expanded = true; _it.ExpandDepth = depth;
                    break;
                }
                Play(game, existing.Action);
                path.Add(existing);
                arrivedBy = (key, existing.Key);
                continue;
            }
            var fresh = keyed.Where(k => !position.Edges.ContainsKey(k.Key)).ToList();
            if (fresh.Count > 0)
            {
                var pick = fresh[_rng.IntRange(fresh.Count)];
                var edge = new Edge { Key = pick.Key, Action = pick.Action, Chooser = who };
                position.Edges[pick.Key] = edge;
                Play(game, pick.Action);
                path.Add(edge);
                _it.Expanded = true; _it.ExpandDepth = depth;
                break; // expanded: from here the game is played out, not searched
            }
            // every legal action has been tried from this position: take the one with the best upper confidence bound
            Edge? best = null; double bestScore = double.NegativeInfinity;
            int total = 0; foreach (var k in keyed) total += position.Edges[k.Key].Visits;
            double ln = Math.Log(Math.Max(1, total));
            foreach (var k in keyed)
            {
                var e = position.Edges[k.Key];
                double score = e.Value / e.Visits + _options.Exploration * Math.Sqrt(ln / e.Visits);
                if (score > bestScore) { bestScore = score; best = e; }
            }
            Play(game, best!.Action);
            path.Add(best);
            arrivedBy = (key, best.Key);
        }
        if (!_it.Expanded && game.State.Status != GameStatus.InProgress) _it.TerminalInTree = true;
        _it.TreeDepth = path.Count;
        long t2 = Stopwatch.GetTimestamp();
        _it.TreeTicks = t2 - t1;
        double result = Rollout(game, control, ref _it, _rng);              // for the root player
        control.Check();
        _it.Result = result;
        foreach (var e in path)
        {
            e.Visits++;
            e.Value += e.Chooser == _root ? result : 1.0 - result;
        }
    }

    private static void Play(RulesEngine game, PlayerAction action)
    {
        if (!game.TryAdvance(action, out var refusal))
            throw new InvalidOperationException($"A legal action was refused in a simulated game: {Key(action)}: {refusal}");
    }

    /// <summary>PUCT's choice among the legal actions of a position: the best of value (the action's own average, or for one not yet tried its parent's average less the first-play urgency) plus the prior's share of the exploration.</summary>
    private (PlayerAction Action, string Key) PickByPrior(RulesEngine game, string who, Position position, List<(PlayerAction Action, string Key)> keyed)
    {
        // The table takes two boards that differ only in WHICH Bench slot is empty for one position, but the actions name the slot: reached by another route, a position can offer "play it in slot 1"
        // where it offered "in slot 0" the first time. Those actions get their prior now.
        if (position.Priors == null || keyed.Any(k => !position.Priors.ContainsKey(k.Key)))
        {
            var priors = PriorsOf(game, who, keyed);
            if (position.Priors == null) position.Priors = priors;
            else foreach (var (key, prior) in priors) position.Priors[key] = prior;
        }
        long total = 0; double sum = 0;
        foreach (var k in keyed)
            if (position.Edges.TryGetValue(k.Key, out var e)) { total += e.Visits; sum += e.Value; }
        double untried = total > 0 ? Math.Max(0, sum / total - _options.FirstPlayUrgency) : 0.5;
        double spread = _options.PriorWeight * Math.Sqrt(Math.Max(1, total));
        (PlayerAction Action, string Key) best = keyed[0]; double bestScore = double.NegativeInfinity;
        foreach (var k in keyed)
        {
            position.Edges.TryGetValue(k.Key, out var e);
            int n = e?.Visits ?? 0;
            double score = (n > 0 ? e!.Value / n : untried) + spread * position.Priors[k.Key] / (1 + n);
            if (score > bestScore) { bestScore = score; best = k; }
        }
        return best;
    }

    private Dictionary<string, double> PriorsOf(RulesEngine game, string who, List<(PlayerAction Action, string Key)> keyed)
    {
        var p = _priorScorer.Priors(game.PlainViewFor(who), who, keyed.Select(k => k.Action).ToList(), _options.PriorTemperature);
        var priors = new Dictionary<string, double>(keyed.Count);
        for (int i = 0; i < keyed.Count; i++) priors[keyed[i].Key] = p[i];
        return priors;
    }

    /// <summary>A rollout's answer to a pending choice: at random, or (with <see cref="ChoicePolicy.Heuristic"/>) at random among the best-scored answers, which is all of them when the scorer cannot tell them apart.</summary>
    private PlayerAction AnswerChoice(RulesEngine game, string who, IReadOnlyList<PlayerAction> legal, Rng rng)
    {
        if (_options.RolloutChoices != ChoicePolicy.Heuristic) return legal[rng.IntRange(legal.Count)];
        var scores = _rolloutScorer.ScoreChoices(game.PlainViewFor(who), who, legal.Cast<SubmitChoiceAction>().ToList());
        double top = scores.Max();
        var best = Enumerable.Range(0, legal.Count).Where(i => scores[i] == top).ToList();
        return legal[best[rng.IntRange(best.Count)]];
    }

    /// <summary>One game played out from the start position with dice of its own, no tree: how it went for the root player (0..1).</summary>
    internal double Playout(SearchControl control)
    {
        control.Check();
        _it = default;
        return Rollout(NextGame(), control, ref _it, _rng);
    }

    /// <summary>Plays the game on from the edge of the tree (up to <see cref="MctsOptions.RolloutDepth"/> decisions) and returns how it stands for the root player.</summary>
    private double Rollout(RulesEngine game, SearchControl control, ref IterationStats it, Rng rng)
    {
        long t0 = Stopwatch.GetTimestamp();
        for (int step = 0; step < _options.RolloutDepth && game.State.Status == GameStatus.InProgress; step++)
        {
            control.Check();
            var who = Actor(game.State);
            bool rules = _options.Rollout != RolloutPolicy.UniformRandom, answering = game.State.PendingChoice != null;
            // A rule-based playout tries what it likes best and asks the engine about nothing else: the same moves as from the full legal list, in much less time.
            var legal = rules && !answering ? FirstBenchSlotOnly(game.TurnCandidates(who)) : Legal(game, who);
            if (legal.Count == 0) break;
            it.RolloutSteps++; it.RolloutBranchingSum += legal.Count; it.RolloutBranchingCount++;
            if (answering && rules) Play(game, AnswerChoice(game, who, legal, rng));
            else if (!rules) Play(game, legal[rng.IntRange(legal.Count)]);
            else if (!_rolloutScorer.PlayBest(game.PlainViewFor(who), who, legal, action => game.TryAdvance(action, out _))) Play(game, new EndTurnAction(who));
        }
        long t1 = Stopwatch.GetTimestamp();
        it.RolloutTicks = t1 - t0;
        it.RolloutCutoff = game.State.Status == GameStatus.InProgress;
        double value = _options.Evaluation == EvaluationKind.Board
            ? MctsEvaluation.OfBoard(game.State, _root, _db, _options.PointsToWin) : MctsEvaluation.Of(game.State, _root, _db, _options.PointsToWin);
        it.EvalTicks = Stopwatch.GetTimestamp() - t1;
        return value;
    }
}
