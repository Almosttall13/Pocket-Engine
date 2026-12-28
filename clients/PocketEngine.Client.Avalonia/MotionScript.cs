using System.Globalization;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// How a <see cref="MotionPlan"/> is drawn (Milestone 7 A2): for each of its steps, the cards that move and their way, by the step's look. The looks are those the
/// owner approved (docs/client/roadmap/milestone-7-animation-spec.md). No card has one of its own. Times come from the plan; within a step, the parts of
/// a look keep their proportions, and a step that is given longer than they need holds the card up for what is left.
/// </summary>
internal sealed partial class MotionScript
{
    /// <summary>How high above its place a card is lifted, in dp, and how large, as a multiple of its width there.</summary>
    private const double Above = 24, Lifted = 1.4, Carried = 1.45;
    /// <summary>A card shown up close for less than this, in milliseconds, would only flicker: it goes straight to the hand.</summary>
    private const double ShortestCloseUp = 400;
    private const double Glide = 220;
    /// <summary>A card held up close is in front of all else that moves, also of what is still said on the cards below it.</summary>
    private const int Near = 4;

    private readonly TableContext _table;
    private readonly BattlefieldPresentation _shown, _next;
    private readonly TableGeometry _from, _to;
    private readonly MotionPlan _plan;
    private readonly MotionStyles _styles;
    private readonly List<MotionMover> _movers = [];
    /// <summary>The cards that have moved already, by instance id: a later step moves the same picture on.</summary>
    private readonly Dictionary<string, MotionMover> _cards = new(StringComparer.Ordinal);
    private readonly List<(double Time, Action Do)> _cues = [];
    private readonly HashSet<Control> _hidden = [];
    private readonly List<Control> _gliding = [];
    private readonly List<(CompositionVisual Visual, Vector3D By, double Turn)> _glides = [];
    private double _glide = double.PositiveInfinity;
    private int _cue;
    private readonly bool _live = true;
    private readonly bool _reduced;

    /// <param name="reduced">Cards fade where they would travel.</param>
    public MotionScript(TableContext table, MotionPlan plan, BattlefieldPresentation shown, BattlefieldPresentation next, TableGeometry from, TableGeometry to, MotionStyles styles,
        bool reduced)
    {
        _reduced = reduced;
        _table = table; _plan = plan; _shown = shown; _next = next; _from = from; _to = to; _styles = styles;
        Length = plan.Length;
        var was = MotionBoard.Of(shown);
        for (int i = 0; i < plan.Steps.Length; i++)
        {
            var step = plan.Steps[i];
            Write(step, was, i);
            Refresh(step, was, i);
            CountHp(step, was, i);
            Count(step, was, i);
            was = step.After;
        }
        foreach (var place in _marks.Keys.ToArray()) EndMark(place, double.PositiveInfinity);
        foreach (var mover in _movers) mover.Written();
        // Those of one time stay in the order they were written in.
        (double Time, Action Do)[] inOrder = [.. _cues.OrderBy(c => c.Time)];
        _cues.Clear(); _cues.AddRange(inOrder);
    }

    public IReadOnlyList<MotionMover> Movers => _movers;
    public double Length { get; }
    public MotionPlan Plan => _plan;
    /// <summary>Cards fade where they would travel.</summary>
    public bool Reduced => _reduced;
    /// <summary>What moves for the card with this id, last; for checks.</summary>
    public MotionMover? MoverOf(string id) => _cards.GetValueOrDefault(id);
    /// <summary>What shows the card with this id over the table at a time; for checks.</summary>
    public MotionMover? MoverOf(string id, double time) => _faded.Where(f => f.Id == id).Select(f => f.Mover).Append(MoverOf(id)).LastOrDefault(m => m?.SeenAt(time) == true);

    // ----- Playing it -----

