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
    private readonly Border _ring;
    private readonly global::Avalonia.Controls.Shapes.Ellipse _dot;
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
        ClientPerf.TileCreated();
        SceneTextBlock.SetTier(this, mini ? "mini" : "board");
        Name = "card_" + card.InstanceId.Replace('-', '_');
        // The face is drawn by the shared renderer from card-templates.json; the tile adds only input and the availability ring.
        // A Pokémon in the hand is the printed Full card, scaled down; other hand cards keep the Mini face.
        string tier = mini ? CardFace.HandTier(card) : "board";
        Face = new CardFace(card, tier, spanish, textScale, cache, art, authorized, mini ? ArtworkPriority.Hand : ArtworkPriority.Board);
        Artwork = Face.Artwork!;
        Background = Brushes.Transparent; BorderBrush = Brushes.Transparent;
        BorderThickness = new Thickness(0); CornerRadius = new CornerRadius(7); Padding = new Thickness(0);
        var grid = new Grid();
        grid.Children.Add(Face);
        // The ring sits just outside the face and follows its corner radius; the dot marks an offered card's top-left corner.
        var templates = CardTemplates.Default;
        var face = templates.Tier(tier);
        _ring = new Border { IsHitTestVisible = false, IsVisible = false, BorderBrush = new SolidColorBrush(templates.Color("ring")), Name = "availability_ring" };
        _ring.SizeChanged += (_, e) =>
        {
            double radius = face.Radius / face.Size.Width * Math.Max(0, e.NewSize.Width - _ring.BorderThickness.Left * 2) + _ring.BorderThickness.Left;
            _ring.CornerRadius = new CornerRadius(radius);
        };
        grid.Children.Add(_ring);
        double dot = templates.Ring.Dot;
        _dot = new global::Avalonia.Controls.Shapes.Ellipse { Width = dot, Height = dot, Fill = new SolidColorBrush(templates.Color("ring")), Stroke = Brushes.White, StrokeThickness = 1.5,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-dot / 2, -dot / 2, 0, 0),
            IsHitTestVisible = false, IsVisible = false, Name = "offer_dot" };
        grid.Children.Add(_dot);
        Child = grid;
        // No tooltip: hovering opens the Full preview, which names the card.
        global::Avalonia.Automation.AutomationProperties.SetName(this, card.Face?.Name ?? card.Name);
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
            ClosePreview(); _pressed = e.GetPosition(TopLevel.GetTopLevel(this)); _pointer = e.Pointer.Id; _held = false;
            if (e.Pointer.Type != PointerType.Mouse)
                _holdTimer = DispatcherTimer.RunOnce(() =>
                { if (_pressed.HasValue && authorized()) { _held = true; _preview = true; PreviewRequested?.Invoke(this, true, true); } }, TimeSpan.FromMilliseconds(300));
        };
        PointerMoved += (_, e) =>
        {
            if (_pressed is not { } start || _held) return;
            // Movement is measured in window coordinates: a hand card rises under the mouse, so its own coordinates can shift.
            var position = e.GetPosition(TopLevel.GetTopLevel(this));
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
            var position = e.GetPosition(TopLevel.GetTopLevel(this));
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
        ApplyRing(_ring, _dot, offered, selected || target);
    }

    /// <summary>True while the availability ring shows (an offer, the selection or an eligible target).</summary>
    public bool RingVisible => _ring.IsVisible;

    /// <summary>
    /// The availability ring: one glow colour; offered cards get the ring and a corner dot, the selected card and eligible targets a
    /// stronger ring. Widths, glow and colours come from card-templates.json, so one change restyles every tier.
    /// </summary>
    internal static void ApplyRing(Border ring, Control? dot, bool offered, bool strong)
    {
        var templates = CardTemplates.Default;
        var style = templates.Ring;
        bool on = offered || strong;
        ring.IsVisible = on;
        if (dot != null) dot.IsVisible = offered;
        if (!on) return;
        double width = strong ? style.StrongWidth : style.Width;
        ring.BorderThickness = new Thickness(width);
        ring.Margin = new Thickness(-width);
        ring.BoxShadow = new BoxShadows(new BoxShadow { Blur = strong ? style.StrongGlow : style.Glow, Spread = strong ? 2 : 1, Color = templates.Color("ringGlow") });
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
            // Tool tabs hang outside the card's left edge (about 10 dp at 1x text) on the screen's left for both players.
            double tabWidth = 14 * scale;
            var tabs = new StackPanel { Width = tabWidth, Spacing = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4 - tabWidth, 4, 0, 0),
                Name = "tool_tabs" };
            for (int i = 0; i < Math.Min(tools, 2); i++)
            {
                var tab = new Border { Background = Brush.Parse("#E3C85A"), BorderBrush = Brush.Parse("#594F29"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
                    Child = tools > 2 ? SceneText.Number("+" + tools, 10 * scale) : SceneText.Prose("T", 10 * scale) };
                if (tab.Child is TextBlock label) { label.HorizontalAlignment = HorizontalAlignment.Center; label.TextAlignment = TextAlignment.Center; }
                tab.PointerReleased += (_, e) => { if (authorized()) { inspect(card); e.Handled = true; } };
                tabs.Children.Add(tab); if (tools > 2) break;
            }
            host.Children.Add(tabs); ToolTip.SetTip(host, string.Join("\n", card.Face?.Tools.Select(t => t.Name) ?? card.AttachedTools));
        }
        return host;
    }
}
