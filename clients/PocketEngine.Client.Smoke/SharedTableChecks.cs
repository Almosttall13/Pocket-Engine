using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.App;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Two drawn tables at the two seats of one match (Milestone 11 N1), with the app's own pacing: both place at once, the one that has nothing to do says it
/// waits, and each move of the other is drawn before the next. The portable suite (SharedMatchTests) plays whole matches.
/// </summary>
public static class SharedTableChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        var catalog = scenes.Catalog!;
        var decks = catalog.Decks.Where(d => d.IsPlayableUnder(catalog.DefaultRulesetId)).Take(2).ToArray();
        // The match is dealt off this thread, which only pumps.
        var match = Task.Run(() => catalog.ShareAsync(decks[0].Id, decks[1].Id, seed: 41)).GetAwaiter().GetResult();
        using (var first = new Table(scenes, spanish: false))
        using (var second = new Table(scenes, spanish: true))
        {
            var tables = new[] { first, second };
            var joins = Task.WhenAll(first.Session.JoinAsync(match.First), second.Session.JoinAsync(match.Second));
            Until(() => joins.IsCompleted && tables.All(t => t.Admitted() && t.View.OpeningShown), "both openings", tables);
            Require(!tables.Any(t => t.View.WaitingShown), "A table waits while its player places.");

            first.Draft();
            Until(() => first.Session.CanSubmit && first.Admitted(), "the draft", tables);
            second.Draft(); second.Place(tables);
            Until(() => second.View.WaitingShown && first.View.Presentation!.Opponent.SetupReady && first.Admitted(), "the wait for the first player", tables);
            Require(first.Session.CanSubmit && first.Session.OpeningDraft != null && !first.View.WaitingShown, "The other player's placement took the draft away.");
            first.Save("shared-placing-360x640"); second.Save("shared-waiting-es-360x640");

            first.Place(tables);
            Until(() => tables.Count(t => t.Admitted() && t.View.Presentation is { Decision.Opening: null, Turn.Number: 1 }) == 1
                && tables.Count(t => t.Session.AwaitingOpponent && t.View.WaitingShown) == 1, "turn 1", tables);
            var playing = tables.Single(t => !t.Session.AwaitingOpponent); var waiting = tables.Single(t => t.Session.AwaitingOpponent);
            playing.Save("shared-my-turn-360x640"); waiting.Save("shared-their-turn-360x640");
            var end = playing.View.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.EndTurn);
            var sent = playing.Session.SubmitAsync(DisplayStamp.Of(playing.View.Presentation!), end.Id);
            Until(() => sent.IsCompleted && waiting.Admitted() && waiting.View.Presentation!.Decision != null && playing.View.WaitingShown, "the turn to change tables", tables);
            Require(!waiting.View.WaitingShown, "The waiting pill stays on the player's own turn.");

            var gone = playing.Session.ConcedeAsync();
            Until(() => gone.IsCompleted && tables.All(t => t.View.Presentation?.Result != null && !t.View.WaitingShown), "the result at both tables", tables);
        }
        var closed = match.DisposeAsync().AsTask(); while (!closed.IsCompleted) Pump();
        Console.WriteLine("Shared match: two drawn tables place at once, wait for each other instead of handing over, pass the turn and end together on a concede.");
    }

    private sealed class Table : IDisposable
    {
        private readonly Window _host;
        public ClientSession Session { get; }
        public BattlefieldView View { get; }
        public Table(PreparedScenes scenes, bool spanish)
        {
            Session = new ClientSession(scenes.Catalog!) { AiPacing = PocketEngine.Client.Avalonia.App.OpponentPacing };
            View = new BattlefieldView(scenes, spanish, 1, liveFactory: _ => Session);
            _host = new Window { Width = 360, Height = 640, Content = View }; _host.Show(); Pump();
        }
        public bool Admitted() => View.Presentation != null && Session.CanAdmit(DisplayStamp.Of(View.Presentation));
        public void Draft()
        {
            var opening = View.Presentation!.Decision!.Opening!;
            var draft = Session.EditOpeningAsync(DisplayStamp.Of(View.Presentation), new PlaceOpeningIntent(opening.Candidates[0].InstanceId, []));
            while (!draft.IsCompleted) Pump();
        }
        public void Place(Table[] tables)
        {
            Until(() => Session.CanSubmit && Admitted(), "a placement to send", tables);
            var sent = Session.SubmitOpeningAsync(DisplayStamp.Of(View.Presentation!));
            Until(() => sent.IsCompleted, "the placement", tables);
            Require(sent.Result, "The placement was not sent.");
        }
        public void Save(string name)
        {
            Pump();
            using var frame = _host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
            frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        public void Dispose() { _host.Close(); Pump(); var close = Session.CloseAsync(); while (!close.IsCompleted) Pump(); }
    }

    private static void Until(Func<bool> reached, string what, Table[] tables)
    {
        var timer = Stopwatch.StartNew();
        while (!reached())
        {
            Wait(20);
            if (timer.ElapsedMilliseconds > 20000) throw new InvalidOperationException("Shared match check timed out before " + what + ": "
                + string.Join("; ", tables.Select(t => t.Session.Controller.Message + " awaiting " + t.Session.AwaitingOpponent + ", pill " + t.View.WaitingShown + ", admitted " + t.Admitted() + ", trouble " + t.Session.Trouble)));
        }
    }
    /// <summary>Lets the dispatcher run on its own, which its timers need: the waiting pill is on one.</summary>
    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, milliseconds, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame); Pump();
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(5); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
