using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Ai.Mcts;

/// <summary>
/// Chooses the opening Active Pokemon by trying each one out: every different Basic Pokemon in the hand starts in the Active Spot of the same dealt games, with the other Basics on the Bench, and the
/// games are played out from there. The one whose games go best is placed. What the opponent placed is face down, so it plays no part (<see cref="Determinizer.SampleOpening"/>).
/// </summary>
internal sealed class OpeningSearch
{
    private const int MostDeals = 32;

    private readonly IReadOnlyList<SetupPlacementAction> _placements;
    private readonly MctsSearch[][] _games; // by placement, then by deal
    private readonly MctsOptions _options;

    private int _played;
    /// <summary>Playouts done by <see cref="Run"/>, over all placements.</summary>
    internal int Played => _played;

    private OpeningSearch(IReadOnlyList<SetupPlacementAction> placements, MctsSearch[][] games, MctsOptions options) { _placements = placements; _games = games; _options = options; }

    /// <summary>Deals the games, reading the live game: called where a sample may be drawn. <see cref="Run"/> then works on its own copies.</summary>
    public static OpeningSearch Prepare(GameView view, Determinizer determinizer, MctsOptions options, CardDatabase db, SearchControl control)
    {
        string me = determinizer.ViewerId;
        var placements = Placements(view, me, db);
        if (placements.Count < 2) return new(placements, [], options);
        int each = Each(options, placements.Count), deals = Math.Min(each, MostDeals);
        var seeds = new Rng(options.Seed ^ 0x51ED270BL);
        var games = placements.Select(_ => new MctsSearch[deals]).ToArray();
        for (int d = 0; d < deals; d++)
        {
            // The same deal and the same dice for every placement: they differ in the placement alone, which needs far fewer games to tell them apart.
            int deal = seeds.IntRange(int.MaxValue), dice = seeds.IntRange(int.MaxValue);
            for (int p = 0; p < placements.Count; p++)
            {
                control.Check();
                var game = determinizer.SampleOpening(new Rng(deal), placements[p], db, them => new HeuristicAgent(them.ViewerId!, db, new Rng(deal)).DecideSetup(them));
                games[p][d] = new MctsSearch([game], me, options, db, dice);
            }
        }
        return new(placements, games, options);
    }

    /// <summary>
    /// Playouts for each placement: an equal share of the budget, and never none, since a placement nobody tried out cannot be compared. A budget smaller than the number of placements is
    /// therefore exceeded, by one playout each. What does not divide equally is left over: a placement with a game more than the others would no longer be judged on the same deals.
    /// </summary>
    internal static int Each(MctsOptions options, int placements) => Math.Max(1, options.OpeningPlayouts / placements);

    /// <summary>One placement for each different Basic Pokemon in the hand as the Active one, the first in the hand first.</summary>
    internal static IReadOnlyList<SetupPlacementAction> Placements(GameView view, string me, CardDatabase db)
    {
        var basics = view.Player(me).Hand.Where(c => db.Get(c.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic).ToList();
        return basics.DistinctBy(c => c.DefinitionKey).Select(active => new SetupPlacementAction(me, active.InstanceId,
            basics.Where(c => c.InstanceId != active.InstanceId).Take(3).Select(c => c.InstanceId).ToList())).ToList();
    }

    public SetupPlacementAction Run(SearchControl control)
    {
        if (_games.Length == 0) return _placements[0];
        int deals = _games[0].Length, each = Each(_options, _placements.Count);
        var totals = new double[_placements.Count, deals];
        void Play(int i)
        {
            int p = i / deals, d = i % deals;
            for (int n = each / deals + (d < each % deals ? 1 : 0); n > 0; n--) { totals[p, d] += _games[p][d].Playout(control); Interlocked.Increment(ref _played); }
        }
        if (_options.Threads == 1) for (int i = 0; i < totals.Length; i++) Play(i);
        else Parallel.For(0, totals.Length, new ParallelOptions { MaxDegreeOfParallelism = _options.Threads, CancellationToken = control.Cancellation }, Play);
        int best = 0; double most = -1;
        for (int p = 0; p < _placements.Count; p++)
        {
            double sum = 0;
            for (int d = 0; d < deals; d++) sum += totals[p, d];
            if (sum > most) { most = sum; best = p; }
        }
        return _placements[best];
    }
}
