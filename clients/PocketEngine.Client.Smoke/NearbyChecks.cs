using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.App;
using PocketEngine.Client.Avalonia;
using PocketEngine.Lan;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Playing someone nearby (Milestone 11 N3), between two drawn tables over a real connection on this computer: from New match to a match, with the name, the code, the
/// question and each problem in words, the list of matches nearby (N5), then another match from the result, and a lost connection. Once in English at 1x on two phones, and once in Spanish at 1.5x with
/// the host on a desktop window.
/// </summary>
public static class NearbyChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        string? previous = NewMatchPreferences.Folder;
        string folder = Path.Combine(Path.GetTempPath(), "pocket-nearby-" + Guid.NewGuid().ToString("N"));
        NewMatchPreferences.Folder = folder;
        var (open, search, explains, screenOn, hear) = (LanPlay.Open, LanPlay.Search, NearbySheet.ExplainsFirewall, ClientHost.KeepScreenOn, ClientHost.HearNetwork);
        try
        {
            OnThisComputer();
            CheckMatches(scenes, spanish: false, scale: 1, "en");
            CheckMatches(scenes, spanish: true, scale: 1.5, "es-150");
        }
        finally
        {
            (LanPlay.Open, LanPlay.Search, NearbySheet.ExplainsFirewall, ClientHost.KeepScreenOn, ClientHost.HearNetwork) = (open, search, explains, screenOn, hear);
            NewMatchPreferences.Folder = previous; try { Directory.Delete(folder, true); } catch (IOException) { }
        }
        Console.WriteLine("Playing nearby: two drawn tables host and join by code and from the list, ask, decline, accept, play again from either side, and say what is wrong with a code, a version, a deck and a lost connection (EN 1x, ES 1.5x with a desktop host).");
    }

    /// <summary>Hosts listen, and guests look for them, on this computer alone.</summary>
    internal static void OnThisComputer()
    {
        LanPlay.Open = (catalog, name, ruleset) => LanHost.Open(catalog, name, ruleset, System.Net.IPAddress.Loopback);
        LanPlay.Search = () => LanSearch.Start(System.Net.IPAddress.Loopback);
    }

    private static void CheckMatches(PreparedScenes scenes, bool spanish, double scale, string suffix)
    {
        var lit = new List<bool>(); ClientHost.KeepScreenOn = lit.Add;
        var hears = new List<bool>(); ClientHost.HearNetwork = hears.Add;
        using var host = new Table(scenes, spanish, scale, spanish ? (1366, 768) : (360, 640));
        using var guest = new Table(scenes, spanish, scale, (360, 640));
        var both = new[] { host, guest };
        string T(string key, string name = "") => SceneText.T(spanish, key).Replace("{0}", name, StringComparison.Ordinal);

        // A name is asked for the first time, and kept.
        NewMatchPreferences.Save(NewMatchPreferences.Load() with { PlayerName = null });
        host.OpenNearby();
        Require(host.Find<Button>("nearby_host") is { IsEnabled: false }, "A match can be hosted without a name.");
        host.Type("nearby_name", " Mia: "); Pump();
        // A phone's keyboard covers the lower half: the box that is typed in stands above it.
        host.Find<TextBox>("nearby_name")!.Focus();
        host.Cover(.45);
        Until(() => host.Above("nearby_name", .55), "the name above the keyboard", both);
        host.Save("nearby-keyboard-" + suffix);
        host.Cover(0);
        host.Save("nearby-" + suffix);
        NearbySheet.ExplainsFirewall = true;
        host.Tap("nearby_host");
        Until(() => host.Find<TextBlock>("nearby_host_code") != null, "the code", both);
        Require(NewMatchPreferences.Load().PlayerName == "Mia", "The name was not kept.");
        Require(host.Find<TextBlock>("nearby_firewall") != null && lit.LastOrDefault(), "Hosting on Windows does not explain its firewall, or lets the screen go off.");
        string code = host.Find<TextBlock>("nearby_host_code")!.Text!;
        host.Save("nearby-hosting-" + suffix);
        NearbySheet.ExplainsFirewall = false;

        guest.OpenNearby();
        guest.Type("nearby_name", "Leo"); guest.Tap("nearby_join");
        guest.Type("nearby_code", code[..^1] + (code[^1] == '7' ? '8' : '7')); guest.Tap("nearby_join_go");
        Until(() => guest.Problem == T("nearby-problem-code"), "the wrong code", both);
        guest.Save("nearby-wrong-code-" + suffix);

        void Ask()
        {
            guest.Type("nearby_code", code.ToLowerInvariant()); guest.Tap("nearby_join_go");
            Until(() => host.Title == T("nearby-asks", "Leo") && guest.Title == T("nearby-asking", "Mia"), "the question", both);
        }
        Ask();
        host.Save("nearby-asked-" + suffix); guest.Save("nearby-asking-" + suffix);
        host.Tap("nearby_decline");
        Until(() => guest.Problem == T("nearby-problem-declined") && host.Find<TextBlock>("nearby_host_code") != null, "the no", both);
        Ask();
        guest.Tap("nearby_cancel");
        Until(() => host.Problem == T("nearby-problem-left") && guest.Find<TextBox>("nearby_code") != null, "the visitor who left", both);
        Ask();
        host.Tap("nearby_accept");
        Until(() => both.All(t => t.Seated("Mia", "Leo")), "the match at both tables", both);
        Require(host.View.Presentation!.Opponent.PlayerId == "Leo" && guest.View.Presentation!.Opponent.PlayerId == "Mia", "The tables do not name the players.");

        // The one who placed waits at a board that is not greyed out.
        guest.Place(both);
        Until(() => guest.View.WaitingShown, "the wait", both);
        Require(guest.Texts().Contains(T("status-waiting-for", "Mia")), "The wait does not say for whom.");
        guest.Save("nearby-waiting-" + suffix);

        Concede(host);
        Require(!lit.Last(), "The screen stays on after the result.");
        // The guest asks first: the host's result says so. Then the host first.
        guest.Tap("result_play_again");
        Until(() => guest.Title == T("nearby-again-waiting", "Mia") && host.Find<TextBlock>("result_wanted")?.Text == T("nearby-again-wanted", "Leo"), "the wish for another match", both);
        guest.Save("nearby-again-" + suffix); host.Save("nearby-wanted-" + suffix);
        Again(() => host.Tap("result_play_again"));
        Concede(guest);
        host.Tap("result_play_again");
        Until(() => host.Title == T("nearby-again-waiting", "Leo") && guest.Find<TextBlock>("result_wanted")?.Text == T("nearby-again-wanted", "Mia"), "the host's wish at both tables", both);
        host.Tap("nearby_cancel");
        Until(() => guest.Find<TextBlock>("result_wanted") == null, "the host's wish to be over", both);
        host.Tap("result_play_again");
        Again(() => guest.Tap("result_play_again"));

        // While a guest asks or a match goes on, nobody looks for one or is heard.
        Require(hears.Count > 0 && !hears.Last() && both.All(t => LanPlay.Of(t.Session)!.Found.Count == 0), "A match goes on, and matches are still looked for.");

        // The guest starts something else: the host's match cannot go on, and says so. Coming back is phase N4.
        var alone = guest.Session.StartNewMatchAsync("pikachu-ex", "honey-gather"); Until(() => alone.IsCompleted, "the guest's own match", both);
        Until(() => host.Find<StackPanel>("stopped_notice") != null && host.Texts().Contains(T("nearby-lost", "Leo")), "the lost connection", both);
        host.Save("nearby-lost-" + suffix);
        Require(!lit.Last(), "The screen stays on without a match.");

        // Nobody listens any more.
        guest.OpenNearby(); guest.Tap("nearby_join");
        guest.Type("nearby_code", code); guest.Tap("nearby_join_go");
        Until(() => guest.Problem == T("nearby-problem-noanswer"), "nobody's answer", both);
        guest.Save("nearby-no-answer-" + suffix);

        // The match comes into the list and goes from it while the guest types a code, whose box and text stay as they are.
        guest.OpenNearby(); guest.Tap("nearby_join");
        Until(() => guest.Find<TextBlock>("nearby_searching") != null, "the search", both);
        guest.Type("nearby_code", "ABC"); var box = guest.Find<TextBox>("nearby_code")!;
        host.OpenNearby(); host.Tap("nearby_host");
        Until(() => guest.Find<Button>("nearby_match") != null, "the match in the list", both);
        Require(hears.Last(), "The host does not hear who looks for a match.");
        Require(guest.Find<TextBox>("nearby_code") == box && box.Text == "ABC", "The list took the box from the player who types.");
        guest.Save("nearby-found-" + suffix);
        host.View.CloseOverlay();
        Until(() => guest.Find<Button>("nearby_match") == null && guest.Find<TextBlock>("nearby_searching") != null, "the match to go from the list", both);
        // A host who closes just as their match is chosen has left: there is no code to check.
        var late = LanPlay.Of(guest.Session)!.JoinAsync(code, "Leo", guest.Session.Decks[0].Id, found: true);
        Until(() => late.IsCompleted && guest.Problem == T("nearby-problem-left"), "the host who has just left", both);
        host.OpenNearby(); host.Tap("nearby_host");
        guest.Tap("nearby_match");
        Until(() => host.Title == T("nearby-asks", "Leo") && guest.Title == T("nearby-asking", "Mia"), "the question from the list", both);
        host.Tap("nearby_decline");
        Until(() => guest.Problem == T("nearby-problem-declined") && guest.Find<Button>("nearby_match") != null, "the match in the list again", both);
        guest.View.CloseOverlay(); Until(() => guest.Find<StackPanel>("nearby_found") == null && LanPlay.Of(guest.Session)!.Found.Count == 0, "the search to end", both);

        // The scanned text is taken as if it were typed, and closing the sheet stops hosting.
        Until(() => host.Find<TextBlock>("nearby_host_code") != null, "the second code", both);
        string scanned = host.Session is { } s ? LanPlay.Of(s)!.QrText : "";
        Require(DeckCodeScanTexts.Accepts(scanned, forMatch: true) && !DeckCodeScanTexts.Accepts(scanned, forMatch: false) && !DeckCodeScanTexts.Accepts("https://example.com", forMatch: true), "The camera does not tell a match's code from others.");
        DeckCodeHost.Scan = texts => Task.FromResult(new DeckCodeScan(texts.ForMatch ? scanned : null, DeckCodeScanFailure.None));
        try
        {
            guest.OpenNearby(); guest.Tap("nearby_join"); guest.Save("nearby-join-camera-" + suffix); guest.Tap("nearby_scan");
            Until(() => host.Title == T("nearby-asks", "Leo"), "the question after a scan", both);
        }
        finally { DeckCodeHost.Scan = null; }
        host.View.CloseOverlay();
        Until(() => guest.Problem == T("nearby-problem-left"), "the host who left", both);

        // The other player leaves after the result, which then offers no other match with them. The host can wait for someone else at once.
        host.OpenNearby(); host.Tap("nearby_host");
        Until(() => host.Find<TextBlock>("nearby_host_code") != null, "the third code", both);
        code = host.Find<TextBlock>("nearby_host_code")!.Text!; // the port is another one when something else took the first
        Ask(); host.Tap("nearby_accept");
        Until(() => both.All(t => t.Seated("Mia", "Leo")), "the last match", both);
        host.View.OpenNewMatch(); Until(() => host.Find<Button>("newmatch_nearby") is { IsEnabled: false }, "one opponent at a time", both); host.View.CloseOverlay();
        Concede(host);
        alone = guest.Session.StartNewMatchAsync("pikachu-ex", "honey-gather"); Until(() => alone.IsCompleted, "the guest's last match", both);
        Until(() => host.Find<TextBlock>("result_left") != null && host.Find<Button>("result_play_again") == null, "the word that the other has left", both);
        host.Tap("result_change_decks"); host.Tap("newmatch_nearby");
        Until(() => host.Find<Button>("nearby_host") != null, "another invitation", both);

        // After a match either can turn to someone else, so that the two can also change who hosts.
        host.Tap("nearby_host"); Until(() => host.Find<TextBlock>("nearby_host_code") != null, "the fourth code", both);
        code = host.Find<TextBlock>("nearby_host_code")!.Text!;
        guest.OpenNearby(); guest.Tap("nearby_join"); Ask(); host.Tap("nearby_accept");
        Until(() => both.All(t => t.Seated("Mia", "Leo")), "the match before the change", both);
        Concede(host);
        guest.Tap("result_change_decks"); Until(() => guest.Find<Button>("nearby_other") != null, "the way to someone else", both);
        guest.Save("nearby-other-" + suffix);
        guest.Tap("nearby_other");
        Until(() => guest.Find<Button>("nearby_host") != null && host.Find<TextBlock>("result_left") != null, "the guest's first page, and the host's word that they left", both);
        guest.Tap("nearby_host"); Until(() => guest.Find<TextBlock>("nearby_host_code") != null, "the other one's code", both);
        code = guest.Find<TextBlock>("nearby_host_code")!.Text!;
        host.OpenNearby(); host.Tap("nearby_join"); host.Type("nearby_code", code); host.Tap("nearby_join_go");
        Until(() => guest.Title is { } asks && asks == T("nearby-asks", guest.Session is { } own ? LanPlay.Of(own)!.Other : ""), "the question the other way round", both);
        guest.Tap("nearby_accept");
        Until(() => both.All(t => t.View.Presentation is { Result: null } model && t.Session.CanAdmit(DisplayStamp.Of(model)) && !t.View.NearbyShown), "the match the other way round", both);
        Concede(guest);

        // Hosts that turn the guest away for its version and its deck: what the guest reads.
        foreach (var problem in Enum.GetValues<JoinProblem>()) Require(T("nearby-problem-" + problem.ToString().ToLowerInvariant()) is { Length: > 10 } text && !text.StartsWith("nearby-", StringComparison.Ordinal), "No words for " + problem + ".");

        void Concede(Table who)
        {
            var gone = who.Session.ConcedeAsync();
            Until(() => gone.IsCompleted && both.All(t => t.View.ResultShown && t.Find<Button>("result_play_again") != null), "the result at both tables", both);
        }
        void Again(Action last)
        {
            var before = both.Select(t => t.Session.CurrentStamp!.Value.Scope.SessionId).ToArray();
            last();
            Until(() => both.Zip(before).All(p => p.First.Seated("Mia", "Leo") && p.First.Session.CurrentStamp!.Value.Scope.SessionId != p.Second), "another match", both);
        }
    }

    private sealed class Table : IDisposable
    {
        private readonly Window _window;
        public ClientSession Session { get; }
        public BattlefieldView View { get; }
        public Table(PreparedScenes scenes, bool spanish, double scale, (double Width, double Height) size)
        {
            Session = new ClientSession(scenes.Catalog!) { AiPacing = TimeSpan.Zero };
            View = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => Session);
            _window = new Window { Width = size.Width, Height = size.Height, Content = View }; _window.SetRenderScaling(2); _window.Show(); Pump();
            Until(() => View.Stage?.MenuButton != null, "the first board", [this]);
        }
        public T? Find<T>(string name) where T : Control => View.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
        public string? Title => Find<TextBlock>("nearby_title")?.Text;
        public string? Problem => Find<TextBlock>("nearby_problem")?.Text;
        public IEnumerable<string?> Texts() => View.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text);
        public bool Seated(string one, string other) => View.Presentation is { Result: null } model && Session.CanAdmit(DisplayStamp.Of(model)) && !View.NearbyShown
            && new[] { one, other }.Order().SequenceEqual(new[] { model.Player.PlayerId, model.Opponent.PlayerId }.Order());
        public void OpenNearby()
        {
            View.CloseOverlay(); Pump(); View.OpenNewMatch();
            Until(() => Find<Button>("newmatch_nearby") is { IsEnabled: true }, "the way to play nearby", [this]);
            Tap("newmatch_nearby");
            Until(() => Find<Button>("nearby_host") != null, "the sheet to play nearby", [this]);
        }
        public void Tap(string name)
        {
            Until(() => Find<Button>(name) is { IsEnabled: true }, "the button " + name, [this]);
            Find<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        }
        public void Type(string name, string text)
        {
            Until(() => Find<TextBox>(name) != null, "the box " + name, [this]);
            Find<TextBox>(name)!.Text = text; Pump();
        }
        /// <summary>An on-screen keyboard over this much of the window, from below.</summary>
        public void Cover(double part)
        {
            View.CoverNearby(part == 0 ? default : new Rect(0, _window.Height * (1 - part), _window.Width, _window.Height * part)); Pump();
        }
        public bool Above(string name, double part) => Find<TextBox>(name) is { } box && box.TranslatePoint(default, _window) is { } top && top.Y >= 0 && top.Y + box.Bounds.Height <= _window.Height * part;
        public void Place(Table[] tables)
        {
            var opening = View.Presentation!.Decision!.Opening!;
            var draft = Session.EditOpeningAsync(DisplayStamp.Of(View.Presentation), new PlaceOpeningIntent(opening.Candidates[0].InstanceId, []));
            Until(() => draft.IsCompleted && Session.CanSubmit && Session.CanAdmit(DisplayStamp.Of(View.Presentation!)), "the draft", tables);
            var sent = Session.SubmitOpeningAsync(DisplayStamp.Of(View.Presentation!));
            Until(() => sent.IsCompleted, "the placement", tables);
            Require(sent.Result, "The placement was not sent.");
        }
        public void Save(string name)
        {
            // Sheets slide in.
            Wait(400);
            using var frame = _window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
            frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        public void Dispose() { _window.Close(); Pump(); var close = Session.CloseAsync(); while (!close.IsCompleted) Pump(); }
    }

    private static void Until(Func<bool> reached, string what, Table[] tables)
    {
        var timer = Stopwatch.StartNew();
        while (!reached())
        {
            Wait(10);
            if (timer.ElapsedMilliseconds > 20000) throw new InvalidOperationException("The check of playing nearby timed out before " + what + ": "
                + string.Join("; ", tables.Select(t => t.Title + " / " + t.Problem + " / " + LanPlay.Of(t.Session)?.Stage + " / " + t.Session.Controller.Message)));
        }
    }
    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, milliseconds, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame); Pump();
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(2); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
