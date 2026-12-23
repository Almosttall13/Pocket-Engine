using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.App;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// A match that cannot go on (Milestone 6 G5). When the engine fails in the middle of an action, the table says the match stopped, keeps the board from
/// before the action, takes no input, and its New match button leads to a match that plays. When only the opponent's answer failed, it is paused and Try
/// again takes it up. A match that cannot be started says so. The portable suite (FailedActionTests) fails every kind of step; this checks what is drawn.
/// </summary>
public static class StoppedChecks
{
    /// <summary>Makes the session's next match fail once armed: the engine at its next event, or, for a pause, the opponent's next decision.</summary>
    internal sealed class Failure(ClientSession session) : IDisposable
    {
        private readonly List<LocalGameSession> _made = [];
        private bool _armed, _engine;
        internal Failure Watch(bool engine)
        {
            _engine = engine;
            session.Controller.SessionTransformForSpike = made =>
            {
                var local = (LocalGameSession)made; _made.Add(local);
                local.ConfigureEngineForTest(rules => rules.Observe("Player 1", _ => { if (_armed && _engine) { _armed = false; throw new InvalidOperationException("injected engine failure"); } }));
                return made;
            };
            return this;
        }
        public void Arm()
        {
            _armed = true;
            if (!_engine) _made[^1].BeforeAgentDecisionForTest = () => _armed ? Task.FromException(new TimeoutException("injected agent failure")) : Task.CompletedTask;
        }
        public void Disarm() => _armed = false;
        public void Dispose() { _armed = false; session.Controller.SessionTransformForSpike = null; }
    }
    internal static Failure FailNext(ClientSession session, bool stopped) => new Failure(session).Watch(stopped);

    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        string prefs = Path.Combine(Path.GetTempPath(), "pocket-stopped-" + Guid.NewGuid().ToString("N"));
        string? previous = NewMatchPreferences.Folder;
        NewMatchPreferences.Folder = prefs;
        try
        {
            foreach (bool spanish in new[] { false, true }) { Stopped(scenes, spanish); Paused(scenes, spanish); }
            FailedStart(scenes);
        }
        finally { NewMatchPreferences.Folder = previous; try { Directory.Delete(prefs, true); } catch (IOException) { } }
        Console.WriteLine("Stopped match: an engine failure keeps the board from before the action, says the match stopped and starts a new one from its button; a failed opponent decision pauses the match and Try again takes it up; a match that cannot be started says so, in English and Spanish.");
    }

    private static void Stopped(PreparedScenes scenes, bool spanish)
    {
        using var table = new Table(scenes, spanish);
        using var failure = FailNext(table.Session, stopped: true);
        table.Start("01-card-energy");
        var before = table.View.Presentation!;
        string Energy(BattlefieldPresentation model) => string.Join(",", model.Player.Active.Pokemon!.AttachedEnergy);
        failure.Arm();
        table.Submit(before.Decision!.Actions.First(a => a.Role == ActionRole.AttachEnergy).Id);
        table.Until(() => table.Named<StackPanel>("stopped_notice") != null);
        var shown = table.View.Presentation!;
        Require(shown is { Decision: null, IsReadOnly: true } && Energy(shown) == Energy(before) && shown.Events.History.Length == before.Events.History.Length, "The stopped board shows part of the failed action.");
        Require(table.Says(SceneText.T(spanish, "match-stopped")) && table.Named<Button>("stopped_try_again") == null, "The table does not say that the match stopped.");
        Require(shown.Hand.Cards.Select(c => c.Name).SequenceEqual(before.Hand.Cards.Select(c => c.Name)), "The stopped board changed language.");
        Require(table.View.Stage!.EndTurnButton is not { IsEnabled: true }, "End Turn is live on a stopped match.");
        table.Save("match-stopped-" + (spanish ? "es" : "en") + "-360x640");
        table.Tap(table.Named<Button>("stopped_new_match")!);
        table.StartFromSheet();
        table.Until(() => table.View.Presentation is { Decision.Opening: not null, IsReadOnly: false } && table.Admitted() && table.View.OpeningShown);
        Require(table.Named<StackPanel>("stopped_notice") == null, "The notice stays over the new match.");
    }

    private static void Paused(PreparedScenes scenes, bool spanish)
    {
        using var table = new Table(scenes, spanish);
        using var failure = FailNext(table.Session, stopped: false);
        table.Start("01-card-energy");
        failure.Arm();
        table.Submit(table.View.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.EndTurn).Id);
        table.Until(() => table.Named<Button>("stopped_try_again") != null);
        Require(table.Says(SceneText.T(spanish, "match-paused")) && table.Named<Button>("stopped_new_match") != null, "The table does not say that the match is paused.");
        table.Save("match-paused-" + (spanish ? "es" : "en") + "-360x640");
        failure.Disarm();
        table.Tap(table.Named<Button>("stopped_try_again")!);
        table.Until(() => table.View.Presentation is { Decision: not null, IsReadOnly: false } && table.Admitted());
        Require(table.Named<StackPanel>("stopped_notice") == null, "The notice stays after the match goes on.");
    }

    private static void FailedStart(PreparedScenes scenes)
    {
        using var table = new Table(scenes, spanish: false);
        using var failure = FailNext(table.Session, stopped: true);
        table.Until(() => table.View.Stage?.IsArrangeValid == true && table.Session.CurrentStamp == null); // the table before any match
        failure.Arm(); // the opponent places first, so the match fails before it is shown
        table.View.OpenNewMatch();
        table.StartFromSheet();
        table.Until(() => table.View.ErrorNoticeText != null);
        Require(!table.Session.Started, "A failed start counts as a match.");
        table.Save("match-not-started-360x640");
        table.View.OpenNewMatch();
        table.StartFromSheet();
        table.Until(() => table.View.Presentation is { Decision.Opening: not null } && table.Admitted());
    }

    private sealed class Table : IDisposable
    {
        private readonly Window _host;
        public ClientSession Session { get; }
        public BattlefieldView View { get; }
        public Table(PreparedScenes scenes, bool spanish)
        {
            long seed = 40;
            Session = new ClientSession(scenes.Catalog!, nextSeed: () => ++seed);
            View = new BattlefieldView(scenes, spanish, 1, liveFactory: _ => Session);
            _host = new Window { Width = 360, Height = 640, Content = View }; _host.Show(); Pump();
        }
        public void Start(string scenario) { Complete(Session.StartAsync(scenario)); Until(() => View.Presentation is { Decision: not null, IsReadOnly: false } && Admitted()); }
        public void Submit(ActionId id) => Complete(Session.SubmitAsync(DisplayStamp.Of(View.Presentation!), id));
        public bool Admitted() => View.Presentation != null && Session.CanAdmit(DisplayStamp.Of(View.Presentation));
        public T? Named<T>(string name) where T : Control => View.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
        public bool Says(string text) => View.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);
        public void Tap(Control control)
        {
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), _host)!.Value;
            _host.MouseDown(point, MouseButton.Left); _host.MouseUp(point, MouseButton.Left); Pump();
        }
        /// <summary>Taps Start on the New match sheet, once the sheet stands where it will stay.</summary>
        public void StartFromSheet()
        {
            Until(() => View.NewMatchShown && Named<Button>("newmatch_start") is { IsEnabled: true, IsArrangeValid: true });
            Pump(); Pump();
            Tap(Named<Button>("newmatch_start")!);
        }
        public void Save(string name)
        {
            Pump();
            using var frame = _host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
            frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        public void Until(Func<bool> predicate)
        {
            var timer = Stopwatch.StartNew();
            while (!predicate()) { Pump(); if (timer.ElapsedMilliseconds > 20000) { Save("match-stopped-timeout"); throw new InvalidOperationException("Stopped match check timed out: " + Session.Controller.LastOutcome + ", trouble " + Session.Trouble + ", started " + Session.Started + ", busy " + Session.Busy + ", sheet " + View.NewMatchShown + ", board " + View.Presentation?.SessionId + ", notice " + View.ErrorNoticeText + "."); } }
        }
        private void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
        public void Dispose() { _host.Close(); Pump(); var close = Session.CloseAsync(); Until(() => close.IsCompleted); }
    }

    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(5); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
