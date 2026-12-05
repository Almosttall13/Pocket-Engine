using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using PocketEngine.Client.Avalonia;

namespace PocketEngine.Client.Smoke;

public static class TextCacheChecks
{
    public static void Run()
    {
        SceneTextBlock.ClearCache();
        var host = new Window { Width = 240, Height = 180 };
        host.Content = SceneText.Prose("Pokémon · Energía · 120", 16); host.Show(); Pump();
        var initial = SceneTextBlock.Metrics;
        host.Content = SceneText.Prose("Pokémon · Energía · 120", 16); Pump();
        Require(SceneTextBlock.Metrics.Hits > initial.Hits, "Equivalent scene text did not reuse shaped runs.");
        var beforeLocale = SceneTextBlock.Metrics;
        SceneTextBlock.SetLocale((Control)host.Content!, "es"); Pump();
        Require(SceneTextBlock.Metrics.Misses > beforeLocale.Misses, "Resolved locale was absent from the text key.");
        var beforeScale = SceneTextBlock.Metrics;
        host.SetRenderScaling(2); Pump();
        Require(SceneTextBlock.Metrics.Misses > beforeScale.Misses, "Render scale was absent from the text key.");
        host.SetRenderScaling(1); Pump();
        int peakEntries = 0; long peakBytes = 0;
        for (int i = 0; i < 300; i++)
        {
            host.Content = SceneText.Prose("Unique scene text " + i, 14); Pump();
            var metrics = SceneTextBlock.Metrics;
            peakEntries = Math.Max(peakEntries, metrics.Entries); peakBytes = Math.Max(peakBytes, metrics.EstimatedBytes);
            Require(metrics.Entries <= 256 && metrics.EstimatedBytes <= 2 * 1024 * 1024, "Text cache exceeded its entry/payload bound.");
        }
        var beforeOversize = SceneTextBlock.Metrics;
        var oversized = SceneText.Prose(new string('W', 40000), 14); oversized.TextWrapping = TextWrapping.NoWrap;
        oversized.TextTrimming = TextTrimming.CharacterEllipsis; host.Content = oversized; Pump();
        Require(SceneTextBlock.Metrics.Uncached > beforeOversize.Uncached && oversized.Text!.Length == 40000,
            "An oversized visible run was cached or lost its supplied text.");
        host.Content = SceneText.Prose("Live text survives cache eviction", 16); Pump();
        string pixelsBefore = CaptureHash();
        SceneTextBlock.ClearCache();
        Require(SceneTextBlock.Metrics.Entries == 0 && SceneTextBlock.Metrics.EstimatedBytes == 0, "Text cache clear retained payload.");
        string pixelsAfter = CaptureHash();
        Require(pixelsBefore == pixelsAfter, "Eviction invalidated a live control's shaped-line references.");
        host.Close(); Pump(); SceneTextBlock.ClearCache();
        File.WriteAllText("artifacts/text-cache-evidence.json", JsonSerializer.Serialize(new
        {
            Scope = "Bounded application shaped-run cache; framework line layouts/glyph atlases are separately owned overhead",
            EquivalentTextReuse = true, LocaleAndScaleKeying = true, PeakEntries = peakEntries, PeakEstimatedBytes = peakBytes,
            OversizedVisibleRunUncached = true, LiveLayoutSurvivesEviction = true, FinalCacheEntries = 0, FinalEstimatedBytes = 0,
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Bounded text shaping reuse, locale/scale keys, oversized-run fallback and live-layout eviction checks passed.");

        string CaptureHash()
        {
            Pump(); using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No text-cache frame.");
            using var bytes = new MemoryStream(); frame.Save(bytes, global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            return Convert.ToHexString(SHA256.HashData(bytes.ToArray()));
        }
    }
    private static void Pump()
    {
        var clock = Stopwatch.StartNew();
        do { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(2); } while (clock.ElapsedMilliseconds < 10);
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
