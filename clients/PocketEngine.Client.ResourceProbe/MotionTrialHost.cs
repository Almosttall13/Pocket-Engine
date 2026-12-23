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
public sealed record MotionRun(int Round, string Method, int Cards, long StartNs, long EndNs, double PrepareMs, double RenderScale);

/// <summary>
/// The Milestone 7 A0 phone trial: real cards moving over the prepared turn's real table. By hand it plays each move of the roadmap at three
/// speeds, to settle the times; asked with "measure" it moves one, two and ten cards with every <see cref="MotionMethod"/> and logs when, as
/// <c>PocketEngine.Motion</c> lines that Measure-AndroidMotion.ps1 sets against the frames the phone presented.
/// </summary>
public sealed class MotionTrialHost : UserControl
{
    private static WeakReference<MotionTrialHost>? _current;
    /// <summary>The Android host's root when it is built with -p:VerifyMotionTrial=true.</summary>
    public static Control CreateRoot() { var host = new MotionTrialHost(); _current = new(host); return host; }
    public static void Request(string command)
    {
        if (command == "measure" && _current?.TryGetTarget(out var host) == true) _ = host.MeasureAsync();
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
    private MotionMethod _method = MotionMethod.Picture;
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
    /// <summary>The moves that can be played by hand, in the roadmap's order.</summary>
    public static IReadOnlyList<string> Moves { get; } = ["Draw", "Play", "Evolve", "Energy", "Trainer", "Switch", "Attack", "Knock Out", "Point", "Whole attack"];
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
        private Vector3D _at;
        public Panel Root { get; }
        public Mover(Control content, Size size)
        {
            _size = size.Inflate(new Thickness(Edge));
            content.Margin = new Thickness(Edge);
            // Not seen until it is placed; the content is a visual of its own, so that a picture of it is not of a hidden card.
            Root = new Panel { Width = _size.Width, Height = _size.Height, IsHitTestVisible = false, Opacity = 0, Children = { new Panel { Children = { content } } } };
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
        /// <summary>Moves by <paramref name="by"/> from where the last move left it.</summary>
        public void Move(Vector by, TimeSpan time, IEasing? easing = null) => Path(time, easing ?? new CubicEaseInOut(), (1, by));
        public void Path(TimeSpan time, IEasing easing, params (float At, Vector By)[] stops)
        {
            var move = Visual.Compositor.CreateVector3DKeyFrameAnimation(); var from = _at;
            move.InsertKeyFrame(0, from, easing);
            foreach (var (at, by) in stops) move.InsertKeyFrame(at, _at = new Vector3D(from.X + by.X, from.Y + by.Y, 0), easing);
            move.Duration = time; Visual.StartAnimation("Translation", move);
        }
        public void Scale(double fromX, double fromY, double toX, double toY, TimeSpan time)
        {
            var visual = Visual; visual.CenterPoint = new Vector3D(_size.Width / 2, _size.Height / 2, 0);
            var scale = visual.Compositor.CreateVector3DKeyFrameAnimation();
            scale.InsertKeyFrame(0, new Vector3D(fromX, fromY, 1), new CubicEaseInOut()); scale.InsertKeyFrame(1, new Vector3D(toX, toY, 1), new CubicEaseInOut());
            scale.Duration = time; visual.StartAnimation("Scale", scale);
        }
        public void Fade(float from, float to, TimeSpan time)
        {
            var fade = Visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, from); fade.InsertKeyFrame(1, to); fade.Duration = time; Visual.StartAnimation("Opacity", fade);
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
        Choice("Picture", () => _method == MotionMethod.Picture, () => _method = MotionMethod.Picture);
        Choice("Card", () => _method == MotionMethod.Control, () => _method = MotionMethod.Control);
        foreach (string move in Moves)
        {
            var button = ClientTheme.Primary(new Button { Name = "move_" + move.Replace(' ', '_'), Content = new TextBlock { Text = move, FontSize = 12, Foreground = ClientTheme.Brush("primaryInk") }, MinHeight = 40, Margin = new Thickness(2) });
            button.Click += async (_, _) => await PlayAsync(move);
            _controls.Children.Add(button);
        }
    }

    /// <summary>Plays one move at the chosen speed; the table is as it was afterwards.</summary>
    public async Task PlayAsync(string move)
    {
        if (_busy || !Ready) return;
        _busy = true;
        var hidden = new List<Control>();
        try { await PlayMoveAsync(move, hidden); await Task.Delay(400); }
        catch (Exception error) { Fail(error); }
        finally { foreach (var control in hidden) control.Opacity = 1; _layer.Children.Clear(); _busy = false; }
    }

    private TimeSpan Time(double seconds) => TimeSpan.FromSeconds(seconds * _speed);

    private Rect Spot(string id) => _view!.Geometry!.Find(id) is { } place ? new(place.Bounds.X, place.Bounds.Y, place.Bounds.Width, place.Bounds.Height)
        : throw new InvalidOperationException("The table has no " + id + ".");

    private async Task PlayMoveAsync(string move, List<Control> hidden)
    {
        var model = _view!.Presentation!; var stage = _view.Stage!;
        string you = model.Player.PlayerId, they = model.Opponent.PlayerId;
        var active = model.Player.Active.Pokemon!; var foe = model.Opponent.Active.Pokemon!;
        Rect mine = Spot(you + ":active"), theirs = Spot(they + ":active"), bench = Spot(you + ":bench:0"), deck = Spot(you + ":deck"), discard = Spot(you + ":discard");
        var last = _view.Hand!.Children.OfType<CardTile>().Last();
        var inHand = new Rect(last.TranslatePoint(default, _layer) ?? default, last.Bounds.Size);
        void Hide(CardPresentation card) { if (stage.TileOf(card.InstanceId) is { } tile) { tile.Opacity = 0; hidden.Add(tile); } }
        Task<Mover> Board(CardPresentation card, Rect at) => Put(card, false, at);
        async Task<Mover> Put(CardPresentation card, bool mini, Rect at)
        {
            var mover = await MoverAsync(card, mini, at.Size, _method); mover.PlaceAt(at); return mover;
        }
        async Task Draw()
        {
            // The back turns over halfway: it narrows to an edge, and the face widens from it.
            var half = Time(.125); var way = inHand.Center - deck.Center; double small = deck.Width / inHand.Width;
            var face = await Put(last.Card, true, inHand);
            face.PlaceAt(deck); face.Root.Opacity = 0;
            var back = Add(CardFace.Back(1), inHand.Size); back.PlaceAt(deck);
            back.Move(way / 2, half, new CubicEaseIn()); back.Scale(small, small, 0, (1 + small) / 2, half);
            await Task.Delay(half);
            back.Root.IsVisible = false; face.Root.Opacity = 1;
            face.Path(half, new CubicEaseOut(), (0, way / 2), (1, way)); face.Scale(0, (1 + small) / 2, 1, 1, half);
            await Task.Delay(half);
        }
        async Task Point()
        {
            var pip = Add(new Border { Background = Brushes.Gold, BorderBrush = Brushes.White, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12) }, new Size(24, 24));
            pip.PlaceAt(theirs); pip.Move(Spot(GeometryIds.PlayerHud).Center - theirs.Center, Time(.3)); await Task.Delay(Time(.3));
            pip.Root.IsVisible = false;
        }
        async Task Attack(Mover attacker, Mover target)
        {
            var up = (theirs.Center - mine.Center) * .35;
            attacker.Path(Time(.35), new CubicEaseInOut(), (.4f, up), (1, default));
            await Task.Delay(Time(.15));
            target.Path(Time(.35), new LinearEasing(), (.2f, new(-7, 0)), (.4f, new(7, 0)), (.6f, new(-5, 0)), (.8f, new(4, 0)), (1, default));
            await Task.Delay(Time(.35));
        }
        async Task KnockOut(Mover target)
        {
            var stamp = Add(new Border { Background = ClientTheme.Brush("knockout"), CornerRadius = new CornerRadius(6), Child = new TextBlock { Text = "KO", FontFamily = ClientFonts.Names, FontWeight = ClientFonts.NamesWeight,
                FontSize = 20, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }, new Size(56, 30));
            stamp.PlaceAt(theirs); stamp.Scale(1.8, 1.8, 1, 1, Time(.15)); await Task.Delay(Time(.3));
            stamp.Fade(1, 0, Time(.1));
            var pile = Spot(they + ":discard"); double small = pile.Width / theirs.Width;
            target.Move(pile.Center - theirs.Center, Time(.3)); target.Scale(1, 1, small, small, Time(.3)); await Task.Delay(Time(.3));
            target.Root.IsVisible = false;
        }
        switch (move)
        {
            case "Draw": await Draw(); break;
            case "Play":
            case "Evolve":
            {
                var to = move == "Play" ? bench : mine; double time = move == "Play" ? .25 : .3;
                var card = await Board(active, to); card.PlaceAt(inHand);
                double grow = inHand.Width / to.Width;
                card.Move(to.Center - inHand.Center, Time(time), move == "Play" ? null : new BackEaseOut()); card.Scale(grow, grow, 1, 1, Time(time)); await Task.Delay(Time(time)); break;
            }
            case "Energy":
            {
                var from = Spot(you + ":energy"); var disc = Add(SemanticIcons.EnergyDisc(model.Player.EnergyZone.Next ?? EnergyType.Grass), new Size(40, 40)); disc.PlaceAt(from);
                disc.Move(mine.Center - from.Center, Time(.25)); disc.Scale(1, 1, .5, .5, Time(.25)); await Task.Delay(Time(.25)); break;
            }
            case "Trainer":
            {
                var card = await Put(model.Hand.Cards.FirstOrDefault(c => c.Face?.PrintedHp == null) ?? last.Card, true, inHand);
                var middle = new Point(_layer.Bounds.Width / 2, _layer.Bounds.Height / 2); double small = discard.Width / inHand.Width;
                card.Move(middle - inHand.Center, Time(.2)); card.Scale(1, 1, 1.3, 1.3, Time(.2)); await Task.Delay(Time(.35));
                card.Move(discard.Center - middle, Time(.25)); card.Scale(1.3, 1.3, small, small, Time(.25)); await Task.Delay(Time(.25)); break;
            }
            case "Switch":
            {
                var other = model.Player.Bench.Select(s => s.Pokemon).OfType<CardPresentation>().FirstOrDefault();
                var spot = other != null && stage.SlotOf(other.InstanceId) is { } slot ? Spot(slot) : bench;
                var front = await Board(active, mine); var reserve = await Board(other ?? foe, spot);
                Hide(active); if (other != null) Hide(other);
                double grow = mine.Width / spot.Width; var way = spot.Center - mine.Center;
                front.Move(way, Time(.3)); front.Scale(1, 1, 1 / grow, 1 / grow, Time(.3)); reserve.Move(-way, Time(.3)); reserve.Scale(1, 1, grow, grow, Time(.3));
                await Task.Delay(Time(.3)); break;
            }
            case "Point": await Point(); break;
            default:
            {
                var target = await Board(foe, theirs); var attacker = await Board(active, mine); Hide(foe); Hide(active);
                // Every card of the chain is ready before it starts, so that getting one ready never holds the chain up.
                var reserve = model.Opponent.Bench.Select(s => s.Pokemon).OfType<CardPresentation>().FirstOrDefault();
                var next = move == "Whole attack" ? await Board(reserve ?? foe, theirs) : null;
                if (next != null) next.Root.Opacity = 0;
                if (move is "Attack" or "Whole attack") await Attack(attacker, target);
                if (move is "Knock Out" or "Whole attack") await KnockOut(target);
                if (next == null) break;
                await Point();
                // The opponent promotes from the Bench, then draws for the turn: a card back, which stays face down.
                var from = Spot(they + ":bench:0");
                if (reserve != null && stage.SlotOf(reserve.InstanceId) is { } its) from = Spot(its);
                next.PlaceAt(from); if (reserve != null) Hide(reserve);
                double small = from.Width / theirs.Width;
                next.Move(theirs.Center - from.Center, Time(.3)); next.Scale(small, small, 1, 1, Time(.3)); await Task.Delay(Time(.4));
                var pack = Spot(they + ":deck"); var back = Add(CardFace.Back(1), pack.Size); back.PlaceAt(pack);
                back.Move(new Point(_layer.Bounds.Width / 2, 0) - pack.Center, Time(.25)); await Task.Delay(Time(.25)); break;
            }
        }
    }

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
