using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

public static class ResourceChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        var source = scenes.Artwork[scenes.English.Player.Active.Pokemon!.ArtworkKey];
        var results = new List<object>();
        QueueAndCancellation(); AbandonedRunningWork(); PublicationRetention(); InFlightTeardown(); Faults(); CapacityRenewal(); StandIn(); InFlightRenewal(); LateAuthority(); Gallery(); PressurePlaylet();
        File.WriteAllText("artifacts/resource-evidence.json", JsonSerializer.Serialize(new
        {
            Scope = "Controlled real-codec scheduling, failure, capacity, stale authority and render-lease checks; reference-device performance remains separate",
            Checks = results,
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Artwork priority/queue bound, cancellation, in-flight teardown, faults, capacity renewal and late-authority checks passed.");

        void QueueAndCancellation()
        {
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            var opened = new ConcurrentQueue<string>();
            using var cache = new ArtworkCache(sourceOpener: s =>
            {
                if (s.Revision == "block") { entered.Set(); if (!release.Wait(15000)) throw new TimeoutException(); }
                opened.Enqueue(s.Revision); return ArtworkFolder.Open(s);
            });
            var running = cache.RequestAsync(source with { Revision = "block" }, 80);
            Require(entered.Wait(15000), "Serialized worker did not start.");
            var speculative = Enumerable.Range(0, 32).Select(i => cache.RequestAsync(source with { Revision = "spec-" + i }, 80,
                priority: ArtworkPriority.Speculative)).ToArray();
            Require(cache.Metrics.Queued == 32 && cache.Metrics.Running == 1, "Queue exceeded its bounded single-worker shape.");
            Require(Complete(cache.RequestAsync(source with { Revision = "overflow" }, 80, priority: ArtworkPriority.Speculative)).Kind == ArtworkResultKind.QueueFull,
                "An over-capacity speculative request was admitted.");
            using var cancelled = new CancellationTokenSource();
            var firstFull = cache.RequestAsync(source with { Revision = "full" }, 80, cancelled.Token, ArtworkPriority.Full);
            var coalesced = cache.RequestAsync(source with { Revision = "full" }, 80, priority: ArtworkPriority.Full);
            var board = cache.RequestAsync(source with { Revision = "board" }, 80);
            cancelled.Cancel(); Require(Complete(firstFull).Kind == ArtworkResultKind.Retired, "Coalesced cancellation was not isolated.");
            cache.CancelSpeculative();
            Require(cache.Metrics.Queued == 2, "Abandoned speculative work remained queued.");
            release.Set();
            var live = Complete(Task.WhenAll(running, coalesced, board));
            Require(live.All(r => r.Lease != null), "Visible request lost to speculative work or another consumer's cancellation.");
            Require(opened.SequenceEqual(new[] { "block", "full", "board" }), "Full/Board priority or cancelled-work exclusion failed.");
            Require(Complete(Task.WhenAll(speculative)).All(r => r.Kind == ArtworkResultKind.Retired), "Speculative waiters did not retire.");
            var draw = live[0].Lease!.Retain();
            foreach (var result in live) result.Lease!.Dispose();
            cache.Dispose();
            Require(cache.Metrics.RetiringBytes > 0 && cache.Metrics.OwnedBytes > 0, "Deferred draw was not retained/charged during disposal.");
            using (var encoded = new MemoryStream()) { draw.Pixels.Save(encoded, global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); Require(encoded.Length > 0, "Retained draw pixels are unusable."); }
            draw.Dispose(); Complete(cache.WhenIdleAsync()); Zero(cache);
            results.Add(new { Id = "bounded-priority-cancellation", PeakQueued = cache.Metrics.PeakQueued, cache.Metrics.Cancellations, TeardownZero = true });
        }

        void AbandonedRunningWork()
        {
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            using var cancellation = new CancellationTokenSource(); int opens = 0;
            using var cache = new ArtworkCache(sourceOpener: s =>
            {
                if (Interlocked.Increment(ref opens) == 1)
                { entered.Set(); if (!release.Wait(15000)) throw new TimeoutException(); }
                return ArtworkFolder.Open(s);
            });
            try
            {
                var abandoned = cache.RequestAsync(source, 160, cancellation.Token);
                Require(entered.Wait(15000), "Abandoned decode did not enter.");
                cancellation.Cancel();
                Require(Complete(abandoned).Kind == ArtworkResultKind.Retired, "Old consumer did not retire.");
                var current = cache.RequestAsync(source, 160);
                Require(cache.Metrics.Running == 1 && cache.Metrics.Queued == 1,
                    "A new consumer rejoined work whose last prior consumer had cancelled.");
                release.Set();
                var ready = Complete(current);
                Require(ready.Lease != null && opens == 2, "Fresh request inherited the abandoned decoder's retired result.");
                ready.Lease!.Dispose(); Complete(cache.WhenIdleAsync()); cache.Dispose(); Zero(cache);
                results.Add(new { Id = "abandoned-running-generation", FreshDecode = true, TeardownZero = true });
            }
            finally { release.Set(); }
        }

        void PublicationRetention()
        {
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            using var cache = new ArtworkCache(cacheTargetBytes: 0, sourceOpener: s => s.Revision == "publication-gate"
                ? new PublicationGate(ArtworkFolder.Open(s), entered, release) : ArtworkFolder.Open(s));
            var marker = Complete(cache.RequestAsync(source, 16)).Lease!;
            try
            {
                var pending = cache.RequestAsync(source with { Revision = "publication-gate" }, 160);
                Require(entered.Wait(15000), "Decoded artwork did not reach its publication gate.");
                marker.Dispose();
                Require(cache.Metrics.OwnedBytes > 0,
                    "Decoded artwork was evicted before its waiting consumers received leases.");
                release.Set();
                var ready = Complete(pending);
                Require(ready.Kind == ArtworkResultKind.Ready && ready.Lease != null, "Ready artwork was published without a lease.");
                ready.Lease!.Dispose(); Complete(cache.WhenIdleAsync()); cache.Dispose(); Zero(cache);
                results.Add(new { Id = "decoded-publication-retention", WorkerPinUntilPublication = true, TeardownZero = true });
            }
            finally { release.Set(); marker.Dispose(); }
        }

        void InFlightTeardown()
        {
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            using var cancel = new CancellationTokenSource();
            using var cache = new ArtworkCache(sourceOpener: _ => new CodecGate(ArtworkFolder.Open(source), entered, release));
            var running = cache.RequestAsync(source, 160, cancel.Token);
            Require(entered.Wait(15000), "Codec did not enter the reserved decode scope.");
            long reserved = cache.Metrics.ReservedBytes;
            Require(reserved > 0, "Codec allocated without a reservation.");
            var queued = cache.RequestAsync(source with { Revision = "after-running" }, 80);
            cancel.Cancel(); Require(Complete(running).Kind == ArtworkResultKind.Retired, "Cancelled native work did not retire its consumer promptly.");
            Require(cache.Metrics.ReservedBytes == reserved, "Cancellation stopped charging a still-running codec.");
            cache.Dispose(); Require(Complete(queued).Kind == ArtworkResultKind.Retired, "Shutdown did not retire queued work.");
            Require(cache.Metrics.ReservedBytes == reserved, "Shutdown released native staging before codec completion.");
            release.Set(); Complete(cache.WhenIdleAsync()); Zero(cache);
            results.Add(new { Id = "cancel-and-dispose-during-codec", ReservationWhileCancelled = reserved, TeardownZero = true });
        }

        void Faults()
        {
            var counts = new ConcurrentDictionary<string, int>();
            using var oomEntered = new ManualResetEventSlim(); using var oomRelease = new ManualResetEventSlim(true);
            using var cache = new ArtworkCache(sourceOpener: s =>
            {
                int attempt = counts.AddOrUpdate(s.Revision, 1, (_, n) => n + 1);
                if (s.Revision.StartsWith("missing", StringComparison.Ordinal)) throw new FileNotFoundException();
                if (s.Revision == "fault" && attempt == 1) throw new ApplicationException("Injected worker failure");
                if (s.Revision == "oom" && attempt == 1) throw new OutOfMemoryException("Injected allocator refusal");
                if (s.Revision == "codec-oom" && attempt == 1) return new CodecGate(ArtworkFolder.Open(s), oomEntered, oomRelease, new OutOfMemoryException("Injected reserved codec refusal"));
                if (s.Revision == "corrupt")
                {
                    byte[] header = new byte[30]; new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(header, 0);
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(16, 4), 160);
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(20, 4), 100);
                    return new MemoryStream(header);
                }
                return ArtworkFolder.Open(s);
            });
            foreach (string id in new[] { "missing", "corrupt" })
            {
                Require(Complete(cache.RequestAsync(source with { Revision = id }, 80)).Kind == ArtworkResultKind.Missing, "Invalid source did not fall back.");
                Require(Complete(cache.RequestAsync(source with { Revision = id }, 80)).Kind == ArtworkResultKind.Missing && counts[id] == 1, "Negative cache did not suppress repeat source faults.");
                Require(cache.Metrics.ReservedBytes == 0, "Source failure leaked a reservation.");
            }
            Require(Complete(cache.RequestAsync(source with { Revision = "fault" }, 80)).Kind == ArtworkResultKind.WorkerFailed, "Unexpected worker fault escaped or became permanent missing art.");
            Require(Complete(cache.RequestAsync(source with { Revision = "oom" }, 80)).Kind == ArtworkResultKind.BudgetUnavailable, "Allocator refusal did not preserve fallback.");
            Require(Complete(cache.RequestAsync(source with { Revision = "codec-oom" }, 80)).Kind == ArtworkResultKind.BudgetUnavailable && oomEntered.IsSet,
                "Reserved codec allocator refusal did not preserve fallback.");
            Require(cache.Metrics.ReservedBytes == 0, "Codec allocation failure leaked its reservation.");
            foreach (string id in new[] { "fault", "oom", "codec-oom", "revised-source" })
            {
                var renewed = Complete(cache.RequestAsync(source with { Revision = id }, 80));
                Require(renewed.Lease != null && counts[id] == (id == "revised-source" ? 1 : 2), "Transient failure became a permanent negative cache entry."); renewed.Lease!.Dispose();
            }
            for (int i = 0; i < 140; i++) Complete(cache.RequestAsync(source with { Revision = "missing-" + i }, 80));
            Require(cache.Metrics.NegativeEntries <= 128, "Invalid-source cache is unbounded.");
            cache.Dispose(); Complete(cache.WhenIdleAsync()); Zero(cache);
            results.Add(new { Id = "source-worker-and-allocation-faults", cache.Metrics.WorkerFailures, cache.Metrics.Denials, TeardownZero = true });
        }

        void CapacityRenewal()
        {
            long budget;
            using (var probe = new ArtworkCache())
            {
                var result = Complete(probe.RequestAsync(source, 160)); Require(result.Lease != null, "Probe source failed.");
                budget = probe.Metrics.PeakBytes; result.Lease!.Dispose();
            }
            int opens = 0;
            using var cache = new ArtworkCache(budget, 0, s => { Interlocked.Increment(ref opens); return ArtworkFolder.Open(s); });
            var pinned = Complete(cache.RequestAsync(source, 160)).Lease!;
            var deferred = pinned.Retain();
            var image = new LeasedArtwork(cache, source with { Revision = "renew" }, () => true) { Width = 160, Height = 100 };
            var panel = new StackPanel { Children = { new TextBlock { Text = "Artwork pressure: readable fallback" }, image } };
            var host = new Window { Width = 240, Height = 160, Content = panel }; host.Show();
            Until(() => image.LastResult == ArtworkResultKind.BudgetUnavailable);
            int deniedOpens = opens; PumpFor(150);
            Require(opens == deniedOpens && !image.HasArtwork, "Budget fallback retried from paint without capacity.");
            Capture(host, "artwork-pressure-fallback");
            pinned.Dispose(); PumpFor(100);
            Require(!image.HasArtwork && cache.Metrics.RetiringBytes > 0, "Live deferred draw was evicted to satisfy a new image.");
            deferred.Dispose(); Until(() => image.HasArtwork);
            Require(cache.Metrics.PeakBytes <= budget, "Capacity renewal exceeded the artwork ledger.");
            Capture(host, "artwork-pressure-renewed");
            host.Close(); PumpFor(100); cache.Dispose(); Complete(cache.WhenIdleAsync()); PumpFor(100); Zero(cache);
            results.Add(new { Id = "pinned-pressure-and-capacity-renewal", Budget = budget, cache.Metrics.PeakBytes, cache.Metrics.Denials, NoPaintRetry = true, TeardownZero = true });
        }

        void StandIn()
        {
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            int gate = 0;
            using var cache = new ArtworkCache(sourceOpener: s =>
            {
                if (Volatile.Read(ref gate) != 0) { entered.Set(); if (!release.Wait(15000)) throw new TimeoutException(); }
                return ArtworkFolder.Open(s);
            });
            var small = Complete(cache.RequestAsync(source, 160)).Lease!;
            var image = new LeasedArtwork(cache, source, () => true) { Width = 200, Height = 125 };
            var host = new Window { Width = 240, Height = 160, Content = image };
            try
            {
                Volatile.Write(ref gate, 1); host.Show(); Until(() => entered.IsSet);
                Require(cache.Metrics.LiveLeases > 1 && !image.HasArtwork && !image.IsSettled, "The picture held at another size does not stand in, or counts as the one asked for.");
                Capture(host, "artwork-stands-in");
                release.Set(); Until(() => image.HasArtwork);
                Require(image.IsSettled, "The picture came and the art still waits.");
                PumpFor(100);
                results.Add(new { Id = "held-at-another-size-stands-in", DecodedOnceMore = true, TeardownZero = true });
            }
            finally
            {
                release.Set(); small.Dispose(); host.Close(); PumpFor(100); cache.Dispose(); Complete(cache.WhenIdleAsync()); Zero(cache);
            }
        }

        void InFlightRenewal()
        {
            long planned, markerBytes;
            using (var probe = new ArtworkCache())
            {
                var target = Complete(probe.RequestAsync(source, 160)).Lease!;
                planned = probe.Metrics.PeakBytes;
                long before = probe.Metrics.OwnedBytes;
                var marker = Complete(probe.RequestAsync(source with { Revision = "marker" }, 16)).Lease!;
                markerBytes = probe.Metrics.OwnedBytes - before;
                target.Dispose(); marker.Dispose();
            }
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            int gate = 0;
            using var cache = new ArtworkCache(planned + markerBytes, 0, s =>
            {
                if (s.Revision == "renew-in-flight" && Volatile.Read(ref gate) != 0)
                { entered.Set(); if (!release.Wait(15000)) throw new TimeoutException(); }
                return ArtworkFolder.Open(s);
            });
            var notification = Complete(cache.RequestAsync(source with { Revision = "marker" }, 16)).Lease!;
            var pin = Complete(cache.RequestAsync(source, 160)).Lease!;
            var image = new LeasedArtwork(cache, source with { Revision = "renew-in-flight" }, () => true) { Width = 160, Height = 100 };
            var host = new Window { Width = 240, Height = 160, Content = image }; host.Show();
            try
            {
                Until(() => image.LastResult == ArtworkResultKind.BudgetUnavailable);
                Volatile.Write(ref gate, 1); pin.Dispose();
                var waiting = Stopwatch.StartNew();
                while (!entered.IsSet)
                {
                    PumpRenewal();
                    Require(waiting.Elapsed < TimeSpan.FromSeconds(10), "Renewal did not enter its decoder.");
                }
                int cancellations = cache.Metrics.Cancellations;
                notification.Dispose(); PumpRenewal();
                Require(cache.Metrics.Cancellations == cancellations,
                    "A capacity notification cancelled an already-running artwork renewal.");
                release.Set(); Until(() => image.HasArtwork);
                results.Add(new { Id = "in-flight-renewal-survives-capacity-events", NoSelfCancellation = true, TeardownZero = true });
            }
            finally
            {
                release.Set(); host.Close(); PumpFor(100); cache.Dispose(); Complete(cache.WhenIdleAsync()); Zero(cache);
            }
            void PumpRenewal()
            {
                var frame = new DispatcherFrame();
                using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false, DispatcherPriority.Send), null, 100, Timeout.Infinite);
                Dispatcher.UIThread.PushFrame(frame); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        }

        void LateAuthority()
        {
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            using var cache = new ArtworkCache(sourceOpener: _ => new CodecGate(ArtworkFolder.Open(source), entered, release));
            bool authorized = true;
            var old = new LeasedArtwork(cache, source, () => authorized) { Width = 160, Height = 100 };
            var host = new Window { Width = 240, Height = 160, Content = old }; host.Show();
            Until(() => entered.IsSet);
            authorized = false;
            host.Content = new TextBlock { Text = "New viewer: no prior card" };
            PumpFor(50); Require(!old.HasArtwork, "Retired surface retained its control lease.");
            release.Set(); Complete(cache.WhenIdleAsync()); PumpFor(100);
            Require(!old.HasArtwork, "Late decode revived the previous viewer's surface.");
            Capture(host, "artwork-retired-view"); host.Close(); cache.Dispose(); Complete(cache.WhenIdleAsync()); Zero(cache);
            results.Add(new { Id = "retired-scope-late-completion", PriorSurfaceRevived = false, TeardownZero = true });
        }

        void Gallery()
        {
            using var cache = new ArtworkCache();
            var publicArt = scenes.Artwork.Take(41).ToArray();
            Require(publicArt.Length == 41, "Resource gallery needs 41 registered public samples.");
            foreach (double textScale in new[] { 1d, 1.5d })
            {
                var tiles = new WrapPanel { Width = 480 };
                for (int i = 0; i < 40; i++)
                {
                    var card = scenes.English.Player.Active.Pokemon! with
                    { InstanceId = "raster-gallery-" + i, ArtworkKey = publicArt[i].Key, Name = "Raster sample", Face = null, MaxHp = null };
                    tiles.Children.Add(new CardTile(card, false, textScale, cache, publicArt[i].Value, () => true)
                    { Width = 104, Height = 100, Margin = new Thickness(4) });
                }
                var scroll = new ScrollViewer { Content = tiles };
                var full = new LeasedArtwork(cache, publicArt[40].Value, () => true, priority: ArtworkPriority.Full) { Width = 300, Height = 240 };
                var root = new Grid { ColumnDefinitions = new ColumnDefinitions("*,320"), RowDefinitions = new RowDefinitions("Auto,*") };
                var label = new TextBlock { Text = "Synthetic resource gallery: 40 Board + one Full", FontSize = 18 };
                Grid.SetColumnSpan(label, 2); root.Children.Add(label);
                Grid.SetRow(scroll, 1); root.Children.Add(scroll);
                Grid.SetRow(full, 1); Grid.SetColumn(full, 1); root.Children.Add(full);
                var host = new Window { Width = 900, Height = 640, Content = root }; host.Show();
                foreach (double scaling in new[] { 1d, 2d, 1.25d })
                {
                    host.SetRenderScaling(scaling); PumpFor(50);
                    foreach (bool bottom in new[] { false, true, false })
                    {
                        scroll.Offset = new Vector(0, bottom ? scroll.Extent.Height : 0); PumpFor(50);
                        var images = tiles.GetVisualDescendants().OfType<LeasedArtwork>().Append(full).ToArray();
                        Until(() => images.Where(i => i.IsInViewport).All(i => i.HasArtwork));
                        Require(images.Any(i => !i.IsInViewport), "Gallery did not exercise offscreen ownership.");
                        Require(images.Where(i => !i.IsInViewport).All(i => !i.HasArtwork), "Offscreen gallery retained control leases.");
                        Require(cache.Metrics.PeakBytes <= 16 * 1024 * 1024, "40-Board/Full workload exceeded the phone ledger.");
                    }
                    if (scaling == 2) Capture(host, "artwork-40-board-full-" + (textScale > 1 ? "150" : "100"));
                }
                host.Close(); PumpFor(100); Complete(cache.WhenIdleAsync());
            }
            var metrics = cache.Metrics;
            cache.Dispose(); Complete(cache.WhenIdleAsync()); Zero(cache);
            results.Add(new { Id = "40-board-one-full-scroll-scale", TextScales = new[] { 1d, 1.5d }, RenderScales = new[] { 1d, 2d, 1.25d }, Metrics = metrics, TeardownZero = true });
        }

        void PressurePlaylet()
        {
            using var cache = new ArtworkCache(1024, 0);
            var session = new ClientSession(scenes.Catalog!);
            var view = new BattlefieldView(scenes, artwork: cache, liveFactory: _ => session);
            var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); PumpFor(50);
            CompleteUi(session.StartAsync("01-card-energy"));
            Until(() => view.Presentation != null && session.CanAdmit(DisplayStamp.Of(view.Presentation)));
            var before = view.Presentation!;
            Tap(view.Stage!.EnergyButton!);
            Until(() => session.IsTargeting && session.CanAdmit(DisplayStamp.Of(view.Presentation!)));
            var active = view.Stage!.LayoutSnapshot.Single(p => p.Id == before.Player.PlayerId + ":active");
            var target = view.Stage.TranslatePoint(active.Bounds.Center, host)!.Value;
            host.MouseDown(target, MouseButton.Left); host.MouseUp(target, MouseButton.Left);
            Until(() => view.Presentation!.Revision > before.Revision && session.CanAdmit(DisplayStamp.Of(view.Presentation)));
            Require(view.Presentation!.Player.Active.Pokemon!.AttachedEnergy.Length == before.Player.Active.Pokemon!.AttachedEnergy.Length + 1,
                "Artwork denial disabled the real targeted action.");
            Require(cache.Metrics.Denials > 0 && cache.Metrics.PeakBytes <= 1024, "Pressure playlet did not enforce its explicit denied-art workload.");
            Capture(host, "artwork-pressure-playable");
            var metrics = cache.Metrics;
            CompleteUi(session.CloseAsync()); host.Close(); PumpFor(100); CompleteUi(session.Controller.DrainShutdownAsync());
            cache.Dispose(); Complete(cache.WhenIdleAsync()); PumpFor(100); Zero(cache);
            results.Add(new { Id = "denied-art-real-engine-input", Metrics = metrics, TargetedAction = true, TeardownZero = true });

            void Tap(Control control)
            {
                var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
                host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left);
            }
        }
    }

    // Stream disposal happens after decoding but before publishing waiting leases.
    private sealed class PublicationGate(Stream inner, ManualResetEventSlim entered, ManualResetEventSlim release) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                entered.Set();
                if (!release.Wait(15000)) throw new TimeoutException("Publication gate timed out.");
                inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // SourceSize reads the first header; the next read belongs to the real codec, after reservation.
    private sealed class CodecGate(Stream inner, ManualResetEventSlim entered, ManualResetEventSlim release, Exception? codecFailure = null) : Stream
    {
        private bool _headerRead, _blocked;
        private void Gate()
        {
            if (_headerRead && !_blocked && inner.Position == 0)
            { _blocked = true; entered.Set(); if (codecFailure != null) throw codecFailure; if (!release.Wait(15000)) throw new TimeoutException("Codec gate timed out."); }
            _headerRead = true;
        }
        public override int Read(byte[] buffer, int offset, int count) { Gate(); return inner.Read(buffer, offset, count); }
        public override int Read(Span<byte> buffer) { Gate(); return inner.Read(buffer); }
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
    private static T Complete<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
    private static void Complete(Task task) => task.WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
    private static void CompleteUi(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate()) { PumpFor(10); if (timer.ElapsedMilliseconds > 15000) throw new InvalidOperationException("Artwork UI check timed out."); }
    }
    private static void PumpFor(int milliseconds)
    {
        var timer = Stopwatch.StartNew();
        do { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(5); } while (timer.ElapsedMilliseconds < milliseconds);
    }
    private static void Capture(Window host, string id)
    {
        PumpFor(50); using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No resource-check frame.");
        frame.Save("artifacts/" + id + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
    private static void Zero(ArtworkCache cache) => Require(cache.Metrics.OwnedBytes == 0 && cache.Metrics.ReservedBytes == 0 && cache.Metrics.Queued == 0 && cache.Metrics.Running == 0, "Artwork ownership/work remained after shutdown.");
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
