using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// What the player does on the table before the engine hears of it (Milestone 9 E3): a card placed in setup or taken back, a hand that opens or closes, and what was let
/// go where it can't go. The table is drawn as it now is, at once, and takes input as it does; what has another place on it is only seen to come from where it was. So
/// nothing is copied, hidden or waited for, and ending a glide early, for another window size, the background or a publication, is leaving everything where it is.
/// Cards on their way to another publication are <see cref="CardMotion"/>'s.
/// </summary>
internal sealed class TableGlides(TableContext table, ClientHost host)
{
    /// <summary>Where something is: its middle, how wide it is and how far it is turned, in degrees.</summary>
    public readonly record struct Pose(Point Centre, double Width, double Angle = 0);
    private sealed record Glide(Control Control, Pose To, Point Foot, Vector By, double Scale, double Turn, double Time, Stopwatch Clock)
    {
        /// <summary>Where it is seen now.</summary>
        public Pose Now
        {
            get
            {
                double left = 1 - Easing.Ease(Math.Min(1, Clock.Elapsed.TotalMilliseconds / Time)), scale = 1 + (Scale - 1) * left, angle = To.Angle + Turn * left;
                return new(Foot + By * left + Up(To, Foot, angle) * scale, To.Width * scale, angle);
            }
        }
        public bool Over => Clock.Elapsed.TotalMilliseconds >= Time;
    }

    private static readonly Easing Easing = new CubicEaseOut();
    /// <summary>What glides, by a card's instance id or a zone's name.</summary>
    private readonly Dictionary<string, Glide> _glides = new(StringComparer.Ordinal);
    /// <summary>Where everything was when the table was last laid out, or where it was let go since.</summary>
    private Dictionary<string, (Pose Pose, bool InHand)> _places = new(StringComparer.Ordinal);
    private readonly HashSet<string> _letGo = new(StringComparer.Ordinal);
    private Size _size;
    private DisplayStamp? _stamp;
    private bool _expanded;
    /// <summary>What would cut off something that glides, such as the area the hand scrolls in, until nothing does.</summary>
    private readonly List<Visual> _opened = [];
    private Control? _raised;
    private int _number;

    private double Pace => host.MotionPace * table.AnimationPace;
    private bool Off => Pace <= 0 || table.Motion.Playing;
    /// <summary>The times and looks of motion as the player has set them, or null when nothing moves.</summary>
    public MotionStyles? Styles => Pace <= 0 ? null : CardMotion.StylesFor(table.ReducedMotion, Pace);
    private GlideTimes Times => CardMotion.StylesFor(table.ReducedMotion, Pace).Glides;

    /// <summary>How many glides have begun, and what is on its way now; for checks.</summary>
    public int Count { get; private set; }
    public bool Clipped => table.Table.Hand!.GetSelfAndVisualAncestors().TakeWhile(v => !ReferenceEquals(v, table.Table.HandArea)).Any(v => v.ClipToBounds);
    public IEnumerable<string> Gliding => _glides.Where(g => !g.Value.Over).Select(g => g.Key);
    /// <summary>Where a card or zone is seen now, if it glides; for checks.</summary>
    public Pose? Seen(string key) => _glides.TryGetValue(key, out var glide) && !glide.Over ? glide.Now : null;
    public Pose? Place(string key) => _places.TryGetValue(key, out var place) ? place.Pose : null;

    /// <summary>
    /// The table is being laid out at <paramref name="size"/>: what has another place on the same board than before glides there. A new publication brings its own
    /// motion, but one that opens the hand for a choice opens it from <paramref name="collapsed"/>.
    /// </summary>
    public void Follow(TableGeometry geometry, Func<TableGeometry> collapsed, Size size, bool expanded)
    {
        var stamp = table.Stamp;
        bool same = stamp == _stamp && size == _size && _places.Count > 0, opens = !same && expanded && !_expanded && size == _size && _places.Count > 0;
        var places = Places(geometry);
        if (Off || !same && !opens) Stop();
        else
        {
            if (opens) { Stop(); _places = Places(collapsed()); }
            foreach (var (key, (pose, inHand)) in places)
            {
                if (!_places.TryGetValue(key, out var was)) continue;
                bool letGo = _letGo.Contains(key), moved = !Near(was.Pose, pose) || letGo;
                var control = ControlOf(key, geometry);
                if (control == null) continue;
                if (!moved)
                {
                    // Drawn again on its way, it goes on from there.
                    if (_glides.TryGetValue(key, out var on) && !on.Over && !ReferenceEquals(on.Control, control)) Start(key, control, on.Now, pose, on.Time - on.Clock.Elapsed.TotalMilliseconds);
                    continue;
                }
                bool placed = was.InHand != inHand || !inHand && was.Pose.Width != pose.Width && expanded == _expanded;
                var from = !letGo && _glides.TryGetValue(key, out var going) && !going.Over ? going.Now : was.Pose;
                if (table.ReducedMotion) { if (placed) FadeIn(control); continue; }
                Start(key, control, from, pose, letGo && !placed ? Times.Back : placed ? Times.Place : Times.Hand);
            }
        }
        _letGo.Clear(); _places = places; _size = size; _stamp = stamp; _expanded = expanded;
    }

