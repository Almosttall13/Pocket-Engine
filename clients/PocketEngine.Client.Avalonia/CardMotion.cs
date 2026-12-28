using System.Collections.Immutable;
using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Cards that travel from the board on screen to the one just published (Milestone 7 A2). While they do, the table keeps showing the old board, with what has
/// left its place hidden, and the cards move on a layer above it; the published board is drawn when they have come to rest. So nothing on the table is ever half
/// way between two boards: ending the motion early, for a tap, another window size, the background or a newer publication, is only drawing that board now.
/// <para>
/// Until it is drawn, it is not acknowledged to the session, which therefore admits no input. What moves, where and when comes from the
/// <see cref="MotionPlan"/>; how each look is drawn is in <see cref="MotionScript"/>.
/// </para>
/// </summary>
internal sealed class CardMotion
{
    /// <summary>The steps the table can draw. A plan with any other shows the published board at once, until the phase that draws it.</summary>
    private static readonly HashSet<MotionKind> Drawn =
    [
        MotionKind.Shuffle, MotionKind.Deal, MotionKind.Place, MotionKind.Reveal, MotionKind.Draw, MotionKind.Return, MotionKind.Discard, MotionKind.Play, MotionKind.Evolve, MotionKind.Devolve, MotionKind.Tool, MotionKind.Stadium,
        MotionKind.Trainer, MotionKind.Energy, MotionKind.Switch, MotionKind.Promote,
        MotionKind.Turn, MotionKind.Attack, MotionKind.Ability, MotionKind.Hit, MotionKind.Heal, MotionKind.Status, MotionKind.Cure, MotionKind.Coins, MotionKind.Knockout, MotionKind.Point,
    ];
    /// <summary>Steps with nothing to see yet beside the moves: their board changes when the motion ends.</summary>
    private static readonly HashSet<MotionKind> Still = [MotionKind.Settle];
    /// <summary>How long to wait for the pictures of the cards that move, and then for those of the table they landed on, in milliseconds.</summary>
    private const int Preparing = 800, Settling = 250;
    /// <summary>The same for the deal: nothing has been decoded or drawn yet for a new match, and its table with the full decks is there to look at.</summary>
    private const int Dealing = 1500;
    /// <summary>How long the first frame that has the cards may take, in milliseconds.</summary>
    private const int Starting = 400;

    private static readonly Lazy<MotionStyles> Packaged = new(() =>
    {
        using var input = global::Avalonia.Platform.AssetLoader.Open(new Uri(SceneResources.ResourceRoot + "Layout/motion.json"));
        using var reader = new StreamReader(input);
        return MotionStyles.Parse(reader.ReadToEnd()).Only(Drawn);
    });
    /// <summary>Whether motion.json has been read, and how often something asked for what is in it; for checks.</summary>
    internal static bool Read => Packaged.IsValueCreated;
    internal static int Asked { get; private set; }
    /// <summary>Reads motion.json beside the UI thread, once the start screen is up, so that neither the start nor the first thing that moves waits for it.</summary>
    internal static void Prepare() { if (!Read) _ = Task.Run(() => Packaged.Value); }

    private readonly TableContext _table;
    private readonly ClientHost _host;
    /// <summary>How many times as long as the data says every motion takes, by the player's setting; 0 for none at all.</summary>
    private double Pace => _host.MotionPace * _table.AnimationPace;
    private MotionStyles Styles => StylesFor(_table.ReducedMotion, _table.AnimationPace, _host.MotionPace);
    /// <param name="speed">The player's Animation speed.</param>
    /// <param name="stretched">How many times as long all of it takes then, for checks and measurements.</param>
    internal static MotionStyles StylesFor(bool reduced, double speed, double stretched = 1)
    {
        Asked++;
        return (reduced ? Packaged.Value.Reduced() : Packaged.Value).AtPace(speed).Stretched(stretched);
    }
    private MotionScript? _script;
    private BattlefieldPresentation? _next;
    private DisplayStamp? _landed;
    private Size _size, _measured;
    private int _number;
    private DispatcherTimer? _timer;
    private readonly Stopwatch _watch = new();
    private bool _started, _synchronized, _hurried;
    private long _from;
    private double _preparing;
    /// <summary>A motion played to its end: its steps, when the cards left (a <see cref="Stopwatch"/> timestamp), and how long getting them ready took, in milliseconds. For measuring.</summary>
    public event Action<IEnumerable<MotionKind>, long, double>? Played;
    /// <summary>What the time before the cards left went into, in milliseconds: making the script and its controls, waiting for their pictures, and drawing all of it once; and how many printed cards were made meanwhile. For measuring.</summary>
    internal (double Built, double Pictures, double Rehearsed, int Bakes) Preparation { get; private set; }
    /// <summary>A motion that was not played, because its pictures or its first frame came too late. For measuring.</summary>
    public event Action<IEnumerable<MotionKind>, string>? Skipped;
    /// <summary>After a tap, a frame has shown every card where it ends; the board is drawn next. For measuring.</summary>
    public event Action? Hurried;
    /// <summary>The cards leave. For measuring.</summary>
    public event Action? Left;

