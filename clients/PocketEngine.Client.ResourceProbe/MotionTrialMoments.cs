using Avalonia;
using Avalonia.Controls;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;
using PocketEngine.Tests;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>What was held before any card was opened, and after all of them were closed again: pictures in use, and bytes of art, of printed cards and of managed memory. Pictures that are only kept for later are given back first.</summary>
public sealed record MotionMemory(int Closed, int InUseBefore, int InUseAfter, long ArtBefore, long ArtAfter, long PrintedBefore, long PrintedAfter, long ManagedBefore, long ManagedAfter);

/// <summary>
/// The rest of Milestone 9 on the phone (E5): coin flips and Special Conditions, which a real match has too few of; what the player does in setup and with the hand; and
/// what closed cards leave behind.
/// </summary>
public sealed partial class MotionTrialHost
{
    /// <summary>The prepared matches that are measured, for what is in them. Their other steps are measured in a real match.</summary>
    public static readonly string[] MomentScenes = ["coins", "many-coins", "ability-coin", "recovery", "poison", "burn", "paralysis", "confusion", "ability-heal", "evolve"];

    /// <summary>
    /// Plays each prepared match once a round. Beside the whole of it, each step with coins or a condition is a run of its own, so that a pause in it is not lost among the frames of an attack.
    /// </summary>
    public Task MeasureMomentsAsync(double pace = 1) => OnTableAsync(async (view, _, host) =>
    {
        var (cards, rules) = _scenes!.Catalog!.Content; int match = 5000;
        for (int round = 1; round <= _rounds; round++)
            foreach (string name in MomentScenes)
            {
                var scene = MotionScenes.Play(name, "A", cards, rules); var id = new SessionId(++match);
                host.MotionPace = 0; view.ShowPreview(scene.Before with { SessionId = id }); await StillAsync(view);
                int[] before = []; var played = new TaskCompletionSource<string?>(); long started = 0; double prepared = 0;
                void Left() => before = Work();
                void Played(IEnumerable<MotionKind> kinds, long from, double time) { started = Nanoseconds(from); prepared = Math.Round(time, 1); played.TrySetResult(null); }
                void Skipped(IEnumerable<MotionKind> kinds, string why) { Log(new { Event = "skipped", Round = round, Method = name, Why = why }); played.TrySetResult(why); }
                view.Motion.Left += Left; view.Motion.Played += Played; view.Motion.Skipped += Skipped;
                try
                {
                    host.MotionPace = pace; view.ShowPreview(scene.After with { SessionId = id });
                    var steps = view.Motion.Script?.Plan.Steps ?? throw new InvalidOperationException(name + " does not play.");
                    // The steps go by the clock that starts with the first frame that has the cards.
                    await UntilAsync(() => view.Motion.Synchronized || played.Task.IsCompleted || !view.Motion.Playing); long shown = Now() - (long)(view.Motion.Elapsed * 1e6);
                    await UntilAsync(() => played.Task.IsCompleted || !view.Motion.Playing);
                    if (!played.Task.IsCompleted) throw new InvalidOperationException(name + " was stopped on its way.");
                    if (await played.Task != null) continue;
                    long end = Now();
                    Add(new(round, name, 1, started, end, prepared, Scale) { Work = [.. Work().Zip(before, (now, then) => now - then)], Prepared = PreparedOf(view) });
                    foreach (var step in steps.Where(s => s.Kind is MotionKind.Coins or MotionKind.Status or MotionKind.Cure))
                        Add(new(round, $"{step.Kind}, {name}", 1, shown + (long)(step.Start * 1e6), shown + (long)(step.End * 1e6), prepared, Scale));
                }
                finally { view.Motion.Left -= Left; view.Motion.Played -= Played; view.Motion.Skipped -= Skipped; }
                await UntilAsync(() => !view.Moving);
            }
        view.ShowPreview(null);
    });

    /// <summary>A Basic placed on the Active Spot, a second on the Bench, both taken back, one let go where it can't go, and the hand opened and closed, once a round.</summary>
    public Task MeasureSetupAsync(double pace = 1) => OnTableAsync(async (view, session, host) =>
    {
        for (int deal = 0; view.Presentation?.Decision?.Opening is not { Candidates.Length: >= 2 }; deal++)
        {
            if (deal == 20) throw new InvalidOperationException("Twenty deals never gave two Basics.");
            await session.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4"); await Settled(view, session);
        }
        string[] basics = [.. view.Presentation!.Decision!.Opening!.Candidates.Take(2).Select(c => c.InstanceId)];
        for (int round = 1; round <= _rounds; round++)
        {
            await Take("Place, Active Spot", () => Place(basics[0], []));
            await Take("Place, Bench", () => Place(basics[0], [basics[1]]));
            await Take("Take back, Bench", () => Place(basics[0], []));
            await Take("Take back, Active Spot", () => Place("", []));
            await Take("Failed drop", () => { view.Glides.LetGo(basics[0], new(new Point(view.Bounds.Width / 2, view.Bounds.Height * .15), 90)); return Task.CompletedTask; });
            await Take("Open the hand", () => { view.ExpandHand(true); return Task.CompletedTask; });
            await Take("Close the hand", () => { view.ExpandHand(false); return Task.CompletedTask; });

            Task Place(string active, string[] bench) => session.EditOpeningAsync(DisplayStamp.Of(view.Presentation!), new PlaceOpeningIntent(active, [.. bench]));
            async Task Take(string method, Func<Task> act)
            {
                await Rested(view, session);
                host.MotionPace = pace; var before = Work(); int glides = view.Glides.Count; long tapped = Now(), start = 0;
                // The glide begins where the table is laid out, and that is before its first frame.
                view.LayoutUpdated += Look;
                void Look(object? sender, EventArgs e) { if (start == 0 && view.Glides.Count > glides) start = Now(); }
                try { await act(); await UntilAsync(() => start != 0); } finally { view.LayoutUpdated -= Look; }
                await UntilAsync(() => !view.Glides.Gliding.Any());
                Add(new(round, method, 1, start, Now(), Math.Round((start - tapped) / 1e6, 1), Scale) { Work = [.. Work().Zip(before, (now, then) => now - then)] });
                host.MotionPace = 0; await Settled(view, session);
            }
        }
    });

