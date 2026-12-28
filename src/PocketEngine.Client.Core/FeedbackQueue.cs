using System.Collections.Immutable;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>How long each kind of feedback stays on the table, and how long a wait lasts before the table says so.</summary>
/// <param name="Moment">A card moment (a hit, a heal, a Knockout, coins) on its card.</param>
/// <param name="Coin">The banner that says who goes first, from the deal.</param>
/// <param name="Reveal">The banner that says the boards are revealed, when setup ends.</param>
/// <param name="FirstTurn">The banner that lists what the ruleset does not let you do on your first turn.</param>
/// <param name="ErrorNotice">The notice of an unexpected failure (LIF-4).</param>
/// <param name="WaitingDelay">How long the engine must work for the opponent before "Waiting for opponent…" shows, so a quick answer, or the rest between
/// two moves of its cards, does not flash it: that rest is 0.9 seconds, and a phone needs a little longer.</param>
public sealed record FeedbackTimings(TimeSpan Moment, TimeSpan Coin, TimeSpan Reveal, TimeSpan FirstTurn, TimeSpan ErrorNotice, TimeSpan WaitingDelay)
{
    /// <summary>The times the table uses in play.</summary>
    public static FeedbackTimings Default { get; } = new(TimeSpan.FromMilliseconds(1800), TimeSpan.FromMilliseconds(1800), TimeSpan.FromMilliseconds(1200),
        TimeSpan.FromMilliseconds(2600), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(2));
}

/// <summary>The match-start banners, at most one on screen at a time.</summary>
public enum FeedbackBanner { Coin, Reveal, FirstTurn }

/// <summary>
/// What feedback the table shows now (Milestone 4 B4): card moments, the match-start banners (coin, reveal, first turn), the waiting pill and the
/// error notice. Moments are keyed by (session, event sequence) through the scene's <see cref="FeedbackLedger"/>, so each shows once and its time
/// keeps running across redraws (invariant 5); banners are keyed by session, so each match shows each banner at most once. Everything is timed by
/// the ledger's <see cref="TimeProvider"/>: the presenter asks again when a remaining time runs out, and tests move the clock.
/// Single-threaded: the table calls it on the UI thread.
/// </summary>
public sealed class FeedbackQueue
{
    private readonly FeedbackLedger _ledger;
    private readonly List<(CardMomentPresentation Moment, long Start)> _moments = [];
    private SessionId? _coinSession, _setupSeen, _revealSession, _firstTurnSession, _firstTurnPending;
    private long _coinStart = long.MinValue / 2, _revealStart = long.MinValue / 2, _firstTurnStart = long.MinValue / 2;
    private long _busySince = -1, _notice, _noticeStart;
    private bool _waiting;

    public FeedbackQueue(FeedbackLedger ledger, FeedbackTimings? timings = null) { _ledger = ledger; Timings = timings ?? FeedbackTimings.Default; }

    public FeedbackTimings Timings { get; }
    /// <summary>Milliseconds on the ledger's clock now.</summary>
    public long Now => _ledger.Now;
    private static long Ms(TimeSpan time) => (long)time.TotalMilliseconds;

    // ----- Card moments -----

    /// <summary>
    /// The moments to show for a publication, each with when it was first shown, oldest first. A moment shows from when the table first draws it;
    /// drawn again (a language change) it takes the new publication's copy. Moments whose time is up are dropped. A table that is not live (the
    /// start screen's preview, a read-only match) shows none.
    /// </summary>
    public IReadOnlyList<(CardMomentPresentation Moment, long Start)> Moments(SessionId session, ImmutableArray<CardMomentPresentation> moments, bool live)
    {
        if (!live) { _moments.Clear(); return []; }
        if (_ledger.Enter(session)) _moments.Clear();
        foreach (var moment in moments)
        {
            var (start, first) = _ledger.Show(session, moment.EventSequence);
            if (first) _moments.Add((moment, start));
            else if (_moments.FindIndex(m => m.Moment.EventSequence == moment.EventSequence) is int index and >= 0) _moments[index] = (moment, _moments[index].Start);
        }
        long now = Now, time = Ms(Timings.Moment);
        _moments.RemoveAll(m => now - m.Start >= time);
        return [.. _moments];
    }

    /// <summary>
    /// A moment that card motion shows now, in its place in the chain (Milestone 7 A3). The board the cards come to rest on shows it for the time it has left, and not
    /// from the start again. A Knock Out, a hit and a heal have been played out by then.
    /// </summary>
    public void Played(SessionId session, CardMomentPresentation moment)
    {
        if (_ledger.Enter(session)) _moments.Clear();
        var (start, first) = _ledger.Show(session, moment.EventSequence);
        if (first && moment.Kind is not (CardMomentKind.Knockout or CardMomentKind.Hit or CardMomentKind.Heal)) _moments.Add((moment, start));
    }

