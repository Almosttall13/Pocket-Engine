using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.VisualTree;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The match moments (Milestone 9 E2): coins that flip and land, the banner and glow of an Ability, whose turn it is, HP that is counted, and the markers of
/// Special Conditions. Colors and amounts come from <see cref="MotionEffects"/>. With reduced motion coins and markers fade in and numbers change at once.
/// </summary>
internal sealed partial class MotionScript
{
    /// <summary>Room between a card and the banner of its Ability, in dp.</summary>
    private const double BannerGap = 12;
    /// <summary>The markers of conditions that come in, and when.</summary>
    private readonly List<(Control Marker, MarkerEntrance Enter, double From, double Until)> _entering = [];

    private readonly List<(MotionMover Coin, double Lands)> _flipped = [];
    /// <summary>The coins that fly, and when each has landed; for checks.</summary>
    public IReadOnlyList<(MotionMover Coin, double Lands)> Flipped => _flipped;

    private static CardFace? FaceOf(Control picture) => (picture as CardTile ?? (picture as Panel)?.Children.OfType<CardTile>().FirstOrDefault())?.Face;
    /// <summary>The part of a step before the next one starts, or that much of the last step.</summary>
    private double Clear(MotionStep step, int index) => Math.Min(Alone(index), step.Time * .9);

    // ----- Coins -----

    /// <summary>
    /// Each coin flips in the air and lands beside the ones before it. Until it lands it shows a side that says nothing. Once all have, the marker that also a board
    /// at rest shows takes their place, with the count and what it led to.
    /// </summary>
    private void Toss(MotionStep step, int index)
    {
        foreach (var moment in Moments(step).Where(m => m.Kind == CardMomentKind.Coins))
        {
            // Coins with no card in play behind them, such as a Trainer's, are shown on that player's Active Spot.
            var place = PlaceOf(step.After, moment.InstanceId) ?? new(MotionPlaceKind.Spot, moment.PlayerId);
            var centre = _raised is { } raised && raised.Id == moment.InstanceId && raised.Until > step.Start ? raised.Centre : Spot(place).Center;
            int count = moment.Coins.Length;
            if (_reduced || count == 0) { Mark(moment, place, centre, step.Start); continue; }
            EndMark(place, step.Start);
            var time = _styles[MotionKind.Coins].Time; double whole = time.For(count), u = (Clear(step, index) - step.Rest) / whole;
            double flight = time.First * u, gap = count > 1 ? (whole - time.First) / (count - 1) * u : 0, landed = step.Start + whole * u;
            var mark = Marker(moment, place);
            // Laid out now, because the coins have to land exactly where it has them.
            mark.Root.Measure(Size.Infinity); mark.Root.Arrange(new Rect(mark.Root.DesiredSize));
            var spots = mark.Content.GetVisualDescendants().OfType<Control>().Where(c => c.Name is "coin_heads" or "coin_tails").ToArray();
            for (int i = 0; i < count; i++)
                Flip(moment.Coins[i], centre + (spots[i].TranslatePoint(new Point(spots[i].Bounds.Width / 2, spots[i].Bounds.Height / 2), mark.Root)!.Value - mark.Root.Bounds.Center),
                    step.Start + i * gap, flight, landed);
            mark.Appear(landed, centre, mark.Content.Width);
            Marked(mark, moment, place, landed);
        }
    }
    private void Flip(bool heads, Point spot, double at, double flight, double until)
    {
        var effect = _styles.Effects.Coin; double size = 26 * _table.TextScale, lands = at + flight;
        var side = new Grid
        {
            Name = "coin_turning",
            Children =
            {
                new Ellipse { Fill = Brush.Parse(effect.Color), Stroke = ClientTheme.Brush("coinLine"), StrokeThickness = 1.5 },
                new Ellipse { Margin = new Thickness(size * .2), Stroke = ClientTheme.Brush("coinLine"), StrokeThickness = 1.5, Opacity = .6 },
            },
        };
        var result = _table.Feedback.Coin(heads); result.Opacity = MotionMover.Unseen;
        var coin = Add(new(new Panel { Name = "motion_coin", Children = { result, side } }, new Size(size, size)));
        coin.Root.ZIndex = 3; _flipped.Add((coin, lands));
        var top = spot - new Point(0, Math.Clamp(spot.Y - size, 0, effect.Height * _table.TextScale));
        coin.Appear(at, spot, size * .5, 0).Fade(at, at + flight * .12, 1).To(at + flight * .45, top, size * 1.7, new CubicEaseOut()).To(lands, spot, size, new CubicEaseIn());
        coin.Turned(at, lands, 0, 360 * effect.Turns);
        coin.Stay(until).Fade(until, until + 1, 0);
        _cues.Add((lands, () => { side.Opacity = 0; result.Opacity = 1; }));
    }

