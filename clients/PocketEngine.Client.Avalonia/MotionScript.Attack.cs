using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The parts of an attack and what follows it (Milestone 7 A3): the attack with its banner, the hit, healing and conditions, coins, a Knock Out and the points for it.
/// In a chain each card has to look as it did at that moment, so the cards are drawn from the plan's boards and change their picture on the way.
/// </summary>
internal sealed partial class MotionScript
{
    /// <summary>How wide the text of what happened to a card may be beside it, and how high above and below, in dp at the normal text size.</summary>
    private const double MarkSide = 56, MarkEnd = 24;
    private const double MarkFade = 250;
    /// <summary>How the attack's banner slopes, in degrees: its left side is lower.</summary>
    private const double Tilt = -5;
    /// <summary>How much time an attacker that nothing follows leaves for its energy, in milliseconds.</summary>
    private const double AfterLanding = 250;

    /// <summary>What the picture of each Pokémon that moves shows, by instance id.</summary>
    private readonly Dictionary<string, MotionPokemon> _looks = new(StringComparer.Ordinal);
    /// <summary>What is said about a card now, by its place, and when that is over by itself.</summary>
    private readonly Dictionary<MotionPlace, (MotionMover Mover, double Until)> _marks = [];
    /// <summary>The attacker while it is in the air.</summary>
    private (string Id, Point Centre, double Width, double Until)? _raised;

    /// <summary>
    /// How long a step has before the next one starts. Steps overlap a little, which suits cards that follow each other; the parts of an attack each begin only
    /// when the one before is over.
    /// </summary>
    private double Alone(int index) => index + 1 < _plan.Steps.Length ? _plan.Steps[index + 1].Start - _plan.Steps[index].Start : _plan.Steps[index].Time;

    // ----- A card as it is at a moment of the chain -----

    private static MotionPokemon? On(MotionBoard board, string? id) => id == null ? null : board.Sides.SelectMany(s => s.Spots).FirstOrDefault(p => p?.Id == id);
    private static MotionPlace? PlaceOf(MotionBoard board, string? id)
    {
        foreach (var side in board.Sides) if (side.SpotOf(id) is var spot and >= 0) return new(MotionPlaceKind.Spot, side.PlayerId, spot);
        return null;
    }
    private static bool Same(MotionPokemon a, MotionPokemon b) => a.DefinitionKey == b.DefinitionKey && a.MaxHp == b.MaxHp && a.Damage == b.Damage
        && a.Energy.SequenceEqual(b.Energy) && a.Tools.SequenceEqual(b.Tools) && a.Statuses.SequenceEqual(b.Statuses);

    /// <summary>A Pokémon as it is on one of the plan's boards; as either published board has it when it is not on that one.</summary>
    private CardPresentation? CardAt(string? id, MotionBoard board)
    {
        var known = InPlay(_next).Concat(InPlay(_shown)).Where(c => c.InstanceId == id).ToArray();
        if (id == null || On(board, id) is not { } pokemon) return known.FirstOrDefault();
        if (known.FirstOrDefault(c => Same(MotionPokemon.Of(c), pokemon)) is { } drawn) return drawn;
        // The board that was on screen comes first: the new one may already show what a later step does.
        var card = known.LastOrDefault(c => c.DefinitionKey == pokemon.DefinitionKey)
            ?? (Known(_next).Concat(Known(_shown)).Concat(_next.Events.Moments.Select(m => m.Card).OfType<CardPresentation>()).FirstOrDefault(c => c.DefinitionKey == pokemon.DefinitionKey) is { } copy
                ? copy with { InstanceId = id } : known.FirstOrDefault());
        if (card == null) return null;
        var tools = InPlay(_next).Concat(InPlay(_shown)).SelectMany(c => c.Face?.Tools ?? []).DistinctBy(t => t.DefinitionKey).ToDictionary(t => t.DefinitionKey, StringComparer.Ordinal);
        ImmutableArray<ToolFacePresentation> attached = [.. pokemon.Tools.Select(key => tools.GetValueOrDefault(key)).OfType<ToolFacePresentation>()];
        return card with
        {
            MaxHp = pokemon.MaxHp ?? card.MaxHp, Damage = pokemon.Damage, StatusConditions = pokemon.Statuses, AttachedTools = [.. attached.Select(t => t.Name)],
            AttachedEnergy = card.AttachedEnergy.Order().SequenceEqual(pokemon.Energy) ? card.AttachedEnergy : pokemon.Energy,
            Face = card.Face is { } face ? face with { Tools = attached } : null,
        };
    }

