using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Binds one <see cref="BattlefieldView"/> to its session and its host (Milestone 4 B2, TD-06): attach and detach, the content load, session
/// changes, layout acknowledgement and admission, the host's surface (background, minimize), the display watchdog, and running session
/// operations. Every lifecycle decision is the <see cref="SceneStateMachine"/>'s; the coordinator turns them into calls on the view, which
/// only draws. Closures the view builds hold the machine's <see cref="SceneStateMachine.Token"/> instead of a generation number.
/// </summary>
internal sealed class SceneCoordinator
{
    private readonly BattlefieldView _view;
    private readonly ClientHost _host;
    private readonly Func<PreparedScenes, ClientSession>? _liveFactory;
    private readonly List<Action> _admissions = [];
    private DispatcherTimer? _watchdog;
    private TopLevel? _topLevel;

    public SceneCoordinator(BattlefieldView view, ClientHost host, Func<PreparedScenes, ClientSession>? liveFactory, SceneDiagnostics diagnostics)
    {
        _view = view; _host = host; _liveFactory = liveFactory; Diagnostics = diagnostics;
        Machine = new SceneStateMachine(null, diagnostics, RunFlow, host.Clock);
        Machine.GesturesCancelled += view.CancelGestures;
    }

    public SceneStateMachine Machine { get; }
    public SceneDiagnostics Diagnostics { get; }
    /// <summary>The live session, once the content has loaded; null for a read-only preview.</summary>
    public ClientSession? Session { get; private set; }
    /// <summary>The token of the render on screen.</summary>
    public SceneToken Token => Machine.Token;
    public TopLevel? TopLevel => _topLevel;

    // ----- Attach and detach -----

    public async void Attached(TopLevel? topLevel)
    {
        Machine.Attach();
        _topLevel = topLevel;
        ClientErrors.Shown += _view.ShowErrorNotice;
        ClientPerf.Attach(topLevel);
        ClientPerf.TargetsRequested += _view.ReportTargets;
        _view.AttachInput(topLevel);
        var surface = Machine.SurfaceToken;
        try
        {
            if (_view.Scenes == null)
            {
                var loading = SceneResources.LoadAsync();
                if (!loading.IsCompleted) StartupWarmup.Start(_view.Spanish);
                _view.Scenes = await loading;
            }
            Diagnostics.ContentObserved();
            if (!surface.IsLive) return;
            Session = _liveFactory?.Invoke(_view.Scenes);
            Machine.ContentLoaded(Session);
            if (Session != null) Session.Changed += SessionChanged;
            _host.SurfaceStateChanged += SurfaceChanged;
            _view.Render();
            if (!_host.SurfaceActive) SurfaceChanged(false);
            else if (Session?.Started == true) { var session = Session; long id = Machine.SurfaceId; RunFlow(() => session.ResumeAsync(id)); }
        }
        catch (Exception error)
        {
            if (!surface.IsLive) return;
            // The content failed: the table says so and admits nothing. A failure of the first render on loaded content is not a load failure:
            // it is recorded (LIF-4) and the table keeps what it drew.
            if (Machine.ContentFailed()) _view.ShowLoadFailed(error);
            else ClientErrors.Report("render", error);
        }
    }

    public void Detached()
    {
        Machine.Detach();
        ClientErrors.Shown -= _view.ShowErrorNotice;
        ClientPerf.TargetsRequested -= _view.ReportTargets;
        _watchdog?.Stop();
        _host.SurfaceStateChanged -= SurfaceChanged;
        if (Session != null) Session.Changed -= SessionChanged;
        _view.DetachInput(_topLevel);
    }

    // ----- Session and surface -----

    private void SessionChanged()
    {
        ClientPerf.Notification();
        var (update, post) = Machine.SessionChanged();
        if (update == SceneUpdate.Ignore) return;
        // Project the table's language here, on the controller's context where the change is raised: the render posted below runs at Render
        // priority, where the controller refuses to project (TD-05 projects only the language last asked for).
        if (update != SceneUpdate.Closed && _view.ShownModel != null) Session?.Project(_view.Spanish);
        switch (update)
        {
            case SceneUpdate.Closed:
                _admissions.Clear(); _view.ShowClosed(); _watchdog?.Stop();
                return;
            case SceneUpdate.ScopeChanged:
                _view.ShowScopeLoading();
                break;
        }
        if (!post) return;
        RefreshAdmissions();
        Dispatcher.UIThread.Post(() => { if (Machine.TakeRender()) _view.Render(); }, DispatcherPriority.Render);
    }

    private void SurfaceChanged(bool active)
    {
        if (active)
        {
            // The machine resumes the session (which synchronizes and notifies, so the table is drawn again); a preview just redraws.
            if (Machine.Resume() && Session == null) _view.Render();
        }
        else if (Machine.Suspend())
        {
            _watchdog?.Stop();
            _view.ShowPaused();
        }
    }

    // ----- Renders, layout and admission -----

    /// <summary>A render starts: the old render's admissions go, and the machine hands out the new render's token.</summary>
    public PublicationChange BeginRender(DisplayStamp stamp) { _admissions.Clear(); return Machine.BeginRender(stamp); }

    /// <summary>Keeps a control's enabled state in step with admission (refreshed on every change and layout acknowledgement).</summary>
    public void AddAdmission(Action update) => _admissions.Add(update);
    public void ClearAdmissions() => _admissions.Clear();
    private void RefreshAdmissions() { foreach (var update in _admissions.ToArray()) update(); }

    /// <summary>Whether input for <paramref name="stamp"/> may go to the session.</summary>
    public bool Admits(DisplayStamp stamp) => Machine.Admits(stamp);

    /// <summary>
    /// A layout pass finished. Once the render on screen is arranged, the coordinator acknowledges its stamp to the session (which then admits
    /// input for it, A4), refreshes admissions and lets the view put its cues on the admitted state.
    /// </summary>
    public void LayoutUpdated()
    {
        ClientPerf.LayoutPass();
        if (Machine.Surface != SurfaceState.Ready || Machine.RenderPending || _view.ShownModel is not { } model || !_view.IsArranged) return;
        _view.CountControlsOnce();
        var perf = ClientPerf.Begin();
        try
        {
            // A table without a session (the prepared preview, gallery captures) still draws a pending choice, read-only.
            if (Session is not { } session) { _view.LaidOutWithoutSession(); return; }
            var stamp = DisplayStamp.Of(model);
            // The start screen is up: get the content-only part of a new match's start (the card database's hash, the save writer) out of the way
            // while the player picks decks. Started only now so it does not compete with the screen's first build.
            if (!session.Started && Diagnostics.PreviewLaidOut()) _ = _view.Scenes?.Catalog?.PrepareStartAsync();
            _view.BindGestures();
            Machine.Acknowledge(stamp);
            _view.LaidOut();
            RefreshAdmissions();
            bool admitted = Machine.Admits(stamp);
            _view.ApplyAdmission(admitted);
            Diagnostics.Acknowledged(model, admitted);
            _watchdog ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => { Session?.CheckWatchdog(); _view.CheckWaiting(); });
            if (!_watchdog.IsEnabled) _watchdog.Start();
        }
        finally { ClientPerf.EndAcknowledge(perf); }
    }

    // ----- Operations -----

    /// <summary>Runs a session operation; a failure is recorded (LIF-4) and, while the view is attached, match status opens.</summary>
    public async void RunFlow(Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception error)
        {
            ClientErrors.Report("operation", error);
            if (Machine.SurfaceToken.IsLive) _view.ShowOperationFailure();
        }
    }
}
