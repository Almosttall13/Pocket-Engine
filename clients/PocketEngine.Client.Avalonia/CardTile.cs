using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public sealed class CardTile : Border
{
    private Point? _pressed;
    private int? _pointer;
    private readonly TextBlock _cue;
    private IDisposable? _holdTimer, _hoverTimer;
    private bool _held, _preview;
    private (bool Offered, bool Selected, bool Target)? _availability;
    public Func<bool>? CanDrag { get; set; }
    public bool PreferHorizontalScroll { get; set; }
    public event Action<CardTile, PointerEventArgs>? DragRequested;
    public event Action<CardTile, bool, bool>? PreviewRequested;
    public CardPresentation Card { get; }
    /// <summary>The card face drawn by the shared renderer.</summary>
    public CardFace Face { get; }
    public LeasedArtwork Artwork { get; }
    public CardTile(CardPresentation card, bool mini, double textScale, ArtworkCache cache,
        ArtworkSource? art, Func<bool> authorized, Action<CardPresentation> inspect, bool spanish = false)
    {
        Card = card;
        SceneTextBlock.SetTier(this, mini ? "mini" : "board");
        Name = "card_" + card.InstanceId.Replace('-', '_');
        // The face is drawn by the shared renderer from card-templates.json; the tile adds only input and the availability ring.
        Face = new CardFace(card, mini ? "mini" : "board", spanish, textScale, cache, art, authorized, mini ? ArtworkPriority.Hand : ArtworkPriority.Board);
        Artwork = Face.Artwork!;
        Background = Brushes.Transparent; BorderBrush = Brushes.Transparent;
        BorderThickness = new Thickness(0); CornerRadius = new CornerRadius(7); Padding = new Thickness(0);
        var grid = new Grid();
        grid.Children.Add(Face);
        _cue = SceneText.Prose("", 14); _cue.HorizontalAlignment = HorizontalAlignment.Left; _cue.VerticalAlignment = VerticalAlignment.Top;
        _cue.Margin = new Thickness(3, 0, 0, 0);
        grid.Children.Add(_cue);
        Child = grid;
        ToolTip.SetTip(this, card.Face?.Name ?? card.Name);
        void ClosePreview() { _holdTimer?.Dispose(); _hoverTimer?.Dispose(); if (_preview) PreviewRequested?.Invoke(this, false, false); _preview = false; }
        PointerEntered += (_, e) =>
        {
            if (e.Pointer.Type != PointerType.Mouse) return;
            _hoverTimer?.Dispose(); _hoverTimer = DispatcherTimer.RunOnce(() =>
            { if (authorized() && !_pressed.HasValue) { _preview = true; PreviewRequested?.Invoke(this, true, false); } }, TimeSpan.FromMilliseconds(300));
        };
        PointerExited += (_, _) => ClosePreview();
        PointerPressed += (_, e) =>
        {
            ClosePreview(); _pressed = e.GetPosition(this); _pointer = e.Pointer.Id; _held = false;
            if (e.Pointer.Type != PointerType.Mouse)
                _holdTimer = DispatcherTimer.RunOnce(() =>
                { if (_pressed.HasValue && authorized()) { _held = true; _preview = true; PreviewRequested?.Invoke(this, true, true); } }, TimeSpan.FromMilliseconds(300));
        };
        PointerMoved += (_, e) =>
        {
            if (_pressed is not { } start || _held) return;
            var position = e.GetPosition(this);
            double threshold = e.Pointer.Type == PointerType.Mouse ? Math.Max(6, Application.Current?.PlatformSettings?.GetTapSize(PointerType.Mouse).Width ?? 6) : 10;
            if (Math.Pow(position.X - start.X, 2) + Math.Pow(position.Y - start.Y, 2) < threshold * threshold) return;
            _pressed = null; ClosePreview();
            if (CanDrag?.Invoke() != true || PreferHorizontalScroll && Math.Abs(position.X - start.X) > Math.Abs(position.Y - start.Y)) return;
            DragRequested?.Invoke(this, e); e.Handled = true;
        };
        PointerCaptureLost += (_, _) => { _pressed = null; _pointer = null; ClosePreview(); };
        DetachedFromVisualTree += (_, _) => { _pressed = null; _pointer = null; ClosePreview(); };
        PointerReleased += (_, e) =>
        {
            var start = _pressed; _pressed = null;
            ClosePreview();
            if (_held) e.Handled = true;
            var position = e.GetPosition(this);
            if (!_held && start.HasValue && _pointer == e.Pointer.Id && Math.Pow(position.X - start.Value.X, 2) + Math.Pow(position.Y - start.Value.Y, 2) < 100
                && new Rect(Bounds.Size).Contains(e.GetPosition(this))
                && (e.Pointer.Type != PointerType.Mouse || e.InitialPressMouseButton == MouseButton.Left) && authorized())
            { Focus(); inspect(card); e.Handled = true; }
            _pointer = null;
        };
        KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space && authorized()) { inspect(card); e.Handled = true; } };
        Focusable = true;
    }

    public void SetAvailability(bool offered, bool selected, bool target)
    {
        var state = (offered, selected, target);
        if (_availability == state) return;
        _availability = state;
        BorderBrush = offered || selected || target ? ClientTheme.Brush("offer") : Brushes.Transparent;
        BorderThickness = new Thickness(target || selected ? 3 : offered ? 2 : 0);
        _cue.Text = target ? "◎" : selected ? "●" : offered ? "•" : "";
    }

    public static Control Marker(string label, int count, double scale) => new Border
    {
        Background = Brush.Parse("#FAF8EF"), BorderBrush = Brush.Parse("#304C42"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
        Padding = new Thickness(2, 0), Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2,
            Children = { SceneText.Prose(label, 10 * scale), SceneText.Number(count.ToString(System.Globalization.CultureInfo.InvariantCulture), 10 * scale) } },
    };

    public static Control BoardCard(CardPresentation card, double scale, ArtworkCache cache, ArtworkSource? art, Func<bool> authorized, Action<CardPresentation> inspect,
        bool spanish = false)
    {
        var host = new Grid();
        var tile = new CardTile(card, false, scale, cache, art, authorized, inspect, spanish); host.Children.Add(tile);
        int tools = card.Face?.Tools.Length ?? card.AttachedTools.Length;
        if (tools > 0)
        {
            var tabs = new StackPanel { Width = 18, Spacing = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-18, 4, 0, 0) };
            for (int i = 0; i < Math.Min(tools, 2); i++)
            {
                var tab = new Border { Background = Brush.Parse("#E3C85A"), BorderBrush = Brush.Parse("#594F29"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
                    Child = tools > 2 ? SceneText.Number("+" + tools, 10 * scale) : SceneText.Prose("T", 10 * scale) };
                tab.PointerReleased += (_, e) => { if (authorized()) { inspect(card); e.Handled = true; } };
                tabs.Children.Add(tab); if (tools > 2) break;
            }
            host.Children.Add(tabs); ToolTip.SetTip(host, string.Join("\n", card.Face?.Tools.Select(t => t.Name) ?? card.AttachedTools));
        }
        return host;
    }
}
