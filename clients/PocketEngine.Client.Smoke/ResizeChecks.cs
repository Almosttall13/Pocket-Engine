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
using ClientApplication = PocketEngine.Client.Avalonia.App;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// A window that changes size in the middle of something (Milestone 5 L4), against the real engine: an open choice, a draft, a card, Energy or
/// candidate being carried, a held preview and an open sheet are all still there and still work, and nothing on the table is drawn again. Where
/// the surfaces of an open choice are after a resize is the layout grid's to judge. Then the desktop window's own shape. Run alone with
/// <c>--resize-only</c>.
/// </summary>
public static class ResizeChecks
{
    /// <summary>Within a class, across every breakpoint, and shapes outside the range: half a phone's screen and a docked landscape window.</summary>
    private static readonly (int Width, int Height)[] Sizes =
        [(412, 660), (360, 720), (360, 857), (800, 1280), (600, 960), (720, 960), (1080, 1440), (1366, 768), (412, 420), (540, 960), (360, 640)];

    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        var session = new ClientSession(scenes.Catalog!);
        var view = new BattlefieldView(scenes, liveFactory: _ => session);
        var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();
        int resizes = 0;

        // A list pick with one card picked: the tray, the pick and OK stay, and OK answers with it.
        Start("03-choice");
        var choice = view.Presentation!.Decision!.Choice!;
        Tap(Candidate(1)); Until(() => Admitted() && session.CanSubmit);
        Resized("a picked list choice", () => Named<Border>("list_pick_tray"), () => ChoiceDraft.Of(view.Presentation!.Decision!.Choice!, session).IsSelected(choice.Options[1].Id) && session.CanSubmit);
        // A candidate picked up at one size and let go over the slot at another is picked.
        Grab(Middle(Candidate(0)));
        Resize(800, 1280); Held("a carried candidate");
        LetGo(Middle(Named<Border>("choice_slot_1")));
        Until(() => Admitted() && session.CanSubmit && ChoiceDraft.Of(view.Presentation!.Decision!.Choice!, session).IsSelected(choice.Options[0].Id));
        Resize(360, 640);
        Reopened("a picked list choice", () => Named<Border>("list_pick_tray"));
        Answer(() => Tap(Named<Button>("submit_choice")), "a list pick");

        // Yes and No: both stay in reach, and Yes answers.
        Resize(1080, 1440); Start("04-yes-no");
        Resized("Yes and No", () => Named<Border>("confirm_surface"), () => new[] { "confirm_no", "confirm_yes" }.All(n => new Rect(host.ClientSize).Contains(Box(Named<Button>(n)))), unlessHeight: 420);
        Reopened("Yes and No", () => Named<Border>("confirm_surface"));
        Answer(() => Tap(Named<Button>("confirm_yes")), "Yes");

        // The opening: the placed Active stays on its spot, and Start sends it.
        Start("00-new-match");
        string active = view.Presentation!.Decision!.Opening!.Candidates[1].InstanceId;
        Tap(HandTile(active)); Until(() => Admitted() && session.OpeningDraft?.ActiveId == active);
        Resized("the opening", () => view.Stage!.TileOf(active)!, () => session.OpeningDraft?.ActiveId == active && view.Stage!.EndTurnButton.IsEnabled && new Rect(host.ClientSize).Contains(Box(view.Stage.TileOf(active)!)));
        // Android measures a reopened app's table in a window 1 dp wide before it has its size (L5): the placement is drawn there and survives it.
        Reopened("the opening", () => view.Stage!.TileOf(active)!);
        Require(session.OpeningDraft?.ActiveId == active, "The Active placed before the app was reopened is no longer placed.");
        long revision = view.Presentation!.Revision;
        Tap(view.Stage!.EndTurnButton); Until(() => view.Presentation!.Revision > revision && Admitted() && view.Presentation.Decision?.Opening == null);
        Require(view.Presentation!.Player.Active.Pokemon?.InstanceId == active, "The Active placed before the resizes is not the one in play.");

