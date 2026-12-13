namespace PocketEngine.Client.Core;

/// <summary>
/// What the scene's state machine needs from a session. <see cref="ClientSession"/> is the real one; the portable tests use a fake, so the
/// lifecycle is checked without an engine or a window.
/// </summary>
public interface ISceneSession
{
    /// <summary>The match as the scene sees it now.</summary>
    SceneFacts Facts { get; }
    /// <summary>The stamp of the current publication; null before the first one.</summary>
    DisplayStamp? CurrentStamp { get; }
    /// <summary>The session's admission rule for <paramref name="stamp"/>.</summary>
    AdmissionState Admission(DisplayStamp stamp);
    bool IsTargeting { get; }
    bool Peeking { get; }
    long AttachSurface();
    void DetachSurface(long surface);
    void Acknowledge(long surface, DisplayStamp stamp);
    void Suspend(long surface);
    Task ResumeAsync(long surface);
    Task CancelTargetAsync();
}

/// <summary>
/// Told about the scene's transitions (TD-15): startup markers, logs and counters live in an observer instead of the view. Diagnostics only:
/// an observer changes no state.
/// </summary>
public interface ISceneObserver
{
    /// <summary>The surface moved.</summary>
    void SurfaceChanged(SurfaceState from, SurfaceState to) { }
    /// <summary>The match phase moved; <paramref name="expected"/> is false when the move is not in <see cref="SceneTransitions.Match"/>.</summary>
    void PhaseChanged(MatchPhase from, MatchPhase to, bool expected) { }
    /// <summary>A publication was laid out and acknowledged to the session.</summary>
    void Acknowledged(DisplayStamp stamp, MatchPhase phase, AdmissionState admission) { }
}

/// <summary>
/// The table's lifecycle (Milestone 4 B2, audit §4.3): three small machines the scene coordinator owns. The <b>surface</b> follows the
/// view (<see cref="SceneTransitions.Surface"/>); the <b>match phase</b> is read from the session after every change
/// (<see cref="SceneTransitions.Match"/>); <b>admission</b> is orthogonal to both and keeps the session's exact rule. Tokens scoped to the
/// surface and to each render replace the view's generation counter.
/// <para>Invariants (checked by the portable suite with a fake session and a fake clock):</para>
/// <list type="number">
/// <item>No submission leaves the client unless admission is <see cref="AdmissionState.Admitted"/> for the stamp on screen.</item>
/// <item>Leaving <see cref="SurfaceState.Ready"/>, or another match, cancels any gesture and targeting; overlays of an older publication close.</item>
/// <item>Back takes one step: gesture, then overlay, then targeting, then peeking; never a required choice (<see cref="SceneBack"/>).</item>
/// <item>The same publication keeps inspection, the open drawer and the offer chooser; a new one closes them.</item>
/// <item>Each feedback cue shows at most once per (session, event sequence) and its time keeps running across redraws (<see cref="FeedbackLedger"/>).</item>
/// <item><see cref="MatchPhase.Closed"/> and <see cref="SurfaceState.LoadFailed"/> admit nothing.</item>
/// </list>
/// Single-threaded: the scene calls it on the UI thread.
/// </summary>
public sealed class SceneStateMachine
{
    private ISceneSession? _session;
    private readonly ISceneObserver? _observer;
    private readonly Action<Func<Task>> _run;
    private SceneToken _surfaceToken = SceneToken.None, _renderToken = SceneToken.None;
    private long _surfaceId;
    private readonly List<(MatchPhase From, MatchPhase To)> _unexpected = [];

    /// <param name="session">The live session, or null for a read-only preview table.</param>
    /// <param name="run">Runs a session operation the machine starts (cancelling targeting, resuming) and reports its failure; by default it is only started.</param>
    /// <param name="clock">The feedback ledger's clock.</param>
    public SceneStateMachine(ISceneSession? session, ISceneObserver? observer = null, Action<Func<Task>>? run = null, TimeProvider? clock = null)
    {
        _session = session; _observer = observer; _run = run ?? (operation => _ = operation());
        Feedback = new FeedbackLedger(clock);
    }

