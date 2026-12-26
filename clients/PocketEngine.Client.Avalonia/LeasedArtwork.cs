using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PocketEngine.Client.Avalonia;

/// <param name="cover">Fill the whole control, cropping the illustration's centre to the control's shape (a card's art window);
/// otherwise the whole illustration is shown inside the control.</param>
/// <param name="coverAspect">The illustration's expected width/height, used to request enough pixels before it is decoded.</param>
public sealed class LeasedArtwork(ArtworkCache cache, ArtworkSource? source, Func<bool> authorized, Rect? normalizedCrop = null,
    ArtworkPriority priority = ArtworkPriority.Board, bool cover = false, double coverAspect = 616.0 / 384) : Control
{
    private ArtworkLease? _image;
    private CancellationTokenSource? _request;
    private TopLevel? _topLevel;
    /// <summary><see cref="_image"/> is the picture made for another size, shown until the one for this size is there.</summary>
    private bool _standsIn;
    private bool _attached, _inViewport = true, _asking, _travels;
    private int _renewPosted, _renewable;
    private ArtworkAvailability _availability;
    public ArtworkResultKind? LastResult { get; private set; }
    public bool HasArtwork => _image != null && !_standsIn;
    /// <summary>
    /// Nothing more is about to be drawn here: it has its picture, or was told there is none. Before it is laid out it has no size to ask for one at,
    /// and while it asks, or waits for room, <see cref="LastResult"/> is of an earlier time.
    /// </summary>
    public bool IsSettled => source == null || !IsInViewport || Bounds.Width <= 0
        || !_asking && (HasArtwork || LastResult is not (null or ArtworkResultKind.BudgetUnavailable or ArtworkResultKind.QueueFull));
    public bool HasSource => source != null;
    public bool IsInViewport => _attached && _inViewport;
    public event Action? ResultChanged;
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true; _inViewport = true;
        _travels = this.FindAncestorOfType<MotionMover.Frame>() != null;
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel != null) _topLevel.ScalingChanged += ScalingChanged;
        SizeChanged += Resized;
        EffectiveViewportChanged += ViewportChanged;
        cache.CapacityChanged += CapacityChanged;
        _ = RefreshAsync();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        if (_topLevel != null) _topLevel.ScalingChanged -= ScalingChanged;
        SizeChanged -= Resized;
        EffectiveViewportChanged -= ViewportChanged;
        cache.CapacityChanged -= CapacityChanged;
        Retire();
        base.OnDetachedFromVisualTree(e);
    }
    private void Resized(object? sender, SizeChangedEventArgs e) => _ = RefreshAsync();
    private void ScalingChanged(object? sender, EventArgs e) => _ = RefreshAsync();
    private void ViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        // A card on its way is always looked at. Turned about its upright axis, what the screen shows of it cannot be worked out the usual way: while it is nearly edge
        // on it counts as out of sight, and until the next layout after that. Its picture would be let go in the middle of the turn that shows it.
        if (_travels) return;
        bool visible = e.EffectiveViewport.Intersects(new Rect(Bounds.Size));
        if (visible == _inViewport) return;
        _inViewport = visible;
        if (visible) _ = RefreshAsync(); else Retire();
    }
    private void CapacityChanged()
    {
        if (Volatile.Read(ref _renewable) == 0) return;
        if (Interlocked.Exchange(ref _renewPosted, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _renewPosted, 0);
            var availability = cache.Availability;
            if (Volatile.Read(ref _renewable) != 0 && _attached && _inViewport && authorized() &&
                (LastResult == ArtworkResultKind.BudgetUnavailable && availability.Memory > _availability.Memory
                || LastResult == ArtworkResultKind.QueueFull && availability.Queue > _availability.Queue)) _ = RefreshAsync();
        }, DispatcherPriority.Background);
    }
    private async Task RefreshAsync()
    {
        // Capacity notifications must not cancel the renewal they already
        // started. A denied result enables retries again after this request ends.
        Volatile.Write(ref _renewable, 0);
        _request?.Cancel(); _request?.Dispose();
        var request = _request = new CancellationTokenSource();
        if (!_attached || !_inViewport || source == null || Bounds.Width <= 0 || !authorized())
        { _asking = false; _image?.Dispose(); _image = null; _standsIn = false; LastResult = ArtworkResultKind.Missing; Volatile.Write(ref _renewable, 0); ResultChanged?.Invoke(); InvalidateVisual(); return; }
        double scale = _topLevel?.RenderScaling ?? 1;
        double width = cover && Bounds.Height > 0 ? Math.Max(Bounds.Width, Bounds.Height * coverAspect) : Bounds.Width;
        _asking = true;
        if (_image == null && cache.TryHeld(source) is { } held) { _image = held; _standsIn = true; InvalidateVisual(); }
        var result = await cache.RequestAsync(source, width * scale / (normalizedCrop?.Width ?? 1), request.Token, priority);
        // The await returns to Avalonia's UI context. Recheck both request generation and authority.
        if (request.IsCancellationRequested || !ReferenceEquals(_request, request) || !authorized())
        { result.Lease?.Dispose(); if (ReferenceEquals(_request, request)) _asking = false; return; }
        _asking = false;
        var old = _image; _image = result.Lease; _standsIn = false; old?.Dispose();
        LastResult = result.Kind;
        Volatile.Write(ref _renewable, result.Kind is ArtworkResultKind.BudgetUnavailable or ArtworkResultKind.QueueFull ? 1 : 0);
        _availability = result.Availability;
        ResultChanged?.Invoke();
        InvalidateVisual();
        if (result.Kind is ArtworkResultKind.BudgetUnavailable or ArtworkResultKind.QueueFull) CapacityChanged();
    }
    public void Retire()
    {
        _request?.Cancel(); _request?.Dispose(); _request = null;
        _image?.Dispose(); _image = null; _standsIn = false; _asking = false;
        LastResult = null; Volatile.Write(ref _renewable, 0); ResultChanged?.Invoke();
        InvalidateVisual();
    }
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_image == null || !authorized()) return;
        double scale = _topLevel?.RenderScaling ?? 1;
        var src = normalizedCrop is { } crop ? new Rect(crop.X * _image.Content.Width, crop.Y * _image.Content.Height,
            crop.Width * _image.Content.Width, crop.Height * _image.Content.Height) : _image.Content;
        Rect destination;
        if (cover && Bounds.Width > 0 && Bounds.Height > 0)
        {
            destination = new Rect(Bounds.Size);
            src = Centre(src, destination.Size);
        }
        else
        {
            double ratio = Math.Min(Math.Min(Bounds.Width / src.Width, Bounds.Height / src.Height), 1 / scale);
            destination = new Rect((Bounds.Width - src.Width * ratio) / 2,
                (Bounds.Height - src.Height * ratio) / 2, src.Width * ratio, src.Height * ratio);
        }
        context.Custom(new ImageDraw(_image.Retain(), src, destination));
    }

    /// <summary>The middle of <paramref name="picture"/> in the shape of a window, which it then fills.</summary>
    private static Rect Centre(Rect picture, Size window)
    {
        double target = window.Width / window.Height, aspect = picture.Width / picture.Height;
        return aspect > target ? new Rect(picture.X + (picture.Width - picture.Height * target) / 2, picture.Y, picture.Height * target, picture.Height)
            : new Rect(picture.X, picture.Y + (picture.Height - picture.Width / target) / 2, picture.Width, picture.Width / target);
    }

    /// <summary>Draws a picture so that it fills <paramref name="window"/>, for a control that draws its art itself. The drawing holds the picture as long as it is on screen.</summary>
    internal static void Cover(DrawingContext context, ArtworkLease image, Rect window) =>
        context.Custom(new ImageDraw(image.Retain(), Centre(image.Content, window.Size), window));

    private sealed class ImageDraw(ArtworkLease image, Rect sourceRect, Rect destination) : ICustomDrawOperation
    {
        private ArtworkLease? _lease = image;
        public Rect Bounds => destination;
        public bool HitTest(Point p) => destination.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Render(ImmediateDrawingContext context)
        {
            if (_lease is { } lease) context.DrawBitmap(lease.Pixels, sourceRect, destination);
        }
        public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
    }
}
