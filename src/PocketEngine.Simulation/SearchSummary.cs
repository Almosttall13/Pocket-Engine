using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.Actions;
using PocketEngine.Ai.Mcts;

namespace PocketEngine.Simulation;

/// <summary>
/// What a search agent's decisions in one game (or in many, added together) say about how it searched: counts and sums, so they add up and any ratio can be taken later (the report does).
/// Every field but the times is a function of the game and the iteration budget, so it is the same on every run and every thread count; the times are measured.
/// </summary>
public sealed record SearchSummary
{
    /// <summary>Decisions that were searched (more than one legal answer), and the decisions with a single legal answer (nothing to search).</summary>
    public long Decisions { get; init; }
    public long Forced { get; init; }
    /// <summary>Of the searched decisions, the answers to pending choices (the rest were actions of the turn).</summary>
    public long ChoiceDecisions { get; init; }
    public long Iterations { get; init; }
    public long Failed { get; init; }
    public long Determinizations { get; init; }
    public long RootLegalSum { get; init; }
    public long RootTriedSum { get; init; }
    public long ExpansionIterations { get; init; }
    public long RootExpansionIterations { get; init; }
    public long TerminalInTree { get; init; }
    public long ExpansionDepthSum { get; init; }
    public int MaxDepth { get; init; }
    public long BranchingSum { get; init; }
    public long BranchingCount { get; init; }
    public long RolloutSteps { get; init; }
    public long RolloutCutoffs { get; init; }
    public long RolloutTerminals { get; init; }
    public long RolloutBranchingSum { get; init; }
    public long RolloutBranchingCount { get; init; }
    public long States { get; init; }
    public long Merges { get; init; }
    public double ChosenShareSum { get; init; }
    public double VisitEntropySum { get; init; }
    public double AgreementSum { get; init; }
    public double ChosenMeanSum { get; init; }
    public double ValueGapSum { get; init; }
    public double ResultSum { get; init; }
    /// <summary>The decisions made with a prior, and the sums of the prior of the chosen action and of the prior's entropy over them (see <see cref="MctsSearchStats"/>).</summary>
    public long PriorDecisions { get; init; }
    public double PriorOfChosenSum { get; init; }
    public double PriorEntropySum { get; init; }
    public double SamplingMs { get; init; }
    public double ForkMs { get; init; }
    public double TreeMs { get; init; }
    public double RolloutMs { get; init; }
    public double EvaluationMs { get; init; }
    public double WallMs { get; init; }

    public static SearchSummary From(IEnumerable<MctsDecisionRecord> decisions) =>
        decisions.Aggregate(new SearchSummary(), (acc, d) => acc.Add(d));

    /// <summary>This summary with one more decision counted in.</summary>
    public SearchSummary Add(MctsDecisionRecord d)
    {
        if (d.Report?.Stats is not { } st) return this with { Forced = Forced + 1 };
        var r = d.Report;
        return this with
        {
            Decisions = Decisions + 1, ChoiceDecisions = ChoiceDecisions + (d.Source == "choice" ? 1 : 0), Iterations = Iterations + r.Iterations, Failed = Failed + r.Failed,
            Determinizations = Determinizations + st.Determinizations, RootLegalSum = RootLegalSum + d.Legal, RootTriedSum = RootTriedSum + st.RootTried,
            ExpansionIterations = ExpansionIterations + st.ExpansionIterations, RootExpansionIterations = RootExpansionIterations + st.RootExpansionIterations, TerminalInTree = TerminalInTree + st.TerminalInTree,
            ExpansionDepthSum = ExpansionDepthSum + st.ExpansionDepthSum, MaxDepth = Math.Max(MaxDepth, st.MaxDepth), BranchingSum = BranchingSum + st.BranchingSum, BranchingCount = BranchingCount + st.BranchingCount,
            RolloutSteps = RolloutSteps + st.RolloutSteps, RolloutCutoffs = RolloutCutoffs + st.RolloutCutoffs, RolloutTerminals = RolloutTerminals + st.RolloutTerminals,
            RolloutBranchingSum = RolloutBranchingSum + st.RolloutBranchingSum, RolloutBranchingCount = RolloutBranchingCount + st.RolloutBranchingCount, States = States + r.States, Merges = Merges + r.Merges,
            ChosenShareSum = ChosenShareSum + st.ChosenShare, VisitEntropySum = VisitEntropySum + st.VisitEntropy, AgreementSum = AgreementSum + st.Agreement, ChosenMeanSum = ChosenMeanSum + st.ChosenMean,
            ValueGapSum = ValueGapSum + st.ValueGap, ResultSum = ResultSum + st.ResultSum,
            PriorDecisions = PriorDecisions + (st.PriorEntropy > 0 || st.PriorOfChosen > 0 ? 1 : 0), PriorOfChosenSum = PriorOfChosenSum + st.PriorOfChosen, PriorEntropySum = PriorEntropySum + st.PriorEntropy,
            SamplingMs = SamplingMs + st.Time.SamplingMs, ForkMs = ForkMs + st.Time.ForkMs, TreeMs = TreeMs + st.Time.TreeMs, RolloutMs = RolloutMs + st.Time.RolloutMs,
            EvaluationMs = EvaluationMs + st.Time.EvaluationMs, WallMs = WallMs + st.Time.WallMs,
        };
    }

