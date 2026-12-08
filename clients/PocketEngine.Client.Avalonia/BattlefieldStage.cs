using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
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
    private readonly Dictionary<string, Border> _emptySlots = new(StringComparer.Ordinal);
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
    public Button? EnergyButton { get; }
    public BattlefieldStage(BattlefieldPresentation model, bool spanish, double textScale, ArtworkCache cache,
        IReadOnlyDictionary<string, ArtworkSource> art, Func<bool> authorized, Action<CardPresentation> inspect,
        Action? endTurn = null, Action? energyTarget = null, Action? emptyTarget = null, bool start = false, TableLayout? layout = null)
    {
        Background = Brush.Parse("#E9E6DB");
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
                    return CardTile.BoardCard(card, textScale, cache, art.GetValueOrDefault(card.ArtworkKey), authorized, inspect);
                var empty = new Border
                {
                    Background = Brushes.Transparent,
                    BorderBrush = Brush.Parse("#A8B4AA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                    Child = new TextBlock { Text = bench ? SceneText.T(spanish, "bench") : SceneText.T(spanish, "active"),
                        FontFamily = ClientFonts.Prose, FontSize = 10 * textScale, Foreground = Brush.Parse("#66736B"),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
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
                else if (!opponent) { _targets[id] = (null, true); _emptySlots[id] = (Border)slot; }
            }
            AddZone(Pile(SceneText.T(spanish, "deck"), board.DeckCount, "#385B72", textScale), "deck", opponent, board.PlayerId + ":deck");
            AddZone(Pile(SceneText.T(spanish, "discard-short"), board.Discard.Length, "#727F74", textScale), "discard", opponent, board.PlayerId + ":discard");
            // The Energy Zone draws as a two-row grid or a one-line strip, as the layout's zone style says; only the chosen one is placed.
            var energy = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 3 };
            var now = SceneText.Prose(SceneText.T(spanish, "energy-now-short"), 10 * textScale);
            energy.Children.Add(now);
            var current = SceneText.Name(SceneText.Energy(board.EnergyZone.Next, spanish), 11 * textScale); Grid.SetColumn(current, 1); energy.Children.Add(current);
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            strip.Children.Add(SceneText.Prose(SceneText.T(spanish, "energy-now-short"), 10 * textScale));
            strip.Children.Add(SceneText.Name(SceneText.Energy(board.EnergyZone.Next, spanish), 10 * textScale));
            if (energyPreview)
            {
                var next = SceneText.Prose(SceneText.T(spanish, "energy-next-short"), 10 * textScale); Grid.SetRow(next, 1); energy.Children.Add(next);
                var preview = SceneText.Name(SceneText.Energy(board.EnergyZone.Preview, spanish), 11 * textScale); Grid.SetRow(preview, 1); Grid.SetColumn(preview, 1); energy.Children.Add(preview);
                strip.Children.Add(SceneText.Prose(SceneText.T(spanish, "energy-next-short"), 10 * textScale));
                strip.Children.Add(SceneText.Name(SceneText.Energy(board.EnergyZone.Preview, spanish), 10 * textScale));
            }
            Add(energy, form => Zone(form, "energy") is { Style: not "strip" } zone ? zone : null, opponent, board.PlayerId + ":energy");
            Add(strip, form => Zone(form, "energy") is { Style: "strip" } zone ? zone : null, opponent, board.PlayerId + ":energy");
            var points = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            points.Children.Add(SceneText.Prose(opponent ? SceneText.T(spanish, "opponent") : SceneText.T(spanish, "you"), 11 * textScale));
            points.Children.Add(SceneText.Number(board.Points + (pointsToWin is { } target ? " / " + target : ""), 12 * textScale));
            AddZone(points, "points", opponent, board.PlayerId + ":points");
            if (!board.StandingEffects.IsEmpty) points.Children.Add(CardTile.Marker("◆", board.StandingEffects.Length, textScale));
        }
        Board(model.Player, false); Board(model.Opponent, true);
        var backs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < Math.Min(5, model.Opponent.HandCount); i++) backs.Children.Add(new Border { Width = 12, Height = 23, CornerRadius = new CornerRadius(3), Background = Brush.Parse("#385B72"), BorderBrush = Brush.Parse("#F0EEDC"), BorderThickness = new Thickness(1) });
        backs.Children.Add(SceneText.Number(model.Opponent.HandCount.ToString(System.Globalization.CultureInfo.InvariantCulture), 12 * textScale));
        AddZone(backs, "opponentHand", false, "opponent-hand-count");
        var end = EndTurnButton = new Button { Content = SceneText.Prose(start ? SceneText.T(spanish, "start") : SceneText.T(spanish, "end-turn"), 12 * textScale), IsEnabled = endTurn != null, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, MinHeight = 48, Padding = new Thickness(2, 0) };
        end.Click += (_, _) => { if (authorized()) endTurn?.Invoke(); };
        AddZone(end, "endTurn", false, "end-turn");
        if (energyTarget != null)
        {
            EnergyButton = new Button { Content = SceneText.Prose(SceneText.T(spanish, "energy"), 12 * textScale), MinHeight = 48, Padding = new Thickness(2, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            EnergyButton.Click += (_, _) => { if (authorized()) energyTarget(); };
            AddZone(EnergyButton, "attachEnergy", false, "attach-energy");
        }
        if (model.Stadium is { } stadium)
            AddZone(new CardTile(stadium.Card, true, textScale, cache, art.GetValueOrDefault(stadium.Card.ArtworkKey), authorized, inspect),
                "stadium", stadium.OwnerId != model.ViewerId, "stadium");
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
            border.BorderBrush = Brush.Parse(target ? "#237BDD" : "#A8B4AA");
            border.BorderThickness = new Thickness(target ? 3 : 1);
            if (border.Child is TextBlock label)
            {
                label.Tag ??= label.Text;
                label.Text = (target ? "◎ " : "") + (string?)label.Tag;
            }
        }
    }
    public ImmutableArray<DropTarget> HitTargets(Point point, Func<DropTarget, bool>? eligible = null)
    {
        if (!new Rect(Bounds.Size).Contains(point)) return [];
        var candidates = TargetSnapshot.Where(t => eligible?.Invoke(t) != false).ToArray();
        var exact = candidates.Where(t => t.Bounds.Contains(point)).ToImmutableArray();
        return exact.Length > 0 ? exact : candidates.Where(t => t.Bounds.Inflate(24).Intersect(new Rect(Bounds.Size)).Contains(point)).ToImmutableArray();
    }

    private static Control Pile(string title, int count, string color, double scale) => new Border
    {
        Background = Brush.Parse(color), CornerRadius = new CornerRadius(5),
        Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { new TextBlock { Text = title, Foreground = Brushes.White, FontFamily = ClientFonts.Prose, FontSize = 10 * scale },
                new TextBlock { Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture), Foreground = Brushes.White, FontFamily = ClientFonts.Numbers, FontWeight = FontWeight.Black, FontSize = 14 * scale } } },
    };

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
            double x = item.Opponent ? 1 - zone.X : zone.X, y = item.Opponent ? 1 - zone.Y : zone.Y;
            var rect = new Rect(left + width * x - width * zone.W / 2, top + height * y - width * zone.H / 2, width * zone.W, width * zone.H);
            item.Control.Arrange(rect); snapshot.Add(new(item.Id, rect, item.Opponent));
        }
        LayoutSnapshot = snapshot.ToImmutable();
        TargetSnapshot = LayoutSnapshot.Where(p => _targets.ContainsKey(p.Id)).Select(p => new DropTarget(_targets[p.Id].Card, _targets[p.Id].Empty, p.Bounds)).ToImmutableArray();
        return finalSize;
    }
}
