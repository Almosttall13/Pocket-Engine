using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Ai.Mcts;

/// <summary>
/// A player that THINKS: for each decision it plays out many what-if games and picks the action that does best (Monte Carlo tree search with UCT, over determinized samples of what it cannot see).
///
/// How it stays honest: it is handed only the <see cref="GameView"/> and the engine's legal list, like every <see cref="IAgent"/>, plus a <see cref="Determinizer"/> - the host's sampler, which gives it
/// whole games that agree with what ITS player knows (the opponent's hand and both decks dealt again, apart from what it was shown) and never the real hidden cards or the real dice.
/// Each decision it draws <see cref="MctsOptions.Determinizations"/> such games, searches each with its own tree, adds the trees' counts at the root and plays the most visited action.
///
/// Decisions are reproducible: the same game, seed and iteration budget give the same action, whatever <see cref="MctsOptions.Threads"/> says (a time budget breaks that, by nature).
/// The opening placement is <see cref="HeuristicAgent"/>'s, unless <see cref="MctsOptions.OpeningPlayouts"/> asks for the Active Pokemon to be tried out first (<see cref="OpeningSearch"/>).
/// </summary>
public sealed partial class MctsAgent : IAgent
{
    private readonly CardDatabase _db;
    private readonly Determinizer _determinizer;
    private readonly MctsOptions _options;
    private readonly HeuristicAgent _opening;
    private int _decisions;
    private int _observed;
    private readonly MctsObserver? _observer;

    public string PlayerId { get; }
    public OperationMetrics? Metrics { get; set; }

    /// <summary>What the last decision looked at (null before the first search, and after a decision that needed none: one legal action).</summary>
    public MctsSearchReport? LastSearch { get; private set; }

    /// <param name="determinizer">The sampler for THIS player (<c>new Determinizer(engine, playerId)</c>, made before the game starts so it sees all of it).</param>
    /// <param name="observer">Told about every decision after it is made (see <see cref="MctsDecisionRecord"/>); it cannot change it.</param>
    public MctsAgent(string playerId, CardDatabase cardDB, Determinizer determinizer, MctsOptions? options = null, MctsObserver? observer = null)
    {
        _observer = observer;
        PlayerId = playerId ?? throw new ArgumentNullException(nameof(playerId));
        _db = cardDB ?? throw new ArgumentNullException(nameof(cardDB));
        _determinizer = determinizer ?? throw new ArgumentNullException(nameof(determinizer));
        if (determinizer.ViewerId != playerId) throw new ArgumentException($"The sampler is for '{determinizer.ViewerId}', not '{playerId}': it would sample what the wrong player knows", nameof(determinizer));
        _options = options ?? new MctsOptions();
        _options.Validate();
        _opening = new HeuristicAgent(playerId, cardDB, new Rng(_options.Seed ^ 0x9E3779B9L));
    }

    public SetupPlacementAction DecideSetup(GameView view)
    {
        EnsureNoWorker();
        var result = _options.OpeningPlayouts > 0
            ? OpeningSearch.Prepare(view, _determinizer, _options, _db, new SearchControl(default)).Run(new SearchControl(default)) : _opening.DecideSetup(view);
        _epoch++;
        return result;
    }

