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
/// <summary>A place a card or Energy can be dropped: a Pokemon (`CardId`) or one of the player's empty Bench slots (`EmptyBenchNumber`, from 1), and where it is.</summary>
public sealed record DropTarget(string? CardId, int? EmptyBenchNumber, Rect Bounds)
{
    public bool EmptyBench => EmptyBenchNumber != null;
}

/// <summary>
/// One player-half layout mirrored about stage center. Text stays upright. Where each zone sits comes from <see cref="TableLayout"/>
/// data, and how many Bench slots there are, the points target and which zones exist come from the ruleset's <see cref="TableShape"/>.
/// </summary>
public sealed class BattlefieldStage : Panel
{
    private readonly List<(Control Control, Func<TableForm, ZoneRect?> Rect, bool Opponent, string Id)> _items = [];
    private readonly Dictionary<string, (string? Card, int? EmptyBench)> _targets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EmptyZone> _emptySlots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _emptyEligibility = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _cardItems = new(StringComparer.Ordinal); // a Pokemon in play -> the stage item (slot) it is drawn in
    private int _overlays;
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
    /// <summary>The opponent's hand: card backs from the public count.</summary>
    public OpponentHandFan OpponentHand { get; }
    /// <summary>The round menu button on the board, which opens the menu sheet.</summary>
    public Button? MenuButton { get; }
    /// <summary>The marker for effects on the whole player, above the menu; null when no effect lasts on the player.</summary>
    public Button? PlayerEffects { get; private set; }
    public BattlefieldStage(BattlefieldPresentation model, bool spanish, double textScale, ArtworkCache cache,
        IReadOnlyDictionary<string, ArtworkSource> art, Func<bool> authorized,
        Action? endTurn = null, Action? energyTarget = null, bool start = false, TableLayout? layout = null, Action? menu = null,
        Action? effects = null)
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
                // Each empty slot of the player's Bench is its own target: a tap or a drop there plays into that slot (the engine offers one play per empty slot).
                if (slot.Pokemon is { } card)
                    return CardTile.BoardCard(card, textScale, cache, art.GetValueOrDefault(card.ArtworkKey), authorized, spanish);
                var empty = new EmptyZone(bench ? SceneText.T(spanish, "bench") : SceneText.T(spanish, "active"), textScale);
                // The whole rectangle of the player's empty Bench slot takes a tap (the table's input reads its typed target).
                if (bench && !opponent && slot.BenchNumber is int number) InputTargets.Set(empty, new InputTarget(TargetKind.EmptyBench, Number: number));
                return empty;
            }
            if (board.OpeningHidden)
            {
                // A board still placed face down (the opponent's, during setup): a card back for each card placed, the Active first, and
                // "Ready" on the Active once that player has placed. Nothing about the cards is known until both boards are revealed.
                Control Hidden(string name, bool placed, string label, bool ready)
                {
                    if (!placed) return new EmptyZone(label, textScale) { Name = name };
                    var back = new Grid { Name = name, Children = { new Viewbox { Stretch = Stretch.Uniform, Child = CardFace.Back(textScale) } } };
                    if (ready)
                    {
                        var pill = new Border { Name = "opening_ready", Background = ClientTheme.Brush("primary"), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 1),
                            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4), IsHitTestVisible = false,
                            Child = new TextBlock { Text = SceneText.T(spanish, "ready"), FontFamily = ClientFonts.Names, FontWeight = ClientFonts.NamesWeight, FontSize = 11 * textScale,
                                Foreground = ClientTheme.Brush("primaryInk") } };
                        back.Children.Add(pill);
                    }
                    AutomationProperties.SetName(back, label + ": " + SceneText.T(spanish, "face-down"));
                    return back;
                }
                int placed = board.HiddenOpeningCount;
                AddZone(Hidden("opening_hidden_active", placed >= 1, SceneText.T(spanish, "active"), board.SetupReady), "active", opponent, board.PlayerId + ":active");
                for (int i = 0; i < _benchCapacity; i++)
                {
                    int index = i;
                    Add(Hidden("opening_hidden_bench_" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), i < placed - 1, SceneText.T(spanish, "bench"), false),
                        form => form.BenchSlots(_benchCapacity)[index], opponent, board.PlayerId + ":bench:" + i);
                }
            }
            else
            {
                AddZone(Slot(board.Active, false), "active", opponent, board.PlayerId + ":active");
                if (board.Active.Pokemon is { } active) { _targets[board.PlayerId + ":active"] = (active.InstanceId, null); _cardItems[active.InstanceId] = board.PlayerId + ":active"; }
                for (int i = 0; i < board.Bench.Length; i++)
                {
                    int index = i;
                    string id = board.PlayerId + ":bench:" + i;
                    var slot = Slot(board.Bench[i], true);
                    Add(slot, form => form.BenchSlots(_benchCapacity)[index], opponent, id);
                    if (board.Bench[i].Pokemon is { } benched) { _targets[id] = (benched.InstanceId, null); _cardItems[benched.InstanceId] = id; }
                    else if (!opponent) { _targets[id] = (null, board.Bench[i].BenchNumber ?? i + 1); _emptySlots[id] = (EmptyZone)slot; }
                }
            }
            AddZone(Pile(SceneText.T(spanish, "deck"), board.DeckCount, "deck", textScale), "deck", opponent, board.PlayerId + ":deck");
            AddZone(Pile(SceneText.T(spanish, "discard-short"), board.Discard.Length, "discard", textScale), "discard", opponent, board.PlayerId + ":discard");
            // The Energy Zone orb: this turn's Energy as a large disc and, when the ruleset shows it, next turn's as a small one on its
            // lower right, each in its type's colour and symbol from energy-types.json. Once this turn's Energy is attached the large disc
            // is a grey circle until the next turn starts; the small one stays.
            Control zone = EnergyOrb(board.EnergyZone.Next, energyPreview ? board.EnergyZone.Preview : null, energyPreview, spanish);
            if (!opponent && energyTarget != null)
            {
                // The player's own orb is the attach source, as in the real game: tap it and then the recipient, or drag it onto the
                // recipient. There is no separate Energy button.
                var source = ClientTheme.Tool(new Button { Classes = { "energy-source" }, Content = zone, Padding = new Thickness(0), MinHeight = 0,
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch });
                AutomationProperties.SetName(source, SceneText.T(spanish, "energy") + ": " + SceneText.T(spanish, "energy-now-short") + " "
                    + SceneText.Energy(board.EnergyZone.Next, spanish));
                source.Click += (_, _) => { if (authorized()) energyTarget(); };
                // A tap is the button's click; a press that moves is a drag of this turn's Energy, which the table's input starts.
                InputTargets.Set(source, new InputTarget(TargetKind.EnergyOrb));
                EnergyButton = source; zone = source;
            }
            AddZone(zone, "energy", opponent, board.PlayerId + ":energy");
            // The HUD bar: a dark bar flush on the player's bottom-left corner (the opponent's top-right) with the name, the reserved
            // timer slot and one pip per point the ruleset asks for.
            AddZone(Hud(board.PlayerId, opponent ? SceneText.T(spanish, "opponent") : SceneText.T(spanish, "you"), board.Points, pointsToWin, opponent, textScale, spanish),
                "hud", opponent, board.PlayerId + ":hud");
            // An effect on the whole player (a Supporter that lasts the turn) is a larger marker at the left edge above the menu.
            if (!board.StandingEffects.IsEmpty)
            {
                var marker = EffectsMarker(board.StandingEffects, SceneText.T(spanish, "player-effects"), textScale, effects);
                if (!opponent) PlayerEffects = marker;
                AddZone(marker, "effects", opponent, board.PlayerId + ":effects");
            }
        }
        Board(model.Player, false); Board(model.Opponent, true);
        // The opponent's hand: a fan of card backs hanging from the top edge, built from the public count only. The count itself is the
        // fan's accessible name and tooltip; the overlap follows the ruleset's hand limit, as the player's hand does.
        int handLimit = table?.HandLimit ?? _layout.Hand.FallbackLimit;
        string opponentHand = SceneText.T(spanish, "opponent-hand") + ": " + model.Opponent.HandCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        OpponentHand = new OpponentHandFan(_layout.Hand, model.Opponent.HandCount, handLimit, opponentHand, textScale) { Name = "opponent_hand" };
        AddZone(OpponentHand, "opponentHand", false, "opponent-hand-count");
        var end = EndTurnButton = ClientTheme.Primary(new Button { Content = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                Child = ButtonLabel(start ? SceneText.T(spanish, "start") : SceneText.T(spanish, "end-turn"), 12 * textScale) },
            IsEnabled = endTurn != null, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, MinHeight = 40, Padding = new Thickness(4, 0) });
        end.Click += (_, _) => { if (authorized()) endTurn?.Invoke(); };
        AddZone(end, "endTurn", false, "end-turn");
        if (menu != null)
        {
            // The menu is a round button on the board (bottom-left), at least 48 dp across on a phone; it opens the sheet that holds
            // Concede, Settings and the Battle Log.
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
                    ? new CardTile(stadium.Card, false, textScale, cache, art.GetValueOrDefault(stadium.Card.ArtworkKey), authorized, spanish)
                    : new EmptyZone(SceneText.T(spanish, "stadium"), textScale);
                AddZone(content, "stadium", opponent, stadium != null ? "stadium" : (opponent ? "opponent-" : "") + "stadium-empty");
            }
    }

    /// <summary>The stage item (a slot id such as "p1:active" or "p1:bench:0") a Pokemon in play is drawn in; null when it is not on the board.</summary>
    public string? SlotOf(string instanceId) => _cardItems.GetValueOrDefault(instanceId);
    /// <summary>The stage item of a player's Active spot, or of Bench slot `benchNumber` (from 1).</summary>
    public static string SlotId(string playerId, int? benchNumber) => benchNumber is int n
        ? playerId + ":bench:" + (n - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : playerId + ":active";

    /// <summary>
    /// Draws `overlay` over a slot (<see cref="SlotOf"/>, <see cref="SlotId"/>), on top of everything drawn so far, at the slot's size; it never takes input.
    /// False when the stage has no such slot. Overlays are listed in <see cref="LayoutSnapshot"/> as "moment:N".
    /// </summary>
    public bool AddOverlay(string slotId, Control overlay)
    {
        var slot = _items.FirstOrDefault(item => item.Id == slotId);
        if (slot.Control == null) return false;
        overlay.IsHitTestVisible = false;
        Children.Add(overlay); _items.Add((overlay, slot.Rect, slot.Opponent, "moment:" + (_overlays++).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        InvalidateMeasure();
        return true;
    }
    public void RemoveOverlay(Control overlay)
    {
        int index = _items.FindIndex(item => ReferenceEquals(item.Control, overlay));
        if (index < 0) return;
        _items.RemoveAt(index); Children.Remove(overlay);
        InvalidateMeasure();
    }

    public void UpdateTargetCues(Func<string?, int?, bool> eligible)
    {
        EligibleEmptyTargetCount = 0;
        foreach (var (id, border) in _emptySlots)
        {
            bool target = eligible(_targets[id].Card, _targets[id].EmptyBench);
            if (target) EligibleEmptyTargetCount++;
            if (_emptyEligibility.TryGetValue(id, out bool previous) && previous == target) continue;
            _emptyEligibility[id] = target;
            border.SetTarget(target);
        }
    }
    /// <summary>The eligible drop targets under a point in stage coordinates, by the hit tester's rule (<see cref="TableHitTest.Targets"/>).</summary>
    public ImmutableArray<DropTarget> HitTargets(Point point, Func<DropTarget, bool>? eligible = null)
    {
        var byStage = TargetSnapshot.ToDictionary(t => new StageTarget(t.CardId, t.EmptyBenchNumber, ToInput(t.Bounds)), t => t);
        return [.. TableHitTest.Targets(new InputPoint(point.X, point.Y), ToInput(new Rect(Bounds.Size)), byStage.Keys, t => eligible?.Invoke(byStage[t]) != false)
            .Select(t => byStage[t])];
    }
    internal static InputRect ToInput(Rect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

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
            // One long word ("Stadium" at Large text) cannot wrap: it scales down to stay inside the dashed box.
            Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = Label, Margin = new Thickness(2) });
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

    /// <summary>One Energy disc that fills the square it is given, or a grey circle when there is no Energy (used this turn, or none yet).</summary>
    private static Control EnergyDisc(EnergyType? type, string label, bool spanish)
    {
        Control disc = type is { } value ? SemanticIcons.EnergyDisc(value)
            : new Ellipse { Fill = ClientTheme.Brush("energyEmpty"), Stroke = ClientTheme.Brush("slotLine"), StrokeThickness = 1.5 };
        string name = label + " " + SceneText.Energy(type, spanish);
        ToolTip.SetTip(disc, name); AutomationProperties.SetName(disc, name);
        return disc;
    }

    /// <summary>
    /// The Energy Zone orb: this turn's Energy large and next turn's small on its lower right when the ruleset shows it. Each disc keeps
    /// its type's name as accessible text and a tooltip.
    /// </summary>
    private static Control EnergyOrb(EnergyType? now, EnergyType? next, bool preview, bool spanish)
    {
        var orb = new OrbPanel { Name = "energy_orb" };
        orb.Children.Add(EnergyDisc(now, SceneText.T(spanish, "energy-now-short"), spanish));
        if (preview) orb.Children.Add(EnergyDisc(next, SceneText.T(spanish, "energy-next-short"), spanish));
        return orb;
    }

    /// <summary>Lays out the orb: the first child is the large disc, the second (if any) the small one overlapping its lower right.</summary>
    public sealed class OrbPanel : Panel
    {
        private const double Small = .45, Offset = .354; // the small disc's diameter and centre offset, as fractions of the large diameter
        /// <summary>The large disc's diameter at the last arrange.</summary>
        public double Diameter { get; private set; }
        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (var child in Children) child.Measure(availableSize);
            return new(double.IsFinite(availableSize.Width) ? availableSize.Width : 48, double.IsFinite(availableSize.Height) ? availableSize.Height : 48);
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            bool pair = Children.Count > 1;
            double extent = pair ? .5 + Offset + Small / 2 : 1; // from the large disc's left (top) edge to the small disc's right (bottom) edge
            double large = Diameter = Math.Max(0, Math.Min(finalSize.Width, finalSize.Height) / extent * .96);
            double cx = (finalSize.Width - extent * large) / 2 + large / 2, cy = (finalSize.Height - extent * large) / 2 + large / 2;
            Children[0].Arrange(new Rect(cx - large / 2, cy - large / 2, large, large));
            if (pair)
            {
                double small = large * Small;
                Children[1].Arrange(new Rect(cx + large * Offset - small / 2, cy + large * Offset - small / 2, small, small));
            }
            return finalSize;
        }
    }

    /// <summary>A clock outline for the reserved timer slot, in a 24x24 box.</summary>
    private static readonly Geometry Clock = Geometry.Parse("M12,2.5 A9.5,9.5 0 1 1 11.99,2.5 Z M12,6.5 L12,12 L15.5,14");

    /// <summary>
    /// A HUD bar: the player's name (truncated, full name in the tooltip), the reserved timer slot (a clock and room for mm:ss; empty
    /// until a time-limit feature exists), and one pip per point (pips and the clock keep their size at large text) the ruleset asks for, filled as they are won. A ruleset without a target,
    /// or with more than ten, shows the count instead. The bar's accessible name says whose bar it is and carries the count
    /// ("You, Player 1, Points 1 / 3").
    /// </summary>
    private static Control Hud(string who, string side, int points, int? target, bool opponent, double scale, bool spanish)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 * scale, VerticalAlignment = VerticalAlignment.Center };
        var name = SceneText.Prose(who, 11 * scale); name.Foreground = ClientTheme.Brush("hudInk"); name.VerticalAlignment = VerticalAlignment.Center;
        name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis; name.MaxWidth = 84 * scale;
        ToolTip.SetTip(name, who); row.Children.Add(name);
        var timer = new StackPanel { Name = "hud_timer", Orientation = Orientation.Horizontal, Spacing = 2 * scale, VerticalAlignment = VerticalAlignment.Center };
        timer.Children.Add(new global::Avalonia.Controls.Shapes.Path { Data = Clock, Stroke = ClientTheme.Brush("hudMuted"), StrokeThickness = 2, Stretch = Stretch.Uniform,
            Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center });
        // The mm:ss slot keeps its width so the pips do not move when a time limit arrives; it draws nothing yet.
        var clock = SceneText.Number("00:00", 11 * scale); clock.Opacity = 0; clock.VerticalAlignment = VerticalAlignment.Center; timer.Children.Add(clock);
        AutomationProperties.SetName(timer, SceneText.T(spanish, "time")); row.Children.Add(timer);
        if (target is > 0 and <= 10)
        {
            var pips = new StackPanel { Name = "hud_pips", Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < target; i++)
                pips.Children.Add(new Ellipse { Width = 10, Height = 10, StrokeThickness = 1.5,
                    Fill = ClientTheme.Brush(i < points ? "pointWon" : "pointOpen"), Stroke = ClientTheme.Brush("pointLine") });
            row.Children.Add(pips);
        }
        else
        {
            var count = SceneText.Number(points.ToString(System.Globalization.CultureInfo.InvariantCulture), 11 * scale);
            count.Foreground = ClientTheme.Brush("hudInk"); count.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(count);
        }
        var bar = new Border { Name = "hud_bar", Background = ClientTheme.Brush("hud"), Padding = new Thickness(8 * scale, 2),
            CornerRadius = opponent ? new CornerRadius(0, 0, 0, 8) : new CornerRadius(0, 8, 0, 0),
            Child = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = row } };
        AutomationProperties.SetName(bar, side + ", " + who + ", " + SceneText.T(spanish, "points") + " " + points.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + (target is { } goal ? " / " + goal.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""));
        return bar;
    }

    /// <summary>
    /// The marker for effects on the whole player: a white circle with an orange triangle, larger than a card's markers, with a count when
    /// more than one effect lasts. Its tooltip and accessible name list the effects; tapping it opens the match status panel, which lists
    /// them as text.
    /// </summary>
    private static Button EffectsMarker(System.Collections.Immutable.ImmutableArray<string> effects, string label, double scale, Action? open)
    {
        var face = new Grid();
        face.Children.Add(new Ellipse { Fill = ClientTheme.Brush("marker"), Stroke = ClientTheme.Brush("markerLine"), StrokeThickness = 2 });
        face.Children.Add(new global::Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M12,6 L18.5,17.5 L5.5,17.5 Z"), Fill = ClientTheme.Brush("buff"),
            Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 2), RenderTransform = new ScaleTransform(.5, .5) });
        if (effects.Length > 1)
        {
            var count = SceneText.Number(effects.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), 10 * scale);
            face.Children.Add(new Border { Background = ClientTheme.Brush("markerLine"), CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = count });
            count.Foreground = ClientTheme.Brush("hudInk");
        }
        var button = ClientTheme.Tool(new Button { Name = "player_effects", Content = face, Padding = new Thickness(0), MinHeight = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch });
        string text = label + ": " + string.Join("; ", effects);
        ToolTip.SetTip(button, label + "\n" + string.Join("\n", effects)); AutomationProperties.SetName(button, text);
        if (open != null) button.Click += (_, _) => open();
        return button;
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
            var (x, y, w, _) = zone.Place(height > 0 ? width / height : 1, item.Opponent);
            var rect = new Rect(left + width * x, top + height * y, width * w, width * zone.H);
            item.Control.Arrange(rect); snapshot.Add(new(item.Id, rect, item.Opponent));
        }
        LayoutSnapshot = snapshot.ToImmutable();
        TargetSnapshot = LayoutSnapshot.Where(p => _targets.ContainsKey(p.Id)).Select(p => new DropTarget(_targets[p.Id].Card, _targets[p.Id].EmptyBench, p.Bounds)).ToImmutableArray();
        return finalSize;
    }
}
