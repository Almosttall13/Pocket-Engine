namespace PocketEngine.Client;

/// <summary>Owns scaled bitmaps for cards in one surface and cancels loads when they leave it.</summary>
internal sealed class TileArtwork : IDisposable
{
    private readonly Dictionary<string, OwnedArtwork?> _images = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _pending = new(StringComparer.Ordinal);
    private HashSet<string> _keys = new(StringComparer.Ordinal);
    private ViewScope? _scope;
    public ICardArtwork? Provider { get; set; }

    public void Keep(IEnumerable<string> keys)
    {
        if (_scope != Provider?.Scope)
        {
            _scope = Provider?.Scope;
            foreach (var image in _images.Values) image?.Dispose();
            _images.Clear();
            foreach (var pending in _pending.Values) pending.Cancel();
            _pending.Clear();
        }
        _keys = keys.ToHashSet(StringComparer.Ordinal);
        foreach (string key in _images.Keys.Where(key => !_keys.Contains(key)).ToArray())
        {
            _images[key]?.Dispose();
            _images.Remove(key);
        }
        foreach (string key in _pending.Keys.Where(key => !_keys.Contains(key)).ToArray())
        {
            var request = _pending[key];
            _pending.Remove(key);
            request.Cancel();
        }
    }

    public void Draw(Control owner, Graphics graphics, string key, Rectangle bounds)
    {
        if (bounds.Width < 2 || bounds.Height < 2) return;
        if (_images.TryGetValue(key, out var image) && image != null)
        {
            double scale = Math.Min((double)bounds.Width / image.Width, (double)bounds.Height / image.Height);
            int width = Math.Max(1, (int)(image.Width * scale));
            int height = Math.Max(1, (int)(image.Height * scale));
            graphics.DrawImage(image.Bitmap, bounds.X + (bounds.Width - width) / 2, bounds.Y + (bounds.Height - height) / 2, width, height);
            return;
        }
        graphics.FillRectangle(SystemBrushes.Control, bounds);
        graphics.DrawRectangle(SystemPens.ControlDark, Rectangle.Inflate(bounds, -1, -1));
        if (Provider is { } provider && _keys.Contains(key) && !_images.ContainsKey(key) && !_pending.ContainsKey(key))
            _ = LoadAsync(owner, provider, key);
    }

    private async Task LoadAsync(Control owner, ICardArtwork provider, string key)
    {
        using var request = new CancellationTokenSource();
        _pending.Add(key, request);
        var scope = provider.Scope;
        try
        {
            var image = await provider.LoadAsync(key, new Size(232, 152), request.Token);
            if (request.IsCancellationRequested || owner.IsDisposed || !provider.IsCurrent(scope)) image?.Dispose();
            else
            {
                _images[key] = image;
                owner.Invalidate();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (_pending.GetValueOrDefault(key) == request) _pending.Remove(key);
        }
    }

    public void Dispose() => Keep([]);
}
