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
/// Milestone 4 B0: the scripted headless scenario. A seeded match is dealt and played through the table (the opening placement, then
/// three of your turns with an Energy attachment and an attack where the engine offers them, each followed by the opponent's paced
/// turn), the prepared list choice is edited and answered, and the match is conceded to its result. Each step records the scene work it
/// caused (publications, full builds, tiles and controls created, layout passes, visual-tree walks, allocated bytes) and the image
/// ledger after it, into artifacts/perf-scenario.json. The counts are compared with clients/perf-budget.json: a count above its budget
/// fails the run. Milliseconds and bytes are recorded, never gated.
/// </summary>
public static class PerfScenarioChecks
{
    private const long Seed = 4100;
    private static readonly TimeSpan Pacing = TimeSpan.FromMilliseconds(300);

    public static void Run(PreparedScenes scenes, string? budgetPath = null)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        string prefs = Path.Combine(Path.GetTempPath(), "pocket-perf-" + Guid.NewGuid().ToString("N"));
        string? previousPrefs = NewMatchPreferences.Folder;
        NewMatchPreferences.Folder = prefs;
        bool counted = ClientPerf.CountControls;
        ClientPerf.CountControls = true;
        // Start from no bakes and no decoded parts, so the ledger shows what this match alone holds.
        PrintedCards.Clear(); CardParts.Default.ReleasePixels(); PrintedCards.ResetPeak(); CardParts.Default.ResetPeak(); ResourceManager.Ledger.ResetPeaks();
        var steps = new List<Step>();
        ResourceLedgerSnapshot teardown = null!;
        long seed = Seed;
        var session = new ClientSession(scenes.Catalog!, nextSeed: () => seed++) { AiPacing = Pacing };
        var view = new BattlefieldView(scenes, spanish: false, 1, liveFactory: _ => session);
        var host = new Window { Width = 360, Height = 640, Content = view };
        try
        {
            host.Show(); Settle();
            Until(() => view.Stage?.EndTurnButton is { IsEnabled: true });
            Measure("start-screen", () => { });

            // Deal: until the coin lets you go first, so your three turns are the same every run.
            Measure("deal", () =>
            {
                for (int deal = 0; ; deal++)
                {
                    Complete(session.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4"));
                    Until(() => view.Presentation is { Decision.Opening: not null } && Admitted() && view.OpeningShown);
                    if (view.Presentation!.Turn.FirstPlayerId == view.Presentation.ViewerId) return;
                    Require(deal < 16, "Sixteen deals never let you go first.");
                }
            });

            // Frame sampling on, as the phone workload turns it on here: the table reports where its opening candidates and Ready are, and
            // the placement taps exactly there, so the coordinates the phone script uses are checked too.
            ClientPerf.FramesEnabled = true;
            var targets = ClientPerf.LastTargets ?? throw new InvalidOperationException("Turning frame sampling on reported no tap targets.");
            Require(targets.OpeningCandidates.Count > 0 && targets.Ready != null && targets.EndTurn != null, "The opening tap targets are incomplete.");
            Measure("opening-placement", () =>
            {
                var (x, y) = targets.OpeningCandidates[0];
                host.MouseDown(new Point(x, y), MouseButton.Left); host.MouseUp(new Point(x, y), MouseButton.Left); Pump();
                Until(() => Admitted() && session.OpeningDraft?.ActiveId != null && Named<Button>("submit_opening")?.IsEnabled == true);
                var (rx, ry) = targets.Ready!.Value;
                host.MouseDown(new Point(rx, ry), MouseButton.Left); host.MouseUp(new Point(rx, ry), MouseButton.Left); Pump();
                Until(() => view.Presentation!.Turn.Status != MatchStatusView.Setup && YourDecision());
                // Once play is laid out the table reports its targets again: no Ready, and End Turn where it now is (lower than under the
                // opening tray), so the phone script's End Turn tap lands.
                Until(() => ClientPerf.LastTargets is { Ready: null, EndTurn: not null });
                var endTurn = view.Stage!.EndTurnButton;
                var center = endTurn.TranslatePoint(new Point(endTurn.Bounds.Width / 2, endTurn.Bounds.Height / 2), host)!.Value;
                Require(ClientPerf.LastTargets!.Value.EndTurn == ((int)Math.Round(center.X), (int)Math.Round(center.Y)),
                    "The End Turn target reported after the opening placement is not where End Turn is: " + ClientPerf.LastTargets.Value.EndTurn + " vs " + center + ".");
            });

            int attachments = 0, attacks = 0;
            for (int turn = 1; turn <= 3 && view.Presentation?.Result == null; turn++)
            {
                if (Offered(ActionRole.AttachEnergy) is { } attach)
                {
                    Measure($"turn-{turn}-energy", () => Submit(attach));
                    attachments++;
                }
                if (Offered(ActionRole.Attack) is { } attack)
                {
                    // The attack ends your turn; the opponent's whole paced turn follows in the same step.
                    Measure($"turn-{turn}-attack-and-opponent", () => Submit(attack, untilYourTurn: true));
                    attacks++;
                }
                else Measure($"turn-{turn}-end-and-opponent", () =>
                {
                    long revision = view.Presentation!.Revision;
                    Tap(view.Stage!.EndTurnButton);
                    Until(() => view.Presentation!.Revision > revision && (view.Presentation.Result != null || YourDecision()), 60000);
                });
            }
            Require(attachments >= 1 && attacks >= 1, $"The seeded match gave {attachments} Energy attachments and {attacks} attacks in three turns; the scenario needs at least one of each.");

            // The prepared deck search: a new match scope, one pick edited twice, then answered.
            Measure("list-choice-open", () => { Complete(session.StartAsync("03-choice")); Until(() => view.ChoiceShown == ChoiceLayout.List && Admitted()); });
            var choice = view.Presentation!.Decision!.Choice!;
            Measure("list-choice-edit", () =>
            {
                foreach (var option in choice.Options.Take(2))
                {
                    Complete(session.EditChoiceAsync(DisplayStamp.Of(view.Presentation!), ChoiceAnswer.ForInstances(choice.ContextId, [option.Id])));
                    Until(() => Admitted() && session.Controller.Interaction.CanSubmit);
                }
            });
            Measure("list-choice-submit", () =>
            {
                long revision = view.Presentation!.Revision;
                Complete(session.SubmitChoiceAsync(DisplayStamp.Of(view.Presentation)));
                Until(() => view.Presentation!.Revision > revision && Admitted() && view.ChoiceShown == null);
            });

            Measure("concede-to-result", () =>
            {
                Complete(session.ConcedeAsync());
                Until(() => view.Presentation?.Result != null && Named<Border>("result_banner") != null);
            });
        }
        finally
        {
            ClientPerf.FramesEnabled = false;
            host.Close(); Settle();
            var close = session.CloseAsync(); Until(() => close.IsCompleted);
            ClientPerf.CountControls = counted;
            // B5: once the table is gone and the idle memory let go, every owner of the process ledger holds nothing.
            ResourceManager.ReleaseIdle();
            Until(() => { Settle(); ResourceManager.ReleaseIdle(); return ResourceManager.Snapshot().HeldBytes == 0; });
            teardown = ResourceManager.Snapshot();
            NewMatchPreferences.Folder = previousPrefs; try { Directory.Delete(prefs, true); } catch (IOException) { }
        }

        Require(teardown.Owners.All(o => o.HeldBytes == 0) && teardown.Underflows == 0, "Teardown left bytes in the ledger.");
        Require(ClientPerf.FrameReports > 0, "Frame sampling during the match reported no frame intervals.");
        var totals = steps.Select(s => s.Work).Aggregate((a, b) => Sum(a, b));
        var match = steps.Where(s => s.Name != "start-screen").ToArray();
        long publications = match.Sum(s => s.Work.Publications);
        var ledger = teardown;
        var report = new
        {
            Scenario = "M4-B0 scripted match: pikachu-ex vs honey-gather, pocket-v4, seed " + Seed + ", you first, 360x640 at text scale 1, opponent pacing " + Pacing.TotalMilliseconds + " ms; then the prepared 03-choice deck search; then Concede",
            Gated = GatedNames,
            Notes = new[]
            {
                "Counts are scene work on the UI thread: publications are new display stamps built; full builds draw the table from scratch (from Milestone 4 B4 only for another match, a language or a text-size change); updates draw a render in place (a publication in the same match, or a same-stamp interaction, busy or choice-edit change).",
                "ControlsCreated counts every control loaded into the table: the whole scene for a full build, only what an update drew new (Milestone 4 B4).",
                "AllocatedBytes are GC.GetAllocatedBytesForCurrentThread inside Build and AcknowledgeLayout; ThreadAllocatedBytes is the whole UI thread during the step, the check harness included.",
                "Ledger bytes are decoded pixels (width x height x 4) at 360x640 render scale 1; a phone at render scale 2 holds about four times the bake and art bytes.",
            },
            Steps = steps,
            Totals = totals,
            PerPublication = publications == 0 ? null : new
            {
                Publications = publications,
                FullBuilds = Ratio(match.Sum(s => s.Work.FullBuilds), publications),
                Updates = Ratio(match.Sum(s => s.Work.Updates), publications),
                TilesCreated = Ratio(match.Sum(s => s.Work.TilesCreated), publications),
                ControlsCreated = Ratio(match.Sum(s => s.Work.ControlsCreated), publications),
                LayoutPasses = Ratio(match.Sum(s => s.Work.LayoutPasses), publications),
                TreeWalks = Ratio(match.Sum(s => s.Work.TreeWalks), publications),
                AllocatedBytes = Ratio(match.Sum(s => s.Work.BuildAllocatedBytes + s.Work.AcknowledgeAllocatedBytes), publications),
                // Per render (a full build or an update), as before B4 every render was a full build.
                BuildMilliseconds = Math.Round(match.Sum(s => s.Work.BuildMilliseconds) / Math.Max(1, match.Sum(s => s.Work.FullBuilds + s.Work.Updates)), 2),
            },
            PeakLedger = new
            {
                ArtworkPeakBytes = steps.Max(s => s.Ledger.ArtworkPeakBytes), PrintedBakePeakBytes = steps.Max(s => s.Ledger.PrintedBakePeakBytes),
                CardPartPeakBytes = steps.Max(s => s.Ledger.CardPartPeakBytes), TextCachePeakBytes = steps.Max(s => s.Ledger.TextCacheBytes),
                SumOfOwnerPeaksBytes = steps.Max(s => s.Ledger.ArtworkPeakBytes) + steps.Max(s => s.Ledger.PrintedBakePeakBytes)
                    + steps.Max(s => s.Ledger.CardPartPeakBytes) + steps.Max(s => s.Ledger.TextCacheBytes),
                LargestHeldAtStepEndBytes = steps.Max(s => s.Ledger.TotalBytes),
                // B5: the most every owner held at the same moment, from the process ledger, against its combined budget.
                CombinedPeakBytes = ledger.PeakBytes, CombinedBudgetBytes = ledger.BudgetBytes, ledger.Denials, ledger.Overdrafts,
            },
        };
        var options = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText("artifacts/perf-scenario.json", JsonSerializer.Serialize(report, options));
        Console.WriteLine($"Perf scenario: {steps.Count} steps, {publications} publications, {totals.FullBuilds} full builds, {totals.TilesCreated} tiles and {totals.ControlsCreated} controls created, " +
            $"{totals.LayoutPasses} layout passes, {totals.TreeWalks} visual-tree walks; image peaks summed {report.PeakLedger.SumOfOwnerPeaksBytes / 1048576.0:0.0} MiB " +
            $"(art {report.PeakLedger.ArtworkPeakBytes / 1048576.0:0.0}, bakes {report.PeakLedger.PrintedBakePeakBytes / 1048576.0:0.0}, parts {report.PeakLedger.CardPartPeakBytes / 1048576.0:0.0} MiB); " +
            $"held together at most {ledger.PeakBytes / 1048576.0:0.0} MiB of the {ledger.BudgetBytes / 1048576.0:0} MiB combined budget; teardown left 0 bytes in the ledger.");
        CheckBudget(steps, budgetPath ?? FindBudget());

        void Measure(string name, Action action)
        {
            var before = ClientPerf.Counters;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            action();
            Settle();
            var work = ClientPerf.Counters.Since(before);
            steps.Add(new Step(name, work, GC.GetAllocatedBytesForCurrentThread() - allocated, Math.Round(clock.Elapsed.TotalMilliseconds), ClientPerf.Ledger(view.Artwork)));
            // B5: nothing the table holds is outside the process ledger (read once the art decoder is idle).
            view.Artwork.WhenIdleAsync().Wait();
            var unaccounted = ResourceManager.Unaccounted(view.Artwork);
            Require(unaccounted.Count == 0, "Memory outside the ledger after " + name + ": " + string.Join("; ", unaccounted));
        }
        bool Admitted() => view.Presentation != null && session.CanAdmit(DisplayStamp.Of(view.Presentation));
        bool YourDecision() => Admitted() && view.Presentation!.Decision != null && view.Presentation.Turn.ActivePlayerId == view.Presentation.ViewerId;
        ActionPresentation? Offered(ActionRole role) => Admitted() ? view.Presentation!.Decision?.Actions.FirstOrDefault(a => a.Role == role
            && (role != ActionRole.AttachEnergy || a.TargetCardId == view.Presentation.Player.Active.Pokemon?.InstanceId)) : null;
        void Submit(ActionPresentation action, bool untilYourTurn = false)
        {
            long revision = view.Presentation!.Revision;
            Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), action.Id));
            Until(() => view.Presentation!.Revision > revision && (view.Presentation.Result != null || (untilYourTurn ? YourDecision() : Admitted())), 60000);
        }
        void Tap(Control control)
        {
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
            host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left); Pump();
        }
        T? Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
    }

    /// <summary>The counts CI gates. Everything else in the report is information.</summary>
    private static readonly string[] GatedNames = ["Publications", "FullBuilds", "TilesCreated", "ControlsCreated", "TreeWalks"];

    private static void CheckBudget(List<Step> steps, string? path)
    {
        if (path == null || !File.Exists(path)) { Console.WriteLine("Perf scenario: no perf-budget.json found; counts recorded, not gated."); return; }
        using var budget = JsonDocument.Parse(File.ReadAllText(path));
        var failures = new List<string>();
        foreach (var entry in budget.RootElement.GetProperty("steps").EnumerateObject())
        {
            var step = steps.SingleOrDefault(s => s.Name == entry.Name);
            if (step == null) { failures.Add(entry.Name + ": step missing"); continue; }
            foreach (var limit in entry.Value.EnumerateObject())
            {
                long actual = limit.Name switch
                {
                    "Publications" => step.Work.Publications, "FullBuilds" => step.Work.FullBuilds, "TilesCreated" => step.Work.TilesCreated,
                    "ControlsCreated" => step.Work.ControlsCreated, "TreeWalks" => step.Work.TreeWalks,
                    _ => throw new InvalidOperationException("perf-budget.json gates an unknown count: " + limit.Name),
                };
                if (actual > limit.Value.GetInt64()) failures.Add($"{entry.Name}.{limit.Name}: {actual} > {limit.Value.GetInt64()}");
            }
        }
        Require(failures.Count == 0, "Scene work went over clients/perf-budget.json: " + string.Join("; ", failures));
        Console.WriteLine("Perf scenario: every gated count is within clients/perf-budget.json.");
    }

    private static string? FindBudget()
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "perf-budget.json");
            if (File.Exists(candidate)) return candidate;
            candidate = Path.Combine(dir.FullName, "clients", "perf-budget.json");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static double Ratio(long value, long publications) => Math.Round((double)value / publications, 2);

    private static ScenePerfCounters Sum(ScenePerfCounters a, ScenePerfCounters b) => new(a.Notifications + b.Notifications, a.Publications + b.Publications,
        a.FullBuilds + b.FullBuilds, a.TilesCreated + b.TilesCreated, a.TilesReconciled + b.TilesReconciled, a.ControlsCreated + b.ControlsCreated,
        a.LayoutPasses + b.LayoutPasses, a.Acknowledgements + b.Acknowledgements, a.TreeWalks + b.TreeWalks,
        a.TreeWalksBySite.Concat(b.TreeWalksBySite).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Sum(p => p.Value), StringComparer.Ordinal),
        a.BuildAllocatedBytes + b.BuildAllocatedBytes, a.AcknowledgeAllocatedBytes + b.AcknowledgeAllocatedBytes,
        Math.Round(a.BuildMilliseconds + b.BuildMilliseconds, 2), Math.Round(a.AcknowledgeMilliseconds + b.AcknowledgeMilliseconds, 2), a.Updates + b.Updates);

    private sealed record Step(string Name, ScenePerfCounters Work, long ThreadAllocatedBytes, double WallMilliseconds, ImageLedger Ledger);

    /// <summary>Runs the UI until nothing is left to lay out: a few frames with no new layout pass.</summary>
    private static void Settle()
    {
        long passes = -1; int quiet = 0;
        for (int i = 0; i < 200 && quiet < 5; i++)
        {
            Pump();
            long now = ClientPerf.Counters.LayoutPasses;
            quiet = now == passes ? quiet + 1 : 0; passes = now;
        }
    }
    private static void Complete(Task task) { Until(() => task.IsCompleted, 20000); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> predicate, int timeout = 15000)
    {
        var clock = Stopwatch.StartNew();
        while (!predicate()) { Pump(); if (clock.ElapsedMilliseconds > timeout) throw new InvalidOperationException("Perf scenario timed out."); }
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