    public void Begin()
    {
        foreach (var mover in _movers) mover.Start(Length);
        foreach (var streak in _streaks) streak.Start(Length);
        GlideHand();
    }
    /// <summary>Everything is at once as it is when the motion is over.</summary>
    public void End()
    {
        At(Length);
        foreach (var mover in _movers) mover.End();
        foreach (var streak in _streaks) streak.IsVisible = false;
        foreach (var (visual, by, turn) in _glides) { MotionMover.Vectors(visual, "Translation", 1, [(0, by, MotionMover.Linear), (1, by, MotionMover.Linear)]); MotionMover.Scalars(visual, "RotationAngle", 1, [(0, turn, MotionMover.Linear), (1, turn, MotionMover.Linear)]); }
    }
    /// <summary>What the compositor does not do: turning a card in perspective, and hiding what has left its place.</summary>
    public void At(double time)
    {
        while (_cue < _cues.Count && _cues[_cue].Time <= time) _cues[_cue++].Do();
        foreach (var mover in _movers) mover.Turn(time);
        foreach (var (control, from, until) in _fading)
            if (time >= from) { _hidden.Add(control); control.Opacity = Math.Clamp((until - time) / (until - from), 0, 1); }
        MoveMarkers(time);
    }
    /// <summary>The table as it was, for the published board to be drawn on.</summary>
    public void Restore()
    {
        foreach (var control in _hidden) control.Opacity = 1;
        foreach (var tile in _gliding)
            TableGlides.Rest(tile);
        _hidden.Clear(); _gliding.Clear(); _glides.Clear();
    }
    /// <summary>Everything that will move is laid out and has its pictures.</summary>
    public bool Ready => _movers.All(m => m.AllReady) && _streaks.All(s => s.Ready);
    /// <summary>Every picture is drawn once, as it will be on its way but too faint to be seen.</summary>
    public void Rehearse()
    {
        foreach (var mover in _movers) mover.Rehearse();
        foreach (var streak in _streaks) streak.Rehearse();
    }
    /// <summary>Whether the table has the pictures of the cards that came to rest on it.</summary>
    public bool Landed() => _movers.All(m => m.Lands is not { } id || (OnTable(id) is not { } tile || MotionMover.Drawn(tile)));

    // ----- Places -----

    private static Rect Of(InputRect r) => new(r.X, r.Y, r.Width, r.Height);
    private bool Theirs(string? player) => player != _next.Player.PlayerId;
    private Point Middle => new(_table.View.Bounds.Width / 2 - _table.View.Padding.Left / 2 - _table.View.Padding.Right / 2, (_table.View.Bounds.Height - _table.View.Padding.Top - _table.View.Padding.Bottom) / 2);
    private double HandWidth => _to.HandCardWidth > 0 ? _to.HandCardWidth : 72;
    private static double Aspect => CardParts.Default.Size.Height / CardParts.Default.Size.Width;

    private Rect Spot(MotionPlace place) => Placed(place.PlayerId + (place.Spot == 0 ? ":active" : ":bench:" + (place.Spot - 1).ToString(CultureInfo.InvariantCulture)));
    private Rect Placed(string id) => (_from.Find(id) ?? _to.Find(id)) is { } place ? Of(place.Bounds) : new Rect(Middle, default(Size));

    /// <summary>The centre of a place that is not a card of its own, and how wide a card is there.</summary>
    private (Point Centre, double Width) Place(MotionPlace place)
    {
        bool theirs = Theirs(place.PlayerId);
        Rect at;
        switch (place.Kind)
        {
            case MotionPlaceKind.Spot: at = Spot(place); break;
            case MotionPlaceKind.Deck: at = Placed(place.PlayerId + ":deck"); break;
            case MotionPlaceKind.Discard or MotionPlaceKind.EnergyDiscard: at = Of(_to.DiscardPlate(theirs)); break;
            case MotionPlaceKind.EnergyZone: at = Placed(place.PlayerId + ":energy"); break;
            case MotionPlaceKind.Hand when theirs:
                at = Of(_from.OpponentHand);
                return (at.Center, _from.Find(GeometryIds.OpponentBack(0))?.Bounds.Width ?? _to.Find(GeometryIds.OpponentBack(0))?.Bounds.Width ?? 36);
            case MotionPlaceKind.Hand: at = Of(_from.HandFan); return (at.Center, HandWidth);
            case MotionPlaceKind.Stadium:
                at = _from.Placements.Concat(_to.Placements).FirstOrDefault(p => p.Id is "stadium" or "stadium-empty" or "opponent-stadium-empty" && p.Opponent == theirs) is { } stadium
                    ? Of(stadium.Bounds) : new Rect(Middle, default(Size));
                break;
            default: return (Middle, HandWidth);
        }
        return (at.Center, at.Width);
    }

