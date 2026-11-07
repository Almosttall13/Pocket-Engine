namespace PocketEngine.Util;

/// <summary>
/// The engine's sole abstraction over randomness. Every call that affects
/// game state (shuffling, coin flips, random energy generation, random
/// search picks) goes through this interface rather than a concrete PRNG
/// type, so a caller can substitute a recording/replaying implementation,
/// a fixed-sequence test double, or a different algorithm entirely without
/// RulesEngine or any effect primitive needing to change.
/// </summary>
public interface IRandomProvider
{
    /// <summary>Returns a float in [0, 1).</summary>
    double Next();

    /// <summary>Integer in [0, maxExclusive).</summary>
    int IntRange(int maxExclusive);

    /// <summary>True with the given probability (0..1).</summary>
    bool Chance(double probability);

    /// <summary>Fisher-Yates shuffle, returns a new list.</summary>
    List<T> Shuffle<T>(IReadOnlyList<T> source);

    T Pick<T>(IReadOnlyList<T> source);

    /// <summary>
    /// Everything needed to continue this sequence exactly where it is now, as an opaque string (the PRNG's internal state, a test double's script).
    /// Saved with a game so a restored game draws the same numbers the uninterrupted one would have. The format belongs to the implementation.
    /// </summary>
    string Snapshot();

    /// <summary>Names the algorithm behind this stream ("mulberry32"). Saved with a game: a snapshot only means something to the algorithm that made it.</summary>
    string Algorithm { get; }

    /// <summary>Bumped whenever the algorithm's output for a given state changes (a bug fix to mulberry32, a different shuffle). A save made under another version would replay differently, so it is refused.</summary>
    int AlgorithmVersion { get; }

    /// <summary>A second provider at exactly this point of the same sequence: both draw the same numbers from here on, and neither affects the other. For copying a game (<c>RulesEngine.Fork</c>).</summary>
    IRandomProvider Fork();

    /// <summary>Continues from a string produced by <see cref="Snapshot"/> of the same implementation. Throws FormatException for anything else.</summary>
    void Restore(string snapshot);
}
