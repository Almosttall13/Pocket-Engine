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
/// One player-half layout mirrored about stage center. Text stays upright. Where each zone sits comes from the table's
/// <see cref="TableGeometry"/>, and how many Bench slots there are, the points target and which zones exist come from the ruleset's <see cref="TableShape"/>.
/// <para>
/// The stage is built once per match and kept across publications (Milestone 4 B4): <see cref="Update"/> reconciles its items by id. An item
/// whose content draws the same is kept as it is; a card in play is kept while its projection is the same card drawn the same
/// (<see cref="CardEquality"/>), and only what changed is drawn again, in the same place in the stacking order.
/// </para>
/// </summary>
public sealed class BattlefieldStage : Panel
{
    /// <summary>One thing on the stage: its control, which zone it is in, and what it was drawn from.</summary>
    private sealed class Item(Control control, StageItem place, string key, CardPresentation? card)
    {
        public Control Control { get; set; } = control;
        public StageItem Place { get; } = place;
        public string Id => Place.Id;
        public string Key { get; set; } = key;
        public CardPresentation? Card { get; set; } = card;
        public bool Overlay { get; init; }
    }
    private readonly List<Item> _items = [];
    private readonly Dictionary<string, (string? Card, int? EmptyBench)> _targets = new(StringComparer.Ordinal);
    private readonly PlateBox _endLabel = new();
    private readonly Dictionary<string, EmptyZone> _emptySlots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _emptyEligibility = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _cardItems = new(StringComparer.Ordinal); // a Pokemon in play -> the stage item (slot) it is drawn in
    private readonly Dictionary<string, CardTile> _tiles = new(StringComparer.Ordinal); // a slot -> the card tile drawn in it
    private int _overlays;
    private readonly TableLayout _layout;
    private readonly bool _spanish;
    private readonly double _textScale;
    private readonly ArtworkCache _cache;
    private readonly IReadOnlyDictionary<string, ArtworkSource> _art;
    private readonly Func<bool> _authorized;
    private readonly Action? _energyTarget, _effects;
    private readonly Action<string>? _discard;
    private int _benchCapacity;
    private TableGeometry? _geometry;
    public ImmutableArray<StagePlacement> LayoutSnapshot { get; private set; } = [];
    public ImmutableArray<DropTarget> TargetSnapshot { get; private set; } = [];
    public int EligibleEmptyTargetCount { get; private set; }
    /// <summary>The layout form the stage has.</summary>
    public TableForm Form => _geometry?.Form ?? _layout.Forms[0];
    /// <summary>The Bench size both halves are laid out for.</summary>
    public int BenchCapacity => _benchCapacity;
    /// <summary>What the table's geometry has to place on the stage: everything drawn on it but the overlays, which follow their slot.</summary>
    public ImmutableArray<StageItem> Placed => [.. _items.Where(i => !i.Overlay).Select(i => i.Place)];
    public Button EndTurnButton { get; }
    /// <summary>The player's Energy Zone, which is the attach source: tap it, then tap the recipient. Null when the stage is read-only.</summary>
    public Button? EnergyButton { get; private set; }
    /// <summary>The large disc of the player's Energy orb, which a carried Energy matches in size.</summary>
    public OrbPanel? EnergyOrbPanel { get; private set; }
    /// <summary>The opponent's hand: card backs from the public count.</summary>
    public OpponentHandFan OpponentHand { get; private set; } = null!;
    /// <summary>The round menu button on the board, which opens the menu sheet.</summary>
    public Button? MenuButton { get; }
    /// <summary>The player's HUD bar, which the table places over the hand.</summary>
    public PlayerHudBar PlayerHud { get; } = new();
    /// <summary>The marker for effects on the whole player, above the menu; null when no effect lasts on the player.</summary>
    public Button? PlayerEffects { get; private set; }
    /// <summary>The card tiles in play (both boards and the Stadium), registered as they are drawn (no walk of the visual tree finds them).</summary>
    public IEnumerable<CardTile> Tiles => _tiles.Values;