    // ----- Abilities and turns -----

    /// <summary>The Pokémon glows while a banner beside it names its Ability and it.</summary>
    private void Ability(MotionStep step, MotionBoard was, int index)
    {
        if (step.Cards.FirstOrDefault() is not { } id || CardAt(id, was) is not { } pokemon || PlaceOf(was, id) is not { } place) return;
        double at = step.Start, time = Alone(index), u = time / 1000; var slot = Spot(place);
        Glow(slot, _styles.Effects.Glow.Color, at, at + time);
        string? row = _next.Events.Table.FirstOrDefault(e => step.Events.Contains(e.EventSequence))?.RowId;
        string name = pokemon.Face?.Name ?? pokemon.Name;
        var ability = pokemon.Face?.Abilities.FirstOrDefault(a => a.Id == row);
        var (banner, height) = Banner(ability == null ? [Line(name, 26, "hudInk")] : [Line(ability.Name, 26, "hudInk"), Line(name, 14, "hudMuted")], 1);
        // Below the card, or above it where there is no room, so that the card stays in view.
        double below = slot.Bottom + BannerGap + height / 2;
        Through(banner, new Point(Middle.X, below + height / 2 <= Middle.Y * 2 ? below : slot.Y - BannerGap - height / 2), at, 160 * u, at + 840 * u, 0);
    }

    /// <summary>Whose turn it is. The first card is drawn while the banner is still there.</summary>
    private void Turn(MotionStep step)
    {
        bool theirs = Theirs(step.Player); double u = step.Time / 700.0;
        var banner = Banner([Line(_table.T(theirs ? "turn-banner-opponent" : "turn-banner-you"), 28, theirs ? "hudInk" : "primaryInk")], 1, theirs ? "hud" : "primary").Mover;
        Through(banner, Middle, step.Start, 150 * u, step.Start + 550 * u, 0);
    }

    /// <summary>Light around a card, which comes and goes once. The card itself is not covered.</summary>
    private void Glow(Rect slot, string color, double at, double until)
    {
        double reach = _styles.Effects.Glow.Reach, time = until - at; var light = Color.Parse(color);
        var ring = new Border { Name = "motion_glow", Margin = new Thickness(reach * 2), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(2.5), BorderBrush = new SolidColorBrush(light),
            BoxShadow = new BoxShadows(new BoxShadow { Blur = reach, Spread = reach * .35, Color = light }) };
        var size = slot.Size.Inflate(new Thickness(reach * 2));
        Add(new(new Panel { Children = { ring } }, size)).Appear(at, slot.Center, size.Width, 0).Fade(at, at + time * .3, 1).Fade(until - time * .35, until, 0);
    }

    // ----- HP -----