    /// <summary>Where a card is in the player's hand: the centre it has as it is turned there.</summary>
    private static (Point Centre, double Width, double Angle)? InHand(TableGeometry geometry, string id)
    {
        if (geometry.Find(GeometryIds.HandCard(id)) is not { } place) return null;
        double angle = place.Angle * Math.PI / 180, half = place.Bounds.Height / 2;
        var foot = new Point(place.Bounds.X + place.Bounds.Width / 2, place.Bounds.Y + place.Bounds.Height);
        return (foot + new Vector(half * Math.Sin(angle), -half * Math.Cos(angle)), place.Bounds.Width, place.Angle);
    }

    /// <summary>Where a card sets out from: the finger that let it go, its place in the hand, or the place the plan names.</summary>
    private (Point Centre, double Width) Origin(MotionMove move)
    {
        if (!Theirs(move.From.PlayerId) && _table.Interaction.Released is { } released && (move.Card is { } card && released.Card == card.Id || move.Energy != null && released.Card == null && move.From.Kind == MotionPlaceKind.EnergyZone))
            return (released.Centre, released.Width);
        if (move.From.Kind == MotionPlaceKind.Hand && move.Card is { } held && InHand(_from, held.Id) is { } hand) return (hand.Centre, hand.Width);
        return Place(move.From);
    }

    // ----- Pictures -----

    private CardPresentation? Find(string? id) => id == null ? null : Known(_next).Concat(Known(_shown)).FirstOrDefault(c => c.InstanceId == id);
    /// <summary>The card with this id, or, when a table never named it, any that is the same card.</summary>
    private CardPresentation? Find(MotionCard? card) => card == null ? null : Find(card.Id) ?? (card.DefinitionKey is { } key ? Known(_next).Concat(Known(_shown)).FirstOrDefault(c => c.DefinitionKey == key) is { } copy ? copy with { InstanceId = card.Id } : null : null);
    private static IEnumerable<CardPresentation> Known(BattlefieldPresentation model) =>
        InPlay(model).Concat(model.Hand.Cards).Concat(model.Player.Discard).Concat(model.Opponent.Discard).Concat(model.Stadium is { } stadium ? [stadium.Card] : []).Concat(model.Events.Played);
    private static IEnumerable<CardPresentation> InPlay(BattlefieldPresentation model) =>
        new[] { model.Player, model.Opponent }.SelectMany(b => b.Bench.Select(s => s.Pokemon).Prepend(b.Active.Pokemon)).OfType<CardPresentation>();

    private MotionMover Add(MotionMover mover) { _movers.Add(mover); return mover; }
    private bool Authorized() => _live && _table.Machine.SurfaceToken.IsLive;

    private MotionMover Back(double width) => Add(new(new Viewbox { Stretch = Stretch.Fill, Child = CardFace.Back(_table.TextScale) }, new Size(width, width * OpponentHandFan.BackAspect), shadow: true));
    private CardTile HandTile(CardPresentation card) => new(card, true, _table.TextScale, _table.Artwork, _table.Art(card), Authorized, _table.Spanish);
    private Control BoardTile(CardPresentation card) => CardTile.BoardCard(card, _table.TextScale, _table.Artwork, _table.Art(card), _table.Art, Authorized, _table.Spanish);
    /// <summary>A card as the hand shows it; its back when the player may not know which it is.</summary>
    private MotionMover Held(CardPresentation? card)
    {
        if (card == null) return Back(HandWidth);
        var tile = HandTile(card);
        return Add(new(tile, new Size(HandWidth, HandWidth * HandFan.CardAspect), shadow: true) { Ready = () => MotionMover.Drawn(tile) });
    }
    /// <summary>A card as the board shows it in <paramref name="slot"/>.</summary>
    private MotionMover Board(CardPresentation card, Size slot, string? lands)
    {
        var tile = BoardTile(card);
        return Add(new(tile, slot, shadow: true) { Ready = () => MotionMover.Drawn(tile), Lands = lands });
    }

