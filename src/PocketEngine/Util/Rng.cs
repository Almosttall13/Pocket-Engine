namespace PocketEngine.Util;

/// <summary>
/// Deterministic PRNG (mulberry32, ported bit-for-bit from the JS engine).
/// The engine never calls a non-seeded random source for anything that
/// affects game state (shuffling, coin flips, random energy generation) so
/// that a (seed + action log) pair can always be replayed exactly. This is
/// the default IRandomProvider implementation; see IRandomProvider for why
/// the rest of the engine depends on the interface, not this concrete type.
/// </summary>
public sealed class Rng : IRandomProvider
{
    private uint _state;

    public Rng(long seed = 1)
    {
        _state = FoldSeed(seed);
    }

    /// <summary>
    /// The 32-bit generator state a seed starts from. mulberry32 has only 32 bits of state, so a 64-bit seed cannot be kept whole; what matters is that seeds
    /// that differ ONLY in their upper 32 bits no longer silently start the same stream (the old `(uint)seed` made 1 and 2^32+1 identical).
    /// Every seed a 32-bit integer can hold - signed or unsigned, so every seed any existing test, save or log uses - maps exactly as before. A wider seed has
    /// its upper half multiplied by an odd constant (a bijection on 32 bits, so nearby upper halves stay distinct) and mixed into the lower half.
    /// </summary>
    internal static uint FoldSeed(long seed)
    {
        uint low = unchecked((uint)seed);
        if (seed >= int.MinValue && seed <= uint.MaxValue) return low;
        uint high = unchecked((uint)(seed >> 32));
        return low ^ unchecked(high * 0x9E3779B1u);
    }

    /// <summary>Returns a float in [0, 1).</summary>
    public double Next()
    {
        unchecked
        {
            _state += 0x6d2b79f5;
            uint t = _state;
            t = MulImul(t ^ (t >> 15), t | 1);
            t ^= t + MulImul(t ^ (t >> 7), t | 61);
            return ((t ^ (t >> 14)) & 0xFFFFFFFF) / 4294967296.0;
        }
    }

    private static uint MulImul(uint a, uint b) => unchecked(a * b);

    /// <summary>Integer in [0, maxExclusive).</summary>
    public int IntRange(int maxExclusive) => (int)Math.Floor(Next() * maxExclusive);

    /// <summary>True with the given probability (0..1).</summary>
    public bool Chance(double probability) => Next() < probability;

    /// <summary>Fisher-Yates shuffle, returns a new list.</summary>
    public List<T> Shuffle<T>(IReadOnlyList<T> source)
    {
        var arr = new List<T>(source);
        for (int i = arr.Count - 1; i > 0; i--)
        {
            int j = IntRange(i + 1);
            (arr[i], arr[j]) = (arr[j], arr[i]);
        }
        return arr;
    }

    public T Pick<T>(IReadOnlyList<T> source) => source[IntRange(source.Count)];

    public string Algorithm => "mulberry32";

    /// <summary>1: Fisher-Yates from the end with IntRange(i + 1); Chance is Next() &lt; p.</summary>
    public int AlgorithmVersion => 1;

    /// <summary>The 32-bit state in decimal. A mulberry32 stream is fully determined by it.</summary>
    public string Snapshot() => _state.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public IRandomProvider Fork() => new Rng { _state = _state };

    public void Restore(string snapshot)
    {
        if (!uint.TryParse(snapshot, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var state))
            throw new FormatException($"Not a Rng snapshot: '{snapshot}'");
        _state = state;
    }
}
