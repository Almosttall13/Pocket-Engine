using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Client.ResourceProbe;
using ClientApp = PocketEngine.Client.Avalonia.App;

namespace PocketEngine.Client.Smoke;

/// <summary>The Milestone 7 A0 trial surface works before it goes to a phone: every move plays and every measured run is recorded.</summary>
public static class MotionTrialChecks
{
    public static void Run()
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        PocketEngine.Client.Avalonia.App.SetSurfaceActive(true);
        var trial = new MotionTrialHost(TimeSpan.FromMilliseconds(500), rounds: 1);
        var window = new Window { Width = 360, Height = 760, Content = trial }; window.SetRenderScaling(2); window.Show();
        Until(() => trial.Ready || trial.Failure != null); Require(trial.Ready, trial.Failure ?? "The trial did not get ready.");
        Capture(window, "motion-trial-ready");
        foreach (string move in MotionTrialHost.Moves)
        {
            var play = trial.PlayAsync(move);
            int shot = 0; var clock = Stopwatch.StartNew();
            // On a timer, since a card that is turning keeps the UI thread's queue busy until it is done.
            using (DispatcherTimer.Run(() => { if (shot < 80) Capture(window, "motion-trial-" + move.ToLowerInvariant().Replace(' ', '-') + "-" + shot++); return true; }, TimeSpan.FromMilliseconds(100), DispatcherPriority.Send))
                while (!play.IsCompleted) { Pump(); Require(clock.Elapsed < TimeSpan.FromSeconds(30), move + " did not finish."); }
            play.GetAwaiter().GetResult();
            Require(trial.Failure == null, move + ": " + trial.Failure);
            Require(trial.Layer.Children.Count == 0, move + " left something on the motion layer.");
        }
        var thinking = trial.MeasureThinkingAsync("normal", matches: 1);
        for (var wait = Stopwatch.StartNew(); !thinking.IsCompleted;) { Pump(); Require(wait.Elapsed < TimeSpan.FromMinutes(2), "Measuring the opponent's thinking did not finish."); }
        thinking.GetAwaiter().GetResult(); Require(trial.Failure == null, "Thinking: " + trial.Failure);
        var measured = trial.MeasureAsync();
        var time = Stopwatch.StartNew(); int shots = 0;
        while (!measured.IsCompleted)
        {
            Pump(); if (trial.Layer.Children.Count == 10) Capture(window, "motion-trial-ten-" + trial.Runs.Count + "-" + shots++);
            Require(time.Elapsed < TimeSpan.FromSeconds(60), "Measuring did not finish.");
        }
        measured.GetAwaiter().GetResult();
        Require(trial.Failure == null, "Measuring: " + trial.Failure);
        int methods = Enum.GetValues<MotionMethod>().Length;
        Require(trial.Runs.Count == methods * MotionTrialHost.CardCounts.Length && trial.Runs.All(r => r.EndNs > r.StartNs), "A method or card count was not measured.");
        var played = trial.MeasureMovesAsync(speed: .2); time.Restart();
        while (!played.IsCompleted) { Pump(); Require(time.Elapsed < TimeSpan.FromSeconds(60), "Measuring the moves did not finish."); }
        played.GetAwaiter().GetResult();
        Require(trial.Failure == null, "Measuring the moves: " + trial.Failure);
        Require(trial.Runs.Select(r => r.Method).SequenceEqual(MotionTrialHost.Moves), "A move was not measured.");
        var match = trial.MeasureMatchAsync(turns: 3, pace: .3); time.Restart();
        while (!match.IsCompleted) { Pump(); Require(time.Elapsed < TimeSpan.FromSeconds(60), "Measuring the match did not finish."); }
        match.GetAwaiter().GetResult();
        Require(trial.Failure == null, "Measuring the match: " + trial.Failure);
        Require(trial.Runs.Any(r => r.Method == "Energy"), "The match's moves were not measured: " + string.Join(", ", trial.Runs.Select(r => r.Method)));
        Require(trial.Runs.Any(r => r.Method.StartsWith("Attack+Hit", StringComparison.Ordinal)), "No attack was measured: " + string.Join(", ", trial.Runs.Select(r => r.Method)));
        Console.WriteLine("Match: " + string.Join(", ", trial.Runs.Select(r => r.Method)));
        var opening = trial.MeasureMatchAsync(pace: .3, opening: true); time.Restart();
        while (!opening.IsCompleted) { Pump(); Require(time.Elapsed < TimeSpan.FromSeconds(60), "Measuring the start of a match did not finish."); }
        opening.GetAwaiter().GetResult();
        Require(trial.Failure == null, "Measuring the start of a match: " + trial.Failure);
        foreach (string step in new[] { "Deal", "Place", "Reveal" })
            Require(trial.Runs.Any(r => r.Method.Contains(step, StringComparison.Ordinal)), "No " + step + " was measured: " + string.Join(", ", trial.Runs.Select(r => r.Method)));
        Console.WriteLine("Opening: " + string.Join(", ", trial.Runs.Select(r => r.Method)));
        var finish = trial.MeasureMatchAsync(turns: 2, finish: true); time.Restart();
        while (!finish.IsCompleted) { Pump(); Require(time.Elapsed < TimeSpan.FromSeconds(60), "Measuring a tap to finish did not finish."); }
        finish.GetAwaiter().GetResult();
        Require(trial.Failure == null, "Measuring a tap to finish: " + trial.Failure);
        Require(trial.Finishes.Count > 3 && trial.Finishes.All(f => f.BoardNs > f.StartNs && !(f.PicturesNs < f.BoardNs)), "Few moves were finished on their way: " + string.Join(", ", trial.Finishes));
        Console.WriteLine("Finished: " + string.Join(", ", trial.Finishes.Select(f => $"{f.Method} {(f.BoardNs - f.StartNs) / 1e6:0}/{(f.EndNs - f.StartNs) / 1e6:0} shown/{(f.PicturesNs - f.StartNs) / 1e6:0} ms (told {(f.ToldNs - f.StartNs) / 1e6:0}, free {(f.FreeNs - f.StartNs) / 1e6:0}, {f.Bakes} bakes)")));
        var menus = trial.MeasureMenusAsync(pace: .3); time.Restart();
        while (!menus.IsCompleted) { Pump(); Require(time.Elapsed < TimeSpan.FromSeconds(120), "Measuring the menus did not finish."); }
        menus.GetAwaiter().GetResult();
        Require(trial.Failure == null, "Measuring the menus: " + trial.Failure);
        foreach (string surface in new[] { "Read card, hand", "Read card, list", "Settings", "Battle Log", "New match", "Cards", "Deck editor", "Add a card", "Remove a card", "Win", "Loss" })
            Require(trial.Runs.Any(r => r.Method == surface && r.EndNs > r.StartNs), "Not measured: " + surface);
        Console.WriteLine("Menus: " + string.Join(", ", trial.Runs.Select(r => $"{r.Method} {(r.EndNs - r.StartNs) / 1e6:0} ms")));
        Finish(trial.MeasureMomentsAsync(pace: .3), 90, "the coins and conditions");
        foreach (string part in MotionTrialHost.MomentScenes.Concat(["Coins, coins", "Coins, many-coins", "Status, poison", "Status, burn", "Status, paralysis", "Status, confusion", "Cure, recovery"]))
            Require(trial.Runs.Any(r => r.Method == part && r.EndNs > r.StartNs), "Not measured: " + part);
        Console.WriteLine("Moments: " + string.Join(", ", trial.Runs.Select(r => $"{r.Method} {(r.EndNs - r.StartNs) / 1e6:0} ms")));
        Finish(trial.MeasureSetupAsync(), 60, "setup and the hand");
        foreach (string part in new[] { "Place, Active Spot", "Place, Bench", "Take back, Bench", "Take back, Active Spot", "Failed drop", "Open the hand", "Close the hand" })
            Require(trial.Runs.Any(r => r.Method == part && r.EndNs > r.StartNs), "Not measured: " + part);
        Console.WriteLine("Setup: " + string.Join(", ", trial.Runs.Select(r => $"{r.Method} {(r.EndNs - r.StartNs) / 1e6:0} ms")));
        Finish(trial.MeasureMemoryAsync(), 60, "what closed cards leave");
        Require(trial.Memory is { Closed: > 0 } memory && memory.InUseAfter == memory.InUseBefore && memory.ArtAfter == memory.ArtBefore, "Cards that were closed still hold their art: " + trial.Memory);
        Console.WriteLine("Memory: " + trial.Memory);
        window.Close(); Pump();
        long left = ResourceManager.Snapshot()[ResourceOwner.Artwork].HeldBytes;
        Require(left == 0, $"Something that was closed still holds {left} bytes of art.");
        Console.WriteLine($"Motion trial: {MotionTrialHost.Moves.Count} moves played and measured.");

