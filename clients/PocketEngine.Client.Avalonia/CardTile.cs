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
    public LeasedArtwork Artwork { get; }
    public CardTile(CardPresentation card, bool mini, double textScale, ArtworkCache cache,
        ArtworkSource? art, Func<bool> authorized, Action<CardPresentation> inspect)
    {
        Card = card;
        SceneTextBlock.SetTier(this, mini ? "mini" : "board");
        Name = "card_" + card.InstanceId.Replace('-', '_');
        Background = Brush.Parse(FrameColor(card)); BorderBrush = Brush.Parse("#57736B");
        BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(7); Padding = new Thickness(4);
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 3 };
        var name = SceneText.Name(card.Face?.Name ?? card.Name, 11 * textScale);
        header.Children.Add(name);
        int? hp = card.MaxHp ?? card.Face?.PrintedHp;
        if (!mini && hp.HasValue)
        {
            var value = SceneText.Number(Math.Max(0, hp.Value - card.Damage).ToString(System.Globalization.CultureInfo.InvariantCulture), 12 * textScale);
            Grid.SetColumn(value, 1); header.Children.Add(value);
        }
        grid.Children.Add(header);
        _cue = SceneText.Prose("", 14); _cue.HorizontalAlignment = HorizontalAlignment.Left; _cue.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRow(_cue, 1); grid.Children.Add(_cue);
        Artwork = new LeasedArtwork(cache, art, authorized, priority: mini ? ArtworkPriority.Hand : ArtworkPriority.Board) { Margin = new Thickness(0, 3, 0, 2) };
        Grid.SetRow(Artwork, 1); grid.Children.Add(Artwork);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        if (mini) footer.Children.Add(SceneText.Prose(card.Face?.Stage ?? "", 10 * textScale));
        else
        {
            foreach (var group in card.AttachedEnergy.GroupBy(e => e))
            {
                footer.Children.Add(SemanticIcons.Energy(group.Key, 12 * textScale, cache, authorized));
                footer.Children.Add(SceneText.Number(group.Count().ToString(System.Globalization.CultureInfo.InvariantCulture), 10 * textScale));
            }
            if (card.Damage > 0) footer.Children.Add(SceneText.Number("−" + card.Damage, 10 * textScale));
        }
        if (footer.Children.Count > 0) { Grid.SetRow(footer, 2); grid.Children.Add(footer); }
        if (!mini)
        {
            var markers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            foreach (var condition in card.StatusConditions) markers.Children.Add(SemanticIcons.Condition(condition, 14 * textScale, cache, authorized));
            if (!card.StandingEffects.IsEmpty) markers.Children.Add(Marker("◆", card.StandingEffects.Length, textScale));
            if (markers.Children.Count > 0) { Grid.SetRow(markers, 1); grid.Children.Add(markers); }
            if (card.Face?.EvolutionStackCount is > 0)
            {
                var stack = Marker("▱", card.Face.EvolutionStackCount, textScale); stack.HorizontalAlignment = HorizontalAlignment.Right; stack.VerticalAlignment = VerticalAlignment.Bottom;
                Grid.SetRow(stack, 1); grid.Children.Add(stack);
            }
        }
        grid.Children.Remove(_cue); grid.Children.Add(_cue);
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
        BorderBrush = Brush.Parse(offered || selected || target ? "#237BDD" : "#57736B");
        BorderThickness = new Thickness(target || selected ? 3 : offered ? 2 : 1);
        _cue.Text = target ? "◎" : selected ? "●" : offered ? "•" : "";
    }

    public static Control Marker(string label, int count, double scale) => new Border
    {
        Background = Brush.Parse("#FAF8EF"), BorderBrush = Brush.Parse("#304C42"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
        Padding = new Thickness(2, 0), Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2,
            Children = { SceneText.Prose(label, 10 * scale), SceneText.Number(count.ToString(System.Globalization.CultureInfo.InvariantCulture), 10 * scale) } },
    };

    public static Control BoardCard(CardPresentation card, double scale, ArtworkCache cache, ArtworkSource? art, Func<bool> authorized, Action<CardPresentation> inspect)
    {
        var host = new Grid();
        var tile = new CardTile(card, false, scale, cache, art, authorized, inspect); host.Children.Add(tile);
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

    internal static string FrameColor(CardPresentation card) => (card.Face is { Types.Length: > 0 } face ? face.Types[0] : (EnergyType?)null) switch
    {
        EnergyType.Grass => "#DDEACD", EnergyType.Water => "#D7EAF3", EnergyType.Fire => "#F3DDCC",
        EnergyType.Lightning => "#F4EDC4", EnergyType.Psychic => "#E9DAEB", EnergyType.Darkness => "#D8E1E1",
        EnergyType.Fighting => "#EADBCB", EnergyType.Metal => "#DCE5E2", _ => "#EFEBDF",
    };
}
