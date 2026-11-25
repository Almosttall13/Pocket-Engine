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
/// How a game ended: its status, the winning seat ("A" or "B"; null for a draw or an unfinished game), the turn it reached and the engine's win reason; and how it was played:
/// which seat moved first (from the `GameStarted` event) and the points each seat had at the end.
/// </summary>
public sealed record GameOutcome(GameStatus Status, string? WinnerSeat, int Turns, string? Reason, string? FirstSeat = null, int PointsA = 0, int PointsB = 0);

/// <summary>One deck pairing to play: indexes into the deck list. `DeckA` sits in seat A, `DeckB` in seat B; the challenger takes each seat once (a pair of games).</summary>
public readonly record struct ArenaMatchup(int DeckA, int DeckB);

/// <summary>One finished game of an arena run, for breakdowns by deck, seat and matchup.</summary>
/// <param name="Outcome">1 the challenger won, -1 it lost, 0 a draw, 2 the game hit the step limit (scored as a draw).</param>
/// <param name="ChallengerDeck">Index of the deck the challenger played in this game.</param>
public sealed record ArenaGameRecord(int Matchup, long Seed, int DeckA, int DeckB, bool ChallengerIsA, int Outcome, int Turns, string? Reason)
{
    public int ChallengerDeck => ChallengerIsA ? DeckA : DeckB;
    public int OpponentDeck => ChallengerIsA ? DeckB : DeckA;
}

/// <summary>An arena result with every game behind it.</summary>
public sealed record ArenaReport(ArenaResult Total, IReadOnlyList<ArenaGameRecord> Games);

/// <summary>Which two decks a game of the original arena uses, and the lists of matchups the explicit mode takes.</summary>
public static class ArenaPairing
{
    /// <summary>
    /// The pairing <see cref="MctsArena.Play"/> has always used: decks `s mod n` and `(5s + 1) mod n`. For n = 6 that is one of only three unordered pairs (never a mirror), because the result depends on `s mod 6` alone.
    /// Kept exactly as it was so existing results and tests do not move; use <see cref="MctsArena.PlayMatchups"/> for real coverage.
    /// </summary>
    public static ArenaMatchup Legacy(long pairSeed, int deckCount) => new((int)(pairSeed % deckCount), (int)((pairSeed * 5 + 1) % deckCount));

    /// <summary>Every ordered pairing of n decks, mirrors included: n x n matchups (36 for 6 decks).</summary>
    public static IReadOnlyList<ArenaMatchup> AllOrdered(int deckCount) =>
        Enumerable.Range(0, deckCount).SelectMany(a => Enumerable.Range(0, deckCount).Select(b => new ArenaMatchup(a, b))).ToList();

