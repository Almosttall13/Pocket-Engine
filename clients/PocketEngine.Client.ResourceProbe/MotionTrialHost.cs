using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>How a moving card is drawn (Milestone 7 A0).</summary>
public enum MotionMethod
{
    /// <summary>As dragging a card works today: the card's own control, laid out again in its new place every frame. The reference, not a candidate.</summary>
    Relayout,
    /// <summary>The card's own control, moved by the compositor without being laid out again.</summary>
    Control,
    /// <summary>A picture of the card taken once, moved by the compositor.</summary>
    Picture,
}

/// <summary>One measured stretch of motion. The times are the monotonic clock's, in nanoseconds: the clock SurfaceFlinger stamps frames with.</summary>
public sealed record MotionRun(int Round, string Method, int Cards, long StartNs, long EndNs, double PrepareMs, double RenderScale)
{
    /// <summary>What else the app did meanwhile: garbage collections by generation, and cards drawn.</summary>
    public int[]? Work { get; init; }
    /// <summary>The processor time the app took meanwhile, on all its threads. It tells two ways of drawing apart where both keep up with the screen.</summary>
    public double? CpuMs { get; init; }
}

/// <summary>
/// The Milestone 7 A0 phone trial: real cards moving over the prepared turn's real table. By hand it plays each move of the roadmap at three
/// speeds, to settle the times; asked with "measure" it moves one, two and ten cards with every <see cref="MotionMethod"/> and logs when, as
/// <c>PocketEngine.Motion</c> lines that Measure-AndroidMotion.ps1 sets against the frames the phone presented.
/// </summary>
public sealed partial class MotionTrialHost : UserControl
{
    private static WeakReference<MotionTrialHost>? _current;
    /// <summary>The Android host's root when it is built with -p:VerifyMotionTrial=true.</summary>
    public static Control CreateRoot() { var host = new MotionTrialHost(); _current = new(host); return host; }
    public static void Request(string command)
    {
        if (_current?.TryGetTarget(out var host) != true) return;
        if (command == "measure") _ = host!.MeasureAsync();
        if (command == "measure-moves") _ = host!.MeasureMovesAsync();
        if (command == "measure-effects") _ = host!.MeasureEffectsAsync();
        if (command == "measure-effect-moves") _ = host!.MeasureMovesAsync(effects: true);
        if (command == "measure-match") _ = host!.MeasureMatchAsync();
        if (command == "measure-opening") _ = host!.MeasureMatchAsync(opening: true);
        if (command == "measure-scroll") _ = host!.MeasureScrollAsync();
        if (command == "measure-finish") _ = host!.MeasureMatchAsync(finish: true);
    }