    /// <summary>A card was let go at <paramref name="from"/>: wherever the table has it next, it comes from there.</summary>
    public void LetGo(string? card, Pose from)
    {
        if (Off || card == null || !_places.TryGetValue(card, out var place)) return;
        _places[card] = (from, place.InHand); _letGo.Add(card);
        table.View.InvalidateMeasure();
    }

    /// <summary>Something that has its place already, but is no zone or card of the table's own, is seen to come there from <paramref name="from"/>.</summary>
    public void Come(string key, Control? control, Pose from)
    {
        if (Off || table.ReducedMotion || control is not { IsEffectivelyVisible: true, Bounds.Width: > 0 }
            || control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), table.Interaction.DragLayer) is not { } centre) return;
        Start(key, control, from, new(centre, control.Bounds.Width), Times.Back, control.Bounds.Height / control.Bounds.Width);
    }

    /// <summary>Everything is where the table has it.</summary>
    public void Stop()
    {
        _number++;
        foreach (var glide in _glides.Values) Rest(glide.Control);
        _glides.Clear(); _letGo.Clear(); Clip();
    }
    /// <summary>The table is made anew: nothing on it has been anywhere yet.</summary>
    public void Forget() { Stop(); _places = new(StringComparer.Ordinal); _stamp = null; }

    // ----- Places -----

    private static Dictionary<string, (Pose, bool)> Places(TableGeometry geometry)
    {
        var places = new Dictionary<string, (Pose, bool)>(StringComparer.Ordinal);
        foreach (var place in geometry.Placements)
        {
            var bounds = place.Bounds; var foot = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height);
            if (place.Kind == PlacementKind.HandCard) places[place.CardId!] = (new(foot + Up(place.Angle, bounds.Height / 2), bounds.Width, place.Angle), true);
            else if (place.Kind == PlacementKind.Zone || place.Id == GeometryIds.PlayerHud) places[Key(place)] = (new(foot - new Vector(0, bounds.Height / 2), bounds.Width), false);
        }
        return places;
    }
    private static string Key(Placement place) => place.CardId ?? "zone:" + place.Id;
    private Control? ControlOf(string key, TableGeometry geometry)
    {
        if (table.Table.Hand?.Children.OfType<CardTile>().FirstOrDefault(t => t.Card.InstanceId == key) is { } held) return held;
        if (table.Table.Stage is not { } stage) return null;
        if (key == "zone:" + GeometryIds.PlayerHud) return stage.PlayerHud;
        return geometry.Placements.FirstOrDefault(p => p.Kind == PlacementKind.Zone && Key(p) == key) is { } place ? stage.ControlIn(place.Id) : null;
    }
    private static bool Near(Pose a, Pose b) => Math.Abs(a.Centre.X - b.Centre.X) < .1 && Math.Abs(a.Centre.Y - b.Centre.Y) < .1 && Math.Abs(a.Width - b.Width) < .1 && Math.Abs(a.Angle - b.Angle) < .01;
    /// <summary>From the foot of something turned by <paramref name="angle"/> to its middle, <paramref name="half"/> its height away.</summary>
    private static Vector Up(double angle, double half) => new(half * Math.Sin(angle * Math.PI / 180), -half * Math.Cos(angle * Math.PI / 180));
    private static Vector Up(Pose at, Point foot, double angle) { var up = at.Centre - foot; return Up(angle, Math.Sqrt(up.X * up.X + up.Y * up.Y)); }

    // ----- Moving -----

    private void Start(string key, Control control, Pose from, Pose to, double time, double? aspect = null)
    {
        if (_glides.Remove(key, out var before) && !ReferenceEquals(before.Control, control)) Rest(before.Control);
        if (time < 1 || to.Width <= 0 || ElementComposition.GetElementVisual(control) is not { } visual) return;
        // The table may still have to give the control the size it has there.
        double height = to.Width * (aspect ?? AspectOf(key)), scale = from.Width / to.Width;
        var foot = to.Centre - Up(to.Angle, height / 2);
        var by = from.Centre - Up(from.Angle, height * scale / 2) - foot;
        double turn = from.Angle - to.Angle;
        var glide = _glides[key] = new(control, to, foot, by, scale, turn, time, Stopwatch.StartNew());
        Count++;
        // As a picture of itself: a phone takes more than a frame to draw a whole hand again.
        SurfaceRides.Picture(control);
        visual.CenterPoint = new Vector3D(to.Width / 2, height, 0); // the hand turns its cards about their foot
        MotionMover.Vectors(visual, "Translation", time, [(0, new Vector3D(by.X, by.Y, 0), Easing), (time, default, Easing)]);
        MotionMover.Vectors(visual, "Scale", time, [(0, new Vector3D(scale, scale, 1), Easing), (time, new Vector3D(1, 1, 1), Easing)]);
        MotionMover.Scalars(visual, "RotationAngle", time, [(0, turn * Math.PI / 180, Easing), (time, 0, Easing)]);
        // A card comes to the hand from over the board, and a hand that closes starts higher than it has room for.
        if (control.Parent is HandFan) Unclip(control, table.Table.HandArea);
        // A placed card goes over the spots on its way, and a tap on it there is for the card.
        else if (control.Parent is BattlefieldStage && !key.StartsWith("zone:", StringComparison.Ordinal)) control.ZIndex = 1;
        // The Energy comes back to its disc, which is deep in a button of the stage's.
        else if (table.Table.Stage is { } stage && stage.IsVisualAncestorOf(control) && control.Parent is not BattlefieldStage)
        {
            Unclip(control, stage);
            _raised = control.GetVisualAncestors().OfType<Control>().First(c => ReferenceEquals(c.Parent, stage)); _raised.ZIndex = 1;
        }
        int number = _number;
        DispatcherTimer.RunOnce(() =>
        {
            if (number != _number || !_glides.TryGetValue(key, out var last) || !ReferenceEquals(last, glide)) return;
            _glides.Remove(key); Rest(control);
            if (_glides.Count == 0) Clip();
        }, TimeSpan.FromMilliseconds(time + 34));
    }
    private double AspectOf(string key)
    {
        var place = table.Table.Geometry?.Placements.FirstOrDefault(p => p.Kind is PlacementKind.HandCard or PlacementKind.Zone or PlacementKind.Surround && Key(p) == key);
        return place is { Bounds.Width: > 0 } ? place.Bounds.Height / place.Bounds.Width : HandFan.CardAspect;
    }

    private void FadeIn(Control control)
    {
        if (ElementComposition.GetElementVisual(control) is not { } visual) return;
        double time = Math.Max(1, Times.Place); Count++;
        MotionMover.Scalars(visual, "Opacity", time, [(0, MotionMover.Unseen, MotionMover.Linear), (time, 1, MotionMover.Linear)]);
    }

    /// <summary>Nothing between <paramref name="control"/> and <paramref name="area"/> cuts it off while it glides.</summary>
    private void Unclip(Control control, Visual? area)
    {
        foreach (var around in control.GetVisualAncestors().TakeWhile(v => !ReferenceEquals(v, area)).Where(v => v.ClipToBounds).ToArray()) { around.ClipToBounds = false; _opened.Add(around); }
    }
    private void Clip()
    {
        foreach (var around in _opened) around.ClipToBounds = true;
        _opened.Clear();
        if (_raised != null) _raised.ZIndex = 0;
        _raised = null;
    }

    /// <summary>A control is seen where it is laid out, whatever moved it before.</summary>
    internal static void Rest(Control control)
    {
        if (control.Parent is BattlefieldStage) control.ZIndex = 0;
        if (ElementComposition.GetElementVisual(control) is not { } visual) return;
        SurfaceRides.Redraw(control);
        visual.StopAnimation("Translation"); visual.StopAnimation("Scale"); visual.StopAnimation("RotationAngle");
        // The compositor sends only a value that is not the one it was given last, and it does not know where an animation has left the control.
        visual.Translation = new Vector3D(1, 0, 0); visual.Translation = default;
        visual.Scale = new Vector3D(2, 2, 1); visual.Scale = new Vector3D(1, 1, 1);
        visual.RotationAngle = 1; visual.RotationAngle = 0;
    }
}