    /// <summary>The HP on a card that is hit or healed goes from the old number to the new one, which its new picture would otherwise show at once.</summary>
    private void CountHp(MotionStep step, MotionBoard was, int index)
    {
        if (_reduced || step.Kind is not (MotionKind.Hit or MotionKind.Heal) || step.Time <= 0) return;
        foreach (string id in step.Cards)
        {
            if (On(was, id) is not { MaxHp: { } maxBefore } before || On(step.After, id) is not { MaxHp: { } maxAfter } after || before.Damage == after.Damage
                || !_cards.TryGetValue(id, out var mover) || FaceOf(mover.Shows(step.Start)) is not { } face || face.Card?.Damage != after.Damage) continue;
            int from = Math.Max(0, maxBefore - before.Damage), to = Math.Max(0, maxAfter - after.Damage), steps = _styles.Effects.Count;
            face.ShowHp(from, before.Damage);
            for (int i = 1; i <= steps; i++)
            {
                double share = i / (double)steps;
                int hp = (int)Math.Round(from + (to - from) * share), damage = (int)Math.Round(before.Damage + (after.Damage - before.Damage) * share);
                _cues.Add((step.Start + Clear(step, index) * .85 * share, () => face.ShowHp(hp, damage)));
            }
        }
    }

    // ----- Special Conditions -----

    /// <summary>The conditions a Pokémon gets in a step: each marker comes in in its own way, with a glow in its color.</summary>
    private void GetsConditions(MotionStep step, MotionPokemon was, MotionPokemon now, CardFace? face)
    {
        if (step.Kind != MotionKind.Status || step.Time <= 0) return;
        foreach (var condition in now.Statuses.Except(was.Statuses))
        {
            var effect = _styles.Effects.Conditions[condition];
            if (PlaceOf(step.After, now.Id) is { } place) Glow(Spot(place), effect.Color, step.Start, step.End);
            if (face?.ConditionMarker(condition) is not { } marker) continue;
            marker.Opacity = MotionMover.Unseen;
            _entering.Add((marker, effect.Enter, step.Start, step.End));
        }
    }
    /// <summary>The markers of conditions that end fade on the picture on the table now.</summary>
    /// <returns>When the next picture may take its place; null when no condition ends, or another one comes in its place.</returns>
    private double? EndsConditions(MotionStep step, MotionPokemon was, MotionPokemon now, int index)
    {
        if (step.Kind != MotionKind.Status || step.Time <= 0 || now.Statuses.Except(was.Statuses).Any()) return null;
        double until = step.Start + Clear(step, index);
        var face = _cards.TryGetValue(now.Id, out var mover) ? FaceOf(mover.Shows(step.Start)) : _table.Table.Stage?.TileOf(now.Id)?.Face;
        foreach (var condition in was.Statuses.Except(now.Statuses))
            if (face?.ConditionMarker(condition) is { } marker) _fading.Add((marker, step.Start, until));
        return until;
    }
    private void MoveMarkers(double time)
    {
        for (int i = _entering.Count - 1; i >= 0; i--)
        {
            var (marker, enter, from, until) = _entering[i];
            if (time < from) continue;
            double share = Math.Clamp((time - from) / (until - from), 0, 1), left = 1 - share;
            marker.Opacity = Math.Min(1, share * 3);
            if (share >= 1) { marker.RenderTransform = null; _entering.RemoveAt(i); continue; }
            if (_reduced) continue;
            double size = Math.Max(1, marker.Bounds.Width), grown = new BackEaseOut().Ease(share), wave = Math.Sin(share * Math.PI * 4) * left;
            marker.RenderTransform = new MatrixTransform(enter switch
            {
                MarkerEntrance.Flicker => Matrix.CreateScale(grown, grown * (1 + .5 * wave)),
                MarkerEntrance.Rise => Matrix.CreateScale(grown, grown) * Matrix.CreateTranslation(0, size * left),
                MarkerEntrance.Jolt => Matrix.CreateScale(grown, grown) * Matrix.CreateTranslation(size * .4 * wave, 0),
                MarkerEntrance.Spin => Matrix.CreateRotation(-2 * Math.PI * left) * Matrix.CreateScale(grown, grown),
                _ => Matrix.CreateScale(1 + 1.2 * left, 1 + 1.2 * left),
            });
        }
    }
}