    /// <summary>What shows a card on the table now: in the hand, in play or as the Stadium.</summary>
    private Control? OnTable(string id) => _table.Table.Hand?.Children.OfType<CardTile>().FirstOrDefault(t => t.Card.InstanceId == id) ?? _table.Table.Stage?.ControlOf(id);
    /// <summary>From <paramref name="time"/> on, a card is no longer seen where the old board has it.</summary>
    private void Leaves(double time, string? id)
    {
        if (id != null) Leaves(time, OnTable(id));
    }
    private void Leaves(double time, Control? control)
    {
        if (control != null) _cues.Add((time, () => { if (_hidden.Add(control)) control.Opacity = 0; }));
    }
    private void HandMoves(double time) => _glide = Math.Min(_glide, Math.Max(0, time));

    // ----- Steps -----

    private void Write(MotionStep step, MotionBoard was, int index)
    {
        if (step.Time <= 0) return;
        // What is said about a card is over once something else happens to it, or it leaves its place.
        foreach (var move in step.Moves.Where(m => m.Energy == null)) { EndMark(move.From, step.Start); EndMark(move.To, step.Start); }
        switch (step)
        {
            case { Look: MotionLook.Lunge }: Attack(step, was, index); return;
            case { Look: MotionLook.Shake }: Hit(step, index); return;
            case { Look: MotionLook.Stamp }: KnockOut(step, was, index); return;
            case { Look: MotionLook.Score }: Point(step, was, index); return;
            case { Look: MotionLook.Mark }: foreach (string id in step.Cards) Mark(step, id, index); return;
            case { Look: MotionLook.Toss }: Toss(step, index); return;
            case { Look: MotionLook.Glow }: Ability(step, was, index); return;
            case { Look: MotionLook.Banner }: Turn(step); return;
            case var _ when _reduced: Fade(step); return;
            case { Look: MotionLook.Shuffle }: Shuffle(step); return;
            case { Look: MotionLook.Flip }: Reveal(step); return;
            case { Kind: MotionKind.Deal }: Deal(step); return;
            case { Kind: MotionKind.Place } when Theirs(step.Player): LayFaceDown(step); return;
        }
        var time = _styles[step.Kind].Of(step.Player != null && Theirs(step.Player));
        // A Trainer in the middle left it at the end of its own step: the plan gives it no time in this one, and the others do not wait for it.
        var moves = step.Moves.Where(m => m.From.Kind != MotionPlaceKind.Middle).ToArray();
        if (moves.Length == 0) return;
        // A plan that would take too long plays faster, all of it.
        double pace = step.Time / (double)Math.Max(1, time.For(moves.Length)), first = time.First * pace, each = time.Each * pace;
        var look = step.Look;
        if (look == MotionLook.CloseUp && (Theirs(step.Player) || each < ShortestCloseUp && moves.Length > 1)) look = MotionLook.Slide;
        for (int i = 0; i < moves.Length; i++)
        {
            var move = moves[i];
            double at = step.Start + i * each;
            if (move.Energy is { } type) { Energy(step, move, type, look == MotionLook.Pop ? at : step.Start, look == MotionLook.Pop ? first : Math.Min(300, first)); continue; }
            switch (look)
            {
                case MotionLook.CloseUp when Find(move.Card) is { } card: CloseUp(move, card, at, first); break;
                case MotionLook.Land when move.To.Kind == MotionPlaceKind.Spot: Land(move, CardAt(step.Cards.FirstOrDefault() ?? move.Card?.Id, step.After), at, first, step.Kind == MotionKind.Evolve); break;
                case MotionLook.Trade: if (move.To.Spot == 0) Carry(step, move, at, first); break;
                case MotionLook.Show when move.From.Kind == MotionPlaceKind.Hand: Show(step, move, at, first); break;
                default: Slide(move, was, at, step.Look == MotionLook.Slide || look == step.Look ? Math.Min(first, 350) : Math.Min(first, step.End - at)); break;
            }
        }
    }

