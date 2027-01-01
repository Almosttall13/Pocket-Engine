namespace PocketEngine.Ai.Mcts;

/// <summary>What plays the game out from the edge of the search tree to a result.</summary>
public enum RolloutPolicy
{
    /// <summary>Every legal action, ending the turn included, with the same chance (<see cref="UniformRandomAgent"/>'s rule). Fast and unbiased, but it plays badly.</summary>
    UniformRandom,
    /// <summary><see cref="HeuristicAgent"/>'s priority list: attach, evolve, play Basics, attack before ending the turn. Plays better, so a rollout says more about a position.</summary>
    Heuristic,
    /// <summary><see cref="TacticalAgent"/>'s better habits, for both players.</summary>
    Tactical,
    /// <summary>Those habits, reading what cards do (<see cref="EffectReader"/>), for both players.</summary>
    Effects,
}

/// <summary>Where a search gets its first guess of which actions are best (and so which to try first).</summary>
public enum PriorKind
{
    /// <summary>None: an action not yet tried from a position is tried in random order, every one of them once before any is tried again (UCB1).</summary>
    None,
    /// <summary>The heuristic's preferences (<see cref="ActionScorer"/>) as a probability for each action: the actions it likes are tried first and more often, and an unpromising action may not be tried at all in a small budget (PUCT).</summary>
    Heuristic,
    /// <summary>As Heuristic, with the preferences of <see cref="TacticalScorer"/>.</summary>
    Tactical,
    /// <summary>As Tactical, reading what cards do (<see cref="EffectReader"/>).</summary>
    Effects,
}

/// <summary>How a rollout (with <see cref="RolloutPolicy.Heuristic"/>) answers the questions an effect asks, which the heuristic's priority list has no rule for.</summary>
public enum ChoicePolicy
{
    /// <summary>At random.</summary>
    Random,
    /// <summary>By <see cref="ActionScorer.ScoreChoices"/> where it can tell the answers apart (promote the Pokemon with the most Energy, target the weakest opponent's, say yes to an offer, the hardest-hitting attack), at random among equals and where it cannot tell.</summary>
    Heuristic,
}

/// <summary>How a position that was not played to its end is judged (<see cref="MctsEvaluation"/>).</summary>
public enum EvaluationKind
{
    /// <summary>The points lead, the HP left and the Energy in play.</summary>
    Basic,
    /// <summary>Those, and what is about to happen: the Knock Outs each side can score next and what they are worth, how close the Active Pokemon are to a good attack, and the damage on Pokemon worth more points.</summary>
    Board,
}

/// <summary>
/// How hard <see cref="MctsAgent"/> thinks, and how. The one knob that matters for strength is <see cref="Iterations"/>: a named difficulty level is just a set of these.
/// Everything is a plain value. The defaults were picked from a first sweep against <see cref="HeuristicAgent"/> (see docs/agents-and-replay.md): heuristic rollouts clearly beat uniform ones, and the other settings could not be told apart at 50 games each, so they are starting points to tune with <c>MctsArena</c>, not measured optima.
/// </summary>
public sealed record MctsOptions
{
    /// <summary>Playouts per decision, over all determinizations together. The budget that decides strength (and thinking time).</summary>
    public int Iterations { get; init; } = 200;

    /// <summary>How many different hidden-information samples the iterations are shared between (see <see cref="PocketEngine.Engine.Determinizer"/>). Each gets its own tree; their root statistics are added. More samples hedge better against the unknown hand; fewer make each tree deeper.</summary>
    public int Determinizations { get; init; } = 8;

    /// <summary>
    /// How many trees share the samples. 0 gives each sample a tree of its own, which treats that one guess at the hidden cards as the truth. From 1 up, a tree plays its tries on many samples in turn and
    /// takes positions that look the same to the searching player for one, so its counts are averages over the guesses and it looks further ahead with the same number of tries.
    /// </summary>
    public int SharedTrees { get; init; }

    /// <summary>
    /// How many tries a shared tree plays between two updates of what it knows. 1 updates after every try, which only one thread can do. More lets the threads of a single tree work side by side; part of the
    /// behaviour, so a decision is the same on any number of them. Only with <see cref="SharedTrees"/> and a prior.
    /// </summary>
    public int RoundSize { get; init; } = 1;

