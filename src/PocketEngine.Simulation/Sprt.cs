namespace PocketEngine.Simulation;

public enum SprtTest
{
    /// <summary>"Is the candidate better?" H0: its score is 50%. H1: it is 50% + margin. Accepting H1 means it is better by about the margin.</summary>
    Better,
    /// <summary>"Is the candidate no worse?" H0: its score is 50% - margin. H1: it is 50%. Accepting H1 means it is not worse than the baseline by more than about the margin.</summary>
    NotWorse,
}

public enum SprtDecision { Continue, AcceptH1, AcceptH0, Inconclusive }

/// <param name="Margin">The score difference the test is about, in score points (0.05 is five points).</param>
/// <param name="Alpha">The chance of accepting H1 when H0 is true.</param>
/// <param name="Beta">The chance of accepting H0 when H1 is true.</param>
/// <param name="MinRounds">No decision is taken before this many rounds are complete: the normal approximation is poor on a handful of pairs.</param>
/// <param name="MaxRounds">The test stops here, undecided.</param>
public sealed record SprtParameters(SprtTest Test = SprtTest.Better, double Margin = 0.05, double Alpha = 0.05, double Beta = 0.05, int MinRounds = 2, int MaxRounds = 20)
{
    [System.Text.Json.Serialization.JsonIgnore] public double Mu0 => Test == SprtTest.Better ? 0.5 : 0.5 - Margin;
    [System.Text.Json.Serialization.JsonIgnore] public double Mu1 => Test == SprtTest.Better ? 0.5 + Margin : 0.5;
    /// <summary>At or below this log-likelihood ratio, H0 is accepted.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public double LowerBound => Math.Log(Beta / (1 - Alpha));
    /// <summary>At or above this, H1 is accepted.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public double UpperBound => Math.Log((1 - Beta) / Alpha);

    public void Validate()
    {
        if (!(Margin > 0 && Margin < 0.5)) throw new ArgumentException("The margin must be above 0 and below 0.5 (score points: 0.05 is five points)");
        if (!(Alpha > 0 && Alpha < 0.5) || !(Beta > 0 && Beta < 0.5)) throw new ArgumentException("Alpha and beta must be above 0 and below 0.5");
        if (MinRounds < 1) throw new ArgumentException("MinRounds must be at least 1");
        if (MaxRounds < MinRounds) throw new ArgumentException("MaxRounds must be at least MinRounds");
    }
}

/// <summary>One look at the evidence, after a complete round: the pairs so far, their mean score and variance, and the log-likelihood ratio.</summary>
public sealed record SprtLook(int Round, int Pairs, double Mean, double Variance, double Llr);

public sealed record SprtOutcome(SprtDecision Decision, IReadOnlyList<SprtLook> Looks);

/// <summary>
/// The sequential probability ratio test over pairs of games. The unit is a pair (one seed, played from both seats): its score for the candidate is the mean of its two games, 0 to 1 in steps of a quarter.
/// With N pairs of mean score m and variance v, the log-likelihood ratio of H1 (mean mu1) against H0 (mean mu0) is approximated by N (mu1 - mu0) (m - (mu0 + mu1) / 2) / v, the normal approximation
/// engine-testing frameworks use for pairs of games. The test accepts H1 at or above ln((1 - beta) / alpha), H0 at or below ln(beta / (1 - alpha)), and otherwise goes on, up to MaxRounds.
/// Looks happen only at the end of a complete round, and only from MinRounds on. A variance floor keeps a run of identical pairs from dividing by zero.
/// </summary>
public static class Sprt
{
    public const double VarianceFloor = 1e-3;

    public static double Llr(int pairs, double mean, double variance, SprtParameters p) =>
        pairs * (p.Mu1 - p.Mu0) * (mean - (p.Mu0 + p.Mu1) / 2) / Math.Max(variance, VarianceFloor);

    /// <summary>The pair scores of each complete round, in order. The decision is the first look that crosses a bound; with none, `Continue` while rounds remain and `Inconclusive` once MaxRounds are in.</summary>
    public static SprtOutcome Evaluate(IReadOnlyList<IReadOnlyList<double>> roundScores, SprtParameters p)
    {
        p.Validate();
        var looks = new List<SprtLook>();
        var all = new List<double>();
        for (int r = 0; r < roundScores.Count && r < p.MaxRounds; r++)
        {
            all.AddRange(roundScores[r]);
            if (r + 1 < p.MinRounds) continue;
            double mean = Stats.Mean(all), v = Stats.Variance(all), llr = Llr(all.Count, mean, v, p);
            var look = new SprtLook(r + 1, all.Count, mean, v, llr);
            looks.Add(look);
            if (llr >= p.UpperBound) return new SprtOutcome(SprtDecision.AcceptH1, looks);
            if (llr <= p.LowerBound) return new SprtOutcome(SprtDecision.AcceptH0, looks);
        }
        return new SprtOutcome(roundScores.Count >= p.MaxRounds ? SprtDecision.Inconclusive : SprtDecision.Continue, looks);
    }
}
