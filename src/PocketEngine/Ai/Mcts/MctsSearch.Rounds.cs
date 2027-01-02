using System.Diagnostics;
using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Ai.Mcts;

/// <summary>
/// The same search with its tries played in rounds (<see cref="MctsOptions.RoundSize"/>), so that one tree can use several processor cores. The tries of a round read the tree as the last round left it, each
/// on a game and dice of its own, and what they found is added in a fixed order afterwards; so the decision depends on the round size and never on the number of threads.
/// Tries of one round would all take the same path. Each therefore takes the place in line it would have had: it works out what the tries before it pick here, counting them as visits without a result yet, and picks after them.
/// </summary>
internal sealed partial class MctsSearch
{
    private sealed record Step(ulong Position, (ulong From, string Action)? ArrivedBy, string Who, PlayerAction Action, string Key, Dictionary<string, double>? NewPriors);

    private struct Attempt
    {
        public RulesEngine Origin;
        public int Dice, Choices;
        public List<Step>? Path;      // null when the engine refused to play it on
        public IterationStats Stats;
    }

    private void RunRounds(int iterations, TimeSpan? budget, SearchControl control, int threads)
    {
        var clock = Stopwatch.StartNew();
        for (int done = 0; done < iterations && (budget == null || clock.Elapsed < budget); done += _options.RoundSize)
        {
            control.Check();
            var round = new Attempt[Math.Min(_options.RoundSize, iterations - done)];
            for (int i = 0; i < round.Length; i++)
                round[i] = new Attempt { Origin = _origins[_next++ % _origins.Count], Dice = _rng.IntRange(int.MaxValue), Choices = _rng.IntRange(int.MaxValue) };
            if (threads == 1) for (int i = 0; i < round.Length; i++) Play(i);
            else Parallel.For(0, round.Length, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = control.Cancellation }, Play);
            foreach (var attempt in round) Learn(attempt);

            void Play(int i)
            {
                using var timing = _metrics?.Measure("agent.mcts_iteration") ?? default;
                // Counted and shown in the report, like the failures of Run.
                try { Try(ref round[i], i, control); }
                catch (Exception e) when (e is RuleViolation or EngineFault or InvalidOperationException) { round[i].Path = null; }
            }
        }
    }

    /// <summary>One try: down the tree as it stands, one new action, and played out. It changes nothing but `attempt`.</summary>
    private void Try(ref Attempt attempt, int place, SearchControl control)
    {
        control.Check();
        IterationStats it = default;
        long t0 = Stopwatch.GetTimestamp();
        var game = attempt.Origin.ForkWith(null, new Rng(attempt.Dice));
        long t1 = Stopwatch.GetTimestamp();
        it.ForkTicks = t1 - t0;
        game.VerifyInvariants = _options.VerifyInvariants;
        var path = new List<Step>();
        (ulong From, string Action)? arrivedBy = null;
        for (int depth = 0; depth < MaxTreeDepth && game.State.Status == GameStatus.InProgress; depth++)
        {
            control.Check();
            ulong key = depth == 0 ? _rootKey : Fingerprint(game.State);
            _table.TryGetValue(key, out var position);
            string who = Actor(game.State);
            var legal = Legal(game, who, _options.WideChoices);
            if (legal.Count == 0) { it.TerminalInTree = true; break; }
            it.BranchingSum += legal.Count; it.BranchingCount++;
            var keyed = legal.Select(a => (Action: a, Key: Key(a))).ToList();
            var priors = position?.Priors; Dictionary<string, double>? fresh = null;
            if (priors == null || keyed.Any(k => !priors.ContainsKey(k.Key))) priors = fresh = PriorsOf(game, who, keyed);
            var chosen = PickInLine(position, priors, keyed, ref place);
            path.Add(new Step(key, arrivedBy, who, chosen.Action, chosen.Key, fresh));
            Play(game, chosen.Action);
            if (position == null || !position.Edges.ContainsKey(chosen.Key)) { it.Expanded = true; it.ExpandDepth = depth; break; }
            arrivedBy = (key, chosen.Key);
        }
        if (!it.Expanded && game.State.Status != GameStatus.InProgress) it.TerminalInTree = true;
        it.TreeDepth = path.Count;
        it.TreeTicks = Stopwatch.GetTimestamp() - t1;
        it.Result = Rollout(game, control, ref it, new Rng(attempt.Choices));
        attempt.Stats = it; attempt.Path = path;
    }

    /// <summary><see cref="PickByPrior"/> for the try at `place` in line (0: the first). Afterwards `place` is its place among those that made the same pick.</summary>
    private (PlayerAction Action, string Key) PickInLine(Position? position, Dictionary<string, double> priors, List<(PlayerAction Action, string Key)> keyed, ref int place)
    {
        Span<int> visits = keyed.Count <= 64 ? stackalloc int[keyed.Count] : new int[keyed.Count], ahead = keyed.Count <= 64 ? stackalloc int[keyed.Count] : new int[keyed.Count];
        Span<double> means = keyed.Count <= 64 ? stackalloc double[keyed.Count] : new double[keyed.Count];
        ahead.Clear();
        long total = 0; double sum = 0;
        for (int i = 0; i < keyed.Count; i++)
        {
            Edge? edge = null; position?.Edges.TryGetValue(keyed[i].Key, out edge);
            visits[i] = edge?.Visits ?? 0;
            if (edge != null) { means[i] = edge.Value / edge.Visits; total += edge.Visits; sum += edge.Value; }
        }
        double untried = total > 0 ? Math.Max(0, sum / total - _options.FirstPlayUrgency) : 0.5;
        for (int turn = 0; ; turn++)
        {
            double spread = _options.PriorWeight * Math.Sqrt(Math.Max(1, total + turn)), bestScore = double.NegativeInfinity; int best = 0;
            for (int i = 0; i < keyed.Count; i++)
            {
                double score = (visits[i] > 0 ? means[i] : untried) + spread * priors[keyed[i].Key] / (1 + visits[i] + ahead[i]);
                if (score > bestScore) { bestScore = score; best = i; }
            }
            if (turn == place) { place = ahead[best]; return keyed[best]; }
            ahead[best]++;
        }
    }

    /// <summary>Adds what one try found to the tree.</summary>
    private void Learn(in Attempt attempt)
    {
        if (attempt.Path is not { } path) { Failed++; return; }
        var it = attempt.Stats; it.Expanded = false;           // a try before it in the round may have added the same action
        foreach (var step in path)
        {
            if (!_table.TryGetValue(step.Position, out var position)) _table[step.Position] = position = new Position();
            if (step.ArrivedBy is { } via && position.Via.Add(via) && position.Via.Count > 1) Merges++;
            if (step.NewPriors is { } priors)
            {
                position.Priors ??= new Dictionary<string, double>(priors.Count);
                foreach (var (key, prior) in priors) position.Priors.TryAdd(key, prior);
            }
            if (!position.Edges.TryGetValue(step.Key, out var edge))
            {
                position.Edges[step.Key] = edge = new Edge { Key = step.Key, Action = step.Action, Chooser = step.Who };
                it.Expanded = true;
            }
            edge.Visits++;
            edge.Value += edge.Chooser == _root ? it.Result : 1.0 - it.Result;
        }
        Iterations++; Stats.Add(it);
    }
}