    public SurfaceState Surface { get; private set; } = SurfaceState.Detached;
    public MatchPhase Phase { get; private set; } = MatchPhase.NoMatch;
    /// <summary>The live session, or null for a read-only preview.</summary>
    public ISceneSession? Session => _session;
    /// <summary>The session's id for this surface (0 without a session or before the content loaded).</summary>
    public long SurfaceId => _surfaceId;
    /// <summary>Live from attach to detach.</summary>
    public SceneToken SurfaceToken => _surfaceToken;
    /// <summary>
    /// Live while the publication last rendered is the one on screen: until a render of another publication, a suspension, another match,
    /// closing or detach. The same publication drawn again (a choice edit, targeting, a busy change) keeps it, so what was drawn for it stays usable.
    /// </summary>
    public SceneToken Token => _renderToken;
    /// <summary>The stamp of the last render on this surface; null before it and after another match or closing.</summary>
    public DisplayStamp? Rendered { get; private set; }
    /// <summary>A render was asked for and has not run yet.</summary>
    public bool RenderPending { get; private set; }
    /// <summary>When feedback cues were first shown.</summary>
    public FeedbackLedger Feedback { get; }
    /// <summary>Phase moves that are not in <see cref="SceneTransitions.Match"/>, oldest first.</summary>
    public IReadOnlyList<(MatchPhase From, MatchPhase To)> UnexpectedPhases => _unexpected;
    /// <summary>Raised when a gesture in progress must end (the surface left Ready, or another match came).</summary>
    public event Action? GesturesCancelled;

    // ----- Surface -----

    /// <summary>The view was attached. Returns false (and changes nothing) unless the surface was detached.</summary>
    public bool Attach() => Fire(SurfaceTrigger.Attach);
    /// <summary>
    /// The content arrived while attached: the session's surface is attached. False if the view left meanwhile. <paramref name="session"/>, when
    /// given, is the live session the content made (the process's session is made from the first content loaded).
    /// </summary>
    public bool ContentLoaded(ISceneSession? session = null)
    {
        if (Surface != SurfaceState.Loading) return false;
        if (session != null) _session = session;
        return Fire(SurfaceTrigger.ContentLoaded);
    }
    /// <summary>The content failed to load while attached. False if the view left meanwhile.</summary>
    public bool ContentFailed() => Fire(SurfaceTrigger.ContentFailed);
    /// <summary>The app went to the background or the window was minimized. Only a Ready surface suspends.</summary>
    public bool Suspend() => Fire(SurfaceTrigger.Suspend);
    /// <summary>The app came back. Only a suspended surface resumes; the session synchronizes before the next render.</summary>
    public bool Resume() => Fire(SurfaceTrigger.Resume);
    /// <summary>The view left the window.</summary>
    public bool Detach() => Fire(SurfaceTrigger.Detach);

    private bool Fire(SurfaceTrigger trigger)
    {
        var from = Surface;
        var move = SceneTransitions.Surface.FirstOrDefault(t => t.From == from && t.Trigger == trigger);
        if (move.Meaning == null) return false;
        if (from == SurfaceState.Ready) LeaveReady();
        Surface = move.To;
        switch (trigger)
        {
            case SurfaceTrigger.Attach:
                _surfaceToken = new SceneToken(null);
                break;
            case SurfaceTrigger.ContentLoaded:
                if (_session != null) _surfaceId = _session.AttachSurface();
                ReadPhase();
                break;
            case SurfaceTrigger.ContentFailed:
                break;
            case SurfaceTrigger.Suspend:
                _session?.Suspend(_surfaceId);
                if (_session?.IsTargeting == true) _run(_session.CancelTargetAsync);
                break;
            case SurfaceTrigger.Resume:
                if (_session != null) { long surface = _surfaceId; _run(() => _session.ResumeAsync(surface)); }
                break;
            case SurfaceTrigger.Detach:
                // The session outlives the view (an Android activity recreation attaches a new one), so a selection stays with it; the pause
                // before a recreation has already cancelled it. The last stamp drawn is kept, so a view attached again redraws the same publication.
                _surfaceToken.Revoke(); _renderToken.Revoke();
                if (from is SurfaceState.Ready or SurfaceState.Suspended) _session?.DetachSurface(_surfaceId);
                break;
        }
        _observer?.SurfaceChanged(from, Surface);
        return true;
    }

    /// <summary>Leaving Ready: the render on screen ends and any gesture with it (invariant 2). The drawn stamp is kept, so a resume to the
    /// same publication keeps its overlays (invariant 4).</summary>
    private void LeaveReady()
    {
        _renderToken.Revoke(); RenderPending = false;
        GesturesCancelled?.Invoke();
    }

