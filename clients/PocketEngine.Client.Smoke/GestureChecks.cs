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

public static class GestureChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        var session = new ClientSession(scenes.Catalog!);
        var view = new BattlefieldView(scenes, liveFactory: _ => session);
        var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();
        Complete(session.StartAsync("01-card-energy")); Ready();
        view.Inspect(view.Presentation!.Player.Active.Pokemon!); Pump();
        host.KeyPress(Key.Escape, global::Avalonia.Input.RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        Require(view.Inspection == null, "Host-level Escape did not dismiss inspection after a publication redraw.");
        var basic = view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.Bench);
        view.HandScroll!.Offset = new Vector(view.HandScroll.Extent.Width, 0); Pump();
        string original = JsonSerializer.Serialize(view.Presentation);
        var source = SourcePoint(basic.HandCardId!);
        using (var finger = host.TouchBegin(source))
        {
            Wait(350); Require(view.HandExpanded && view.Hand!.Expanded, "First hand hold did not expand the hand.");
            Require(view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "hand_pill").IsEffectivelyVisible, "The expanded hand shows no Hand N pill.");
            using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for the expanded hand."))
                frame.Save("artifacts/hand-expanded-360x640.png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            host.TouchEnd(finger, source);
        }
        Pump(); Ready();
        source = SourcePoint(basic.HandCardId!);
        using (var finger = host.TouchBegin(source)) { Wait(350); host.TouchEnd(finger, source); }
        Pump(); Require(original == JsonSerializer.Serialize(view.Presentation), "Hold/inspection changed the match.");

        source = SourcePoint(basic.HandCardId!);
        host.MouseDown(source, MouseButton.Left); host.MouseMove(new Point(source.X, source.Y - 16));
        Until(() => view.Dragging && session.IsTargeting && Admitted());
        var outsideTarget = view.Stage!.TranslatePoint(new Point(view.Stage!.Bounds.Width / 2, view.Stage!.Bounds.Height / 2), host)!.Value;
        host.MouseMove(outsideTarget); host.MouseUp(outsideTarget, MouseButton.Left); Pump();
        Require(!view.Dragging && session.IsTargeting && original == JsonSerializer.Serialize(view.Presentation), "Off-target release did not park an unchanged draft.");
        Require(view.GetVisualDescendants().OfType<CardTile>().Any(t => t.Name == "parked_card" && t.IsVisible && t.Bounds.Width > 0),
            "Off-target release retained the draft but did not show its parked card.");
        var activeTile = view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == view.Presentation!.Player.Active.Pokemon!.InstanceId);
        var activePoint = activeTile.TranslatePoint(new Point(activeTile.Bounds.Width / 2, activeTile.Bounds.Height / 2), host)!.Value;
        using (var inspection = host.TouchBegin(activePoint)) { Wait(350); host.TouchEnd(inspection, activePoint); }
        Pump(); Require(session.IsTargeting, "Read-only hold inspection cancelled a parked targeting draft.");
        host.MouseDown(new Point(165, 20), MouseButton.Left); host.MouseUp(new Point(165, 20), MouseButton.Left);
        Until(() => !session.IsTargeting && Admitted());
        Require(original == JsonSerializer.Serialize(view.Presentation), "Backdrop cancellation mutated gameplay.");
        Require(!view.HandExpanded && !view.Hand!.Expanded, "A press away from the hand did not collapse it.");

        view.HandScroll!.Offset = new Vector(view.HandScroll.Extent.Width, 0); Pump(); source = SourcePoint(basic.HandCardId!);
        host.MouseDown(source, MouseButton.Left); host.MouseMove(new Point(source.X, source.Y - 16));
        Until(() => view.Dragging && session.IsTargeting && Admitted());
        // The Bench has no gaps, so a card can only go to the first empty slot. A drop on a later empty slot is not a target: the card
        // goes back and nothing changes (the Moto G showed a drop on the middle slot landing in the first).
        var benchSlots = view.Stage!.LayoutSnapshot.Where(p => p.Id.StartsWith(view.Presentation!.Player.PlayerId + ":bench:", StringComparison.Ordinal)).ToArray();
        int firstEmpty = view.Presentation!.Player.Bench.ToList().FindIndex(b => b.Pokemon == null);
        Require(firstEmpty >= 0 && firstEmpty < benchSlots.Length - 1, "The drag check needs two empty Bench slots.");
        var later = view.Stage.TranslatePoint(benchSlots[^1].Bounds.Center, host)!.Value;
        string beforeDrop = JsonSerializer.Serialize(view.Presentation);
        host.MouseMove(later); host.MouseUp(later, MouseButton.Left);
        Until(() => !view.Dragging && Admitted());
        Require(beforeDrop == JsonSerializer.Serialize(view.Presentation), "A drop on a Bench slot the card cannot go to changed the match.");
        Complete(session.CancelTargetAsync()); Until(() => !session.IsTargeting && Admitted());
        view.HandScroll!.Offset = new Vector(view.HandScroll.Extent.Width, 0); Pump(); source = SourcePoint(basic.HandCardId!);
        host.MouseDown(source, MouseButton.Left); host.MouseMove(new Point(source.X, source.Y - 16));
        Until(() => view.Dragging && session.IsTargeting && Admitted());
        var slot = benchSlots[firstEmpty];
        var target = view.Stage.TranslatePoint(slot.Bounds.Center, host)!.Value;
        long revision = view.Presentation!.Revision;
        host.MouseMove(target); host.MouseUp(target, MouseButton.Left);
        Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Player.Bench[firstEmpty].Pokemon?.InstanceId == basic.HandCardId, "Valid Basic drop did not land in the slot it was dropped on.");

        Complete(session.StartAsync("01-card-energy")); Ready();
        source = SourcePoint(basic.HandCardId!);
        using (var tap = host.TouchBegin(source)) host.TouchEnd(tap, source);
        Until(() => session.IsTargeting && Admitted());
        slot = view.Stage!.LayoutSnapshot.First(p => p.Id.Contains(view.Presentation!.Player.PlayerId + ":bench:", StringComparison.Ordinal));
        // Tap away from the label: the whole empty-slot rectangle must receive touch input.
        target = view.Stage.TranslatePoint(new Point(slot.Bounds.X + 5, slot.Bounds.Y + 5), host)!.Value;
        revision = view.Presentation!.Revision;
        using (var tap = host.TouchBegin(target)) host.TouchEnd(tap, target);
        Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Player.Bench.Any(b => b.Pokemon?.InstanceId == basic.HandCardId), "Touch tap on the empty Bench background did not submit the offered action.");

        // The Energy orb is a drag source as well as a tap source: dragged off every recipient, this turn's Energy goes back to the orb
        // without changing the match; dragged onto the Active it attaches, and the orb's large disc turns into the grey used circle.
        Complete(session.StartAsync("01-card-energy")); Ready();
        original = JsonSerializer.Serialize(view.Presentation);
        var energyNow = view.Presentation!.Player.EnergyZone.Next;
        Require(energyNow != null && view.Presentation.Decision!.Actions.Any(a => a.Role == ActionRole.AttachEnergy), "The energy scenario offers no attachment.");
        Point OrbPoint() => view.Stage!.EnergyButton!.TranslatePoint(new Point(view.Stage!.EnergyButton!.Bounds.Width / 2, view.Stage.EnergyButton.Bounds.Height / 2), host)!.Value;
        var orb = OrbPoint();
        host.MouseDown(orb, MouseButton.Left); host.MouseMove(new Point(orb.X - 20, orb.Y - 20));
        Until(() => view.Dragging && session.IsTargeting && Admitted());
        Require(view.GetVisualDescendants().OfType<Grid>().Any(g => g.Name == "energy_ghost"), "Dragging the orb shows no Energy under the pointer.");
        outsideTarget = view.Stage!.TranslatePoint(new Point(view.Stage!.Bounds.Width / 2, view.Stage!.Bounds.Height / 2), host)!.Value;
        host.MouseMove(outsideTarget);
        using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for the Energy drag."))
            frame.Save("artifacts/energy-drag-360x640.png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        host.MouseUp(outsideTarget, MouseButton.Left);
        Until(() => !session.IsTargeting && Admitted());
        Require(!view.Dragging && original == JsonSerializer.Serialize(view.Presentation), "Energy dropped off every recipient changed the match.");
        orb = OrbPoint();
        var active = view.Presentation!.Player.Active.Pokemon!;
        host.MouseDown(orb, MouseButton.Left); host.MouseMove(new Point(orb.X - 20, orb.Y - 20));
        Until(() => view.Dragging && session.IsTargeting && Admitted());
        var activeSlot = view.Stage!.LayoutSnapshot.Single(p => p.Id == view.Presentation!.Player.PlayerId + ":active");
        target = view.Stage.TranslatePoint(activeSlot.Bounds.Center, host)!.Value;
        revision = view.Presentation!.Revision;
        host.MouseMove(target); host.MouseUp(target, MouseButton.Left);
        Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Player.Active.Pokemon!.AttachedEnergy.Length == active.AttachedEnergy.Length + 1, "Dropping the orb's Energy on the Active did not attach it.");
        Require(view.Presentation.Player.EnergyZone.Next == null && view.Stage!.EnergyButton!.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Ellipse>().Any(),
            "After attaching, the orb's large disc is not the grey used circle.");
        using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for the used orb."))
            frame.Save("artifacts/energy-used-360x640.png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

        var beforePause = view.Presentation;
        ClientApplication.SetSurfaceActive(false); Pump();
        Require(!session.Active && !session.CanAdmit(DisplayStamp.Of(beforePause!)), "Background surface still admitted gameplay.");
        ClientApplication.SetSurfaceActive(true); Ready();
        Require(JsonSerializer.Serialize(beforePause) == JsonSerializer.Serialize(view.Presentation), "Read-only resume changed the prepared match.");
        Complete(session.CloseAsync()); host.Close(); Pump(); Complete(session.Controller.DrainShutdownAsync());
        Require(view.Artwork.Metrics.OwnedBytes == 0, "Gesture view teardown leaked artwork.");
        File.WriteAllText("artifacts/gesture-evidence.json", JsonSerializer.Serialize(new
        {
            HandExpansionAndSecondHold = true, HoldPreservesParkedDraft = true, OffTargetPark = true,
            BackdropCancellationNoMutation = true, ValidDragToBench = true, DropLandsInDroppedSlot = true, TouchTapToEmptyBench = true, BackgroundAdmissionGate = true,
            EnergyOrbDragOffTargetNoMutation = true, EnergyOrbDragToActive = true, EnergyOrbUsedState = true,
            SurvivingSessionResumeNoMutation = true, TeardownZero = true,
            Scope = "Headless mouse/touch events against real App session; physical-host acceptance is separate",
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Hand holds, parked/backdrop cancellation, valid drag-to-Bench, Energy orb drag and used state, displayed input gate and background/resume passed.");

        bool Admitted() => !session.Busy && view.Presentation != null && session.CanAdmit(DisplayStamp.Of(view.Presentation));
        void Ready() => Until(Admitted);
        Point SourcePoint(string id)
        {
            var tile = view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == id && t.Name != "parked_card");
            tile.BringIntoView(); Pump();
            var local = tile.Parent is HandFan fan ? fan.VisiblePoint(tile) : new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2);
            return tile.TranslatePoint(local, host)!.Value;
        }
    }
    private static void Require(bool condition, string error) { if (!condition) throw new InvalidOperationException(error); }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew(); do { Pump(); if (clock.ElapsedMilliseconds > 15000) throw new InvalidOperationException("Gesture check timed out."); } while (!condition());
    }
    private static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, ms, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame); Pump();
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
}