    /// <summary>Out of the deck and off the bottom of the screen, up close to the player while it turns over, a moment there, and down into the hand.</summary>
    private void CloseUp(MotionMove move, CardPresentation card, double at, double time)
    {
        double u = time / 1450, full = Math.Min(Middle.X * 2, Middle.Y * 2 / Aspect) * .94;
        var size = new Size(full, full * Aspect);
        var face = new CardFace(card, "full", _table.Spanish, _table.TextScale, _table.Artwork, _table.Art(card), Authorized, ArtworkPriority.Full) { Opacity = MotionMover.Unseen };
        var back = new Viewbox { Stretch = Stretch.Fill, Child = CardFace.Back(_table.TextScale) };
        // Its back is seen first, but drawing its face meanwhile would hold up the frames it moves in.
        var mover = Add(new(new Panel { Children = { face, back } }, size) { Lands = card.InstanceId, Ready = () => MotionMover.Drawn(face) });
        mover.Root.ZIndex = Near;
        var (deck, width) = Origin(move);
        var home = InHand(_to, card.InstanceId) ?? (Place(new(MotionPlaceKind.Hand, _next.Player.PlayerId)).Centre, HandWidth, 0);
        mover.Appear(at, deck, width)
            .To(at + 250 * u, new Point(Middle.X, Middle.Y * 2 + full * Aspect * .3), HandWidth, new CubicEaseIn())
            .To(at + 750 * u, Middle, full, new CubicEaseOut())
            .Stay(at + 1100 * u)
            .To(at + time, home.Centre, home.Width, new CubicEaseIn(), home.Angle);
        // The back until it is edge on, then the face. It turns over while it is small, and slowly from there: a dark back or a quick turn as large as the table flashes.
        mover.Turned(at, at + 230 * u, 0, 90).Turned(at + 230 * u, at + 950 * u, -90, 0);
        _cues.Add((at + 230 * u, () => { back.Opacity = 0; face.Opacity = 1; }));
        HandMoves(at + 1100 * u);
        _cards[card.InstanceId] = mover;
    }

    /// <summary>
    /// Lifted over its place, where it becomes the board's picture of it, and dropped. While a card that evolves is up, energy rushes to it and it whites out; it has its
    /// colors again as it drops, and energy shoots out of it once it has landed.
    /// </summary>
    private void Land(MotionMove move, CardPresentation? pokemon, double at, double time, bool evolves = false)
    {
        if (pokemon == null) { Slide(move, _plan.End, at, time); return; }
        var slot = Spot(move.To); double after = evolves ? 300 : 0, u = evolves ? time / (640 + Power.Rush.Time + after) : Math.Min(1, time / 640), drop = at + time - (300 + after) * u, change = drop - 140 * u, high = Math.Max(slot.Width, HandWidth) * Lifted;
        var above = slot.Center - new Point(0, Above); var (from, width) = Origin(move);
        var held = Held(Find(move.Card));
        held.Appear(at, from, width).To(at + 200 * u, above, high * .8, new CubicEaseOut()).Lift(at, at + 200 * u, 1)
            .Lift(change, change + 60 * u, 0).Fade(change, change + 100 * u, 0);
        var board = Board(pokemon, slot.Size, pokemon.InstanceId);
        board.Appear(change, above, high * .85, 0).Fade(change, change + 80 * u, 1).Lift(change, change + 1, 1).To(change + 100 * u, above, high, new CubicEaseOut());
        board.Drop(drop, drop + 300 * u, slot.Center, slot.Width);
        if (evolves)
        {
            double rush = change - Power.Rush.Time * u; var glow = Color.Parse(Power.Rush.Color);
            Rush(above, slot.Width / TunedCard, rush, Power.Rush.Time * u);
            // The white hides that the card becomes the board's picture of it.
            held.Whiten(rush, change, change + 200 * u, glow); board.Whiten(change - 1, change, change + 400 * u, glow);
            ShootUp(slot, drop + 186 * u, Power.Land.Time * u);
        }
        Leaves(at, move.Card?.Id); HandMoves(at);
        // A Pokémon that evolves is still there, on the table or moved by an earlier step, until the picture of what it becomes takes its place.
        Leaves(change, _table.Table.Stage?.ControlOf(pokemon.InstanceId));
        if (_cards.TryGetValue(pokemon.InstanceId, out var was)) { was.Fade(change, change + 1, 0); was.Lands = null; }
        _cards[pokemon.InstanceId] = board; _looks[pokemon.InstanceId] = MotionPokemon.Of(pokemon);
    }