        void Finish(Task measuring, int seconds, string what)
        {
            var clock = Stopwatch.StartNew();
            while (!measuring.IsCompleted) { Pump(); Require(clock.Elapsed < TimeSpan.FromSeconds(seconds), "Measuring " + what + " did not finish."); }
            measuring.GetAwaiter().GetResult(); Require(trial.Failure == null, "Measuring " + what + ": " + trial.Failure);
        }
    }
    /// <summary>The Milestone 8 B3 trial: the released cards in one list, at each speed.</summary>
    public static void RunScroll()
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        ClientApp.SetSurfaceActive(true);
        var trial = new MotionTrialHost(TimeSpan.FromMilliseconds(500), rounds: 1);
        var window = new Window { Width = 360, Height = 760, Content = trial }; window.SetRenderScaling(2); window.Show();
        Until(() => trial.Ready || trial.Failure != null); Require(trial.Ready, trial.Failure ?? "The trial did not get ready.");
        var open = trial.BrowseAsync(); Until(() => open.IsCompleted); open.GetAwaiter().GetResult();
        Require(trial.Failure == null, "Opening the list: " + trial.Failure);
        CardGrid? grid = null;
        Until(() => (grid ??= window.GetVisualDescendants().OfType<CardGrid>().SingleOrDefault()) is { DrawnCount: > 0, Unfinished: 0 });
        Require(grid!.Cards.Count > 1000 && grid.DrawnCount <= 24, $"{grid.DrawnCount} of {grid.Cards.Count} cards are drawn.");
        Capture(window, "scroll-trial");
        var measured = trial.MeasureScrollAsync(); var time = Stopwatch.StartNew();
        while (!measured.IsCompleted) { Pump(); Require(time.Elapsed < TimeSpan.FromSeconds(60), "Measuring the list did not finish."); }
        measured.GetAwaiter().GetResult();
        Require(trial.Failure == null, "Measuring the list: " + trial.Failure);
        Require(trial.Runs.Count == MotionTrialHost.Scrolls.Length && trial.ScrollRuns.Count == trial.Runs.Count, "A speed was not measured.");
        foreach (var (run, scroll) in trial.Runs.Zip(trial.ScrollRuns))
            Console.WriteLine($"Scroll: {run.Method}, {scroll.Passed} cards passed, {scroll.Unfinished:P0} unfinished on the way, finished {scroll.FinishedMs:0} ms after, {scroll.PeakBytes / 1048576.0:0.0} MiB, {scroll.Decoded} pictures decoded, {scroll.NewRasters} in new rasters.");
        window.Close(); Pump();
    }
    private static void Capture(Window window, string id)
    {
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame.");
        frame.Save("artifacts/" + id + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(5); }
    private static void Until(Func<bool> ready)
    {
        var clock = Stopwatch.StartNew();
        while (!ready()) { Pump(); Require(clock.Elapsed < TimeSpan.FromSeconds(40), "The trial did not settle."); }
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
