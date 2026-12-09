using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Automation;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public sealed record StagePlacement(string Id, Rect Bounds, bool Opponent);
public sealed record DropTarget(string? CardId, bool EmptyBench, Rect Bounds);

/// <summary>
/// One player-half layout mirrored about stage center. Text stays upright. Where each zone sits comes from <see cref="TableLayout"/>
/// data, and how many Bench slots there are, the points target and which zones exist come from the ruleset's <see cref="TableShape"/>.
/// </summary>
public sealed class BattlefieldStage : Panel
{
    private readonly List<(Control Control, Func<TableForm, ZoneRect?> Rect, bool Opponent, string Id)> _items = [];
    private readonly Dictionary<string, (string? Card, bool Empty)> _targets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EmptyZone> _emptySlots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _emptyEligibility = new(StringComparer.Ordinal);
    private readonly TableLayout _layout;
    private readonly int _benchCapacity;
    private TableForm? _form;
    public ImmutableArray<StagePlacement> LayoutSnapshot { get; private set; } = [];
    public ImmutableArray<DropTarget> TargetSnapshot { get; private set; } = [];
    public int EligibleEmptyTargetCount { get; private set; }
    /// <summary>The layout form used at the last arrange.</summary>
    public TableForm Form => _form ?? _layout.Forms[0];
    public Button EndTurnButton { get; }
    /// <summary>The player's Energy Zone, which is the attach source: tap it, then tap the recipient. Null when the stage is read-only.</summary>
    public Button? EnergyButton { get; private set; }
    /// <summary>The round menu button on the board, which opens the menu sheet.</summary>
    public Button? MenuButton { get; }
    private readonly List<(Control Grid, Control Strip, Func<TableForm, bool> IsStrip)> _energyStyles = [];
    public BattlefieldStage(BattlefieldPresentation model, bool spanish, double textScale, ArtworkCache cache,
        IReadOnlyDictionary<string, ArtworkSource> art, Func<bool> authorized, Action<CardPresentation> inspect,
        Action? endTurn = null, Action? energyTarget = null, Action? emptyTarget = null, bool start = false, TableLayout? layout = null, Action? menu = null)
    {
        Background = ClientTheme.Brush("table");
        _layout = layout ?? TableLayout.Default;
        var table = model.Table;
        // The ruleset's Bench size decides the geometry for both halves, even while an opening Bench is still hidden.
        _benchCapacity = Math.Max(table?.BenchCapacity ?? 0, Math.Max(model.Player.Bench.Length, model.Opponent.Bench.Length));
        bool Crowded(TableForm form) => form.IsCrowded(_benchCapacity);
        ZoneRect Zone(TableForm form, string id) => form.Zone(id, Crowded(form));
        void Add(Control control, Func<TableForm, ZoneRect?> rect, bool opponent, string id)
        {
            Children.Add(control); _items.Add((control, rect, opponent, id));
        }
        void AddZone(Control control, string zone, bool opponent, string id) => Add(control, form => Zone(form, zone), opponent, id);
        int? pointsToWin = model.PointsToWin ?? table?.PointsToWin;
        bool energyPreview = table?.EnergyPreview ?? true;
        void Board(PlayerBoardPresentation board, bool opponent)
        {
            Control Slot(PokemonSlotPresentation slot, bool bench)
            {
                if (slot.Pokemon is { } card)
                    return CardTile.BoardCard(card, textScale, cache, art.GetValueOrDefault(card.ArtworkKey), authorized, inspect, spanish);
                var empty = new EmptyZone(bench ? SceneText.T(spanish, "bench") : SceneText.T(spanish, "active"), textScale);
                if (bench && !opponent) empty.PointerReleased += (_, e) => { if (authorized()) { emptyTarget?.Invoke(); e.Handled = true; } };
                return empty;
            }
            AddZone(Slot(board.Active, false), "active", opponent, board.PlayerId + ":active");
            if (board.Active.Pokemon is { } active) _targets[board.PlayerId + ":active"] = (active.InstanceId, false);
            for (int i = 0; i < board.Bench.Length; i++)
            {
                int index = i;
                string id = board.PlayerId + ":bench:" + i;
                var slot = Slot(board.Bench[i], true);
                Add(slot, form => form.BenchSlots(_benchCapacity)[index], opponent, id);
                if (board.Bench[i].Pokemon is { } benched) _targets[id] = (benched.InstanceId, false);
                else if (!opponent) { _targets[id] = (null, true); _emptySlots[id] = (EmptyZone)slot; }
            }
            AddZone(Pile(SceneText.T(spanish, "deck"), board.DeckCount, "deck", textScale), "deck", opponent, board.PlayerId + ":deck");
            AddZone(Pile(SceneText.T(spanish, "discard-short"), board.Discard.Length, "discard", textScale), "discard", opponent, board.PlayerId + ":discard");
            // The Energy Zone draws as a stacked pair or a one-line strip, as the layout's zone style says; only the chosen one shows.
            // Each Energy is a disc in its type's colour from energy-types.json: a large one for this turn, a small one for the next.
            var energy = EnergyZone(board.EnergyZone.Next, energyPreview ? board.EnergyZone.Preview : null, energyPreview, false, spanish, textScale);
            var strip = EnergyZone(board.EnergyZone.Next, energyPreview ? board.EnergyZone.Preview : null, energyPreview, true, spanish, textScale);
            _energyStyles.Add((energy, strip, form => Zone(form, "energy").Style == "strip"));
            Control zone = new Panel { Children = { energy, strip } };
            if (!opponent && energyTarget != null)
            {
                // The player's own Energy Zone is the attach source, as in the real game; there is no separate Energy button.
                var source = ClientTheme.Tool(new Button { Classes = { "energy-source" }, Content = zone, Padding = new Thickness(2), MinHeight = 0,
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center });
                AutomationProperties.SetName(source, SceneText.T(spanish, "energy"));
                source.Click += (_, _) => { if (authorized()) energyTarget(); };
                EnergyButton = source; zone = source;
            }
            AddZone(zone, "energy", opponent, board.PlayerId + ":energy");
            var points = Points(opponent ? SceneText.T(spanish, "opponent") : SceneText.T(spanish, "you"), board.Points, pointsToWin, textScale);
            if (!board.StandingEffects.IsEmpty) points.Children.Add(CardTile.Marker("◆", board.StandingEffects.Length, textScale));
            AddZone(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = points },
                "points", opponent, board.PlayerId + ":points");
        }
        Board(model.Player, false); Board(model.Opponent, true);
        // The opponent's hand: fanned card backs (at most five drawn) and the exact count.
        var backs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < Math.Min(5, model.Opponent.HandCount); i++)
        {
            var back = CardFace.Back(textScale); back.Width = 14; back.Height = 20; back.Margin = new Thickness(i == 0 ? 0 : -4, 0, 0, 0);
            backs.Children.Add(back);
        }
        var hand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        hand.Children.Add(backs);
        var handCount = SceneText.Number(model.Opponent.HandCount.ToString(System.Globalization.CultureInfo.InvariantCulture), 12 * textScale);
        handCount.VerticalAlignment = VerticalAlignment.Center; hand.Children.Add(handCount);
        AddZone(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = hand }, "opponentHand", false, "opponent-hand-count");
        var end = EndTurnButton = ClientTheme.Primary(new Button { Content = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                Child = ButtonLabel(start ? SceneText.T(spanish, "start") : SceneText.T(spanish, "end-turn"), 12 * textScale) },
            IsEnabled = endTurn != null, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, MinHeight = 40, Padding = new Thickness(4, 0) });
        end.Click += (_, _) => { if (authorized()) endTurn?.Invoke(); };
        AddZone(end, "endTurn", false, "end-turn");
        if (menu != null)
        {
            // The menu is a round button on the board (bottom-left); it opens the sheet that holds Settings and the Battle Log.
            MenuButton = ClientTheme.Menu(new Button { Content = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                    Child = new TextBlock { Text = "≡", FontFamily = ClientFonts.Names, FontWeight = ClientFonts.NamesWeight, FontSize = 20 * textScale, Foreground = ClientTheme.Brush("menuInk") } },
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, MinHeight = 0, Padding = new Thickness(6),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center });
            AutomationProperties.SetName(MenuButton, SceneText.T(spanish, "menu"));
            MenuButton.Click += (_, _) => menu();
            AddZone(MenuButton, "menu", false, "menu");
        }
        // The Stadium zone on each half: the Stadium in play draws there as a Board-tier card on its owner's side; a half with none shows
        // the dashed empty zone. A ruleset without Stadiums draws neither.
        if (table?.HasStadium != false || model.Stadium != null)
            foreach (bool opponent in new[] { false, true })
            {
                var stadium = model.Stadium is { } inPlay && (inPlay.OwnerId != model.ViewerId) == opponent ? inPlay : null;
                Control content = stadium != null
                    ? new CardTile(stadium.Card, false, textScale, cache, art.GetValueOrDefault(stadium.Card.ArtworkKey), authorized, inspect, spanish)
                    : new EmptyZone(SceneText.T(spanish, "stadium"), textScale);
                AddZone(content, "stadium", opponent, stadium != null ? "stadium" : (opponent ? "opponent-" : "") + "stadium-empty");
            }
    }

    public void UpdateTargetCues(Func<string?, bool, bool> eligible)
    {
        EligibleEmptyTargetCount = 0;
        foreach (var (id, border) in _emptySlots)
        {
            bool target = eligible(_targets[id].Card, true);
            if (target) EligibleEmptyTargetCount++;
            if (_emptyEligibility.TryGetValue(id, out bool previous) && previous == target) continue;
            _emptyEligibility[id] = target;
            border.SetTarget(target);
        }
    }
    public ImmutableArray<DropTarget> HitTargets(Point point, Func<DropTarget, bool>? eligible = null)
    {
        if (!new Rect(Bounds.Size).Contains(point)) return [];
        var candidates = TargetSnapshot.Where(t => eligible?.Invoke(t) != false).ToArray();
        var exact = candidates.Where(t => t.Bounds.Contains(point)).ToImmutableArray();
        return exact.Length > 0 ? exact : candidates.Where(t => t.Bounds.Inflate(24).Intersect(new Rect(Bounds.Size)).Contains(point)).ToImmutableArray();
    }

    /// <summary>
    /// An empty slot or zone: a dashed outline with its name. When it is an eligible target it shows the same glow ring as a card.
    /// </summary>
    public sealed class EmptyZone : Panel
    {
        private readonly Rectangle _outline;
        private readonly Border _ring;
        public TextBlock Label { get; }
        /// <summary>True while the zone shows its target ring.</summary>
        public bool IsTarget => _ring.IsVisible;
        public EmptyZone(string label, double textScale)
        {
            Background = Brushes.Transparent;
            _outline = new Rectangle { Stroke = ClientTheme.Brush("slotLine"), StrokeThickness = 1.5, StrokeDashArray = [4, 3], RadiusX = 6, RadiusY = 6, IsHitTestVisible = false };
            Children.Add(_outline);
            _ring = new Border { IsHitTestVisible = false, IsVisible = false, BorderBrush = new SolidColorBrush(CardTemplates.Default.Color("ring")), CornerRadius = new CornerRadius(7) };
            Children.Add(_ring);
            Label = new TextBlock { Text = label, FontFamily = ClientFonts.Prose, FontWeight = ClientFonts.ProseWeight, FontSize = 10 * textScale, Foreground = ClientTheme.Brush("muted"),
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2) };
            Children.Add(Label);
        }
        public void SetTarget(bool target)
        {
            CardTile.ApplyRing(_ring, null, false, target);
            _outline.IsVisible = !target;
        }
    }

    /// <summary>A face-down pile: its name and count, scaled down to fit narrow zones and large text.</summary>
    private static Control Pile(string title, int count, string role, double scale) => new Border
    {
        Background = ClientTheme.Brush(role), CornerRadius = new CornerRadius(6), Padding = new Thickness(3),
        BorderBrush = ClientTheme.Brush("cardBackEdge"), BorderThickness = new Thickness(1),
        Child = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Children = { new TextBlock { Text = title, Foreground = ClientTheme.Brush("pileInk"), FontFamily = ClientFonts.Prose, FontWeight = ClientFonts.ProseWeight, FontSize = 10 * scale, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture), Foreground = ClientTheme.Brush("pileInk"), FontFamily = ClientFonts.Numbers,
                        FontWeight = ClientFonts.NumbersWeight, FontSize = 16 * scale, HorizontalAlignment = HorizontalAlignment.Center } } } },
    };

    private static TextBlock ButtonLabel(string text, double size)
    {
        var label = SceneText.Name(text, size);
        label.TextAlignment = TextAlignment.Center; label.VerticalAlignment = VerticalAlignment.Center;
        label.TextWrapping = TextWrapping.Wrap; label.TextTrimming = TextTrimming.None;
        return label;
    }

    /// <summary>One Energy disc, or an empty grey one when there is no Energy (the first player's first turn).</summary>
    private static Control EnergyDisc(EnergyType? type, double size, bool spanish)
    {
        if (type is { } value)
        {
            var disc = SemanticIcons.Energy(value, size);
            ToolTip.SetTip(disc, SceneText.Energy(value, spanish));
            return disc;
        }
        var none = new Ellipse { Width = size, Height = size, Fill = ClientTheme.Brush("energyEmpty"), Stroke = ClientTheme.Brush("slotLine"), StrokeThickness = 1 };
        ToolTip.SetTip(none, SceneText.Energy(null, spanish));
        return none;
    }

    /// <summary>
    /// The Energy Zone: this turn's Energy large, next turn's small when the ruleset shows it. Each disc keeps its type's name as
    /// accessible text, so the zone reads the same to a screen reader as the old text form did.
    /// </summary>
    private static Control EnergyZone(EnergyType? now, EnergyType? next, bool preview, bool strip, bool spanish, double scale)
    {
        StackPanel Labelled(string label, EnergyType? type, double size, Orientation orientation)
        {
            var column = new StackPanel { Orientation = orientation, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            var text = SceneText.Prose(label, 9 * scale); text.Foreground = ClientTheme.Brush("muted");
            text.HorizontalAlignment = HorizontalAlignment.Center; text.VerticalAlignment = VerticalAlignment.Center; text.TextWrapping = TextWrapping.NoWrap;
            var disc = EnergyDisc(type, size, spanish); disc.HorizontalAlignment = HorizontalAlignment.Center; disc.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(disc, label + " " + SceneText.Energy(type, spanish));
            if (orientation == Orientation.Vertical) { column.Children.Add(disc); column.Children.Add(text); }
            else { column.Children.Add(text); column.Children.Add(disc); }
            return column;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = strip ? 8 : 6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var orientation = strip ? Orientation.Horizontal : Orientation.Vertical;
        row.Children.Add(Labelled(SceneText.T(spanish, "energy-now-short"), now, (strip ? 18 : 28) * scale, orientation));
        if (preview)
        {
            var later = Labelled(SceneText.T(spanish, "energy-next-short"), next, (strip ? 14 : 18) * scale, orientation);
            if (!strip) later.VerticalAlignment = VerticalAlignment.Bottom;
            row.Children.Add(later);
        }
        return new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = row };
    }

    /// <summary>
    /// Points: one pip per point the ruleset asks for, filled as they are won, then the count as text ("1 / 3"). A ruleset without a
    /// target, or with more than ten, shows the count alone.
    /// </summary>
    private static StackPanel Points(string who, int points, int? target, double scale)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        var name = SceneText.Prose(who, 11 * scale); name.VerticalAlignment = VerticalAlignment.Center; name.TextWrapping = TextWrapping.NoWrap; row.Children.Add(name);
        if (target is > 0 and <= 10)
        {
            var pips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < target; i++)
                pips.Children.Add(new Ellipse { Width = 11 * scale, Height = 11 * scale, StrokeThickness = 1.5,
                    Fill = ClientTheme.Brush(i < points ? "pointWon" : "pointOpen"), Stroke = ClientTheme.Brush("pointLine") });
            row.Children.Add(pips);
        }
        var count = SceneText.Number(points + (target is { } goal ? " / " + goal : ""), 11 * scale);
        count.VerticalAlignment = VerticalAlignment.Center; count.Foreground = ClientTheme.Brush("muted"); row.Children.Add(count);
        return row;
    }

    private TableForm FormFor(Size available) => _layout.FormFor(available.Width / available.Height);
    /// <summary>The stage size for the available space: the form's aspect range, clamped, filling as much as fits.</summary>
    private static Size StageSize(Size available, TableForm form)
    {
        if (!double.IsFinite(available.Width)) return new(360, 360 / form.MaxAspect);
        if (!double.IsFinite(available.Height)) return new(available.Width, available.Width / form.MaxAspect);
        double aspect = Math.Clamp(available.Width / Math.Max(1, available.Height), form.MinAspect, form.MaxAspect);
        double width = Math.Min(available.Width, available.Height * aspect);
        return new(width, width / aspect);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var form = FormFor(availableSize);
        var size = StageSize(availableSize, form);
        foreach (var (grid, strip, isStrip) in _energyStyles) { bool useStrip = isStrip(form); grid.IsVisible = !useStrip; strip.IsVisible = useStrip; }
        foreach (var item in _items)
        {
            if (item.Rect(form) is not { } rect) { item.Control.IsVisible = false; continue; }
            item.Control.IsVisible = true;
            item.Control.Measure(new Size(size.Width * rect.W, size.Width * rect.H));
        }
        return size;
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var form = _form = FormFor(finalSize);
        var size = StageSize(finalSize, form);
        double width = size.Width, height = size.Height;
        double left = (finalSize.Width - width) / 2, top = (finalSize.Height - height) / 2;
        var snapshot = ImmutableArray.CreateBuilder<StagePlacement>();
        foreach (var item in _items)
        {
            if (item.Rect(form) is not { } zone) { item.Control.IsVisible = false; continue; }
            item.Control.IsVisible = true;
            double x = item.Opponent ? 1 - zone.X : zone.X, y = item.Opponent ? 1 - zone.Y : zone.Y;
            var rect = new Rect(left + width * x - width * zone.W / 2, top + height * y - width * zone.H / 2, width * zone.W, width * zone.H);
            item.Control.Arrange(rect); snapshot.Add(new(item.Id, rect, item.Opponent));
        }
        LayoutSnapshot = snapshot.ToImmutable();
        TargetSnapshot = LayoutSnapshot.Where(p => _targets.ContainsKey(p.Id)).Select(p => new DropTarget(_targets[p.Id].Card, _targets[p.Id].Empty, p.Bounds)).ToImmutableArray();
        return finalSize;
    }
}