    /// <param name="authorized">Whether the stage is still the one on screen; its buttons and artwork requests check it.</param>
    /// <param name="endTurn">End Turn (Start before a match, Result after one); it reads what is on screen when pressed.</param>
    /// <param name="energyTarget">A tap on the player's Energy orb; null for a read-only stage.</param>
    /// <param name="discard">A tap on the discard pile of the player with this id.</param>
    public BattlefieldStage(bool spanish, double textScale, ArtworkCache cache, IReadOnlyDictionary<string, ArtworkSource> art, Func<bool> authorized,
        Action? endTurn = null, Action? energyTarget = null, TableLayout? layout = null, Action? menu = null, Action? effects = null, Action<string>? discard = null)
    {
        Background = ClientTheme.Brush("table");
        _layout = layout ?? PackagedLayout.Default;
        _spanish = spanish; _textScale = textScale; _cache = cache; _art = art; _authorized = authorized; _energyTarget = energyTarget; _effects = effects; _discard = discard;
        // End Turn is one picture, a pill with its label in the middle, scaled as a whole: it looks the same on every screen. The label has room
        // to the sides at both text sizes and in both languages, and shrinks before it takes any of it.
        var shape = _layout.Forms[0].Zone("endTurn", 0, _layout.Forms[0].MaxStage);
        PlateBox.SetGrowth(_endLabel, 1);
        var face = new PlateBox { Child = new Border { Width = shape.W * TableGeometry.PhoneWidth, Height = shape.H * TableGeometry.PhoneWidth, Padding = new Thickness(7, 0), Child = _endLabel } };
        PlateBox.SetGrowth(face, 100);
        var end = EndTurnButton = ClientTheme.Primary(new Button { Content = face, CornerRadius = new CornerRadius(999),
            IsEnabled = endTurn != null, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, MinHeight = 0, Padding = new Thickness(0) });
        end.Click += (_, _) => { if (authorized()) endTurn?.Invoke(); };
        if (menu != null)
        {
            // The menu is a round button on the board beside the Bench, in a larger area that takes the touch; it opens the sheet that holds
            // Concede, Settings and the Battle Log.
            MenuButton = ClientTheme.Menu(new Button { Content = new PlateBox { Child = new TextBlock { Text = "≡", FontFamily = ClientFonts.Names, FontWeight = ClientFonts.NamesWeight, FontSize = 20 * textScale, Foreground = ClientTheme.Brush("menuInk") } },
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, MinHeight = 0, MinWidth = 0, Padding = new Thickness(5),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center });
            AutomationProperties.SetName(MenuButton, SceneText.T(spanish, "menu"));
            MenuButton.Click += (_, _) => menu();
        }
    }

    /// <summary>Tiles kept from the last publication by the last <see cref="Update"/>, and tiles drawn new.</summary>
    public (int Kept, int Created) LastUpdate { get; private set; }

