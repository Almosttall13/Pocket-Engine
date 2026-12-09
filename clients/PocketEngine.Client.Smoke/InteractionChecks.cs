using System.Diagnostics;
using System.Collections.Immutable;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

public static class InteractionChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        var session = new ClientSession(scenes.Catalog!);
        var view = new BattlefieldView(scenes, liveFactory: _ => session);
        var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();
        Start();
        // Compact startup leaves dock content unbuilt. Resizing docks the panels; the developer scenarios live in Settings,
        // reached from the menu button on the board, and must stay usable with current publication authority.
        host.Width = 1200; Pump();
        Require(view.Stage!.MenuButton != null && !view.GetVisualDescendants().OfType<Button>().Any(b => b.Content is TextBlock t && t.Text == "Choice scenario"),
            "Scenario buttons must not appear outside Settings.");
        Tap(view.Stage.MenuButton!);
        Button? settingsButton = null;
        Until(() => (settingsButton = view.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(b => b.Content is TextBlock text && text.Text == "Settings"))?.Bounds.Width > 0);
        Tap(settingsButton!);
        Button? scenarioButton = null;
        Until(() => (scenarioButton = view.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(b => b.Content is TextBlock text && text.Text == "Choice scenario"))?.Bounds.Width > 0);
        Tap(scenarioButton!);
        Until(() => Admitted() && view.Presentation?.Decision?.Choice != null);
        host.Width = 360; Pump(); Start();
        var basic = view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.Bench);
        string before = Snapshot();

        // Movement cancels a read-only hold too; horizontal hand motion remains a scroll gesture.
        var activePoint = CardPoint(view.Presentation.Player.Active.Pokemon!.InstanceId);
        using (var touch = host.TouchBegin(activePoint))
        { host.TouchMove(touch, activePoint + new Vector(14, 0)); Wait(350); Require(view.PassivePreview == null, "Movement did not cancel the read-only hold timer."); host.TouchEnd(touch, activePoint); }
        var handPoint = HandPoint(basic.HandCardId!);
        using (var touch = host.TouchBegin(handPoint))
        { host.TouchMove(touch, handPoint + new Vector(-24, 0)); Wait(350); Require(!view.Dragging && view.PassivePreview == null, "Horizontal hand pan became a drag/hold."); host.TouchEnd(touch, handPoint + new Vector(-24, 0)); }
        Require(Snapshot() == before, "Rejected hold/pan changed the match.");

        BeginMouseDrag();
        var stageMiddle = view.Stage!.TranslatePoint(new Point(view.Stage!.Bounds.Width / 2, view.Stage.Bounds.Height / 2), host)!.Value;
        host.MouseMove(stageMiddle); host.MouseUp(stageMiddle, MouseButton.Left); Ready();
        Require(session.IsTargeting && view.Stage!.EligibleEmptyTargetCount == 3, "Parked Basic did not expose the issued empty-slot targets.");
        activePoint = CardPoint(view.Presentation!.Player.Active.Pokemon!.InstanceId);
        var focus = host.FocusManager?.GetFocusedElement();
        host.MouseMove(activePoint); Wait(350);
        var preview = view.PassivePreview ?? throw new InvalidOperationException("Passive hover did not open.");
        Require(ReferenceEquals(focus, host.FocusManager?.GetFocusedElement()), "Passive hover stole focus.");
        var previewBounds = new Rect(preview.TranslatePoint(default, view)!.Value, preview.Bounds.Size);
        foreach (var target in view.Stage!.TargetSnapshot.Where(t => !session.Targets(t.CardId, t.EmptyBench).IsEmpty))
        {
            var bounds = new Rect(view.Stage.TranslatePoint(target.Bounds.Position, view)!.Value, target.Bounds.Size);
            Require(!previewBounds.Intersects(bounds), "Passive preview obscured a candidate target.");
        }
        host.MouseMove(new Point(170, 20)); Pump();
        Require(view.PassivePreview == null && session.IsTargeting && Snapshot() == before, "Mouse-out changed the draft or match.");
        host.MouseDown(new Point(170, 20), MouseButton.Left); host.MouseUp(new Point(170, 20), MouseButton.Left); Ready();
        Require(!session.IsTargeting && Snapshot() == before, "Backdrop cancellation leaked through to gameplay.");

        // With no app bar the stage reaches the top edge; the strip below it, beside the hand, is outside the stage.
        var outside = new Point(5, host.Height - 4);
        Require(!new Rect(view.Stage!.TranslatePoint(default, host)!.Value, view.Stage.Bounds.Size).Contains(outside), "The outside-stage probe landed on the stage.");
        BeginMouseDrag(); host.MouseMove(outside); host.MouseUp(outside, MouseButton.Left); Ready();
        Require(!view.Dragging && !session.IsTargeting && Snapshot() == before, "Outside-stage release submitted or retained a drag.");
        BeginMouseDrag(); host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); host.MouseUp(outside, MouseButton.Left); Ready();
        Require(!view.Dragging && !session.IsTargeting && Snapshot() == before, "Escape did not cancel capture without a submission.");

        handPoint = HandPoint(basic.HandCardId!);
        using (var first = host.TouchBegin(handPoint))
        {
            host.TouchMove(first, handPoint + new Vector(0, -20)); Until(() => view.Dragging && Admitted());
            using (var second = host.TouchBegin(new Point(180, 250)))
            {
                Until(() => !view.Dragging && !session.IsTargeting);
                host.TouchEnd(second, new Point(180, 250));
            }
            host.TouchEnd(first, handPoint);
        }
        Ready(); Require(Snapshot() == before, "Second pointer inferred a drop.");
        handPoint = HandPoint(basic.HandCardId!);
        var cancelled = host.TouchBegin(handPoint);
        host.TouchMove(cancelled, handPoint + new Vector(0, -20)); Until(() => view.Dragging && Admitted());
        cancelled.Dispose(); Until(() => !view.Dragging && !session.IsTargeting); Ready();
        Require(Snapshot() == before, "Pointer cancellation inferred a drop.");

        // A real drop just inside an ineligible Active must still find a nearby eligible Bench.
        BeginMouseDrag();
        var active = view.Stage!.LayoutSnapshot.Single(p => p.Id == view.Presentation!.Player.PlayerId + ":active");
        var nearBench = new Point(active.Bounds.Center.X, active.Bounds.Bottom - 1);
        Require(view.Stage.HitTargets(nearBench, t => t.EmptyBench).Any(), "Expanded target was masked by an ineligible exact hit: Active " + active.Bounds
            + ", empty Bench " + string.Join(", ", view.Stage.TargetSnapshot.Where(t => t.EmptyBench).Select(t => t.Bounds)) + ".");
        var drop = view.Stage.TranslatePoint(nearBench, host)!.Value;
        long revision = view.Presentation!.Revision;
        host.MouseMove(drop); host.MouseUp(drop, MouseButton.Left);
        Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Player.Bench.Any(s => s.Pokemon?.InstanceId == basic.HandCardId), "Expanded eligible drop did not submit the issued Bench action.");

        Complete(session.SelectEnergyAsync(DisplayStamp.Of(view.Presentation))); Ready();
        active = view.Stage!.LayoutSnapshot.Single(p => p.Id == view.Presentation!.Player.PlayerId + ":active");
        var bench = view.Stage.LayoutSnapshot.First(p => p.Id.Contains(view.Presentation.Player.PlayerId + ":bench:", StringComparison.Ordinal));
        var between = new Point((active.Bounds.Left + bench.Bounds.Right) / 2, (active.Bounds.Bottom + bench.Bounds.Top) / 2);
        var candidates = view.Stage.HitTargets(between, t => !session.Targets(t.CardId, t.EmptyBench).IsEmpty);
        var ambiguous = candidates.SelectMany(t => session.Targets(t.CardId, t.EmptyBench)).DistinctBy(a => a.Id).ToImmutableArray();
        Require(ambiguous.Length == 2, "Expanded hit-test tie silently chose one eligible recipient.");
        before = Snapshot();
        view.ShowOfferChooser(ambiguous, DisplayStamp.Of(view.Presentation)); Pump();
        Require(Snapshot() == before, "Showing ambiguous offered actions auto-submitted one.");
        session.Peek(true); session.Peek(false); Ready();
        Require(view.GetVisualDescendants().OfType<Button>().Count(b => b.Name == "offered_action") == 2, "Passive redraw lost the explicit offer chooser.");
        Tap(view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "cancel_offer")); Ready();
        Require(Snapshot() == before && !session.IsTargeting, "Cancelling ambiguity changed the match.");
        Complete(session.SelectEnergyAsync(DisplayStamp.Of(view.Presentation))); Ready();
        view.ShowOfferChooser(ambiguous, DisplayStamp.Of(view.Presentation)); Pump();
        var buttons = view.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "offered_action").ToArray();
        revision = view.Presentation.Revision;
        Tap(buttons[0]); Until(() => view.Presentation!.Revision > revision && Admitted());
        before = Snapshot(); buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(Snapshot() == before, "A late second chooser button duplicated a submission.");

        Start(); before = Snapshot();
        var stamp = DisplayStamp.Of(view.Presentation!);
        var end = view.Presentation!.Decision!.Actions.Single(a => a.Role == ActionRole.EndTurn);
        session.Peek(true); session.Peek(false);
        Require(!session.CanAdmit(stamp), "Displayed gate remained open during catch-up.");
        Complete(session.SubmitAsync(stamp, end.Id)); Ready();
        Require(Snapshot() == before, "Catch-up input was buffered or submitted.");
        var block = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var busy = session.Controller.RunAsync(async () => await block.Task);
        Until(() => session.Busy);
        Complete(session.SubmitAsync(stamp, end.Id)); block.SetResult(); Complete(busy); Ready();
        Require(Snapshot() == before, "Busy input was buffered or submitted.");

        BeginMouseDrag();
        var oldStamp = DisplayStamp.Of(view.Presentation!);
        Complete(session.StartAsync("03-choice")); Ready();
        host.MouseUp(drop, MouseButton.Left); Pump();
        Require(!view.Dragging && view.Presentation!.Decision?.Choice != null, "Scope replacement retained capture or lost its choice.");
        var choice = view.Presentation!.Decision!.Choice!;
        Complete(session.EditChoiceAsync(DisplayStamp.Of(view.Presentation), ChoiceAnswer.ForInstances(choice.ContextId, [choice.Options[0].Id]))); Ready();
        string draft = JsonSerializer.Serialize(session.Controller.Interaction.Draft);
        session.Peek(true); Until(() => session.Peeking && view.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "restore_choice"));
        Require(!session.CanAdmit(DisplayStamp.Of(view.Presentation!)), "Peeking still admitted gameplay.");
        activePoint = CardPoint(view.Presentation!.Player.Active.Pokemon!.InstanceId);
        host.MouseDown(activePoint, MouseButton.Left); host.MouseUp(activePoint, MouseButton.Left); Pump();
        Require(view.Inspection != null && JsonSerializer.Serialize(session.Controller.Interaction.Draft) == draft, "Peeking inspection reset a required choice.");
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        Tap(view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "restore_choice")); Ready();
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        Require(view.Presentation.Decision?.Choice?.ContextId == choice.ContextId && JsonSerializer.Serialize(session.Controller.Interaction.Draft) == draft,
            "Back/Escape abandoned the engine decision or same-token draft.");
        Complete(session.SubmitAsync(oldStamp, end.Id)); Ready();
        Require(view.Presentation.Decision?.Choice?.ContextId == choice.ContextId, "Old-scope command reached the new session.");

        Complete(session.StartAsync("02-attack")); Ready();
        view.Inspect(view.Presentation!.Player.Active.Pokemon!); Pump();
        var oldButton = view.Inspection!.GetVisualDescendants().OfType<Button>().First(b => b.Name == "offered_action");
        Start(); before = Snapshot();
        oldButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(Snapshot() == before && view.Inspection == null, "Detached action control submitted into the replacement match.");
        Complete(session.CloseAsync()); host.Close(); Pump(); Complete(session.Controller.DrainShutdownAsync());
        Complete(view.Artwork.WhenIdleAsync());
        Require(view.Artwork.Metrics.OwnedBytes == 0 && view.Artwork.Metrics.ReservedBytes == 0, "Interaction teardown leaked artwork.");
        File.WriteAllText("artifacts/interaction-evidence.json", JsonSerializer.Serialize(new
        {
            Scope = "Real-engine mouse/touch interaction edge cases; physical screen-lock/reference performance remain separate",
            MovementCancelsHold = true, HorizontalPanDoesNotDrag = true, HoverPreservesFocusAndTargets = true,
            EmptySlotNonColorCues = true, OutsideStageAndEscapeCancel = true, SecondPointerAndCancellationDoNotDrop = true,
            ExpandedEligibleTarget = true, AmbiguityNeedsExplicitChoice = true, BusyAndCatchupDiscard = true, ScopeReplacementRetiresCaptureAndControls = true,
            PeekInspectionAndDraftRetention = true, RequiredChoiceEscape = true, ResponsiveScenarioControls = true, TeardownZero = true,
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Hold/pan/hover, candidate cues, cancellation, expanded drop, busy/catch-up, peeking and old-scope control checks passed.");

        void Start() { Complete(session.StartAsync("01-card-energy")); Ready(); }
        bool Admitted() => view.Presentation != null && session.CanAdmit(DisplayStamp.Of(view.Presentation));
        void Ready() => Until(Admitted);
        string Snapshot() => JsonSerializer.Serialize(view.Presentation);
        Point CardPoint(string id)
        {
            var tile = view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == id && t.Name != "parked_card");
            return tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), host)!.Value;
        }
        Point HandPoint(string id) { view.HandScroll!.Offset = new Vector(view.HandScroll.Extent.Width, 0); Pump(); return CardPoint(id); }
        void BeginMouseDrag()
        {
            var source = HandPoint(basic.HandCardId!);
            host.MouseDown(source, MouseButton.Left); host.MouseMove(source + new Vector(0, -20)); Until(() => view.Dragging && Admitted());
        }
        void Tap(Control control)
        {
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
            host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left);
        }
    }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate()) { Pump(); if (timer.ElapsedMilliseconds > 15000) throw new InvalidOperationException("Interaction check timed out."); }
    }
    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, milliseconds, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame); Pump();
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