    /// <summary>
    /// Every Pokémon that a step leaves another way than its picture shows gets a new one: at the start of a step that is about that Pokémon, and otherwise once what
    /// changes it has arrived. The last step needs none, because the published board is drawn then.
    /// </summary>
    private void Refresh(MotionStep step, MotionBoard was, int index)
    {
        bool now = step.Kind is MotionKind.Hit or MotionKind.Heal or MotionKind.Status or MotionKind.Cure or MotionKind.Switch or MotionKind.Promote || step.Time <= 0;
        double at = now ? step.Start : step.End;
        foreach (var side in step.After.Sides)
            foreach (var pokemon in side.Spots.OfType<MotionPokemon>())
            {
                if ((_looks.TryGetValue(pokemon.Id, out var seen) ? seen : On(was, pokemon.Id)) is not { } look || Same(look, pokemon)) continue;
                // The marker of a condition that ends fades on the picture that has it; the next picture is without it.
                double changes = EndsConditions(step, look, pokemon, index) ?? at;
                if (changes >= Length - 1) continue;
                if (CardAt(pokemon.Id, step.After) is not { } card || PlaceOf(step.After, pokemon.Id) is not { } place) continue;
                if (!_cards.TryGetValue(pokemon.Id, out var mover)) { GetsConditions(step, look, pokemon, FaceOf(OnBoard(card, changes, Spot(place)).Content)); continue; }
                var tile = CardTile.BoardCard(card, _table.TextScale, _table.Artwork, _table.Art(card), _table.Art, Authorized, _table.Spanish);
                _cues.Add((changes, mover.Becomes(changes, tile, () => MotionMover.Drawn(tile))));
                GetsConditions(step, look, pokemon, FaceOf(tile));
                _looks[pokemon.Id] = pokemon;
            }
    }

    // ----- What is said on a card -----

    private IEnumerable<CardMomentPresentation> Moments(MotionStep step) => _next.Events.Moments.Where(m => step.Events.Contains(m.EventSequence));
    /// <summary>From <paramref name="time"/> on, the table counts this moment as shown.</summary>
    private void Played(double time, CardMomentPresentation moment) => _cues.Add((time, () => _table.Feedback.Queue.Played(_next.SessionId, moment)));

    /// <summary>The damage, healing or coins of a step on a card.</summary>
    private void Mark(MotionStep step, string id, int index)
    {
        if (PlaceOf(step.After, id) is not { } place) return;
        CardMomentPresentation[] moments = [.. Moments(step).Where(m => m.InstanceId == id && m.Kind is CardMomentKind.Hit or CardMomentKind.Heal)];
        if (moments.Length == 0) return;
        double at = step.Start, gone = Told(step, index), time = gone - at; var centre = Spot(place).Center;
        EndMark(place, at);
        var mover = Marker(moments, place); double width = mover.Content.Width;
        if (_reduced) mover.Appear(at, centre, width, 0).Fade(at, at + time * .15, 1);
        else mover.Appear(at, centre, width * .4, 0).Fade(at, at + time * .1, 1).To(at + time * .28, centre, width, new BackEaseOut()).Stay(at + time * .8).To(gone, centre, width * 1.12, new CubicEaseOut());
        mover.Fade(at + time * .8, gone, 0);
        if (!_reduced && moments.Any(m => m.Kind == CardMomentKind.Heal)) Sparkles(Spot(place), at, time);
        // Shown to its end here: the board at rest does not repeat it.
        foreach (var moment in moments) Played(at, moment);
    }
    private void Mark(CardMomentPresentation moment, MotionPlace place, Point centre, double at)
    {
        EndMark(place, at);
        var mover = Marker([moment], place); double width = mover.Content.Width;
        if (_reduced) mover.Appear(at, centre, width, 0).Fade(at, at + 120, 1);
        else mover.Appear(at, centre, width * .6, 0).Fade(at, at + 90, 1).To(at + 220, centre, width, new BackEaseOut());
        Marked(mover, moment, place, at);
    }
    private MotionMover Marker(IReadOnlyList<CardMomentPresentation> moments, MotionPlace place)
    {
        double scale = _table.TextScale; var slot = Spot(place);
        var mover = Add(new(_table.Feedback.Mark(moments), new Size(slot.Width + 2 * MarkSide * scale, slot.Height + 2 * MarkEnd * scale)) { LiesOnCard = true });
        mover.Root.ZIndex = 3;
        return mover;
    }
    private void Marked(MotionMover mover, CardMomentPresentation moment, MotionPlace place, double at)
    {
        _marks[place] = (mover, at + _table.Feedback.Queue.Timings.Moment.TotalMilliseconds);
        Played(at, moment);
    }
    /// <summary>What is said about the card at a place is over at <paramref name="time"/>, or by itself before that. What is still up at the end goes on over the board.</summary>
    private void EndMark(MotionPlace place, double time)
    {
        if (!_marks.Remove(place, out var mark)) return;
        double fade = Math.Min(mark.Until - MarkFade, time);
        if (fade < Length) mark.Mover.Fade(fade, fade + (time < mark.Until - MarkFade ? 100 : MarkFade), 0);
    }