    /// <summary>
    /// Draws <paramref name="model"/>: items whose content is unchanged are kept, the rest are drawn again in place, items that are gone are
    /// removed. <paramref name="start"/> labels End Turn as Start (before any match) and <paramref name="result"/> as Result (after one).
    /// </summary>
    public void Update(BattlefieldPresentation model, bool start, bool result = false)
    {
        int kept = 0, created = 0;
        var table = model.Table;
        // The ruleset's Bench size decides the geometry for both halves, even while an opening Bench is still hidden.
        _benchCapacity = Math.Max(table?.BenchCapacity ?? 0, Math.Max(model.Player.Bench.Length, model.Opponent.Bench.Length));
        _targets.Clear(); _cardItems.Clear(); _emptySlots.Clear(); _tiles.Clear();
        var wanted = new List<Item>();
        var previous = _items.Where(i => !i.Overlay).ToDictionary(i => i.Id, StringComparer.Ordinal);
        // An item drawn from `key` (and `card`, for a card in play): kept when the last publication drew the same, drawn by `draw` otherwise.
        Control Want(StageItem place, string key, Func<Control> draw, CardPresentation? card = null)
        {
            if (previous.TryGetValue(place.Id, out var item) && item.Place == place && item.Key == key && CardEquality.Same(item.Card, card))
            {
                if (card != null) { kept++; ClientPerf.TileReconciled(); }
                item.Card = card;
                wanted.Add(item);
                return item.Control;
            }
            if (card != null) created++;
            var control = draw();
            wanted.Add(new Item(control, place, key, card));
            return control;
        }
        Control WantZone(string zone, bool opponent, string id, string key, Func<Control> draw, CardPresentation? card = null) =>
            Want(new StageItem(id, zone, opponent, CardId: card?.InstanceId), key, draw, card);
        int? pointsToWin = model.PointsToWin ?? table?.PointsToWin;
        bool energyPreview = table?.EnergyPreview ?? true;
        EnergyButton = null; EnergyOrbPanel = null; PlayerEffects = null;
        void Board(PlayerBoardPresentation board, bool opponent)
        {
            string Slot(PokemonSlotPresentation slot, bool bench) => slot.Pokemon is { } card ? "card:" + card.InstanceId
                : "empty:" + (bench ? "bench" : "active") + (bench && !opponent && slot.BenchNumber is int number ? ":" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
            Func<Control> DrawSlot(PokemonSlotPresentation slot, bool bench) => () =>
            {
                // Each empty slot of the player's Bench is its own target: a tap or a drop there plays into that slot (the engine offers one play per empty slot).
                if (slot.Pokemon is { } card)
                    return CardTile.BoardCard(card, _textScale, _cache, _art.GetValueOrDefault(card.ArtworkKey), key => _art.GetValueOrDefault(key), _authorized, _spanish);
                var empty = new EmptyZone(bench ? SceneText.T(_spanish, "bench") : SceneText.T(_spanish, "active"), _textScale);
                // The whole rectangle of the player's empty Bench slot takes a tap (the table's input reads its typed target).
                if (bench && !opponent && slot.BenchNumber is int number) InputTargets.Set(empty, new InputTarget(TargetKind.EmptyBench, Number: number));
                return empty;
            };
            void Pokemon(string id, PokemonSlotPresentation slot, bool bench, int index)
            {
                var control = Want(new StageItem(id, bench ? StageItem.Bench : "active", opponent, index, slot.Pokemon?.InstanceId), Slot(slot, bench), DrawSlot(slot, bench), slot.Pokemon);
                if (slot.Pokemon is { } card)
                {
                    _targets[id] = (card.InstanceId, null); _cardItems[card.InstanceId] = id;
                    if (TileOf(control) is { } tile) _tiles[id] = tile;
                }
                else if (bench && !opponent) { _targets[id] = (null, slot.BenchNumber ?? index + 1); _emptySlots[id] = (EmptyZone)control; }
            }
            if (board.OpeningHidden)
            {
                // A board still placed face down (the opponent's, during setup): a card back for each card placed, the Active first, and
                // "Ready" on the Active once that player has placed. Nothing about the cards is known until both boards are revealed.
                int placed = board.HiddenOpeningCount;
                WantZone("active", opponent, board.PlayerId + ":active", "hidden:" + (placed >= 1) + board.SetupReady,
                    () => Hidden("opening_hidden_active", placed >= 1, SceneText.T(_spanish, "active"), board.SetupReady));
                for (int i = 0; i < _benchCapacity; i++)
                {
                    int index = i;
                    Want(new StageItem(board.PlayerId + ":bench:" + i, StageItem.Bench, opponent, index), "hidden:" + (i < placed - 1),
                        () => Hidden("opening_hidden_bench_" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), index < placed - 1, SceneText.T(_spanish, "bench"), false));
                }
            }
            else
            {
                Pokemon(board.PlayerId + ":active", board.Active, false, 0);
                for (int i = 0; i < board.Bench.Length; i++)
                    Pokemon(board.PlayerId + ":bench:" + i, board.Bench[i], true, i);
            }
            WantZone("deck", opponent, board.PlayerId + ":deck", "pile:" + board.DeckCount, () => Pile(SceneText.T(_spanish, "deck"), board.DeckCount, "deck", _textScale));
            WantZone("discard", opponent, board.PlayerId + ":discard", "pile:" + board.Discard.Length,
                () => DiscardPile(board.PlayerId, board.Discard.Length, opponent));
            // The Energy Zone orb: this turn's Energy as a large disc and, when the ruleset shows it, next turn's as a small one on its
            // lower right, each in its type's colour and symbol from energy-types.json. Once this turn's Energy is attached the large disc
            // is a grey circle until the next turn starts; the small one stays.
            var energy = board.EnergyZone;
            bool source = !opponent && _energyTarget != null;
            var zone = WantZone("energy", opponent, board.PlayerId + ":energy", "energy:" + energy.Next + ":" + (energyPreview ? energy.Preview?.ToString() ?? "-" : "off") + ":" + source,
                () => EnergyZone(energy.Next, energyPreview ? energy.Preview : null, energyPreview, source));
            if (source)
            {
                EnergyButton = zone as Button;
                EnergyOrbPanel = (zone as Button)?.Content as OrbPanel;
            }
            // The HUD bar: a dark bar flush on the window's bottom-left corner (the opponent's top-right) with the name, the reserved
            // timer slot and one pip per point the ruleset asks for.
            // The player's own bar sits at the bottom of the window over the hand, so the table draws it there (PlayerHudBar).
            var (hudKey, drawHud) = HudOf(board.PlayerId, board.Points, pointsToWin, opponent);
            if (opponent) WantZone("hud", true, board.PlayerId + ":hud", hudKey, drawHud);
            else PlayerHud.Show(hudKey, drawHud);
            // An effect on the whole player (a Supporter that lasts the turn) is a larger marker at the left edge above the menu.
            if (!board.StandingEffects.IsEmpty)
            {
                var effects = board.StandingEffects;
                var marker = WantZone("effects", opponent, board.PlayerId + ":effects", "effects:" + string.Join("\u001f", effects),
                    () => EffectsMarker(effects, SceneText.T(_spanish, "player-effects"), _textScale, _effects));
                if (!opponent) PlayerEffects = marker as Button;
            }
        }
        Board(model.Player, false); Board(model.Opponent, true);
        // The opponent's hand: a fan of card backs hanging from the top edge, built from the public count only. The count itself is the
        // fan's accessible name and tooltip; the overlap follows the ruleset's hand limit, as the player's hand does.
        int handCount = model.Opponent.HandCount;
        OpponentHand = (OpponentHandFan)WantZone(StageItem.OpponentHand, false, "opponent-hand-count", "hand:" + handCount, () => new OpponentHandFan(handCount,
            SceneText.T(_spanish, "opponent-hand") + ": " + handCount.ToString(System.Globalization.CultureInfo.InvariantCulture), _textScale) { Name = "opponent_hand" });
        string label = start ? "start" : result ? "result" : "end-turn";
        if (!(_endLabel.Child is TextBlock { Tag: string labelled } && labelled == label))
        {
            string text = SceneText.T(_spanish, label);
            _endLabel.Child = ButtonLabel(text, 12 * _textScale, label); // on one line in every language
            AutomationProperties.SetName(EndTurnButton, text);
        }
        WantZone("endTurn", false, "end-turn", "end-turn", () => EndTurnButton);
        if (MenuButton != null)
            Want(new StageItem("menu", StageItem.Menu), "menu", () => new TouchZone(MenuButton, zone => TouchZone.Round(zone, _layout.MenuSize / Form.MenuZone(_benchCapacity, Form.MaxStage).W)));
        // The Stadium zone on each half: the Stadium in play draws there as a Board-tier card on its owner's side; a half with none shows
        // the dashed empty zone. A ruleset without Stadiums draws neither.
        if (table?.HasStadium != false || model.Stadium != null)
            foreach (bool opponent in new[] { false, true })
            {
                var stadium = model.Stadium is { } inPlay && (inPlay.OwnerId != model.ViewerId) == opponent ? inPlay : null;
                string id = stadium != null ? "stadium" : (opponent ? "opponent-" : "") + "stadium-empty";
                var control = WantZone("stadium", opponent, id, stadium != null ? "card:" + stadium.Card.InstanceId : "empty", () => stadium != null
                    ? new CardTile(stadium.Card, false, _textScale, _cache, _art.GetValueOrDefault(stadium.Card.ArtworkKey), _authorized, _spanish)
                    : new EmptyZone(SceneText.T(_spanish, "stadium"), _textScale), stadium?.Card);
                if (control is CardTile tile) _tiles[id] = tile;
            }
        Reconcile(wanted);
        LastUpdate = (kept, created);
    }