    /// <summary>When the first frame that has the cards has been drawn; checks hold it back.</summary>
    internal Func<Compositor, Task> FirstFrame { get; set; } = compositor => compositor.RequestCompositionBatchCommitAsync().Rendered;
    /// <summary>Whether the cards that came to rest may give way to the table's own; checks hold it back.</summary>
    internal Func<bool> MayRest { get; set; } = () => true;
    /// <summary>When what was just put on the table has been drawn, or no frame came for it because nothing is shown; checks hold it back.</summary>
    internal Func<Compositor, Task> BoardDrawn { get; set; } = compositor => Task.WhenAny(compositor.RequestCompositionBatchCommitAsync().Rendered, Task.Delay(Starting));
    /// <summary>What is on its way; for checks.</summary>
    internal MotionScript? Script => _script;
    /// <summary>A frame has shown them, and <see cref="Elapsed"/> goes with what is on screen.</summary>
    internal bool Synchronized => Moving && _synchronized;
    /// <summary>How far the motion is, in milliseconds.</summary>
    internal double Elapsed => _watch.Elapsed.TotalMilliseconds;

    public CardMotion(TableContext table, ClientHost host) { _table = table; _host = host; }

    /// <summary>What moves, over the table and under the overlay.</summary>
    public Canvas Layer { get; } = new() { Name = "motion_layer", IsHitTestVisible = false };
    /// <summary>The table is on its way to the published board and still shows the one before.</summary>
    public bool Playing => _next != null;
    /// <summary>The cards have left their places.</summary>
    public bool Moving => Playing && _started;
    /// <summary>The board is being drawn under cards that came to rest on it: what is said on them is on screen already, and does not fade in again.</summary>
    public bool Landing { get; private set; }
    /// <summary>How long the motion on screen takes, in milliseconds.</summary>
    public double Length => _script?.Length ?? 0;
    /// <summary>What it shows, and whether a step of a kind is the player's own; for checks.</summary>
    public IEnumerable<MotionKind> Kinds => _script?.Plan.Steps.Select(s => s.Kind) ?? [];
    public bool Own(MotionKind kind) => _script?.Plan.Steps.FirstOrDefault(s => s.Kind == kind)?.Player == _next?.Player.PlayerId;
    /// <summary>Where the first thing that moves set out from, in the table's coordinates; for checks.</summary>
    public Point? Origin => _script?.Movers.FirstOrDefault()?.First;
    /// <summary>How many motions have played, and how many of them to their end.</summary>
    public (int Started, int Ended) Count { get; private set; }

    /// <summary>
    /// The table is about to be drawn from scratch for <paramref name="model"/>: the board to draw first when that is a match just dealt, whose cards then move
    /// to it (<see cref="MotionPlanner.BeforeDeal"/>). Null when there is no deal to show, or one was started before, on this table or on another.
    /// </summary>
    public BattlefieldPresentation? Opens(BattlefieldPresentation model) =>
        Pace <= 0 || model.Result != null || _table.Machine.Surface != SurfaceState.Ready || _table.Session is not { } session
            || session.HasDealt(model.SessionId) || session.HasShown(DisplayStamp.Of(model)) ? null : MotionPlanner.BeforeDeal(model);

