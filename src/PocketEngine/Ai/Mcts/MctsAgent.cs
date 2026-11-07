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
/// The opening placement is not searched (it is a choice among combinations, made before any card is open) and uses <see cref="HeuristicAgent"/>'s.
/// </summary>
public sealed class MctsAgent : IAgent
{
    private readonly CardDatabase _db;
    private readonly Determinizer _determinizer;
    private readonly MctsOptions _options;
    private readonly HeuristicAgent _opening;
    private int _decisions;

    public string PlayerId { get; }

    /// <summary>What the last decision looked at (null before the first search, and after a decision that needed none: one legal action).</summary>
    public MctsSearchReport? LastSearch { get; private set; }

    /// <param name="determinizer">The sampler for THIS player (<c>new Determinizer(engine, playerId)</c>, made before the game starts so it sees all of it).</param>
    public MctsAgent(string playerId, CardDatabase cardDB, Determinizer determinizer, MctsOptions? options = null)
    {
        PlayerId = playerId ?? throw new ArgumentNullException(nameof(playerId));
        _db = cardDB ?? throw new ArgumentNullException(nameof(cardDB));
        _determinizer = determinizer ?? throw new ArgumentNullException(nameof(determinizer));
        if (determinizer.ViewerId != playerId) throw new ArgumentException($"The sampler is for '{determinizer.ViewerId}', not '{playerId}': it would sample what the wrong player knows", nameof(determinizer));
        _options = options ?? new MctsOptions();
        _options.Validate();
        _opening = new HeuristicAgent(playerId, cardDB, new Rng(_options.Seed ^ 0x9E3779B9L));
    }

    public SetupPlacementAction DecideSetup(GameView view) => _opening.DecideSetup(view);

    public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal)
    {
        if (legal.Count == 0) throw new InvalidOperationException("There is no legal answer to the pending choice");
        return legal.Count == 1 ? Only(legal[0]) : (SubmitChoiceAction)Search(legal.Cast<PlayerAction>().ToList());
    }

    public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        if (legal.Count == 0) return null;
        return legal.Count == 1 ? Only(legal[0]) : Search(legal);
    }

    private T Only<T>(T action) { LastSearch = null; return action; }

    private PlayerAction Search(IReadOnlyList<PlayerAction> legal)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long decision = _decisions++;
        int dets = Math.Min(_options.Determinizations, _options.Iterations);
        // The samples are drawn here, one thread, from a stream of their own: each search then works on its game alone.
        var samples = new RulesEngine[dets];
        var seedRng = new Rng(_options.Seed * 1_000_003L + decision);
        for (int d = 0; d < dets; d++) samples[d] = _determinizer.Sample(new Rng(seedRng.IntRange(int.MaxValue)));
        var searches = new MctsSearch[dets];
        for (int d = 0; d < dets; d++) searches[d] = new MctsSearch(samples[d], PlayerId, _options, _db, seedRng.IntRange(int.MaxValue));

        // An even share each, the first ones taking the remainder.
        int Share(int d) => _options.Iterations / dets + (d < _options.Iterations % dets ? 1 : 0);
        TimeSpan? slice = _options.TimeBudget is { } t ? t * _options.Threads / dets : null;
        if (_options.Threads == 1 || dets == 1) for (int d = 0; d < dets; d++) searches[d].Run(Share(d), slice);
        else Parallel.For(0, dets, new ParallelOptions { MaxDegreeOfParallelism = _options.Threads }, d => searches[d].Run(Share(d), slice));

        // Add the trees' root counts, by what the action says.
        var totals = new Dictionary<string, (int Visits, double Value)>();
        foreach (var s in searches)
            foreach (var (key, _, visits, value) in s.RootStats())
                totals[key] = totals.TryGetValue(key, out var t0) ? (t0.Visits + visits, t0.Value + value) : (visits, value);

        PlayerAction chosen = legal[0]; int bestVisits = -1; double bestMean = -1;
        var report = new List<MctsRootStat>();
        foreach (var action in legal)
        {
            var (visits, value) = totals.TryGetValue(MctsSearch.Key(action), out var v) ? v : (0, 0.0);
            double mean = visits == 0 ? 0 : value / visits;
            report.Add(new MctsRootStat(action, visits, mean));
            if (visits > bestVisits || (visits == bestVisits && mean > bestMean)) { chosen = action; bestVisits = visits; bestMean = mean; }
        }
        LastSearch = new MctsSearchReport(searches.Sum(s => s.Iterations), searches.Sum(s => s.Failed), clock.Elapsed, report, chosen, searches.Sum(s => s.States), searches.Sum(s => s.Merges));
        return chosen;
    }
}