    public static readonly int[] CardCounts = [1, 2, 10];
    private static readonly (string Label, double Factor)[] Speeds = [("Fast", .7), ("Planned", 1), ("Slow", 1.5)];
    private readonly Canvas _layer = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly WrapPanel _controls = new() { Name = "motion_controls", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4) };
    private readonly Grid _table = new();
    private readonly TimeSpan _length, _rest;
    private readonly int _rounds;
    private PreparedScenes? _scenes;
    private BattlefieldView? _view;
    private double _speed = 1;
    private bool _busy;

    public MotionTrialHost(TimeSpan? length = null, int rounds = 4)
    {
        _length = length ?? TimeSpan.FromSeconds(2); _rest = length == null ? TimeSpan.FromMilliseconds(500) : TimeSpan.Zero; _rounds = rounds;
        Background = ClientTheme.Brush("table");
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        root.Children.Add(_table); Grid.SetRow(_controls, 1); root.Children.Add(_controls);
        Content = root;
        Loaded += async (_, _) => { if (_view == null) await PrepareAsync(); };
    }

    public bool Ready { get; private set; }
    public string? Failure { get; private set; }
    public IReadOnlyList<MotionRun> Runs => _runs;
    private readonly List<MotionRun> _runs = [];
    public Panel Layer => _layer;

    private async Task PrepareAsync()
    {
        try
        {
            _scenes = await SceneResources.LoadFreshAsync(SceneResources.DefaultScenario);
            _view = new BattlefieldView(_scenes) { IsHitTestVisible = false };
            _table.Children.Add(_view); _table.Children.Add(_layer);
            ShowControls();
            await UntilAsync(() => _view.Geometry != null && _view.Stage?.IsArrangeValid == true && ArtReady(_view));
            Ready = true; Log(new { Event = "ready" });
        }
        catch (Exception error) { Fail(error); }
    }

    private void Fail(Exception error) { Failure = error.GetType().Name + ": " + error.Message; Log(new { Event = "failed", Failure }); }

    // ----- Measuring -----

    /// <summary>Every method with every card count, in turn, <c>rounds</c> times over, so that a phone warming up slows them all alike.</summary>
    public async Task MeasureAsync()
    {
        if (_busy || !Ready) { Log(new { Event = "not-ready" }); return; }
        _busy = true; _runs.Clear(); _controls.IsVisible = false;
        try
        {
            await Task.Delay(_rest * 2);
            for (int round = 1; round <= _rounds; round++)
                foreach (int count in CardCounts)
                    foreach (var method in Enum.GetValues<MotionMethod>())
                    {
                        var run = await MoveAsync(round, method, count);
                        _runs.Add(run); Log(new { Event = "run", Run = run });
                    }
            Log(new { Event = "done", Runs = _runs.Count });
        }
        catch (Exception error) { Fail(error); }
        finally { _layer.Children.Clear(); _controls.IsVisible = true; _busy = false; }
    }

    private async Task<MotionRun> MoveAsync(int round, MotionMethod method, int count)
    {
        var hand = _view!.Hand!.CardSize;
        var cards = Cards(count);
        var watch = Stopwatch.StartNew();
        var movers = new List<Mover>();
        foreach (var card in cards) movers.Add(await MoverAsync(card, true, hand, method));
        double prepared = watch.Elapsed.TotalMilliseconds;
        double width = _layer.Bounds.Width - hand.Width, height = _layer.Bounds.Height - hand.Height;
        // Each card crosses the table back and forth on a path of its own, a crossing in half a second.
        (Point From, Point To)[] paths = [.. Enumerable.Range(0, count).Select(i => (new Point(width * i / Math.Max(1, count), height * .95), new Point(width * (count - i) / count, height * .05)))];
        for (int i = 0; i < count; i++) movers[i].Place(paths[i].From);
        await Task.Delay(_rest); // the cards are drawn before they start: their first drawing is not part of the motion
        long start = Now();
        if (method == MotionMethod.Relayout) await RelayoutAsync(movers, paths);
        else
        {
            for (int i = 0; i < count; i++) movers[i].Shuttle(paths[i].To - paths[i].From, TimeSpan.FromSeconds(.5));
            await Task.Delay(_length);
        }
        long end = Now();
        _layer.Children.Clear();
        await Task.Delay(_rest);
        return new(round, method.ToString(), count, start, end, Math.Round(prepared, 1), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
    }

    private Task RelayoutAsync(List<Mover> movers, (Point From, Point To)[] paths)
    {
        var done = new TaskCompletionSource();
        var top = TopLevel.GetTopLevel(this)!;
        var watch = Stopwatch.StartNew();
        void Tick(TimeSpan _)
        {
            if (watch.Elapsed >= _length || !this.IsAttachedToVisualTree()) { done.TrySetResult(); return; }
            double phase = watch.Elapsed.TotalSeconds / .5 % 2, at = phase <= 1 ? phase : 2 - phase;
            for (int i = 0; i < movers.Count; i++) movers[i].Place(paths[i].From + (paths[i].To - paths[i].From) * at);
            top.RequestAnimationFrame(Tick);
        }
        top.RequestAnimationFrame(Tick);
        return done.Task;
    }

    private static double Cpu() => Environment.CpuUsage.TotalTime.TotalMilliseconds;
    private static long Now() => (long)(Stopwatch.GetTimestamp() * (1_000_000_000.0 / Stopwatch.Frequency));

    /// <summary>The hand's and the table's cards, repeated as often as it takes.</summary>
    private CardPresentation[] Cards(int count)
    {
        var model = _view!.Presentation!;
        var all = model.Hand.Cards.Concat(new[] { model.Player.Active.Pokemon, model.Opponent.Active.Pokemon }.OfType<CardPresentation>()).ToArray();
        return [.. Enumerable.Range(0, count).Select(i => all[i % all.Length] with { InstanceId = "motion-" + i })];
    }

    // ----- One moving card -----

    private async Task<Mover> MoverAsync(CardPresentation card, bool mini, Size size, MotionMethod method)
    {
        var tile = new CardTile(card, mini, 1, _view!.Artwork, _scenes!.Artwork.GetValueOrDefault(card.ArtworkKey), () => true) { Width = size.Width, Height = size.Height };
        var mover = new Mover(tile, size);
        _layer.Children.Add(mover.Root);
        await UntilAsync(() => tile.Bounds.Width > 0 && ArtReady(tile) && (!tile.Face.IsPrinted || tile.Face.Bake != null));
        if (method == MotionMethod.Picture) await mover.TakePictureAsync(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        return mover;
    }

    private Mover Add(Control content, Size size)
    {
        var mover = new Mover(content, size); _layer.Children.Add(mover.Root); return mover;
    }

    /// <summary>The picture, whole. An Image would take its source rectangle in dp and show only a corner of one with more pixels than dp.</summary>
    private sealed class CardPicture(Bitmap picture) : global::Avalonia.Controls.Control
    {
        public override void Render(DrawingContext context) =>
            context.DrawImage(picture, new Rect(0, 0, picture.PixelSize.Width, picture.PixelSize.Height), new Rect(Bounds.Size));
    }

    /// <summary>A card on the motion layer. Its visual, not its layout, carries the motion: a move, a scale about its centre and a fade.</summary>
    private sealed class Mover
    {
        /// <summary>Room around the card for what hangs over its edge, such as the Energy below it.</summary>
        private const double Edge = 14;
        private readonly Size _size;
        private readonly Panel _card;
        public Panel Root { get; }
        public Mover(Control content, Size size)
        {
            _size = size.Inflate(new Thickness(Edge));
            content.Margin = new Thickness(Edge);
            // Not seen until it is placed; the content is a visual of its own, so that a picture of it is not of a hidden card.
            _card = new Panel { Children = { content } };
            Root = new Panel { Width = _size.Width, Height = _size.Height, IsHitTestVisible = false, Opacity = 0, Children = { _card } };
        }
        private CompositionVisual Visual => ElementComposition.GetElementVisual(Root) ?? throw new InvalidOperationException("The card is not on the table.");
        public void Place(Point point) { Canvas.SetLeft(Root, point.X - Edge); Canvas.SetTop(Root, point.Y - Edge); Root.Opacity = 1; }
        public void PlaceAt(Rect rect) => Place(rect.Center - new Point(_size.Width / 2 - Edge, _size.Height / 2 - Edge));
        public async Task TakePictureAsync(double scale)
        {
            var card = ElementComposition.GetElementVisual(Root.Children[0]) ?? throw new InvalidOperationException("The card is not on the table.");
            var picture = await card.Compositor.CreateCompositionVisualSnapshot(card, scale);
            var image = new CardPicture(picture) { Width = _size.Width, Height = _size.Height };
            image.DetachedFromVisualTree += (_, _) => picture.Dispose();
            Root.Children.Clear(); Root.Children.Add(image);
        }
        public void Shuttle(Vector by, TimeSpan crossing)
        {
            var move = Visual.Compositor.CreateVector3DKeyFrameAnimation();
            var linear = new LinearEasing();
            move.InsertKeyFrame(0, default, linear); move.InsertKeyFrame(.5f, new Vector3D(by.X, by.Y, 0), linear); move.InsertKeyFrame(1, default, linear);
            move.Duration = crossing * 2; move.IterationBehavior = AnimationIterationBehavior.Forever;
            Visual.StartAnimation("Translation", move);
        }
        // Where the card is and how large, as the last motion left it. Its own size is scale 1.
        private Point _home, _centre;
        private double _scale = 1;
        private readonly Rotate3DTransform _turn = new() { Depth = 900 };
        private double CardWidth => _size.Width - 2 * Edge;
        /// <summary>Shows the card at once with its centre at <paramref name="centre"/>, <paramref name="width"/> dp wide.</summary>
        public void Show(Point centre, double width)
        {
            _home = _centre = centre; _scale = width / CardWidth;
            Place(centre - new Point(CardWidth / 2, (_size.Height - 2 * Edge) / 2));
            var visual = Visual;
            visual.CenterPoint = new Vector3D(_size.Width / 2, _size.Height / 2, 0);
            visual.StopAnimation("Translation"); visual.StopAnimation("Scale");
            visual.Translation = default; visual.Scale = new Vector3D(_scale, _scale, 1);
        }
        /// <summary>Goes to <paramref name="centre"/> and becomes <paramref name="width"/> dp wide.</summary>
        public void To(Point centre, double width, TimeSpan time, IEasing? easing = null)
        {
            easing ??= new CubicEaseInOut();
            var visual = Visual; double scale = width / CardWidth;
            var move = visual.Compositor.CreateVector3DKeyFrameAnimation(); var grow = visual.Compositor.CreateVector3DKeyFrameAnimation();
            move.InsertKeyFrame(0, At(_centre), easing); move.InsertKeyFrame(1, At(centre), easing);
            grow.InsertKeyFrame(0, new Vector3D(_scale, _scale, 1), easing); grow.InsertKeyFrame(1, new Vector3D(scale, scale, 1), easing);
            move.Duration = grow.Duration = time;
            visual.StartAnimation("Translation", move); visual.StartAnimation("Scale", grow);
            _centre = centre; _scale = scale;
        }
        /// <summary>
        /// Falls onto <paramref name="centre"/>, faster and faster, and gives a little as it lands: the last third of <paramref name="time"/> is the landing.
        /// </summary>
        public void Drop(Point centre, double width, TimeSpan time)
        {
            var visual = Visual; double scale = width / CardWidth; const float Lands = .62f;
            var fall = new CubicEaseIn(); var settle = new SineEaseInOut();
            var move = visual.Compositor.CreateVector3DKeyFrameAnimation(); var grow = visual.Compositor.CreateVector3DKeyFrameAnimation();
            move.InsertKeyFrame(0, At(_centre), fall); move.InsertKeyFrame(Lands, At(centre), fall); move.InsertKeyFrame(1, At(centre), settle);
            grow.InsertKeyFrame(0, new Vector3D(_scale, _scale, 1), fall); grow.InsertKeyFrame(Lands, new Vector3D(scale, scale, 1), fall);
            grow.InsertKeyFrame(.78f, new Vector3D(scale * .93, scale * .93, 1), settle); grow.InsertKeyFrame(1, new Vector3D(scale, scale, 1), settle);
            move.Duration = grow.Duration = time;
            visual.StartAnimation("Translation", move); visual.StartAnimation("Scale", grow);
            _centre = centre; _scale = scale;
            Lift(0, time * Lands, fall);
        }
        // The shadow tells how high the card is: under it on the table, and further away the higher the card.
        private Border? _shadow;
        private double _lift;
        private static Vector3D ShadowAt(double lift) => new(9 * lift, 20 * lift, 0);
        /// <summary>Gives the card a shadow for when it is lifted.</summary>
        public Mover WithShadow()
        {
            // Smaller than the card by as much as its soft edge spreads.
            _shadow = new Border { Margin = new Thickness(Edge + 7), CornerRadius = new CornerRadius(6), Background = Brushes.Black, BoxShadow = new BoxShadows(new BoxShadow { Blur = 18, Spread = 2, Color = Colors.Black }), Opacity = 0 };
            Root.Children.Insert(0, _shadow); return this;
        }
        /// <summary>Raises the card's shadow to <paramref name="lift"/>: 0 lies on the table, 1 is as high as a card goes above it.</summary>
        public void Lift(double lift, TimeSpan time, IEasing? easing = null)
        {
            if (_shadow == null || ElementComposition.GetElementVisual(_shadow) is not { } visual) return;
            easing ??= new CubicEaseOut();
            var move = visual.Compositor.CreateVector3DKeyFrameAnimation(); var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
            move.InsertKeyFrame(0, ShadowAt(_lift), easing); move.InsertKeyFrame(1, ShadowAt(lift), easing);
            fade.InsertKeyFrame(0, (float)(.34 * _lift), easing); fade.InsertKeyFrame(1, (float)(.34 * lift), easing);
            move.Duration = fade.Duration = time;
            visual.StartAnimation("Translation", move); visual.StartAnimation("Opacity", fade);
            _lift = lift;
        }
        // What Energy does to the card: a glow around it, and white over it (Milestone 9 E0).
        private Border? _white, _halo;
        /// <summary>Gives the card a glow and a white cover for when Energy rushes into it. Neither is seen until then.</summary>
        public Mover WithEnergy(Color color)
        {
            _halo = new Border { Margin = new Thickness(Edge + 2), CornerRadius = new CornerRadius(6), BoxShadow = new BoxShadows(new BoxShadow { Blur = 16, Spread = 5, Color = color }) };
            _white = new Border { Margin = new Thickness(Edge), CornerRadius = new CornerRadius(5), Background = Brushes.White };
            // The blur is drawn once: only the picture of it moves.
            Root.Children.Insert(0, new Panel { Opacity = MotionMover.Unseen, Children = { new Panel { CacheMode = new BitmapCache(), Children = { _halo } } } });
            Root.Children.Add(new Panel { Opacity = MotionMover.Unseen, Children = { _white } });
            return this;
        }
        /// <summary>The card whites out, glowing, and gets its colors back.</summary>
        public void Whiten(TimeSpan whitens, TimeSpan clears)
        {
            if (_white?.Parent is not Panel white || _halo?.Parent?.Parent is not Panel halo) return;
            double full = whitens.TotalMilliseconds, total = full + clears.TotalMilliseconds; var linear = MotionMover.Linear;
            foreach (var (part, begins) in new[] { (white, full * .35), (halo, 0d) })
                if (ElementComposition.GetElementVisual(part) is { } visual) MotionMover.Scalars(visual, "Opacity", total, [(0, 0, linear), (begins, 0, linear), (full, 1, new CubicEaseIn()), (total, 0, new CubicEaseIn())]);
        }
        private Vector3D At(Point centre) => new(centre.X - _home.X, centre.Y - _home.Y, 0);
        /// <summary>Shakes from side to side, less each time.</summary>
        public void Shake(TimeSpan time)
        {
            var visual = Visual; var shake = visual.Compositor.CreateVector3DKeyFrameAnimation(); var linear = new LinearEasing(); var at = At(_centre);
            foreach (var (when, by) in new[] { (0f, 0d), (.2f, -7), (.4f, 7), (.6f, -5), (.8f, 4), (1f, 0) }) shake.InsertKeyFrame(when, at + new Vector3D(by, 0, 0), linear);
            shake.Duration = time; visual.StartAnimation("Translation", shake);
        }
        public void Fade(float from, float to, TimeSpan time)
        {
            var fade = Visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, from); fade.InsertKeyFrame(1, to); fade.Duration = time; Visual.StartAnimation("Opacity", fade);
        }
        /// <summary>
        /// Turns the card about its upright axis, in perspective. The compositor cannot animate a perspective, so this sets the angle every frame on the
        /// UI thread; it draws and lays out nothing again.
        /// </summary>
        public Task TurnAsync(double from, double to, TimeSpan time)
        {
            var done = new TaskCompletionSource(); var card = _card; var top = TopLevel.GetTopLevel(Root);
            _turn.AngleY = from; card.RenderTransform = _turn;
            if (top == null) return Task.CompletedTask;
            var watch = Stopwatch.StartNew(); var easing = new SineEaseInOut();
            void Tick(TimeSpan _)
            {
                double at = Math.Min(1, watch.Elapsed / time);
                _turn.AngleY = from + (to - from) * easing.Ease(at);
                if (at < 1 && Root.IsAttachedToVisualTree()) top.RequestAnimationFrame(Tick); else done.TrySetResult();
            }
            top.RequestAnimationFrame(Tick);
            return done.Task;
        }
    }

    // ----- Playing a move by hand -----

    private void ShowControls()
    {
        _controls.Children.Clear();
        void Choice(string label, Func<bool> chosen, Action choose)
        {
            var button = new Button { Content = (chosen() ? "● " : "○ ") + label, FontSize = 12, MinHeight = 40, Margin = new Thickness(2) };
            button.Click += (_, _) => { choose(); ShowControls(); };
            _controls.Children.Add(button);
        }
        foreach (var (label, factor) in Speeds) Choice(label, () => _speed == factor, () => _speed = factor);
        foreach (var (label, method) in new (string, EffectMethod?)[] { ("No effects", null), ("Effects 1", EffectMethod.Pictures), ("Effects 2", EffectMethod.Painted) }) Choice(label, () => _effects == method, () => _effects = method);
        var cards = new Button { Name = "cards", Content = "Cards", FontSize = 12, MinHeight = 40, Margin = new Thickness(2) };
        cards.Click += async (_, _) => await BrowseAsync();
        _controls.Children.Add(cards);
        // The list needs the height: the moves come back with the table.
        if (_browser != null)
        {
            var back = new Button { Name = "cards_close", Content = "Back to the moves", FontSize = 12, MinHeight = 40, Margin = new Thickness(2) };
            back.Click += (_, _) => CloseGrid();
            _controls.Children.Add(back); return;
        }
        foreach (string move in Moves)
        {
            var button = ClientTheme.Primary(new Button { Name = "move_" + move.Replace(' ', '_'), Content = new TextBlock { Text = move, FontSize = 12, Foreground = ClientTheme.Brush("primaryInk") }, MinHeight = 40, Margin = new Thickness(2) });
            button.Click += async (_, _) => await PlayAsync(move);
            _controls.Children.Add(button);
        }
    }

    private TimeSpan Time(double seconds) => TimeSpan.FromSeconds(seconds * _speed);

    private Rect Spot(string id) => _view!.Geometry!.Find(id) is { } place ? new(place.Bounds.X, place.Bounds.Y, place.Bounds.Width, place.Bounds.Height)
        : throw new InvalidOperationException("The table has no " + id + ".");

    private static bool ArtReady(Visual root) => root.GetVisualDescendants().OfType<LeasedArtwork>()
        .All(art => !art.HasSource || !art.IsInViewport || art.HasArtwork || art.Bounds.Width <= 0);

    private static async Task UntilAsync(Func<bool> ready)
    {
        var clock = Stopwatch.StartNew();
        while (!ready())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException("The trial's cards did not get ready.");
            await Task.Delay(15);
        }
    }

    private static void Log(object line) => Console.WriteLine("PocketEngine.Motion " + JsonSerializer.Serialize(line));
}
