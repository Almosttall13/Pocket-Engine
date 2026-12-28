using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PocketEngine.Client.Avalonia;

/// <summary>How something is seen, for where and how it is laid out.</summary>
/// <param name="By">How far from its place.</param>
/// <param name="Angle">In degrees.</param>
internal readonly record struct SeenAs(Vector By, double Scale = 1, double Angle = 0, double Opacity = 1)
{
    /// <summary>In its place, as it is.</summary>
    public static readonly SeenAs Resting = new(default);
}

/// <summary>
/// Moves controls that are laid out already (Milestone 9 E4): menus, screens and cards that are read, and the cards of the deck's row. As with <see cref="TableGlides"/>,
/// a control has its place and takes input at once, and is only seen to come there; the compositor does the moving. A control that is sent somewhere else on its way
/// goes on from where it is seen.
/// A phone takes several frames to draw a sheet or a card for the first time, so everything is drawn once before it starts: what is new too faint to be seen, and the
/// rest where it is. What is large is moved as a picture of itself.
/// </summary>
internal sealed class SurfaceRides
{
    /// <param name="Holds">The share of the time in which its opacity stays as it was; the rest is the fade.</param>
    private sealed record Ride(SeenAs From, SeenAs To, double Time, Point About, double Holds, double? Peak, Stopwatch Clock)
    {
        public bool Over => Clock.Elapsed.TotalMilliseconds >= Time;
        public SeenAs Now
        {
            get
            {
                double at = Math.Min(1, Clock.Elapsed.TotalMilliseconds / Time), done = Easing.Ease(at), faded = Math.Clamp((at - Holds) / (1 - Holds), 0, 1);
                double scale = Peak is not { } peak ? From.Scale + (To.Scale - From.Scale) * done : at < Peaks ? From.Scale + (peak - From.Scale) * Easing.Ease(at / Peaks) : peak + (To.Scale - peak) * Easing.Ease((at - Peaks) / (1 - Peaks));
                return new(From.By + (To.By - From.By) * done, scale, From.Angle + (To.Angle - From.Angle) * done, From.Opacity + (To.Opacity - From.Opacity) * faded);
            }
        }
    }

    /// <summary>When a control that pops is at its largest, as a share of the time.</summary>
    private const double Peaks = .55;
    private static readonly Easing Easing = new CubicEaseOut();
    private readonly Dictionary<Control, Ride> _rides = [];

    /// <summary>Told when the first frame of a ride was drawn, for measuring. Not of the dimming, which begins while the sheet is still being drawn for the first time.</summary>
    internal static Action<long>? Begun { get; set; }
    /// <summary>How many have begun; for checks.</summary>
    public int Count { get; private set; }
    /// <summary>Whether something is on its way.</summary>
    public bool Any => _rides.Values.Any(r => !r.Over);
    /// <summary>How a control is seen now.</summary>
    public SeenAs Now(Control control) => _rides.TryGetValue(control, out var ride) ? ride.Now : SeenAs.Resting;

