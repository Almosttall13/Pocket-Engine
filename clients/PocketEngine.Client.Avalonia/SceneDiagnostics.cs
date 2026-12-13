using Avalonia.Threading;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The scene's startup instrumentation (Milestone 4 B2, TD-15), out of the view: the startup markers, the measure, arrange and build time per
/// startup phase (loading, preview, live), and the one-off scene and session log lines. The coordinator calls it at the state machine's
/// transitions; the view only times its layout through it. Diagnostics only: nothing here changes what the table shows or admits.
/// </summary>
internal sealed class SceneDiagnostics : ISceneObserver
{
    private const int Loading = 0, Preview = 1, Live = 2;
    private readonly double[] _measures = new double[3], _arranges = new double[3], _builds = new double[3];
    private readonly int[] _measureCounts = new int[3], _arrangeCounts = new int[3];
    private bool _previewLogged, _liveLogged, _installedLogged, _newMatchReadyLogged;
    private SessionId? _boundSession;
    private readonly Func<bool> _hasModel, _started;
    /// <param name="hasModel">Whether the view has a publication on screen.</param>
    /// <param name="started">Whether a match has been started (the live phase).</param>
    public SceneDiagnostics(Func<bool> hasModel, Func<bool> started) { _hasModel = hasModel; _started = started; }
    /// <summary>Which startup phase time is counted for: no model yet, the start screen's preview, or a started match.</summary>
    private int CurrentPhase => !_hasModel() ? Loading : _started() ? Live : Preview;

    /// <summary>Whether the startup measurement is over (the first live input was laid out): timing stops.</summary>
    public bool Done => _liveLogged;

    public void Constructing() => StartupTrace.Mark("view-constructor-enter");
    public void Constructed() => StartupTrace.Mark("view-constructor-exit");

    public void SurfaceChanged(SurfaceState from, SurfaceState to)
    {
        if (to == SurfaceState.Loading) StartupTrace.Mark("view-attached");
    }

    public void PhaseChanged(MatchPhase from, MatchPhase to, bool expected)
    {
        // A move the transition table does not list is worth a line: the table still follows the session.
        if (!expected) Console.WriteLine($"PocketEngine.Scene unexpected phase move: {from} -> {to}");
    }

    /// <summary>The content task finished (loaded or not), before the surface moves on.</summary>
    public void ContentObserved() => StartupTrace.Mark("view-content-observed");

    /// <summary>Runs a measure or arrange pass, timing it for the current startup phase until the measurement is over.</summary>
    public T Measure<T>(Func<T> pass) => Time(pass, _measures, _measureCounts);
    public T Arrange<T>(Func<T> pass) => Time(pass, _arranges, _arrangeCounts);
    private T Time<T>(Func<T> pass, double[] totals, int[] counts)
    {
        if (_liveLogged) return pass();
        int phase = CurrentPhase; long start = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return pass(); }
        finally { totals[phase] += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds; counts[phase]++; }
    }

    /// <summary>A build starts: its start time, or 0 once the measurement is over.</summary>
    public long BuildStarted() => _liveLogged ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>A build finished: the one-off scene line, the session line when a new match is bound, and the build time.</summary>
    public void Built(long start, BattlefieldPresentation model, double resourceMilliseconds)
    {
        if (!_installedLogged) { _installedLogged = true; Console.WriteLine($"PocketEngine.Scene installed; resources/projection: {resourceMilliseconds} ms"); }
        if (_started() && _boundSession != model.SessionId)
        { _boundSession = model.SessionId; Console.WriteLine($"PocketEngine.Session bound: {model.SessionId.Value}; revision: {model.Revision}"); }
        if (start != 0) _builds[CurrentPhase] += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    /// <summary>
    /// A layout pass of the start screen's preview (no match yet): reports the loading and preview phases once. Returns true that first time, so
    /// the coordinator can start the content-only part of a new match's start.
    /// </summary>
    public bool PreviewLaidOut()
    {
        if (_previewLogged) return false;
        _previewLogged = true; Report(Loading, "loading"); Report(Preview, "preview"); StartupTrace.Mark("preview-layout-ready");
        return true;
    }

    /// <summary>A publication was laid out and acknowledged: the first one a player can act on ends the startup measurement.</summary>
    public void Acknowledged(BattlefieldPresentation model, bool admitted)
    {
        if (_liveLogged || !admitted) return;
        // Live input: a match's first decision you can act on, the opening placement of a new match included.
        if (model.Decision?.Opening != null || (model.Player.EnergyZone.Preview != null && model.Opponent.EnergyZone.Preview != null))
        { _liveLogged = true; Report(Live, "live"); StartupTrace.Mark("live-input-ready"); }
    }

    /// <summary>The New match sheet Start opened is up (the startup measurement's second step), once, before any match.</summary>
    public void NewMatchSheetShown(bool started)
    {
        if (started || _newMatchReadyLogged) return;
        _newMatchReadyLogged = true;
        Dispatcher.UIThread.Post(() => StartupTrace.Mark("new-match-ready"), DispatcherPriority.Loaded);
    }

    private void Report(int phase, string name)
    {
        StartupTrace.Stage("scene." + name + ".build", _builds[phase]);
        StartupTrace.Layout(name, _measures[phase], _arranges[phase], _measureCounts[phase], _arrangeCounts[phase]);
    }
}