    /// <summary>Opens each card of the hand to read it and closes it before its large picture is there, many times over, and says what is still held then.</summary>
    public async Task MeasureMemoryAsync(int times = 30)
    {
        await OnTableAsync(async (view, session, host) =>
        {
            await session.StartAsync("01-card-energy"); await Rested(view, session);
            var before = await HeldAsync(); host.MotionPace = 1;
            var hand = view.Presentation!.Hand.Cards;
            for (int i = 0; i < times; i++)
            {
                view.Inspect(hand[i % hand.Length]); await Task.Delay(30);
                view.CloseOverlay(); await UntilAsync(() => !view.Sheets.Any(s => s.Rides.Any || s.Leaving > 0));
            }
            host.MotionPace = 0; await Rested(view, session);
            var after = await HeldAsync();
            Memory = new(times, before.InUse, after.InUse, before.Art, after.Art, before.Printed, after.Printed, before.Managed, after.Managed);
            Log(new { Event = "memory", Memory });
        });

        async Task<(int InUse, long Art, long Printed, long Managed)> HeldAsync()
        {
            await Task.Delay(_rest * 2 + TimeSpan.FromMilliseconds(200)); ResourceManager.ReleaseIdle(); await Task.Delay(100);
            var held = ResourceManager.Snapshot();
            return (_view!.Artwork.Metrics.LiveLeases, held[ResourceOwner.Artwork].HeldBytes, held[ResourceOwner.PrintedBakes].HeldBytes, GC.GetTotalMemory(true));
        }
    }
    /// <summary>What the last <see cref="MeasureMemoryAsync"/> found.</summary>
    public MotionMemory? Memory { get; private set; }

    private double Scale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
    private void Add(MotionRun run) { _runs.Add(run); Log(new { Event = "run", Run = run }); }
    private Task Settled(BattlefieldView view, ClientSession session) => UntilAsync(() => !view.Moving && view.Presentation is { } model && session.CurrentStamp == DisplayStamp.Of(model)
        && (model.Result != null || model.Decision != null && session.CanAdmit(DisplayStamp.Of(model))));

    /// <summary>The table is ready for the next move, with every picture, and has been still for a moment.</summary>
    private async Task Rested(BattlefieldView view, ClientSession session) { await Settled(view, session); await StillAsync(view); }
    /// <summary>A new table is laid out a few times while its pictures come, and one of those would end a move that had begun.</summary>
    private async Task StillAsync(BattlefieldView view)
    {
        await Task.Delay(_rest + TimeSpan.FromMilliseconds(100)); await UntilAsync(() => ArtReady(view) && view.CanMove);
        await Task.Delay(100); await UntilAsync(() => ArtReady(view) && view.CanMove);
    }

    /// <summary>Measures on a table of its own, in place of the trial's, with nothing moving until <paramref name="measure"/> says so.</summary>
    private async Task OnTableAsync(Func<BattlefieldView, ClientSession, ClientHost, Task> measure)
    {
        if (_busy || !Ready) { Log(new { Event = "not-ready" }); return; }
        _busy = true; _runs.Clear(); _controls.IsVisible = false;
        var host = new ClientHost(_view!.Artwork) { MotionPace = 0 };
        ClientSession? session = null; BattlefieldView? view = null; bool done = false;
        try
        {
            view = new BattlefieldView(_scenes, artwork: _view.Artwork, liveFactory: scenes => session = new ClientSession(scenes.Catalog!, nextSeed: () => 700), host: host) { IsHitTestVisible = false };
            _table.Children.Insert(1, view); _view.IsVisible = false;
            await UntilAsync(() => session != null);
            // Something has to change every frame, or a frame that shows everything at rest looks like one that came late.
            var dot = Add(new Border { Background = ClientTheme.Brush("table") }, new Size(2, 2));
            dot.Place(default); dot.Shuttle(new Vector(0, 40), TimeSpan.FromSeconds(.5));
            await session!.StartAsync("01-card-energy"); await Settled(view, session);
            await measure(view, session, host);
            done = true;
        }
        catch (Exception error) { Fail(error); }
        finally
        {
            _layer.Children.Clear();
            if (view != null) _table.Children.Remove(view);
            _view.IsVisible = true; _controls.IsVisible = true; _busy = false;
            if (session != null) await session.CloseAsync();
            if (done) Log(new { Event = "done", Runs = _runs.Count });
        }
    }
}