    /// <summary>A control is seen to go from one look to another.</summary>
    /// <param name="about">The point of it that it grows and turns about; its middle by default.</param>
    /// <param name="holds">The share of the time before its opacity begins to change.</param>
    /// <param name="over">What to do once it is there. Not called when it is sent elsewhere before.</param>
    /// <param name="peak">The size it passes through on the way, for its own.</param>
    /// <param name="stays">It stays as it is then: it is about to be taken away.</param>
    /// <param name="large">It is moved as a picture that is made once, because drawing it again for every frame takes longer than a frame.</param>
    /// <param name="fresh">It has not been on screen yet.</param>
    /// <param name="waits">It is drawn before it starts. What is on its way already goes on from there at once.</param>
    public void Start(Control control, SeenAs from, SeenAs to, double time, Point? about = null, double holds = 0, Action? over = null, bool stays = false, double? peak = null, bool large = false, bool fresh = false, bool waits = true)
    {
        bool moving = _rides.TryGetValue(control, out var was) && was.Clock.IsRunning;
        _rides.Remove(control);
        if (time < 1 || ElementComposition.GetElementVisual(control) is not { } visual) { if (!stays) Rest(control); over?.Invoke(); return; }
        var middle = about ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        var ride = _rides[control] = new(from, to, time, middle, holds, peak, new Stopwatch());
        Count++;
        if (large) Picture(control);
        bool Current() => _rides.TryGetValue(control, out var last) && ReferenceEquals(last, ride);
        if (!waits || moving) { Go(); return; }
        visual.CenterPoint = new Vector3D(middle.X, middle.Y, 0);
        const double Held = 60_000;
        if (fresh) MotionMover.Scalars(visual, "Opacity", Held, [(0, MotionMover.Unseen, MotionMover.Linear), (Held, MotionMover.Unseen, MotionMover.Linear)]);
        else
        {
            if (from.Opacity != 1) MotionMover.Scalars(visual, "Opacity", Held, [(0, Faint(from.Opacity), MotionMover.Linear), (Held, Faint(from.Opacity), MotionMover.Linear)]);
            var (by, size) = (new Vector3D(from.By.X, from.By.Y, 0), new Vector3D(from.Scale, from.Scale, 1));
            if (from.By != default) MotionMover.Vectors(visual, "Translation", Held, [(0, by, MotionMover.Linear), (Held, by, MotionMover.Linear)]);
            if (from.Scale != 1) MotionMover.Vectors(visual, "Scale", Held, [(0, size, MotionMover.Linear), (Held, size, MotionMover.Linear)]);
            if (from.Angle != 0) MotionMover.Scalars(visual, "RotationAngle", Held, [(0, from.Angle * Math.PI / 180, MotionMover.Linear), (Held, from.Angle * Math.PI / 180, MotionMover.Linear)]);
        }
        OnceDrawn(visual, _ => { if (Current()) Go(); });

        void Go()
        {
            visual.CenterPoint = new Vector3D(middle.X, middle.Y, 0);
            if (from.By != to.By || from.By != default) MotionMover.Vectors(visual, "Translation", time, [(0, new Vector3D(from.By.X, from.By.Y, 0), Easing), (time, new Vector3D(to.By.X, to.By.Y, 0), Easing)]);
            if (peak is { } most) MotionMover.Vectors(visual, "Scale", time, [(0, new Vector3D(from.Scale, from.Scale, 1), Easing), (time * Peaks, new Vector3D(most, most, 1), Easing), (time, new Vector3D(to.Scale, to.Scale, 1), Easing)]);
            else if (from.Scale != to.Scale || from.Scale != 1) MotionMover.Vectors(visual, "Scale", time, [(0, new Vector3D(from.Scale, from.Scale, 1), Easing), (time, new Vector3D(to.Scale, to.Scale, 1), Easing)]);
            if (from.Angle != to.Angle || from.Angle != 0) MotionMover.Scalars(visual, "RotationAngle", time, [(0, from.Angle * Math.PI / 180, Easing), (time, to.Angle * Math.PI / 180, Easing)]);
            // Opacity goes evenly, so that a fade can be seen for all of its time.
            if (fresh || from.Opacity != to.Opacity || from.Opacity != 1)
                MotionMover.Scalars(visual, "Opacity", time, [(0, Faint(from.Opacity), MotionMover.Linear), (time * holds, Faint(from.Opacity), MotionMover.Linear), (time, to.Opacity, MotionMover.Linear)]);
            // The compositor counts from the first frame it draws, which can come late.
            OnceDrawn(visual, drawn =>
            {
                if (!Current()) return;
                ride.Clock.Start(); if (waits) Begun?.Invoke(drawn);
                DispatcherTimer.RunOnce(() =>
                {
                    if (!Current()) return;
                    _rides.Remove(control);
                    if (!stays) Rest(control);
                    over?.Invoke();
                }, TimeSpan.FromMilliseconds(time + 34));
            });
        }
    }
    /// <summary>Goes on once all that is there now has been drawn. Frames can stop coming when nothing is shown; it goes on all the same.</summary>
    /// <param name="then">Told when that was, by <see cref="Stopwatch.GetTimestamp"/>: the UI thread may be at something else by then.</param>
    private static void OnceDrawn(CompositionVisual visual, Action<long> then)
    {
        bool done = false;
        void Once(long drawn) { if (done) return; done = true; then(drawn); }
        visual.Compositor.RequestCompositionBatchCommitAsync().Rendered.ContinueWith(_ => { long drawn = Stopwatch.GetTimestamp(); Dispatcher.UIThread.Post(() => Once(drawn), DispatcherPriority.Send); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        DispatcherTimer.RunOnce(() => Once(Stopwatch.GetTimestamp()), TimeSpan.FromMilliseconds(1000));
    }
    private static double Faint(double opacity) => Math.Max(opacity, MotionMover.Unseen);

    /// <summary>A control is where and as it is laid out.</summary>
    public void Stop(Control control) { if (_rides.Remove(control)) Rest(control); }
    /// <summary>The same for one that has gone somewhere to stay.</summary>
    public void Return(Control control) { _rides.Remove(control); Rest(control); }
    public bool Has(Control control) => _rides.ContainsKey(control);
    /// <summary>The same for a control and all that is in it.</summary>
    public void StopIn(Control root) { foreach (var control in _rides.Keys.Where(c => ReferenceEquals(c, root) || root.IsVisualAncestorOf(c)).ToArray()) Stop(control); }
    public void Stop() { foreach (var control in _rides.Keys.ToArray()) Stop(control); }

    /// <summary>A control is shown as a picture of itself from the next frame. The compositor is told of that only with something else that changes in it, and would go on drawing all of it.</summary>
    internal static void Picture(Control control)
    {
        if (control.CacheMode != null) return;
        control.CacheMode = new BitmapCache(); control.InvalidateVisual();
    }
    /// <summary>A control that was shown as a picture is drawn itself again. The compositor does not see that as a change, and would leave the picture on screen, a part of a pixel off.</summary>
    internal static void Redraw(Control control)
    {
        if (control.CacheMode == null) return;
        control.CacheMode = null; control.InvalidateVisual();
    }

    private static void Rest(Control control)
    {
        TableGlides.Rest(control); Redraw(control);
        if (ElementComposition.GetElementVisual(control) is not { } visual) return;
        // As there: the compositor does not know where an animation has left it.
        visual.StopAnimation("Opacity"); visual.Opacity = .5f; visual.Opacity = (float)control.Opacity;
    }
}
