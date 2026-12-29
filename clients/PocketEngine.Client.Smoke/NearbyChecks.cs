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
            CheckDrops(scenes, spanish: false, scale: 1, "en");
            CheckDrops(scenes, spanish: true, scale: 1.5, "es-150");
        }
        finally
        {
            (LanPlay.Open, LanPlay.Search, NearbySheet.ExplainsFirewall, ClientHost.KeepScreenOn, ClientHost.HearNetwork) = (open, search, explains, screenOn, hear);
            NewMatchPreferences.Folder = previous; try { Directory.Delete(folder, true); } catch (IOException) { }
        }
        Console.WriteLine("Playing nearby: two drawn tables host and join by code and from the list, ask, decline, accept, play again from either side, and say what is wrong with a code, a version and a deck; a lost connection says so at both tables, comes back, or ends the match without a winner (EN 1x, ES 1.5x with a desktop host).");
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

        // The guest starts something else in the middle, which gives the match up.
        var alone = guest.Session.StartNewMatchAsync("pikachu-ex", "honey-gather"); Until(() => alone.IsCompleted, "the guest's own match", both);
        Until(() => host.Find<TextBlock>("result_left") != null && host.View.Presentation?.Result?.WinnerId == "Mia", "the match the guest gave up", both);
        host.Save("nearby-gave-up-" + suffix);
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

    /// <summary>
    /// The connection is lost and comes back (N4): both tables say so and go on after; a long wait offers to end the match, which the other table hears when it is back; and
    /// after the result a player who stays away has left.
    /// </summary>
    private static void CheckDrops(PreparedScenes scenes, bool spanish, double scale, string suffix)
    {
        var lit = new List<bool>(); ClientHost.KeepScreenOn = lit.Add;
        using var host = new Table(scenes, spanish, scale, spanish ? (1366, 768) : (360, 640));
        using var guest = new Table(scenes, spanish, scale, (360, 640));
        var both = new[] { host, guest };
        string T(string key, string name = "") => SceneText.T(spanish, key).Replace("{0}", name, StringComparison.Ordinal);
        bool Says(string key) => host.Texts().Contains(T(key, "Leo")) && guest.Texts().Contains(T(key, "Mia"));
        bool Quiet() => both.All(t => t.Find<StackPanel>("away_notice") == null);
        // Both players would wait two minutes before they may end a match; the check sets how long.
        void Patience(TimeSpan time) { foreach (var table in both) LanPlay.For(table.Session, scenes.Catalog!).Patience = time; }

        using (var network = Sit())
        {
            network.Switch(false);
            Until(() => Says("nearby-away"), "the word that the connection is lost", both);
            Require(both.All(t => t.Find<Button>("away_end") == null) && lit.Last(), "A short loss offers to end the match, or lets the screen go off.");
            host.Save("nearby-away-host-" + suffix); guest.Save("nearby-away-placing-" + suffix);
            // The host's player goes on with what is theirs to do, and the guest gets it when they are back.
            host.Place(both);
            network.Switch(true); LanPlay.Of(guest.Session)!.Awake();
            Until(() => Quiet() && guest.View.Presentation!.Opponent.SetupReady, "the connection to be back", both);
            guest.Place(both);
            Until(() => both.Count(t => t.Session.AwaitingOpponent && t.View.WaitingShown) == 1 && both.All(t => t.View.Presentation is { Turn.Number: 1 }), "turn 1", both);

            network.Switch(false);
            Until(() => Says("nearby-away"), "the second loss", both);
            guest.Save("nearby-away-" + suffix);
            Patience(TimeSpan.FromMilliseconds(10));
            Until(() => Says("nearby-away-long") && both.All(t => t.Find<Button>("away_end") != null), "the way to end the match", both);
            Wait(2700); // the banner of the first turn is over it until then
            guest.Save("nearby-away-long-" + suffix); host.Save("nearby-away-long-host-" + suffix);
            host.Tap("away_end");
            Until(() => host.Find<StackPanel>("stopped_notice") != null && host.Texts().Contains(T("nearby-lost", "Leo")), "the end at the host's table", both);
            Require(guest.Find<StackPanel>("stopped_notice") == null, "The guest hears without a connection.");
            network.Switch(true);
            Until(() => guest.Find<StackPanel>("stopped_notice") != null && guest.Texts().Contains(T("nearby-lost", "Mia")) && Quiet(), "the end at the guest's table", both);
            guest.Save("nearby-lost-" + suffix);
            Require(both.All(t => t.View.Presentation?.Result == null) && !lit.Last(), "A match that was ended has a winner, or keeps the screen on.");
        }
        // The guest may end it as well.
        using (var network = Sit())
        {
            network.Switch(false);
            guest.Tap("away_end");
            Until(() => guest.Find<StackPanel>("stopped_notice") != null && host.Find<StackPanel>("away_notice") != null, "the end at the guest's table alone", both);
            host.Tap("away_end");
            Until(() => host.Find<StackPanel>("stopped_notice") != null, "the end at the host's table", both);
        }
        // The host leaves in the middle: the guest has won, and is not offered another match with someone who is gone.
        using (var network = Sit())
        {
            var alone = host.Session.StartNewMatchAsync("pikachu-ex", "honey-gather"); Until(() => alone.IsCompleted, "the host's own match", both);
            Until(() => guest.Find<TextBlock>("result_left") != null && guest.Find<Button>("result_play_again") == null && guest.View.Presentation?.Result?.WinnerId == "Leo", "the match the host gave up", both);
        }
        // After the result nothing is said until the other one has been away for long: then there is no other match with them.
        using (var network = Sit())
        {
            Patience(TimeSpan.FromMilliseconds(600));
            var gone = host.Session.ConcedeAsync();
            Until(() => gone.IsCompleted && both.All(t => t.View.ResultShown && t.Find<Button>("result_play_again") != null), "the result", both);
            network.Switch(false);
            Until(() => both.All(t => t.Find<TextBlock>("result_left") != null), "the word that the other has left", both);
            Patience(TimeSpan.FromMilliseconds(10));
        }

        // A new match between the two, over a network that can be switched off.
        Network Sit()
        {
            host.OpenNearby(); host.Type("nearby_name", "Mia"); host.Tap("nearby_host");
            Until(() => host.Find<TextBlock>("nearby_host_code") != null, "the code", both);
            var network = new Network(LanCode.Read(host.Find<TextBlock>("nearby_host_code")!.Text!)!);
            guest.OpenNearby(); guest.Type("nearby_name", "Leo"); guest.Tap("nearby_join");
            guest.Type("nearby_code", network.Code); guest.Tap("nearby_join_go");
            Until(() => host.Title == T("nearby-asks", "Leo"), "the question", both);
            host.Tap("nearby_accept");
            Until(() => both.All(t => t.Seated("Mia", "Leo")), "the match at both tables", both);
            return network;
        }
    }

    /// <summary>Stands between a guest and a host, and can be switched off: then every connection through it is cut, and a new one is hung up on.</summary>
    private sealed class Network : IDisposable
    {
        private readonly LanListener _listener;
        private readonly System.Net.IPEndPoint _host;
        private readonly CancellationTokenSource _closing = new();
        private readonly List<Stream> _open = [];
        private bool _on = true;
        public string Code { get; }

        public Network(System.Net.IPEndPoint host)
        {
            _host = host;
            (_listener, int port) = Listen();
            Code = LanCode.Write(new(System.Net.IPAddress.Loopback, port));
            _ = Task.Run(AcceptAsync);
            static (LanListener, int) Listen()
            {
                foreach (int port in LanCode.Ports)
                    try { return (new(System.Net.IPAddress.Loopback, port), port); }
                    catch (Exception) { /* The host, or something else, has this one. */ }
                throw new InvalidOperationException("No port is free.");
            }
        }
        private async Task AcceptAsync()
        {
            try { while (true) _ = CarryAsync(await _listener.AcceptAsync(_closing.Token)); }
            catch (Exception) { /* Closed. */ }
        }
        private async Task CarryAsync(Stream guest)
        {
            await using var _ = guest;
            try
            {
                await using var host = await LanConnection.ConnectAsync(_host.Address, _host.Port, _closing.Token);
                lock (_open) { if (!_on) return; _open.Add(guest); _open.Add(host); }
                var ways = new[] { guest.CopyToAsync(host, _closing.Token), host.CopyToAsync(guest, _closing.Token) };
                await Task.WhenAny(ways);
                await guest.DisposeAsync(); await host.DisposeAsync();
                await Task.WhenAll(ways);
            }
            catch (Exception) { /* Cut. */ }
        }
        public void Switch(bool on)
        {
            Stream[] cut;
            lock (_open) { _on = on; cut = on ? [] : [.. _open]; if (!on) _open.Clear(); }
            foreach (var stream in cut) stream.Dispose();
        }
        public void Dispose() { Switch(false); _closing.Cancel(); _listener.Dispose(); }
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
