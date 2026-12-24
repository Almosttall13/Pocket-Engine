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
/// the prepared choice fixture, the parked card with its targets, the Yes/No question and the board pick against the real engine with
/// their prepared fixtures, and the confirmation, hand pick and board pick also drawn read-only from a choice added to the prepared scene.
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
        // A candidate can also be dragged into the slot: carried over the slot it glows, let go there it is picked. Let go elsewhere
        // nothing is picked.
        var slotBox = Box(view.GetVisualDescendants().OfType<Border>().First(b => b.Name == "choice_slot_1"), host);
        Drag(candidates[1], new Point(slotBox.Center.X, slotBox.Bottom + 60));
        Pump(); Ready();
        Require(!session.Controller.Interaction.CanSubmit && !view.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "choice_slot_card"), "A candidate let go off the slots was picked.");
        Drag(candidates[1], slotBox.Center, "list-pick-drag-360x640");
        Until(() => Admitted() && session.Controller.Interaction.CanSubmit && view.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "choice_slot_card"));
        Require(Candidates()[1].RingVisible && ChoiceDraft.Of(view.Presentation!.Decision!.Choice!, session).IsSelected(choice.Options[1].Id), "Dragging a candidate into the slot did not pick it.");
        // Android Back while a candidate is carried, with no overlay open and no targeting (a pick starts none): the table takes it, the
        // carry is cancelled, and the choice and its draft stay. The platform would otherwise have left the app mid-drag.
        {
            var from = Candidates()[0].TranslatePoint(new Point(Candidates()[0].Bounds.Width / 2, Candidates()[0].Bounds.Height / 2), host)!.Value;
            host.MouseDown(from, MouseButton.Left); host.MouseMove(new Point(from.X, from.Y - 16)); Pump();
            Require(view.Dragging && !session.IsTargeting && view.Inspection == null, "The pick drag for the Back check did not start with nothing open.");
            var back = new global::Avalonia.Interactivity.RoutedEventArgs(TopLevel.BackRequestedEvent);
            host.RaiseEvent(back); Pump();
            Require(back.Handled && !view.Dragging, "Android Back while a candidate was carried was not taken by the table or did not cancel the carry.");
            host.MouseMove(slotBox.Center); host.MouseUp(slotBox.Center, MouseButton.Left); Pump(); Ready();
            Require(view.ChoiceShown == ChoiceLayout.List && ChoiceDraft.Of(view.Presentation!.Decision!.Choice!, session).IsSelected(choice.Options[1].Id)
                && !ChoiceDraft.Of(view.Presentation!.Decision!.Choice!, session).IsSelected(choice.Options[0].Id), "Android Back during a pick drag changed the choice or its draft.");
        }
        candidates = Candidates();
        // A tap on another candidate replaces a single pick.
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

        // The opening placement in a new match: the player chooses their own Active and Bench from the Basics the engine names. Tap
        // fills the Active, then the Bench; a drag onto a Bench slot puts the card there; Ready sends it once the engine accepts it.
        Complete(session.StartAsync("00-new-match")); Ready();
        var opening = view.Presentation!.Decision!.Opening ?? throw new InvalidOperationException("The new match does not start at the opening placement.");
        Require(view.OpeningShown && view.HandExpanded && Named<Border>("opening_tray") != null && Named<Border>("opening_slot_active") != null
            && view.GetVisualDescendants().OfType<Border>().Count(b => b.Name?.StartsWith("opening_slot_bench_", StringComparison.Ordinal) == true) == opening.BenchLimit,
            "The opening placement does not show an Active slot and one slot per Bench place.");
        Require(opening.Candidates.Length >= 3, "The new match deals fewer than three Basics to choose from.");
        Require(!Named<Button>("submit_opening")!.IsEnabled, "Ready is enabled before an Active is chosen.");
        CardTile HandTile(string id) => view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == id && t.Name != "parked_card");
        Require(opening.Candidates.All(c => HandTile(c.InstanceId).RingVisible), "The opening candidates do not glow in the hand.");
        Save("opening-360x640");
        // Not the first Basic in the hand: any candidate can be the Active.
        var chosenActive = opening.Candidates[1].InstanceId; var benched = opening.Candidates[0].InstanceId;
        HandTile(chosenActive).BringIntoView(); Pump();
        Tap(HandTile(chosenActive)); Until(() => Admitted() && session.OpeningDraft?.ActiveId == chosenActive && Named<Button>("submit_opening")?.IsEnabled == true);
        HandTile(benched).BringIntoView(); Pump();
        var benchSlot = Box(Named<Border>("opening_slot_bench_1")!, host);
        Drag(HandTile(benched), benchSlot.Center, "opening-drag-360x640");
        Until(() => Admitted() && session.OpeningDraft?.BenchIds.Contains(benched) == true);
        Require(session.OpeningDraft!.ActiveId == chosenActive, "Dragging to the Bench moved the Active.");
        Save("opening-placed-360x640");
        revision = view.Presentation!.Revision;
        Tap(Named<Button>("submit_opening")!);
        Until(() => view.Presentation!.Revision > revision && Admitted() && view.Presentation.Decision?.Opening == null);
        Require(!view.OpeningShown && view.Presentation!.Player.Active.Pokemon?.InstanceId == chosenActive
            && view.Presentation.Player.Bench.Any(s => s.Pokemon?.InstanceId == benched), "The chosen opening Active and Bench were not placed.");
        Save("opening-done-360x640");

        // The same surface in a live match started from two decks (no recording): the engine dealt, flipped the coin and now asks for the opening board.
        Complete(session.StartNewMatchAsync("pikachu-ex", "honey-gather")); Ready();
        var live = view.Presentation!;
        Require(live.Turn.Status == MatchStatusView.Setup && live.Decision?.Opening is { Candidates.Length: > 0 } && view.OpeningShown
            && live.Hand.Cards.Length == 5 && live.Table?.RulesetId == session.DefaultRulesetId,
            "A new match from decks does not start at the opening placement with a five-card hand.");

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

        // C2 in a real match: the prepared board pick stops where the engine asks Player 1 for one Pokémon in play (a select of
        // one-unit Pokémon candidates). Only those Pokémon glow, the banner leaves them clear and has no OK, and a tap on one that is
        // not the first candidate answers the engine at once with exactly that Pokémon.
        Complete(session.StartAsync("05-board-pick")); Ready();
        var boardChoice = view.Presentation!.Decision!.Choice ?? throw new InvalidOperationException("The board pick scenario has no choice.");
        Require(boardChoice.Kind == ChoiceKindView.Select && view.ChoiceShown == ChoiceLayout.Board,
            "The board pick scenario is not drawn on the board: " + boardChoice.Kind + " / " + view.ChoiceShown + ".");
        var eligible = boardChoice.Candidates.Select(c => c.Card?.InstanceId).OfType<string>().ToArray();
        Require(eligible.Length == boardChoice.Candidates.Length && eligible.Length >= 2, "The board pick does not offer two or more Pokémon in play.");
        var inPlay = new[] { view.Presentation.Player, view.Presentation.Opponent }
            .SelectMany(p => p.Bench.Select(b => b.Pokemon).Prepend(p.Active.Pokemon)).OfType<CardPresentation>().Select(c => c.InstanceId).ToArray();
        CardTile[] BoardTiles() => [.. view.GetVisualDescendants().OfType<CardTile>().Where(t => t.Name != "parked_card" && t.IsEffectivelyVisible && inPlay.Contains(t.Card.InstanceId))];
        Require(eligible.All(id => BoardTiles().Any(t => t.Card.InstanceId == id && t.RingVisible)), "A Pokémon the engine offers does not glow on the board.");
        Require(BoardTiles().Where(t => !eligible.Contains(t.Card.InstanceId)).All(t => !t.RingVisible), "A Pokémon the engine does not offer glows.");
        var boardBanner = Box(Named<Border>("choice_banner") ?? throw new InvalidOperationException("The board pick has no banner."));
        Require(BoardTiles().Where(t => eligible.Contains(t.Card.InstanceId)).All(t => !Box(t).Intersects(boardBanner)), "The banner covers an offered Pokémon.");
        Require(Named<Button>("submit_choice") == null, "A single board pick shows an OK button.");
        Save("board-pick-live-360x640");
        var pickedCandidate = boardChoice.Candidates[^1];
        revision = view.Presentation!.Revision;
        Tap(BoardTiles().First(t => t.Card.InstanceId == pickedCandidate.Card!.InstanceId));
        Until(() => view.Presentation!.Revision > revision && view.Presentation.Decision?.Choice?.ContextId != boardChoice.ContextId && Admitted());
        Require(view.ChoiceShown != ChoiceLayout.Board || view.Presentation!.Decision?.Choice?.ContextId != boardChoice.ContextId, "Tapping an offered Pokémon did not answer the board pick.");
        // What the engine received: the saved match holds Player 1's answer to that choice, and it names the tapped Pokémon alone.
        var submitted = Submitted(boardChoice.ContextId);
        Require(submitted.Length == 1, "The engine received " + submitted.Length + " answers to the board pick, not one.");
        var response = submitted[0].GetProperty("response");
        var picks = response.TryGetProperty("selected", out var selected)
            ? selected.EnumerateArray().Select(q => (q.GetProperty("id").GetString() ?? "", q.GetProperty("count").GetInt32())).ToArray()
            : response.GetProperty("instanceIds").EnumerateArray().Select(id => ("pokemon:" + id.GetString(), 1)).ToArray();
        Require(submitted[0].GetProperty("playerId").GetString() == "Player 1" && picks.SequenceEqual([(pickedCandidate.Id, 1)]),
            "The engine received " + string.Join(", ", picks) + " for the board pick, not " + pickedCandidate.Id + ".");

        // The other kinds of question the engine asks (Milestone 6 G0), each drawn, answered by hand and received by the engine in a
        // prepared match.
        // An attack to copy (Ditto) and a mode (Rotom Dex): one row of text per answer, one pick.
        foreach (var (scenario, kind) in new[] { ("06-attack-choice", ChoiceKindView.Attack), ("07-mode", ChoiceKindView.Mode) })
        {
            var asked = Asked(scenario, kind);
            Tap(Named<Button>("choice_option_" + (asked.Options.Length - 1))!);
            Answer(scenario, asked, r => r.GetProperty("instanceIds").EnumerateArray().Select(id => id.GetString()!), [asked.Options[^1].Id]);
        }
        // Energy to divide (Moltres ex): a tap on a Pokémon on the board gives it one more; the first gets one and the last the rest.
        var division = Asked("08-energy-division", ChoiceKindView.Distribute, ChoiceLayout.Board);
        CardTile Receiver(int index) => BoardTile(division.Candidates[index].Card!.InstanceId);
        CardTile BoardTile(string id) => view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == id && t.Name != "parked_card" && t.IsEffectivelyVisible);
        void Given(int count) => Until(() => Admitted() && ChoiceDraft.Of(view.Presentation!.Decision!.Choice!, session).Count == count);
        int Badges() => view.GetVisualDescendants().OfType<Border>().Count(b => b.Name == "choice_energy_count" && b.IsEffectivelyVisible);
        Require(division.Source is { Length: > 0 } && Named<TextBlock>("choice_source")?.Text == division.Source, "The division does not name the card that asks.");
        Require(division.Candidates.All(c => BoardTile(c.Card!.InstanceId).RingVisible), "A Pokémon that can get Energy does not glow.");
        Require(Named<Button>("choice_clear") == null, "Start over shows before anything is given.");
        Tap(Receiver(0)); Given(1); Pump();
        Require(Badges() == 1 && Named<Button>("choice_clear") != null, "The Pokémon does not show the Energy it was given, or there is no way to start again.");
        Tap(Named<Button>("choice_clear")!); Given(0); Pump();
        Require(Badges() == 0, "Starting again left Energy on a Pokémon.");
        Tap(Receiver(0));
        for (int given = 1; given < division.MaxCount; given++) { Given(given); Tap(Receiver(division.Candidates.Length - 1)); }
        Given(division.MaxCount); Pump();
        var controls = Box(Named<Border>("choice_banner")!).Union(Box(Named<StackPanel>("board_pick_controls")!));
        Require(division.Candidates.All(c => !Box(BoardTile(c.Card!.InstanceId)).Intersects(controls)), "The question or its buttons cover a Pokémon that can get Energy.");
        Answer("08-energy-division", division, r => r.GetProperty("allocations").EnumerateArray().Select(q => q.GetProperty("id").GetString() + " x" + q.GetProperty("count").GetInt32()).Order(StringComparer.Ordinal),
            [.. new[] { division.Candidates[0].Id + " x1", division.Candidates[^1].Id + " x" + (division.MaxCount - 1) }.Order(StringComparer.Ordinal)]);
        // Cards to put in order (Hiker): they are cards, and the order of the taps is the order the engine receives.
        var ordering = Asked("09-ordering", ChoiceKindView.Order);
        Require(Candidates().Length == ordering.Options.Length && ordering.Options.Length >= 3, "The cards to put in order are not all drawn as cards.");
        for (int put = 0; put < ordering.Options.Length; put++)
        {
            Until(() => Admitted() && ChoiceDraft.Of(view.Presentation!.Decision!.Choice!, session).Count == put);
            Tap(Candidates()[ordering.Options.Length - 1 - put]);
        }
        Answer("09-ordering", ordering, r => r.GetProperty("instanceIds").EnumerateArray().Select(id => id.GetString()!), [.. ordering.Options.Reverse().Select(o => o.Id)]);
        // An Ability that may flip a Trainer's coins again (Gholdengo's Luxury Coin, issue 115): nothing uses it for the player. The coins are
        // stated, its Pokémon glows, and the Ability is used from that card; the button under the question keeps the coins.
        ChoicePresentation Offered()
        {
            Complete(session.StartAsync("11-ability-coins")); Ready();
            var asked = view.Presentation!.Decision!.Choice ?? throw new InvalidOperationException("The Ability scenario has no choice.");
            Require(asked is { Kind: ChoiceKindView.Confirm, AbilityOffer.Coins.Length: > 0 } && view.ChoiceShown == ChoiceLayout.Ability, "The Ability is not offered on its card: " + view.ChoiceShown + ".");
            Require(Named<Button>("confirm_yes") == null && Named<Button>("confirm_no") != null, "The Ability is asked as Yes and No, or its coins cannot be kept.");
            return asked;
        }
        string[] Sent(ChoicePresentation asked) => [.. Submitted(asked.ContextId).SelectMany(a => a.GetProperty("response").GetProperty("instanceIds").EnumerateArray()).Select(id => id.GetString()!)];
        var reflip = Offered(); Pump();
        var holder = BoardTile(reflip.AbilityOffer!.CardId);
        var asking = Box(Named<Border>("choice_banner")!).Union(Box(Named<Button>("confirm_no")!));
        Require(holder.RingVisible && !Box(holder).Intersects(asking), "The Pokémon with the Ability does not glow, or the question covers it.");
        Require(view.GetVisualDescendants().OfType<CardTile>().Count(t => t.RingVisible) == 1, "Another card glows with it.");
        int headsUp = reflip.AbilityOffer.Coins.Count(c => c), tailsUp = reflip.AbilityOffer.Coins.Length - headsUp;
        Require(Named<TextBlock>("choice_count")?.Text == string.Format(System.Globalization.CultureInfo.InvariantCulture, SceneText.T(false, "moment-coins"), headsUp, tailsUp), "The question does not say how the coins came up.");
        Save("ability-coins-360x640");
        // Looking at the card and closing it answers nothing.
        Tap(holder); Until(() => view.Inspection != null); Pump();
        Require(view.Inspection!.ActionRows is [{ IsEnabled: true, Tag: CardActionRow { Kind: "ability" } luxury }] && luxury.Printed!.Id == reflip.AbilityOffer.RowId, "The card does not show the one Ability to use.");
        Save("ability-coins-card-360x640");
        host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Until(() => view.Inspection == null); Pump();
        Require(view.Presentation!.Decision?.Choice?.ContextId == reflip.ContextId && Submitted(reflip.ContextId).Length == 0, "Closing the card answered the question.");
        revision = view.Presentation!.Revision;
        Tap(BoardTile(reflip.AbilityOffer.CardId)); Until(() => view.Inspection != null); Pump();
        Tap(view.Inspection!.ActionRows[0]); Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(Sent(reflip) is ["yes"] && view.Inspection == null, "Using the Ability on its card did not flip again.");
        reflip = Offered(); revision = view.Presentation!.Revision;
        Tap(Named<Button>("confirm_no")!); Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(Sent(reflip) is ["no"], "Keeping the coins did not answer no.");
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
        // A full table: three Pokémon on each Bench.
        static PlayerBoardPresentation Crowd(PlayerBoardPresentation side) => side with { Bench = [.. side.Bench.Select((slot, i) => slot with { Pokemon = side.Active.Pokemon! with { InstanceId = side.Active.Pokemon.InstanceId + "-bench" + i } })] };
        static BattlefieldPresentation Full(BattlefieldPresentation basis) => LayoutGridChecks.Model(basis, 3, 5) is var table ? table with { Player = Crowd(table.Player), Opponent = Crowd(table.Opponent) } : basis;
        static CardPresentation[] InPlay(PlayerBoardPresentation side) => [.. side.Bench.Select(s => s.Pokemon).Prepend(side.Active.Pokemon).OfType<CardPresentation>()];
        BattlefieldPresentation full = Full(english), fullSpanish = Full(scenes.Spanish);
        CardPresentation[] own = InPlay(full.Player), everyone = [.. own, .. InPlay(full.Opponent)];
        // The longest question the released cards ask on the board is Professor Sada's, in Spanish.
        // A cost paid from the hand, Tools on two Pokémon, and Energy of several types on Pokémon of both players: cards and Pokémon, never rows of text.
        var handSelect = new ChoicePresentation("hand-select", ChoiceKindView.Select, "Choose any number of cards from your hand", 0, 2, [],
            [.. hand.Select(c => new ChoiceCandidatePresentation("card:" + c.InstanceId, c.Name, 1, c.InstanceId) { Card = c, IsCardSelection = true })], null) { Source = "Lisia" };
        Gallery("hand-select-360x640", handSelect, ChoiceLayout.Hand, v =>
        {
            Require(v.GetVisualDescendants().OfType<CardTile>().Where(t => hand.Any(c => c.InstanceId == t.Card.InstanceId)).All(t => t.RingVisible), "Hand cards a select offers do not glow.");
            Require(v.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "choice_clear"), "A hand pick that may be empty has no Select none.");
        });
        var toolPick = new ChoicePresentation("tools", ChoiceKindView.Select, "Choose 1 Tool", 1, 1, [],
            [.. own.Take(2).Select((c, i) => new ChoiceCandidatePresentation("tool:" + c.InstanceId + "/t" + i, stadium.Name, 1, null) { Card = stadium with { InstanceId = "tool:" + c.InstanceId + "/t" + i }, Place = c.Name })], null) { Source = "Guzma" };
        Gallery("tool-pick-360x640", toolPick, ChoiceLayout.List, v =>
        {
            Require(v.GetVisualDescendants().OfType<CardTile>().Count(t => t.Name?.StartsWith("choice_candidate_", StringComparison.Ordinal) == true) == 2, "Attached Tools are not drawn as cards.");
            Require(v.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "choice_place").Select(t => t.Text).SequenceEqual(own.Take(2).Select(c => c.Name)), "A Tool does not say which Pokémon it is on.");
        });
        ChoicePresentation Typed(string prompt, CardPresentation[] hosts) => new("typed", ChoiceKindView.Select, prompt, 2, 2, [],
            [.. hosts.SelectMany(c => new[] { EnergyType.Fire, EnergyType.Water, EnergyType.Lightning, EnergyType.Grass }.Select(type =>
                new ChoiceCandidatePresentation("energy:" + c.InstanceId + ":" + type, type.ToString(), 2, null) { Host = c, Energy = type }))], null) { Source = "Pikachu ex · Circle Circuit" };
        // The question lets a tap through to a card under it; its buttons do not.
        void CheckTypes(BattlefieldView v, CardPresentation[] hosts, bool clear = true)
        {
            var types = v.GetVisualDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("choice_type_", StringComparison.Ordinal) == true).ToArray();
            Require(types.Length == 4 && types.All(t => t.Bounds.Width >= 48 && t.Bounds.Height >= 48), "The types of Energy to choose from are missing or too small to tap.");
            var controls = Box(v.GetVisualDescendants().OfType<StackPanel>().Single(b => b.Name == "board_pick_controls"), v);
            var ask = Box(v.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "choice_banner"), v);
            Require(new Rect(v.Bounds.Size).Contains(ask.Union(controls)) && !ask.Intersects(controls), "The question and its buttons leave the screen or cover each other: " + ask + ", " + controls + ".");
            foreach (var tile in v.GetVisualDescendants().OfType<CardTile>().Where(t => hosts.Any(c => c.InstanceId == t.Card.InstanceId)))
                Require(!Box(tile, v).Intersects(controls) && !(clear && Box(tile, v).Intersects(ask)), "The question or its buttons cover " + tile.Card.InstanceId + ".");
        }
        Gallery("energy-types-360x640", Typed("Choose 2 Energy", own), ChoiceLayout.Board, v => CheckTypes(v, own), on: full);
        Gallery("energy-types-es-150-360x640", Typed("Elige 3 tipos distintos de Energía de tu pila de descartes de Energía y el Pokémon al que va cada una", own), ChoiceLayout.Board, v => CheckTypes(v, own), spanish: true, scale: 1.5, on: fullSpanish);
        Gallery("energy-types-both-360x640", Typed("Choose 2 Energy", everyone), ChoiceLayout.Board, v => CheckTypes(v, everyone, clear: false), on: full);
        Gallery("board-pick-es-150-360x640", boardPick with { Prompt = "Elige un Pokémon para curarlo" }, ChoiceLayout.Board, _ => { }, spanish: true, scale: 1.5);

        File.WriteAllText("artifacts/choice-evidence.json", JsonSerializer.Serialize(new
        {
            Scope = "Choice treatments on the table (plan step 7): boards C2, G1, G2, G3 and R",
            ListPickTraySlotsAndOk = true, EyeHidesAndRestoresWithDraft = true, RightPanelTextList = true, ParkedCardTargetsAndBanner = true,
            WaitingPillAfterDelayNoGlow = true, ConfirmNoYes = true, LiveYesNoScenario = true, LiveBoardPickAnswersEngine = true, LiveAttackModeDivisionAndOrderAnswerEngine = true, ListPickDragToSlot = true, OpeningPlacementChoosesAnyBasic = true, NewMatchFromDecksOpensPlacement = true, HandPickSlotsAndGlow = true, BoardPickGlowAndBannerClear = true,
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Choice treatments: list pick (G3) with drag to slot, opening placement, eye button, text list, parked target (C2), waiting pill (R), confirm (G1), hand pick (G2) and board pick, and an attack, a mode, an Energy division and an ordering, live against the engine, passed.");

        void Gallery(string name, ChoicePresentation pending, ChoiceLayout expected, Action<BattlefieldView> check, bool spanish = false, double scale = 1, BattlefieldPresentation? on = null)
        {
            var model = (on ?? (spanish ? scenes.Spanish : scenes.English)) with { Decision = new DecisionPresentation(token, pending.Prompt!, [], null, pending) };
            var still = new BattlefieldView(scenes with { English = model, Spanish = model }, spanish, scale);
            var window = new Window { Width = 360, Height = 640, Content = still }; window.Show(); Pump(); Pump();
            Require(still.ChoiceShown == expected, name + " is drawn as " + still.ChoiceShown + ", not " + expected + ".");
            Pump();
            using (var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + "."))
                frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            check(still); // after the picture, so a failure leaves it to look at
            window.Close(); Pump();
        }
        // The prepared match stops at a question of this kind, drawn in the list tray (or on the board) with OK off until it is answered.
        ChoicePresentation Asked(string scenario, ChoiceKindView kind, ChoiceLayout layout = ChoiceLayout.List)
        {
            Complete(session.StartAsync(scenario)); Ready();
            var asked = view.Presentation!.Decision!.Choice ?? throw new InvalidOperationException(scenario + " has no choice.");
            Require(asked.Kind == kind && view.ChoiceShown == layout && (layout == ChoiceLayout.List) == (Named<Border>("list_pick_tray") != null), scenario + " is drawn as " + asked.Kind + " / " + view.ChoiceShown + ".");
            Require(!Named<Button>("submit_choice")!.IsEnabled, scenario + ": OK is enabled before the question is answered.");
            Save(scenario + "-360x640");
            return asked;
        }
        void Answer(string scenario, ChoicePresentation asked, Func<JsonElement, IEnumerable<string>> read, string[] expected)
        {
            Until(() => Admitted() && session.Controller.Interaction.CanSubmit && Named<Button>("submit_choice")?.IsEnabled == true);
            Save(scenario + "-answered-360x640");
            long before = view.Presentation!.Revision;
            Tap(Named<Button>("submit_choice")!); Until(() => view.Presentation!.Revision > before && Admitted());
            var sent = Submitted(asked.ContextId);
            Require(sent.Length == 1, scenario + ": the engine received " + sent.Length + " answers, not one.");
            string[] received = [.. read(sent[0].GetProperty("response"))];
            Require(received.SequenceEqual(expected), scenario + ": the engine received " + string.Join(", ", received) + ", not " + string.Join(", ", expected) + ".");
        }
        // The view layer does not take engine types, so the saved recording is read as JSON: its actions are what the engine admitted.
        JsonElement[] Submitted(string contextId)
        {
            string saved = Path.GetFullPath("artifacts/choice-answered.pocketmatch");
            Complete(session.Controller.SaveAsync(saved));
            using var recording = JsonDocument.Parse(PocketEngine.App.LocalMatchFile.ReadAsync(saved).GetAwaiter().GetResult().RecordingJson);
            return [.. recording.RootElement.GetProperty("actions").EnumerateArray()
                .Where(a => a.GetProperty("type").GetString() == "submitChoice" && a.GetProperty("response").GetProperty("contextId").GetString() == contextId)
                .Select(a => a.Clone())];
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
        void Drag(Control control, Point to, string? capture = null)
        {
            var from = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
            host.MouseDown(from, MouseButton.Left); host.MouseMove(new Point(from.X, from.Y - 16)); Pump();
            Require(view.Dragging, "Pressing and moving a candidate did not pick it up.");
            host.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2)); host.MouseMove(to); Pump();
            if (capture != null) Save(capture);
            host.MouseUp(to, MouseButton.Left); Pump();
            Require(!view.Dragging, "Letting go did not end the drag.");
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
