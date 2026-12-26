using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The small simple card of a long list: its type's colour, the name, the type's symbol and the art, laid out as card-templates.json's "mini" card.
/// It is one control that draws all of it, and it is used again for the next card that scrolls into view, because on a phone the "mini"
/// <see cref="CardFace"/>, made of some twenty controls, costs several frames for each row.
/// </summary>
internal sealed class CardThumb : Control
{
    /// <summary>The smallest a name is drawn. One that is still too long then takes two lines, or three.</summary>
    private const double MinName = 9;
    /// <summary>The room beside a name in its pill, for the pill's height.</summary>
    private const double OneLineSide = .2, MoreLinesSide = .1;
    private static readonly Typeface Names = new(ClientFonts.Names, FontStyle.Normal, ClientFonts.NamesWeight);
    private static readonly IPen DiscEdge = new Pen(Brush.Parse("#5E655F").ToImmutable(), 1).ToImmutable();
    private static readonly IBrush DarkSymbol = Brush.Parse("#222826").ToImmutable();
    private static readonly Dictionary<(Color, Color, Color), (IBrush Frame, IBrush Well)> Frames = [];
    private readonly ArtworkCache _cache;
    private readonly Func<string, ArtworkSource?> _art;
    private readonly double _textScale;
    private readonly CardTemplates _templates = CardTemplates.Default;
    private readonly IPen _outline;
    private readonly IBrush _pill, _ink;
    private CardPresentation? _card;
    private string _kind = "";
    private (IBrush Frame, IBrush Well) _frame;
    private ArtworkSource? _source;
    private ArtworkLease? _image;
    private CancellationTokenSource? _request;
    private ArtworkResultKind? _result;
    private bool _standsIn;
    private double _askedWidth;
    private TextLayout? _name;
    private double _nameWidth;
    private TextLayout? _copies;
    /// <summary>Where the minus takes taps, and how large it and the number of copies are drawn.</summary>
    private const double MinusTap = 48, Mark = 28;

    public CardThumb(ArtworkCache cache, Func<string, ArtworkSource?> art, double textScale)
    {
        _cache = cache; _art = art; _textScale = textScale;
        Name = "library_card";
        // The toolkit asks the control under the pointer whether a mouse can hold it as a finger does.
        SetIsHoldWithMouseEnabled(this, true);
        _outline = new Pen(new SolidColorBrush(_templates.Color("outline")).ToImmutable(), 1).ToImmutable();
        _pill = new SolidColorBrush(_templates.Box("pill").Fill).ToImmutable(); _ink = new SolidColorBrush(_templates.Box("pill").Ink).ToImmutable();
    }

    public CardPresentation? Card => _card;
    /// <summary>It shows its art, or was told that there is none.</summary>
    public bool Finished => _source == null || _image != null && !_standsIn || _result is ArtworkResultKind.Missing or ArtworkResultKind.WorkerFailed;
    /// <summary>How many copies a deck has of it. With one or more the card says so and has a minus.</summary>
    public int Copies { get; set { if (field == value) return; field = value; _copies?.Dispose(); _copies = null; InvalidateVisual(); } }
    /// <summary>Whether a tap at this point of the card is for its minus: a finger's width in its lower left corner.</summary>
    public bool OnMinus(Point point) => Copies > 0 && Minus.Contains(point);
    /// <summary>The corner that takes the minus's taps.</summary>
    public Rect Minus => new(0, Bounds.Height - MinusTap, MinusTap, MinusTap);
    /// <summary>The name did not fit, even at its smallest on three lines.</summary>
    public bool NameCut => _name?.TextLines.Any(l => l.HasCollapsed) == true;