    // ----- The attack -----

    /// <summary>
    /// The attacker jumps up and slowly turns, while a banner with the name of its attack goes through below it, and falls back. It stays up while its coins are
    /// flipped, so that it lands as the attack hits. Recovery coins are the Checkup's, after the attack.
    /// </summary>
    private void Attack(MotionStep step, MotionBoard was, int index)
    {
        if (step.Cards.FirstOrDefault() is not { } id || CardAt(id, was) is not { } attacker || PlaceOf(was, id) is not { } place) return;
        double at = step.Start, landing = at + Alone(index), pace = Alone(index) / 1570;
        for (int i = index + 1; i < _plan.Steps.Length && _plan.Steps[i].Kind == MotionKind.Coins && !Moments(_plan.Steps[i]).Any(m => m.RecoveryFrom != null); i++) landing = _plan.Steps[i].Start + Alone(i);
        // With nothing after it, it lands early enough for its energy to be seen.
        if (!_reduced) landing = Math.Min(landing, Length - AfterLanding * pace);
        double u = Math.Min(Alone(index), landing - at) / 1570;
        var slot = Spot(place); var raised = slot.Center - new Point(0, 16); double wide = slot.Width * 1.35, falls = landing - 150 * u;
        if (!_reduced)
        {
            var card = OnBoard(attacker, at, slot);
            card.Root.ZIndex = 1;
            card.Lift(at, at + 220 * u, 1).To(at + 220 * u, raised, wide, new CubicEaseOut()).Stay(falls)
                .Lift(falls, landing, 0, new CubicEaseIn()).To(landing, slot.Center, slot.Width, new CubicEaseIn());
            card.Turned(at, at + 180 * u, 0, -14).Turned(at + 180 * u, falls, -14, 14).Turned(falls, landing, 14, 0);
            _cues.Add((landing, () => card.Root.ZIndex = 0));
            _raised = (id, raised, wide, landing);
        }

        string? row = _next.Events.Table.FirstOrDefault(e => step.Events.Contains(e.EventSequence))?.RowId;
        var attack = attacker.Face is { } face ? face.Attacks.Concat(face.GrantedAttacks).FirstOrDefault(a => a.Id == row) : null;
        if (!_reduced) FromSides(slot, ColorOf(attack, attacker, Power), landing, Power.Attack.Time * pace);
        string name = attacker.Face?.Name ?? attacker.Name;
        double height = 36 + 48 * Large, across = Middle.X * 2; var size = new Size(across * 1.1, height);
        var banner = Add(new(AttackBanner.Create(attack?.Name, name, AttackBanner.TypeOf(attacker), size, across), size));
        banner.Root.ZIndex = 3; // over what is still said on the cards, as the other banners
        // Just below the raised card, rising to the right, so that the card stays in view. Never off the bottom of the table.
        double y = raised.Y + slot.Height * 1.35 / 2 + Math.Tan(-Tilt * Math.PI / 180) * wide / 2 + height / 2;
        // With reduced motion there is nothing to wait for before it, or to see after it.
        double sets = _reduced ? 0 : 220, leaves = _reduced ? 1370 : 1220;
        Through(banner, new Point(Middle.X, Math.Min(y, Middle.Y * 2 - height * .6)), at + sets * u, 200 * u, at + leaves * u, Tilt);
    }

    /// <summary>Each Pokémon that is hit shakes, with the damage on it. Its HP drops once that is gone.</summary>
    private void Hit(MotionStep step, int index)
    {
        double time = (Told(step, index) - step.Start) * .55;
        foreach (string id in step.Cards)
        {
            if (CardAt(id, step.After) is not { } target || PlaceOf(step.After, id) is not { } place) continue;
            if (!_reduced) OnBoard(target, step.Start, Spot(place)).Shake(step.Start, time);
            Mark(step, id, index);
        }
    }

