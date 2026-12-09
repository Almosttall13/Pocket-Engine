using System.Collections.Immutable;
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
/// The choice treatments (plan step 7; boards C2, G1, G2, G3 and R): the list pick and the waiting pill against the real engine with
/// the prepared choice fixture, the parked card with its targets, and the confirmation, hand pick and board pick drawn read-only from
/// a choice added to the prepared scene, since no fixture holds one.
/// </summary>
public static class ChoiceChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        var session = new ClientSession(scenes.Catalog!);
        var view = new BattlefieldView(scenes, liveFactory: _ => session);
        var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();

        // G3: a deck search opens the full-height list tray: the prompt pill, one numbered slot, the candidates, OK greyed until valid.
        Complete(session.StartAsync("03-choice")); Ready();
        var choice = view.Presentation!.Decision!.Choice!;
        Require(view.ChoiceShown == ChoiceLayout.List, "The prepared deck search is not drawn as a list pick: " + view.ChoiceShown + ".");
        Require(Named<Border>("list_pick_tray") != null && Named<Border>("choice_banner") is { } banner && banner.Bounds.Width > 0, "The list tray or its prompt pill is missing.");
        Require(!view.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "required_choice"), "The old modal choice panel is still drawn.");
        var candidates = Candidates();
        Require(candidates.Length == choice.Options.Length && Slots() == Math.Min(choice.MaxCount, 6), "The tray does not hold one tile per candidate and one slot per pick.");
        Require(!Named<Button>("submit_choice")!.IsEnabled, "OK is enabled before the count is allowed.");
        Save("list-pick-360x640");
        Tap(candidates[0]); Until(() => Admitted() && session.Controller.Interaction.CanSubmit && Named<Button>("submit_choice")?.IsEnabled == true);
        Require(view.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "choice_slot_card"), "The picked candidate did not fill its slot.");
        Require(Candidates()[0].RingVisible, "The picked candidate does not glow.");
        Save("list-pick-picked-360x640");

        // The eye hides the tray and pill to look at the board and brings them back with the draft kept.
        string draft = JsonSerializer.Serialize(session.Controller.Interaction.Draft);
        Tap(Named<Button>("choice_eye")!); Until(() => session.Peeking && Named<Border>("list_pick_tray") == null && Named<Button>("choice_eye") != null);
        Save("list-pick-eye-360x640");
        Tap(Named<Button>("choice_eye")!); Until(() => !session.Peeking && Admitted() && Named<Border>("list_pick_tray") != null);
        Require(JsonSerializer.Serialize(session.Controller.Interaction.Draft) == draft, "The eye button changed the draft.");

        // The right panel keeps the same answers as a text list.
        host.Width = 1366; host.Height = 768; Pump(); Ready();
        var list = Named<Border>("choice_text_list") ?? throw new InvalidOperationException("The right panel has no choice text list.");
        Require(list.GetVisualDescendants().OfType<Button>().Count(b => b.Name!.StartsWith("choice_text_", StringComparison.Ordinal) && b.Name != "choice_text_ok") == choice.Options.Length,
            "The text list does not hold one button per answer.");
        Save("list-pick-1366x768");
        host.Width = 360; host.Height = 640; Pump(); Ready();
        long revision = view.Presentation!.Revision;
        Tap(Named<Button>("submit_choice")!); Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Decision?.Choice?.ContextId != choice.ContextId && view.ChoiceShown == null, "OK did not answer the list pick.");

        // C2 with a parked card: a played card that needs a target waits at the left edge; the targets glow and the banner names it.
        Complete(session.StartAsync("01-card-energy")); Ready();
        var played = view.Presentation!.Decision!.Actions.First(a => a.HandCardId != null && (a.TargetCardId != null || a.TargetsEmptyBench));
        view.HandScroll!.Offset = new Vector(view.HandScroll.Extent.Width, 0); Pump();
        Complete(session.SelectSourceAsync(DisplayStamp.Of(view.Presentation), played.HandCardId!)); Ready(); Pump();
        Require(session.IsTargeting && view.ChoiceShown == ChoiceLayout.Board && Named<Border>("choice_banner") != null, "Targeting drew no banner.");
        Require(Named<CardTile>("parked_card") is { IsVisible: true } parked && parked.Bounds.Width >= 48, "The played card is not parked at the left edge.");
        var bannerBox = Box(Named<Border>("choice_banner")!);
        var targets = view.Stage!.TargetSnapshot.Where(t => !session.Targets(t.CardId, t.EmptyBenchNumber).IsEmpty)
            .Select(t => new Rect(view.Stage.TranslatePoint(t.Bounds.Position, view)!.Value, t.Bounds.Size)).ToArray();
        Require(targets.Length > 0 && targets.All(t => !t.Intersects(bannerBox)), "The banner covers a target.");
        Require(Named<global::Avalonia.Controls.Shapes.Path>("choice_dim")?.Data != null, "The board is not dimmed round the targets.");
        Save("choice-target-parked-360x640");
        Complete(session.CancelTargetAsync()); Ready();
        Require(view.ChoiceShown == null && Named<Border>("choice_banner") == null, "Cancelling the target left the banner.");

        // R: while the engine works for the opponent the red pill shows over a light wash, after a moment, and nothing glows.
        var block = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var busy = session.Controller.RunAsync(async () => await block.Task);
        Until(() => session.Busy); Wait(150);
        Require(!view.WaitingShown, "The waiting pill flashed for a short wait.");
        // The display watchdog checks every 250 ms, so the pill shows between 400 and about 900 ms into the wait.
        for (int i = 0; i < 20 && !view.WaitingShown; i++) Wait(100);
        Require(view.WaitingShown && Named<Border>("waiting_pill") != null, "The waiting pill did not show during a long wait.");
        Require(!view.GetVisualDescendants().OfType<CardTile>().Any(t => t.RingVisible), "A card glows while waiting.");
        Save("waiting-360x640");
        block.SetResult(); Complete(busy); Ready(); Wait(300);
        Require(!view.WaitingShown && Named<Border>("waiting_pill") == null, "The waiting pill stayed after the wait.");

        // G1 in a real match: the prepared Yes/No scenario stops at Frogadier's offer, drawn as No and Yes; Yes answers it.
        Complete(session.StartAsync("04-yes-no")); Ready();
        var question = view.Presentation!.Decision!.Choice ?? throw new InvalidOperationException("The Yes/No scenario has no choice.");
        Require(question.Kind == ChoiceKindView.Confirm && view.ChoiceShown == ChoiceLayout.Confirm, "The Yes/No scenario is not drawn as a confirmation: " + question.Kind + " / " + view.ChoiceShown + ".");
        var answerNo = Named<Button>("confirm_no"); var answerYes = Named<Button>("confirm_yes");
        Require(answerNo != null && answerYes != null, "The Yes/No scenario does not show No and Yes.");
        Save("yes-no-live-360x640");
        revision = view.Presentation!.Revision;
        Tap(answerYes!); Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(view.Presentation!.Decision?.Choice?.ContextId != question.ContextId, "Yes did not answer the prepared question.");
        Complete(session.CloseAsync()); host.Close(); Pump(); Complete(session.Controller.DrainShutdownAsync());

        // G1, G2 and a board pick (C2 without a parked card), drawn read-only from a choice added to the prepared scene.
        var english = scenes.English;
        var token = new DecisionToken(english.SessionId, 1, english.ViewerId);
        var stadium = english.Hand.Cards.FirstOrDefault(c => c.Face is { PrintedHp: null }) ?? english.Hand.Cards[0];
        var confirm = new ChoicePresentation("confirm", ChoiceKindView.Confirm, "Use the effect of " + stadium.Name + "?", 1, 1,
            [new ChoiceOptionPresentation("yes", "Yes", null) { Card = stadium }, new ChoiceOptionPresentation("no", "No", null)], [], null);
        Gallery("confirm-360x640", confirm, ChoiceLayout.Confirm, v =>
        {
            var no = v.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "confirm_no");
            var yes = v.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "confirm_yes");
            Require(Box(no, v).Right <= Box(yes, v).Left && yes.Classes.Contains("affirm"), "No and Yes are not side by side with Yes in cyan.");
        });
        var hand = english.Hand.Cards.Take(2).ToArray();
        var handPick = new ChoicePresentation("hand", ChoiceKindView.Instance, "Please choose a card to shuffle into deck", 2, 2,
            [.. hand.Select(c => new ChoiceOptionPresentation(c.InstanceId, c.Name, c.InstanceId) { Card = c })], [], null);
        Gallery("hand-pick-360x640", handPick, ChoiceLayout.Hand, v =>
        {
            Require(v.HandExpanded && v.GetVisualDescendants().OfType<Border>().Count(b => b.Name?.StartsWith("choice_slot_", StringComparison.Ordinal) == true && b.Name != "choice_slot_card") == 2,
                "The hand pick does not expand the hand with two numbered slots.");
            Require(v.GetVisualDescendants().OfType<CardTile>().Where(t => hand.Any(c => c.InstanceId == t.Card.InstanceId)).All(t => t.RingVisible), "Eligible hand cards do not glow.");
        });
        var board = new[] { english.Player.Active.Pokemon }.Concat(english.Player.Bench.Select(s => s.Pokemon)).OfType<CardPresentation>().ToArray();
        var boardPick = new ChoicePresentation("board", ChoiceKindView.Instance, "Please choose a Pokémon to heal", 1, 1,
            [.. board.Select(c => new ChoiceOptionPresentation(c.InstanceId, c.Name, c.InstanceId) { Card = c })], [], null);
        Gallery("board-pick-360x640", boardPick, ChoiceLayout.Board, v =>
        {
            Require(v.GetVisualDescendants().OfType<CardTile>().Where(t => board.Any(c => c.InstanceId == t.Card.InstanceId)).All(t => t.RingVisible)
                && !v.GetVisualDescendants().OfType<CardTile>().Where(t => t.Card.InstanceId == english.Opponent.Active.Pokemon?.InstanceId).Any(t => t.RingVisible),
                "Only the eligible board cards should glow.");
            var pill = v.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "choice_banner");
            var stage = v.Stage!;
            foreach (var tile in v.GetVisualDescendants().OfType<CardTile>().Where(t => board.Any(c => c.InstanceId == t.Card.InstanceId)))
                Require(!Box(tile, v).Intersects(Box(pill, v)), "The banner covers an eligible card.");
        });
        Gallery("board-pick-es-150-360x640", boardPick with { Prompt = "Elige un Pokémon para curarlo" }, ChoiceLayout.Board, _ => { }, spanish: true, scale: 1.5);

        File.WriteAllText("artifacts/choice-evidence.json", JsonSerializer.Serialize(new
        {
            Scope = "Choice treatments on the table (plan step 7): boards C2, G1, G2, G3 and R",
            ListPickTraySlotsAndOk = true, EyeHidesAndRestoresWithDraft = true, RightPanelTextList = true, ParkedCardTargetsAndBanner = true,
            WaitingPillAfterDelayNoGlow = true, ConfirmNoYes = true, LiveYesNoScenario = true, HandPickSlotsAndGlow = true, BoardPickGlowAndBannerClear = true,
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Choice treatments: list pick (G3), eye button, text list, parked target (C2), waiting pill (R), confirm (G1), hand pick (G2) and board pick passed.");

        void Gallery(string name, ChoicePresentation pending, ChoiceLayout expected, Action<BattlefieldView> check, bool spanish = false, double scale = 1)
        {
            var model = (spanish ? scenes.Spanish : scenes.English) with { Decision = new DecisionPresentation(token, pending.Prompt!, [], null, pending) };
            var still = new BattlefieldView(scenes with { English = model, Spanish = model }, spanish, scale);
            var window = new Window { Width = 360, Height = 640, Content = still }; window.Show(); Pump(); Pump();
            Require(still.ChoiceShown == expected, name + " is drawn as " + still.ChoiceShown + ", not " + expected + ".");
            check(still);
            Pump();
            using (var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + "."))
                frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            window.Close(); Pump();
        }
        bool Admitted() => view.Presentation != null && session.CanAdmit(DisplayStamp.Of(view.Presentation));
        void Ready() => Until(Admitted);
        T? Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
        CardTile[] Candidates() => [.. view.GetVisualDescendants().OfType<CardTile>().Where(t => t.Name?.StartsWith("choice_candidate_", StringComparison.Ordinal) == true)];
        int Slots() => view.GetVisualDescendants().OfType<Border>().Count(b => b.Name?.StartsWith("choice_slot_", StringComparison.Ordinal) == true && b.Name != "choice_slot_card");
        Rect Box(Control control, Visual? relative = null) => new(control.TranslatePoint(default, relative ?? view)!.Value, control.Bounds.Size);
        void Save(string name)
        {
            Pump();
            using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
            frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        void Tap(Control control)
        {
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
            host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left); Pump();
        }
    }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate()) { Pump(); if (timer.ElapsedMilliseconds > 15000) throw new InvalidOperationException("Choice check timed out."); }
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
