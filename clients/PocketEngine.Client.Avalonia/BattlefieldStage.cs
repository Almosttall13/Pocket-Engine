using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public sealed record StagePlacement(string Id, Rect Bounds, bool Opponent);
public sealed record DropTarget(string? CardId, bool EmptyBench, Rect Bounds);

/// <summary>One player-half layout mirrored about stage center. Text stays upright.</summary>
public sealed class BattlefieldStage : Panel
{
    private readonly List<(Control Control, double X, double Y, double W, double H, bool Opponent, string Id)> _items = [];
    private readonly Dictionary<string, (string? Card, bool Empty)> _targets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Border> _emptySlots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _emptyEligibility = new(StringComparer.Ordinal);
    public ImmutableArray<StagePlacement> LayoutSnapshot { get; private set; } = [];
    public ImmutableArray<DropTarget> TargetSnapshot { get; private set; } = [];
    public int EligibleEmptyTargetCount { get; private set; }
    public Button EndTurnButton { get; }
    public Button? EnergyButton { get; }
    public BattlefieldStage(BattlefieldPresentation model, bool spanish, double textScale, ArtworkCache cache,
        IReadOnlyDictionary<string, ArtworkSource> art, Func<bool> authorized, Action<CardPresentation> inspect,
        Action? endTurn = null, Action? energyTarget = null, Action? emptyTarget = null, bool start = false)
    {
        Background = Brush.Parse("#E9E6DB");
        bool crowdedBench = Math.Max(model.Player.Bench.Length, model.Opponent.Bench.Length) > 3;
        void Add(Control control, double x, double y, double w, double h, bool opponent, string id)
        {
            Children.Add(control); _items.Add((control, opponent ? 1-x : x, opponent ? 1-y : y, w, h, opponent, id));
        }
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
                    Child = new TextBlock { Text = bench ? SceneText.L(spanish, "Bench", "Banca") : SceneText.L(spanish, "Active", "Activo"),
                        FontFamily = ClientFonts.Prose, FontSize = 10 * textScale, Foreground = Brush.Parse("#66736B"),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
                if (bench && !opponent) empty.PointerReleased += (_, e) => { if (authorized()) { emptyTarget?.Invoke(); e.Handled = true; } };
                return empty;
            }
            Add(Slot(board.Active, false), .5, crowdedBench ? .575 : .625, .29, crowdedBench ? .18 : .245, opponent, board.PlayerId + ":active");
            if (board.Active.Pokemon is { } active) _targets[board.PlayerId + ":active"] = (active.InstanceId, false);
            int n = board.Bench.Length;
            for (int i = 0; i < n; i++)
            {
                int columns = Math.Min(3, n), rows = (n + columns - 1) / columns;
                double width = .22;
                double y = rows == 1 ? .805 : .73 + (i / columns) * .13;
                string id = board.PlayerId + ":bench:" + i;
                var slot = Slot(board.Bench[i], true);
                Add(slot, .5 + (i % columns - (columns - 1) / 2d) * .28, y,
                    width, rows == 1 ? width * .95 : .15, opponent, id);
                if (board.Bench[i].Pokemon is { } benched) _targets[id] = (benched.InstanceId, false);
                else if (!opponent) { _targets[id] = (null, true); _emptySlots[id] = (Border)slot; }
            }
            Add(Pile(SceneText.L(spanish, "Deck", "Mazo"), board.DeckCount, "#385B72", textScale), .95, .54, .10, .16, opponent, board.PlayerId + ":deck");
            Add(Pile(SceneText.L(spanish, "Disc.", "Desc."), board.Discard.Length, "#727F74", textScale), .95, .66, .10, .16, opponent, board.PlayerId + ":discard");
            var energy = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 3 };
            var now = SceneText.Prose(SceneText.L(spanish, "Now", "Ahora"), 10 * textScale);
            energy.Children.Add(now);
            var current = SceneText.Name(SceneText.Energy(board.EnergyZone.Next, spanish), 11 * textScale); Grid.SetColumn(current, 1); energy.Children.Add(current);
            var next = SceneText.Prose(SceneText.L(spanish, "Next", "Próx."), 10 * textScale); Grid.SetRow(next, 1); energy.Children.Add(next);
            var preview = SceneText.Name(SceneText.Energy(board.EnergyZone.Preview, spanish), 11 * textScale); Grid.SetRow(preview, 1); Grid.SetColumn(preview, 1); energy.Children.Add(preview);
            if (crowdedBench)
            {
                var compact = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
                compact.Children.Add(SceneText.Prose(SceneText.L(spanish, "Now", "Ahora"), 10 * textScale));
                compact.Children.Add(SceneText.Name(SceneText.Energy(board.EnergyZone.Next, spanish), 10 * textScale));
                compact.Children.Add(SceneText.Prose(SceneText.L(spanish, "Next", "Próx."), 10 * textScale));
                compact.Children.Add(SceneText.Name(SceneText.Energy(board.EnergyZone.Preview, spanish), 10 * textScale));
                Add(compact, .68, .96, .62, .075, opponent, board.PlayerId + ":energy");
            }
            else Add(energy, .81, .94, .36, .13, opponent, board.PlayerId + ":energy");
            var points = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            points.Children.Add(SceneText.Prose(opponent ? SceneText.L(spanish, "Opponent", "Rival") : SceneText.L(spanish, "You", "Tú"), 11 * textScale));
            points.Children.Add(SceneText.Number(board.Points + (model.PointsToWin is { } target ? " / " + target : ""), 12 * textScale));
            Add(points, crowdedBench ? .17 : .21, .972, crowdedBench ? .32 : .38, .075, opponent, board.PlayerId + ":points");
            if (!board.StandingEffects.IsEmpty) points.Children.Add(CardTile.Marker("◆", board.StandingEffects.Length, textScale));
        }
        Board(model.Player, false); Board(model.Opponent, true);
        var backs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < Math.Min(5, model.Opponent.HandCount); i++) backs.Children.Add(new Border { Width = 12, Height = 23, CornerRadius = new CornerRadius(3), Background = Brush.Parse("#385B72"), BorderBrush = Brush.Parse("#F0EEDC"), BorderThickness = new Thickness(1) });
        backs.Children.Add(SceneText.Number(model.Opponent.HandCount.ToString(System.Globalization.CultureInfo.InvariantCulture), 12 * textScale));
        Add(backs, .5, .09, .27, .09, false, "opponent-hand-count");
        var end = EndTurnButton = new Button { Content = SceneText.Prose(start ? SceneText.L(spanish, "Start", "Comenzar") : SceneText.L(spanish, "End Turn", "Terminar"), 12 * textScale), IsEnabled = endTurn != null, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, MinHeight = 48, Padding = new Thickness(2, 0) };
        end.Click += (_, _) => { if (authorized()) endTurn?.Invoke(); };
        Add(end, .83, .42, .29, .15, false, "end-turn");
        if (energyTarget != null)
        {
            EnergyButton = new Button { Content = SceneText.Prose(SceneText.L(spanish, "Energy", "Energía"), 12 * textScale), MinHeight = 48, Padding = new Thickness(2, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            EnergyButton.Click += (_, _) => { if (authorized()) energyTarget(); };
            Add(EnergyButton, .17, .42, .29, .15, false, "attach-energy");
        }
        if (model.Stadium is { } stadium)
            Add(new CardTile(stadium.Card, true, textScale, cache, art.GetValueOrDefault(stadium.Card.ArtworkKey), authorized, inspect),
                .13, .58, .18, .16, stadium.OwnerId != model.ViewerId, "stadium");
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

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = Math.Min(availableSize.Width, availableSize.Height * .75);
        if (!double.IsFinite(width)) width = 360;
        foreach (var item in _items) item.Control.Measure(new Size(width * item.W, width * item.H));
        return new(width, width / .75);
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        double width = Math.Min(finalSize.Width, finalSize.Height * .75), height = width / .75;
        double left = (finalSize.Width - width) / 2, top = (finalSize.Height - height) / 2;
        var snapshot = ImmutableArray.CreateBuilder<StagePlacement>();
        foreach (var item in _items)
        {
            var rect = new Rect(left + width * item.X - width * item.W / 2, top + height * item.Y - width * item.H / 2, width * item.W, width * item.H);
            item.Control.Arrange(rect); snapshot.Add(new(item.Id, rect, item.Opponent));
        }
        LayoutSnapshot = snapshot.ToImmutable();
        TargetSnapshot = LayoutSnapshot.Where(p => _targets.ContainsKey(p.Id)).Select(p => new DropTarget(_targets[p.Id].Card, _targets[p.Id].Empty, p.Bounds)).ToImmutableArray();
        return finalSize;
    }
}
