using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.VisualTree;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// One thing that travels over the table (Milestone 7 A2). Its whole way is written down first, as keys at times of the plan, and then handed to the compositor
/// as one animation for each property, so nothing on the UI thread has to be on time between two parts of a move. Only a turn out of the table, which
/// needs a perspective the compositor has none for, is set every frame (<see cref="Turn"/>).
/// </summary>
internal sealed class MotionMover
{
    /// <summary>Room around a card for what hangs over its edge, such as the Energy below it.</summary>
    private const double Edge = 14;
    /// <summary>The largest its picture is made, as a multiple of the size it is laid out at.</summary>
    private const double Sharpest = 2.5;
    /// <summary>How strong the shadow of a card is that is lifted all the way.</summary>
    private const double ShadowStrength = .34;
    /// <summary>
    /// Too faint to be seen, but drawn: under .003 the compositor leaves a control out, and what it has never drawn holds up the frame that first shows it
    /// (its picture is made then and, the first time after an install, what the phone's graphics need to draw it).
    /// </summary>
    internal const double Unseen = .004;
    private readonly record struct Key(double Time, Point Centre, double Width, double Angle, IEasing Easing);
    private readonly record struct Level(double Time, double Value, IEasing Easing);
    private readonly Size _size, _room;
    private readonly List<Key> _keys = [];
    private readonly List<Level> _lifts = [], _fades = [];
    private readonly List<(double From, double Until, double Start, double End)> _turns = [];
    private readonly Panel _seen, _turning, _picture;
    private readonly Panel? _shadow;
    /// <summary>What makes it glow white, and the light around it.</summary>
    private Panel? _white, _halo;
    private readonly List<Level> _whites = [], _halos = [];
    private readonly Rotate3DTransform _turn = new() { Depth = 900 };
    internal static readonly IEasing Linear = new LinearEasing();

    /// <param name="size">The size the content is laid out at. It is drawn once at that size and moved as a picture from then on.</param>
    public MotionMover(Control content, Size size, bool shadow = false)
    {
        Content = content; _size = size; _room = size.Inflate(new Thickness(Edge));
        content.Width = size.Width; content.Height = size.Height; content.Margin = new Thickness(Edge);
        _turning = new Panel { Children = { (_picture = new Panel { Children = { content } }) } };
        _seen = new Panel { Opacity = 0 };
        if (shadow)
        {
            // Smaller than the card by as much as its soft edge spreads. The blur is drawn once: only the picture of it moves.
            _shadow = new Panel { Children = { new Panel { CacheMode = new BitmapCache(), Children = { new Border { Margin = new Thickness(Edge + 7), CornerRadius = new CornerRadius(6),
                Background = Brushes.Black, BoxShadow = new BoxShadows(new BoxShadow { Blur = 18, Spread = 2, Color = Colors.Black }) } } } } };
            _seen.Children.Add(_shadow);
        }
        _seen.Children.Add(_turning);
        Root = new Frame { Width = _room.Width, Height = _room.Height, IsHitTestVisible = false, Children = { _seen } };
    }

    /// <summary>Holds what is on its way: artwork in one keeps its picture until it has arrived (<see cref="LeasedArtwork"/>).</summary>
    internal sealed class Frame : Panel;

    public Control Content { get; }
    public Panel Root { get; }
    /// <summary>What has to be there before it moves; it is shown in time all the same.</summary>
    public Func<bool> Ready { get; init; } = () => true;
    /// <summary>What it shows from a later time on, each instead of the one before.</summary>
    private readonly List<(double Time, Control Picture, Func<bool> Ready)> _becomes = [];
    /// <summary>It, and all it will show on its way, is laid out and has its pictures.</summary>
    public bool AllReady => Content.Bounds.Width > 0 && Ready() && _becomes.All(b => b.Picture.Bounds.Width > 0 && b.Ready());
    /// <summary>Where it is and how wide at the end of what has been written down.</summary>
    public (Point Centre, double Width) Last => _keys.Count == 0 ? default : (_keys[^1].Centre, _keys[^1].Width);
    public Point? First => _keys.Count == 0 ? null : _keys[0].Centre;
    /// <summary>Whether it can be seen at a time; for checks.</summary>
    public bool SeenAt(double time) => _fades.LastOrDefault(f => f.Time <= time).Value > 0;
    /// <summary>When it sets out and when it has arrived, in milliseconds from the start of the plan.</summary>
    public (double From, double Until) Span => _keys.Count == 0 ? default : (_keys[0].Time, _keys[^1].Time);
    /// <summary>The control it stands in for on the table once it has come to rest, if any.</summary>
    public string? Lands { get; set; }
    /// <summary>It lies on a card that comes to rest, and stays as long as that one does: the table's own is under the card until then.</summary>
    public bool LiesOnCard { get; init; }

