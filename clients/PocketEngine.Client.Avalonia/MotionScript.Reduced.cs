using Avalonia;
using Avalonia.Controls;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The same plan with reduced motion (Milestone 7 A4): nothing travels, turns or grows. In the order of the plan, a card fades out where it was and in where it
/// goes, and a card that is played for everybody to see fades in and out in the middle.
/// </summary>
internal sealed partial class MotionScript
{
    /// <summary>What fades on the table itself, and when.</summary>
    private readonly List<(Control Control, double From, double Until)> _fading = [];

    private void Fade(MotionStep step)
    {
        if (step.Time <= 0) return;
        double at = step.Start, time = step.Time, half = at + time / 2;
        if (step.Look == MotionLook.Flip) _cues.Add((at, () => _table.Feedback.Announce(_next)));
        foreach (var move in step.Moves.Where(m => m.From.Kind != MotionPlaceKind.Middle))
        {
            if (move.Energy is { } type) { FadeEnergy(move, type, at, time); continue; }
            if (step.Look == MotionLook.Show && move.From.Kind == MotionPlaceKind.Hand) { FadeShown(move, at, time); continue; }
            Gone(move.Card?.Id, at, half);
            // What a Pokémon was before it changed form, and a card that lay face down.
            if (move.From.Kind == MotionPlaceKind.Hand && move.To.Kind == MotionPlaceKind.Spot) Gone(step.Cards.FirstOrDefault(), at, half);
            if (step.Look == MotionLook.Flip)
            {
                if (_faceDown.Remove(SlotId(move.To), out var back)) back.Fade(at, half, 0);
                if (_table.Table.Stage?.ControlIn(SlotId(move.To)) is { } hidden) _fading.Add((hidden, at, half));
            }
            Arrives(step, move, at, half, step.End);
        }
    }

    private void Arrives(MotionStep step, MotionMove move, double at, double half, double end)
    {
        switch (move.To.Kind)
        {
            case MotionPlaceKind.Spot when Pokemon(move.From.Kind == MotionPlaceKind.Hand ? step.Cards.FirstOrDefault() ?? move.Card?.Id : move.Card?.Id, step) is { } pokemon:
                var slot = Spot(move.To);
                (_cards[pokemon.InstanceId] = Board(pokemon, slot.Size, pokemon.InstanceId)).Appear(at, slot.Center, slot.Width, 0).Fade(at, half, 1);
                break;
            case MotionPlaceKind.Spot when move.Card == null:
                for (int i = 0; i < move.Count; i++)
                    if (BackIn(move.To with { Spot = move.To.Spot + i }) is var (back, centre, width))
                    {
                        back.Appear(at, centre, width, 0).Fade(at, half, 1);
                        if (_laid.TryDequeue(out var dealt)) dealt.Fade(at, half, 0);
                    }
                break;
            case MotionPlaceKind.Hand when !Theirs(move.To.PlayerId) && move.Card is { } card && InHand(_to, card.Id) is { } home:
                HandMoves(at);
                var held = _cards[card.Id] = Held(Find(card)); held.Lands = card.Id;
                held.Appear(at, home.Centre, home.Width, 0, home.Angle).Fade(at, half, 1);
                break;
            case MotionPlaceKind.Hand when Theirs(move.To.PlayerId) && step.Kind == MotionKind.Deal:
                for (int i = 0; i < move.Count; i++) { var place = InTheirHand(i, move); var back = Back(place.Width); Dealt(back, i); back.Appear(at, place.Centre, place.Width, 0, place.Angle).Fade(at, half, 1); }
                break;
            default:
                // Into a pile, or a hand that is not seen: there for a moment, on top of it.
                var (on, wide) = Place(move.To);
                Held(Find(move.Card)).Appear(at, on, wide * .8, 0).Fade(at, half, 1).Fade(half, end, 0);
                break;
        }
        if (move.From.Kind == MotionPlaceKind.Hand && !Theirs(move.From.PlayerId)) HandMoves(half);
    }

    private void FadeShown(MotionMove move, double at, double time)
    {
        if (Find(move.Card) is not { } card) return;
        double fade = time * .25, end = at + time, full = Math.Min(Middle.X * 2, Middle.Y * 2 / Aspect) * .8;
        var face = new CardFace(card, "full", _table.Spanish, _table.TextScale, _table.Artwork, _table.Art(card), Authorized, ArtworkPriority.Full);
        Add(new(face, new Size(full, full * Aspect)) { Ready = () => MotionMover.Drawn(face) }).Appear(at, Middle, full, 0).Fade(at, at + fade, 1).Fade(end - fade, end, 0);
        Gone(card.InstanceId, at, at + fade); HandMoves(at + fade);
        if (move.To.Kind != MotionPlaceKind.Stadium || Placed(move.To) is not { Width: > 0 } slot) return;
        Gone(_shown.Stadium?.Card.InstanceId, end - fade, end);
        Board(card, slot.Size, card.InstanceId).Appear(end - fade, slot.Center, slot.Width, 0).Fade(end - fade, end, 1);
    }

    private void FadeEnergy(MotionMove move, EnergyType type, double at, double time)
    {
        if (move.To.Kind == MotionPlaceKind.Spot) Disc(Spot(move.To), 0, 1);
        if (move.From.Kind == MotionPlaceKind.Spot) Disc(Spot(move.From), 1, 0);
        if (move.From.Kind == MotionPlaceKind.EnergyZone && _table.Table.Stage?.EnergyDiscOf(move.From.PlayerId) is { } orb) _fading.Add((orb, at, at + time / 2));
        void Disc(Rect slot, double from, double to) =>
            Add(new(SemanticIcons.EnergyDisc(type), new Size(40, 40))).Appear(at, new Point(slot.X + 9, slot.Bottom + 2), 14, from).Fade(at, at + time / 2, to);
    }

    /// <summary>A card fades where it is now: on the table, or where an earlier step showed it.</summary>
    private void Gone(string? id, double from, double until)
    {
        if (id == null) return;
        if (_cards.Remove(id, out var mover)) { mover.Fade(from, until, 0); mover.Lands = null; }
        else if (OnTable(id) is { } control) _fading.Add((control, from, until));
    }
}
