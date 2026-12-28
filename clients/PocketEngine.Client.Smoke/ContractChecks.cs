using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The client-contract requirements the retired WinForms suite used to carry (IMG-1, IMG-2, IMG-4, IMG-5, IMG-15, LIF-3, LIF-4,
/// INT-15, OFR-14), checked against the shipping Avalonia client. Each passing group prints its <see cref="ContractCatalog"/> name,
/// which is what the portable coverage check credits.
/// </summary>
public static class ContractChecks
{
    /// <summary>Marks the failures these checks inject on purpose.</summary>
    internal const string Marker = "contract-check-injected";

    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        var source = scenes.Artwork[scenes.English.Player.Active.Pokemon!.ArtworkKey];
        var other = scenes.Artwork.Values.First(s => s.Path != source.Path);
        ArtworkOwner(source, other);
        ArtworkLeases(source, other);
        ArtworkControl(source);
        ArtworkStale(source);
        ArtworkShutdown(source);
        MissingArt(scenes);
        Unsupported(scenes);
        Errors(scenes);
    }

    /// <summary>
    /// For the full run: a UI or task failure that no check injected is a failing check, even though the installed handlers keep the
    /// client running. Failed table operations are reported too but are not by themselves failures here.
    /// </summary>
    public static void RequireNoUnexpectedFailures()
    {
        var unexpected = ClientErrors.Recent.Where(r => r.Source != "operation" && !r.Error.ToString().Contains(Marker, StringComparison.Ordinal)).ToArray();
        Require(unexpected.Length == 0, "Unhandled client failures during the smoke run: " + string.Join("; ", unexpected.Select(r => r.Source + " " + r.Error.GetType().Name + ": " + r.Error.Message)));
    }

    // IMG-1: the cache is the one disposal owner of each raster. Consumers share it through leases; a lease releases its charge once,
    // however often it is disposed, and only the cache frees the raster, once.
    private static void ArtworkOwner(ArtworkSource source, ArtworkSource other)
    {
        var cache = new ArtworkCache();
        var pair = Complete(Task.WhenAll(cache.RequestAsync(source, 160), cache.RequestAsync(source, 160)));
        Require(pair.All(r => r.Lease != null) && ReferenceEquals(pair[0].Lease!.Pixels, pair[1].Lease!.Pixels) && cache.Metrics.Entries == 1,
            "Two requests for one raster did not share the cache's single copy.");
        Require(cache.Metrics.LiveLeases == 2, "Each consumer does not hold its own lease.");
        pair[0].Lease!.Dispose(); pair[0].Lease!.Dispose();
        Require(cache.Metrics.LiveLeases == 1 && Usable(pair[1].Lease!), "A repeated lease disposal released another consumer's charge.");
        Require(Throws<ObjectDisposedException>(() => _ = pair[0].Lease!.Pixels), "A released lease still hands out the raster.");
        var second = Complete(cache.RequestAsync(other, 160)).Lease!; second.Dispose();
        pair[1].Lease!.Dispose();
        Require(cache.Metrics.LiveLeases == 0 && cache.Metrics.OwnedBytes > 0, "Releasing the last lease freed a raster the cache still owns.");
        int evictions = cache.Metrics.Evictions;
        cache.Dispose(); cache.Dispose();
        Require(cache.Metrics.Evictions - evictions == 2 && cache.Metrics.Entries == 0 && cache.Metrics.OwnedBytes == 0, "Cache shutdown did not free each raster exactly once.");
        // In the shipping client only the cache disposes an artwork raster, and only the artwork control's draw reads one. The printed card
        // is another owner: its parts and its bakes are held by PrintedCards against card-parts.json's own bake budget. The energy effects draw the few small
        // pictures of their streaks, which are charged to the same ledger.
        foreach (var file in ShippingSources())
        {
            string text = File.ReadAllText(file), name = Path.GetFileName(file);
            if (name is not ("ArtworkCache.cs" or "CardParts.cs" or "PrintedCard.cs" or "EnergyStreak.cs"))
                Require(!Regex.IsMatch(text, @"\bPixels\s*\??\.\s*Dispose\b|\bnew\s+(?:Writeable|RenderTarget)?Bitmap\b|\bBitmap\s*\.\s*Decode"), "Raster created or disposed outside the cache: " + file);
            if (name is not ("ArtworkCache.cs" or "LeasedArtwork.cs"))
                Require(!Regex.IsMatch(text, @"\.\s*Pixels\b"), "A raster is read outside the leased artwork control: " + file);
        }
        Passed(ContractCatalog.ArtworkOwner);
    }

    // IMG-2: no consumer ever gets a raster the cache can free under it. Eviction skips leased rasters, and provider shutdown frees a
    // leased raster only when its last lease ends.
    private static void ArtworkLeases(ArtworkSource source, ArtworkSource other)
    {
        var cache = new ArtworkCache(16 * 1024 * 1024, 0);
        var held = Complete(cache.RequestAsync(source, 160)).Lease!;
        int evictions = cache.Metrics.Evictions;
        Complete(cache.RequestAsync(other, 160)).Lease!.Dispose();
        Complete(cache.RequestAsync(other, 320)).Lease!.Dispose();
        Require(cache.Metrics.Evictions > evictions && cache.Metrics.Entries == 1 && Usable(held), "Eviction freed a leased raster or kept unleased ones over target.");
        var draw = held.Retain();
        cache.Dispose();
        Require(Usable(held) && Usable(draw) && cache.Metrics.OwnedBytes > 0, "Provider shutdown freed a raster a consumer still holds.");
        Require(Complete(cache.RequestAsync(source, 160)).Kind == ArtworkResultKind.Retired, "A retired provider handed out a new lease.");
        held.Dispose();
        Require(Usable(draw), "The deferred draw lost its raster when the consumer's lease ended.");
        draw.Dispose();
        Require(cache.Metrics.OwnedBytes == 0 && cache.Metrics.Entries == 0, "The last lease did not free the retired raster.");
        Passed(ContractCatalog.ArtworkLeases);
    }

    // IMG-4: Avalonia's Image, like WinForms' PictureBox, never disposes what it shows, so the client never gives it a raster. The
    // leased artwork control owns one lease and lets go of it when a new size replaces it and when it leaves the tree.
    private static void ArtworkControl(ArtworkSource source)
    {
        var cache = new ArtworkCache();
        var image = new LeasedArtwork(cache, source, () => true) { Width = 120, Height = 80 };
        var host = new Window { Width = 400, Height = 300, Content = new StackPanel { Children = { image } } }; host.Show();
        Until(() => image.HasArtwork, "The artwork control did not load its art.");
        Until(() => cache.Metrics.Entries == 1 && cache.Metrics.CacheBytes == 0, "The first raster is not held by the control.");
        image.Width = 360; Pump();
        Until(() => image.HasArtwork && cache.Metrics.Entries == 2 && cache.Metrics.CacheBytes > 0 && cache.Metrics.LeasedBytes > 0,
            "Replacing the image at a new size did not release the previous lease.");
        host.Close();
        Until(() => cache.Metrics.LiveLeases == 0, "Detaching the control did not release its lease.");
        Require(!image.HasArtwork, "A detached control kept its image.");
        foreach (var file in ShippingSources())
            Require(!Regex.IsMatch(File.ReadAllText(file), @"\bnew\s+(?:Image|ImageBrush)\b|\bImage\s*\{|\bImageBrush\s*\{|\bnew\s+Avalonia\.Controls\.Image\b"),
                "A control that does not own its image is given art directly: " + file);
        cache.Dispose(); Complete(cache.WhenIdleAsync());
        Require(cache.Metrics.OwnedBytes == 0 && cache.Metrics.ReservedBytes == 0, "Control teardown leaked artwork ownership.");
        Passed(ContractCatalog.ArtworkControl);
    }

    // IMG-5: a decode finishes off the UI thread; the control assigns it on the UI thread, only if it is still attached, its request
    // is still the current one and it is still authorized. Anything else is released without being shown.
    private static void ArtworkStale(ArtworkSource source)
    {
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var cache = new ArtworkCache(sourceOpener: Gate(entered, release));
        // A current completion is assigned on the UI thread.
        bool onUi = true; int assigned = 0;
        var fresh = new LeasedArtwork(cache, source, () => true) { Width = 120, Height = 80 };
        fresh.ResultChanged += () => { onUi &= Dispatcher.UIThread.CheckAccess(); if (fresh.HasArtwork) assigned++; };
        var host = new Window { Width = 400, Height = 300, Content = new StackPanel { Children = { fresh } } }; host.Show();
        Until(() => fresh.HasArtwork, "A current completion was not assigned.");
        Require(onUi && assigned > 0, "Artwork was assigned off the UI thread.");
        host.Close(); Until(() => cache.Metrics.LiveLeases == 0, "The fresh control kept its lease.");

        // Authority withdrawn while the decode runs (a new publication or hand-off): the result is released, not shown.
        bool allowed = true;
        var revoked = new LeasedArtwork(cache, source with { Revision = "slow-revoked" }, () => allowed) { Width = 120, Height = 80 };
        host = new Window { Width = 400, Height = 300, Content = new StackPanel { Children = { revoked } } }; host.Show();
        Until(() => entered.IsSet, "The gated decode did not start.");
        allowed = false; release.Set();
        Until(() => cache.Metrics.Running == 0 && cache.Metrics.Queued == 0, "The gated decode did not finish.");
        Pump(); Pump();
        Require(!revoked.HasArtwork && cache.Metrics.LiveLeases == 0, "A completion was assigned after its authority ended.");
        host.Close(); Pump();

        // The control leaves the tree while its decode runs: the late result is released.
        entered.Reset(); release.Reset();
        int entries = cache.Metrics.Entries;
        var detached = new LeasedArtwork(cache, source with { Revision = "slow-detached" }, () => true) { Width = 120, Height = 80 };
        host = new Window { Width = 400, Height = 300, Content = new StackPanel { Children = { detached } } }; host.Show();
        Until(() => entered.IsSet, "The second gated decode did not start.");
        host.Close(); Pump(); release.Set();
        Until(() => cache.Metrics.Running == 0 && cache.Metrics.Queued == 0, "The detached decode did not finish.");
        Pump(); Pump();
        Require(!detached.HasArtwork && cache.Metrics.LiveLeases == 0 && cache.Metrics.Entries == entries, "A detached control kept or published a late completion.");

        // A newer request replaces one still decoding: only the newer one is shown.
        entered.Reset(); release.Reset();
        var replaced = new LeasedArtwork(cache, source with { Revision = "slow-replaced" }, () => true) { Width = 120, Height = 80 };
        host = new Window { Width = 400, Height = 300, Content = new StackPanel { Children = { replaced } } }; host.Show();
        Until(() => entered.IsSet, "The third gated decode did not start.");
        replaced.Width = 360; Pump(); release.Set();
        Until(() => replaced.HasArtwork && cache.Metrics.Running == 0 && cache.Metrics.Queued == 0, "The newer request was not shown.");
        Pump(); Pump();
        Require(cache.Metrics.Entries == entries + 1, "The replaced request's stale completion was published beside the newer one.");
        host.Close(); Until(() => cache.Metrics.LiveLeases == 0, "Replacement teardown kept a lease.");
        cache.Dispose(); Complete(cache.WhenIdleAsync());
        Require(cache.Metrics.OwnedBytes == 0 && cache.Metrics.ReservedBytes == 0, "Stale completions leaked artwork ownership.");
        Passed(ContractCatalog.ArtworkStale);
    }

    // IMG-15: shutdown retires queued work at once, leaves the decode already running to finish (codecs are not aborted), then frees
    // what it owns exactly once and answers Retired, without throwing, from then on.
    private static void ArtworkShutdown(ArtworkSource source)
    {
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var opened = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var gate = Gate(entered, release);
        var cache = new ArtworkCache(sourceOpener: s => { opened.Enqueue(s.Revision); return gate(s); });
        Complete(cache.RequestAsync(source, 160)).Lease!.Dispose();
        Require(cache.Metrics.Entries == 1 && cache.Metrics.CacheBytes > 0, "The cached raster is missing before shutdown.");
        var running = cache.RequestAsync(source with { Revision = "slow-running" }, 160);
        Until(() => entered.IsSet, "The running decode did not start.");
        var queued = cache.RequestAsync(source with { Revision = "queued" }, 160);
        Require(cache.Metrics.Running == 1 && cache.Metrics.Queued == 1, "The shutdown fixture is not one running and one queued decode.");
        int evictions = cache.Metrics.Evictions;
        cache.Dispose();
        Require(Complete(queued).Kind == ArtworkResultKind.Retired, "Shutdown did not retire queued work.");
        Require(Complete(running).Kind == ArtworkResultKind.Retired, "Shutdown did not retire the running request's waiter.");
        Require(cache.Metrics.Running == 1, "Shutdown abandoned a decode that cannot be interrupted.");
        Require(cache.Metrics.Evictions - evictions == 1 && cache.Metrics.Entries == 0, "Shutdown did not free the cached raster exactly once.");
        Require(Complete(cache.RequestAsync(source, 160)).Kind == ArtworkResultKind.Retired, "A retired provider did not answer Retired.");
        cache.Dispose();
        release.Set(); Complete(cache.WhenIdleAsync());
        var after = cache.Metrics;
        Require(after.Running == 0 && after.Entries == 0 && after.OwnedBytes == 0 && after.ReservedBytes == 0 && after.Evictions - evictions == 1,
            "The finished decode was published or freed twice after shutdown.");
        Require(!opened.Contains("queued"), "Queued work was decoded after shutdown.");
        Passed(ContractCatalog.ArtworkShutdown);
    }

    // LIF-3: with every card's art missing or damaged, the live table still names every card, shows its full rules, offers and plays
    // its actions, and reports nothing as missing rules data.
    private static void MissingArt(PreparedScenes scenes)
    {
        string folder = Path.Combine(Path.GetTempPath(), "pocket-missing-art-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string damaged = Path.Combine(folder, "damaged.webp");
        File.WriteAllBytes(damaged, [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBPVP8 "u8, .. new byte[40]]);
        try
        {
            int index = 0;
            var broken = scenes.Artwork.ToImmutableDictionary(p => p.Key, p => p.Value with
                { Path = index++ % 2 == 0 ? Path.Combine(folder, "missing-" + index + ".webp") : damaged, Revision = "broken-" + index });
            var data = scenes with { Artwork = broken };
            int failures = ClientErrors.Recent.Count;
            var session = new ClientSession(scenes.Catalog!);
            var view = new BattlefieldView(data, liveFactory: _ => session);
            var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();
            Complete(session.StartAsync("01-card-energy"));
            Until(() => view.Presentation is { } p && session.CanAdmit(DisplayStamp.Of(p)), "The live match did not become playable without art.");
            var tiles = view.GetVisualDescendants().OfType<CardTile>().Where(t => t.Artwork.HasSource && t.Artwork.IsInViewport).ToArray();
            Require(tiles.Length > 0, "No card on the table asked for art.");
            Until(() => tiles.All(t => t.Artwork.LastResult == ArtworkResultKind.Missing && !t.Artwork.HasArtwork), "Missing or damaged art did not fall back.");
            var active = view.Presentation!.Player.Active.Pokemon!;
            var activeTile = tiles.First(t => t.Card.InstanceId == active.InstanceId);
            Require(Texts(activeTile).Any(t => t.Contains(active.Name, StringComparison.Ordinal)), "The Active card lost its name without art.");
            view.Inspect(active); Pump();
            var details = Texts(view.Inspection!).ToArray();
            Require(details.Any(t => t.Contains(active.Name, StringComparison.Ordinal)), "Inspection lost the card's name without art.");
            Require(active.Face != null, "The Active card has no face to inspect.");
            foreach (var attack in active.Face!.Attacks)
                Require(details.Any(t => t.Contains(attack.Name, StringComparison.Ordinal)), "Inspection lost an attack without art: " + attack.Name);
            if (active.Face.RulesText is { Length: > 0 } rules)
                Require(details.Any(t => t.Contains(rules[..Math.Min(20, rules.Length)], StringComparison.Ordinal)), "Inspection lost the rules text without art.");
            view.CloseOverlay(); Pump();
            var attach = view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.AttachEnergy);
            int attached = Attached(view.Presentation);
            Require(Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), attach.Id)), "The offered action was refused without art.");
            Until(() => view.Presentation is { } p && session.CanAdmit(DisplayStamp.Of(p)) && Attached(p) > attached, "Playing an action without art did not reach the match.");
            Require(ClientErrors.Recent.Count == failures && view.ErrorNoticeText == null, "Missing art was reported as a failure.");
            Require(!Texts(view).Any(t => t.Contains("could not be loaded", StringComparison.OrdinalIgnoreCase)), "Missing art was reported as missing match data.");
            Capture(host, "missing-art-live-360x640");
            host.Close(); Pump();
            Complete(session.CloseAsync());
        }
        finally { Directory.Delete(folder, true); }
        Passed(ContractCatalog.MissingArt);

        static int Attached(BattlefieldPresentation model) =>
            new[] { model.Player.Active.Pokemon }.Concat(model.Player.Bench.Select(s => s.Pokemon)).OfType<CardPresentation>().Sum(c => c.AttachedEnergy.Length);
    }

    // INT-15, OFR-14: a choice of an unknown kind or with a malformed shape is never drafted or submitted. The table says it cannot be
    // answered here, draws no answers and no OK, dims nothing, and every card stays open to inspect.
    private static void Unsupported(PreparedScenes scenes)
    {
        var english = scenes.English;
        var token = new DecisionToken(english.SessionId, 1, english.ViewerId);
        var valid = new ChoicePresentation("context", ChoiceKindView.Confirm, "Question", 1, 1,
            [new ChoiceOptionPresentation("yes", "Yes", null), new ChoiceOptionPresentation("no", "No", null)], [], null);
        var select = new ChoicePresentation("select", ChoiceKindView.Select, "Pick", 1, 1, [], [new ChoiceCandidatePresentation("c1", "One", 1, null)], null);
        var distribute = new ChoicePresentation("distribute", ChoiceKindView.Distribute, "Split", 1, 2, [], [new ChoiceCandidatePresentation("c1", "One", 2, null)], new AllocationView(2));
        Require(ChoiceDraft.IsSupported(valid) && ChoiceDraft.IsSupported(select) && ChoiceDraft.IsSupported(distribute), "A well-formed choice was refused.");
        var invalid = new (string Name, ChoicePresentation Choice)[]
        {
            ("unknown-kind", valid with { Kind = (ChoiceKindView)999 }), ("no-context", valid with { ContextId = "" }),
            ("negative-min", valid with { MinCount = -1 }), ("min-over-max", valid with { MinCount = 2, MaxCount = 1 }),
            ("missing-options", valid with { Options = default }), ("missing-candidates", valid with { Candidates = default }),
            ("duplicate-option", valid with { Options = [new("yes", "Yes", null), new("yes", "Again", null)] }),
            ("null-option", valid with { Options = [null!] }), ("blank-option", valid with { Options = [new(" ", "Blank", null)] }),
            ("null-candidate", select with { Candidates = [null!] }), ("negative-limit", select with { Candidates = [new("c1", "One", -1, null)] }),
            ("duplicate-candidate", select with { Candidates = [new("c1", "One", 1, null), new("c1", "Again", 1, null)] }),
            ("negative-allocation", distribute with { Allocation = new AllocationView(-1) }),
        };
        foreach (var (name, choice) in invalid)
        {
            Require(!ChoiceDraft.IsSupported(choice), "A malformed choice was accepted: " + name);
            var model = english with { Decision = new DecisionPresentation(token, "Prompt", [], null, choice) };
            var view = new BattlefieldView(scenes with { English = model, Spanish = model });
            var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump(); Pump();
            Require(view.ChoiceUnsupported && view.ChoiceShown == null, name + ": the table did not state an unsupported choice.");
            var banner = view.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "choice_banner");
            Require(banner != null && Texts(banner).Any(t => t == SceneText.T(false, "choice-unsupported")), name + ": no notice that the choice cannot be answered.");
            var named = view.GetVisualDescendants().OfType<Control>().Select(c => c.Name ?? "").ToArray();
            Require(!named.Any(n => n is "submit_choice" or "list_pick_tray" or "choice_eye" || n.StartsWith("confirm_", StringComparison.Ordinal)
                || n.StartsWith("choice_candidate_", StringComparison.Ordinal) || n.StartsWith("choice_slot_", StringComparison.Ordinal)), name + ": an answer or OK was offered.");
            Require(!view.GetVisualDescendants().OfType<CardTile>().Any(t => t.RingVisible), name + ": a card glows as an answer.");
            var active = view.Presentation!.Player.Active.Pokemon!;
            view.Inspect(active); Pump();
            Require(view.Inspection?.Card.InstanceId == active.InstanceId, name + ": the board cannot be inspected.");
            view.CloseOverlay(); Pump();
            // The notice sits over the top of the board; a tap on the card under it still opens the card.
            var theirs = view.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == view.Presentation.Opponent.Active.Pokemon!.InstanceId);
            var under = theirs.TranslatePoint(new Point(theirs.Bounds.Width / 2, 8), host)!.Value;
            var pill = view.GetVisualDescendants().OfType<Border>().First(b => b.Name == "choice_banner");
            Require(new Rect(pill.TranslatePoint(default, host)!.Value, pill.Bounds.Size).Contains(under), name + ": the tap fixture is not under the notice.");
            host.MouseDown(under, global::Avalonia.Input.MouseButton.Left); host.MouseUp(under, global::Avalonia.Input.MouseButton.Left); Pump(); Pump();
            Require(view.Inspection?.Card.InstanceId == theirs.Card.InstanceId, name + ": a tap on the opponent's Active did not open it.");
            view.CloseOverlay(); Pump();
            if (name == "unknown-kind") Capture(host, "choice-unsupported-360x640");
            host.Close(); Pump();
        }
        Passed(ContractCatalog.Unsupported);
    }

    // LIF-4: the handlers App installs for every host catch UI-thread and unobserved task failures; each failure keeps a reference
    // and the full exception in a bounded in-memory ring, and the table shows only "Something went wrong" with the reference, on the
    // UI thread, whichever thread reported it.
    private static void Errors(PreparedScenes scenes)
    {
        Require(ClientErrors.Installed, "The process error handlers are not installed by App.");
        // A task an earlier check left faulted and unobserved is reported when the GC finalizes it, which can fall between the UI failure below and its
        // check, replacing that notice with its own reference. Finalize those now, and read each notice when it is raised (the table shows it first), since a
        // task can still be finalized later.
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var view = new BattlefieldView(scenes);
        var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();
        var notices = new Dictionary<string, string?>(StringComparer.Ordinal);
        void Read(string raised) => notices[raised] = view.ErrorNoticeText;
        bool Noticed(string raised) => notices.GetValueOrDefault(raised)?.Contains(raised, StringComparison.Ordinal) == true;
        ClientErrors.Shown += Read;
        string secret = "Private hand: Mewtwo ex " + Marker;
        Dispatcher.UIThread.Post(() => throw new InvalidOperationException(secret));
        Pump(); Pump();
        var ui = ClientErrors.Recent.LastOrDefault(r => r.Source == "ui" && r.Error.Message == secret);
        Require(ui != null && ui.Reference.Length == 8, "A UI-thread failure was not recorded with a reference.");
        Until(() => Noticed(ui!.Reference), "The UI failure's notice did not show its reference.");
        SafeNotice(notices[ui!.Reference]);

        UnobservedFault(secret);
        string? task = null;
        Until(() =>
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            task = ClientErrors.Recent.LastOrDefault(r => r.Source == "task" && r.Error.ToString().Contains(Marker, StringComparison.Ordinal))?.Reference;
            return task != null;
        }, "An unobserved task failure was not recorded.");
        Until(() => Noticed(task!), "The task failure's notice did not replace the previous one.");
        SafeNotice(notices[task!]);

        bool shownOnUi = false;
        void Probe(string _) => shownOnUi = Dispatcher.UIThread.CheckAccess();
        ClientErrors.Shown += Probe;
        string reference = Complete(Task.Run(() => ClientErrors.Report("operation", new IOException(secret))));
        Until(() => Noticed(reference), "A background report did not reach the table.");
        ClientErrors.Shown -= Probe;
        ClientErrors.Shown -= Read;
        Require(shownOnUi, "The failure notice was raised off the UI thread.");
        SafeNotice(notices[reference]);
        Capture(host, "error-notice-360x640");

        var notice = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "error_notice");
        var point = notice.TranslatePoint(new Point(notice.Bounds.Width / 2, notice.Bounds.Height / 2), host)!.Value;
        host.MouseDown(point, global::Avalonia.Input.MouseButton.Left); host.MouseUp(point, global::Avalonia.Input.MouseButton.Left); Pump();
        Require(view.ErrorNoticeText == null, "Tapping the notice did not dismiss it.");

        for (int i = 0; i < ClientErrors.Capacity + 6; i++) ClientErrors.Report("operation", new InvalidOperationException(Marker + " " + i));
        Pump();
        Require(ClientErrors.Recent.Count == ClientErrors.Capacity && ClientErrors.Recent[^1].Error.Message.EndsWith(" " + (ClientErrors.Capacity + 5), StringComparison.Ordinal),
            "The in-memory failure ring is not bounded to its newest records.");
        host.Close(); Pump();
        Passed(ContractCatalog.Errors);

        void SafeNotice(string? shown)
        {
            string text = shown ?? "";
            Require(text.StartsWith("Something went wrong.", StringComparison.Ordinal) && !text.Contains("Mewtwo", StringComparison.Ordinal)
                && !text.Contains(" at ", StringComparison.Ordinal) && !text.Contains("Exception", StringComparison.Ordinal), "The failure notice is not safe: " + text);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UnobservedFault(string message)
    {
        var faulted = Task.Run(() => throw new InvalidOperationException(message));
        ((IAsyncResult)faulted).AsyncWaitHandle.WaitOne(15000);
    }

    private static Func<ArtworkSource, Stream> Gate(ManualResetEventSlim entered, ManualResetEventSlim release) => s =>
    {
        if (s.Revision.StartsWith("slow", StringComparison.Ordinal)) { entered.Set(); if (!release.Wait(15000)) throw new TimeoutException(); }
        return ArtworkFolder.Open(s);
    };

    private static bool Usable(ArtworkLease lease)
    {
        var bitmap = lease.Pixels;
        if (bitmap.PixelSize.Width <= 0) return false;
        IntPtr buffer = Marshal.AllocHGlobal(4);
        try { bitmap.CopyPixels(new PixelRect(0, 0, 1, 1), buffer, 4, 4); return true; }
        catch (Exception error) when (error is ObjectDisposedException or NullReferenceException or InvalidOperationException) { return false; }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static IEnumerable<string> ShippingSources()
    {
        var root = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (root != null && !File.Exists(Path.Combine(root.FullName, "PocketEngine.sln"))) root = root.Parent;
        Require(root != null, "Repository root not found from " + Directory.GetCurrentDirectory());
        var files = new[] { "PocketEngine.Client.Avalonia", "PocketEngine.Client.Desktop", "PocketEngine.Client.Android" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(root!.FullName, "clients", p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")).ToArray();
        Require(files.Length > 20, "Shipping client sources not found.");
        return files;
    }

    // A baked printed card has no text blocks; it carries its printed text as its accessible name, which is what reads it aloud.
    private static IEnumerable<string> Texts(Visual root) => root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")
        .Concat(root.GetVisualDescendants().OfType<CardFace>().Where(f => f.IsPrinted).SelectMany(f => f.GetVisualDescendants().OfType<Control>())
            .Select(c => global::Avalonia.Automation.AutomationProperties.GetName(c) ?? "").Where(n => n.Length > 0));
    private static bool Throws<T>(Action action) where T : Exception { try { action(); return false; } catch (T) { return true; } }
    private static void Passed(string name) => Console.WriteLine("ok - " + name);
    private static void Capture(Window host, string name)
    {
        Pump();
        using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
        frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
    private static T Complete<T>(Task<T> task) { Until(() => task.IsCompleted, "A client task did not finish."); return task.GetAwaiter().GetResult(); }
    private static void Complete(Task task) { Until(() => task.IsCompleted, "A client task did not finish."); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> condition, string message)
    {
        var clock = Stopwatch.StartNew();
        while (!condition()) { if (clock.ElapsedMilliseconds > 20000) throw new InvalidOperationException(message); Pump(); }
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(20); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