        // A hand card held through every size: it stays held, at the size of a hand card, and can still be dropped on a Bench slot.
        Start("01-card-energy");
        string basic = view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.Bench).HandCardId!;
        Grab(InHand(basic)); Until(() => session.IsTargeting && Admitted());
        Resized("a carried card", () => Ghost(), () => { Held("a carried card"); return session.IsTargeting; });
        Resize(720, 960);
        revision = view.Presentation!.Revision;
        LetGo(Slot(":bench:1")); Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Player.Bench[1].Pokemon?.InstanceId == basic, "A card carried through a resize did not land in the slot it was dropped on.");

        // Energy likewise, from a large window to a phone's.
        int energy = view.Presentation.Player.Active.Pokemon!.AttachedEnergy.Length;
        Grab(Middle(view.Stage!.EnergyButton!)); Until(() => session.IsTargeting && Admitted());
        Resize(360, 640);
        Require(view.Dragging && Ghost() is { } disc && Math.Abs(disc.Bounds.Width - view.Stage!.EnergyOrbPanel!.Diameter) < 1, "Carried Energy is not the size of the orb after a resize.");
        revision = view.Presentation!.Revision;
        LetGo(Slot(":active")); Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Player.Active.Pokemon!.AttachedEnergy.Length == energy + 1, "Energy carried through a resize was not attached.");

        // The play zone follows the table under a held card, and the card is played.
        var play = view.Presentation.Decision!.Actions.First(a => a.Role == ActionRole.PlayTrainer && a.TargetCardId == null && !a.TargetsEmptyBench);
        Grab(InHand(play.HandCardId!)); Until(() => session.IsTargeting && Admitted());
        Resized("the play zone", () => view.PlayZone!, () => new Rect(view.Stage!.TranslatePoint(default, host)!.Value, view.Stage.Bounds.Size).Contains(Box(view.PlayZone!)));
        revision = view.Presentation!.Revision;
        LetGo(Middle(view.PlayZone!)); Until(() => view.Presentation!.Revision > revision && !session.Busy);

        // A parked card waits for its target, and the read-only preview of a hovered card stays clear of that card.
        Start("01-card-energy");
        Complete(session.SelectSourceAsync(DisplayStamp.Of(view.Presentation!), basic)); Ready();
        Resized("a parked card", () => Named<CardTile>("parked_card"), () => session.IsTargeting && session.TargetingCard == basic);
        Complete(session.CancelTargetAsync()); Ready();
        var opponent = view.Stage!.TileOf(view.Presentation!.Opponent.Active.Pokemon!.InstanceId)!;
        host.MouseMove(Middle(opponent)); Wait(400); Require(view.PassivePreview != null, "Hovering a card opened no preview.");
        foreach (var (width, height) in Sizes.Where(s => s.Height > 420))
        {
            Resize(width, height);
            Require(view.PassivePreview is { } shown && new Rect(host.ClientSize).Contains(Box(shown)) && !Box(shown).Intersects(Box(opponent)), $"At {width} x {height} the open preview is gone, cut or over its card.");
        }
        host.MouseMove(new Point(1, 1)); Pump(); Require(view.PassivePreview == null, "The preview stayed after the mouse left its card.");

        // A sheet stays open.
        view.OpenNewMatch(); Pump();
        Resized("New match", () => Named<Border>("new_match_sheet"), () => view.NewMatchShown);
        view.CloseOverlay(); Pump();
        Complete(session.CloseAsync()); host.Close(); Pump(); Complete(session.Controller.DrainShutdownAsync());

        DesktopWindowShape();
        Console.WriteLine($"Resizing: choices, drafts, carried cards and Energy, the preview and sheets kept through {resizes} resizes with nothing drawn again; the desktop window stays portrait.");

        // Carries what is open through every size: the same control, in the same state, and no work but layout.
        void Resized(string what, Func<Control> surface, Func<bool> kept, int unlessHeight = 0)
        {
            var before = surface(); string match = JsonSerializer.Serialize(view.Presentation);
            foreach (var (width, height) in Sizes)
            {
                Resize(width, height);
                string where = $"{what}, resized to {width} x {height}";
                Require(ReferenceEquals(surface(), before), where + ": it was drawn again.");
                Require(height == unlessHeight || kept(), where + ": it did not keep its state or place.");
                Require(match == JsonSerializer.Serialize(view.Presentation), where + ": the match changed.");
            }
        }
        // A new table over the same match, first laid out in a window with next to no width, then at the window's own size.
        void Reopened(string what, Func<Control> surface)
        {
            string match = JsonSerializer.Serialize(view.Presentation);
            var (width, height) = (host.Width, host.Height);
            host.Content = null; Pump();
            host.Width = 1; host.Height = 1; Pump();
            view = new BattlefieldView(scenes, liveFactory: _ => session);
            host.Content = view; Pump();
            host.Width = width; host.Height = height; Pump(); Until(Admitted);
            Require(new Rect(host.ClientSize).Contains(Box(surface())), $"Reopened with {what}, its surface is not inside the window.");
            Require(match == JsonSerializer.Serialize(view.Presentation), $"Reopened with {what}, the match changed.");
        }
        void Resize(int width, int height)
        {
            var from = ClientPerf.Counters;
            host.Width = width; host.Height = height; Pump(); Until(Admitted);
            var work = ClientPerf.Counters.Since(from);
            Require(work is { FullBuilds: 0, Updates: 0, Publications: 0, TilesCreated: 0 }, $"A resize to {width} x {height} drew the table again: {work.FullBuilds} full builds, {work.Updates} updates, {work.TilesCreated} tiles.");
            Require(host.ClientSize == new Size(width, height), $"The window is {host.ClientSize}, not {width} x {height}.");
            resizes++;
        }
        void Held(string what)
        {
            var size = view.Hand!.CardSize;
            Require(view.Dragging && Math.Abs(Ghost().Width - size.Width) < .01 && Math.Abs(Ghost().Height - size.Height) < .01, what + " was let go by a resize, or is not the size of a hand card.");
        }
        Control Ghost() => view.GetVisualDescendants().OfType<Canvas>().SelectMany(c => c.Children).Single(c => c is CardTile { IsHitTestVisible: false } || c.Name == "energy_ghost");
        void Start(string scenario) { Complete(session.StartAsync(scenario)); Ready(); }
        void Answer(Action give, string what)
        {
            string asked = view.Presentation!.Decision!.Choice!.ContextId; long at = view.Presentation.Revision;
            give(); Until(() => view.Presentation!.Revision > at && Admitted());
            Require(view.Presentation!.Decision?.Choice?.ContextId != asked, "After the resizes " + what + " did not answer.");
        }
        CardTile Candidate(int index) => view.GetVisualDescendants().OfType<CardTile>().Where(t => t.Name?.StartsWith("choice_candidate_", StringComparison.Ordinal) == true).ElementAt(index);
        CardTile HandTile(string id) => view.Hand!.Children.OfType<CardTile>().First(t => t.Card.InstanceId == id);
        Point InHand(string id) { var tile = HandTile(id); tile.BringIntoView(); Pump(); return tile.TranslatePoint(view.Hand!.VisiblePoint(tile), host)!.Value; }
        Point Slot(string zone) => view.Stage!.TranslatePoint(view.Stage!.LayoutSnapshot.Single(p => p.Id == view.Presentation!.Player.PlayerId + zone).Bounds.Center, host)!.Value;
        Point Middle(Control control) => control is CardTile { Parent: HandFan } tile ? tile.TranslatePoint(view.Hand!.VisiblePoint(tile), host)!.Value : Box(control).Center;
        Rect Box(Control control) => new(control.TranslatePoint(default, host)!.Value, control.Bounds.Size);
        void Grab(Point at) { host.MouseDown(at, MouseButton.Left); host.MouseMove(new Point(at.X, at.Y - 16)); Pump(); Require(view.Dragging, "Nothing was picked up."); }
        void LetGo(Point at) { host.MouseMove(at); host.MouseUp(at, MouseButton.Left); Pump(); Require(!view.Dragging, "Letting go did not end the carry."); }
        void Tap(Control control) { var at = Middle(control); host.MouseDown(at, MouseButton.Left); host.MouseUp(at, MouseButton.Left); Pump(); }
        T Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible) ?? throw new InvalidOperationException("There is no " + name + " on screen.");
        bool Admitted() => !session.Busy && view.Presentation != null && session.CanAdmit(DisplayStamp.Of(view.Presentation));
        void Ready() => Until(Admitted);
    }

    /// <summary>The app's own window: it opens portrait and on the screen, and a size that is not portrait is put right.</summary>
    private static void DesktopWindowShape()
    {
        var before = ClientApplication.ViewFactoryOverride;
        ClientApplication.ViewFactoryOverride = () => new Border();
        try
        {
            var window = ClientApplication.CreateDesktopWindow(); window.Show(); Pump();
            var screen = window.Screens.Primary!;
            Require(!window.CanMaximize && window is { MinWidth: 360, MinHeight: 640 } && Portrait() && window.ClientSize.Height > 640
                && window.ClientSize.Height * screen.Scaling <= screen.WorkingArea.Height, $"The desktop window opens at {window.ClientSize} on a screen of {screen.WorkingArea}.");
            foreach (var (width, height, held) in new[] { (1366, 768, 576), (500, 800, 500), (360, 1200, 504), (720, 960, 720), (360, 640, 360) })
            {
                window.Width = width; window.Height = height; Pump(); Pump();
                Require(window.ClientSize == new Size(held, height), $"A window of {width} x {height} became {window.ClientSize}, not {held} x {height}.");
            }
            window.Close(); Pump();
            bool Portrait() => window.ClientSize.Width / window.ClientSize.Height is >= .419 and <= .751;
        }
        finally { ClientApplication.ViewFactoryOverride = before; }
    }

    private static void Require(bool condition, string error) { if (!condition) throw new InvalidOperationException(error); }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew(); do { Pump(); if (clock.ElapsedMilliseconds > 15000) throw new InvalidOperationException("Resize check timed out."); } while (!condition());
    }
    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, milliseconds, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame); Pump();
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(5); }
}
