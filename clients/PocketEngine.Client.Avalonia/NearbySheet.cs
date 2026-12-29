using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.DeckCodes;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The sheet for playing someone on the same network (Milestone 11 N3), opened from New match: your name and deck, then Host or Join. Hosting shows a code to type and to
/// scan, and asks before anyone is let in; joining lists the matches on the network (N5) and takes a code. After a match it waits for the other player to want another one. It shows <see cref="LanPlay"/>, which
/// does the work and lives longer; closing the sheet withdraws whatever was still open.
/// </summary>
internal sealed class NearbySheet(TableContext table, OverlayHost overlay)
{
    private LanPlay? _followed;
    /// <summary>The page with the code to type, instead of the first one.</summary>
    private bool _joining;
    // What was typed, kept while the sheet is drawn again.
    private string? _name;
    private string _code = "";

    /// <summary>Whether the page explains Windows' firewall. The checks draw it everywhere.</summary>
    internal static bool ExplainsFirewall { get; set; } = OperatingSystem.IsWindows();

    private LanPlay? Play => table.Session is { } session && table.Scenes?.Catalog is { } catalog ? LanPlay.For(session, catalog) : null;

    /// <summary>Listens to the session's <see cref="LanPlay"/> once there is one.</summary>
    public void Follow()
    {
        if (table.Lan is not { } play || _followed == play) return;
        Leave();
        _followed = play; play.Changed += Changed; play.FoundChanged += ListFound;
    }
    /// <summary>The view is gone. What it showed goes on.</summary>
    public void Leave()
    {
        if (_followed != null) { _followed.Changed -= Changed; _followed.FoundChanged -= ListFound; _followed.StopLooking(); }
        _followed = null;
        _watch?.Stop(); _keyboard = null; _covered = default;
    }

    // ---- The on-screen keyboard, which comes up over the sheet's boxes ----

    private IInputPane? _keyboard;
    /// <summary>
    /// Looks where the keyboard is while the sheet is open. Its event does not come on every phone: Avalonia raises it on Android 12 only for a keyboard that slides in,
    /// which it did not on the Moto G. Where it is can always be read.
    /// </summary>
    private DispatcherTimer? _watch;
    /// <summary>The part of the window the keyboard covers.</summary>
    private Rect _covered;
    private Border? _sheet;

