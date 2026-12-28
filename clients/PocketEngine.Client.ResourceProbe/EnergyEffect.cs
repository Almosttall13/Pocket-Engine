using System.Collections.Immutable;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using PocketEngine.Client.Avalonia;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>How the pieces of an energy effect are drawn (Milestone 9 E0). Both draw the same pieces from the same two small pictures.</summary>
public enum EffectMethod
{
    /// <summary>Each piece is a control with a ready-made picture, moved by the compositor as cards are.</summary>
    Pictures,
    /// <summary>One visual paints every piece on the render thread, on every frame.</summary>
    Painted,
}

internal enum PieceShape { Streak, Glow }

/// <summary>
/// One streak or glow: it goes from one place and size to another and fades in and out on the way. Times are milliseconds from the start of the effect;
/// <paramref name="Angle"/> is in degrees, and a streak lies along it.
/// </summary>
internal readonly record struct EffectPiece(PieceShape Shape, Color Color, double From, double Until, Point Start, Point End, Size StartSize, Size EndSize, double Angle, IEasing Easing, double Strength = 1)
{
    /// <summary>The share of its time in which it appears, and after which it begins to fade.</summary>
    public const double Appears = .15, Fades = .5;
}

/// <summary>The pieces of an energy effect on a layer over the table, drawn one way or the other.</summary>
internal sealed class EnergyEffect
{
    private readonly ImmutableArray<EffectPiece> _pieces;
    private readonly List<PieceView> _views = [];
    private readonly Control? _canvas;
    private readonly double _total;
    private CompositionCustomVisual? _painting;

    public EnergyEffect(Canvas layer, EffectMethod method, ImmutableArray<EffectPiece> pieces)
    {
        _pieces = pieces; _total = pieces.Max(p => p.Until);
        if (method == EffectMethod.Painted)
        {
            _canvas = new Panel { Width = layer.Bounds.Width, Height = layer.Bounds.Height, IsHitTestVisible = false };
            layer.Children.Add(_canvas);
            return;
        }
        foreach (var piece in pieces) { var view = new PieceView(piece); _views.Add(view); layer.Children.Add(view); }
    }

    public int Count => _pieces.Length;
    public bool Ready => _canvas != null ? _canvas.Bounds.Width > 0 : _views.All(v => v.Bounds.Width > 0);

    /// <summary>Draws every picture once, too faint to be seen, so that the first frame of the effect does not have to load them.</summary>
    public void Rehearse()
    {
        if (_canvas == null) return; // the views start that faint
        var compositor = ElementComposition.GetElementVisual(_canvas)!.Compositor;
        _painting = compositor.CreateCustomVisual(new Painter(_pieces, _total));
        _painting.Size = new Vector(_canvas.Bounds.Width, _canvas.Bounds.Height);
        ElementComposition.SetElementChildVisual(_canvas, _painting);
    }

    public void Start()
    {
        _painting?.SendHandlerMessage(Painter.Begin);
        foreach (var view in _views) view.Start(_total);
    }

    // ----- The two pictures, one pair for each color -----