    /// <summary>
    /// A Pokémon goes to the Active Spot through the air: up, across while it is high, and straight down. The one that was there slides to its place. The board
    /// draws a card in another way in the Active Spot than on the Bench, with its HP at another size: each changes from one to the other while it crosses.
    /// </summary>
    private void Carry(MotionStep step, MotionMove move, double at, double time)
    {
        if (move.Card is not { } card || CardAt(card.Id, step.After) is not { } incoming) return;
        double u = time / 920; Rect from = Spot(move.From), to = Spot(move.To); var above = new Point(0, Above);
        double leaves = at + 240 * u, crossed = at + 560 * u;
        // The one that makes way is under the one that is carried.
        if (step.Moves.FirstOrDefault(m => m.Energy == null && m.From == move.To && m.To.Kind == MotionPlaceKind.Spot)?.Card is { } other && CardAt(other.Id, step.After) is { } outgoing)
            foreach (var sliding in Changing(outgoing, at, to, from, leaves, crossed)) sliding.Stay(leaves).To(crossed, from.Center, from.Width);
        foreach (var carried in Changing(incoming, at, from, to, leaves, crossed))
        {
            carried.Lift(at, at + 220 * u, 1).To(at + 220 * u, from.Center - above, from.Width * Carried, new CubicEaseOut()).Stay(leaves);
            carried.To(crossed, to.Center - above, to.Width * 1.3, new SineEaseInOut());
            carried.Drop(at + 620 * u, at + time, to.Center, to.Width);
        }
    }
    /// <summary>
    /// A Pokémon that goes from one slot to another: as the first shows it, and over that as the other does, which appears while it is between them. Both have to be
    /// sent the same way. Only one when an earlier step moved it already.
    /// </summary>
    private MotionMover[] Changing(CardPresentation pokemon, double at, Rect from, Rect to, double leaves, double crossed)
    {
        if (_cards.ContainsKey(pokemon.InstanceId) || from.Size == to.Size) return [OnBoard(pokemon, at, from)];
        var first = OnBoard(pokemon, at, from); first.Lands = null;
        var second = _cards[pokemon.InstanceId] = Board(pokemon, to.Size, pokemon.InstanceId);
        double middle = (leaves + crossed) / 2, half = (crossed - leaves) / 4;
        second.Appear(at, from.Center, from.Width, 0).Fade(middle - half, middle + half, 1);
        first.Fade(middle + half, middle + half + 1, 0);
        return [first, second];
    }
    /// <summary>A Pokémon in play, as something that can move: the picture an earlier step left, or a new one over it.</summary>
    private MotionMover OnBoard(CardPresentation pokemon, double at, Rect slot)
    {
        if (_cards.TryGetValue(pokemon.InstanceId, out var known)) return known.Stay(at);
        var mover = _cards[pokemon.InstanceId] = Board(pokemon, slot.Size, pokemon.InstanceId);
        _looks[pokemon.InstanceId] = MotionPokemon.Of(pokemon);
        Leaves(at, pokemon.InstanceId);
        return mover.Appear(at, slot.Center, slot.Width);
    }

