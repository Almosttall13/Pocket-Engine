using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>The start of a match (Milestone 7 A4): the decks are shuffled, the opening hands dealt, the opponent's cards laid face down, and both boards turned up.</summary>
internal sealed partial class MotionScript
{
    /// <summary>The opponent's cards an earlier step laid face down, by the slot they lie in.</summary>
    private readonly Dictionary<string, MotionMover> _faceDown = new(StringComparer.Ordinal);

    /// <summary>A few cards come out of the deck to either side and go back in, twice. For both players at once before the deal.</summary>
    private void Shuffle(MotionStep step)
    {
        if (step.Time <= 0) return;
        string[] players = step.Player is { } one ? [one] : [_next.Player.PlayerId, _next.Opponent.PlayerId];
        double beat = step.Time / 4.0;
        foreach (string player in players)
        {
            var deck = Placed(player + ":deck");
            if (deck.Width <= 0) continue;
            for (int i = 0; i < 4; i++)
            {
                var side = new Vector((i % 2 == 0 ? -1 : 1) * deck.Width * (.3 + .12 * i), (i - 1.5) * 3);
                var card = Back(deck.Width).Appear(step.Start, deck.Center, deck.Width);
                for (int turn = 0; turn < 2; turn++)
                    card.To(step.Start + (2 * turn + 1) * beat, deck.Center + side, deck.Width, new CubicEaseOut(), side.X > 0 ? 7 : -7)
                        .To(step.Start + (2 * turn + 2) * beat, deck.Center, deck.Width, new CubicEaseIn());
                card.Fade(step.End - 1, step.End, 0);
            }
        }
    }

    /// <summary>The opening hands: a card for each player in turn. The player's own turn face up on the way.</summary>
    private void Deal(MotionStep step)
    {
        if (step.Time <= 0) return;
        double travel = Travel(step);
        var own = step.Moves.Where(m => !Theirs(m.To.PlayerId)).ToArray();
        for (int i = 0; i < own.Length; i++)
        {
            double at = step.Start + Later(step, i, own.Length); string? id = own[i].Card?.Id;
            var home = (id == null ? null : InHand(_to, id)) ?? (Place(own[i].To).Centre, HandWidth, 0);
            var (deck, width) = Place(own[i].From);
            var mover = Find(own[i].Card) is { } card ? TwoSided(HandTile(card), new Size(HandWidth, HandWidth * HandFan.CardAspect), Stretch.Fill, at, travel) : Back(HandWidth);
            mover.Appear(at, deck, width).To(at + travel, home.Centre, home.Width, new CubicEaseOut(), home.Angle);
            if (id != null) { mover.Lands = id; _cards[id] = mover; }
        }
        foreach (var move in step.Moves.Where(m => Theirs(m.To.PlayerId)))
        {
            var (deck, width) = Place(move.From);
            for (int i = 0; i < move.Count; i++)
            {
                double at = step.Start + Later(step, i, move.Count);
                var home = InTheirHand(i, move);
                var back = Back(home.Width); Dealt(back, i);
                back.Appear(at, deck, width).To(at + travel, home.Centre, home.Width, new CubicEaseOut(), home.Angle);
            }
        }
    }
    /// <summary>How long a card takes from the deck to a hand in the deal, and how long after its start the one with this index leaves.</summary>
    private static double Travel(MotionStep step) => step.Time * .45;
    private static double Later(MotionStep step, int index, int count) => count < 2 ? 0 : index * (step.Time - Travel(step)) / (count - 1);

