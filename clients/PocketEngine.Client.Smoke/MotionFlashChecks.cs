using Avalonia.Headless;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;
using PocketEngine.Tests;

namespace PocketEngine.Client.Smoke;

/// <summary>At the fastest Animation speed no prepared move flashes more than three times in a second, from its start to its end, for either player (Milestone 9 E5).</summary>
public static partial class MotionChecks
{
    /// <param name="only">0 for what player A sees, 1 for player B, to run one beside the other; null for both.</param>
    private static int Flashing(PreparedScenes scenes, int? only = null)
    {
        var (cards, rules) = scenes.Catalog!.Content; int match = 9000, played = 0;
        // Half the size: the brightness of a place is the same, and it is drawn faster.
        using var table = new Table(scenes, 1, pace: 0); table.Window.SetRenderScaling(.5);
        table.Start(() => table.Session.StartAsync("01-card-energy")); var view = table.View;
        // A Trainer that draws two cards comes closest to the limit, also at Normal speed.
        foreach (var (name, speed) in MotionScenes.Played.Concat(MotionScenes.Names).Select(n => (n, ClientSettings.FastPace)).Prepend(("trainer", ClientSettings.NormalPace)))
            foreach (string viewer in new[] { "A", "B" }.Where((_, i) => only == null || only == i))
            {
                string what = $"{name} as {viewer} sees it, at speed {speed}"; var scene = MotionScenes.Play(name, viewer, cards, rules); view.SetAnimationPace(speed); played++;
                // Played slower and judged at the speed the player has, frame by frame as a screen of 60 Hz shows it. A slow computer draws too few of those, and what
                // flashes between two of them is missed: then it is played slower still. A card as large as the table takes the longest to draw.
                for (double slower = name is "trainer" or "stadium" or "tool" ? 8 : 3; ; slower *= 2)
                {
                    var seen = new List<(double Time, double[] Light)>(); double next = 0, late = 0;
                    Begin(scene, slower, what);
                    for (; view.Moving; Table.Wait(1))
                    {
                        double time = view.Motion.Elapsed / slower; if (!view.Motion.Synchronized || time < next) continue;
                        if (seen.Count > 0 && time > next + Frame / 2) late++;
                        seen.Add((time, LightOf(table))); while (next <= time) next += Frame;
                    }
                    table.Until(() => !view.Moving, 60000, what);
                    if (late > seen.Count / 5 && slower < 60) continue;
                    Require(late <= seen.Count / 5, $"Only {seen.Count} frames were seen, {late} of them late: {what}");
                    FewFlashes(seen, what); break;
                }
            }
        return played;

        void Begin(MotionScenes.Scene scene, double pace, string what)
        {
            var id = new SessionId(++match);
            table.Host.MotionPace = 0; view.ShowPreview(scene.Before with { SessionId = id }); Table.Wait(50);
            table.Host.MotionPace = pace; view.ShowPreview(scene.After with { SessionId = id });
            table.Until(() => view.Motion.Synchronized || !view.Moving, what: what);
            Require(view.Motion.Synchronized, "It does not play: " + what);
        }
    }

    /// <summary>How long a screen of 60 Hz shows a frame, in milliseconds.</summary>
    private const double Frame = 1000 / 60.0;
    private const int Across = 12, Down = 20;
    /// <summary>
    /// By the general rule for flashes (WCAG 2.3.1): brighter and darker again by a tenth, where the darker is under .8, over an area. Here a twentieth of the table is
    /// an area: on a phone held close, that is about the area the rule allows.
    /// </summary>
    private static void FewFlashes(List<(double Time, double[] Light)> seen, string what)
    {
        Require(seen.Count > 20, $"Only {seen.Count} frames were seen: {what}");
        var ends = Ends(seen); int most = 0;
        foreach (var (from, _) in seen) most = Math.Max(most, ends.Count(e => e.Count(t => t >= from && t < from + 1000) > 6));
        Console.WriteLine($"Flashes: {most} of {Across * Down} places, limit {Across * Down / 20 - 1}: {what}");
        Require(most < Across * Down / 20, $"{most} of {Across * Down} places flash more than three times in a second: {what}");
    }
    /// <summary>When the brightness of each place turned round, by a tenth or more.</summary>
    private static List<double>[] Ends(List<(double Time, double[] Light)> seen)
    {
        var ends = new List<double>[Across * Down];
        for (int cell = 0; cell < ends.Length; cell++)
        {
            ends[cell] = []; double low = seen[0].Light[cell], high = low; int way = 0;
            foreach (var (time, light) in seen)
            {
                double now = light[cell];
                if (way >= 0 && now > high) high = now; if (way <= 0 && now < low) low = now;
                // Each change of direction is half a flash.
                if (way <= 0 && now - low >= .1 && low < .8) { way = 1; high = now; ends[cell].Add(time); }
                else if (way >= 0 && high - now >= .1 && now < .8) { way = -1; low = now; ends[cell].Add(time); }
            }
        }
        return ends;
    }
    /// <summary>The brightness of the window as it is seen, place for place.</summary>
    private static double[] LightOf(Table table)
    {
        using var frame = table.Window.CaptureRenderedFrame()!; using var pixels = frame.Lock();
        var all = new byte[pixels.RowBytes * pixels.Size.Height]; System.Runtime.InteropServices.Marshal.Copy(pixels.Address, all, 0, all.Length);
        var light = new double[Across * Down]; var count = new int[light.Length]; bool rgba = pixels.Format == global::Avalonia.Platform.PixelFormat.Rgba8888;
        for (int y = 0; y < pixels.Size.Height; y++)
            for (int x = 0; x < pixels.Size.Width; x++)
            {
                int at = y * pixels.RowBytes + x * 4, cell = y * Down / pixels.Size.Height * Across + x * Across / pixels.Size.Width;
                light[cell] += .2126 * Linear[all[at + (rgba ? 0 : 2)]] + .7152 * Linear[all[at + 1]] + .0722 * Linear[all[at + (rgba ? 2 : 0)]]; count[cell]++;
            }
        for (int i = 0; i < light.Length; i++) light[i] /= count[i];
        return light;
    }
    private static readonly double[] Linear = [.. Enumerable.Range(0, 256).Select(value => value / 255.0 is var v && v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4))];
}