    /// <summary>A card is played for everybody to see: large, in the middle, turning to face the player. Then it bursts, and is in the discard pile or in its place on the table.</summary>
    private void Show(MotionStep step, MotionMove move, double at, double time)
    {
        if (Find(move.Card) is not { } card) return;
        double u = Math.Min(1, time / 1300), leave = at + time - 400 * u, full = Math.Min(Middle.X * 2, Middle.Y * 2 / Aspect) * .94;
        var face = new CardFace(card, "full", _table.Spanish, _table.TextScale, _table.Artwork, _table.Art(card), Authorized, ArtworkPriority.Full);
        var mover = Add(new(face, new Size(full, full * Aspect)) { Ready = () => MotionMover.Drawn(face) });
        mover.Root.ZIndex = Near;
        var (from, width) = Origin(move);
        mover.Appear(at, from, width).To(at + 400 * u, Middle, full, new CubicEaseOut()).Stay(leave);
        // It turns until it faces the player, and stays that way to be read.
        mover.Turned(at, at + (leave - at) * .6, -16, 0);
        mover.To(leave + 120 * u, Middle, full * 1.08, new CubicEaseOut()).Fade(leave, leave + 120 * u, 0);
        Burst(step.Kind, leave, Power.Burst.Time * u);
        var to = PutAway(step, move, card.InstanceId); double shows = leave + 120 * u, there = leave + 220 * u;
        if (move.To.Kind == MotionPlaceKind.Stadium && Placed(to) is { Width: > 0 } slot)
        {
            Board(card, slot.Size, card.InstanceId).Appear(shows, slot.Center, slot.Width, 0).Fade(shows, there, 1);
            Leaves(shows, step.Moves.FirstOrDefault(m => m.From.Kind == MotionPlaceKind.Stadium)?.Card?.Id);
        }
        // A Tool is on its Pokémon when the step ends. The place of any other Trainer shows it for a moment.
        else if (to.Kind == MotionPlaceKind.Hand && !Theirs(to.PlayerId) && InHand(_to, card.InstanceId) is { } home) IntoHand(move.Card!, home, shows, there);
        else if (to.Kind != MotionPlaceKind.Spot) OnTop(to, move.Card, shows, there, at + time);
        Leaves(at, card.InstanceId); HandMoves(at);
    }
    /// <summary>Where a card goes that was played for everybody to see: where the plan takes it from the middle next. One whose effect waits for an answer is put away before that.</summary>
    private MotionPlace PutAway(MotionStep step, MotionMove move, string id) => move.To.Kind != MotionPlaceKind.Middle ? move.To
        : _plan.Steps.SelectMany(s => s.Moves).FirstOrDefault(m => m.From.Kind == MotionPlaceKind.Middle && m.Card?.Id == id)?.To ?? new(MotionPlaceKind.Discard, step.Player);
    private Rect Placed(MotionPlace place) => _from.Placements.Concat(_to.Placements)
        .FirstOrDefault(p => p.Id is "stadium" or "stadium-empty" or "opponent-stadium-empty" && p.Opponent == Theirs(place.PlayerId)) is { } found ? Of(found.Bounds) : default;

    /// <summary>Energy let go over a Pokémon pops, and rushes to its place on the card. Other Energy goes straight to where it belongs.</summary>
    private void Energy(MotionStep step, MotionMove move, EnergyType type, double at, double time)
    {
        var disc = Add(new(SemanticIcons.EnergyDisc(type), new Size(40, 40)));
        var (from, width) = Origin(move);
        if (move.From.Kind == MotionPlaceKind.EnergyZone && _table.Interaction.Released is null) width = _table.Table.Stage?.EnergyOrbPanel is { Diameter: > 0 } orb && !Theirs(move.From.PlayerId) ? orb.Diameter : width * .6;
        var slot = move.To.Kind == MotionPlaceKind.Spot ? Spot(move.To) : default;
        var end = slot.Width > 0 ? new Point(slot.X + 9, slot.Bottom + 2) : Place(move.To).Centre;
        if (move.From.Kind is not MotionPlaceKind.EnergyZone || slot.Width <= 0)
        {
            if (move.From.Kind == MotionPlaceKind.Spot) { var at0 = Spot(move.From); from = new Point(at0.X + 9, at0.Bottom + 2); }
            disc.Appear(at, from, 14).To(at + time * .4, from + (end - from) * .3, 24).To(at + time * .9, end, 14, new CubicEaseIn());
            if (slot.Width <= 0) disc.Fade(at + time * .85, at + time, 0);
            return;
        }
        Leaves(at, _table.Table.Stage?.EnergyDiscOf(move.From.PlayerId));
        double u = time / 550, pop = Math.Min(width, 40);
        disc.Appear(at, from, pop).Stay(at + 50 * u).To(at + 130 * u, from, pop * 1.4).To(at + 210 * u, from, pop * .75)
            .To(at + 370 * u, end, 14, new CubicEaseIn()).To(at + 450 * u, end, 24).To(at + 550 * u, end, 14);
    }

