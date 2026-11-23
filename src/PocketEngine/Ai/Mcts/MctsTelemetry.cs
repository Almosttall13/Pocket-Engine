using System.Diagnostics;
using PocketEngine.Actions;

namespace PocketEngine.Ai.Mcts;

/// <summary>Where a decision's time went. The tree parts are summed over every tree of the decision (so they add up to CPU time, more than the wall time when threads are used); `SamplingMs` and `WallMs` are the deciding thread's own.</summary>
/// <param name="SamplingMs">Drawing the samples of the hidden information and setting up the trees.</param>
/// <param name="ForkMs">Copying the sampled game for each iteration.</param>
/// <param name="TreeMs">Walking the tree: legal actions, fingerprints, choosing an edge, playing the tree's moves.</param>
/// <param name="RolloutMs">Playing on past the tree (decisions and the moves they make).</param>
/// <param name="EvaluationMs">Judging the position a rollout ended in.</param>
/// <param name="WallMs">The whole decision.</param>
public sealed record SearchTime(double SamplingMs, double ForkMs, double TreeMs, double RolloutMs, double EvaluationMs, double WallMs)
{
    public SearchTime WithoutTiming() => new(0, 0, 0, 0, 0, 0);
}

/// <summary>
/// What a search did to reach its answer, for one decision: how the iterations were spent, how deep the trees got, how long the rollouts were and how they ended, how the visits fell on the root's actions
/// and how much the trees agreed. Everything except `Time` is a function of the game, the seed and the iteration budget: it is the same on any number of threads and on every run.
/// Sums rather than averages, so decisions and games add up; divide by the counts to read them.
/// </summary>
/// <param name="Determinizations">Trees searched (samples of the hidden information).</param>
/// <param name="RootTried">Root actions that were visited at least once.</param>
/// <param name="ExpansionIterations">Iterations that ended by adding a new action to the tree (the rest ended at a finished game).</param>
/// <param name="RootExpansionIterations">Of those, the ones that added an action at the root itself: iterations spent trying a root action for the first time.</param>
/// <param name="TerminalInTree">Iterations that reached a finished game (or a position with nothing legal) inside the tree and so expanded nothing.</param>
/// <param name="ExpansionDepthSum">The sum over expansions of the depth they happened at (0 is the root).</param>
/// <param name="MaxDepth">The deepest tree path of any iteration, in actions.</param>
/// <param name="BranchingSum">The legal actions summed over every tree position visited, and how many such positions there were (`BranchingCount`).</param>
/// <param name="RolloutSteps">Decisions played past the tree, summed over every iteration.</param>
/// <param name="RolloutCutoffs">Rollouts stopped at the depth limit with the game still going, so judged by the evaluation function rather than played out.</param>
/// <param name="RolloutTerminals">Rollouts that ended in a finished game.</param>
/// <param name="RolloutBranchingSum">The legal actions summed over every rollout decision, and how many there were (`RolloutBranchingCount`).</param>
/// <param name="ChosenShare">The chosen action's share of all root visits.</param>
/// <param name="VisitEntropy">The entropy of the root visits over the legal actions, from 0 (all on one action) to 1 (spread evenly).</param>
/// <param name="Agreement">The share of the trees whose own most visited root action was the chosen one.</param>
/// <param name="ChosenMean">The chosen action's mean value for the searching player (0 to 1).</param>
/// <param name="ValueGap">The best mean value among visited root actions minus the second best: how clear the preference was.</param>
/// <param name="ResultSum">The sum over iterations of the value each one gave the searching player (a finished game's result, or the evaluation).</param>
/// <param name="PriorOfChosen">With a prior: the probability the prior gave the chosen root action (0 without one).</param>
/// <param name="PriorEntropy">With a prior: the entropy of the root's prior from 0 (all on one action) to 1 (even); 0 without one.</param>
public sealed record MctsSearchStats(int Determinizations, int RootTried, long ExpansionIterations, long RootExpansionIterations, long TerminalInTree, long ExpansionDepthSum, int MaxDepth,
    long BranchingSum, long BranchingCount, long RolloutSteps, long RolloutCutoffs, long RolloutTerminals, long RolloutBranchingSum, long RolloutBranchingCount,
    double ChosenShare, double VisitEntropy, double Agreement, double ChosenMean, double ValueGap, double ResultSum, SearchTime Time, double PriorOfChosen = 0, double PriorEntropy = 0)
{
    public MctsSearchStats WithoutTiming() => this with { Time = Time.WithoutTiming() };
}

/// <summary>
/// One decision of a search agent as it was made: which one it was, the turn, whether it answered a choice or picked an action, how many legal answers there were and what the search found
/// (`Report` is null when there was only one legal answer and so nothing to search).
/// </summary>
/// <param name="Decision">Counts every decision the agent made after setup, forced ones included, from 0.</param>
/// <param name="Source">`action` for a move of the turn, `choice` for the answer to a pending choice.</param>
/// <param name="ChoiceKind">The kind of the pending choice (`Select`, `Distribute`, ...); null for an action.</param>
/// <param name="Chosen">The answer that was given.</param>
public sealed record MctsDecisionRecord(int Decision, int Turn, string Source, string? ChoiceKind, int Legal, MctsSearchReport? Report, PlayerAction? Chosen = null);

/// <summary>Told about every decision a search agent makes, after it is made. It cannot change the decision: the search has finished by then and draws nothing from it.</summary>
public delegate void MctsObserver(MctsDecisionRecord record);

/// <summary>What one iteration did. Filled while it runs and added to the tree's totals only if it finished, so an iteration the engine refused is not counted half way.</summary>
internal struct IterationStats
{
    public bool Expanded, TerminalInTree, RolloutCutoff;
    public int ExpandDepth, TreeDepth;
    public long BranchingSum; public int BranchingCount;
    public int RolloutSteps; public long RolloutBranchingSum; public int RolloutBranchingCount;
    public double Result;
    public long ForkTicks, TreeTicks, RolloutTicks, EvalTicks;
}

/// <summary>The totals of one tree's finished iterations.</summary>
internal sealed class TreeStats
{
    public long Iterations, Expansions, RootExpansions, TerminalInTree, ExpansionDepthSum, BranchingSum, BranchingCount, RolloutSteps, RolloutCutoffs, RolloutTerminals, RolloutBranchingSum, RolloutBranchingCount;
    public int MaxDepth;
    public double ResultSum;
    public long ForkTicks, TreeTicks, RolloutTicks, EvalTicks;

    public void Add(in IterationStats it)
    {
        Iterations++;
        if (it.Expanded) { Expansions++; ExpansionDepthSum += it.ExpandDepth; if (it.ExpandDepth == 0) RootExpansions++; }
        if (it.TerminalInTree) TerminalInTree++;
        MaxDepth = Math.Max(MaxDepth, it.TreeDepth);
        BranchingSum += it.BranchingSum; BranchingCount += it.BranchingCount;
        RolloutSteps += it.RolloutSteps; RolloutBranchingSum += it.RolloutBranchingSum; RolloutBranchingCount += it.RolloutBranchingCount;
        if (it.RolloutCutoff) RolloutCutoffs++; else RolloutTerminals++;
        ResultSum += it.Result;
        ForkTicks += it.ForkTicks; TreeTicks += it.TreeTicks; RolloutTicks += it.RolloutTicks; EvalTicks += it.EvalTicks;
    }

    public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