    /// <summary>The sum of two summaries.</summary>
    public SearchSummary Plus(SearchSummary o) => new()
    {
        Decisions = Decisions + o.Decisions, Forced = Forced + o.Forced, ChoiceDecisions = ChoiceDecisions + o.ChoiceDecisions, Iterations = Iterations + o.Iterations, Failed = Failed + o.Failed,
        Determinizations = Determinizations + o.Determinizations, RootLegalSum = RootLegalSum + o.RootLegalSum, RootTriedSum = RootTriedSum + o.RootTriedSum,
        ExpansionIterations = ExpansionIterations + o.ExpansionIterations, RootExpansionIterations = RootExpansionIterations + o.RootExpansionIterations, TerminalInTree = TerminalInTree + o.TerminalInTree,
        ExpansionDepthSum = ExpansionDepthSum + o.ExpansionDepthSum, MaxDepth = Math.Max(MaxDepth, o.MaxDepth), BranchingSum = BranchingSum + o.BranchingSum, BranchingCount = BranchingCount + o.BranchingCount,
        RolloutSteps = RolloutSteps + o.RolloutSteps, RolloutCutoffs = RolloutCutoffs + o.RolloutCutoffs, RolloutTerminals = RolloutTerminals + o.RolloutTerminals,
        RolloutBranchingSum = RolloutBranchingSum + o.RolloutBranchingSum, RolloutBranchingCount = RolloutBranchingCount + o.RolloutBranchingCount, States = States + o.States, Merges = Merges + o.Merges,
        ChosenShareSum = ChosenShareSum + o.ChosenShareSum, VisitEntropySum = VisitEntropySum + o.VisitEntropySum, AgreementSum = AgreementSum + o.AgreementSum, ChosenMeanSum = ChosenMeanSum + o.ChosenMeanSum,
        ValueGapSum = ValueGapSum + o.ValueGapSum, ResultSum = ResultSum + o.ResultSum,
        PriorDecisions = PriorDecisions + o.PriorDecisions, PriorOfChosenSum = PriorOfChosenSum + o.PriorOfChosenSum, PriorEntropySum = PriorEntropySum + o.PriorEntropySum,
        SamplingMs = SamplingMs + o.SamplingMs, ForkMs = ForkMs + o.ForkMs, TreeMs = TreeMs + o.TreeMs, RolloutMs = RolloutMs + o.RolloutMs, EvaluationMs = EvaluationMs + o.EvaluationMs, WallMs = WallMs + o.WallMs,
    };

    /// <summary>The same summary with every measured time zeroed: what two runs of one game must agree on.</summary>
    public SearchSummary WithoutTiming() => this with { SamplingMs = 0, ForkMs = 0, TreeMs = 0, RolloutMs = 0, EvaluationMs = 0, WallMs = 0 };
}

/// <summary>One root action of a logged decision: the action as the wire format writes it, how often the search visited it, its mean value for the searching player and, with a prior, the prior's probability for it.</summary>
public sealed record SearchLogRoot(string Action, int Visits, double Mean, double Prior = 0);

/// <summary>
/// One decision of a search agent, as one line of `search.jsonl` (written with `tournament run --search-log`): which game, seat and decision it was, what was asked, the answer, and what the search found.
/// A decision with a single legal answer has no `Stats` and no `Top`. The key of a line is (`Game`, `Seat`, `Decision`).
/// </summary>
public sealed record SearchLogLine(string Game, string Seat, string Agent, int Decision, int Turn, string Source, string? ChoiceKind, int Legal, string? Chosen,
    int Iterations, int Failed, int States, int Merges, MctsSearchStats? Stats, List<SearchLogRoot> Top)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>How many of the most visited root actions a line keeps.</summary>
    public const int TopRoots = 6;

    public static SearchLogLine From(string game, string seat, string agent, MctsDecisionRecord d)
    {
        var top = d.Report == null ? new List<SearchLogRoot>()
            : d.Report.Root.OrderByDescending(x => x.Visits).ThenByDescending(x => x.MeanValue).Take(TopRoots).Select(x => new SearchLogRoot(ActionJson.Serialize(x.Action), x.Visits, x.MeanValue, x.Prior)).ToList();
        return new SearchLogLine(game, seat, agent, d.Decision, d.Turn, d.Source, d.ChoiceKind, d.Legal, d.Chosen == null ? null : ActionJson.Serialize(d.Chosen),
            d.Report?.Iterations ?? 0, d.Report?.Failed ?? 0, d.Report?.States ?? 0, d.Report?.Merges ?? 0, d.Report?.Stats, top);
    }

    public SearchLogLine WithoutTiming() => this with { Stats = Stats?.WithoutTiming() };

    // A record compares a list by reference, which would make two identical lines unequal; compare the roots by value.
    public bool Equals(SearchLogLine? o) =>
        o != null && Game == o.Game && Seat == o.Seat && Agent == o.Agent && Decision == o.Decision && Turn == o.Turn && Source == o.Source && ChoiceKind == o.ChoiceKind && Legal == o.Legal && Chosen == o.Chosen &&
        Iterations == o.Iterations && Failed == o.Failed && States == o.States && Merges == o.Merges && Equals(Stats, o.Stats) && Top.SequenceEqual(o.Top);

    public override int GetHashCode() => HashCode.Combine(Game, Seat, Decision, Turn, Legal, Chosen, Iterations, Top.Count);

    public string ToJsonLine() => JsonSerializer.Serialize(this, Options);

    public static SearchLogLine Parse(string line) => JsonSerializer.Deserialize<SearchLogLine>(line, Options) ?? throw new JsonException("empty search log line");
}