    /// <summary>Straight from where it is to where it goes.</summary>
    private void Slide(MotionMove move, MotionBoard was, double at, double time)
    {
        var (from, width) = Origin(move); string? id = move.Card?.Id;
        var pokemon = move.From.Kind == MotionPlaceKind.Spot && was.Sides.Any(s => s.SpotOf(id) >= 0) ? CardAt(id, was) : null;
        var mover = id != null && _cards.TryGetValue(id, out var known) ? known : pokemon != null ? Board(pokemon, Spot(move.From).Size, null) : Held(Find(move.Card));
        mover.Appear(at, from, width); mover.Lands = null;
        if (id != null) _cards[id] = mover;
        Leaves(at, id);
        var own = move.To.Kind == MotionPlaceKind.Hand && !Theirs(move.To.PlayerId) && id != null ? InHand(_to, id) : null;
        var (to, wide) = own is { } home ? (home.Centre, home.Width) : Place(move.To);
        mover.Lift(at, at + time / 2, .5).Lift(at + time / 2, at + time, 0).To(at + time, to, own != null || move.To.Kind == MotionPlaceKind.Hand ? wide : wide * .8, new SineEaseInOut(), own?.Angle ?? 0);
        if (own != null) mover.Lands = id; else mover.Fade(at + time * .85, at + time, 0);
        if (move.From.Kind == MotionPlaceKind.Hand && !Theirs(move.From.PlayerId)) HandMoves(at);
        if (own != null) HandMoves(at + time - Glide);
    }

    // ----- The piles -----

    /// <summary>The number on a pile changes as each card leaves it, and once those that go into it are there.</summary>
    private void Count(MotionStep step, MotionBoard was, int index)
    {
        // A step overlaps the next by a little, which may take cards from the pile again.
        double end = step.Start + Math.Min(step.Time, Alone(index));
        foreach (var side in step.After.Sides)
        {
            if (was.Side(side.PlayerId) is not { } before) continue;
            string player = side.PlayerId; int taken = before.DeckCount - side.DeckCount;
            if (taken < 0) Deck(end, side.DeckCount);
            for (int i = 0; i < taken; i++) Deck(Math.Min(end, Leaving(step, i, taken)), before.DeckCount - i - 1);
            int discarded = side.Discard.Length;
            if (discarded != before.Discard.Length) _cues.Add((end, () => _table.Table.Stage?.ShowDiscard(player, discarded, Theirs(player))));
            void Deck(double time, int count) => _cues.Add((time, () => _table.Table.Stage?.ShowDeck(player, count)));
        }
    }
    /// <summary>When a card leaves the deck in a step that takes <paramref name="count"/> from it.</summary>
    private double Leaving(MotionStep step, int index, int count)
    {
        if (_reduced) return step.Start;
        if (step.Kind == MotionKind.Deal) return step.Start + Later(step, index, count);
        var time = _styles[step.Kind].Of(step.Player != null && Theirs(step.Player));
        return step.Start + index * time.Each * (step.Time / (double)Math.Max(1, time.For(count)));
    }

    // ----- The rest of the hand -----

    /// <summary>The cards that stay in the hand close the gap one left, or make room for one that comes.</summary>
    private void GlideHand()
    {
        if (double.IsInfinity(_glide) || _table.Table.Hand is not { } hand) return;
        // With reduced motion they are in their new places at once.
        double glide = _reduced ? 1 : Glide, from = Math.Min(_glide, Math.Max(0, Length - glide)), until = Math.Min(Length, from + glide);
        foreach (var tile in hand.Children.OfType<CardTile>())
        {
            if (_from.Find(GeometryIds.HandCard(tile.Card.InstanceId)) is not { } was || _to.Find(GeometryIds.HandCard(tile.Card.InstanceId)) is not { } goes) continue;
            var by = new Vector3D(goes.Bounds.X + goes.Bounds.Width / 2 - was.Bounds.X - was.Bounds.Width / 2, goes.Bounds.Y + goes.Bounds.Height - was.Bounds.Y - was.Bounds.Height, 0);
            double turn = (goes.Angle - was.Angle) * Math.PI / 180;
            if (Math.Abs(by.X) < .1 && Math.Abs(by.Y) < .1 && Math.Abs(turn) < 1e-4 || ElementComposition.GetElementVisual(tile) is not { } visual) continue;
            _gliding.Add(tile); _glides.Add((visual, by, turn));
            var easing = new CubicEaseOut();
            visual.CenterPoint = new Vector3D(tile.Bounds.Width / 2, tile.Bounds.Height, 0); // the hand turns its cards about their foot
            MotionMover.Vectors(visual, "Translation", Length, [(0, default, easing), (from, default, easing), (until, by, easing)]);
            MotionMover.Scalars(visual, "RotationAngle", Length, [(0, 0, easing), (from, 0, easing), (until, turn, easing)]);
        }
    }
}
