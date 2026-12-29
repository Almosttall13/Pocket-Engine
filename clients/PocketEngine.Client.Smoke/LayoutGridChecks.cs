using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;
using PocketEngine.Tests;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The size grid's drawn half (Milestone 5 L2). The portable grid judges the geometry alone; this draws the table at every size of the same grid,
/// at both text sizes, in English and Spanish, with a Bench of 3 and 5 and a hand of 1 and 10, and judges what needs a window: that text fits,
/// that text keeps a readable size and grows with the table, and that the surfaces over the table (sheets, drawers, an inspected card, the
/// choices, the play zone) stay on screen with controls large enough to tap. It captures nothing. Run alone with <c>--layout-grid-only</c>.
/// </summary>
public static class LayoutGridChecks
{
    private const string Rules = "docs/client/architecture/layout-rules.md";
    /// <summary>Text is measured, and controls are drawn on whole pixels: up to this far from the rule or the recorded fault is the same.</summary>
    private const double Tolerance = 1;
    private static readonly List<(string Size, string Where, LayoutFault Fault)> _found = [];
    /// <summary>What each piece of text on the table measures on the reference phone, which text on larger tables grows from.</summary>
    private static readonly Dictionary<string, double> _phoneText = new(StringComparer.Ordinal);
    private static string _size = "", _where = "";
    private static bool _large;
    /// <summary>The surface being measured was open while the window was resized.</summary>
    private static bool _resized;
    /// <summary>Where each surface and its controls are when it is opened at a size, by setting, size and name.</summary>
    private static readonly Dictionary<string, Rect> _opened = new(StringComparer.Ordinal);
    private static Window? _window;
    private static int _cases, _surfaces, _texts;

    /// <param name="args"><c>--part=table</c> or <c>--part=surfaces</c> runs half of it, so two processes can share the work; both by default.</param>
    public static void Run(PreparedScenes scenes, string[] args)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        string? part = args.FirstOrDefault(a => a.StartsWith("--part=", StringComparison.Ordinal))?["--part=".Length..];
        if (part is not (null or "table" or "surfaces")) throw new ArgumentException("--part is table or surfaces, not " + part + ".");
        var clock = Stopwatch.StartNew();
        CheckMeasuring();
        ImmutableHashSet<string> judged = [];
        if (part != "surfaces")
        {
            judged = judged.Union(LayoutRules.TableText);
            foreach (int bench in new[] { 3, 5 })
                foreach (int hand in new[] { 1, 10 })
                    foreach (bool spanish in new[] { false, true })
                        foreach (double text in new[] { 1, 1.5 })
                            Table(scenes, bench, hand, spanish, text);
        }
        if (part != "table") { judged = judged.Union(LayoutRules.Surfaces); Surfaces(scenes); }

