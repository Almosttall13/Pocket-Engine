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
        // Every empty Bench slot is its own target: a drop on the LAST slot puts the card in that slot, not the first free one.
        int last = view.Presentation!.Player.Bench.Length - 1;
        Require(last >= 1 && view.Presentation.Player.Bench.All(b => b.Pokemon == null), "The energy scenario needs an empty Bench of 2 or more slots.");
        var slot = view.Stage!.LayoutSnapshot.Single(p => p.Id == view.Presentation!.Player.PlayerId + ":bench:" + last);
        var target = view.Stage.TranslatePoint(slot.Bounds.Center, host)!.Value;
        long revision = view.Presentation!.Revision;
        host.MouseMove(target); host.MouseUp(target, MouseButton.Left);
        Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Player.Bench[last].Pokemon?.InstanceId == basic.HandCardId
            && view.Presentation.Player.Bench.Take(last).All(b => b.Pokemon == null), "A Basic dropped on the last Bench slot did not land in that slot.");

        Complete(session.StartAsync("01-card-energy")); Ready();
        source = SourcePoint(basic.HandCardId!);
        using (var tap = host.TouchBegin(source)) host.TouchEnd(tap, source);
        Until(() => session.IsTargeting && Admitted());
        // The middle slot this time, tapped away from the label: the whole empty-slot rectangle must receive touch input, and the card goes into that slot.
        slot = view.Stage!.LayoutSnapshot.Single(p => p.Id == view.Presentation!.Player.PlayerId + ":bench:1");
        target = view.Stage.TranslatePoint(new Point(slot.Bounds.X + 5, slot.Bounds.Y + 5), host)!.Value;
        revision = view.Presentation!.Revision;
        using (var tap = host.TouchBegin(target)) host.TouchEnd(tap, target);
        Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Player.Bench[1].Pokemon?.InstanceId == basic.HandCardId && view.Presentation.Player.Bench[0].Pokemon == null,
            "Touch tap on the second empty Bench slot did not put the card in that slot.");
        using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for the Bench slot."))
            frame.Save("artifacts/bench-middle-slot-360x640.png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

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
        // Beside the Actives, not between them: the gap between the two Active cards is inside the drop tolerance of the player's Active.
        outsideTarget = view.Stage!.TranslatePoint(new Point(view.Stage!.Bounds.Width * .22, view.Stage!.Bounds.Height / 2), host)!.Value;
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

        // The play zone: a card the engine offers to play without a board target (here a Supporter and a Stadium) shows a translucent
        // green zone while it is held. Let go outside it and the card parks as before; let go inside it and the card is played.
        Complete(session.StartAsync("01-card-energy")); Ready();
        original = JsonSerializer.Serialize(view.Presentation);
        var untargeted = view.Presentation!.Decision!.Actions.Where(a => a.Role == ActionRole.PlayTrainer && a.TargetCardId == null && !a.TargetsEmptyBench).ToArray();
        Require(untargeted.Length >= 2, "The energy scenario offers fewer than two untargeted Trainer plays.");
        source = SourcePoint(basic.HandCardId!);
        host.MouseDown(source, MouseButton.Left); host.MouseMove(new Point(source.X, source.Y - 16));
        Until(() => view.Dragging && session.IsTargeting && Admitted());
        Require(view.PlayZone == null, "A Basic, which plays onto a Bench slot, showed the play zone.");
        host.MouseMove(new Point(165, 20)); host.MouseUp(new Point(165, 20), MouseButton.Left);
        Until(() => !view.Dragging && Admitted()); Complete(session.CancelTargetAsync()); Ready();

        var supporter = untargeted.First(a => view.Presentation!.Hand.Cards.Any(c => c.InstanceId == a.HandCardId));
        source = SourcePoint(supporter.HandCardId!);
        host.MouseDown(source, MouseButton.Left); host.MouseMove(new Point(source.X, source.Y - 16));
        Until(() => view.Dragging && session.IsTargeting && Admitted());
        Require(view.PlayZone is { IsVisible: true, Bounds.Width: > 0 }, "Holding an untargeted Trainer showed no play zone.");
        var zoneCenter = view.PlayZone!.TranslatePoint(new Point(view.PlayZone!.Bounds.Width / 2, view.PlayZone.Bounds.Height * .8), host)!.Value;
        host.MouseMove(zoneCenter); Pump();
        using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for the play zone."))
            frame.Save("artifacts/play-zone-360x640.png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        // Off the zone (the opponent's side of the table): the card parks for a tap, and nothing is played.
        var above = view.Stage!.TranslatePoint(new Point(view.Stage.Bounds.Width / 2, view.Stage.Bounds.Height * .08), host)!.Value;
        host.MouseMove(above); host.MouseUp(above, MouseButton.Left); Pump();
        Require(!view.Dragging && view.PlayZone == null && session.IsTargeting && original == JsonSerializer.Serialize(view.Presentation),
            "An untargeted Trainer let go outside the play zone did not park unchanged.");
        Complete(session.CancelTargetAsync()); Ready();

        foreach (var play in untargeted)
        {
            Complete(session.StartAsync("01-card-energy")); Ready();
            source = SourcePoint(play.HandCardId!);
            host.MouseDown(source, MouseButton.Left); host.MouseMove(new Point(source.X, source.Y - 16));
            Until(() => view.Dragging && session.IsTargeting && Admitted());
            zoneCenter = view.PlayZone!.TranslatePoint(new Point(view.PlayZone!.Bounds.Width / 2, view.PlayZone.Bounds.Height / 2), host)!.Value;
            revision = view.Presentation!.Revision;
            host.MouseMove(zoneCenter); host.MouseUp(zoneCenter, MouseButton.Left);
            Until(() => view.Presentation!.Revision > revision && !session.Busy);
            Require(view.PlayZone == null && view.Presentation!.Hand.Cards.All(c => c.InstanceId != play.HandCardId),
                "Dropping " + play.Label + " on the play zone did not play it.");
        }

        // A Stadium with an ability (read from its data, not its name): once in play, tapping it opens the ability as a row, and the
        // row uses it. Either player may use it, so this holds whoever played it.
        Complete(session.StartAsync("01-card-energy")); Ready();
        var stadiumPlay = untargeted.FirstOrDefault(a => view.Presentation!.Hand.Cards.Any(c => c.InstanceId == a.HandCardId && c.Face is { Stage: "Stadium", Abilities.Length: > 0 }))
            ?? throw new InvalidOperationException("The energy scenario offers no Stadium with an ability.");
        revision = view.Presentation!.Revision;
        Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), stadiumPlay.Id)); Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Stadium?.Card.InstanceId == stadiumPlay.HandCardId, "The Stadium is not in play.");
        Require(view.Presentation.Decision!.Actions.Any(a => a.Role == ActionRole.UseAbility && a.SourceCardId == stadiumPlay.HandCardId), "The engine does not offer the Stadium's ability.");
        var stadiumTile = view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == stadiumPlay.HandCardId);
        Require(stadiumTile.RingVisible, "The Stadium does not glow while its ability is offered.");
        var stadiumPoint = stadiumTile.TranslatePoint(new Point(stadiumTile.Bounds.Width / 2, stadiumTile.Bounds.Height / 2), host)!.Value;
        host.MouseDown(stadiumPoint, MouseButton.Left); host.MouseUp(stadiumPoint, MouseButton.Left);
        Until(() => view.Inspection != null);
        var abilityRow = view.Inspection!.ActionRows.FirstOrDefault(b => b.IsEnabled) ?? throw new InvalidOperationException("Tapping the Stadium shows no usable ability row.");
        using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for the Stadium ability."))
            frame.Save("artifacts/stadium-ability-360x640.png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        revision = view.Presentation.Revision;
        abilityRow.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Stadium!.AbilitiesUsed.Contains(view.Presentation.ViewerId), "Using the Stadium's ability did not use it.");

        // The same zone on a wide desktop window: it spans the table, not the docked side panels.
        Complete(session.StartAsync("01-card-energy")); Ready();
        host.Width = 1366; host.Height = 768; Pump(); Ready();
        source = SourcePoint(untargeted[^1].HandCardId!);
        host.MouseDown(source, MouseButton.Left); host.MouseMove(new Point(source.X, source.Y - 16));
        Until(() => view.Dragging && session.IsTargeting && Admitted());
        var stageBox = new Rect(view.Stage!.TranslatePoint(default, host)!.Value, view.Stage.Bounds.Size);
        var zoneBox = new Rect(view.PlayZone!.TranslatePoint(default, host)!.Value, view.PlayZone!.Bounds.Size);
        Require(stageBox.Contains(zoneBox), "On a wide window the play zone leaves the table.");
        host.MouseMove(zoneBox.Center); Pump();
        using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for the wide play zone."))
            frame.Save("artifacts/play-zone-1366x768.png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        host.MouseMove(new Point(4, 4)); host.MouseUp(new Point(4, 4), MouseButton.Left);
        Until(() => !view.Dragging && Admitted()); Complete(session.CancelTargetAsync());
        host.Width = 360; host.Height = 640; Pump(); Ready();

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
            PlayZoneOnlyForUntargetedPlays = true, PlayZoneOffZoneParks = true, PlayZoneDropPlays = true, StadiumAbilityFromTap = true,
            SurvivingSessionResumeNoMutation = true, TeardownZero = true,
            Scope = "Headless mouse/touch events against real App session; physical-host acceptance is separate",
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Hand holds, parked/backdrop cancellation, valid drag-to-Bench, Energy orb drag and used state, play zone, displayed input gate and background/resume passed.");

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