    public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal)
    {
        EnsureNoWorker();
        if (legal.Count == 0) throw new InvalidOperationException("There is no legal answer to the pending choice");
        var where = new DecisionContext("choice", view.PendingChoice?.Kind.ToString(), view.TurnNumber);
        return legal.Count == 1 && !CouldWiden(view) ? Only(legal[0], where) : (SubmitChoiceAction)Search(legal.Cast<PlayerAction>().ToList(), where);
    }

    public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        EnsureNoWorker();
        if (legal.Count == 0) return null;
        legal = MctsSearch.FirstBenchSlotOnly(legal); // one Bench slot per placement, as the search itself sees them
        var where = new DecisionContext("action", null, view.TurnNumber);
        return legal.Count == 1 ? Only(legal[0], where) : Search(legal, where);
    }

    /// <summary>One listed answer can stand for many: a distribution is listed as "fill them in order".</summary>
    private bool CouldWiden(GameView view) => _options.WideChoices && view.PendingChoice?.Kind == ChoiceKind.Distribute;

    internal readonly record struct DecisionContext(string Source, string? ChoiceKind, int Turn);

    private T Only<T>(T action, DecisionContext where)
    {
        LastSearch = null;
        _epoch++;
        _observer?.Invoke(new MctsDecisionRecord(_observed++, where.Turn, where.Source, where.ChoiceKind, 1, null, action as PlayerAction));
        return action;
    }

    private PlayerAction Search(IReadOnlyList<PlayerAction> legal, DecisionContext where)
    {
        using var prepared = PrepareSearch(legal, where, new SearchControl(default), DecisionKind.Action);
        return prepared.Searches.Length == 0 ? Only(prepared.Legal[0], where) : FinishSearch(prepared, new SearchControl(default), legacyBudget: true);
    }

    private PreparedMctsDecision PrepareSearch(IReadOnlyList<PlayerAction> legal, DecisionContext where, SearchControl control, DecisionKind kind)
    {
        using var preparation = Metrics?.Measure("agent.mcts_prepare") ?? default;
        control.Check();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long decision = _decisions;
        int dets = Math.Min(_options.Determinizations, _options.Iterations);
        // The samples are drawn here, one thread, from a stream of their own: each search then works on its game alone.
        var samples = new RulesEngine[dets];
        var seedRng = new Rng(_options.Seed * 1_000_003L + decision);
        for (int d = 0; d < dets; d++)
        {
            control.Check();
            samples[d] = _determinizer.Sample(new Rng(seedRng.IntRange(int.MaxValue)));
            control.Check();
        }
        // The samples offer what the real choice offers: a sample keeps every card a choice names where it is.
        if (_options.WideChoices && where.Source == "choice") legal = ChoiceAnswers.Widen(samples[0].State, legal);
        if (legal.Count == 1) return new PreparedMctsDecision(_ownerId, _epoch, kind, legal, [], where, _options, clock, clock.Elapsed.TotalMilliseconds, legal[0]); // nothing to weigh after all
        int trees = _options.SharedTrees > 0 ? Math.Min(_options.SharedTrees, dets) : dets;
        var searches = new MctsSearch[trees];
        for (int d = 0; d < trees; d++)
        {
            control.Check();
            searches[d] = new MctsSearch(trees == dets ? [samples[d]] : samples.Where((_, i) => i % trees == d).ToList(), PlayerId, _options, _db, seedRng.IntRange(int.MaxValue), Metrics);
        }
        double samplingMs = clock.Elapsed.TotalMilliseconds;
        control.Check();
        return new PreparedMctsDecision(_ownerId, _epoch, kind, legal, searches, where, _options, clock, samplingMs, null);
    }

    private PlayerAction FinishSearch(PreparedMctsDecision prepared, SearchControl control, bool legacyBudget)
    {
        var legal = prepared.Legal;
        var searches = prepared.Searches;
        var options = prepared.Options;
        var clock = prepared.Clock;
        int dets = searches.Length;

        // An even share each, the first ones taking the remainder.
        int Share(int d) => options.Iterations / dets + (d < options.Iterations % dets ? 1 : 0);
        TimeSpan? slice = legacyBudget && options.TimeBudget is { } t ? t * options.Threads / dets : null;
        if (options.Threads == 1 || dets == 1)
            for (int d = 0; d < dets; d++) { control.Check(); searches[d].Run(Share(d), slice, control, options.Threads); } // a single tree may use every thread itself
        else Parallel.For(0, dets, new ParallelOptions { MaxDegreeOfParallelism = options.Threads, CancellationToken = control.Cancellation },
            d => { control.Check(); searches[d].Run(Share(d), slice, control); });

        // Add the trees' root counts, by what the action says.
        var totals = new Dictionary<string, (int Visits, double Value)>();
        foreach (var s in searches)
            foreach (var (key, _, visits, value) in s.RootStats())
                totals[key] = totals.TryGetValue(key, out var t0) ? (t0.Visits + visits, t0.Value + value) : (visits, value);

        var rootPriors = searches[0].RootPriors();
        PlayerAction chosen = legal[0]; int bestVisits = -1; double bestMean = -1;
        var report = new List<MctsRootStat>();
        foreach (var action in legal)
        {
            var (visits, value) = totals.TryGetValue(MctsSearch.Key(action), out var v) ? v : (0, 0.0);
            double mean = visits == 0 ? 0 : value / visits;
            report.Add(new MctsRootStat(action, visits, mean, rootPriors?.GetValueOrDefault(MctsSearch.Key(action)) ?? 0));
            if (visits > bestVisits || (visits == bestVisits && mean > bestMean)) { chosen = action; bestVisits = visits; bestMean = mean; }
        }
        control.Check();
        var stats = Describe(searches, legal, report, chosen, totals, prepared.SamplingMs, clock.Elapsed.TotalMilliseconds);
        control.Check();
        LastSearch = new MctsSearchReport(searches.Sum(s => s.Iterations), searches.Sum(s => s.Failed), clock.Elapsed, report, chosen, searches.Sum(s => s.States), searches.Sum(s => s.Merges), stats);
        _decisions++;
        _epoch++;
        var where = prepared.Where;
        _observer?.Invoke(new MctsDecisionRecord(_observed++, where.Turn, where.Source, where.ChoiceKind, legal.Count, LastSearch, chosen));
        return chosen;
    }

    /// <summary>The numbers that say how the decision was reached. Pure arithmetic over what the search already produced: it draws no random numbers and changes nothing.</summary>
    private static MctsSearchStats Describe(MctsSearch[] searches, IReadOnlyList<PlayerAction> legal, List<MctsRootStat> report, PlayerAction chosen,
        Dictionary<string, (int Visits, double Value)> totals, double samplingMs, double wallMs)
    {
        var t = new TreeStats();
        foreach (var s in searches)
        {
            var x = s.Stats;
            t.Iterations += x.Iterations; t.Expansions += x.Expansions; t.RootExpansions += x.RootExpansions; t.TerminalInTree += x.TerminalInTree; t.ExpansionDepthSum += x.ExpansionDepthSum;
            t.BranchingSum += x.BranchingSum; t.BranchingCount += x.BranchingCount; t.RolloutSteps += x.RolloutSteps; t.RolloutCutoffs += x.RolloutCutoffs; t.RolloutTerminals += x.RolloutTerminals;
            t.RolloutBranchingSum += x.RolloutBranchingSum; t.RolloutBranchingCount += x.RolloutBranchingCount; t.MaxDepth = Math.Max(t.MaxDepth, x.MaxDepth); t.ResultSum += x.ResultSum;
            t.ForkTicks += x.ForkTicks; t.TreeTicks += x.TreeTicks; t.RolloutTicks += x.RolloutTicks; t.EvalTicks += x.EvalTicks;
        }
        long totalVisits = report.Sum(r => (long)r.Visits);
        var chosenStat = report.First(r => ReferenceEquals(r.Action, chosen));
        double entropy = 0;
        if (totalVisits > 0 && report.Count > 1)
        {
            foreach (var r in report) if (r.Visits > 0) { double p = r.Visits / (double)totalVisits; entropy -= p * Math.Log(p); }
            entropy = Math.Min(1.0, entropy / Math.Log(report.Count)); // an even spread is 1; do not let rounding make it a hair more
        }
        var means = report.Where(r => r.Visits > 0).Select(r => r.MeanValue).OrderByDescending(m => m).ToList();
        // Each tree's own favourite (most visited root action, the better mean breaking a tie), and how many of them are the chosen one.
        string chosenKey = MctsSearch.Key(chosen); int agree = 0;
        foreach (var s in searches)
        {
            string? top = null; int bestV = -1; double bestM = -1;
            foreach (var (key, _, visits, value) in s.RootStats())
            {
                double m = visits == 0 ? 0 : value / visits;
                if (visits > bestV || (visits == bestV && m > bestM)) { top = key; bestV = visits; bestM = m; }
            }
            if (top == chosenKey) agree++;
        }
        double priorOfChosen = 0, priorEntropy = 0;
        if (searches[0].RootPriors() is { } priors)
        {
            priorOfChosen = priors.GetValueOrDefault(chosenKey);
            foreach (var pr in priors.Values) if (pr > 0) priorEntropy -= pr * Math.Log(pr);
            priorEntropy = priors.Count > 1 ? Math.Min(1.0, priorEntropy / Math.Log(priors.Count)) : 0;
        }
        var time = new SearchTime(samplingMs, TreeStats.Ms(t.ForkTicks), TreeStats.Ms(t.TreeTicks), TreeStats.Ms(t.RolloutTicks), TreeStats.Ms(t.EvalTicks), wallMs);
        return new MctsSearchStats(searches.Length, report.Count(r => r.Visits > 0), t.Expansions, t.RootExpansions, t.TerminalInTree, t.ExpansionDepthSum, t.MaxDepth,
            t.BranchingSum, t.BranchingCount, t.RolloutSteps, t.RolloutCutoffs, t.RolloutTerminals, t.RolloutBranchingSum, t.RolloutBranchingCount,
            totalVisits == 0 ? 0 : chosenStat.Visits / (double)totalVisits, entropy, agree / (double)searches.Length, chosenStat.MeanValue,
            means.Count >= 2 ? means[0] - means[1] : 0, t.ResultSum, time, priorOfChosen, priorEntropy);
    }
}