    /// <summary>The distinct unordered pairs the legacy pairing reaches over `pairs` consecutive pair seeds (a diagnostic: how much of the field a run covered).</summary>
    public static IReadOnlySet<(int, int)> LegacyCoverage(long firstPairSeed, int pairs, int deckCount) =>
        Enumerable.Range(0, pairs).Select(k => Legacy(firstPairSeed + k, deckCount)).Select(m => (Math.Min(m.DeckA, m.DeckB), Math.Max(m.DeckA, m.DeckB))).ToHashSet();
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
            var m = ArenaPairing.Legacy(gameSeed, decks.Count);
            outcomes[i] = PlayOne(challenger, opponent, i % 2 == 0, gameSeed, m, ruleset, db, decks, maxSteps, verifyInvariants).Outcome;
        });
        return Summarise(outcomes, clock.Elapsed);
    }

    /// <summary>
    /// Plays the given matchups, `pairsPerMatchup` pairs each (so 2 x pairsPerMatchup games per matchup, the challenger in each seat once per pair), and returns every game.
    /// Pair `p = matchup * pairsPerMatchup + r` uses game seed `seed * 7919 + p`: a matchup's games depend only on its position in the list, not on the other matchups' results, and the run is reproducible on any `parallelGames`.
    /// </summary>
    public static ArenaReport PlayMatchups(AgentFactory challenger, AgentFactory opponent, IReadOnlyList<ArenaMatchup> matchups, int pairsPerMatchup, long seed, Ruleset ruleset, CardDatabase db,
        IReadOnlyList<DeckList> decks, int maxSteps = 1500, int parallelGames = 1, bool verifyInvariants = false)
    {
        if (decks.Count == 0) throw new ArgumentException("No decks", nameof(decks));
        if (matchups.Count == 0) throw new ArgumentException("No matchups", nameof(matchups));
        if (pairsPerMatchup < 1) throw new ArgumentOutOfRangeException(nameof(pairsPerMatchup));
        foreach (var m in matchups)
            if (m.DeckA < 0 || m.DeckA >= decks.Count || m.DeckB < 0 || m.DeckB >= decks.Count) throw new ArgumentException($"Matchup {m} names a deck that is not in the list of {decks.Count}", nameof(matchups));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int total = matchups.Count * pairsPerMatchup * 2;
        var records = new ArenaGameRecord[total];
        Parallel.For(0, total, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelGames) }, i =>
        {
            int pair = i / 2, matchup = pair / pairsPerMatchup;
            long gameSeed = seed * 7919L + pair;
            var played = PlayOne(challenger, opponent, i % 2 == 0, gameSeed, matchups[matchup], ruleset, db, decks, maxSteps, verifyInvariants);
            records[i] = new ArenaGameRecord(matchup, gameSeed, matchups[matchup].DeckA, matchups[matchup].DeckB, i % 2 == 0, played.Outcome, played.Turns, played.Reason);
        });
        return new ArenaReport(Summarise(records.Select(r => r.Outcome).ToArray(), clock.Elapsed), records);
    }

    private static ArenaResult Summarise(int[] outcomes, TimeSpan elapsed) =>
        new(outcomes.Count(o => o == 1), outcomes.Count(o => o == -1), outcomes.Count(o => o is 0 or 2), outcomes.Count(o => o == 2), elapsed);

    private static (int Outcome, int Turns, string? Reason) PlayOne(AgentFactory challenger, AgentFactory opponent, bool challengerIsA, long seed, ArenaMatchup matchup, Ruleset ruleset, CardDatabase db,
        IReadOnlyList<DeckList> decks, int maxSteps, bool verify)
    {
        var o = PlayGame(challengerIsA ? challenger : opponent, challengerIsA ? opponent : challenger, seed, decks[matchup.DeckA], decks[matchup.DeckB], ruleset, db, maxSteps, verify);
        if (o.Status != GameStatus.Finished) return (2, o.Turns, null);
        if (o.WinnerSeat == null) return (0, o.Turns, o.Reason);
        return ((o.WinnerSeat == "A") == challengerIsA ? 1 : -1, o.Turns, o.Reason);
    }

    /// <summary>
    /// Plays one whole game: seat A (agent and deck) against seat B, from `seed`, and says how it ended. The one place a seeded game is set up and driven, shared by the arena and the simulation library.
    /// The agents are built before the game starts, so a searching agent's sampler sees all of it. A game still going after `maxSteps` decisions comes back with `Status` other than Finished.
    /// </summary>
    public static GameOutcome PlayGame(AgentFactory agentA, AgentFactory agentB, long seed, DeckList deckA, DeckList deckB, Ruleset ruleset, CardDatabase db, int maxSteps = 1500, bool verifyInvariants = false)
    {
        var bus = new EventBus();
        string? first = null;
        using var watch = bus.On("GameStarted", e => first = (e.Data as GameStarted)?.FirstPlayer);
        var engine = new RulesEngine(ruleset, db, bus, new Rng(seed)) { VerifyInvariants = verifyInvariants };
        var agents = new[] { agentA(engine, "A", seed), agentB(engine, "B", seed) };
        engine.StartGame("g", new() { new("A", deckA.EnergyTypes, deckA.Resolve(db)), new("B", deckB.EnergyTypes, deckB.Resolve(db)) }, seed);
        var driver = new GameDriver(engine, agents);
        driver.Setup();
        driver.Run(maxSteps);
        var s = engine.State;
        return new GameOutcome(s.Status, s.Status == GameStatus.Finished ? s.WinnerId : null, s.TurnNumber, s.Status == GameStatus.Finished ? s.WinReason?.ToString() : null,
            first, s.Players["A"].Points, s.Players["B"].Points);
    }

    /// <summary>The standard opponents and challenger, as factories.</summary>
    public static AgentFactory Heuristic(CardDatabase db) => (_, id, seed) => new HeuristicAgent(id, db, GameDriver.AgentRng(seed + id[0]));
    public static AgentFactory UniformRandom(CardDatabase db) => (_, id, seed) => new UniformRandomAgent(id, db, GameDriver.AgentRng(seed + id[0]));
    /// <param name="observer">Told about every decision of every search agent this factory builds (it is shared by them, so it must cope with being called from several games at once, or be given per game).</param>
    public static AgentFactory Mcts(CardDatabase db, MctsOptions options, MctsObserver? observer = null) =>
        (engine, id, seed) => new MctsAgent(id, db, new Determinizer(engine, id), new MctsOptions
        {
            Iterations = options.Iterations, Determinizations = options.Determinizations, Exploration = options.Exploration, RolloutDepth = options.RolloutDepth, Rollout = options.Rollout,
            Threads = options.Threads, TimeBudget = options.TimeBudget, Seed = options.Seed ^ seed, PointsToWin = options.PointsToWin, VerifyInvariants = options.VerifyInvariants,
            Prior = options.Prior, PriorWeight = options.PriorWeight, FirstPlayUrgency = options.FirstPlayUrgency, PriorTemperature = options.PriorTemperature, RolloutChoices = options.RolloutChoices,
        }, observer);
}