        var known = KnownFault.Read(File.ReadAllText(Path.Combine(Root(), Rules)));
        // The geometry's own faults are the portable grid's to keep exact; here none may be new.
        var problems = KnownFault.Disagreements(_found.Where(f => judged.Contains(f.Fault.Rule)), known.Where(k => judged.Contains(k.Rule)), Tolerance, complete: true)
            .AddRange(KnownFault.Disagreements(_found.Where(f => !judged.Contains(f.Fault.Rule)), known, Tolerance, complete: false));
        if (problems.Length > 0) throw new InvalidOperationException("The layout grid and the known faults in " + Rules + " disagree:\n" + string.Join("\n", problems));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Layout grid (M5 L2): {_cases} tables and {_surfaces} surfaces drawn over {LayoutRules.Sizes.Length} sizes, both languages and both text sizes, and {_texts} texts measured in {clock.Elapsed.TotalSeconds:0} s; every fault is a known item of layout-rules.md."));
    }

    /// <summary>The measuring itself: text that is too wide, cut or too small is found, and text that fits is not.</summary>
    private static void CheckMeasuring()
    {
        static TextBlock Text(string text, double size, bool wrap = false) { var block = SceneText.Prose(text, size); block.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap; return block; }
        void Expect(string what, Control content, params string[] rules)
        {
            var root = new Border { Width = 60, Height = 40, Child = content };
            var window = _window = new Window { Width = 200, Height = 200, Content = new Canvas { Children = { root } } };
            window.Show(); Pump();
            _found.Clear(); ZoneText("probe", root, 1, what);
            var names = _found.Select(f => f.Fault.Name).ToArray();
            if (!names.SequenceEqual(rules)) throw new InvalidOperationException($"The layout grid finds [{string.Join(", ", names)}] for text that {what}, not [{string.Join(", ", rules)}].");
            window.Close(); _found.Clear();
        }
        string fit = LayoutRules.TextFit + ": probe", cut = LayoutRules.TextFit + ": probe text cut", small = LayoutRules.TextSize + ": probe";
        const string Long = "Discard pile";
        Expect("fits", Text("Deck", 10));
        Expect("wraps with a space at the end of its line", Text("Deck and pile", 10, wrap: true));
        Expect("is wider than its zone", new Canvas { Children = { Text(Long, 14) } }, fit);
        Expect("has no room for its lines", new Border { Height = 14, Child = Text(Long, 12, wrap: true) }, cut);
        var trimmed = Text(Long, 14); trimmed.TextTrimming = TextTrimming.CharacterEllipsis;
        Expect("ends in an ellipsis", trimmed, cut);
        Expect("is shrunk until it fits", new Viewbox { Stretch = Stretch.Uniform, Child = Text(Long + " of the table", 14) }, small);
    }

    // ---- The table itself ----

    private static void Table(PreparedScenes scenes, int bench, int hand, bool spanish, double text)
    {
        var model = Model(spanish ? scenes.Spanish : scenes.English, bench, hand);
        var view = new BattlefieldView(scenes with { English = model, Spanish = model }, spanish, text);
        var window = new Window { Width = 360, Height = 640, Content = view };
        _window = window; window.Show(); Pump();
        // The reference phone first: other sizes' text is compared with it.
        foreach (var size in LayoutRules.Sizes.OrderBy(s => s is { Width: 360, Height: 640 } ? 0 : 1))
        {
            Resize(window, view, size);
            _where = $"{size.Class} {size}, {Setting(spanish, text)}, Bench of {bench}, hand of {hand}";
            _cases++;
            GeometryChecks.Drawn(view, _where);
            var geometry = view.Geometry!;
            // The portable grid judges the zones a match really draws: the same names, no fewer and no more.
            var expected = LayoutRules.Stage(bench).Select(i => i.Id).Order(StringComparer.Ordinal);
            var drawn = geometry.Placements.Where(p => p.Kind == PlacementKind.Zone).Select(p => p.Id).Order(StringComparer.Ordinal);
            if (!expected.SequenceEqual(drawn, StringComparer.Ordinal))
                throw new InvalidOperationException($"{_where}: the portable grid places [{string.Join(", ", expected)}], the scene [{string.Join(", ", drawn)}].");
            Found(LayoutRules.Judge(geometry, PackagedLayout.Default, new(size.Width, size.Height) { BenchCapacity = bench, Stage = LayoutRules.Stage(bench), OpponentHand = hand }));
            double growth = Math.Clamp(geometry.Stage.Width / LayoutRules.GrowthWidth, 1, LayoutRules.MaxGrowth);
            var stage = view.Stage!;
            for (int i = 0; i < stage.LayoutSnapshot.Length; i++)
            {
                var place = stage.LayoutSnapshot[i];
                ZoneText(LayoutRules.NameOf(place.Id, place.Opponent), stage.Children[i], growth, bench + "/" + hand + "/" + spanish + "/" + text + "/" + place.Id);
            }
            ZoneText(GeometryIds.PlayerHud, stage.PlayerHud.Children.Single(), growth, bench + "/" + hand + "/" + spanish + "/" + text + "/player-hud");
        }
        window.Close(); Pump();
    }

    /// <summary>The text of one zone: inside it, whole unless it is a name, no smaller than the rules allow, and grown with the table.</summary>
    private static void ZoneText(string zone, Control root, double growth, string key)
    {
        bool card = root is CardTile || root.GetVisualDescendants().OfType<CardTile>().Any();
        int index = 0;
        foreach (var text in Texts(root))
        {
            string id = key + "/" + index++;
            _texts++;
            var (scale, ink) = Ink(text, root);
            var room = new Rect(root.Bounds.Size);
            // A card's HP badge may rise over its card's top edge; its sides hold it.
            double beyond = Math.Max(-ink.X, ink.Right - room.Width);
            if (!card) beyond = Math.Max(beyond, Math.Max(-ink.Y, ink.Bottom - room.Height));
            Report(LayoutRules.TextFit, zone, beyond, $"\"{Short(text)}\" at {Say(ink)} in {Say(room)}");
            Report(LayoutRules.TextFit, zone + " text cut", Cut(text) ? text.FontSize * scale : 0, $"\"{Short(text)}\" is cut at {text.FontSize * scale:0.#} dp in {Say(room)}", when: !card && !IsName(text));
            // Text on a card is the card's own (it is printed at the card's scale); the rest are zone labels and controls.
            if (card) continue;
            double shown = text.FontSize * scale;
            Report(LayoutRules.TextSize, zone, LayoutRules.MinText - shown, $"\"{Short(text)}\" is drawn at {shown:0.##} dp");
            if (_size == "360x640") _phoneText[id] = shown;
            // Only from 600 dp of width, and from the size it has on the phone, where it may be shrunk to fit; controls are drawn on whole pixels, so within 1%.
            else if (_large && _phoneText.TryGetValue(id, out double phone))
                Report(LayoutRules.TextGrowth, zone, phone * growth * .99 - shown, $"\"{Short(text)}\" is {shown:0.##} dp, {phone:0.##} on the phone, should be {phone * growth:0.##}");
        }
    }

    // ---- What opens over it ----

    /// <summary>
    /// The surfaces, at every size in both languages and text sizes, measured twice. Opened (or, for a choice, drawn again) at each size: is the
    /// layout for that size right? Then opened once on a phone and once on a large window and carried through every size by ordinary resizes, with
    /// nothing drawn again: does an open surface follow the window? The second is reported under rules of its own.
    /// </summary>
    private static void Surfaces(PreparedScenes scenes)
    {
        var session = new ClientSession(scenes.Catalog!);
        var view = new BattlefieldView(scenes, false, 1, liveFactory: _ => session);
        var window = new Window { Width = 360, Height = 640, Content = view };
        _window = window; window.Show(); Pump();
        void Start(string scenario)
        {
            Complete(session.StartAsync(scenario)); Ready();
        }
        // A match that cannot go on admits nothing: it is ready once its notice is laid out.
        void Ready() => Until(() => session.Trouble != MatchTrouble.None ? view.Stage?.IsArrangeValid == true : view.Presentation is { IsReadOnly: false } && session.CanAdmit(DisplayStamp.Of(view.Presentation)) && view.Stage?.IsArrangeValid == true);
        // open puts the surfaces on screen for the window as it is; surfaces names them; close, if any, takes them away.
        void Each(string name, Action open, Func<(string Name, Control Surface)[]> surfaces, Action? close = null)
        {
            foreach (bool spanish in new[] { false, true })
                foreach (double text in new[] { 1, 1.5 })
                {
                    string setting = Setting(spanish, text);
                    view.SetLanguage(spanish); view.SetTextScale(text); Pump(); Ready();
                    foreach (var size in LayoutRules.Sizes)
                    {
                        Resize(window, view, size);
                        _where = $"{name}, {size.Class} {size}, {setting}";
                        open();
                        foreach (var (surface, control) in surfaces()) Surface(surface, control, view, setting);
                        close?.Invoke();
                    }
                    // 899 dp is the widest table whose side panels are drawers, so every surface can be opened there.
                    foreach (var from in LayoutRules.Sizes.Where(s => s.ToString() is "360x640" or "899x1440"))
                    {
                        Resize(window, view, from);
                        _where = $"{name}, opened at {from}, {setting}";
                        open();
                        _resized = true;
                        foreach (var size in LayoutRules.Sizes.Where(s => s != from))
                        {
                            Resize(window, view, size);
                            _where = $"{name}, {size.Class} {size}, opened at {from} and resized, {setting}";
                            foreach (var (surface, control) in surfaces()) Surface(surface, control, view, setting);
                        }
                        _resized = false;
                        close?.Invoke();
                    }
                }
        }
        // A choice is on screen as long as it is asked. Setting the text size again draws it again.
        void Redraw() { view.SetTextScale(view.Settings.TextScale); Pump(); Ready(); }
        void Close() { view.CloseOverlay(); Pump(); }
        T Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible)
            ?? throw new InvalidOperationException(_where + ": there is no " + name + " on screen.");
        void Press(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
        // An open overlay is the scrim's one child.
        Control Sheet() => (Control)Named<ScrollViewer>("drawer_scroll").GetVisualAncestors().OfType<Border>().First();
        void Menu(string? item) { view.CloseOverlay(); Press(view.Stage!.MenuButton!); if (item != null) Press(Named<Button>("menu_" + item)); }

        // A saved deck with cards this version does not have: its reason is the longest text a deck row has.
        session.SaveDeck(new("Mi mazo", ["fire"], [new("ZZ:1", "Alolan Exeggutor ex", 2), new("ZZ:2", "Professor's Research", 2), new("ZZ:3", "Origin Forme Dialga", 2)]));
        Start("02-attack");
        foreach (var (name, item) in new[] { ("menu", null), ("new match", "new-match"), ("concede", "concede"), ("settings", "settings"), ("battle log", "battle-log"), ("empty match history", "match-history") })
            Each(name, () => Menu(item), () => [(name, Sheet())], Close);
        // Playing someone nearby: each page while nobody has come, with the longest name, and the wait at the board is SharedTableChecks'.
        NearbyChecks.OnThisComputer();
        NearbySheet.ExplainsFirewall = true;
        DeckCodeHost.Scan = _ => Task.FromResult(new DeckCodeScan(null, DeckCodeScanFailure.NotAllowed));
        var remembered = NewMatchPreferences.Load();
        try
        {
            void Nearby()
            {
                Menu("new-match"); Press(Named<Button>("newmatch_nearby"));
                Named<TextBox>("nearby_name").Text = "WWWWWWWWWWWWWWWW"; Pump();
            }
            void Join() { Nearby(); Press(Named<Button>("nearby_join")); }
            Each("nearby", Nearby, () => [("nearby", Sheet())], Close);
            Each("nearby hosting", () => { Nearby(); Press(Named<Button>("nearby_host")); }, () => [("nearby hosting", Sheet())], Close);
            Each("nearby joining", () => { Join(); Named<TextBox>("nearby_code").Text = "?"; Press(Named<Button>("nearby_join_go")); }, () => [("nearby joining", Sheet())], Close);
            var host = PocketEngine.Lan.LanHost.Open(scenes.Catalog!, "WWWWWWWWWWWWWWWW", address: System.Net.IPAddress.Loopback);
            try { Each("nearby found", () => { Join(); Until(() => view.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "nearby_match")); }, () => [("nearby found", Sheet())], Close); }
            finally { Complete(host.DisposeAsync().AsTask()); }
        }
        finally { DeckCodeHost.Scan = null; view.CloseOverlay(); NewMatchPreferences.Save(remembered); }
        // The card browser: its list, and its filters with one chosen. A card it opens to read is the inspection above.
        void Cards() { Menu("cards"); Until(() => view.CardBrowser is { Shown.Count: > 0 }); }
        Control Browser() => Named<Border>("card_browser_sheet");
        Each("card browser", Cards, () => [("card browser", Browser())], Close);
        Each("card filters", () => { Cards(); Press(Named<Button>("cards_filters")); Press(Named<Button>("filter_ex")); }, () => [("card filters", Browser())], Close);
        // The decks: the list from the menu and from New match, a built-in deck, and an editor with its Details, its filters and the question before a deck is deleted.
        // The deck is one built-in deck and a half, so that it has something of everything to say.
        var most = session.Decks.Where(d => !d.IsSaved).Take(2).Select(d => session.DeckContents(d.Id)!).ToArray();
        string full = session.SaveDeck(new("Mega Charizard & Alolan Exeggutor ex", ["fire", "water", "lightning"], [.. most[0].Cards, .. most[1].Cards.Take(6).Select(c => c with { Count = 3 })]))!.Id;
        Control Decks() => Named<Border>("deck_sheet");
        void Choose() { Menu("new-match"); Press(Named<Button>("newmatch_player")); }
        void Edit() { Menu("decks"); Press(Named<Button>("deck_row_" + full)); Until(() => view.Decks!.Editing!.Finder.Shown.Count > 0); }
        void Details() { Edit(); Press(Named<Button>("deck_details")); }
        Each("decks", () => Menu("decks"), () => [("decks", Decks())], Close);
        Each("choosing a deck", Choose, () => [("choosing a deck", Decks())], Close);
        Each("built-in deck", () => { Menu("decks"); Press(view.GetVisualDescendants().OfType<Button>().First(b => b.Name == "deck_row_" + session.Decks.First(d => !d.IsSaved).Id)); Until(() => view.Decks!.Viewing!.Grid!.Cards.Count > 0); }, () => [("built-in deck", Decks())], Close);
        Each("deck editor", Edit, () => [("deck editor", Decks())], Close);
        Each("new deck", () => { Menu("decks"); Press(Named<Button>("deck_new")); Press(Named<Button>("deck_cards")); Until(() => view.Decks!.Editing!.Finder.Shown.Count > 0); }, () => [("new deck", Decks())], Close);
        Each("deck filters", () => { Edit(); Press(Named<Button>("cards_filters")); }, () => [("deck filters", Decks())], Close);
        Each("deck details", Details, () => [("deck details", Decks())], Close);
        Each("deleting a deck", () => { Details(); Press(Named<Button>("deck_delete")); }, () => [("deleting a deck", Decks())], Close);
        // A deck from a code, with the camera a phone has and its longest answer; and a deck shown as one.
        DeckCodeHost.Scan = _ => Task.FromResult(new DeckCodeScan(null, DeckCodeScanFailure.NotAllowed));
        try
        {
            Each("deck from a code", () => { Menu("decks"); Press(Named<Button>("deck_from_code")); Press(Named<Button>("deck_scan")); Until(() => view.Decks!.Importing!.Status.Length > 0); }, () => [("deck from a code", Decks())], Close);
        }
        finally { DeckCodeHost.Scan = null; }
        Each("deck as a code", () => { Menu("decks"); Press(view.GetVisualDescendants().OfType<Button>().First(b => b.Name == "deck_row_" + session.Decks.First(d => d.IsPlayableUnder(session.DefaultRulesetId)).Id)); Press(Named<Button>("deck_share")); }, () => [("deck as a code", Decks())], Close);
        session.DeleteDeck(full);
        // A result of every kind, between the decks with the longest names. Then Clear's confirmation, which is a sheet like Concede's.
        var longest = session.Decks.OrderByDescending(d => d.DisplayName.Length).Take(2).Select(d => d.DisplayName).ToArray();
        foreach (var (reason, who) in LayoutEndings.All)
            session.History.Add(new(new DateTimeOffset(2026, 9, 28, 20, 48, 0, TimeSpan.Zero), new(who, reason, 28, new(longest[0], 3, 2, 1240), new(longest[1], 2, 1, 980))));
        Each("match history", () => Menu("match-history"), () => [("match history", Sheet())], Close);
        Each("clear match history", () => { Menu("match-history"); Press(Named<Button>("match_history_clear")); }, () => [("clear match history", Sheet())], Close);
        // Match status opens from its edge tab; where the panels are docked there is none.
        bool statusOpen = false;
        Each("match status", () =>
        {
            if (!(statusOpen = view.Geometry!.Dock == 0)) return;
            Press(view.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Name == "match_status_tab"));
        }, () => statusOpen ? [("match status", Sheet())] : [], Close);
        Each("actions", () => { view.Inspect(view.Presentation!.Player.Active.Pokemon!); Pump(); }, () => [("actions", view.Inspection!)], Close);
        Each("inspection", () => { view.Inspect(view.Presentation!.Opponent.Active.Pokemon!); Pump(); }, () => [("inspection", view.Inspection!)], Close);
        Start("03-choice");
        Each("list choice", Redraw, () => [("list choice", Named<Border>("list_pick_tray")), ("list choice banner", Named<Border>("choice_banner"))]);
        Start("04-yes-no");
        Each("yes or no", Redraw, () => [("yes or no", Named<Border>("confirm_surface"))]);
        Start("05-board-pick");
        Each("board choice", Redraw, () => [("choice banner", Named<Border>("choice_banner")), ("choice eye", Named<Button>("choice_eye"))]);
        // The Energy division has the board's largest question: the card that asks, the count, and its buttons.
        Start("08-energy-division");
        Each("energy division", Redraw, () => [("energy question", Named<Border>("choice_banner")), ("energy buttons", Named<StackPanel>("board_pick_controls"))]);
        // Retreat asks on the board where to, then which Energy pays.
        Start("12-retreat-payments");
        void Retreat(string? to) { Complete(session.SelectRetreatAsync(DisplayStamp.Of(view.Presentation!), to)); Ready(); }
        void Stay() { Complete(session.CancelTargetAsync()); Ready(); }
        Each("retreat", () => Retreat(null), () => [("retreat question", Named<Border>("choice_banner")), ("retreat eye", Named<Button>("choice_eye"))], Stay);
        string benched = view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.Retreat).TargetCardId!;
        Each("retreat payment", () => Retreat(benched), () => [("retreat question", Named<Border>("choice_banner")), ("retreat payments", Named<WrapPanel>("retreat_payments"))], Stay);
        // The cards an effect showed: Hand Scope's, played once and left open. Setting the text size draws the sheet again, as the choices are.
        Start("10-revealed-cards");
        foreach (var (name, pile) in new[] { ("your discard pile", "player_discard"), ("opponent's discard pile", "opponent_discard") })
            Each(name, () => Press(Named<Button>(pile)), () => [(name, Named<Border>("card_sheet"))], () => Press(Named<Button>("card_sheet_close")));
        var scope = view.Presentation!.Hand.Cards.First(c => c.DefinitionKey == "P-A:P-A-003");
        Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), view.Presentation.Decision!.Actions.First(a => a.Role == ActionRole.PlayTrainer && a.HandCardId == scope.InstanceId).Id));
        Until(() => view.RevealShown != null); Ready();
        Each("shown cards", Redraw, () => [("shown cards", Named<Border>("card_sheet"))]);
        while (view.CardSheetShown) Press(Named<Button>("card_sheet_close"));
        Start("00-new-match");
        // The opening placement on the board: with every spot it can fill taken, and with a Bench and no Active, which the board says.
        var candidates = view.Presentation!.Decision!.Opening!.Candidates.Select(c => c.InstanceId).ToArray();
        string own = view.Presentation.Player.PlayerId;
        void Opening(string first, params string[] others) { Complete(session.EditOpeningAsync(DisplayStamp.Of(view.Presentation!), new PlaceOpeningIntent(first, [.. others]))); Ready(); }
        (string, Control)[] Spots(int bench) => [("start", view.Stage!.EndTurnButton), .. Enumerable.Range(0, bench + 1).Select(i =>
        {
            var spot = view.Stage.ControlIn(BattlefieldStage.SlotId(own, i == 0 ? null : i))!; var hand = view.Hand!;
            // Every spot takes a card that is let go on it, so nothing else may lie over it.
            if (Box(spot, view).Bottom > Box(hand, view).Y + 1) throw new InvalidOperationException(_where + ": the hand covers a spot of the opening placement.");
            return (i == 0 ? "opening active" : "opening bench " + i.ToString(CultureInfo.InvariantCulture), spot);
        })];
        int spots = view.Presentation.Player.Bench.Length;
        Each("empty opening", Redraw, () => Spots(spots));
        Opening(candidates[0], [.. candidates.Skip(1).Take(spots)]);
        Each("opening", Redraw, () => Spots(spots));
        Opening("", candidates[0]);
        Each("opening without an Active", Redraw, () => [("opening question", Named<Border>("choice_banner")), .. Spots(spots)]);
        Start("01-card-energy");
        ActionPresentation Play() => view.Presentation!.Decision!.Actions.First(a => a is { Role: ActionRole.PlayTrainer, HandCardId: not null, TargetCardId: null, TargetsEmptyBench: false });
        void Carry()
        {
            string card = Play().HandCardId!;
            var tile = view.Hand!.Children.OfType<CardTile>().First(t => t.Card.InstanceId == card);
            var from = tile.TranslatePoint(view.Hand!.VisiblePoint(tile), window)!.Value;
            window.MouseDown(from, MouseButton.Left); window.MouseMove(new Point(from.X, from.Y - 16));
            Until(() => session.IsTargeting && view.PlayZone is { IsVisible: true, Bounds.Width: > 0 });
        }
        // Let go on the opponent's side, a carried card is not played; it is put back.
        void LetGo()
        {
            var above = view.Stage!.TranslatePoint(new Point(view.Stage!.Bounds.Width / 2, view.Stage!.Bounds.Height * .08), window)!.Value;
            window.MouseMove(above); window.MouseUp(above, MouseButton.Left);
            Until(() => !view.Dragging);
            PutBack();
        }
        void PutBack() { Complete(session.CancelTargetAsync()); Ready(); }
        Each("play zone", Carry, () => [("play zone", view.PlayZone ?? throw new InvalidOperationException(_where + ": the play zone is gone."))], LetGo);
        // A tapped card that needs another step parks at the stage's edge.
        Each("parked card", () => { Complete(session.SelectSourceAsync(DisplayStamp.Of(view.Presentation!), Play().HandCardId!)); Ready(); }, () => [("parked card", Named<CardTile>("parked_card"))], PutBack);
        // Every way a match can end, on the final board of one that was conceded: the engine's own endings are ResultTests'. Two-digit turns and four-digit damage.
        var names = session.Decks.OrderByDescending(d => d.DisplayName.Length).Take(2).ToArray();
        Complete(session.StartNewMatchAsync(names[0].Id, names[1].Id)); Ready();
        Complete(session.ConcedeAsync()); Until(() => view.ResultShown); Ready();
        var ended = view.Presentation!;
        foreach (var (reason, who) in LayoutEndings.All)
        {
            view.ShowPreview(LayoutEndings.Of(ended, reason, who)); Pump();
            Each($"result {reason} {who}", () => { if (!view.ResultShown) Press(view.Stage!.EndTurnButton); Redraw(); }, () => [("result", Named<Border>("result_sheet"))]);
        }
        Each("final board", () => { Redraw(); if (view.ResultShown) Press(Named<Button>("result_look")); }, () => [("result button", view.Stage!.EndTurnButton)]);
        view.ShowPreview(null); Pump();
        // The connection to a player nearby is lost, whose name is the longest there is: at first, and once the match may be ended.
        Start("01-card-energy");
        foreach (bool mayEnd in new[] { false, true })
            Each(mayEnd ? "away for long" : "away", () => { view.PreviewAway(("WWWWWWWWWWWWWWWW", mayEnd)); Redraw(); },
                () => [("away", Named<StackPanel>("away_notice"))], () => { view.PreviewAway(null); Pump(); });
        // A match that cannot go on says so where its result would be: paused, when nothing was lost, and stopped.
        foreach (bool stopped in new[] { false, true })
        {
            using var failure = StoppedChecks.FailNext(session, stopped);
            Start("01-card-energy");
            failure.Arm();
            Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation!), view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.EndTurn).Id));
            Ready();
            string name = stopped ? "stopped match" : "paused match";
            Each(name, Redraw, () => [(name, Named<StackPanel>("stopped_notice"))]);
        }
        window.Close(); Pump();
        Complete(session.CloseAsync());
    }

    /// <summary>One surface: on screen, its controls large enough, its text whole and inside its control or the surface.</summary>
    private static void Surface(string name, Control surface, BattlefieldView view, string setting)
    {
        _surfaces++;
        int part = 0;
        var window = new Rect(view.Bounds.Size);
        var box = Box(surface, view);
        Place(name, box);
        if (surface is CardTile) Report(LayoutRules.SurfaceTap, name, LayoutRules.MinTap - Math.Min(box.Width, box.Height), $"{Say(box)}");
        Report(LayoutRules.SurfaceOnScreen, name, new[] { -box.X, -box.Y, box.Right - window.Right, box.Bottom - window.Bottom }.Max(), $"{Say(box)} in {Say(window)}");
        foreach (var button in surface.GetVisualDescendants().OfType<Button>().Prepend(surface as Button).OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0 && b.TemplatedParent == null))
        {
            var tap = Box(button, view);
            string control = name + " " + NameOf(button);
            Place(control, tap);
            Report(LayoutRules.SurfaceTap, control, LayoutRules.MinTap - Math.Min(tap.Width, tap.Height), $"{Say(tap)}");
            // What a scroller holds may be below its edge, but not beside it.
            bool scrolls = button.GetVisualAncestors().TakeWhile(a => a != surface).OfType<ScrollViewer>().Any();
            double beyond = Math.Max(-tap.X, tap.Right - window.Right);
            if (!scrolls) beyond = Math.Max(beyond, Math.Max(-tap.Y, tap.Bottom - window.Bottom));
            Report(LayoutRules.SurfaceOnScreen, control, beyond, $"{Say(tap)} in {Say(window)}");
        }
        // The cards and card slots a surface holds have a place too.
        foreach (var held in surface.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0
            && (c is CardTile || c is CardFace && !c.GetVisualAncestors().OfType<CardTile>().Any() || c is Border { Name: { } slot } && Regex.IsMatch(slot, "^choice_slot_\\d+$"))))
            Place(name + (held is Border ? " slot" : " card"), Box(held, view));
        foreach (var text in Texts(surface))
        {
            if (text.GetVisualAncestors().OfType<CardFace>().Any()) continue; // a card's own text: LargeTextChecks and CardFaceChecks
            _texts++;
            var button = text.GetVisualAncestors().TakeWhile(a => a != surface).OfType<Button>().FirstOrDefault(b => b.TemplatedParent == null);
            Control holder = button ?? surface;
            bool scrolls = text.GetVisualAncestors().TakeWhile(a => a != holder).OfType<ScrollViewer>().Any();
            string what = name + " " + (button == null ? "text" : NameOf(button));
            var (scale, ink) = Ink(text, holder);
            double beyond = Math.Max(-ink.X, ink.Right - holder.Bounds.Width);
            if (!scrolls) beyond = Math.Max(beyond, Math.Max(-ink.Y, ink.Bottom - holder.Bounds.Height));
            Report(LayoutRules.SurfaceTextFit, what, beyond, $"\"{Short(text)}\" at {Say(ink)} in {Say(new Rect(holder.Bounds.Size))}");
            Report(LayoutRules.SurfaceTextFit, what + " cut", Cut(text) ? text.FontSize * scale : 0, $"\"{Short(text)}\" is cut in {Say(new Rect(holder.Bounds.Size))}", when: !IsName(text));
            Report(LayoutRules.SurfaceTextSize, what, LayoutRules.MinText - text.FontSize * scale, $"\"{Short(text)}\" is drawn at {text.FontSize * scale:0.##} dp");
        }

        // Opened at this size, its place is noted; resized to it, it should be in that place.
        void Place(string what, Rect at)
        {
            string key = $"{setting}/{_size}/{name}/{part++}";
            if (!_resized) _opened[key] = at;
            else if (_opened.TryGetValue(key, out var opened))
                Report(LayoutRules.ResizedPlace, what, new[] { at.X - opened.X, at.Y - opened.Y, at.Right - opened.Right, at.Bottom - opened.Bottom }.Max(Math.Abs), $"{Say(at)}, but {Say(opened)} when opened at this size");
        }
    }

    // ---- Measuring ----

    private static IEnumerable<TextBlock> Texts(Control root) => root.GetVisualDescendants().OfType<TextBlock>().Prepend(root as TextBlock).OfType<TextBlock>()
        .Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0 && !string.IsNullOrWhiteSpace(t.Inlines is { Count: > 0 } ? t.Inlines.Text : t.Text) && t.Opacity > 0);

    /// <summary>How much a text is scaled where it is drawn (a Viewbox shrinks it), and the box of its letters in <paramref name="root"/>.</summary>
    private static (double Scale, Rect Ink) Ink(TextBlock text, Visual root)
    {
        var box = Box(text, root);
        double scale = text.Bounds.Width <= 0 ? 1 : box.Width / text.Bounds.Width;
        double width = Math.Min(box.Width, text.TextLayout.TextLines.Max(l => l.Width) * scale);
        double left = text.TextAlignment switch { TextAlignment.Center => box.X + (box.Width - width) / 2, TextAlignment.Right => box.Right - width, _ => box.X };
        return (scale, new Rect(left, box.Y, width, box.Height));
    }

    /// <summary>Whether letters are missing: an ellipsis, lines left out because the block has no room for them, or lines larger than the block.</summary>
    private static bool Cut(TextBlock text) => text.TextLayout.TextLines.Any(l => l.HasCollapsed) || text.TextLayout.TextLines.Sum(l => l.Length) < Length(text)
        || text.TextLayout.Height > text.Bounds.Height + 1 || text.TextLayout.TextLines.Any(l => l.Width > text.Bounds.Width + 1);

    private static int Length(TextBlock text) => text.Inlines is { Count: > 0 } inlines ? inlines.Sum(i => i is global::Avalonia.Controls.Documents.Run run ? run.Text?.Length ?? 0 : 1) : text.Text?.Length ?? 0;

    /// <summary>The names that may end in an ellipsis: a player's on a HUD bar and a deck's. What a deck's row says under the name wraps, and is judged like any other text.</summary>
    private static bool IsName(TextBlock text) => text.TextTrimming != TextTrimming.None
        && text.GetVisualAncestors().Prepend(text).OfType<Control>().Any(a => a.Name is "hud_bar" or "deck_name" || a.Name?.StartsWith("deck_row_", StringComparison.Ordinal) == true || a.Name?.StartsWith("newmatch_", StringComparison.Ordinal) == true && a.Name != "newmatch_start");

    /// <summary>A control's name without what it was made for (a deck, a number).</summary>
    private static string NameOf(Button button) => button.Name == null ? "button" : Regex.Replace(button.Name, "^(newmatch_(?!start)[a-z]+|choice_option|choice_text|filter|deck_row|deck_open|deck_energy)_.*$", "$1");

    private static void Found(IEnumerable<LayoutFault> faults) { foreach (var fault in faults) _found.Add((_size, _where, fault)); }
    private static void Report(string rule, string what, double by, FormattableString detail, bool when = true)
    {
        if (!when || by <= (rule is LayoutRules.TextFit or LayoutRules.SurfaceTextFit or LayoutRules.SurfaceOnScreen ? .5 : rule == LayoutRules.ResizedPlace ? Tolerance : LayoutRules.Slack)) return;
        if (_resized && rule != LayoutRules.ResizedPlace)
        {
            // A fault the surface also has when it is opened at this size is not the resize's (a control too small to tap is so at any size,
            // and match status cannot be opened where it is docked).
            if (_found.Any(f => (f.Size == _size || rule == LayoutRules.SurfaceTap) && f.Fault.Rule == rule && f.Fault.What == what && f.Fault.Short + Tolerance >= by)) return;
            rule = LayoutRules.Resized + rule;
        }
        _found.Add((_size, _where, new(rule, what, null, by, detail.ToString(CultureInfo.InvariantCulture))));
    }

    /// <summary>The prepared match with this many Bench slots and hand cards: Pokémon and empty slots, two-digit piles, and effects on both players.</summary>
    internal static BattlefieldPresentation Model(BattlefieldPresentation basis, int bench, int hand)
    {
        var pokemon = basis.Player.Active.Pokemon!;
        CardPresentation Card(string id, CardPresentation card) => card with { InstanceId = "grid-" + id };
        PlayerBoardPresentation Board(PlayerBoardPresentation board, string side) => board with
        {
            OpeningHidden = false, Active = new(null, Card(side + "-active", pokemon) with { Damage = 10 }),
            // The first slot is taken, the others are empty and say so.
            Bench = [.. Enumerable.Range(1, bench).Select(i => new PokemonSlotPresentation(i, i == 1 ? Card(side + "-bench", pokemon) : null))],
            StandingEffects = ["Attacks +10", "Retreat -1"],
        };
        return basis with
        {
            Table = basis.Table! with { BenchCapacity = bench }, Player = Board(basis.Player, "own"), Stadium = null,
            Opponent = Board(basis.Opponent, "opponent") with { HandCount = hand },
            Hand = new([.. Enumerable.Range(0, hand).Select(i => Card("hand-" + i.ToString(CultureInfo.InvariantCulture), basis.Hand.Cards[i % basis.Hand.Cards.Length]))]),
        };
    }

    private static void Resize(Window window, BattlefieldView view, GridSize size)
    {
        _size = size.ToString(); _large = size.Width >= LayoutRules.LargeWidth;
        window.Width = size.Width; window.Height = size.Height; Pump();
        if (view.Bounds.Width != size.Width || view.Bounds.Height != size.Height) { Pump(); }
        if (view.Bounds.Width != size.Width || view.Bounds.Height != size.Height)
            throw new InvalidOperationException($"The table is {view.Bounds.Size}, not {size}.");
    }

    private static string Setting(bool spanish, double text) => (spanish ? "Spanish" : "English") + (text > 1 ? ", Large text" : ", Standard text");
    private static string Short(TextBlock text) { string all = (text.Inlines is { Count: > 0 } ? text.Inlines.Text : text.Text) ?? ""; return all.Length > 30 ? all[..30] + "…" : all; }
    private static string Say(Rect r) => LayoutRules.Text(new(r.X, r.Y, r.Width, r.Height));
    private static Rect Box(Visual visual, Visual to)
    {
        var a = visual.TranslatePoint(default, to)!.Value; var b = visual.TranslatePoint(new Point(visual.Bounds.Width, visual.Bounds.Height), to)!.Value;
        return new(a, b);
    }
    private static string Root()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, Rules))) return folder.FullName;
        throw new DirectoryNotFoundException("No folder above the harness holds " + Rules + ".");
    }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition()) { if (clock.ElapsedMilliseconds > 20000) throw new TimeoutException("Layout grid timed out: " + _where); Pump(); Thread.Sleep(5); }
        Pump();
    }
    /// <summary>Lays the window out. Nothing is rendered: the grid reads positions, not pixels.</summary>
    private static void Pump() { Dispatcher.UIThread.RunJobs(); _window?.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
}