    private (string Key, Func<Control> Draw) HudOf(string player, int points, int? target, bool opponent) => ("hud:" + player + ":" + points + "/" + target,
        () => Hud(player, SceneText.T(_spanish, opponent ? "opponent" : "you"), points, target, opponent, _textScale, _spanish));

    /// <summary>A player's score bar shows <paramref name="points"/> from now on, as it will on the board that cards are on their way to.</summary>
    internal void ShowPoints(string player, int points, int? target, bool opponent)
    {
        var (key, draw) = HudOf(player, points, target, opponent);
        if (!opponent) { PlayerHud.Show(key, draw); return; }
        if (_items.FirstOrDefault(i => i.Id == player + ":hud") is not { } item || item.Key == key) return;
        int at = Children.IndexOf(item.Control);
        item.Key = key; Children[at] = item.Control = draw();
        InvalidateMeasure();
    }

    /// <summary>
    /// Makes the stage's items <paramref name="wanted"/>, in order, with the moment overlays still on top: a kept item stays in the children
    /// (moved only if the order changed), a new one goes in its place, and items no longer wanted are removed.
    /// </summary>
    private void Reconcile(List<Item> wanted)
    {
        var keep = new HashSet<Control>(wanted.Select(w => w.Control));
        foreach (var gone in _items.Where(i => !i.Overlay && !keep.Contains(i.Control)).ToArray()) Children.Remove(gone.Control);
        var kept = new HashSet<Item>(_items);
        for (int index = 0; index < wanted.Count; index++)
        {
            var item = wanted[index];
            if (!kept.Contains(item)) _emptyEligibility.Remove(item.Id); // drawn new: its target ring starts off
            if (index < Children.Count && ReferenceEquals(Children[index], item.Control)) continue;
            int at = Children.IndexOf(item.Control);
            if (at >= 0) Children.Move(at, index);
            else Children.Insert(Math.Min(index, Children.Count), item.Control);
        }
        var overlays = _items.Where(i => i.Overlay).ToList();
        _items.Clear(); _items.AddRange(wanted); _items.AddRange(overlays);
        InvalidateMeasure();
    }