    // ----- Match phase and renders -----

    /// <summary>
    /// The session changed. Reads the phase, then says what the scene does, and whether it posts a render now (<c>Post</c>: false while one is
    /// already pending, so a burst of changes draws once).
    /// </summary>
    public (SceneUpdate Update, bool Post) SessionChanged()
    {
        ReadPhase();
        if (Surface != SurfaceState.Ready) return (SceneUpdate.Ignore, false);
        if (Phase == MatchPhase.Closed)
        {
            _renderToken.Revoke(); Rendered = null; RenderPending = false;
            GesturesCancelled?.Invoke();
            return (SceneUpdate.Closed, false);
        }
        var update = SceneUpdate.Render;
        if (Rendered is { } shown && _session?.CurrentStamp is { } current && current.Scope != shown.Scope)
        {
            _renderToken.Revoke(); Rendered = null;
            GesturesCancelled?.Invoke();
            update = SceneUpdate.ScopeChanged;
        }
        if (RenderPending) return (update, false);
        RenderPending = true;
        return (update, true);
    }

    /// <summary>The pending render runs now (or a render was asked for directly). False when the surface is no longer Ready to draw it.</summary>
    public bool TakeRender()
    {
        bool pending = RenderPending; RenderPending = false;
        return pending && Surface == SurfaceState.Ready;
    }

    /// <summary>
    /// The scene draws <paramref name="stamp"/>. Another publication ends the previous render's token and starts a new one (a child of the
    /// surface's); the same publication keeps a token that is still live. Returns what the publication means for the table's local state
    /// (invariant 4) and, from Milestone 4 B4, whether the table rebuilds or updates in place (<see cref="SceneChanges.Of"/>).
    /// </summary>
    public PublicationChange BeginRender(DisplayStamp stamp)
    {
        var change = Rendered is not { } shown ? PublicationChange.First
            : shown == stamp ? PublicationChange.Same
            : shown.Scope == stamp.Scope ? PublicationChange.NewStamp : PublicationChange.NewScope;
        if (change != PublicationChange.Same || !_renderToken.IsLive)
        {
            _renderToken.Revoke();
            _renderToken = new SceneToken(_surfaceToken);
        }
        Rendered = stamp;
        if (change == PublicationChange.NewScope) GesturesCancelled?.Invoke();
        return change;
    }

    private void ReadPhase()
    {
        if (_session == null) return;
        var next = MatchPhases.Of(_session.Facts);
        if (next == Phase) return;
        var from = Phase; Phase = next;
        bool expected = SceneTransitions.Expected(from, next);
        if (!expected) _unexpected.Add((from, next));
        _observer?.PhaseChanged(from, next, expected);
    }

    // ----- Admission -----

    /// <summary>Admission for <paramref name="stamp"/>: blocked unless the surface is Ready and the match is not closed, then the session's rule.</summary>
    public AdmissionState Admission(DisplayStamp stamp) =>
        _session == null || Surface != SurfaceState.Ready || Phase == MatchPhase.Closed ? AdmissionState.Blocked : _session.Admission(stamp);

    /// <summary>Whether input for <paramref name="stamp"/> may go to the session (invariant 1).</summary>
    public bool Admits(DisplayStamp stamp) => Admission(stamp) == AdmissionState.Admitted;

    /// <summary>The scene laid <paramref name="stamp"/> out: the session may now admit input for it. Ignored unless Ready.</summary>
    public AdmissionState Acknowledge(DisplayStamp stamp)
    {
        if (_session == null || Surface != SurfaceState.Ready) return AdmissionState.Blocked;
        _session.Acknowledge(_surfaceId, stamp);
        var admission = Admission(stamp);
        _observer?.Acknowledged(stamp, Phase, admission);
        return admission;
    }

    // ----- Back -----

    /// <summary>The step Back takes now (invariant 3), given what the scene has open.</summary>
    public BackStep Back(bool gesture, bool overlay, bool choicePending) =>
        SceneBack.Next(gesture, overlay, _session?.IsTargeting == true, _session?.Peeking == true, choicePending);

    /// <summary>Whether the platform's Back is the table's now, given what the scene has open (<see cref="SceneBack.Handles"/>).</summary>
    public bool HandlesBack(bool gesture, bool overlay) =>
        SceneBack.Handles(gesture, overlay, _session?.IsTargeting == true, _session?.Peeking == true);
}
