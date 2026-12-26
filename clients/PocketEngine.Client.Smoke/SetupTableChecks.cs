using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Setup on the board, live (Milestone 8 B1): in a new match the AI places first, so its board lies face down with a Ready mark while you place. The Basics in the
/// hand and the empty spots glow; a tap or a drag places a card on its spot, trades two, or takes one back; a card let go elsewhere, Back, the menu, a resize and
/// the background leave the placement as it was. End Turn reads Start, is off until there is an Active, and reveals both boards under a banner before turn 1. Run at Bench 3 (pocket-v4, mouse, English) and Bench 5 (the contract ruleset from the local content
/// folder, touch, Spanish at 1.5x text), with no code change between them.
/// </summary>
public static class SetupTableChecks
{
    public static void Run()
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        string folder = Path.Combine(RepositoryRoot(), "data", "client-fixtures", "table-contract");
        string? previous = Environment.GetEnvironmentVariable(ContentFolder.EnvironmentVariable);
        string prefs = Path.Combine(Path.GetTempPath(), "pocket-setup-table-" + Guid.NewGuid().ToString("N"));
        string? previousPrefs = NewMatchPreferences.Folder;
        try
        {
            Environment.SetEnvironmentVariable(ContentFolder.EnvironmentVariable, folder);
            NewMatchPreferences.Folder = prefs;
            var scenes = SceneResources.LoadFreshAsync("01-card-energy").GetAwaiter().GetResult();
            Check(scenes, "pikachu-ex", "honey-gather", "pocket-v4", 3, spanish: false, scale: 1, touch: false, "setup-table-bench3");
            Check(scenes, "contract-deck", "contract-deck", "contract-bench5-points4", 5, spanish: true, scale: 1.5, touch: true, "setup-table-bench5-es-150");
        }
        finally
        {
            Environment.SetEnvironmentVariable(ContentFolder.EnvironmentVariable, previous);
            NewMatchPreferences.Folder = previousPrefs;
            try { Directory.Delete(prefs, true); } catch (IOException) { }
        }
        File.WriteAllText("artifacts/setup-table-evidence.json", JsonSerializer.Serialize(new { AiPlacesFirst = true, OpponentFaceDown = true, OpponentReadyMark = true,
            HiddenCountMatchesHand = true, TapAndDragPlacement = true, MenuReachable = true, RevealBanner = true, BoardsFaceUpAfterReveal = true,
            Bench3 = true, Bench5 = true, Mouse = true, Touch = true, SpanishLargeText = true }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Setup table: the AI's face-down board and Ready mark show while you place, taps and drags place, trade and take back cards on the board, the menu stays in reach, and Start reveals both boards under a banner (Bench 3 mouse EN, Bench 5 touch ES 1.5x).");
    }

    private static IHeadlessTouchPointer? _finger;

    private static void Check(PreparedScenes scenes, string playerDeck, string opponentDeck, string ruleset, int bench, bool spanish, double scale, bool touch, string capture)
    {
        long seed = 900;
        var session = new ClientSession(scenes.Catalog!, nextSeed: () => ++seed);
        var surface = new ClientHost { MotionPace = 0 };
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session, host: surface);
        var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();
        // Deals until the hand holds at least two Basics, so both a tap and a drag can place one.
        for (int deal = 0; ; deal++)
        {
            Complete(session.StartNewMatchAsync(playerDeck, opponentDeck, ruleset));
            Until(() => view.Presentation is { Decision.Opening: not null } p && Admitted() && view.OpeningShown);
            if (view.Presentation!.Decision!.Opening!.Candidates.Length >= 2) break;
            Require(deal < 20, "Twenty deals never gave two Basics.");
        }
        var model = view.Presentation!;
        var opening = model.Decision!.Opening!;
        Require(model.Table is { } table && table.RulesetId == ruleset && table.BenchCapacity == bench && opening.BenchLimit == bench, "The match is not dealt under " + ruleset + " with Bench " + bench + ".");

        // The AI has placed: its board is face down, one back per card it placed, with Ready on its Active.
        var opponent = model.Opponent;
        Require(opponent.OpeningHidden && opponent.SetupReady && opponent.HiddenOpeningCount >= 1 && opponent.HandCount == 5 - opponent.HiddenOpeningCount,
            "The AI did not place first, or its face-down count does not match its hand.");
        Require(Named<Control>("opening_hidden_active") is Grid && Named<Border>("opening_ready") != null, "The AI's face-down Active or its Ready mark is missing.");
        var hiddenBench = Enumerable.Range(1, bench).Select(i => Find<Control>("opening_hidden_bench_" + i)).ToArray();
        Require(hiddenBench.All(c => c != null) && Find<Control>("opening_hidden_bench_" + (bench + 1)) == null, "The AI's hidden board does not have " + bench + " Bench places.");
        Require(hiddenBench.Count(c => c is Grid) == opponent.HiddenOpeningCount - 1, "The AI's face-down Bench does not show one back per Benched card.");
        for (int i = 0; i < 40 && view.CoinBannerShown; i++) Wait(100);

        // Nothing lies over the board, the hand keeps its size, and the Basics and every empty spot glow. Start is off.
        var start = view.Stage!.EndTurnButton;
        string[] basics = [.. opening.Candidates.Select(c => c.InstanceId)];
        Require(start.GetVisualDescendants().OfType<TextBlock>().Single().Text == SceneText.T(spanish, "start") && !start.IsEnabled, "End Turn does not read Start, or is on before an Active is placed.");
        Require(!view.HandExpanded && view.ChoiceShown == null && Named<Border>("choice_banner") == null && Find<Control>("choice_dim") == null && Named<Button>("choice_eye") == null, "Something of a choice lies over the board during setup.");
        Require(basics.All(id => HandTile(id).RingVisible) && view.Hand!.Children.OfType<CardTile>().Where(t => !basics.Contains(t.Card.InstanceId)).All(t => !t.RingVisible), "Not the Basics in the hand glow, and only they.");
        Require(Enumerable.Range(0, bench + 1).All(Glows), "An empty spot does not glow.");
        Save(capture + "-opponent-hidden");

        // A tap fills the Active Spot, then the Bench; a tap on a placed card takes it back.
        string active = basics[0], benched = basics[1];
        TapHand(active); Placed(active);
        Require(start.IsEnabled && !Glows(0) && Glows(1) == basics.Length > 1, "Start is off with an Active, or the wrong spots glow.");
        Require(view.Presentation!.Hand.Cards.Length == 4 && view.Hand!.Children.OfType<CardTile>().All(t => t.Card.InstanceId != active), "The placed card is still in the hand.");
        Require(view.Stage.TileOf(active) is { RingVisible: false }, "A placed card is still marked.");
        TapHand(benched); Placed(active, benched);
        Require(Glows(1) == false && Glows(2) == basics.Length > 2, "The Bench does not fill from its first spot.");
        Save(capture + "-placed");

        // A card carried to a spot that is taken trades places with the one there.
        Drag(BoardPoint(benched), Spot(0)); Placed(benched, active);
        Drag(BoardPoint(benched), Spot(1)); Placed(active, benched);
        // Let go near a spot it goes to that spot; on a farther Bench spot it joins the end; between the zones it stays where it was.
        Drag(BoardPoint(benched), new Point(5, Spot(0).Y - 60)); Placed(active, benched);
        Drag(BoardPoint(benched), Spot(bench)); Placed(active, benched);
        // Back while it is carried puts it down, and so does the background.
        Lift(BoardPoint(benched), Spot(0)); host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        Require(!view.Dragging, "Back does not put down a carried card."); LetGo(Spot(0)); Placed(active, benched);
        var away = Spot(1); Lift(BoardPoint(active), away); surface.SetSurfaceActive(false); Pump(); LetGo(away); surface.SetSurfaceActive(true); Until(Admitted); Placed(active, benched);
        start = view.Stage!.EndTurnButton;
        Require(start.IsEnabled, "Start is off after the background.");

        // Back to the hand: a tap, and a drag. A Bench without an Active is not a start, and the board says what is missing.
        Tap(BoardPoint(active)); Placed("", benched);
        var missing = Named<Border>("choice_banner");
        Require(!start.IsEnabled && Glows(0) && HandTile(active).RingVisible && missing != null
            && missing.GetVisualDescendants().OfType<TextBlock>().Single().Text == session.ValidationTextIn(spanish), "Without an Active, Start is on or nothing says why it is off.");
        Require(Enumerable.Range(0, bench + 1).All(i => !Box(missing!).Contains(Spot(i))), "What is missing is said over your own spots.");
        Save(capture + "-no-active");
        Drag(BoardPoint(benched), Center(view.Hand!)); Placed("");
        Require(Named<Border>("choice_banner") == null && view.Presentation!.Hand.Cards.Length == 5, "A card carried back is not in the hand.");
        // From the hand by a drag: to the second Bench spot, which is the first that is empty, then to the Active Spot, let go a little beside it.
        Drag(HandPoint(benched), Spot(Math.Min(2, bench))); Placed("", benched);
        var edge = SpotBox(0); Drag(HandPoint(active), new Point(edge.Right + 12, edge.Center.Y)); Placed(active, benched);

        // The board's menu button opens the menu over the placement; closing it leaves the placement as it was. So does a resize.
        Tap(Center(view.Stage.MenuButton!));
        Until(() => Named<Button>("menu_new-match") != null && Named<Button>("menu_concede") != null);
        Save(capture + "-menu");
        view.CloseOverlay(); Pump(); Placed(active, benched);
        host.Width = 800; host.Height = 1280; Pump(); Until(Admitted); Placed(active, benched);
        Drag(BoardPoint(active), Spot(1)); Placed(benched, active); Drag(BoardPoint(active), Spot(0)); Placed(active, benched);
        Save(capture + "-tablet");
        host.Width = 360; host.Height = 640; Pump(); Until(Admitted); Placed(active, benched);

        // Start: both boards turn face up under the reveal banner, then turn 1 begins.
        long revision = view.Presentation!.Revision;
        Tap(Center(start));
        Until(() => view.Presentation!.Revision > revision && view.Presentation.Turn.Status == MatchStatusView.InProgress && view.RevealBannerShown);
        var revealed = view.Presentation!;
        Require(view.RevealBannerText == SceneText.T(spanish, "boards-revealed"), "The reveal banner says the wrong thing.");
        Require(!revealed.Opponent.OpeningHidden && revealed.Opponent.Active.Pokemon != null && Find<Control>("opening_hidden_active") == null,
            "The AI's board did not turn face up.");
        Require(revealed.Player.Active.Pokemon?.InstanceId == active && revealed.Player.Bench.Any(s => s.Pokemon?.InstanceId == benched), "Your opening board was not placed.");
        Save(capture + "-revealed");
        for (int i = 0; i < 40 && view.RevealBannerShown; i++) Wait(100);
        Require(!view.RevealBannerShown, "The reveal banner did not go after its time.");
        host.Close(); Pump();
        Complete(session.CloseAsync());

        bool Admitted() => view.Presentation != null && session.CanAdmit(DisplayStamp.Of(view.Presentation));
        CardTile HandTile(string id) => view.Hand!.Children.OfType<CardTile>().Single(t => t.Card.InstanceId == id);
        Point HandPoint(string id) => HandTile(id).TranslatePoint(view.Hand!.VisiblePoint(HandTile(id)), host)!.Value;
        Point BoardPoint(string id) => Center(view.Stage!.TileOf(id) ?? throw new InvalidOperationException(id + " is not on the board."));
        Rect Box(Control control) => new(control.TranslatePoint(default, host)!.Value, control.Bounds.Size);
        Point Center(Control control) => Box(control).Center;
        string SpotId(int spot) => BattlefieldStage.SlotId(view.Presentation!.Player.PlayerId, spot == 0 ? null : spot);
        Rect SpotBox(int spot) => Box(view.Stage!.ControlIn(SpotId(spot))!);
        Point Spot(int spot) => SpotBox(spot).Center;
        bool Glows(int spot) => view.Stage!.ControlIn(SpotId(spot)) is BattlefieldStage.EmptyZone { IsTarget: true };
        // The session, the board and the hand agree on what is placed.
        void Placed(string first, params string[] others)
        {
            Until(() => Admitted() && (session.OpeningDraft?.ActiveId ?? "") == first && (session.OpeningDraft?.BenchIds ?? []).SequenceEqual(others));
            var board = view.Presentation!;
            Require((board.Player.Active.Pokemon?.InstanceId ?? "") == first && board.Player.Bench.Select(b => b.Pokemon?.InstanceId).SequenceEqual(others.Concat(Enumerable.Repeat<string?>(null, bench - others.Length))),
                "The board does not show the placement.");
            Require(board.Hand.Cards.Length + others.Length + (first.Length > 0 ? 1 : 0) == 5 && board.Player.HandCount == board.Hand.Cards.Length, "A card is in the hand and on the board, or in neither.");
            Require(!view.HandExpanded && !view.Dragging, "The hand opened, or a card is still carried.");
        }
        void TapHand(string id) => Tap(HandPoint(id));
        void Tap(Point point)
        {
            if (touch) { var finger = host.TouchBegin(point); host.TouchEnd(finger, point); finger.Dispose(); }
            else { host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left); }
            Pump();
        }
        void Drag(Point from, Point to) { Lift(from, to); LetGo(to); Require(!view.Dragging, "Letting go did not end the drag."); }
        void Lift(Point from, Point to)
        {
            var middle = new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2); var first = new Point(from.X, from.Y - 16);
            if (touch) { _finger = host.TouchBegin(from); host.TouchMove(_finger, first); Pump(); } else { host.MouseDown(from, MouseButton.Left); host.MouseMove(first); Pump(); }
            Require(view.Dragging, "Pressing and moving a candidate did not pick it up.");
            if (touch) { host.TouchMove(_finger!, middle); host.TouchMove(_finger!, to); } else { host.MouseMove(middle); host.MouseMove(to); }
            Pump();
        }
        void LetGo(Point at)
        {
            if (touch) { host.TouchEnd(_finger!, at); _finger!.Dispose(); _finger = null; } else host.MouseUp(at, MouseButton.Left);
            Pump();
        }
        void Save(string name)
        {
            Pump();
            using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
            frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        T? Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
        T? Find<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name);
    }

    private static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, ms, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame); Pump();
    }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate()) { Pump(); if (timer.ElapsedMilliseconds > 15000) throw new InvalidOperationException("Setup table check timed out."); }
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "data", "client-fixtures"))) return dir.FullName;
        throw new InvalidOperationException("Repository root not found.");
    }
}
