using Avalonia.VisualTree;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

public static class PlayableChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        var clock = new ManualClock();
        var session = new ClientSession(scenes.Catalog!, clock);
        var view = new BattlefieldView(scenes, liveFactory: _ => session);
        var window = new Window { Width = 360, Height = 640, Content = view };
        window.Show(); Pump();
        Complete(session.StartAsync("01-card-energy")); Ready();
        var displayed = DisplayStamp.Of(view.Presentation!);
        clock.Advance(3000);
        Require(!session.CheckWatchdog(), "Watchdog fired for an acknowledged publication.");
        session.Peek(true); session.Peek(false);
        clock.Advance(2999);
        Require(!session.CheckWatchdog(), "Watchdog fired before its monotonic deadline.");
        clock.Advance(1);
        Require(session.CheckWatchdog() && !session.CanAdmit(displayed), "Watchdog bypassed the displayed-publication gate.");
        Ready();
        var first = view.Presentation!;
        Require(!first.IsReadOnly && first.Player.EnergyZone.Preview != null && first.Opponent.EnergyZone.Preview != null, "Live scene lost public previews.");
        string unchanged = JsonSerializer.Serialize(first);
        Complete(session.SelectEnergyAsync(DisplayStamp.Of(first))); Ready();
        // Eligible recipients show the stronger glow ring; nothing else on the board does.
        var ringed = view.GetVisualDescendants().OfType<CardTile>().Where(t => t.RingVisible && t.Face.TierName == "board").Select(t => t.Card.InstanceId).ToHashSet();
        Require(ringed.Count > 0 && ringed.All(id => !session.Targets(id, false).IsEmpty), "Energy targets do not show the glow ring, or a non-target does.");
        Capture("playable-energy-targets");
        Complete(session.CancelTargetAsync()); Ready();
        Require(!view.GetVisualDescendants().OfType<CardTile>().Any(t => t.RingVisible && t.Face.TierName == "board"), "The glow ring stayed after the Energy draft was cancelled.");
        Require(unchanged == JsonSerializer.Serialize(view.Presentation), "Selecting/cancelling mutated the public match.");
        var attach = view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.AttachEnergy);
        var stamp = DisplayStamp.Of(view.Presentation);
        var apply = session.SubmitAsync(stamp, attach.Id);
        var duplicate = session.SubmitAsync(stamp, attach.Id);
        Complete(Task.WhenAll(apply, duplicate)); Ready();
        Require(apply.Result && !duplicate.Result, "Double submit was not discarded.");
        unchanged = JsonSerializer.Serialize(view.Presentation);
        Complete(session.SubmitAsync(stamp, attach.Id));
        Require(unchanged == JsonSerializer.Serialize(view.Presentation), "Stale displayed action mutated state.");
        var end = view.Presentation!.Decision!.Actions.Single(a => a.Role == ActionRole.EndTurn);
        int turn = view.Presentation.Turn.Number;
        Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), end.Id)); Ready();
        Require(view.Presentation!.Turn.Number > turn || view.Presentation.Result != null, "End Turn/opponent response did not advance the real match.");
        Capture("playable-after-opponent");

        bool continuousChoice = false;
        var trainerCards = first.Decision!.Actions.Where(a => a.Role == ActionRole.PlayTrainer && a.HandCardId != null).Select(a => a.HandCardId!).Distinct().ToArray();
        foreach (string trainer in trainerCards)
        {
            Complete(session.StartAsync("01-card-energy")); Ready();
            var bench = view.Presentation!.Decision!.Actions.FirstOrDefault(a => a.Role == ActionRole.Bench);
            if (bench != null) { Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), bench.Id)); Ready(); }
            var energy = view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.AttachEnergy);
            Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), energy.Id)); Ready();
            var play = view.Presentation!.Decision!.Actions.FirstOrDefault(a => a.Role == ActionRole.PlayTrainer && a.HandCardId == trainer);
            if (play == null) continue;
            Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), play.Id)); Ready();
            bool sawChoice = false;
            for (int step = 0; step < 8 && view.Presentation!.Decision?.Choice is { } pending; step++)
            {
                sawChoice = true;
                var chosen = pending.Options.Take(Math.Max(1, pending.MinCount)).Select(o => o.Id);
                ChoiceAnswer response = pending.Kind == ChoiceKindView.EnergyType ? ChoiceAnswer.ForEnergyType(pending.ContextId, pending.Options[0].Id)
                    : pending.Kind == ChoiceKindView.Select ? ChoiceAnswer.ForSelected(pending.ContextId, pending.Candidates.Take(Math.Max(1, pending.MinCount)).Select(c => new ChoiceQuantity(c.Id)))
                    : ChoiceAnswer.ForInstances(pending.ContextId, chosen);
                Complete(session.EditChoiceAsync(DisplayStamp.Of(view.Presentation), response)); Ready();
                if (!session.Controller.Interaction.CanSubmit) break;
                Complete(session.SubmitChoiceAsync(DisplayStamp.Of(view.Presentation))); Ready();
            }
            if (!sawChoice || view.Presentation!.Decision?.Choice != null) continue;
            var finish = view.Presentation.Decision!.Actions.Single(a => a.Role == ActionRole.EndTurn);
            turn = view.Presentation.Turn.Number;
            Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), finish.Id)); Ready();
            continuousChoice = view.Presentation!.Turn.Number > turn || view.Presentation.Result != null;
            if (continuousChoice) { Capture("playable-continuous-turn"); break; }
        }
        Require(continuousChoice, "Default prepared turn did not support a continuous target/action/choice/End Turn/opponent flow.");

        Complete(session.StartAsync("03-choice")); Ready();
        var decision = view.Presentation!.Decision!;
        var choice = decision.Choice ?? throw new InvalidOperationException("Choice scenario has no choice.");
        Require(choice.Options.All(o => o.Card != null), "Disclosed list-choice cards have no inspection projection.");
        Console.WriteLine($"Prepared choice: {choice.Kind}, {choice.MinCount}..{choice.MaxCount}, {choice.Options.Length} options");
        var answer = ChoiceAnswer.ForInstances(choice.ContextId, choice.Options.Take(Math.Max(1, choice.MinCount)).Select(o => o.Id));
        Complete(session.EditChoiceAsync(DisplayStamp.Of(view.Presentation), answer)); Ready();
        Require(session.Controller.Interaction.CanSubmit, "Engine did not validate representative list choice: " + session.ValidationText);
        view.Inspect(choice.Options.Select(o => o.Card).FirstOrDefault(c => c != null) ?? view.Presentation.Hand.Cards[0]);
        Pump(); view.CloseOverlay(); Pump();
        Require(session.Controller.Interaction.Draft is AnswerChoiceIntent draft && draft.Response.ContextId == choice.ContextId, "Inspection reset same-token choice draft.");
        Capture("playable-choice");
        window.RequestedThemeVariant = global::Avalonia.Styling.ThemeVariant.Dark;
        Capture("playable-choice-dark");
        window.RequestedThemeVariant = global::Avalonia.Styling.ThemeVariant.Default;
        Complete(session.SubmitChoiceAsync(DisplayStamp.Of(view.Presentation))); Ready();
        Require(view.Presentation!.Token != decision.Token, "Choice did not reach the engine.");

        Complete(session.StartAsync("02-attack")); Ready();
        var attack = view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.Attack);
        Require(attack.DisplayRowId != null, "Attack lost its typed printed-row binding.");
        // Opponent pacing (Moto G: the attack, the whole opponent turn and a KO ran in under 3 s): the player's own attack is shown first,
        // then each opponent move stays on screen at least the pacing before the next.
        var pacing = TimeSpan.FromMilliseconds(300);
        session.Controller.AiPacing = pacing;
        var published = new List<long>();
        void Published() => published.Add(Stopwatch.GetTimestamp());
        session.Controller.ViewChanged += Published;
        int turnBefore = view.Presentation.Turn.Number;
        Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), attack.Id)); Ready();
        session.Controller.ViewChanged -= Published;
        session.Controller.AiPacing = TimeSpan.Zero;
        Require(view.Presentation!.Turn.Number > turnBefore || view.Presentation.Result != null, "The attack did not hand the turn to the opponent.");
        var gaps = published.Zip(published.Skip(1), (x, y) => Stopwatch.GetElapsedTime(x, y)).ToArray();
        // Some publications are bookkeeping (a refreshed decision); at least two paced steps must show, each held for the pacing.
        int paced = gaps.Count(g => g >= pacing - TimeSpan.FromMilliseconds(15));
        Require(published.Count >= 3 && paced >= 2, $"Opponent moves were not paced: {published.Count} publications, gaps {string.Join(", ", gaps.Select(g => g.TotalMilliseconds.ToString("0")))} ms.");
        Console.WriteLine($"Opponent pacing: {published.Count} publications after the attack, {paced} held for at least {pacing.TotalMilliseconds:0} ms.");
        Capture("playable-attack");
        // The Battle Log lists the whole match, not the last 8 events (Moto G: the attack had already dropped out), and opens at the newest.
        var history = view.Presentation!.Events.History;
        Require(history.Length > 8, "The attack scenario should log more than 8 events: " + history.Length + ".");
        view.Stage!.MenuButton!.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
        var logItem = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "menu_battle-log");
        logItem.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); Pump();
        var log = view.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "battle_log");
        var logged = log.Children.OfType<TextBlock>().Where(t => t.Name == "battle_log_line").Select(t => t.Text).ToArray();
        Require(logged.SequenceEqual(history), $"The Battle Log shows {logged.Length} of {history.Length} events.");
        var logScroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "drawer_scroll");
        Require(logScroll.Offset.Y + logScroll.Viewport.Height >= logScroll.Extent.Height - 1, "The Battle Log did not open at its newest line.");
        Capture("playable-battle-log");
        view.CloseOverlay(); Pump();
        Complete(session.CloseAsync()); window.Close(); Pump();
        Complete(session.Controller.DrainShutdownAsync());
        Require(view.Artwork.Metrics.OwnedBytes == 0 && view.Artwork.Metrics.ReservedBytes == 0, "Live view teardown retained artwork.");
        File.WriteAllText("artifacts/playable-evidence.json", JsonSerializer.Serialize(new
        {
            RealEngine = true, EnergyAttachment = true, EndTurnAndHeuristicResponse = true, RepresentativeListChoice = true, Attack = true, OpponentMovesPaced = true, WholeBattleLog = true,
            DuplicateAndStaleDiscard = true, SelectionCancellationNoMutation = true, SameTokenDraftSurvivesInspection = true, TeardownZero = true,
            ContinuousPreparedTurnWithChoice = continuousChoice,
            WatchdogDeadlineAndGatedRecovery = true,
            Scope = "Initial A4 command flow; full gesture/lifecycle/pressure and performance acceptance still separate",
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Real-engine attachment, End Turn/Heuristic response, list choice, attack, duplicate/stale rejection and live teardown passed.");

        void Ready()
        {
            PumpUntil(() => !session.Busy && view.Presentation != null && (view.Presentation.Decision == null || session.CanAdmit(DisplayStamp.Of(view.Presentation))), 15000);
        }
        void Capture(string id)
        {
            Pump(); using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No playable capture.");
            frame.Save("artifacts/" + id + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
    }
    private static void Complete(Task task) { PumpUntil(() => task.IsCompleted, 20000); task.GetAwaiter().GetResult(); }
    private static void PumpUntil(Func<bool> condition, int timeout)
    {
        var clock = Stopwatch.StartNew();
        do { Pump(); if (clock.ElapsedMilliseconds > timeout) throw new InvalidOperationException("Timed out waiting for the live client."); } while (!condition());
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(20); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private sealed class ManualClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _timestamp;
        public void Advance(long milliseconds) => _timestamp += milliseconds;
    }
}
