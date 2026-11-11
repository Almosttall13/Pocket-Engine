namespace PocketEngine.Ai.Mcts;

/// <summary>What plays the game out from the edge of the search tree to a result.</summary>
public enum RolloutPolicy
{
    /// <summary>Every legal action, ending the turn included, with the same chance (<see cref="UniformRandomAgent"/>'s rule). Fast and unbiased, but it plays badly.</summary>
    UniformRandom,
    /// <summary><see cref="HeuristicAgent"/>'s priority list: attach, evolve, play Basics, attack before ending the turn. Plays better, so a rollout says more about a position.</summary>
    Heuristic,
}

/// <summary>
/// How hard <see cref="MctsAgent"/> thinks, and how. The one knob that matters for strength is <see cref="Iterations"/>: a named difficulty level is just a set of these.
/// Everything is a plain value. The defaults were picked from a first sweep against <see cref="HeuristicAgent"/> (see docs/agents-and-replay.md): heuristic rollouts clearly beat uniform ones, and the other settings could not be told apart at 50 games each, so they are starting points to tune with <c>MctsArena</c>, not measured optima.
/// </summary>
public sealed class MctsOptions
{
    /// <summary>Playouts per decision, over all determinizations together. The budget that decides strength (and thinking time).</summary>
    public int Iterations { get; init; } = 200;

    /// <summary>How many different hidden-information samples the iterations are shared between (see <see cref="PocketEngine.Engine.Determinizer"/>). Each gets its own tree; their root statistics are added. More samples hedge better against the unknown hand; fewer make each tree deeper.</summary>
    public int Determinizations { get; init; } = 8;

    /// <summary>UCB1's exploration weight for rewards in [0, 1]. Higher tries more different actions; lower trusts what has worked.</summary>
    public double Exploration { get; init; } = 1.0;

    /// <summary>How many decisions a rollout plays past the tree before the position is judged by <see cref="MctsEvaluation"/> instead of played to the end. Bounds the cost of a rollout in a long game.</summary>
    public int RolloutDepth { get; init; } = 40;

    public RolloutPolicy Rollout { get; init; } = RolloutPolicy.Heuristic;

    /// <summary>Threads to search on (root parallelism: each determinization is searched whole on one thread). With an iteration budget the result is the same for any number of threads.</summary>
    public int Threads { get; init; } = 1;

    /// <summary>Wall-clock budget per decision, or null for the iteration budget alone. With a time budget the search is no longer reproducible (how far it gets depends on the machine); <see cref="Iterations"/> is then the upper bound.</summary>
    public TimeSpan? TimeBudget { get; init; }

    /// <summary>The seed of everything the search draws at random: the samples, the dice of each playout, the rollouts' choices. The same seed, game and budget give the same decision.</summary>
    public long Seed { get; init; } = 1;

    /// <summary>The points that win the game (3 in Pokemon TCG Pocket), for judging a position that was not played to the end.</summary>
    public int PointsToWin { get; init; } = 3;

    /// <summary>Check the engine's invariants on every simulated move (a test setting: it is several times slower).</summary>
    public bool VerifyInvariants { get; init; }

    /// <summary>Rejects options that cannot be used to construct an MCTS agent.</summary>
    public void Validate()
    {
        if (Iterations < 1) throw new ArgumentOutOfRangeException(nameof(Iterations), "At least one iteration");
        if (Determinizations < 1) throw new ArgumentOutOfRangeException(nameof(Determinizations), "At least one determinization");
        if (Threads < 1) throw new ArgumentOutOfRangeException(nameof(Threads), "At least one thread");
        if (RolloutDepth < 0) throw new ArgumentOutOfRangeException(nameof(RolloutDepth));
        if (!double.IsFinite(Exploration) || Exploration < 0) throw new ArgumentOutOfRangeException(nameof(Exploration));
        if (!Enum.IsDefined(Rollout)) throw new ArgumentOutOfRangeException(nameof(Rollout));
        if (PointsToWin < 1) throw new ArgumentOutOfRangeException(nameof(PointsToWin));
        if (TimeBudget is { } t && t <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(TimeBudget));
    }
}