    private static readonly Dictionary<(PieceShape, Color), RenderTargetBitmap> Pictures = [];
    private static RenderTargetBitmap Picture(PieceShape shape, Color color)
    {
        if (Pictures.TryGetValue((shape, color), out var made)) return made;
        var size = shape == PieceShape.Streak ? new PixelSize(128, 24) : new PixelSize(128, 128);
        var picture = new RenderTargetBitmap(size);
        using (var context = picture.CreateDrawingContext())
            context.DrawRectangle(new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop(Colors.White, 0), new GradientStop(Colors.White, shape == PieceShape.Streak ? .3 : .12), new GradientStop(color, shape == PieceShape.Streak ? .55 : .35),
                    new GradientStop(Color.FromArgb(70, color.R, color.G, color.B), .72), new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1),
                },
            }, null, new Rect(size.ToSize(1)));
        return Pictures[(shape, color)] = picture;
    }

    // ----- One control for each piece -----

    private sealed class PieceView : Control
    {
        private readonly EffectPiece _piece;
        private readonly RenderTargetBitmap _picture;
        public PieceView(EffectPiece piece)
        {
            _piece = piece; _picture = Picture(piece.Shape, piece.Color);
            Width = Math.Max(piece.StartSize.Width, piece.EndSize.Width); Height = Math.Max(piece.StartSize.Height, piece.EndSize.Height);
            IsHitTestVisible = false; Opacity = MotionMover.Unseen;
            Canvas.SetLeft(this, piece.Start.X - Width / 2); Canvas.SetTop(this, piece.Start.Y - Height / 2);
        }
        public override void Render(DrawingContext context) => context.DrawImage(_picture, new Rect(_picture.Size), new Rect(Bounds.Size));
        public void Start(double total)
        {
            if (ElementComposition.GetElementVisual(this) is not { } visual) return;
            var p = _piece; double time = p.Until - p.From; var linear = MotionMover.Linear;
            visual.CenterPoint = new Vector3D(Width / 2, Height / 2, 0);
            visual.RotationAngle = (float)(p.Angle * Math.PI / 180);
            Vector3D Scale(Size size) => new(size.Width / Width, size.Height / Height, 1);
            MotionMover.Vectors(visual, "Translation", total, [(p.From, default, linear), (p.Until, new Vector3D(p.End.X - p.Start.X, p.End.Y - p.Start.Y, 0), p.Easing)]);
            MotionMover.Vectors(visual, "Scale", total, [(p.From, Scale(p.StartSize), linear), (p.Until, Scale(p.EndSize), p.Easing)]);
            MotionMover.Scalars(visual, "Opacity", total, [(0, 0, linear), (p.From, 0, linear), (p.From + time * EffectPiece.Appears, p.Strength, linear),
                (p.From + time * EffectPiece.Fades, p.Strength, linear), (p.Until, 0, linear), (total, 0, linear)]);
        }
    }

    // ----- One visual that paints them all -----

    private sealed class Painter(ImmutableArray<EffectPiece> pieces, double total) : CompositionCustomVisualHandler
    {
        public static readonly object Begin = new();
        private readonly ImmutableArray<RenderTargetBitmap> _pictures = [.. pieces.Select(p => Picture(p.Shape, p.Color))];
        private TimeSpan _began;
        private bool _playing, _rehearsed;

        public override void OnMessage(object message)
        {
            if (message != Begin) return;
            _began = CompositionNow; _playing = true;
            Invalidate(); RegisterForNextAnimationFrameUpdate();
        }
        public override void OnAnimationFrameUpdate()
        {
            if (!_playing) return;
            // Once more after the last frame, to clear it.
            if ((CompositionNow - _began).TotalMilliseconds > total) _playing = false; else RegisterForNextAnimationFrameUpdate();
            Invalidate();
        }
        public override void OnRender(ImmediateDrawingContext context)
        {
            if (!_rehearsed)
            {
                _rehearsed = true;
                using (context.PushOpacity(MotionMover.Unseen, new Rect(0, 0, 8, 8)))
                    foreach (var picture in _pictures.Distinct()) context.DrawBitmap(picture, new Rect(0, 0, 8, 8));
            }
            if (!_playing) return;
            double now = (CompositionNow - _began).TotalMilliseconds;
            for (int i = 0; i < pieces.Length; i++)
            {
                var p = pieces[i]; double at = (now - p.From) / (p.Until - p.From);
                if (at is <= 0 or >= 1) continue;
                double opacity = p.Strength * Math.Min(1, Math.Min(at / EffectPiece.Appears, (1 - at) / (1 - EffectPiece.Fades))), way = p.Easing.Ease(at);
                double width = p.StartSize.Width + (p.EndSize.Width - p.StartSize.Width) * way, height = p.StartSize.Height + (p.EndSize.Height - p.StartSize.Height) * way;
                var centre = p.Start + (p.End - p.Start) * way; var bounds = new Rect(-width / 2, -height / 2, width, height);
                using (context.PushPreTransform(Matrix.CreateRotation(p.Angle * Math.PI / 180) * Matrix.CreateTranslation(centre.X, centre.Y)))
                using (context.PushOpacity(opacity, bounds))
                    context.DrawBitmap(_pictures[i], bounds);
            }
        }
    }
}