    /// <summary>The opponent's opening Pokémon go from their hand to their places, face down.</summary>
    private void LayFaceDown(MotionStep step)
    {
        if (step.Time <= 0) return;
        foreach (var move in step.Moves)
        {
            double travel = move.Count < 2 ? step.Time : step.Time * .65; var (hand, width) = Place(move.From);
            for (int i = 0; i < move.Count; i++)
            {
                double at = step.Start + (move.Count < 2 ? 0 : i * (step.Time - travel) / (move.Count - 1));
                if (BackIn(move.To with { Spot = move.To.Spot + i }) is not { } back) continue;
                var (mover, centre, wide) = back;
                mover.Appear(at, hand, width).Lift(at, at + travel * .4, .8).Lift(at + travel * .4, at + travel, 0).To(at + travel, centre, wide, new SineEaseInOut());
            }
        }
    }
    /// <summary>The dealt cards the opponent lays down again in the same plan: their hand has no place for those.</summary>
    private readonly Queue<MotionMover> _laid = [];
    private void Dealt(MotionMover back, int index) { if (_to.Find(GeometryIds.OpponentBack(index)) == null) _laid.Enqueue(back); }

    /// <summary>A card back as the board draws one in a slot, and where it lies there.</summary>
    private (MotionMover Mover, Point Centre, double Width)? BackIn(MotionPlace place)
    {
        var slot = Spot(place);
        if (slot.Width <= 0) return null;
        double width = Math.Min(slot.Width, slot.Height / OpponentHandFan.BackAspect);
        var mover = _faceDown[SlotId(place)] = !_reduced && _laid.TryDequeue(out var dealt) ? dealt : Back(width);
        return (mover, slot.Center, width);
    }

    /// <summary>Every card that lies face down turns over where it is, all at once.</summary>
    private void Reveal(MotionStep step)
    {
        if (step.Time <= 0) return;
        _cues.Add((step.Start, () => _table.Feedback.Announce(_next)));
        foreach (var move in step.Moves)
        {
            var slot = Spot(move.To);
            if (slot.Width <= 0 || CardAt(move.Card?.Id, step.After) is not { } pokemon) continue;
            TurnsUp(move.To, step.Start);
            var mover = _cards[pokemon.InstanceId] = TwoSided(BoardTile(pokemon), slot.Size, Stretch.Uniform, step.Start, step.Time);
            mover.Lands = pokemon.InstanceId;
            mover.Appear(step.Start, slot.Center, slot.Width).To(step.Start + step.Time * .5, slot.Center, slot.Width * 1.15, new CubicEaseOut())
                .To(step.End, slot.Center, slot.Width, new CubicEaseIn());
        }
    }
    /// <summary>What lay face down in a slot is not seen any more from <paramref name="time"/> on.</summary>
    private void TurnsUp(MotionPlace place, double time)
    {
        if (_faceDown.Remove(SlotId(place), out var back)) back.Fade(time, time + 1, 0);
        Leaves(time, _table.Table.Stage?.ControlIn(SlotId(place)));
    }

    private static string SlotId(MotionPlace place) => BattlefieldStage.SlotId(place.PlayerId!, place.Spot == 0 ? null : place.Spot);

    /// <summary>A card that shows its back until it is edge on, half way through the turn, and then its face.</summary>
    private MotionMover TwoSided(Control face, Size size, Stretch stretch, double at, double time)
    {
        // Without a shadow: that would lie there as wide as ever while the card is edge on.
        var back = new Viewbox { Stretch = stretch, Child = CardFace.Back(_table.TextScale) };
        face.Opacity = MotionMover.Unseen;
        var mover = Add(new(new Panel { Children = { face, back } }, size) { Ready = () => MotionMover.Drawn(face) });
        mover.Turned(at, at + time / 2, 0, 90).Turned(at + time / 2, at + time, -90, 0);
        _cues.Add((at + time / 2, () => { back.Opacity = 0; face.Opacity = 1; }));
        return mover;
    }

    /// <summary>Where the opponent's card with this index is once it is in their hand: a back hangs from the middle of its top edge.</summary>
    private (Point Centre, double Width, double Angle) InTheirHand(int index, MotionMove move)
    {
        if (_to.Find(GeometryIds.OpponentBack(index)) is not { } place) { var (centre, width) = Place(move.To); return (centre, width, 0); }
        double angle = place.Angle * Math.PI / 180, half = place.Bounds.Height / 2;
        return (new Point(place.Bounds.X + place.Bounds.Width / 2 - half * Math.Sin(angle), place.Bounds.Y + half * Math.Cos(angle)), place.Bounds.Width, place.Angle);
    }
}
