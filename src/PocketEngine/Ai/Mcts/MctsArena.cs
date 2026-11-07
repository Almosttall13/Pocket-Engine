using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Ai.Mcts;

/// <summary>Makes the agent for `playerId` in a game that is about to start (the engine exists, the game has not started: a searching agent makes its <see cref="Determinizer"/> here). `seed` is the game's.</summary>
public delegate IAgent AgentFactory(RulesEngine engine, string playerId, long seed);

/// <summary>The score of the first player (the challenger) over a set of games. Wins, losses and draws count games; a game that did not finish within the step limit is a draw.</summary>
public sealed record ArenaResult(int Wins, int Losses, int Draws, int Unfinished, TimeSpan Elapsed)
{
    public int Games => Wins + Losses + Draws;
    /// <summary>Wins plus half the draws, over the games played.</summary>
    public double Score => Games == 0 ? 0 : (Wins + 0.5 * Draws) / Games;

    /// <summary>The 95% Wilson interval of <see cref="Score"/> (draws counted as half a win): how much to trust it.</summary>
    public (double Low, double High) Interval95()
    {
        if (Games == 0) return (0, 1);
        const double z = 1.96; double n = Games, p = Score, z2 = z * z;
        double centre = (p + z2 / (2 * n)) / (1 + z2 / n), half = z * Math.Sqrt(p * (1 - p) / n + z2 / (4 * n * n)) / (1 + z2 / n);
        return (centre - half, centre + half);
    }

    public override string ToString()
    {
        var (lo, hi) = Interval95();
        return $"{Wins}-{Losses}-{Draws} over {Games} games: score {Score:P1} (95% {lo:P1}..{hi:P1}), {Elapsed.TotalSeconds:F1}s" + (Unfinished > 0 ? $", {Unfinished} hit the step limit" : "");
    }
}

/// <summary>
/// Plays agents against each other, for measuring one against another. Games come in PAIRS: the same seed and decks twice, the challenger in each seat once, so neither the luck of the deal nor of the seat decides the result.
/// A game's agents, dice and decks are all derived from its seed, so a result is reproducible, and games are independent, so they run on as many threads as asked for without the result changing.
/// </summary>
public static class MctsArena
{
    /// <param name="decks">The decks the games are played with: game pair `k` uses two of them, picked from the seed.</param>
    /// <param name="pairs">How many pairs of games (2 x pairs games in all).</param>
    /// <param name="maxSteps">Decisions after which a game is called unfinished (a draw).</param>
    /// <param name="verifyInvariants">Check the engine's invariants on every real move (slower).</param>
    public static ArenaResult Play(AgentFactory challenger, AgentFactory opponent, int pairs, long seed, Ruleset ruleset, CardDatabase db, IReadOnlyList<DeckList> decks,
        int maxSteps = 1500, int parallelGames = 1, bool verifyInvariants = false)
    {
        if (decks.Count == 0) throw new ArgumentException("No decks", nameof(decks));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var outcomes = new int[pairs * 2]; // 1 challenger won, -1 lost, 0 draw, 2 unfinished
        Parallel.For(0, pairs * 2, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelGames) }, i =>
        {
            long gameSeed = seed * 7919L + i / 2;
            bool challengerIsA = i % 2 == 0;
            outcomes[i] = PlayOne(challenger, opponent, challengerIsA, gameSeed, ruleset, db, decks, maxSteps, verifyInvariants);
        });
        return new ArenaResult(outcomes.Count(o => o == 1), outcomes.Count(o => o == -1), outcomes.Count(o => o is 0 or 2), outcomes.Count(o => o == 2), clock.Elapsed);
    }

    private static int PlayOne(AgentFactory challenger, AgentFactory opponent, bool challengerIsA, long seed, Ruleset ruleset, CardDatabase db, IReadOnlyList<DeckList> decks, int maxSteps, bool verify)
    {
        var (deckA, deckB) = (decks[(int)(seed % decks.Count)], decks[(int)((seed * 5 + 1) % decks.Count)]);
        var engine = new RulesEngine(ruleset, db, new EventBus(), new Rng(seed)) { VerifyInvariants = verify };
        var agents = new[] { ("A", challengerIsA ? challenger : opponent), ("B", challengerIsA ? opponent : challenger) }
            .Select(x => x.Item2(engine, x.Item1, seed)).ToList(); // before the game starts, so a searching agent's sampler sees all of it
        engine.StartGame("g", new() { new("A", deckA.EnergyTypes, deckA.Resolve(db)), new("B", deckB.EnergyTypes, deckB.Resolve(db)) }, seed);
        var driver = new GameDriver(engine, agents);
        driver.Setup();
        driver.Run(maxSteps);
        if (engine.State.Status != GameStatus.Finished) return 2;
        if (engine.State.WinnerId == null) return 0;
        return (engine.State.WinnerId == "A") == challengerIsA ? 1 : -1;
    }

    /// <summary>The standard opponents and challenger, as factories.</summary>
    public static AgentFactory Heuristic(CardDatabase db) => (_, id, seed) => new HeuristicAgent(id, db, GameDriver.AgentRng(seed + id[0]));
    public static AgentFactory UniformRandom(CardDatabase db) => (_, id, seed) => new UniformRandomAgent(id, db, GameDriver.AgentRng(seed + id[0]));
    public static AgentFactory Mcts(CardDatabase db, MctsOptions options) =>
        (engine, id, seed) => new MctsAgent(id, db, new Determinizer(engine, id), new MctsOptions
        {
            Iterations = options.Iterations, Determinizations = options.Determinizations, Exploration = options.Exploration, RolloutDepth = options.RolloutDepth, Rollout = options.Rollout,
            Threads = options.Threads, TimeBudget = options.TimeBudget, Seed = options.Seed ^ seed, PointsToWin = options.PointsToWin, VerifyInvariants = options.VerifyInvariants,
        });
}
