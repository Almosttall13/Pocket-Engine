using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Hits, Knockouts and coin flips show on the cards themselves (live, real engine): live deck matches are played, you attacking whenever the engine offers it and the
/// AI answering, until the table has shown a hit with the HP it went from and to, a Knockout (the card where it was, stamped KO, with where its cards went) and coins
/// on the card that flipped them. Each is checked against the publication's moments and captured in English at 1x and Spanish at 1.5x. A moment shows once:
/// drawing the same publication again does not bring it back.
/// </summary>
public static class MomentChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        var seen = Play(scenes, false, 1, "moments-en");
        Play(scenes, true, 1.5, "moments-es-150");
        File.WriteAllText("artifacts/moments-evidence.json", JsonSerializer.Serialize(new { HitWithHp = true, Knockout = true, Coins = true, ShownOnce = true, Seen = seen },
            new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Moments: hits with their HP, a Knockout where the card was with its destination, and coins on the card that flipped them show on the table (EN 1x, ES 1.5x).");
    }

    /// <summary>The process's host with moments held for 6 s while the check looks; real play uses the default.</summary>
    private static readonly ClientHost Held = new(ClientHost.Process.Artwork, ClientHost.Process.Clock)
        { MotionPace = 0, Feedback = FeedbackTimings.Default with { Moment = TimeSpan.FromSeconds(6) } };

    private static List<string> Play(PreparedScenes scenes, bool spanish, double scale, string capture)
    {
        long seed = 1200;
        var session = new ClientSession(scenes.Catalog!, nextSeed: () => ++seed);
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session, host: Held);
        var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();
        Until(() => view.Stage != null);
        session.Controller.AiPacing = TimeSpan.Zero;
        var wanted = new HashSet<CardMomentKind> { CardMomentKind.Hit, CardMomentKind.Knockout, CardMomentKind.Coins };
        var log = new List<string>();
        // Moments seen, by event sequence, with the publication they were first drawn in; and how many were checked on a later one.
        var firstSeen = new Dictionary<int, DisplayStamp>();
        int carried = 0;
        // Decks whose attacks flip coins and hit hard enough to Knock Out within a few turns.
        var playable = session.Decks.Where(d => d.IsPlayableUnder(session.DefaultRulesetId)).Select(d => d.Id).ToArray();
        (string Player, string Opponent)[] pairs = [.. new[] { ("pikachu-ex", "gengar-umbreon"), ("lycanroc-ex", "pikachu-ex"), ("charizard-fuecoco-ex", "blastoise-lapras"), ("gengar-umbreon", "honey-gather") }
            .Where(p => playable.Contains(p.Item1) && playable.Contains(p.Item2))];
        for (int match = 0; match < 12 && wanted.Count > 0; match++)
        {
            var (player, opponent) = pairs[match % pairs.Length];
            Complete(session.StartNewMatchAsync(player, opponent));
            Until(() => view.Presentation is { Decision.Opening: not null } && Admitted());
            var opening = view.Presentation!.Decision!.Opening!;
            var basics = opening.Candidates.Select(c => c.InstanceId).ToList();
            Complete(session.EditOpeningAsync(DisplayStamp.Of(view.Presentation), new PlaceOpeningIntent(basics[0], [.. basics.Skip(1).Take(opening.BenchLimit)])));
            Until(Admitted);
            Complete(session.SubmitOpeningAsync(DisplayStamp.Of(view.Presentation!)));
            for (int step = 0; step < 300 && wanted.Count > 0; step++)
            {
                Until(() => Admitted() || view.Presentation?.Result != null);
                Look();
                var model = view.Presentation!;
                if (model.Result != null) break;
                if (model.Decision?.Choice is { } choice)
                {
                    var answer = choice.Kind switch
                    {
                        ChoiceKindView.EnergyType => ChoiceAnswer.ForEnergyType(choice.ContextId, choice.Options[0].Id),
                        ChoiceKindView.Select => ChoiceAnswer.ForSelected(choice.ContextId, choice.Candidates.Take(Math.Max(1, choice.MinCount)).Select(c => new ChoiceQuantity(c.Id))),
                        _ => ChoiceAnswer.ForInstances(choice.ContextId, choice.Options.Take(Math.Max(1, choice.MinCount)).Select(o => o.Id)),
                    };
                    Complete(session.EditChoiceAsync(DisplayStamp.Of(model), answer)); Until(() => Admitted() || view.Presentation?.Result != null);
                    if (!session.Controller.Interaction.CanSubmit) break; // a choice this simple driver cannot answer: next match
                    Complete(session.SubmitChoiceAsync(DisplayStamp.Of(view.Presentation!)));
                    continue;
                }
                var actions = model.Decision?.Actions ?? [];
                var next = actions.FirstOrDefault(a => a.Role == ActionRole.Attack)
                    ?? actions.FirstOrDefault(a => a.Role == ActionRole.AttachEnergy && a.TargetCardId == model.Player.Active.Pokemon?.InstanceId)
                    ?? actions.FirstOrDefault(a => a.Role == ActionRole.Evolve)
                    ?? actions.FirstOrDefault(a => a.Role == ActionRole.Bench)
                    ?? actions.FirstOrDefault(a => a.Role == ActionRole.EndTurn);
                if (next == null) break;
                Complete(session.SubmitAsync(DisplayStamp.Of(model), next.Id));
            }
            Console.WriteLine($"Moments match {match} ({player} v {opponent}): turn {view.Presentation?.Turn.Number}, result {view.Presentation?.Result?.WinnerId ?? "-"}, still wanted: {string.Join(", ", wanted)}");
        }
        Require(wanted.Count == 0, "Twelve matches never showed: " + string.Join(", ", wanted) + ".");
        Require(carried > 0, "No moment was still on screen when a later publication was drawn, so none was checked for staying on its slot.");
        Console.WriteLine($"Moments on later publications: {carried} checks of a moment still laid out over its slot after another publication was drawn.");

        // Drawn again (a language switch redraws the table), the moments still on screen stay and nothing shows twice.
        int before = view.MomentsShown.Count;
        view.SetLanguage(!spanish); Pump(); view.SetLanguage(spanish); Pump();
        Require(view.MomentsShown.Count == before && view.MomentsShown.Select(m => m.Moment.EventSequence).Distinct().Count() == before, "Redrawing the table showed a moment twice or lost one.");
        host.Close(); Pump();
        Complete(session.CloseAsync());
        return log;

        void Look()
        {
            Pump();
            // A moment drawn in an earlier publication stays over its slot when another publication is drawn: the overlay is laid out
            // exactly where the slot is, and a hit's slot is where its card is now.
            var stamp = DisplayStamp.Of(view.Presentation!);
            var placements = view.Stage!.LayoutSnapshot;
            foreach (var (moment, slot) in view.MomentsShown)
            {
                if (!firstSeen.TryAdd(moment.EventSequence, stamp) && firstSeen[moment.EventSequence] != stamp)
                {
                    var slotBounds = placements.FirstOrDefault(p => p.Id == slot)?.Bounds;
                    Require(slotBounds is { } bounds && placements.Any(p => p.Id.StartsWith("moment:", StringComparison.Ordinal)
                        && Math.Abs(p.Bounds.X - bounds.X) < .5 && Math.Abs(p.Bounds.Y - bounds.Y) < .5 && Math.Abs(p.Bounds.Width - bounds.Width) < .5),
                        $"A {moment.Kind} moment from an earlier publication is no longer laid out over its slot {slot}.");
                    if (moment.Kind == CardMomentKind.Hit && moment.InstanceId is { } id && view.Stage.SlotOf(id) is { } now)
                        Require(now == slot, $"A hit moment is on {slot} while its card is on {now}.");
                    carried++;
                }
            }
            foreach (var (moment, slot) in view.MomentsShown.ToList())
            {
                if (!wanted.Contains(moment.Kind)) continue;
                var overlays = view.Stage!.GetVisualDescendants().OfType<Grid>().Where(g => g.Name == "card_moment").ToList();
                Require(overlays.Count > 0, "A moment is listed but nothing is drawn.");
                var model = view.Presentation!;
                string Text(string name) => string.Join(" ", overlays.SelectMany(o => o.GetVisualDescendants()).OfType<Border>().Where(b => b.Name == name)
                    .Select(b => (b.Child as TextBlock)?.Text));
                switch (moment.Kind)
                {
                    case CardMomentKind.Hit:
                        Require(moment.HpBefore is int hpBefore && moment.HpAfter is int hpAfter && hpBefore - hpAfter <= moment.Amount && hpAfter >= 0, "A hit has no HP before and after.");
                        Require(Text("moment_hit").StartsWith("−", StringComparison.Ordinal) && Text("moment_hp").Contains("→", StringComparison.Ordinal),
                            "The hit on the card does not show its damage and HP.");
                        break;
                    case CardMomentKind.Knockout:
                        Require(moment.Card != null && moment.Destination != null, "A Knockout lacks its card or destination.");
                        Require(slot == BattlefieldStage.SlotId(moment.PlayerId, moment.BenchNumber), "The Knockout is not shown where the Pokemon was.");
                        Require(view.Stage!.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "knockout_card") && Text("moment_ko").Length > 0
                            && Text("moment_destination").Length > 0, "The Knocked Out card, its KO stamp or its destination is not drawn.");
                        Require(!model.Player.Discard.IsEmpty || !model.Opponent.Discard.IsEmpty, "The Knocked Out card did not reach a discard pile.");
                        break;
                    case CardMomentKind.Coins:
                        int heads = view.Stage!.GetVisualDescendants().OfType<Grid>().Count(g => g.Name == "coin_heads");
                        int tails = view.Stage!.GetVisualDescendants().OfType<Grid>().Count(g => g.Name == "coin_tails");
                        Require(heads + tails >= moment.Coins.Length && moment.Coins.Length > 0, "The coins flipped are not all drawn.");
                        Require(moment.InstanceId == null || view.Stage!.SlotOf(moment.InstanceId) is not { } source || source == slot, "The coins are not on the card that flipped them.");
                        break;
                }
                wanted.Remove(moment.Kind);
                // The capture waits for the moment to finish popping in and for the reveal and first-turn banners to go.
                for (int i = 0; i < 40 && (i < 3 || view.RevealBannerShown || view.FirstTurnBannerShown); i++) Wait(100);
                log.Add(moment.Kind + " on " + slot + (moment.Kind == CardMomentKind.Hit ? $": -{moment.Amount}, {moment.HpBefore} -> {moment.HpAfter}" : ""));
                Pump();
                using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No moment capture.");
                frame.Save("artifacts/" + capture + "-" + moment.Kind.ToString().ToLowerInvariant() + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }
        bool Admitted() => !session.Busy && view.Presentation is { } p && (p.Decision == null || session.CanAdmit(DisplayStamp.Of(p)));
    }

    private static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, ms, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame); Pump();
    }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        do { Pump(); if (clock.ElapsedMilliseconds > 20000) throw new InvalidOperationException("Timed out waiting for the live client."); } while (!condition());
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