    /// <summary>Milliseconds a moment first shown at <paramref name="start"/> has left on screen (0 once it is over).</summary>
    public long MomentRemaining(long start) => Math.Max(0, Ms(Timings.Moment) - (Now - start));

    /// <summary>
    /// Milliseconds the result still waits, so that the hit or Knock Out that ended the match is seen on the board first. Nothing on a card ends a match that
    /// was conceded, so its result does not wait.
    /// </summary>
    public long ResultRemaining(ResultPresentation result) =>
        result.Reason == WinReason.Concede || _moments.Count == 0 ? 0 : _moments.Max(m => MomentRemaining(m.Start));

    // ----- Match-start banners -----

    /// <summary>
    /// Follows the match through its start. While a live match is in setup the coin banner starts (once per match); when the same match leaves
    /// setup the reveal banner starts and ends the coin banner; your first turn's banner starts once the reveal has ended (at once when there was
    /// none), and only when <paramref name="firstTurnLimits"/> (the engine reports limits on this turn for you). Returns true when this call started
    /// the first-turn banner, so the presenter keeps its text.
    /// </summary>
    public bool Observe(SessionId session, bool live, bool setup, bool firstTurnLimits)
    {
        long now = Now;
        if (_firstTurnPending is { } pending && !Running(_revealStart, Timings.Reveal))
        {
            _firstTurnPending = null;
            // Your first turn began under the reveal: its banner follows now, on the table as it is.
            if (pending == session && live && firstTurnLimits) { StartFirstTurn(session); return true; }
        }
        if (live && setup)
        {
            _setupSeen = session;
            if (_coinSession != session) { _coinSession = session; _coinStart = now; }
        }
        else if (live && _setupSeen == session && _revealSession != session)
        {
            // The same match just left setup: both boards turn face up now, and the reveal replaces a coin banner that is still up.
            _revealSession = session; _revealStart = now; _coinStart = long.MinValue / 2;
        }
        if (live && _setupSeen == session && _firstTurnSession != session && _firstTurnPending == null && firstTurnLimits)
        {
            if (_revealSession == session && Running(_revealStart, Timings.Reveal)) _firstTurnPending = session;
            else { StartFirstTurn(session); return true; }
        }
        return false;
    }

    private void StartFirstTurn(SessionId session) { _firstTurnSession = session; _firstTurnStart = Now; }
    private bool Running(long start, TimeSpan time) => Now - start < Ms(time);

    /// <summary>The banner on screen now for <paramref name="session"/> and how many milliseconds it has left; null when none is up.</summary>
    public (FeedbackBanner Banner, long Remaining)? Banner(SessionId session)
    {
        long now = Now;
        if (_coinSession == session && Running(_coinStart, Timings.Coin)) return (FeedbackBanner.Coin, Ms(Timings.Coin) - (now - _coinStart));
        if (_revealSession == session && Running(_revealStart, Timings.Reveal)) return (FeedbackBanner.Reveal, Ms(Timings.Reveal) - (now - _revealStart));
        if (_firstTurnSession == session && Running(_firstTurnStart, Timings.FirstTurn)) return (FeedbackBanner.FirstTurn, Ms(Timings.FirstTurn) - (now - _firstTurnStart));
        return null;
    }

    /// <summary>Whether a first-turn banner waits for the reveal to end.</summary>
    public bool FirstTurnPending => _firstTurnPending != null;

    // ----- Waiting -----

    /// <summary>
    /// The engine is (or is not) working for the opponent with nothing for you to answer. Returns whether "Waiting for opponent…" shows: only once
    /// the wait has lasted <see cref="FeedbackTimings.WaitingDelay"/>, and not after it ends.
    /// </summary>
    public bool Waiting(bool busy)
    {
        if (!busy) { _busySince = -1; _waiting = false; return false; }
        if (_busySince < 0) _busySince = Now;
        if (!_waiting && Now - _busySince >= Ms(Timings.WaitingDelay)) _waiting = true;
        return _waiting;
    }

    /// <summary>Whether the waiting pill is up.</summary>
    public bool WaitingShown => _waiting;

    /// <summary>Something else took the table's attention (a choice, the result): the pill goes until the wait is seen again.</summary>
    public void WaitingInterrupted() => _waiting = false;

    // ----- Error notice -----

    /// <summary>A new failure notice: it replaces any before it. Returns its number, which <see cref="NoticeLive"/> takes.</summary>
    public long Notice() { _noticeStart = Now; return ++_notice; }

    /// <summary>Whether notice <paramref name="number"/> is the latest and its time is not up.</summary>
    public bool NoticeLive(long number) => number == _notice && Running(_noticeStart, Timings.ErrorNotice);

    /// <summary>Milliseconds the latest notice has left.</summary>
    public long NoticeRemaining => Math.Max(0, Ms(Timings.ErrorNotice) - (Now - _noticeStart));
}