    /// <summary>The KO stamp comes down on the card, the card shrinks away, and appears again over the pile it goes to.</summary>
    private void KnockOut(MotionStep step, MotionBoard was, int index)
    {
        if (step.Cards.FirstOrDefault() is not { } id || CardAt(id, was) is not { } pokemon || PlaceOf(was, id) is not { } place || step.Moves.FirstOrDefault(m => m.Card?.Id == id) is not { } move) return;
        double at = step.Start, u = Alone(index) / 1030; var slot = Spot(place); double size = Math.Min(56 * _table.TextScale, slot.Width);
        EndMark(place, at);
        var text = SceneText.Number(_table.T("moment-ko"), 22); text.Foreground = ClientTheme.Brush("knockoutInk"); text.HorizontalAlignment = HorizontalAlignment.Center; text.VerticalAlignment = VerticalAlignment.Center;
        var stamp = Add(new(new Border { Name = "motion_ko", Background = ClientTheme.Brush("knockout"), CornerRadius = new CornerRadius(8), Child = text }, new Size(56, 30)));
        stamp.Root.ZIndex = 2;
        foreach (var moment in Moments(step).Where(m => m.Kind == CardMomentKind.Knockout)) Played(at, moment);
        if (_reduced) { FadeKnockedOut(move, stamp, slot.Center, size, at, Alone(index)); return; }
        var card = OnBoard(pokemon, at, slot); card.Lands = null;
        stamp.Appear(at, slot.Center, size * 2.6, .2).Fade(at, at + 90 * u, 1).To(at + 180 * u, slot.Center, size, new CubicEaseIn()).Stay(at + 630 * u).Fade(at + 630 * u, at + 780 * u, 0);
        card.Stay(at + 430 * u).To(at + 630 * u, slot.Center, 1, new CubicEaseIn()).Fade(at + 629 * u, at + 630 * u, 0);
        // Where its cards went: the event says so, and a hand is not a pile.
        bool own = move.To.Kind == MotionPlaceKind.Hand && !Theirs(move.To.PlayerId);
        var (pile, width) = own && InHand(_to, id) is { } hand ? (hand.Centre, hand.Width) : Place(move.To);
        Beam(slot, pile, at + 630 * u, Power.Beam.Time * u);
        double above = move.To.Kind == MotionPlaceKind.Hand && !own ? -26 : 26;
        card.To(at + 780 * u, pile - new Point(0, above), slot.Width * .8).Fade(at + 780 * u, at + 820 * u, 1).To(at + 1030 * u, pile, width, new CubicEaseIn()).Fade(at + 1000 * u, at + 1030 * u, 0);
    }

