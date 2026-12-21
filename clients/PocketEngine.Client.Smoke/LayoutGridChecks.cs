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
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Layout grid (M5 L2): {_cases} tables and {_surfaces} surfaces drawn over {LayoutRules.Sizes.Length} sizes, both languages and both text sizes, and {_texts} texts measured in {clock.Elapsed.TotalSeconds:0} s; every fault is a known L3 item."));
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
            if (_size == "360x640") _phoneText[id] = text.FontSize;
            // Only from 600 dp of width; text that fills its zone's width or height has grown as far as it can.
            else if (_large && scale > .999 && _phoneText.TryGetValue(id, out double phone))
                Report(LayoutRules.TextGrowth, zone, phone * growth - shown, $"\"{Short(text)}\" is {shown:0.##} dp, {phone:0.##} on the phone, should be {phone * growth:0.##}");
        }
    }

    // ---- What opens over it ----

    /// <summary>The surfaces, at every size in both languages and text sizes: one live match, resized and redrawn.</summary>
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
        void Ready() => Until(() => view.Presentation is { IsReadOnly: false } && session.CanAdmit(DisplayStamp.Of(view.Presentation)) && view.Stage?.IsArrangeValid == true);
        // A choice's surfaces take their widths from the window when they are drawn, so they are drawn again at each size.
        void Each(string name, Action check, bool redraw = false)
        {
            foreach (bool spanish in new[] { false, true })
                foreach (double text in new[] { 1, 1.5 })
                {
                    view.SetLanguage(spanish); view.SetTextScale(text); Pump(); Ready();
                    foreach (var size in LayoutRules.Sizes)
                    {
                        Resize(window, view, size);
                        if (redraw) { view.SetTextScale(text); Pump(); Ready(); }
                        _where = $"{name}, {size.Class} {size}, {Setting(spanish, text)}";
                        check();
                    }
                }
        }
        T Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible)
            ?? throw new InvalidOperationException(_where + ": there is no " + name + " on screen.");
        void Press(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
        // An open overlay is the scrim's one child.
        Control Sheet() => (Control)Named<ScrollViewer>("drawer_scroll").GetVisualAncestors().OfType<Border>().First();
        void Menu(string? item) { view.CloseOverlay(); Press(view.Stage!.MenuButton!); if (item != null) Press(Named<Button>("menu_" + item)); }

        Start("02-attack");
        Each("sheets", () =>
        {
            Menu(null); Surface("menu", Sheet(), view);
            Menu("new-match"); Surface("new match", Sheet(), view);
            Menu("concede"); Surface("concede", Sheet(), view);
            Menu("settings"); Surface("settings", Sheet(), view);
            Menu("battle-log"); Surface("battle log", Sheet(), view);
            view.CloseOverlay(); Pump();
            // Match status opens from its edge tab, or is docked.
            if (view.Geometry!.Dock == 0)
            {
                Press(view.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.Width == TableGeometry.TabWidth && b.Height == TableGeometry.TabHeight));
                Named<StackPanel>("match_status"); Surface("match status", Sheet(), view);
                view.CloseOverlay(); Pump();
            }
        });
        Each("inspection", () =>
        {
            foreach (var (name, card) in new[] { ("actions", view.Presentation!.Player.Active.Pokemon!), ("inspection", view.Presentation!.Opponent.Active.Pokemon!) })
            {
                view.Inspect(card); Pump();
                Surface(name, view.Inspection!, view);
                view.CloseOverlay(); Pump();
            }
        });
        Start("03-choice");
        Each("list choice", () => { Surface("list choice", Named<Border>("list_pick_tray"), view); Surface("choice banner", Named<Border>("choice_banner"), view); }, redraw: true);
        Start("04-yes-no");
        Each("yes or no", () => Surface("yes or no", Named<Border>("confirm_surface"), view), redraw: true);
        Start("05-board-pick");
        Each("board choice", () => { Surface("choice banner", Named<Border>("choice_banner"), view); Surface("choice eye", Named<Button>("choice_eye"), view); }, redraw: true);
        Start("00-new-match");
        Each("opening", () => Surface("opening", Named<Border>("opening_tray"), view), redraw: true);
        Start("01-card-energy");
        Each("play zone", () =>
        {
            var play = view.Presentation!.Decision!.Actions.First(a => a is { Role: ActionRole.PlayTrainer, HandCardId: not null, TargetCardId: null, TargetsEmptyBench: false });
            var tile = view.Hand!.Children.OfType<CardTile>().First(t => t.Card.InstanceId == play.HandCardId);
            var from = tile.TranslatePoint(view.Hand!.VisiblePoint(tile), window)!.Value;
            window.MouseDown(from, MouseButton.Left); window.MouseMove(new Point(from.X, from.Y - 16));
            Until(() => session.IsTargeting && view.PlayZone is { IsVisible: true, Bounds.Width: > 0 });
            Surface("play zone", view.PlayZone!, view);
            // Let go on the opponent's side, the card parks at the stage's edge until it is played or put back.
            var above = view.Stage!.TranslatePoint(new Point(view.Stage!.Bounds.Width / 2, view.Stage!.Bounds.Height * .08), window)!.Value;
            window.MouseMove(above); window.MouseUp(above, MouseButton.Left);
            Until(() => !view.Dragging);
            var parked = Named<CardTile>("parked_card");
            Surface("parked card", parked, view);
            Report(LayoutRules.SurfaceTap, "parked card", LayoutRules.MinTap - Math.Min(parked.Bounds.Width, parked.Bounds.Height), $"{Say(Box(parked, view))}");
            Complete(session.CancelTargetAsync()); Ready();
        });
        window.Close(); Pump();
        Complete(session.CloseAsync());
    }

    /// <summary>One surface: on screen, its controls large enough, its text whole and inside its control or the surface.</summary>
    private static void Surface(string name, Control surface, BattlefieldView view)
    {
        _surfaces++;
        var window = new Rect(view.Bounds.Size);
        var box = Box(surface, view);
        Report(LayoutRules.SurfaceOnScreen, name, new[] { -box.X, -box.Y, box.Right - window.Right, box.Bottom - window.Bottom }.Max(), $"{Say(box)} in {Say(window)}");
        foreach (var button in surface.GetVisualDescendants().OfType<Button>().Prepend(surface as Button).OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0 && b.TemplatedParent == null))
        {
            var tap = Box(button, view);
            string control = name + " " + NameOf(button);
            Report(LayoutRules.SurfaceTap, control, LayoutRules.MinTap - Math.Min(tap.Width, tap.Height), $"{Say(tap)}");
            // What a scroller holds may be below its edge, but not beside it.
            bool scrolls = button.GetVisualAncestors().TakeWhile(a => a != surface).OfType<ScrollViewer>().Any();
            double beyond = Math.Max(-tap.X, tap.Right - window.Right);
            if (!scrolls) beyond = Math.Max(beyond, Math.Max(-tap.Y, tap.Bottom - window.Bottom));
            Report(LayoutRules.SurfaceOnScreen, control, beyond, $"{Say(tap)} in {Say(window)}");
        }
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

    /// <summary>The names that may end in an ellipsis: a player's on a HUD bar and a deck's.</summary>
    private static bool IsName(TextBlock text) => text.TextTrimming != TextTrimming.None
        && text.GetVisualAncestors().OfType<Control>().Any(a => a.Name is "hud_bar" || a.Name?.StartsWith("newmatch_", StringComparison.Ordinal) == true && a.Name != "newmatch_start");

    /// <summary>A control's name without what it was made for (a deck, a number).</summary>
    private static string NameOf(Button button) => button.Name == null ? "button" : Regex.Replace(button.Name, "^(newmatch_(?!start)[a-z]+|choice_option|choice_text)_.*$", "$1");

    private static void Found(IEnumerable<LayoutFault> faults) { foreach (var fault in faults) _found.Add((_size, _where, fault)); }
    private static void Report(string rule, string what, double by, FormattableString detail, bool when = true)
    {
        if (when && by > (rule is LayoutRules.TextFit or LayoutRules.SurfaceTextFit or LayoutRules.SurfaceOnScreen ? .5 : LayoutRules.Slack))
            _found.Add((_size, _where, new(rule, what, null, by, detail.ToString(CultureInfo.InvariantCulture))));
    }

    /// <summary>The prepared match with this many Bench slots and hand cards: Pokémon and empty slots, two-digit piles, and effects on both players.</summary>
    private static BattlefieldPresentation Model(BattlefieldPresentation basis, int bench, int hand)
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
