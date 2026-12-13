using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>
/// When each feedback cue (a card moment: a hit, a heal, a Knockout, coins) was first shown, per match (invariant 5). A cue shows from when
/// the table first draws it, at most once per (session, event sequence), and its time keeps running across redraws and language changes:
/// a redraw asks the ledger again and gets the first time back. Another match starts a fresh ledger. Timed by a <see cref="TimeProvider"/>,
/// so tests can move the clock.
/// </summary>
public sealed class FeedbackLedger
{
    private readonly TimeProvider _clock;
    private readonly long _origin;
    private readonly Dictionary<int, long> _shown = [];
    private SessionId? _session;
    public FeedbackLedger(TimeProvider? clock = null) { _clock = clock ?? TimeProvider.System; _origin = _clock.GetTimestamp(); }

    /// <summary>Milliseconds on the ledger's clock now.</summary>
    public long Now => (long)_clock.GetElapsedTime(_origin).TotalMilliseconds;

    /// <summary>The match the ledger counts for; null before the first cue.</summary>
    public SessionId? Session => _session;

    /// <summary>
    /// When the cue <paramref name="sequence"/> of <paramref name="session"/> was first shown (milliseconds on <see cref="Now"/>'s clock), and
    /// whether this call is that first showing. A different session clears what was shown before.
    /// </summary>
    public (long Start, bool First) Show(SessionId session, int sequence)
    {
        Enter(session);
        if (_shown.TryGetValue(sequence, out long start)) return (start, false);
        start = Now; _shown[sequence] = start;
        return (start, true);
    }

    /// <summary>Counts for <paramref name="session"/> from now on; true when it is another match than before (what was shown is forgotten).</summary>
    public bool Enter(SessionId session)
    {
        if (_session == session) return false;
        _session = session; _shown.Clear();
        return true;
    }

    /// <summary>Whether the cue has been shown in this ledger's current match.</summary>
    public bool Seen(SessionId session, int sequence) => _session == session && _shown.ContainsKey(sequence);

    /// <summary>Whether the cue, first shown at <paramref name="start"/>, is still within <paramref name="time"/> now.</summary>
    public bool Live(long start, TimeSpan time) => Now - start < (long)time.TotalMilliseconds;

    /// <summary>Forgets every match (a table without a live session shows no cues).</summary>
    public void Clear() { _session = null; _shown.Clear(); }
}