    /// <summary>A banner with the player's name and a space for each point: the new ones glow and are filled one after another, and the score bar follows.</summary>
    private void Point(MotionStep step, MotionBoard was, int index)
    {
        if (step.Player is not { } player || was.Side(player) is not { } before || step.After.Side(player) is not { } after) return;
        int gained = after.Points - before.Points; int? target = _next.PointsToWin ?? _next.Table?.PointsToWin; bool theirs = Theirs(player);
        void Score(double time) => _cues.Add((time, () => _table.Table.Stage?.ShowPoints(player, after.Points, target, theirs)));
        if (gained <= 0) { Score(step.Start); return; }
        double at = step.Start, u = Alone(index) / (1000 + 370 * gained), filled = at + (200 + 370 * gained) * u, leaves = filled + 600 * u;
        // The turn banner comes in behind this one. The bright table seen between two dark banners, for less than a tenth of a second, would be a flash.
        if (!_reduced && index + 1 < _plan.Steps.Length && _plan.Steps[index + 1] is { Kind: MotionKind.Turn, Time: > 0 } turn) leaves = Math.Max(leaves, turn.Start);
        // As on the score bar: more than ten spaces, or none, are a number.
        var pips = new StackPanel { Name = "motion_points", Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
        if (target is > 0 and <= 10)
            for (int i = 0; i < target; i++)
            {
                var glow = new Ellipse { Width = 34, Height = 34, Opacity = MotionMover.Unseen, Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Color.FromRgb(255, 214, 64), .55), new GradientStop(Color.FromArgb(0, 255, 214, 64), 1) } } };
                var gold = new Ellipse { Width = 22, Height = 22, Fill = Brushes.Gold, Opacity = i < before.Points ? 1 : MotionMover.Unseen };
                pips.Children.Add(new Grid { Width = 34, Height = 34, Children = { glow, new Ellipse { Width = 24, Height = 24, Stroke = ClientTheme.Brush("pointLine"), StrokeThickness = 2 }, gold } });
                if (i < before.Points || i >= after.Points) continue;
                double lit = at + (200 + 370 * (i - before.Points)) * u;
                _cues.Add((lit + 250 * u, () => gold.Opacity = 1));
                if (!_reduced) { _cues.Add((lit, () => glow.Opacity = 1)); _cues.Add((lit + 370 * u, () => glow.Opacity = 0)); }
            }
        else
        {
            TextBlock count = Line(before.Points.ToString(CultureInfo.InvariantCulture), 26, "hudInk"); pips.Children.Add(count);
            _cues.Add((filled, () => count.Text = after.Points.ToString(CultureInfo.InvariantCulture)));
        }
        var banner = Banner([Line(player, 20, "hudInk"), target is > 0 and <= 10 ? new Viewbox { Height = 34 * Large, Child = pips } : pips], 1);
        Through(banner.Mover, Middle, at, 200 * u, leaves, 0);
        string said = string.Format(CultureInfo.InvariantCulture, _table.T(gained == 1 ? "moment-point" : "moment-points"), gained);
        double wide = Math.Min(Middle.X * 2 - 24, 220 * Large);
        var plus = Add(new(new Border { Background = ClientTheme.Brush("hud"), CornerRadius = new CornerRadius(22), Padding = new Thickness(14, 4), Child = Fitted(Line(said, 28, "hudInk")) }, new Size(wide, 48 * Large)));
        plus.Root.ZIndex = 3;
        var over = Middle - new Point(0, banner.Height / 2 + 36 * Large);
        if (_reduced) plus.Appear(filled, over, wide, 0).Fade(filled, filled + 150 * u, 1).Fade(leaves, leaves + 200 * u, 0);
        else plus.Appear(filled, over, wide * .4, 0).Fade(filled, filled + 80 * u, 1).To(filled + 150 * u, over, wide, new BackEaseOut()).Stay(leaves)
            .To(leaves + 200 * u, over + new Point(Middle.X * 2, 0), wide, new CubicEaseIn());
        Score(filled + 800 * u); // also when the banner stays for the next one: the bar has it when that one is there
    }

    // ----- Banners -----

    /// <summary>How large the banners are: as the player's text, and larger on a table with more room than a phone's.</summary>
    private double Large => _table.TextScale * Math.Clamp(Math.Min(Middle.X * 2 / 412, Middle.Y * 2 / 720), 1, 1.8);
    private TextBlock Line(string text, double size, string ink)
    {
        var line = SceneText.Name(text, size * Large);
        line.Foreground = ClientTheme.Brush(ink); line.HorizontalAlignment = HorizontalAlignment.Center; line.VerticalAlignment = VerticalAlignment.Center; line.TextTrimming = TextTrimming.None;
        return line;
    }
    /// <summary>Text that gets smaller where it does not fit, and is never cut.</summary>
    private static Viewbox Fitted(Control child) => new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = child };

    /// <summary>A bar across the table, <paramref name="reach"/> times as long as the table is wide.</summary>
    private (MotionMover Mover, double Height) Banner(Control[] lines, double reach, string surface = "hud")
    {
        double height = 36 + 48 * Large, across = Middle.X * 2;
        var column = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center }; column.Children.AddRange(lines);
        var mover = Add(new(new Border { Name = "motion_banner", Background = ClientTheme.Brush(surface), Child = new Border { Width = Math.Max(0, across - 32), Child = Fitted(column) } }, new Size(across * reach, height)));
        mover.Root.ZIndex = 3; // over what is still said on the cards, which was written before it
        return (mover, height);
    }
    /// <summary>In from the left along its own slope, a while at <paramref name="centre"/>, and out to the right. With reduced motion it fades in and out there.</summary>
    private void Through(MotionMover banner, Point centre, double at, double time, double leaves, double tilt)
    {
        double angle = tilt * Math.PI / 180, length = banner.Content.Width;
        if (_reduced) { banner.Appear(at, centre, length, 0, tilt).Fade(at, at + time, 1).Fade(leaves, leaves + time, 0); return; }
        var away = new Point(length * 1.05 * Math.Cos(angle), length * 1.05 * Math.Sin(angle));
        banner.Appear(at, centre - away, length, angle: tilt).To(at + time, centre, length, new CubicEaseOut(), tilt);
        banner.To(leaves, centre, length, new LinearEasing(), tilt).To(leaves + time, centre + away, length, new CubicEaseIn(), tilt);
    }
}