    // ----- Writing its way down. Times are milliseconds from the start of the plan; widths are the card's own, in dp. -----

    /// <summary>It is seen from <paramref name="time"/>, at rest at <paramref name="centre"/>.</summary>
    public MotionMover Appear(double time, Point centre, double width, double opacity = 1, double angle = 0)
    {
        if (_fades.Count > 0 || _keys.Count > 0) { Stay(time); return this; }
        if (time > 0) { _fades.Add(new(0, 0, Linear)); _fades.Add(new(time - .5, 0, Linear)); }
        _fades.Add(new(time, opacity, Linear));
        _keys.Add(new(time, centre, width, angle, Linear));
        return this;
    }
    /// <summary>It is at <paramref name="centre"/> at <paramref name="time"/>, having gone there from where it was before.</summary>
    public MotionMover To(double time, Point centre, double width, IEasing? easing = null, double angle = 0) { _keys.Add(new(time, centre, width, angle, easing ?? new CubicEaseInOut())); return this; }
    /// <summary>It stays where it is until <paramref name="time"/>.</summary>
    public MotionMover Stay(double time) { if (_keys.Count > 0 && _keys[^1].Time < time) _keys.Add(_keys[^1] with { Time = time, Easing = Linear }); return this; }
    public MotionMover Fade(double from, double until, double opacity)
    {
        _fades.Add(new(from, _fades.Count > 0 ? _fades[^1].Value : 1, Linear)); _fades.Add(new(until, opacity, Linear)); return this;
    }
    /// <summary>Its shadow tells how high it is: 0 lies on the table, 1 is as high as a card is lifted.</summary>
    public MotionMover Lift(double from, double until, double height, IEasing? easing = null)
    {
        _lifts.Add(new(from, _lifts.Count > 0 ? _lifts[^1].Value : 0, Linear)); _lifts.Add(new(until, height, easing ?? new CubicEaseOut())); return this;
    }
    /// <summary>Falls straight down, faster and faster, and gives a little as it lands: the last third of the time is the landing.</summary>
    public MotionMover Drop(double from, double until, Point centre, double width)
    {
        double time = until - from, lands = from + time * .62;
        Stay(from);
        Lift(from, lands, 0, new CubicEaseIn());
        return To(lands, centre, width, new CubicEaseIn()).To(from + time * .78, centre, width * .93, new SineEaseInOut()).To(until, centre, width, new SineEaseInOut());
    }
    /// <summary>Shakes from side to side where it is, less each time.</summary>
    public MotionMover Shake(double from, double time)
    {
        Stay(from);
        var (centre, width) = Last;
        foreach (var (share, by) in new[] { (.2, -7d), (.4, 7), (.6, -5), (.8, 4), (1, 0) }) To(from + time * share, centre + new Point(by, 0), width, Linear);
        return this;
    }
    /// <summary>
    /// The card whites out from <paramref name="from"/> to <paramref name="full"/>, with light around it in <paramref name="color"/>, and has its own colors again at
    /// <paramref name="until"/>. Once for each card.
    /// </summary>
    public MotionMover Whiten(double from, double full, double until, Color color)
    {
        _white = new Panel { Opacity = Unseen, Children = { new Border { Margin = new Thickness(Edge), CornerRadius = new CornerRadius(5), Background = Brushes.White } } };
        // The blur is drawn once: only the picture of it moves.
        _halo = new Panel { Opacity = Unseen, Children = { new Panel { CacheMode = new BitmapCache(), Children = { new Border { Margin = new Thickness(Edge + 2), CornerRadius = new CornerRadius(6),
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 16, Spread = 5, Color = color }) } } } } };
        _seen.Children.Insert(_seen.Children.IndexOf(_turning), _halo); _seen.Children.Add(_white);
        foreach (var (levels, begins) in new[] { (_whites, from + (full - from) * .35), (_halos, from) })
            levels.AddRange([new(0, 0, Linear), new(begins, 0, Linear), new(full, 1, new CubicEaseIn()), new(until, 0, new CubicEaseIn())]);
        return this;
    }
    /// <summary>How white it is at the most, and when; for checks.</summary>
    public (double Time, double White) Whitest => _whites.Count == 0 ? default : _whites.Select(w => (w.Time, w.Value)).MaxBy(w => w.Value);
    /// <summary>It shows <paramref name="picture"/> from <paramref name="time"/> on, wherever it is then.</summary>
    /// <returns>What does it at that time.</returns>
    public Action Becomes(double time, Control picture, Func<bool> ready)
    {
        picture.Width = _size.Width; picture.Height = _size.Height; picture.Margin = new Thickness(Edge); picture.Opacity = Unseen;
        var before = _becomes.Count > 0 ? _becomes[^1].Picture : Content;
        _becomes.Add((time, picture, ready)); _picture.Children.Add(picture);
        return () => { before.Opacity = 0; picture.Opacity = 1; };
    }
    /// <summary>What it shows at a time; for checks.</summary>
    public Control Shows(double time) => _becomes.LastOrDefault(b => b.Time <= time).Picture ?? Content;
    /// <summary>It turns about the axis across the table, end over end like a tossed coin, instead of the upright one.</summary>
    public bool Tumbles { get; init; }
    /// <summary>Turns about its axis from one angle to another, in degrees: the upright one, unless it <see cref="Tumbles"/>.</summary>
    public MotionMover Turned(double from, double until, double start, double end) { _turns.Add((from, until, start, end)); return this; }

    // ----- Moving -----

    /// <summary>Its way is written down: the picture of it is made as large as it gets on it, so that it is sharp there.</summary>
    public void Written()
    {
        if (_keys.Count > 0) _picture.CacheMode = new BitmapCache { RenderAtScale = Math.Clamp(_keys.Max(k => k.Width) / _size.Width, 1, Sharpest) };
    }

    /// <summary>
    /// Draws it once, too small and faint to be seen, so that no picture has to be made while cards move. One that turns is drawn turned: graphics hardware
    /// may have to prepare for a picture in perspective, and it is better to do that before the move than in the middle of it.
    /// </summary>
    public void Rehearse()
    {
        _seen.RenderTransform = new ScaleTransform(.02, .02); _seen.Opacity = Unseen;
        if (_turns.Count == 0) return;
        _turning.RenderTransform = _turn;
        if (Tumbles) _turn.AngleX = Turning; else _turn.AngleY = Turning;
    }
    private const double Turning = 12;

    /// <summary>Hands its way to the compositor.</summary>
    /// <param name="total">How long the whole plan is, in milliseconds.</param>
    public void Start(double total)
    {
        if (_keys.Count == 0 || ElementComposition.GetElementVisual(Root) is not { } visual) return;
        var home = _keys[0].Centre;
        Canvas.SetLeft(Root, home.X - _room.Width / 2); Canvas.SetTop(Root, home.Y - _room.Height / 2);
        var middle = new Vector3D(_room.Width / 2, _room.Height / 2, 0);
        visual.CenterPoint = middle;
        Vectors(visual, "Translation", total, _keys.Select(k => (k.Time, new Vector3D(k.Centre.X - home.X, k.Centre.Y - home.Y, 0), k.Easing)));
        Vectors(visual, "Scale", total, _keys.Select(k => (k.Time, new Vector3D(k.Width / _size.Width, k.Width / _size.Width, 1), k.Easing)));
        if (_keys.Any(k => k.Angle != 0)) Scalars(visual, "RotationAngle", total, _keys.Select(k => (k.Time, k.Angle * Math.PI / 180, k.Easing)));
        Scalars(visual, "Opacity", total, _fades.Select(f => (f.Time, f.Value, f.Easing)));
        if (_shadow != null && ElementComposition.GetElementVisual(_shadow) is { } shadow)
        {
            var lifts = _lifts.Count > 0 ? _lifts : [new(0, 0, Linear)];
            Vectors(shadow, "Translation", total, lifts.Select(l => (l.Time, new Vector3D(9 * l.Value, 20 * l.Value, 0), l.Easing)));
            Scalars(shadow, "Opacity", total, lifts.Select(l => (l.Time, ShadowStrength * l.Value, l.Easing)));
        }
        foreach (var (part, levels) in new[] { (_white, _whites), (_halo, _halos) })
            if (part != null && ElementComposition.GetElementVisual(part) is { } light) Scalars(light, "Opacity", total, levels.Select(l => (l.Time, l.Value, l.Easing)));
        if (_turns.Count > 0) { _turning.RenderTransform = _turn; Turn(0); }
        _seen.RenderTransform = null; _seen.Opacity = 1;
    }

    /// <summary>Puts it at once where it is, and as it looks, when the plan is over.</summary>
    public void End()
    {
        if (_keys.Count == 0 || ElementComposition.GetElementVisual(Root) is not { } visual) return;
        var home = _keys[0].Centre; var (_, centre, width, angle, _) = _keys[^1];
        // A new animation takes the place of the one that runs; a value set beside it would not be seen.
        void Vector(CompositionVisual of, string property, Vector3D value) => Vectors(of, property, 1, [(0, value, Linear), (1, value, Linear)]);
        void Scalar(CompositionVisual of, string property, double value) => Scalars(of, property, 1, [(0, value, Linear), (1, value, Linear)]);
        Vector(visual, "Translation", new Vector3D(centre.X - home.X, centre.Y - home.Y, 0));
        Vector(visual, "Scale", new Vector3D(width / _size.Width, width / _size.Width, 1));
        if (_keys.Any(k => k.Angle != 0)) Scalar(visual, "RotationAngle", angle * Math.PI / 180);
        Scalar(visual, "Opacity", _fades[^1].Value);
        if (_shadow == null || _lifts.Count == 0 || ElementComposition.GetElementVisual(_shadow) is not { } shadow) return;
        Vector(shadow, "Translation", new Vector3D(9 * _lifts[^1].Value, 20 * _lifts[^1].Value, 0));
        Scalar(shadow, "Opacity", ShadowStrength * _lifts[^1].Value);
    }

    /// <summary>Sets the turn for <paramref name="time"/>.</summary>
    public void Turn(double time)
    {
        if (_turns.Count == 0) return;
        double angle = time < _turns[0].From ? _turns[0].Start : 0;
        foreach (var (from, until, start, end) in _turns)
            if (time >= from) angle = time >= until ? end : start + (end - start) * new SineEaseInOut().Ease((time - from) / (until - from));
        if (Tumbles) { if (_turn.AngleX != angle) _turn.AngleX = angle; }
        else if (_turn.AngleY != angle) _turn.AngleY = angle;
    }

    /// <summary>The keys as the compositor wants them: from 0 to 1, each after the one before.</summary>
    private static IEnumerable<(float At, T Value, IEasing Easing)> Shares<T>(double total, IEnumerable<(double Time, T Value, IEasing Easing)> keys)
    {
        float last = -1;
        foreach (var (time, value, easing) in keys)
        {
            float at = (float)Math.Clamp(time / total, 0, 1);
            if (last < 0 && at > 0) yield return (last = 0, value, easing);
            if (at <= last) at = last + 1e-5f;
            if (at > 1) yield break;
            yield return (last = at, value, easing);
        }
    }
    internal static void Vectors(CompositionVisual visual, string property, double total, IEnumerable<(double Time, Vector3D Value, IEasing Easing)> keys)
    {
        var animation = visual.Compositor.CreateVector3DKeyFrameAnimation();
        foreach (var (at, value, easing) in Shares(total, keys)) animation.InsertKeyFrame(at, value, easing);
        animation.Duration = TimeSpan.FromMilliseconds(total); visual.StartAnimation(property, animation);
    }
    internal static void Scalars(CompositionVisual visual, string property, double total, IEnumerable<(double Time, double Value, IEasing Easing)> keys)
    {
        var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        foreach (var (at, value, easing) in Shares(total, keys)) animation.InsertKeyFrame(at, (float)value, easing);
        animation.Duration = TimeSpan.FromMilliseconds(total); visual.StartAnimation(property, animation);
    }

    /// <summary>Whether the artwork and the printed faces under <paramref name="root"/> are there to be drawn.</summary>
    internal static bool Drawn(Visual root) => root.Bounds.Width > 0
        && root.GetVisualDescendants().OfType<LeasedArtwork>().All(art => art.IsSettled)
        && root.GetSelfAndVisualDescendants().OfType<CardFace>().All(face => !face.IsPrinted || face.Bake != null);
}
