using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>
/// What a run of <see cref="MotionTrialHost.MeasureScrollAsync"/> says beside its frames: of the cards on screen, the share that was without its art,
/// on average while the list moved; how long after it stopped the last one had it; the most memory all images took meanwhile; the cards passed;
/// and the pictures decoded, with those that needed a raster of their own.
/// </summary>
public sealed record ScrollRun(double Unfinished, double FinishedMs, long PeakBytes, int Passed, int Decoded, int NewRasters);

/// <summary>
/// The Milestone 8 B3 trial: every released card in one scrolling list, drawn as the card browser draws it. Asked with "measure-scroll" it scrolls
/// slowly, as a finger does, and fast, as a flick does; by hand the list is there to be scrolled.
/// </summary>
public sealed partial class MotionTrialHost
{
    /// <summary>In dp per second. A flick starts at its speed and slows down to a fifth of it: slower still, a frame can pass with nothing to show, which would count as late.</summary>
    public static readonly (string Name, double Speed)[] Scrolls = [("drag", 400), ("flick", 3000)];
    private ImmutableArray<LibraryCard> _library;
    private Panel? _browser;

    private async Task<(CardGrid Grid, ScrollViewer Scroll)> OpenGridAsync(bool withArt = false)
    {
        if (_library.IsDefault) _library = await _scenes!.Catalog!.LibraryAsync(CultureInfo.GetCultureInfo("en"));
        CloseGrid();
        var grid = new CardGrid(_view!.Artwork, key => _scenes!.Artwork.GetValueOrDefault(key), textScale: 1);
        grid.Show(withArt ? [.. _library.Where(c => _scenes!.Artwork.ContainsKey(c.Card.ArtworkKey))] : _library);
        var scroll = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Background = ClientTheme.Brush("table") };
        _browser = new Panel { Children = { scroll } };
        _view.IsVisible = false; _table.Children.Add(_browser); ShowControls();
        return (grid, scroll);
    }

    private void CloseGrid()
    {
        if (_browser != null) _table.Children.Remove(_browser);
        _browser = null; _view!.IsVisible = true; ShowControls();
    }

    /// <summary>Every speed, <c>rounds</c> times over, each time over cards the run before did not show, so that none is there already. Only cards that have art: one without costs less.</summary>
    public async Task MeasureScrollAsync()
    {
        if (_busy || !Ready) { Log(new { Event = "not-ready" }); return; }
        _busy = true; _runs.Clear(); _scrollRuns.Clear(); _controls.IsVisible = false;
        try
        {
            double next = 0;
            for (int round = 1; round <= _rounds; round++)
                foreach (var (name, speed) in Scrolls)
                {
                    var (grid, scroll) = await OpenGridAsync(withArt: true);
                    await UntilAsync(() => grid.DrawnCount > 0 && scroll.Extent.Height > scroll.Viewport.Height);
                    double way = Way(speed, name == "flick") + 2 * scroll.Viewport.Height;
                    if (next + way > scroll.Extent.Height - scroll.Viewport.Height) next = 0;
                    scroll.Offset = new Vector(0, next);
                    double prepared = await FinishedAsync(grid);
                    await Task.Delay(_rest); await Task.Delay(_rest);
                    next += way;
                    var (run, seen) = await ScrollAsync(round, "Drawn " + name, grid, scroll, speed, name == "flick", prepared);
                    _runs.Add(run); _scrollRuns.Add(seen); Log(new { Event = "run", Run = run, Scroll = seen });
                }
            Log(new { Event = "done", Runs = _runs.Count });
        }
        catch (Exception error) { Fail(error); }
        finally { CloseGrid(); _controls.IsVisible = true; _busy = false; }
    }
    /// <summary>What each run of the last scroll measurement says beside its frames, in the order of <see cref="Runs"/>.</summary>
    public IReadOnlyList<ScrollRun> ScrollRuns => _scrollRuns;
    private readonly List<ScrollRun> _scrollRuns = [];

    /// <summary>How far the list goes in a run. A flick loses its speed evenly.</summary>
    private double Way(double speed, bool flick) => speed * _length.TotalSeconds * (flick ? .6 : 1);

    private async Task<(MotionRun, ScrollRun)> ScrollAsync(int round, string method, CardGrid grid, ScrollViewer scroll, double speed, bool flick, double prepared)
    {
        var top = TopLevel.GetTopLevel(this)!; var done = new TaskCompletionSource();
        double from = scroll.Offset.Y, way = Way(speed, flick), unfinished = 0; int frames = 0; long peak = 0;
        int[] before = Work(); var art = _view!.Artwork.Metrics; long start = Now(); var watch = Stopwatch.StartNew();
        void Tick(TimeSpan _)
        {
            double at = Math.Min(1, watch.Elapsed / _length);
            scroll.Offset = new Vector(0, from + way * (flick ? at * (1 - .4 * at) / .6 : at));
            int count = Math.Max(1, grid.Layout.Shown(scroll.Offset.Y, scroll.Viewport.Height).Count);
            unfinished += (double)grid.Unfinished / count; frames++; peak = Math.Max(peak, ResourceManager.Snapshot().HeldBytes);
            if (at < 1 && this.IsAttachedToVisualTree()) top.RequestAnimationFrame(Tick); else done.TrySetResult();
        }
        top.RequestAnimationFrame(Tick);
        await done.Task;
        long end = Now(); int[] work = [.. Work().Zip(before, (now, then) => now - then)];
        double finished = await FinishedAsync(grid);
        var after = _view.Artwork.Metrics; int decoded = after.Decoded - art.Decoded;
        return (new(round, method, grid.Layout.Columns, start, end, Math.Round(prepared, 1), top.RenderScaling) { Work = work },
            new(Math.Round(unfinished / Math.Max(1, frames), 3), Math.Round(finished, 1), Math.Max(peak, ResourceManager.Snapshot().HeldBytes), (int)(way / grid.Layout.RowHeight * grid.Layout.Columns), decoded, decoded - (after.Reused - art.Reused)));
    }

    private static async Task<double> FinishedAsync(CardGrid grid)
    {
        var watch = Stopwatch.StartNew();
        await UntilAsync(() => grid.Unfinished == 0);
        return watch.Elapsed.TotalMilliseconds;
    }

    /// <summary>The list, to be scrolled by hand.</summary>
    public async Task BrowseAsync()
    {
        if (_busy || !Ready) return;
        try { await OpenGridAsync(); }
        catch (Exception error) { Fail(error); }
    }
}
