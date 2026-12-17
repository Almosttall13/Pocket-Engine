using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.ResourceProbe;

namespace PocketEngine.Client.Smoke;

public static class ResourceWorkloadChecks
{
    public static void Run()
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        PocketEngine.Client.Avalonia.App.SetSurfaceActive(true);
        var probe = new ResourceWorkloadHost(TimeSpan.Zero, TimeSpan.FromSeconds(5));
        var host = new Window { Width = 360, Height = 640, Content = probe }; host.SetRenderScaling(2); host.Show(); Pump();
        var records = new List<object>();
        try
        {
            Complete(probe.RequestAsync("gallery"));
            var gallery = probe.Snapshot();
            Require(gallery.GalleryCases == 4 && gallery.GallerySeen == 40 && gallery.ReadyArt == gallery.VisibleArt,
                "Native-gallery harness did not visit forty Board samples plus visible Full in all locale/scale cases.");
            Require(gallery.Artwork.Denials == 0 && gallery.Artwork.PeakBytes <= 16 * 1024 * 1024, "Normal gallery violated the ledger.");
            // B5: the gallery's art, bakes, parts and text are all in the process ledger, within the combined budget.
            Until(() => probe.Cache is not { } c || c.WhenIdleAsync().IsCompleted);
            var unaccounted = ResourceManager.Unaccounted(probe.Cache!);
            Require(unaccounted.Count == 0, "Gallery memory outside the ledger: " + string.Join("; ", unaccounted));
            Require(gallery.Ledger!.PeakBytes <= gallery.Ledger.BudgetBytes && gallery.Ledger.Overdrafts == 0, "Gallery passed the combined budget.");
            Capture("gallery"); records.Add(new { Id = "gallery", State = gallery });

            // A replacement activity/surface cannot allocate a second ledger
            // while the old surface still owns rasters or retiring draws.
            var replacement = new ResourceWorkloadHost(TimeSpan.Zero);
            var replacementWindow = new Window { Width = 360, Height = 640, Content = replacement }; replacementWindow.Show(); Pump();
            try
            {
                var waiting = replacement.RequestAsync("deny"); Pump();
                Require(!waiting.IsCompleted && replacement.Snapshot().Artwork.OwnedBytes == 0 && replacement.Snapshot().Artwork.ReservedBytes == 0,
                    "Replacement surface allocated before the old ledger retired.");
                Complete(probe.RequestAsync("stop"));
                Until(() => waiting.IsCompleted); waiting.GetAwaiter().GetResult();
                Require(replacement.Failure == null && replacement.Phase == "ready", "Replacement did not acquire the retired ledger slot.");
                var replacementStop = replacement.RequestAsync("stop"); Until(() => replacementStop.IsCompleted); replacementStop.GetAwaiter().GetResult();
                Require(replacement.Snapshot().Artwork.OwnedBytes == 0 && replacement.Snapshot().Artwork.ReservedBytes == 0,
                    "Replacement did not retire its ledger.");
                records.Add(new { Id = "replacement-waits-for-retirement", Pass = true });
            }
            finally { replacementWindow.Close(); Pump(); }

            Complete(probe.RequestAsync("pressure")); Start(); Pump();
            Console.WriteLine("Resource harness: pinned match started.");
            AttachEnergy();
            probe.View!.Inspect(probe.View.Presentation!.Player.Active.Pokemon!);
            Until(() => probe.Snapshot().InspectionDeniedArt > 0 && probe.Snapshot().InputAdmitted);
            var pressure = probe.Snapshot();
            Require(pressure.PinnedLeases > 0 && pressure.Artwork.LeasedBytes > 0, "Pressure did not pin real charged rasters.");
            var inspection = probe.View.Inspection;
            Capture("pinned");
            int transitions = probe.Snapshot().SurfaceChanges;
            Until(() => probe.Phase == "released" && probe.Snapshot().InspectionArtReady && probe.Snapshot().InputAdmitted);
            var renewed = probe.Snapshot();
            Require(renewed.ReleaseOrigin == "timer" && renewed.SurfaceChanges == transitions && renewed.PinnedLeases == 0,
                "Renewal needed an activity transition or explicit rebuild.");
            Require(ReferenceEquals(inspection, probe.View.Inspection) && renewed.InspectionEpoch == pressure.InspectionEpoch,
                "Full renewal replaced the denied inspection control.");
            Capture("renewed"); records.Add(new { Id = "pinned-then-timer-renewal", Before = pressure, After = renewed });

            Complete(probe.RequestAsync("deny")); Start();
            Until(() => probe.Snapshot().DeniedArt > 0 && probe.Snapshot().InputAdmitted);
            AttachEnergy();
            var denied = probe.Snapshot();
            Require(denied.Artwork.PeakBytes <= 1024 && denied.ReadyArt == 0 && denied.ActiveEnergyCount == 1 && denied.BothEnergyPreviews,
                "Explicit denied-art playlet lost text/input or allocated art outside its tiny budget.");
            Capture("denied"); records.Add(new { Id = "explicit-denial-input", State = denied });
            Complete(probe.RequestAsync("stop"));
            var stopped = probe.Snapshot();
            Require(stopped.Artwork.OwnedBytes == 0 && stopped.Artwork.ReservedBytes == 0 && stopped.Artwork.LiveLeases == 0,
                "Verification surface did not retire all artwork consumers.");
            // B5: with the surface retired and the idle memory let go, every owner of the process ledger is back to zero.
            Until(() => { ResourceManager.ReleaseIdle(); return ResourceManager.Snapshot().HeldBytes == 0; });
            var ledger = ResourceManager.Snapshot();
            Require(ledger.Owners.All(o => o.HeldBytes == 0) && ledger.Underflows == 0, "Teardown left bytes in the ledger.");
            stopped = probe.Snapshot();
            records.Add(new { Id = "teardown-zero", State = stopped });
            File.WriteAllText("artifacts/resource-workload-headless.json", JsonSerializer.Serialize(new
            {
                Scope = "Verification harness functional checks on headless Skia; five-second timer is test-only, not native five-minute acceptance",
                Checks = records,
            }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("Resource verification gallery, pinned raster pressure, real denied-art input, transition-free timer renewal and teardown passed.");
        }
        finally
        {
            var stop = probe.RequestAsync("stop"); Until(() => stop.IsCompleted, checkFailure: false); stop.GetAwaiter().GetResult(); host.Close(); Pump();
        }

        void Start()
        {
            // Start opens New match; the workload plays the prepared turn, as Settings > Developer starts it.
            var start = probe.Session!.StartAsync(SceneResources.DefaultScenario);
            Until(() => start.IsCompleted && probe.Snapshot().InputAdmitted && probe.Snapshot().BothEnergyPreviews);
        }
        void AttachEnergy()
        {
            Tap(probe.View!.Stage!.EnergyButton!);
            Until(() => probe.Session!.IsTargeting && probe.Snapshot().InputAdmitted);
            var view = probe.View!;
            var active = view.Stage!.LayoutSnapshot.Single(p => p.Id == view.Presentation!.Player.PlayerId + ":active");
            var point = view.Stage.TranslatePoint(active.Bounds.Center, host)!.Value;
            host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left);
            Until(() => probe.Snapshot().ActiveEnergyCount == 1 && probe.Snapshot().InputAdmitted);
        }
        void Tap(Control control)
        {
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
            host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left);
        }
        void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); Require(probe.Failure == null, probe.Failure ?? "Workload failed"); }
        void Until(Func<bool> ready, bool checkFailure = true)
        {
            var clock = Stopwatch.StartNew();
            while (!ready())
            {
                Pump();
                if (checkFailure && probe.Failure != null) throw new InvalidOperationException(probe.Failure);
                if (clock.Elapsed > TimeSpan.FromSeconds(45))
                {
                    var unready = probe.GetVisualDescendants().OfType<LeasedArtwork>()
                        .Where(i => i.HasSource && i.IsInViewport && !i.HasArtwork)
                        .Select(i => new { i.Name, Bounds = i.Bounds.ToString(), i.IsVisible, i.LastResult,
                            HiddenAncestors = i.GetVisualAncestors().OfType<Control>().Where(c => !c.IsVisible).Select(c => c.GetType().Name).ToArray() });
                    Console.WriteLine("Resource unready diagnostics: " + JsonSerializer.Serialize(unready));
                    throw new TimeoutException("Resource harness check timed out: " + probe.Phase);
                }
            }
        }
        void Capture(string name)
        {
            Pump(); using var image = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered verification surface.");
            image.Save("artifacts/resource-workload-" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
    }
    private static void Pump()
    {
        // Run a real dispatcher frame so DispatcherTimer's native-equivalent
        // heartbeat/release path advances as well as posted/render jobs.
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, 10, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