    private void Look()
    {
        if (overlay.Drawer != DrawerKind.Nearby) { _watch?.Stop(); _covered = default; return; }
        if (_keyboard?.OccludedRect is { } now && (now.Height > 0 ? now : default) is var covered && covered != _covered) Cover(covered);
    }
    /// <summary>The keyboard covers this much now: the sheet stands on it, and what is typed in stays in view.</summary>
    internal void Cover(Rect covered)
    {
        _covered = covered;
        MakeRoom();
        Dispatcher.UIThread.Post(() => (table.TopLevel?.FocusManager?.GetFocusedElement() as TextBox)?.BringIntoView(), DispatcherPriority.Background);
    }
    /// <summary>Puts the sheet above the keyboard.</summary>
    /// <param name="sheet">The one that is being opened.</param>
    public void MakeRoom(Border? sheet = null)
    {
        if (sheet != null)
        {
            _sheet = sheet;
            if ((_keyboard ??= table.TopLevel?.InputPane) != null)
            {
                _watch ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => Look());
                _watch.Start();
            }
        }
        if (_sheet == null || overlay.Drawer != DrawerKind.Nearby || table.TopLevel is not { } window) return;
        // The layer may end above the window's edge, over the system's own bar.
        double bottom = overlay.Layer.TranslatePoint(new Point(0, overlay.Layer.Bounds.Height), window)?.Y ?? window.Bounds.Height;
        double under = _covered.Height > 0 ? Math.Max(0, bottom - _covered.Y) : 0, margin = OverlaySurface.NewMatch.Margin;
        _sheet.Margin = new Thickness(margin, margin, margin, margin + under);
    }

    // ---- The matches on this network ----

    /// <summary>The list on screen, which is filled by itself: the rest of the page stays, and the keyboard with it.</summary>
    private StackPanel? _found;
    /// <summary>Joins the match with this code.</summary>
    private Action<string>? _join;

    /// <summary>The list, which looks for matches as long as it is on screen, whatever takes it away.</summary>
    private StackPanel FoundList(LanPlay play, Action<string> join)
    {
        var list = _found = new StackPanel { Name = "nearby_found", Spacing = 8 };
        _join = join;
        AutomationProperties.SetLiveSetting(list, AutomationLiveSetting.Polite);
        list.AttachedToVisualTree += (_, _) => { if (_found == list) play.Look(); };
        // The page may only be drawn again, with a list of its own that goes on looking.
        list.DetachedFromVisualTree += (_, _) => { if (_found == list) { _found = null; play.StopLooking(); } };
        ListFound();
        return list;
    }

    private void ListFound()
    {
        if (_found is not { } list || Play is not { } play) return;
        double scale = table.TextScale;
        list.Children.Clear();
        if (play.Found.Count == 0)
        {
            var none = SceneText.Prose(table.T("nearby-searching"), 14 * scale); none.Name = "nearby_searching";
            list.Children.Add(none);
        }
        foreach (var (host, code) in play.Found)
        {
            var row = overlay.NewMatch.Row("nearby_match", host, null, wraps: true);
            AutomationProperties.SetName(row, table.T("nearby-join-found").Replace("{0}", host, StringComparison.Ordinal));
            row.Click += (_, _) => _join?.Invoke(code);
            list.Children.Add(row);
        }
    }

    private void Changed()
    {
        if (table.Machine.Surface != SurfaceState.Ready) return; // drawn again when it is back
        // Someone may ask while the player types on another page, or looks at the board.
        if (overlay.Drawer == DrawerKind.Nearby && overlay.Visible) overlay.Open(DrawerKind.Nearby);
        table.Results.Refresh();
    }

    /// <summary>One page back; false when the sheet is to close.</summary>
    public bool Back()
    {
        if (!_joining || Play is not { Stage: LanStage.Idle } play) return false;
        _joining = false; play.ClearProblem();
        overlay.Open(DrawerKind.Nearby);
        return true;
    }

    /// <summary>Opens the sheet at its first page.</summary>
    public void Enter() { _joining = false; Play?.ClearProblem(); overlay.Open(DrawerKind.Nearby); }

    /// <summary>The player closed the sheet.</summary>
    public void Closed() { _joining = false; table.Lan?.Cancel(); }

    /// <summary>Another match with the same deck.</summary>
    public void PlayAgain() { if (Play is { } play && Deck() is { } deck) table.Run(IntentKind.StartMatch, () => play.AgainAsync(deck)); }

    private string? Deck() => table.Session is { } session ? overlay.NewMatch.EffectivePicks(session, overlay.NewMatch.Ruleset(session)).Player : null;

    public StackPanel Content()
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(14, 4, 14, 8), Name = "nearby" };
        if (table.Session is not { } session || Play is not { } play) return panel;
        Follow();
        double scale = table.TextScale;
        switch (play.Stage)
        {
            case LanStage.Hosting: Hosting(); break;
            case LanStage.Asked:
                Title(Named("nearby-asks"));
                Button("nearby_accept", "nearby-accept", true, () => table.Run(IntentKind.StartMatch, play.AcceptAsync));
                Button("nearby_decline", "nearby-decline", false, play.Decline);
                break;
            case LanStage.Looking: Waiting(table.T("nearby-looking")); break;
            case LanStage.Asking: Waiting(Named("nearby-asking")); break;
            case LanStage.Again: Waiting(Named("nearby-again-waiting")); break;
            case LanStage.Dealing: Title(table.T("nearby-dealing")); break;
            default: if (play.Playing) { _joining = false; Again(); } else if (_joining) Joining(); else First(); break;
        }
        return panel;

        string Named(string key) => table.T(key).Replace("{0}", play.Other, StringComparison.Ordinal);
        TextBlock Title(string text)
        {
            var title = SceneText.Name(text, 18 * scale); title.Name = "nearby_title";
            title.TextWrapping = TextWrapping.Wrap; title.TextTrimming = TextTrimming.None;
            AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
            panel.Children.Add(title);
            return title;
        }
        void Say(string key) => panel.Children.Add(SceneText.Prose(table.T(key), 14 * scale));
        void Label(string key) { var label = SceneText.Prose(table.T(key), 13 * scale); label.Margin = new Thickness(0, 6, 0, 0); panel.Children.Add(label); }
        void Problem()
        {
            if (play.Problem is not { } key) return;
            var problem = SceneText.Prose(table.T(key), 14 * scale); problem.Name = "nearby_problem"; problem.Foreground = ClientTheme.Brush("danger");
            AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
            panel.Children.Add(problem);
        }
        Button Button(string name, string key, bool primary, Action press)
        {
            var button = new Button { Name = name, Content = SceneText.Name(table.T(key), 15 * scale), MinHeight = 52,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (primary) ClientTheme.Primary(button);
            button.Click += (_, _) => press();
            panel.Children.Add(button);
            return button;
        }
        TextBox Box(string name, string key, string text, int length, Action<string> typed, Action entered)
        {
            Label(key);
            var box = new TextBox { Name = name, Text = text, MaxLength = length, FontSize = 15 * scale, MinHeight = 48, VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(10), ContextFlyout = null };
            AutomationProperties.SetName(box, table.T(key));
            box.TextChanged += (_, _) => typed(box.Text ?? "");
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; entered(); } };
            panel.Children.Add(box);
            return box;
        }
        void DeckRow() => overlay.NewMatch.AddDeck(panel, session, "nearby_deck", "your-deck", Deck(), "deck-choose", DeckSide.Player, (picks, id) => picks with { PlayerDeck = id }, DrawerKind.Nearby);

        void First()
        {
            Title(table.T("nearby")); Say("nearby-about"); Problem();
            _name ??= overlay.NewMatch.Picks().PlayerName ?? "";
            Button host = null!, join = null!;
            void Ready() => host.IsEnabled = join.IsEnabled = LanPlay.CleanName(_name).Length > 0 && Deck() != null;
            Box("nearby_name", "nearby-name", _name, LanPlay.NameLength, text => { _name = text; Ready(); }, () => table.TopLevel?.FocusManager?.Focus(host));
            DeckRow();
            host = Button("nearby_host", "nearby-host", true, () =>
            {
                if (Keep() is not { } name || Deck() is not { } deck) return;
                play.Host(name, deck, overlay.NewMatch.Ruleset(session));
            });
            host.Margin = new Thickness(0, 8, 0, 0);
            join = Button("nearby_join", "nearby-join", true, () =>
            {
                if (Keep() == null) return;
                _joining = true; play.ClearProblem(); overlay.Open(DrawerKind.Nearby);
            });
            Ready();
        }
        // The name is kept on the device as soon as it is used.
        string? Keep()
        {
            string name = LanPlay.CleanName(_name ?? overlay.NewMatch.Picks().PlayerName);
            if (name.Length == 0) return null;
            _name = name;
            if (overlay.NewMatch.Picks().PlayerName != name) overlay.NewMatch.Pick(overlay.NewMatch.Picks() with { PlayerName = name });
            return name;
        }

        void Joining()
        {
            Title(table.T("nearby-join")); Problem();
            void Go(string code, bool found = false) { if (Keep() is { } name && Deck() is { } deck) table.Run(IntentKind.StartMatch, () => play.JoinAsync(code, name, deck, found)); }
            Label("nearby-found");
            panel.Children.Add(FoundList(play, code => Go(code, found: true)));
            Label("nearby-by-code");
            if (DeckCodeHost.Scan is { } scan)
                Button("nearby_scan", "nearby-scan", false, () => table.Run(IntentKind.Lifecycle, async () =>
                {
                    var found = await scan(new(table.T("nearby-scan"), table.T("nearby-scan-hint"), table.T("nearby-scan-other"), table.T("back")) { ForMatch = true });
                    // The game was paused behind the camera: its sheet may have been drawn again, but nothing it knows has changed.
                    if (found.Failure != DeckCodeScanFailure.None) play.Fail(found.Failure == DeckCodeScanFailure.NotAllowed ? "deck-scan-not-allowed" : "deck-scan-no-camera");
                    else if (found.Text != null) Go(found.Text);
                }));
            var box = Box("nearby_code", "nearby-code", _code, 100, text => _code = text, () => Go(_code));
            box.PlaceholderText = "ABCD-EFGH";
            Button("nearby_join_go", "nearby-join-go", false, () => Go(_code));
            Button("nearby_back", "back", false, () => Back());
        }

        void Hosting()
        {
            Title(table.T("nearby-hosting")); Problem(); Say("nearby-hosting-about");
            var picture = new DeckCodePicture(DeckCodeWriter.SmallModules(play.QrText)) { Name = "nearby_qr", Width = 180, Height = 180, HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(picture, table.T("nearby-code"));
            panel.Children.Add(picture);
            var code = SceneText.Name(play.Code, 28 * scale); code.Name = "nearby_host_code"; code.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(code);
            if (ExplainsFirewall) { var firewall = SceneText.Prose(table.T("nearby-firewall"), 12 * scale); firewall.Name = "nearby_firewall"; panel.Children.Add(firewall); }
            Button("nearby_stop", "nearby-stop", false, play.Cancel);
        }

        void Waiting(string text)
        {
            Title(text);
            Button("nearby_cancel", "cancel", false, play.Cancel);
        }

        void Again()
        {
            Title(Named("nearby-again")); Problem();
            if (play.Wanted) { var wanted = SceneText.Prose(Named("nearby-again-wanted"), 14 * scale); panel.Children.Add(wanted); }
            DeckRow();
            var again = Button("nearby_again", "play-again", true, PlayAgain);
            again.Margin = new Thickness(0, 8, 0, 0);
            again.IsEnabled = Deck() != null;
            Button("nearby_other", "nearby-other", false, play.PlaySomeoneElse);
        }
    }
}
