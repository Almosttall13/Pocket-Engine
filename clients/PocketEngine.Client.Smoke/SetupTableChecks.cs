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
/// Setup on the table, live (plan step 5): in a new match the AI places first, so its board lies face down with a Ready mark while you
/// place; you place by tap and by drag; the tray's own menu button keeps Menu, New match and Concede in reach; Ready reveals both boards
/// under a banner before turn 1. Run at Bench 3 (pocket-v4, mouse, English) and Bench 5 (the contract ruleset from the local content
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
            HiddenCountMatchesHand = true, TapAndDragPlacement = true, TrayMenuReachable = true, RevealBanner = true, BoardsFaceUpAfterReveal = true,
            Bench3 = true, Bench5 = true, Mouse = true, Touch = true, SpanishLargeText = true }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Setup table: the AI's face-down board and Ready mark show while you place, tap and drag place your board, the tray's menu opens the menu, and Ready reveals both boards under a banner (Bench 3 mouse EN, Bench 5 touch ES 1.5x).");
    }

    private static void Check(PreparedScenes scenes, string playerDeck, string opponentDeck, string ruleset, int bench, bool spanish, double scale, bool touch, string capture)
    {
        long seed = 900;
        var session = new ClientSession(scenes.Catalog!, nextSeed: () => ++seed);
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session);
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
        Require(view.GetVisualDescendants().OfType<Border>().Count(b => b.Name?.StartsWith("opening_slot_bench_", StringComparison.Ordinal) == true) == bench,
            "The opening tray does not have " + bench + " Bench slots.");
        for (int i = 0; i < 40 && view.CoinBannerShown; i++) Wait(100);
        Save(capture + "-opponent-hidden");

        // The tray's menu button opens the menu over the placement; closing it leaves the placement as it was.
        Tap(Named<Button>("opening_menu") ?? throw new InvalidOperationException("The opening tray has no menu button."));
        Until(() => Named<Button>("menu_new-match") != null && Named<Button>("menu_concede") != null);
        Save(capture + "-menu");
        view.CloseOverlay(); Pump();
        Until(() => view.OpeningShown && Named<Button>("submit_opening") != null);

        // Place: a tap puts a Basic in the Active slot, a drag puts another on the Bench.
        string active = opening.Candidates[0].InstanceId, benched = opening.Candidates[1].InstanceId;
        HandTile(active).BringIntoView(); Pump();
        Tap(HandTile(active)); Until(() => Admitted() && session.OpeningDraft?.ActiveId == active && Named<Button>("submit_opening")?.IsEnabled == true);
        HandTile(benched).BringIntoView(); Pump();
        Drag(HandTile(benched), Center(Named<Border>("opening_slot_bench_1")!));
        Until(() => Admitted() && session.OpeningDraft?.BenchIds.Contains(benched) == true);
        Save(capture + "-placed");

        // Ready: both boards turn face up under the reveal banner, then turn 1 begins.
        long revision = view.Presentation!.Revision;
        Tap(Named<Button>("submit_opening")!);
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
        CardTile HandTile(string id) => view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == id && t.Name != "parked_card");
        Point Center(Control control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
        void Tap(Control control)
        {
            var point = Center(control);
            if (touch) { var finger = host.TouchBegin(point); host.TouchEnd(finger, point); finger.Dispose(); }
            else { host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left); }
            Pump();
        }
        void Drag(Control control, Point to)
        {
            var from = Center(control);
            if (touch)
            {
                var finger = host.TouchBegin(from); host.TouchMove(finger, new Point(from.X, from.Y - 16)); Pump();
                Require(view.Dragging, "Pressing and moving a candidate did not pick it up.");
                host.TouchMove(finger, new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2)); host.TouchMove(finger, to); Pump();
                host.TouchEnd(finger, to); finger.Dispose(); Pump();
            }
            else
            {
                host.MouseDown(from, MouseButton.Left); host.MouseMove(new Point(from.X, from.Y - 16)); Pump();
                Require(view.Dragging, "Pressing and moving a candidate did not pick it up.");
                host.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2)); host.MouseMove(to); Pump();
                host.MouseUp(to, MouseButton.Left); Pump();
            }
            Require(!view.Dragging, "Letting go did not end the drag.");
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