    /// <summary>
    /// A render of <paramref name="model"/>: whether the motion to it plays, now or already, so that the table keeps the board it shows.
    /// </summary>
    /// <param name="fresh">The table has to be drawn from scratch: nothing can move on it.</param>
    public bool Takes(BattlefieldPresentation model, bool fresh)
    {
        var stamp = DisplayStamp.Of(model);
        if (_next is { } next)
        {
            if (!fresh && DisplayStamp.Of(next) == stamp) { _next = model; return true; }
            Stop();
            return false;
        }
        if (fresh || Pace <= 0 || _landed == stamp || _table.Model is not { } shown || DisplayStamp.Of(shown) == stamp) return false;
        // Nothing on a card ends a match that was conceded. Any other result waits for what led to it.
        if (!_table.View.CanMove || model.Result?.Reason == WinReason.Concede || _table.Session?.Peeking == true || _table.Results.Visible) return false;
        var plan = MotionPlanner.Plan(shown, model, Styles);
        if (plan.Outcome != MotionOutcome.Play || plan.Length <= 0 || !plan.Steps.All(s => Drawn.Contains(s.Kind) || Still.Contains(s.Kind))) return false;
        // The new publication ends what was open on the old one, as drawing it would.
        _table.Interaction.PublicationShown(stamp);
        _table.Overlay.Rendered(PublicationChange.NewStamp);
        _table.Cards.Rendered(newPublication: true, rebuilt: false);
        if (_table.Cards.Visible) return false;
        Start(shown, model, plan);
        return Playing;
    }

    private void Start(BattlefieldPresentation shown, BattlefieldPresentation model, MotionPlan plan)
    {
        Stop();
        _next = model; _size = _measured; _started = false; PrintedCards.Hold(true);
        _table.Glides.Stop();
        _table.Feedback.Queue.Waiting(false);
        int number = ++_number, bakes = PrintedCards.BakeCount; long asked = Stopwatch.GetTimestamp();
        if (_table.Table.HandExpanded) _table.Table.ExpandHand(false);
        _table.View.UpdateLayout();
        if (number != _number || _table.Table.Geometry is not { } from || _table.Table.GeometryFor(model) is not { } to) { Stop(); return; }
        _table.Table.Prebake(model);
        var script = _script = new MotionScript(_table, plan, shown, model, from, to, Styles, _table.ReducedMotion);
        foreach (var mover in script.Movers) Layer.Children.Add(mover.Root);
        Layer.Children.AddRange(script.Streaks);
        // The choice or the notice that was answered is over. It is drawn again, or not, with the published board.
        _table.Feedback.StatusLayer.Opacity = 0;
        _table.Choice.Layer.Opacity = 0;
        _table.View.ApplyAdmission(false);
        bool deals = plan.Steps.Any(s => s.Kind == MotionKind.Deal);
        if (deals) _table.Session?.DealStarted(model.SessionId);
        int patience = deals ? Dealing : Preparing;
        _table.Session?.Underway(TimeSpan.FromMilliseconds(patience + 2 * Starting + script.Length));
        double built = Stopwatch.GetElapsedTime(asked).TotalMilliseconds;
        _watch.Restart();
        Tick();
        void Tick()
        {
            if (number != _number) return;
            if (script.Ready) { Preparation = (built, _watch.Elapsed.TotalMilliseconds, 0, PrintedCards.BakeCount - bakes); _ = RehearseAsync(script, number); return; }
            // The table needs the same pictures, and draws them as they come. A card does not travel without its own.
            if (_watch.ElapsedMilliseconds > patience) { Skip("pictures"); return; }
            DispatcherTimer.RunOnce(Tick, TimeSpan.FromMilliseconds(8));
        }
    }

    /// <summary>Every picture is drawn once before the first card leaves: one that is first drawn on its way holds up the frame that shows it.</summary>
    private async Task RehearseAsync(MotionScript script, int number)
    {
        script.Rehearse();
        if (Compositor is { } compositor) await Task.WhenAny(compositor.RequestCompositionBatchCommitAsync().Rendered, Task.Delay(Starting));
        if (number == _number) Move(script, number);
    }
    private Compositor? Compositor => _table.TopLevel is { } top ? ElementComposition.GetElementVisual(top)?.Compositor : null;

