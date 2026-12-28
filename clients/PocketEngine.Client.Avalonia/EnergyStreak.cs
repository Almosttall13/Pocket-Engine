using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using PocketEngine.Client.Core;

namespace PocketEngine.Client.Avalonia;

internal enum StreakShape { Streak, Glow }

/// <summary>
/// One streak or glow of an energy effect: it goes from one place and size to another, and fades in and out on the way. Times are milliseconds from the start of the
/// plan; <paramref name="Angle"/> is in degrees, and a streak lies along it.
/// </summary>
internal readonly record struct StreakPath(StreakShape Shape, Color Color, double From, double Until, Point Start, Point End, Size StartSize, Size EndSize, double Angle, IEasing Easing, double Strength = 1)
{
    /// <summary>The share of its time in which it appears, and after which it begins to fade.</summary>
    public const double Appears = .15, Fades = .5;
}

/// <summary>
/// Draws one <see cref="StreakPath"/>: a ready-made picture that the compositor moves, as it moves cards. On the Moto G this dropped far fewer frames than painting
/// all of them in one visual on every frame (Milestone 9 E0, clients/README.md).
/// </summary>
internal sealed class EnergyStreak : Control
{
    public EnergyStreak(StreakPath path)
    {
        Path = path;
        Width = Math.Max(path.StartSize.Width, path.EndSize.Width); Height = Math.Max(path.StartSize.Height, path.EndSize.Height);
        IsHitTestVisible = false; Opacity = MotionMover.Unseen;
        Canvas.SetLeft(this, path.Start.X - Width / 2); Canvas.SetTop(this, path.Start.Y - Height / 2);
    }

    public StreakPath Path { get; }
    public bool Ready => Bounds.Width > 0;

    public override void Render(DrawingContext context)
    {
        var picture = Picture(Path.Shape, Path.Color);
        context.DrawImage(picture, new Rect(picture.Size), new Rect(Bounds.Size));
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _shown++; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _shown--; }

    private CompositionVisual? Placed()
    {
        if (ElementComposition.GetElementVisual(this) is not { } visual) return null;
        visual.CenterPoint = new Vector3D(Width / 2, Height / 2, 0);
        visual.RotationAngle = (float)(Path.Angle * Math.PI / 180);
        return visual;
    }
    private Vector3D Scale(Size size) => new(size.Width / Width, size.Height / Height, 1);

    /// <summary>Is drawn once as it will be, turned and scaled, but too faint to be seen: what the phone's graphics need for that is then there before it moves.</summary>
    public void Rehearse() { if (Placed() is { } visual) visual.Scale = Scale(Path.StartSize); }

    /// <summary>Hands its way to the compositor.</summary>
    /// <param name="total">How long the whole plan is, in milliseconds.</param>
    public void Start(double total)
    {
        if (Placed() is not { } visual) return;
        var p = Path; double time = p.Until - p.From; var linear = MotionMover.Linear;
        MotionMover.Vectors(visual, "Translation", total, [(p.From, default, linear), (p.Until, new Vector3D(p.End.X - p.Start.X, p.End.Y - p.Start.Y, 0), p.Easing)]);
        MotionMover.Vectors(visual, "Scale", total, [(p.From, Scale(p.StartSize), linear), (p.Until, Scale(p.EndSize), p.Easing)]);
        MotionMover.Scalars(visual, "Opacity", total, [(0, 0, linear), (p.From, 0, linear), (p.From + time * StreakPath.Appears, p.Strength, linear),
            (p.From + time * StreakPath.Fades, p.Strength, linear), (p.Until, 0, linear)]);
    }

    /// <summary>
    /// The two pictures, one pair for each color: under 80 KB a pair, made on first use and kept. They are charged to the process ledger, and the other owners of image
    /// memory may ask for them back while no effect is on screen (UI thread only).
    /// </summary>
    private static readonly Dictionary<(StreakShape, Color), RenderTargetBitmap> Pictures = [];
    private static IDisposable? _reclaimer;
    private static int _shown;
    /// <summary>Bytes of the pictures held now.</summary>
    internal static long HeldBytes => Pictures.Values.Sum(Bytes);
    private static long Bytes(RenderTargetBitmap picture) => (long)picture.PixelSize.Width * picture.PixelSize.Height * 4;

    private static long Reclaim(long wanted)
    {
        if (!Dispatcher.UIThread.CheckAccess() || _shown > 0) return 0;
        long held = HeldBytes;
        foreach (var picture in Pictures.Values) picture.Dispose();
        Pictures.Clear(); ResourceManager.Ledger.Release(ResourceOwner.Effects, held);
        return held;
    }

    private static RenderTargetBitmap Picture(StreakShape shape, Color color)
    {
        if (Pictures.TryGetValue((shape, color), out var made)) return made;
        bool streak = shape == StreakShape.Streak; var size = streak ? new PixelSize(128, 24) : new PixelSize(128, 128);
        var picture = new RenderTargetBitmap(size);
        using (var context = picture.CreateDrawingContext())
            context.DrawRectangle(new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop(Colors.White, 0), new GradientStop(Colors.White, streak ? .3 : .12), new GradientStop(color, streak ? .55 : .35),
                    new GradientStop(Color.FromArgb(70, color.R, color.G, color.B), .72), new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1),
                },
            }, null, new Rect(size.ToSize(1)));
        ResourceManager.Ledger.Charge(ResourceOwner.Effects, Bytes(picture));
        _reclaimer ??= ResourceManager.Ledger.RegisterReclaimer(ResourceOwner.Effects, Reclaim);
        return Pictures[(shape, color)] = picture;
    }
}