    /// <summary>UCB1's exploration weight for rewards in [0, 1]. Higher tries more different actions; lower trusts what has worked.</summary>
    public double Exploration { get; init; } = 1.0;

    /// <summary>How many decisions a rollout plays past the tree before the position is judged by <see cref="MctsEvaluation"/> instead of played to the end. Bounds the cost of a rollout in a long game.</summary>
    public int RolloutDepth { get; init; } = 40;

    public RolloutPolicy Rollout { get; init; } = RolloutPolicy.Heuristic;

    /// <summary>Where the first guess of which actions are best comes from. With a prior, selection is PUCT (value plus prior x sqrt(visits) / (1 + visits of the action)) instead of UCB1, and <see cref="Exploration"/> is not used.</summary>
    public PriorKind Prior { get; init; } = PriorKind.None;

    /// <summary>PUCT's exploration weight: how much the prior is worth against what playouts have shown. Only with a prior.</summary>
    public double PriorWeight { get; init; } = 1.5;

    /// <summary>How much less than its parent's average value an action not yet tried is assumed to be worth, so that the first visits go to actions the prior favours rather than to everything once. 0 is "as good as the average". Only with a prior.</summary>
    public double FirstPlayUrgency { get; init; } = 0.1;

    /// <summary>The softmax temperature of the prior over the scores (0-100 scale: a tier of the heuristic's list is 10 to 30 points): higher is flatter. Only with a prior.</summary>
    public double PriorTemperature { get; init; } = 20;

    /// <summary>How rollouts answer pending choices (only with <see cref="RolloutPolicy.Heuristic"/>; uniform rollouts answer at random).</summary>
    public ChoicePolicy RolloutChoices { get; init; } = ChoicePolicy.Random;

    /// <summary>How a playout that <see cref="RolloutDepth"/> cut short is judged.</summary>
    public EvaluationKind Evaluation { get; init; } = EvaluationKind.Basic;

    /// <summary>Weigh more of the answers to a choice of several things (<see cref="ChoiceAnswers"/>): the engine's own list holds only a few standing for the rest, and for handing out Energy or damage a single one.</summary>
    public bool WideChoices { get; init; }

    /// <summary>Playouts spent on the opening placement, shared equally among the Basic Pokemon that could start in the Active Spot, at least one each (<see cref="OpeningSearch"/>); 0 places the first Basic in the hand, as <see cref="HeuristicAgent"/> does.</summary>
    public int OpeningPlayouts { get; init; }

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
        if (SharedTrees < 0 || SharedTrees > Math.Min(Determinizations, Iterations)) throw new ArgumentOutOfRangeException(nameof(SharedTrees), "At most one tree for each sample and each iteration");
        if (RoundSize < 1 || (RoundSize > 1 && (SharedTrees == 0 || Prior == PriorKind.None))) throw new ArgumentOutOfRangeException(nameof(RoundSize), "At least 1, and above 1 only with shared trees and a prior");
        if (RolloutDepth < 0) throw new ArgumentOutOfRangeException(nameof(RolloutDepth));
        if (!double.IsFinite(Exploration) || Exploration < 0) throw new ArgumentOutOfRangeException(nameof(Exploration));
        if (!Enum.IsDefined(Rollout)) throw new ArgumentOutOfRangeException(nameof(Rollout));
        if (!Enum.IsDefined(Evaluation)) throw new ArgumentOutOfRangeException(nameof(Evaluation));
        if (OpeningPlayouts < 0) throw new ArgumentOutOfRangeException(nameof(OpeningPlayouts));
        if (PointsToWin < 1) throw new ArgumentOutOfRangeException(nameof(PointsToWin));
        if (TimeBudget is { } t && t <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(TimeBudget));
        if (!(PriorWeight > 0)) throw new ArgumentOutOfRangeException(nameof(PriorWeight), "Above 0");
        if (FirstPlayUrgency < 0) throw new ArgumentOutOfRangeException(nameof(FirstPlayUrgency));
        if (!(PriorTemperature > 0)) throw new ArgumentOutOfRangeException(nameof(PriorTemperature), "Above 0");
    }
}
