using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The layout baseline of Milestone 5 L0 (docs/client/architecture/layout-rules.md): each size class's reference size, at both text sizes, in
/// English and Spanish, as captures and as the rectangles the table placed. L1 must reproduce it. It runs only when asked for
/// (<c>--layout-baseline-only</c>, optionally <c>--size=360x720</c> for one size) and records what is there: it judges nothing.
/// </summary>
public static class LayoutBaselineChecks
{
    /// <summary>The size classes' reference sizes, in dp of usable area.</summary>
    private static readonly (string Class, int Width, int Height)[] Sizes =
        [("tall-phone", 360, 720), ("phone", 360, 640), ("tablet", 800, 1280), ("desktop", 720, 960)];
    private const string Folder = "artifacts/layout-baseline";

    public static void Run(PreparedScenes scenes, string[] args)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory(Folder);
        string? asked = args.FirstOrDefault(a => a.StartsWith("--size=", StringComparison.Ordinal))?["--size=".Length..];
        var sizes = Sizes;
        if (asked != null && !Sizes.Any(s => s.Width + "x" + s.Height == asked))
        {
            // Any other size can be measured too, to see where the table's shape changes.
            var parts = asked.Split('x');
            sizes = [("probe", int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture))];
        }
        else if (asked != null) sizes = [.. Sizes.Where(s => s.Width + "x" + s.Height == asked)];
        foreach (var (name, width, height) in sizes)
            foreach (bool spanish in new[] { false, true })
                foreach (double scale in new[] { 1, 1.5 })
                    Record(scenes, name, width, height, spanish, scale);
        Console.WriteLine("Layout baseline recorded in " + Folder + ".");
    }

    private static void Record(PreparedScenes scenes, string name, int width, int height, bool spanish, double scale)
    {
        string id = $"{name}-{width}x{height}-{(spanish ? "es" : "en")}-{(scale > 1 ? "large" : "standard")}";
        var session = new ClientSession(scenes.Catalog!);
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session);
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show(); Pump();
        Complete(session.StartAsync("02-attack"));
        Until(() => view.Presentation is { IsReadOnly: false } && session.CanAdmit(DisplayStamp.Of(view.Presentation)) && view.Stage?.IsArrangeValid == true);
        Settle(view);
        var surfaces = new SortedDictionary<string, object>(StringComparer.Ordinal);
        Save(window, id + "-board");
        GeometryChecks.Drawn(view, id);
        var stage = view.Stage!;
        var origin = stage.TranslatePoint(default, view)!.Value;
        var zones = new SortedDictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var place in stage.LayoutSnapshot) zones[place.Id] = Numbers(place.Bounds.Translate(origin));
        zones["player-hud"] = Numbers(stage.PlayerHud.Placed);
        // Cards in the hand are turned: these are their rectangles before the turn, which is what the layout decides.
        var hand = view.Hand!;
        var handOrigin = hand.TranslatePoint(default, view)!.Value;
        int index = 0;
        foreach (var card in hand.Children) zones["hand:" + index++] = Numbers(card.Bounds.Translate(handOrigin));
        var targets = Targets(view);

        view.Inspect(view.Presentation!.Player.Active.Pokemon!); Until(() => view.Inspection?.IsArrangeValid == true); Settle(view);
        Save(window, id + "-actions");
        surfaces["actions-card"] = Numbers(view.Inspection!.CardBounds.Translate(view.Inspection.TranslatePoint(default, view)!.Value));
        surfaces["actions-targets"] = Targets(view.Inspection, view);
        view.CloseOverlay(); Pump();

        view.OpenNewMatch(); Until(() => view.NewMatchShown); Settle(view);
        Save(window, id + "-new-match");
        surfaces["new-match"] = Numbers(Box(view.GetVisualDescendants().OfType<Border>().First(b => b.Name == "new_match_sheet"), view));

        var bounds = stage.LayoutSnapshot.Single(p => p.Id == "end-turn").Bounds;
        double stageWidth = bounds.Width / stage.Form.Zone("endTurn", false).W;
        var record = new
        {
            Class = name, Width = width, Height = height, Locale = spanish ? "es" : "en", TextScale = scale, Form = stage.Form.Name,
            // The room above the hand's row, and the stage fitted into it.
            StageArea = Numbers(new Rect(origin, stage.Bounds.Size)), StageAreaAspect = Math.Round(stage.Bounds.Width / stage.Bounds.Height, 4),
            StageWidth = Math.Round(stageWidth, 2), SideMargin = Math.Round((stage.Bounds.Width - stageWidth) / 2, 2),
            Zones = zones, Targets = targets, Surfaces = surfaces,
        };
        File.WriteAllText(Folder + "/" + id + ".json", JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
        window.Close(); Pump();
        Complete(session.CloseAsync());
    }

    /// <summary>Every button on screen under <paramref name="root"/>, by name or accessible name.</summary>
    private static SortedDictionary<string, double[]> Targets(Visual root, Visual? relative = null)
    {
        var found = new SortedDictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var button in root.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0))
        {
            string key = button.Name ?? global::Avalonia.Automation.AutomationProperties.GetName(button) ?? "button";
            for (int n = 2; found.ContainsKey(key); n++) key = key.Split('#')[0] + "#" + n;
            found[key] = Numbers(Box(button, relative ?? root));
        }
        return found;
    }

    private static Rect Box(Visual visual, Visual to) => new(visual.TranslatePoint(default, to)!.Value, visual.Bounds.Size);
    private static double[] Numbers(Rect r) => [Math.Round(r.X, 2), Math.Round(r.Y, 2), Math.Round(r.Width, 2), Math.Round(r.Height, 2)];

    /// <summary>Waits until the cards on screen are baked and the banners are gone, so two runs draw the same.</summary>
    private static void Settle(BattlefieldView view)
    {
        Until(() => view.GetVisualDescendants().OfType<CardFace>().Where(f => f.IsEffectivelyVisible && f.IsPrinted).All(f => f.Bake != null)
            && view.GetVisualDescendants().OfType<LeasedArtwork>().Where(a => a.IsEffectivelyVisible && a.IsInViewport).All(a => a.HasArtwork)
            && !view.CoinBannerShown && !view.RevealBannerShown && !view.FirstTurnBannerShown && view.MomentsShown.Count == 0);
    }

    private static void Save(Window window, string id)
    {
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame.");
        frame.Save(Folder + "/" + id + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition()) { if (clock.ElapsedMilliseconds > 20000) throw new TimeoutException("Layout baseline timed out."); Wait(); }
        Pump(); Pump();
    }
    /// <summary>Waits in a frame: dispatcher timers, which end the banners, run only then.</summary>
    private static void Wait()
    {
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, 20, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame);
        Pump();
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(20); }
}