    /// <summary>Draws this card from now on, <paramref name="size"/> large.</summary>
    public void Show(CardPresentation card, Size size)
    {
        if (ReferenceEquals(card, _card)) return;
        Release();
        _card = card;
        var face = card.Face;
        _kind = face == null ? "unknown" : face.PrintedHp != null || face.Types.Length > 0 ? "pokemon" : "trainer";
        AutomationProperties.SetName(this, face?.Name ?? card.Name);
        var colors = CardFace.Colors(card, "mini", _templates);
        if (!Frames.TryGetValue(colors, out _frame))
            Frames[colors] = _frame = (new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(colors.Light, 0), new GradientStop(colors.Dark, 1) },
            }.ToImmutable(), new SolidColorBrush(colors.Well).ToImmutable());
        _source = _art(card.ArtworkKey);
        Ask(size);
        InvalidateVisual();
    }

    /// <summary>Lets go of the art and of the card.</summary>
    public void Release()
    {
        _request?.Cancel(); _request?.Dispose(); _request = null;
        _image?.Dispose(); _image = null; _standsIn = false; _result = null; _askedWidth = 0;
        _name?.Dispose(); _name = null;
        _copies?.Dispose(); _copies = null;
        _card = null; _source = null;
    }

    /// <summary>Asks for the art at the size it is drawn in, again after a refusal for want of room or when the size changed.</summary>
    public void Ask(Size size)
    {
        if (_source == null || size.Width <= 0) return;
        var window = Slot("art", size)!.Value;
        double width = Math.Max(window.Width, window.Height * _templates.ArtAspect) * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        bool refused = _request == null && _result is ArtworkResultKind.BudgetUnavailable or ArtworkResultKind.QueueFull;
        if (width == _askedWidth && !refused) return;
        _askedWidth = width;
        _ = AskAsync(_source, width, window.Width / window.Height);
    }

    private async Task AskAsync(ArtworkSource source, double width, double middle)
    {
        _request?.Cancel(); _request?.Dispose();
        var request = _request = new CancellationTokenSource();
        if (_image == null && _cache.TryHeld(source) is { } held) { _image = held; _standsIn = true; }
        var result = await _cache.RequestAsync(source, width, request.Token, ArtworkPriority.Hand, middle);
        if (!ReferenceEquals(_request, request)) { result.Lease?.Dispose(); return; }
        _request = null; request.Dispose();
        _result = result.Kind;
        if (result.Lease != null) { _image?.Dispose(); _image = result.Lease; _standsIn = false; }
        InvalidateVisual();
    }

    private Rect? Slot(string name, Size size)
    {
        foreach (var slot in _templates.Tier("mini").For(_kind))
            if (slot.Name == name) return new Rect(slot.Rect.X * size.Width, slot.Rect.Y * size.Height, slot.Rect.Width * size.Width, slot.Rect.Height * size.Height);
        return null;
    }

    public override void Render(DrawingContext context)
    {
        if (_card is not { } card || Bounds.Width <= 0) return;
        var size = Bounds.Size;
        double unit = size.Width / _templates.Tier("mini").Size.Width, radius = _templates.Tier("mini").Radius * unit;
        context.DrawRectangle(_frame.Frame, _outline, new RoundedRect(new Rect(size).Deflate(.5), radius));
        var window = Slot("art", size)!.Value;
        double corner = _templates.Box("well").Radius * window.Height;
        context.DrawRectangle(_frame.Well, null, new RoundedRect(window, corner));
        if (_image != null)
            using (context.PushClip(new RoundedRect(window, corner))) LeasedArtwork.Cover(context, _image, window);
        var pill = Slot("name", size)!.Value;
        double side = pill.Height * OneLineSide;
        var name = NameIn(pill.Width, pill.Height, unit, card.Face?.Name ?? card.Name);
        // More lines need the room at the pill's ends, so it is squarer and its sides narrower; a third one lies over the art.
        bool more = name.TextLines.Count > 1;
        double corners = pill.Height * (more ? .25 : _templates.Box("pill").Radius);
        if (more) { side = pill.Height * MoreLinesSide; pill = pill.WithHeight(Math.Max(pill.Height, name.Height + 2)); }
        context.DrawRectangle(_pill, null, new RoundedRect(pill, corners));
        name.Draw(context, new Point(pill.X + side, pill.Y + (pill.Height - name.Height) / 2));
        if (card.Face is { Types: [var type, ..] } && Slot("type", size) is { } symbol) Disc(context, type, symbol);
        if (Copies > 0) Marks(context, size);
    }

    /// <summary>The minus in the lower left corner and the number of copies in the lower right one.</summary>
    private void Marks(DrawingContext context, Size size)
    {
        const double inset = 6;
        double y = size.Height - inset - Mark / 2;
        var minus = new Point(inset + Mark / 2, y); var count = new Point(size.Width - inset - Mark / 2, y);
        context.DrawEllipse(ClientTheme.Brush("button"), MarkEdge, minus, Mark / 2, Mark / 2);
        context.DrawRectangle(ClientTheme.Brush("buttonInk"), null, new Rect(minus.X - 6, minus.Y - 1.25, 12, 2.5));
        context.DrawEllipse(ClientTheme.Brush("primary"), MarkEdge, count, Mark / 2, Mark / 2);
        _copies ??= new TextLayout(Copies.ToString(System.Globalization.CultureInfo.InvariantCulture), Numbers, 16, ClientTheme.Brush("primaryInk"));
        _copies.Draw(context, new Point(count.X - _copies.Width / 2, count.Y - _copies.Height / 2));
    }
    private static readonly Typeface Numbers = new(ClientFonts.Numbers, FontStyle.Normal, ClientFonts.NumbersWeight);
    private static readonly IPen MarkEdge = new Pen(Brush.Parse("#5E655F").ToImmutable(), 1).ToImmutable();

    private TextLayout NameIn(double pill, double height, double unit, string text)
    {
        double width = pill - 2 * height * OneLineSide;
        if (_name != null && _nameWidth == width) return _name;
        _name?.Dispose(); _nameWidth = width;
        double size = Math.Max(MinName, Math.Min(_templates.Tier("mini").For(_kind).First(s => s.Name == "name").Size * unit * _textScale, height * .72));
        var name = Line(size);
        // Letters do not shrink evenly, least of all on a screen with large pixels, where a line can be drawn wider than it was measured.
        double fitting = size * width / name.Width * .95;
        if (name.Width > width && fitting >= MinName) { name.Dispose(); name = Line(fitting); }
        if (name.Width > width)
        {
            name.Dispose();
            name = new TextLayout(text, Names, MinName, _ink, textWrapping: TextWrapping.Wrap, textTrimming: TextTrimming.CharacterEllipsis, maxWidth: pill - 2 * height * MoreLinesSide, lineHeight: MinName * 1.2, maxLines: 3);
        }
        return _name = name;
        TextLayout Line(double at) => new(text, Names, at, _ink);
    }

    private static void Disc(DrawingContext context, EnergyType type, Rect slot)
    {
        double d = Math.Min(slot.Width, slot.Height), scale = d / 24 * .62;
        if (!Discs.TryGetValue(type, out var fill))
        {
            var color = Color.Parse(ClientContent.EnergyTypes[type].Fill);
            Discs[type] = fill = (new SolidColorBrush(color).ToImmutable(), SemanticIcons.IsLight(color) ? DarkSymbol : Brushes.White);
        }
        context.DrawEllipse(fill.Disc, DiscEdge, slot.Center, d / 2 - .5, d / 2 - .5);
        using (context.PushTransform(Matrix.CreateTranslation(-12, -12) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(slot.Center.X, slot.Center.Y)))
            context.DrawGeometry(fill.Symbol, null, SemanticIcons.SymbolGeometry(type));
    }
    private static readonly Dictionary<EnergyType, (IBrush Disc, IBrush Symbol)> Discs = [];
}
