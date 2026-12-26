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
        // The menu sheet (U4): Concede, outlined and live while the match runs; then Cards, Settings, the Battle Log and the match history.
        Until(() => view.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "menu_concede" && b.Bounds.Width > 0));
        var menuItems = view.GetVisualDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("menu_", StringComparison.Ordinal) == true).ToArray();
        Require(menuItems.Select(b => b.Name).SequenceEqual(["menu_new-match", "menu_concede", "menu_decks", "menu_cards", "menu_settings", "menu_battle-log", "menu_match-history"]) && menuItems[1].IsEnabled
            && menuItems[1].Classes.Contains("danger") && menuItems.All(b => b.Bounds.Height >= 48), "The menu sheet is not New match, Concede (enabled in a running match), Decks, Cards, Settings, Battle Log, Match history.");
        Button? settingsButton = null;
        Until(() => (settingsButton = view.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(b => b.Content is TextBlock text && text.Text == "Settings"))?.Bounds.Width > 0);
        Tap(settingsButton!);
        Button? scenarioButton = null;
        Until(() => (scenarioButton = view.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(b => b.Content is TextBlock text && text.Text == "Choice scenario"))?.Bounds.Width > 0);
        // The Developer section lists the rulesets for new matches above the scenarios, so the button may be below the fold.
        scenarioButton!.BringIntoView(); Pump(); Pump();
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
        foreach (var empty in view.Stage.TargetSnapshot.Where(t => t.EmptyBench))
        {
            var offers = session.Targets(null, empty.EmptyBenchNumber);
            Require(offers.Length == 1 && offers[0].BenchNumber == empty.EmptyBenchNumber,
                $"Empty Bench slot {empty.EmptyBenchNumber} is not bound to its own offer ({offers.Length} offers: {string.Join(", ", offers.Select(o => o.BenchNumber))}).");
        }
        activePoint = CardPoint(view.Presentation!.Player.Active.Pokemon!.InstanceId);
        var focus = host.FocusManager?.GetFocusedElement();
        host.MouseMove(activePoint); Wait(350);
        var preview = view.PassivePreview ?? throw new InvalidOperationException("Passive hover did not open.");
        Require(ReferenceEquals(focus, host.FocusManager?.GetFocusedElement()), "Passive hover stole focus.");
        var previewBounds = new Rect(preview.TranslatePoint(default, view)!.Value, preview.Bounds.Size);
        foreach (var target in view.Stage!.TargetSnapshot.Where(t => !session.Targets(t.CardId, t.EmptyBenchNumber).IsEmpty))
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
        // Android Back during a hand card's drag (no overlay open): the table takes it and cancels the carry, the first step of the Back
        // order, and the targeting the carry began. With nothing carried and nothing open, Back is the platform's. (A pick drag, which
        // starts no targeting, is checked in ChoiceChecks.)
        BeginMouseDrag();
        Require(view.Inspection == null && !view.NewMatchShown, "The drag for the Back check started with an overlay open.");
        var back = new global::Avalonia.Interactivity.RoutedEventArgs(TopLevel.BackRequestedEvent);
        host.RaiseEvent(back); Pump();
        Require(back.Handled && !view.Dragging && view.RecentIntents.LastOrDefault()?.Kind == IntentKind.Back, "Android Back during a drag was not taken by the table or did not cancel it.");
        host.MouseUp(outside, MouseButton.Left); Ready();
        Require(!view.Dragging && !session.IsTargeting && Snapshot() == before, "Android Back during a drag submitted or kept the draft.");
        var idle = new global::Avalonia.Interactivity.RoutedEventArgs(TopLevel.BackRequestedEvent);
        host.RaiseEvent(idle); Pump();
        Require(!idle.Handled, "Android Back with nothing carried or open was kept from the platform.");
        // A right-click while the left button still carries the card cancels the carry: the mouse reports a second button as a move, not a press.
        BeginMouseDrag();
        var overBench = view.Stage!.TranslatePoint(view.Stage.TargetSnapshot.First(t => t.EmptyBench).Bounds.Center, host)!.Value;
        host.MouseMove(overBench, RawInputModifiers.LeftMouseButton); host.MouseDown(overBench, MouseButton.Right, RawInputModifiers.LeftMouseButton); Pump();
        Require(!view.Dragging && view.RecentIntents.LastOrDefault()?.Kind == IntentKind.Back, "A right-click during a mouse drag did not cancel it.");
        host.MouseUp(overBench, MouseButton.Right, RawInputModifiers.LeftMouseButton); host.MouseUp(overBench, MouseButton.Left); Ready();
        Require(!view.Dragging && !session.IsTargeting && Snapshot() == before, "A right-click during a drag submitted or kept the draft.");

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

        // A real drop just inside an ineligible Active must still find a nearby eligible Bench. The collapsed hand leaves a 360x640
        // stage tall enough that the Active and Bench sit further apart than the hit slop, so this runs on a shorter window.
        host.Height = 560; Pump();
        BeginMouseDrag();
        var active = view.Stage!.LayoutSnapshot.Single(p => p.Id == view.Presentation!.Player.PlayerId + ":active");
        var benchTarget = view.Stage.TargetSnapshot.Where(t => t.EmptyBench).MinBy(t => Math.Abs(t.Bounds.Center.X - active.Bounds.Center.X))!.Bounds; // the empty slot nearest the Active
        var nearBench = new Point(Math.Clamp(benchTarget.Center.X, active.Bounds.Left + 1, active.Bounds.Right - 1), active.Bounds.Bottom - 1);
        Require(view.Stage.HitTargets(nearBench, t => t.EmptyBench).Any(), "Expanded target was masked by an ineligible exact hit: Active " + active.Bounds
            + ", empty Bench " + string.Join(", ", view.Stage.TargetSnapshot.Where(t => t.EmptyBench).Select(t => t.Bounds)) + ".");
        var drop = view.Stage.TranslatePoint(nearBench, host)!.Value;
        long revision = view.Presentation!.Revision;
        host.MouseMove(drop); host.MouseUp(drop, MouseButton.Left);
        Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Player.Bench.Any(s => s.Pokemon?.InstanceId == basic.HandCardId), "Expanded eligible drop did not submit the issued Bench action.");
        host.Height = 640; Pump();

        Complete(session.SelectEnergyAsync(DisplayStamp.Of(view.Presentation))); Ready();
        active = view.Stage!.LayoutSnapshot.Single(p => p.Id == view.Presentation!.Player.PlayerId + ":active");
        var bench = view.Stage.LayoutSnapshot.First(p => p.Id.Contains(view.Presentation.Player.PlayerId + ":bench:", StringComparison.Ordinal));
        var between = new Point((active.Bounds.Left + bench.Bounds.Right) / 2, (active.Bounds.Bottom + bench.Bounds.Top) / 2);
        var candidates = view.Stage.HitTargets(between, t => !session.Targets(t.CardId, t.EmptyBenchNumber).IsEmpty);
        var ambiguous = candidates.SelectMany(t => session.Targets(t.CardId, t.EmptyBenchNumber)).DistinctBy(a => a.Id).ToImmutableArray();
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
        session.Peek(true); Until(() => session.Peeking && view.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "choice_eye"));
        Require(!session.CanAdmit(DisplayStamp.Of(view.Presentation!)), "Peeking still admitted gameplay.");
        activePoint = CardPoint(view.Presentation!.Player.Active.Pokemon!.InstanceId);
        host.MouseDown(activePoint, MouseButton.Left); host.MouseUp(activePoint, MouseButton.Left); Pump();
        Require(view.Inspection != null && JsonSerializer.Serialize(session.Controller.Interaction.Draft) == draft, "Peeking inspection reset a required choice.");
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        Tap(view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "choice_eye")); Ready();
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        Require(view.Presentation.Decision?.Choice?.ContextId == choice.ContextId && JsonSerializer.Serialize(session.Controller.Interaction.Draft) == draft,
            "Back/Escape abandoned the engine decision or same-token draft.");
        Complete(session.SubmitAsync(oldStamp, end.Id)); Ready();
        Require(view.Presentation.Decision?.Choice?.ContextId == choice.ContextId, "Old-scope command reached the new session.");

        Complete(session.StartAsync("02-attack")); Ready();
        // Board B: the hover preview waits 300 ms, shows the read-only Full card over the half without the hovered card, adds no dim
        // and never takes focus or changes the match.
        before = Snapshot();
        var stageBox = new Rect(view.Stage!.TranslatePoint(default, view)!.Value, view.Stage.Bounds.Size);
        foreach (var (id, lower) in new[] { (view.Presentation!.Opponent.Active.Pokemon!.InstanceId, false), (view.Presentation.Player.Active.Pokemon!.InstanceId, true) })
        {
            host.MouseMove(new Point(2, 2)); Pump();
            var point = CardPoint(id);
            host.MouseMove(point); Wait(150);
            Require(view.PassivePreview == null, "Hover preview opened before 300 ms.");
            Wait(250);
            var shown = view.PassivePreview as CardInspection ?? throw new InvalidOperationException("Hover preview did not open after 300 ms.");
            Require(shown.ActionRows.Count == 0 && !shown.IsHitTestVisible && view.Inspection == null, "Hover preview is not read-only.");
            var box = new Rect(shown.TranslatePoint(shown.CardBounds.Position, view)!.Value, shown.CardBounds.Size);
            var hovered = view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == id && t.Name != "parked_card");
            var held = new Rect(hovered.TranslatePoint(default, view)!.Value, hovered.Bounds.Size);
            Require(lower ? box.Bottom <= held.Top + 1 : box.Top >= held.Bottom - 1, "Hover preview is not on the other side from the hovered card: " + box + " / " + held + ".");
            Require(box.Width >= stageBox.Width * .5, "Hover preview is too small to read: " + box + ".");
            Require(!view.GetVisualDescendants().OfType<Grid>().Any(g => g.IsEffectivelyVisible && g.Background == ClientTheme.Brush("scrim") || g.Background == ClientTheme.Brush("scrimLight")),
                "Hover preview dimmed the board.");
            Save(lower ? "hover-preview-own-360x640" : "hover-preview-opponent-360x640");
        }
        host.MouseMove(new Point(2, 2)); Pump();
        Require(view.PassivePreview == null && Snapshot() == before, "Hover preview changed the match or stayed open.");

        // Board C1: tapping your Active enlarges it in place with its ability, attack and retreat rows; only offered rows are usable.
        var activeId = view.Presentation!.Player.Active.Pokemon!.InstanceId;
        activePoint = CardPoint(activeId);
        host.MouseDown(activePoint, MouseButton.Left); host.MouseUp(activePoint, MouseButton.Left); Pump();
        var card = view.Inspection ?? throw new InvalidOperationException("Tapping the Active did not open it.");
        var face = view.Presentation.Player.Active.Pokemon!.Face!;
        var rows = card.ActionRows.Select(b => (CardActionRow)b.Tag!).ToArray();
        Require(rows.Length == face.Abilities.Length + face.Attacks.Length + 1 && rows[^1].Kind == "retreat", "Active rows are not ability, attacks, then retreat.");
        var offered = view.Presentation.Decision!.Actions.Where(a => a.Role == ActionRole.Attack).Select(a => a.DisplayRowId).ToHashSet();
        foreach (var button in card.ActionRows)
        {
            var row = (CardActionRow)button.Tag!;
            Require(row.Usable == (row.Kind == "attack" ? offered.Contains(row.Printed!.Id) : row.Usable) && button.IsEnabled == row.Usable,
                "Row " + (row.Printed?.Name ?? row.Kind) + " is usable without an offer, or greyed with one.");
            var ring = ((Panel)button.Parent!).Children.OfType<Border>().Single(b => b.Name == "action_ring");
            Require(ring.IsVisible == (row.Usable && row.Kind != "retreat"), "A usable ability or attack did not glow, or an unavailable one or retreat did.");
        }
        Save("active-actions-360x640");
        var cardBox = new Rect(card.TranslatePoint(card.CardBounds.Position, host)!.Value, card.CardBounds.Size);
        CheckRows(card, cardBox);
        Require(cardBox.Contains(activePoint) && cardBox.Width > CardTileWidth(activeId), "The Active did not enlarge in place.");
        // On a taller phone (the Moto G) the card and its plates still leave the menu button in view.
        host.Height = 720; Pump(); Pump();
        var tall = view.Inspection ?? throw new InvalidOperationException("The Active closed when the window grew.");
        var menuButton = view.Stage!.MenuButton!;
        double menuRight = menuButton.TranslatePoint(new Point(menuButton.Bounds.Width, 0), host)!.Value.X;
        Require(tall.TranslatePoint(tall.CardBounds.Position, host)!.Value.X >= menuRight, "The enlarged Active covers the menu button on a tall phone.");
        CheckRows(tall, new Rect(tall.TranslatePoint(tall.CardBounds.Position, host)!.Value, tall.CardBounds.Size));
        Save("active-actions-360x720");
        // On a tablet the card is larger, and its plates with it: they take the same share of it as on the phone (owner, 2026-12-21).
        double phoneShare = PlateShare(tall);
        host.Width = 800; host.Height = 1280; Pump(); Pump();
        var large = view.Inspection ?? throw new InvalidOperationException("The Active closed when the window grew.");
        Require(large.CardBounds.Width > tall.CardBounds.Width - 1 && Math.Abs(PlateShare(large) - phoneShare) < .01, $"The plates do not grow with the enlarged Active: {PlateShare(large):0.###} of its width, {phoneShare:0.###} on a phone.");
        host.Width = 360; host.Height = 640; Pump(); Ready();
        static double PlateShare(CardInspection c)
        {
            var row = c.ActionRows[^1];
            return (row.TranslatePoint(new Point(0, row.Bounds.Height), c)!.Value.Y - row.TranslatePoint(default, c)!.Value.Y) / c.CardBounds.Width;
        }
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        Require(view.Inspection == null && Snapshot() == before, "Escape did not close the Active's rows without a change.");
        host.MouseDown(activePoint, MouseButton.Left); host.MouseUp(activePoint, MouseButton.Left); Pump();
        host.MouseDown(new Point(4, 4), MouseButton.Left); host.MouseUp(new Point(4, 4), MouseButton.Left); Pump();
        Require(view.Inspection == null && Snapshot() == before, "Tapping outside did not close the Active's rows without a change.");
        host.MouseDown(activePoint, MouseButton.Left); host.MouseUp(activePoint, MouseButton.Left); Pump();
        var attackRow = view.Inspection!.ActionRows.First(b => b.IsEnabled && ((CardActionRow)b.Tag!).Kind == "attack");
        revision = view.Presentation!.Revision;
        Tap(attackRow); Until(() => view.Presentation!.Revision > revision);
        Require(view.Inspection == null, "Tapping a glowing attack row did not submit the attack.");

        // Read-only cards open the same Full card without rows.
        // A start is ignored while the attack is still being carried out, so it waits for that to finish.
        Until(() => !session.Busy);
        var attacked = view.Presentation!.SessionId;
        Complete(session.StartAsync("02-attack")); Ready();
        Require(view.Presentation!.SessionId != attacked, "The prepared attack turn did not start again.");
        var opponent = CardPoint(view.Presentation!.Opponent.Active.Pokemon!.InstanceId);
        host.MouseDown(opponent, MouseButton.Left); host.MouseUp(opponent, MouseButton.Left); Pump();
        Require(view.Inspection is { ActionRows.Count: 0 }, "An opponent card opened with rows.");
        Save("inspection-opponent-360x640");
        host.Width = 1366; host.Height = 768; Pump();
        Save("inspection-opponent-1366x768");
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        activePoint = CardPoint(view.Presentation!.Player.Active.Pokemon!.InstanceId);
        host.MouseDown(activePoint, MouseButton.Left); host.MouseUp(activePoint, MouseButton.Left); Pump();
        Require(view.Inspection is { ActionRows.Count: > 0 }, "The Active's rows did not open on a wide window.");
        Save("active-actions-1366x768");
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        host.MouseMove(CardPoint(view.Presentation!.Opponent.Active.Pokemon!.InstanceId)); Wait(400);
        Require(view.PassivePreview != null, "Hover preview did not open on a wide window.");
        Save("hover-preview-1366x768");
        host.MouseMove(new Point(2, 2)); Pump();
        host.Width = 360; host.Height = 640; Pump();
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();

        view.Inspect(view.Presentation!.Player.Active.Pokemon!); Pump();
        var oldButton = view.Inspection!.ActionRows.First(b => b.IsEnabled);
        Start(); before = Snapshot();
        oldButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(Snapshot() == before && view.Inspection == null, "Detached action control submitted into the replacement match.");
        // Before Energy is attached the Active's rows are unavailable: still opaque over the card and inside it (14-ditto-standard on the Moto G).
        activePoint = CardPoint(view.Presentation!.Player.Active.Pokemon!.InstanceId);
        host.MouseDown(activePoint, MouseButton.Left); host.MouseUp(activePoint, MouseButton.Left); Pump();
        var unavailable = view.Inspection ?? throw new InvalidOperationException("Tapping the Active did not open it before Energy.");
        Require(unavailable.ActionRows.Any(b => !((CardActionRow)b.Tag!).Usable), "The prepared turn's Active should have an unavailable row.");
        CheckRows(unavailable, new Rect(unavailable.TranslatePoint(unavailable.CardBounds.Position, host)!.Value, unavailable.CardBounds.Size));
        // Each greyed attack or retreat row has the engine's refusal (no Energy yet) in its spoken name, and draws no line for it (owner, 2026-12-18).
        foreach (var button in unavailable.ActionRows.Where(b => ((CardActionRow)b.Tag!) is { Usable: false, Kind: "attack" or "retreat" }))
        {
            var row = (CardActionRow)button.Tag!;
            Require(!string.IsNullOrWhiteSpace(row.Reason), "Unavailable row " + (row.Printed?.Name ?? row.Kind) + " gives no reason.");
            Require(global::Avalonia.Automation.AutomationProperties.GetName(button)?.Contains(row.Reason!, StringComparison.Ordinal) == true
                && !button.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == row.Reason), "Unavailable row " + (row.Printed?.Name ?? row.Kind) + " draws its reason, or does not speak it.");
        }
        Save("active-actions-unavailable-360x640");
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        Require(Snapshot() == before, "Opening the unavailable rows changed the match.");

        // Concede (U4): the menu item asks first; Cancel leaves the match untouched; confirming ends it with the opponent winning by concede,
        // the result shows over the board, and Concede is no longer live.
        Button MenuItem(string name) { Button? found = null; Until(() => (found = view.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == name))?.Bounds.Width > 0); return found!; }
        Require(session.CanConcede, "A running prepared match should offer Concede.");
        Tap(view.Stage!.MenuButton!); Tap(MenuItem("menu_concede"));
        Save("concede-confirm-360x640");
        Tap(MenuItem("concede_cancel")); MenuItem("menu_concede");
        Require(Snapshot() == before && session.CanConcede, "Cancelling the concede changed the match.");
        // The app paces opponent moves; with pacing on, the finished match shows before the controller's advance confirms it (Moto G: Concede stayed live).
        session.Controller.AiPacing = PocketEngine.Client.Avalonia.App.OpponentPacing;
        Tap(MenuItem("menu_concede")); Tap(MenuItem("concede_confirm"));
        Until(() => view.Presentation?.Result is { Reason: WinReason.Concede } r && r.WinnerId != view.Presentation.ViewerId);
        Until(() => !session.Busy);
        Until(() => view.ResultShown && view.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "result_sheet" && b.Bounds.Width > 0));
        Require(!session.CanConcede && view.Presentation!.Decision == null, "A conceded match still offers Concede or a decision.");
        Save("concede-result-360x640");
        // The results view: the Battle Log opens over it and closes back to it. Look at the board, Escape and a tap beside it leave the final board, whose
        // cards still open, and End Turn, now Result, brings it back.
        Tap(MenuItem("result_battle_log"));
        Require(view.GetVisualDescendants().OfType<StackPanel>().Any(p => p.Name == "battle_log"), "The result does not open the Battle Log.");
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        Require(view.ResultShown && !view.GetVisualDescendants().OfType<StackPanel>().Any(p => p.Name == "battle_log"), "Closing the Battle Log did not go back to the result.");
        string resultLabel = global::Avalonia.Automation.AutomationProperties.GetName(view.Stage!.EndTurnButton) ?? "";
        Require(resultLabel == SceneText.T(false, "result"), "End Turn is not Result after the match: " + resultLabel);
        foreach (var (way, putAway) in new (string, Action)[]
        {
            ("Look at the board", () => Tap(MenuItem("result_look"))),
            ("Escape", () => { host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(); }),
            ("a tap beside it", () => { host.MouseDown(new Point(180, 3), MouseButton.Left); host.MouseUp(new Point(180, 3), MouseButton.Left); Pump(); }),
        })
        {
            putAway();
            Require(!view.ResultShown, way + " did not put the result away.");
            view.SetLanguage(true); view.SetLanguage(false); Pump();
            Require(!view.ResultShown, "The result came back by itself after " + way + ".");
            Until(() => view.Stage!.EndTurnButton is { IsEnabled: true, Bounds.Width: > 0 });
            Tap(view.Stage!.EndTurnButton);
            Require(view.ResultShown, "Result did not open the result again after " + way + ".");
        }
        Tap(MenuItem("result_look"));
        Save("result-final-board-360x640");
        view.Inspect(view.Presentation!.Player.Active.Pokemon!); Pump();
        Require(view.Inspection != null, "A card on the final board does not open.");
        view.CloseOverlay(); Pump();
        Tap(view.Stage!.MenuButton!);
        Require(!MenuItem("menu_concede").IsEnabled, "Concede stays live after the match ended.");
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        Complete(session.CloseAsync()); host.Close(); Pump(); Complete(session.Controller.DrainShutdownAsync());
        Complete(view.Artwork.WhenIdleAsync());
        Require(view.Artwork.Metrics.OwnedBytes == 0 && view.Artwork.Metrics.ReservedBytes == 0, "Interaction teardown leaked artwork.");
        File.WriteAllText("artifacts/interaction-evidence.json", JsonSerializer.Serialize(new
        {
            Scope = "Real-engine mouse/touch interaction edge cases; physical screen-lock/reference performance remain separate",
            MovementCancelsHold = true, HorizontalPanDoesNotDrag = true, HoverPreservesFocusAndTargets = true,
            EmptySlotNonColorCues = true, OutsideStageAndEscapeCancel = true, SecondPointerAndCancellationDoNotDrop = true,
            ExpandedEligibleTarget = true, AmbiguityNeedsExplicitChoice = true, BusyAndCatchupDiscard = true, ScopeReplacementRetiresCaptureAndControls = true,
            PeekInspectionAndDraftRetention = true, RequiredChoiceEscape = true,
            HoverPreviewAfter300MsOverOtherHalfNoDim = true, ActiveRowsInPlaceFromOffers = true, ActiveRowsOpaqueInsideCard = true, ActiveRowsEscapeAndBackdropClose = true, GlowingAttackRowSubmits = true, ReadOnlyCardsWithoutRows = true, ResponsiveScenarioControls = true, ConcedeConfirmsAndEnds = true, TeardownZero = true,
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Hold/pan/hover, 300 ms Full preview placement, Active card rows (C1), candidate cues, cancellation, expanded drop, busy/catch-up, peeking and old-scope control checks passed.");

        // The plates run from the card's left edge (retreat: a little left of its middle) a little past its right edge, on the window, retreat over the printed retreat bar;
        // they are opaque, shaded left to right when usable and one grey when not, and keep their text inside.
        void CheckRows(CardInspection c, Rect cardBox)
        {
            foreach (var button in c.ActionRows)
            {
                var row = (CardActionRow)button.Tag!;
                var surface = (Border)button.Content!;
                var rowBox = new Rect(surface.TranslatePoint(default, host)!.Value, surface.Bounds.Size);
                Require(rowBox.Right > cardBox.Right && rowBox.Right <= host.Bounds.Width - 4 && rowBox.Left >= cardBox.Left - .5
                    && (row.Kind == "retreat" ? Math.Abs(rowBox.Left - (cardBox.Left + cardBox.Width * .41)) < 1 : rowBox.Left < cardBox.Left + cardBox.Width * .05),
                    "Plate " + (row.Printed?.Name ?? row.Kind) + " is out of place across the card: " + rowBox + " / " + cardBox + ".");
                if (row.Kind == "retreat") Require(Math.Abs(rowBox.Center.Y - (cardBox.Y + cardBox.Height * .877)) < 1, "Retreat is not over the printed retreat bar: " + rowBox + " / " + cardBox + ".");
                // The part past the card's edge takes the tap too.
                if (row.Usable) Require(host.InputHitTest(new Point(rowBox.Right - 3, rowBox.Center.Y)) is Visual hit && (hit == button || button.IsVisualAncestorOf(hit)), "The plate's overhang does not take a tap.");
                var stops = (surface.Background as global::Avalonia.Media.LinearGradientBrush)?.GradientStops.Select(s => s.Color).ToArray() ?? [];
                Require(stops.Length == 3 && stops[0] == stops[2] && (stops[0] != stops[1]) == row.Usable && (row.Usable || stops[0] == global::Avalonia.Media.Color.Parse("#9CA8B4")),
                    "Plate " + (row.Printed?.Name ?? row.Kind) + " has the wrong shading.");
                Require(stops.All(c => c.A == 255) && surface.GetSelfAndVisualAncestors().TakeWhile(v => v != c).All(v => v.Opacity == 1),
                    "Row " + (row.Printed?.Name ?? row.Kind) + " is see-through over the card: " + string.Join(", ", surface.GetSelfAndVisualAncestors().TakeWhile(v => v != c).Where(v => v.Opacity != 1).Select(v => v.GetType().Name + " " + v.Opacity)) + " / " + surface.Background + ".");
                foreach (var text in surface.GetVisualDescendants().OfType<TextBlock>())
                {
                    var textBox = new Rect(text.TranslatePoint(default, host)!.Value, text.Bounds.Size);
                    Require(textBox.Left >= rowBox.Left && textBox.Right <= rowBox.Right + .5, "Row text '" + text.Text + "' leaves its row: " + textBox + " / " + rowBox + ".");
                }
            }
        }
        void Start() { Complete(session.StartAsync("01-card-energy")); Ready(); }
        bool Admitted() => view.Presentation != null && session.CanAdmit(DisplayStamp.Of(view.Presentation));
        void Ready() => Until(Admitted);
        string Snapshot() => JsonSerializer.Serialize(view.Presentation);
        Point CardPoint(string id)
        {
            var tile = view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == id && t.Name != "parked_card");
            var local = tile.Parent is HandFan fan ? fan.VisiblePoint(tile) : new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2);
            return tile.TranslatePoint(local, host)!.Value;
        }
        double CardTileWidth(string id) => view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == id && t.Name != "parked_card").Bounds.Width;
        Point HandPoint(string id) { view.HandScroll!.Offset = new Vector(view.HandScroll.Extent.Width, 0); Pump(); return CardPoint(id); }
        void BeginMouseDrag()
        {
            var source = HandPoint(basic.HandCardId!);
            host.MouseDown(source, MouseButton.Left); host.MouseMove(source + new Vector(0, -20)); Until(() => view.Dragging && Admitted());
        }
        void Save(string name)
        {
            Pump();
            using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
            frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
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