    private static CardTile? TileOf(Control control) => control as CardTile ?? (control as Panel)?.Children.OfType<CardTile>().FirstOrDefault();

    private Control Hidden(string name, bool placed, string label, bool ready)
    {
        if (!placed) return new EmptyZone(label, _textScale) { Name = name };
        var back = new Grid { Name = name, Children = { new Viewbox { Stretch = Stretch.Uniform, Child = CardFace.Back(_textScale) } } };
        if (ready)
        {
            var pill = new Border { Name = "opening_ready", Background = ClientTheme.Brush("primary"), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4), IsHitTestVisible = false,
                Child = new TextBlock { Text = SceneText.T(_spanish, "ready"), FontFamily = ClientFonts.Names, FontWeight = ClientFonts.NamesWeight, FontSize = 11 * _textScale,
                    Foreground = ClientTheme.Brush("primaryInk") } };
            back.Children.Add(pill);
        }
        AutomationProperties.SetName(back, label + ": " + SceneText.T(_spanish, "face-down"));
        return back;
    }

    /// <summary>The Energy Zone: the orb, and for the player's own the attach source around it (tap it then the recipient, or drag it onto the recipient).</summary>
    private Control EnergyZone(EnergyType? next, EnergyType? preview, bool showPreview, bool source)
    {
        var orb = EnergyOrb(next, preview, showPreview, _spanish);
        if (!source) return orb;
        // The player's own orb is the attach source, as in the real game. There is no separate Energy button.
        var button = ClientTheme.Tool(new Button { Classes = { "energy-source" }, Content = orb, Padding = new Thickness(0), MinHeight = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch });
        AutomationProperties.SetName(button, SceneText.T(_spanish, "energy") + ": " + SceneText.T(_spanish, "energy-now-short") + " " + SceneText.Energy(next, _spanish));
        button.Click += (_, _) => { if (_authorized()) _energyTarget?.Invoke(); };
        // A tap is the button's click; a press that moves is a drag of this turn's Energy, which the table's input starts.
        InputTargets.Set(button, new InputTarget(TargetKind.EnergyOrb));
        return button;
    }

    /// <summary>The stage item (a slot id such as "p1:active" or "p1:bench:0") a Pokemon in play is drawn in; null when it is not on the board.</summary>
    public string? SlotOf(string instanceId) => _cardItems.GetValueOrDefault(instanceId);
    /// <summary>The tile of a Pokemon in play or the Stadium, by instance id.</summary>
    public CardTile? TileOf(string instanceId) => _tiles.Values.FirstOrDefault(t => t.Card.InstanceId == instanceId);
    /// <summary>The large disc of a player's Energy orb.</summary>
    public Control? EnergyDiscOf(string? player) => _items.FirstOrDefault(i => i.Id == player + ":energy")?.Control switch
    {
        OrbPanel orb => orb.Children[0], Button { Content: OrbPanel orb } => orb.Children[0], _ => null,
    };
    /// <summary>All that is drawn for a Pokemon in play or the Stadium, its Tool marker included, by instance id.</summary>
    public Control? ControlOf(string instanceId) => _items.FirstOrDefault(i => !i.Overlay && i.Card?.InstanceId == instanceId)?.Control;
    /// <summary>The stage item of a player's Active spot, or of Bench slot `benchNumber` (from 1).</summary>
    public static string SlotId(string playerId, int? benchNumber) => benchNumber is int n
        ? playerId + ":bench:" + (n - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : playerId + ":active";

    /// <summary>
    /// Draws `overlay` over a slot (<see cref="SlotOf"/>, <see cref="SlotId"/>), on top of everything drawn so far, at the slot's size; it never takes input.
    /// False when the stage has no such slot. Overlays are listed in <see cref="LayoutSnapshot"/> as "moment:N".
    /// </summary>
    public bool AddOverlay(string slotId, Control overlay)
    {
        var slot = _items.FirstOrDefault(item => item.Id == slotId && !item.Overlay);
        if (slot == null) return false;
        overlay.IsHitTestVisible = false;
        Children.Add(overlay);
        _items.Add(new Item(overlay, slot.Place with { Id = "moment:" + (_overlays++).ToString(System.Globalization.CultureInfo.InvariantCulture), CardId = null }, "", null) { Overlay = true });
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
            Children.Add(new PlateBox { Child = Label, Margin = new Thickness(2) });
        }
        public void SetTarget(bool target)
        {
            CardTile.ApplyRing(_ring, null, false, target);
            _outline.IsVisible = !target;
        }
    }

    /// <summary>A discard pile: its plate is a button that opens it, in an area that takes the tap (the plate is narrower than a fingertip on a phone).</summary>
    private TouchZone DiscardPile(string player, int count, bool opponent)
    {
        var button = ClientTheme.Tool(new Button { Name = opponent ? "opponent_discard" : "player_discard", Content = Pile(SceneText.T(_spanish, "discard-short"), count, "discard", _textScale),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(0), MinHeight = 0, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch });
        AutomationProperties.SetName(button, SceneText.T(_spanish, opponent ? "discard-opponent" : "discard-yours") + ": " + count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        button.Click += (_, _) => { if (_authorized()) _discard?.Invoke(player); };
        return new TouchZone(button, area =>
        {
            var plate = _geometry?.DiscardPlate(opponent) ?? new(0, 0, area.Width, area.Height);
            return new Rect(opponent ? 0 : area.Width - plate.Width, opponent ? area.Height - plate.Height : 0, plate.Width, plate.Height);
        });
    }

    /// <summary>A face-down pile: its name and count, scaled down to fit narrow zones and large text.</summary>
    private static Control Pile(string title, int count, string role, double scale) => new Border
    {
        Background = ClientTheme.Brush(role), CornerRadius = new CornerRadius(6), Padding = new Thickness(3),
        BorderBrush = ClientTheme.Brush("cardBackEdge"), BorderThickness = new Thickness(1),
        Child = new PlateBox { Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Children = { new TextBlock { Text = title, Foreground = ClientTheme.Brush("pileInk"), FontFamily = ClientFonts.Prose, FontWeight = ClientFonts.ProseWeight, FontSize = 10 * scale, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture), Foreground = ClientTheme.Brush("pileInk"), FontFamily = ClientFonts.Numbers,
                        FontWeight = ClientFonts.NumbersWeight, FontSize = 16 * scale, HorizontalAlignment = HorizontalAlignment.Center } } } },
    };

    private static TextBlock ButtonLabel(string text, double size, string key)
    {
        var label = SceneText.Name(text, size);
        label.Tag = key;
        label.Foreground = ClientTheme.Brush("primaryInk"); // the label joins the button after ClientTheme.Primary has inked its content
        label.TextAlignment = TextAlignment.Center; label.VerticalAlignment = VerticalAlignment.Center;
        label.TextTrimming = TextTrimming.None;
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
            Child = new PlateBox { HorizontalAlignment = HorizontalAlignment.Left, Child = row } };
        AutomationProperties.SetName(bar, side + ", " + who + ", " + SceneText.T(spanish, "points") + " " + points.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + (target is { } goal ? " / " + goal.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""));
        return bar;
    }

    /// <summary>
    /// The marker for effects on the whole player: a white circle with an orange triangle, larger than a card's markers, with a count when
    /// more than one effect lasts. The circle is 36 of the zone's 48 dp, which all take the tap. Its tooltip and accessible name list the effects; tapping it opens the match status panel, which lists
    /// them as text.
    /// </summary>
    private static Button EffectsMarker(System.Collections.Immutable.ImmutableArray<string> effects, string label, double scale, Action? open)
    {
        var face = new Grid { Width = 36, Height = 36, Margin = new Thickness(6) };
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
        var button = ClientTheme.Tool(new Button { Name = "player_effects", Content = new Viewbox { Stretch = Stretch.Uniform, Child = face }, Padding = new Thickness(0), MinHeight = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch });
        string text = label + ": " + string.Join("; ", effects);
        ToolTip.SetTip(button, label + "\n" + string.Join("\n", effects)); AutomationProperties.SetName(button, text);
        if (open != null) button.Click += (_, _) => open();
        return button;
    }

    /// <summary>The table's geometry changed: the stage draws its items where it says.</summary>
    internal void Follow(TableGeometry geometry)
    {
        OpponentHand?.Follow(geometry); // drawn anew by a publication that changed its count
        if (ReferenceEquals(geometry, _geometry)) return;
        _geometry = geometry; InvalidateMeasure();
        var hud = geometry.Find(GeometryIds.PlayerHud)!.Bounds;
        PlayerHud.Follow(new Rect(hud.X - geometry.StageArea.X, hud.Y, hud.Width, hud.Height));
    }

    /// <summary>Where an item goes, in stage coordinates.</summary>
    private Rect? PlaceOf(Item item)
    {
        if (_geometry is not { } geometry) return null;
        var bounds = (item.Overlay ? geometry.Place(item.Place) : geometry.Find(item.Id))?.Bounds;
        return bounds is { } b ? new Rect(b.X - geometry.StageArea.X, b.Y - geometry.StageArea.Y, b.Width, b.Height) : null;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var item in _items)
        {
            var place = PlaceOf(item);
            item.Control.IsVisible = place != null;
            if (place is { } rect) item.Control.Measure(rect.Size);
        }
        return _geometry is { } geometry ? new Size(geometry.Stage.Width, geometry.Stage.Height) : default;
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var snapshot = ImmutableArray.CreateBuilder<StagePlacement>();
        foreach (var item in _items)
        {
            if (PlaceOf(item) is not { } rect) continue;
            item.Control.Arrange(rect); snapshot.Add(new(item.Id, rect, item.Place.Opponent));
        }
        LayoutSnapshot = snapshot.ToImmutable();
        TargetSnapshot = LayoutSnapshot.Where(p => _targets.ContainsKey(p.Id)).Select(p => new DropTarget(_targets[p.Id].Card, _targets[p.Id].EmptyBench, p.Bounds)).ToImmutableArray();
        return finalSize;
    }
}