    private void Move(MotionScript script, int number)
    {
        _started = true; _synchronized = _hurried = false; _preparing = _watch.Elapsed.TotalMilliseconds; Preparation = Preparation with { Rehearsed = _preparing - Preparation.Pictures }; Count = (Count.Started + 1, Count.Ended);
        _table.Interaction.ClearReleased(); _table.Interaction.HidePreviewAndParked();
        _watch.Restart(); _from = Stopwatch.GetTimestamp();
        Left?.Invoke();
        _table.Choice.Layer.Opacity = 0;
        script.Begin();
        Frame(default);
        _ = FollowAsync();
        // Frames stop coming when nothing is shown; the table has to get to its board all the same.
        void Until(double left) { _timer?.Stop(); _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(left), DispatcherPriority.Normal, (_, _) => End()); _timer.Start(); }
        // The compositor's clock starts with the first frame that has the cards, which can be late. Ending by a clock ahead of it would leave a card in the air over
        // the board it is already on.
        async Task FollowAsync()
        {
            Task? drawn = Compositor is { } compositor ? FirstFrame(compositor) : null;
            if (drawn != null) await Task.WhenAny(drawn, Task.Delay(Starting));
            if (number != _number) return;
            // Without that frame nobody knows how far the cards are.
            if (drawn?.IsCompletedSuccessfully != true) { Skip("first frame"); return; }
            _synchronized = true; _watch.Restart(); Until(script.Length + 1);
        }
        void Frame(TimeSpan _)
        {
            if (number != _number) return;
            double at = _synchronized ? _watch.Elapsed.TotalMilliseconds : 0;
            script.At(at);
            if (at >= script.Length) End(); else _table.TopLevel?.RequestAnimationFrame(Frame);
        }
        void End()
        {
            if (number != _number) return;
            Count = (Count.Started, Count.Ended + 1);
            Played?.Invoke(Kinds, _from, _preparing);
            Finish(rested: true);
        }
    }

    /// <summary>
    /// The player does not want to wait for it. Every card is put where it ends, which takes the next frame, and the published board is drawn right after that, under
    /// them: drawing it takes several frames on a phone, more after an attack, and the tap would seem to do nothing meanwhile.
    /// </summary>
    public void Hurry()
    {
        if (!Moving || _script is not { } script) { Finish(); return; }
        if (_hurried) return;
        _hurried = true; int number = ++_number; _timer?.Stop();
        script.End();
        _ = LandAsync();
        async Task LandAsync()
        {
            if (Compositor is { } compositor) await BoardDrawn(compositor);
            if (number != _number) return;
            Hurried?.Invoke();
            Finish(rested: true);
        }
    }

    /// <summary>The motion cannot be shown as it should be: the published board is drawn at once.</summary>
    private void Skip(string why) { Skipped?.Invoke(Kinds, why); Finish(); }

    /// <summary>
    /// The motion is over: the published board is drawn now. The cards that came to rest lie on the layer until the table has their pictures, so that none blinks.
    /// </summary>
    public void Finish(bool rested = false)
    {
        if (_next is not { } model) return;
        var script = _script;
        Stop(keep: rested);
        _landed = DisplayStamp.Of(model);
        Landing = rested;
        try { _table.View.Render(); } finally { Landing = false; }
        // The session waits for this board to be laid out, also when drawing it moved nothing on the table.
        _table.View.InvalidateArrange();
        _ = BakeAgainAsync(_number);
        if (!rested || script == null) return;
        int number = _number;
        _watch.Restart();
        Layer.Children.RemoveAll(script.Streaks);
        Rest();
        void Rest()
        {
            if (number != _number) return;
            foreach (var mover in script.Movers) if (mover.Lands == null && !mover.LiesOnCard) Layer.Children.Remove(mover.Root);
            if (script.Landed() && MayRest() || _watch.ElapsedMilliseconds > Settling) { Layer.Children.Clear(); return; }
            DispatcherTimer.RunOnce(Rest, TimeSpan.FromMilliseconds(8));
        }
    }

    /// <summary>
    /// The cards that can wait are made again once the board is on screen. Each takes the UI thread for up to a tenth of a second on a phone: one that comes first
    /// holds up the board the player tapped for.
    /// </summary>
    private async Task BakeAgainAsync(int number)
    {
        if (Compositor is { } compositor) await BoardDrawn(compositor);
        if (number == _number) PrintedCards.Hold(false);
    }

    /// <summary>Ends the motion without drawing: the table is about to be drawn, or is gone.</summary>
    public void Stop() { Stop(keep: false); PrintedCards.Hold(false); }
    private void Stop(bool keep)
    {
        _number++; _timer?.Stop(); _timer = null;
        if (!keep) Layer.Children.Clear();
        if (_next == null) return;
        _next = null; _started = false;
        _script?.Restore(); _script = null;
        // A wait for the opponent counts from here. A short motion can be over before the next look at the clock.
        _table.Feedback.Queue.Waiting(false);
        _table.Session?.Underway(TimeSpan.Zero);
        foreach (var layer in new Control[] { _table.Choice.Layer, _table.Feedback.StatusLayer }) layer.Opacity = 1;
        _table.Interaction.ClearReleased();
    }

    /// <summary>The table is measured at <paramref name="size"/>: at another size than the motion started on, every place in it is wrong.</summary>
    public void Follow(Size size)
    {
        _measured = size;
        if (!Playing || _size == size) return;
        int number = _number;
        Dispatcher.UIThread.Post(() => { if (number == _number) Finish(); }, DispatcherPriority.Send);
    }
}
