using System.Text.RegularExpressions;
using PocketEngine.Client.Core;

namespace PocketEngine.Tests;

/// <summary>
/// The client's input model (Milestone 4 B3): the pointer recognizer with a manual clock, the drop hit test, and the intent router's table,
/// whose cases follow the rows of the design package's interaction table. They run in the portable suite with no window.
/// </summary>
public static class InputIntentTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Input (recognizer): a press and release in place is a tap; one that moved, or ended on another target, or used another button is not", CheckTap);
        yield return ("Input (recognizer): touch and pen hold after 300 ms, the mouse never does; a held contact never becomes a drag or a tap", CheckHold);
        yield return ("Input (recognizer): drags start past 6 px for the mouse and 10 dp for touch and pen; a declined start is a pan and leaves the pointer alone", CheckDragThresholds);
        yield return ("Input (recognizer): a carry moves and drops; a second pointer, capture loss or cancel ends it without a drop and ignores both pointers until lifted", CheckCarry);
        yield return ("Input (recognizer): the mouse hovers a card for 300 ms before its preview; a press ends the preview, leaving ends the hover", CheckHover);
        yield return ("Input (recognizer): Escape, a secondary press and the platform Back are Back (a secondary press ends a pending primary press, so no tap follows); Enter and Space tap only a focused card; a redraw ends pending timers", CheckKeysAndInterrupt);
        yield return ("Input (hit test): exact eligible targets first, then 24 dp around them clipped to the stage; ties stay ties; pick slots before their row", CheckHitTest);
        yield return ("Input (router): every case drawn from the interaction table routes to its intent", CheckInteractionTable);
        yield return ("Input (router): the same gestures from mouse, touch, pen and keys give the same intents, and no pointer kind reaches the router", CheckModalityNeutral);
        yield return ("Input (router): the published routing table matches the router's rules", CheckPage);
        yield return ("Input (TD-09, TD-10, TD-17): only the input adapter reads pointers; cards, the stage, the hand and the view keep no pointer handlers, timers or name-matching logic; no async void", CheckClientSources);
    }

    // ----- Fakes -----

    private sealed class ManualScheduler : IInputScheduler
    {
        private readonly List<(TimeSpan Due, Action Action, Handle Handle)> _pending = [];
        public TimeSpan Now { get; private set; }
        private sealed class Handle : IDisposable { public bool Disposed; public void Dispose() => Disposed = true; }
        public IDisposable After(TimeSpan delay, Action action)
        {
            var handle = new Handle();
            _pending.Add((Now + delay, action, handle));
            return handle;
        }
        public void Advance(int milliseconds)
        {
            Now += TimeSpan.FromMilliseconds(milliseconds);
            foreach (var due in _pending.Where(p => p.Due <= Now).ToList())
            {
                _pending.Remove(due);
                if (!due.Handle.Disposed) due.Action();
            }
        }
    }

    private sealed class Harness
    {
        public readonly ManualScheduler Clock = new();
        public readonly List<Gesture> Seen = [];
        public Func<Gesture, bool> Accept = g => g.Kind != GestureKind.DragStart || !g.Horizontal;
        public readonly PointerRecognizer Recognizer;
        public Harness() => Recognizer = new PointerRecognizer(Clock, g => { Seen.Add(g); return Accept(g); });
        public IEnumerable<GestureKind> Kinds => Seen.Select(g => g.Kind);
        public void Clear() => Seen.Clear();
    }

    private sealed class Facts : IIntentFacts
    {
        public bool Live { get; set; } = true;
        public MatchPhase Phase { get; set; } = MatchPhase.MyTurn;
        public bool Started { get; set; } = true;
        public bool Admitted { get; set; } = true;
        public bool Targeting { get; set; }
        public bool OverlayVisible { get; set; }
        public bool OverlayClosable { get; set; }
        public bool HandExpanded { get; set; }
        public bool HandPick { get; set; }
        public bool PicksOnTable { get; set; }
        public bool PicksBySlot { get; set; }
        public bool Peeking { get; set; }
        public bool CanAttachEnergy { get; set; }
        public HashSet<string> Targets { get; } = [];
        public HashSet<int> EmptyTargets { get; } = [];
        public HashSet<string> Candidates { get; } = [];
        public HashSet<string> Playable { get; } = [];
        public HashSet<string> Targeted { get; } = [];
        public bool IsTarget(string? card, int? emptyBench) => card != null ? Targets.Contains(card) : emptyBench is int n && EmptyTargets.Contains(n);
        public bool IsCandidate(string card) => Candidates.Contains(card);
        public bool IsPlayable(string card) => Playable.Contains(card);
        public bool NeedsTarget(string card) => Targeted.Contains(card);
    }

    private static readonly InputTarget HandCard = InputTarget.Card(TargetKind.HandCard, "h1");
    private static readonly InputTarget BoardCard = InputTarget.Card(TargetKind.BoardCard, "b1");
    private static readonly InputPoint Origin = new(100, 300);
    private static InputPoint At(double dx, double dy) => new(Origin.X + dx, Origin.Y + dy);

    // ----- Recognizer -----

    private static void CheckTap()
    {
        var h = new Harness();
        h.Recognizer.Down(1, PointerKind.Mouse, Origin, HandCard);
        h.Recognizer.Move(1, PointerKind.Mouse, At(3, 2), InputTarget.Background);
        Check.True(h.Recognizer.Up(1, At(3, 2), HandCard), "a tap is handled");
        Check.Seq([GestureKind.Down, GestureKind.Tap], h.Kinds, "mouse tap");
        Check.Eq(HandCard, h.Seen[1].Target, "the tap's target");

        h.Clear();
        h.Recognizer.Down(2, PointerKind.Touch, Origin, BoardCard);
        h.Recognizer.Move(2, PointerKind.Touch, At(7, 0), InputTarget.Background); // under the 10 dp touch slop
        h.Recognizer.Up(2, At(7, 0), BoardCard);
        Check.Seq([GestureKind.Down, GestureKind.Tap], h.Kinds, "a touch tap that moved 7 dp");

        h.Clear();
        h.Recognizer.Down(3, PointerKind.Mouse, Origin, HandCard);
        h.Recognizer.Up(3, Origin, BoardCard);
        Check.Seq([GestureKind.Down], h.Kinds, "released over another target");

        h.Clear();
        h.Recognizer.Down(4, PointerKind.Mouse, Origin, HandCard);
        h.Recognizer.Up(4, Origin, HandCard, PressButton.Other);
        Check.Seq([GestureKind.Down], h.Kinds, "released with another mouse button");

        h.Clear();
        h.Recognizer.Down(5, PointerKind.Mouse, Origin, HandCard, PressButton.Other);
        h.Recognizer.Up(5, Origin, HandCard, PressButton.Other);
        Check.Seq([], h.Kinds, "a middle press is not read");
    }

    private static void CheckHold()
    {
        foreach (var kind in new[] { PointerKind.Touch, PointerKind.Pen })
        {
            var h = new Harness();
            h.Recognizer.Down(1, kind, Origin, HandCard);
            h.Clock.Advance(299);
            Check.Seq([GestureKind.Down], h.Kinds, kind + ": no hold before 300 ms");
            h.Clock.Advance(1);
            Check.Seq([GestureKind.Down, GestureKind.Hold], h.Kinds, kind + ": hold at 300 ms");
            Check.False(h.Recognizer.Move(1, kind, At(0, -40), InputTarget.Background), kind + ": a held contact does not drag");
            Check.True(h.Recognizer.Up(1, Origin, HandCard), kind + ": the hold's release is handled");
            Check.Seq([GestureKind.Down, GestureKind.Hold, GestureKind.HoldEnd], h.Kinds, kind + ": released, the hold ends and no tap follows");
        }
        var mouse = new Harness();
        mouse.Recognizer.Down(1, PointerKind.Mouse, Origin, HandCard);
        mouse.Clock.Advance(1000);
        mouse.Recognizer.Up(1, Origin, HandCard);
        Check.Seq([GestureKind.Down, GestureKind.Tap], mouse.Kinds, "a long mouse press is a tap, never a hold");

        var moved = new Harness();
        moved.Recognizer.Down(1, PointerKind.Touch, Origin, HandCard);
        moved.Accept = _ => false;
        moved.Recognizer.Move(1, PointerKind.Touch, At(0, -12), InputTarget.Background);
        moved.Clock.Advance(400);
        Check.False(moved.Kinds.Contains(GestureKind.Hold), "movement past the threshold cancels the hold timer");

        var background = new Harness();
        background.Recognizer.Down(1, PointerKind.Touch, Origin, InputTarget.Background);
        background.Clock.Advance(400);
        Check.False(background.Kinds.Contains(GestureKind.Hold), "only cards hold");
    }

    private static void CheckDragThresholds()
    {
        foreach (var (kind, slop) in new[] { (PointerKind.Mouse, 6.0), (PointerKind.Touch, 10.0), (PointerKind.Pen, 10.0) })
        {
            var h = new Harness();
            h.Recognizer.Down(1, kind, Origin, HandCard);
            h.Recognizer.Move(1, kind, At(0, -(slop - 0.5)), InputTarget.Background);
            Check.False(h.Kinds.Contains(GestureKind.DragStart), kind + ": no drag under " + slop);
            Check.True(h.Recognizer.Move(1, kind, At(0, -slop), InputTarget.Background), kind + ": a drag at " + slop);
            Check.Eq(GestureKind.DragStart, h.Seen[^1].Kind, kind + ": DragStart");
            Check.Eq(Origin, h.Seen[^1].Start, kind + ": the drag starts where the press did");
            Check.True(h.Recognizer.Carrying, kind + ": carrying");
        }
        var pan = new Harness();
        pan.Recognizer.Down(1, PointerKind.Touch, Origin, HandCard);
        Check.False(pan.Recognizer.Move(1, PointerKind.Touch, At(-24, 3), InputTarget.Background), "a sideways start is declined (a pan)");
        Check.True(pan.Seen[^1] is { Kind: GestureKind.DragStart, Horizontal: true }, "the declined start was sideways");
        Check.False(pan.Recognizer.Carrying || pan.Recognizer.Pressed, "after a declined start the pointer is the platform's");
        Check.False(pan.Recognizer.Move(1, PointerKind.Touch, At(-60, 3), InputTarget.Background), "later moves are not read");
        Check.False(pan.Recognizer.Up(1, At(-60, 3), HandCard), "nor the release");
        Check.False(pan.Kinds.Contains(GestureKind.Tap), "a pan is not a tap");
    }

    private static void CheckCarry()
    {
        var h = new Harness();
        h.Recognizer.Down(1, PointerKind.Mouse, Origin, HandCard);
        h.Recognizer.Move(1, PointerKind.Mouse, At(0, -10), InputTarget.Background);
        Check.True(h.Recognizer.Move(1, PointerKind.Mouse, At(5, -60), InputTarget.Background), "a carry's move is handled");
        Check.Eq(GestureKind.DragMove, h.Seen[^1].Kind, "DragMove");
        Check.True(h.Recognizer.Up(1, At(5, -80), InputTarget.Background), "the drop is handled");
        Check.Seq([GestureKind.Down, GestureKind.DragStart, GestureKind.DragMove, GestureKind.Drop], h.Kinds, "press, start, move, drop");
        Check.Eq(At(5, -80), h.Seen[^1].Point, "the drop's point");
        Check.False(h.Recognizer.Carrying, "the carry is over");

        // A second pointer ends the carry as a Cancel, never a drop, and both pointers are ignored until lifted.
        h.Clear();
        h.Recognizer.Down(1, PointerKind.Touch, Origin, HandCard);
        h.Recognizer.Move(1, PointerKind.Touch, At(0, -20), InputTarget.Background);
        Check.True(h.Recognizer.Down(2, PointerKind.Touch, At(50, 50), BoardCard), "the second press is swallowed");
        Check.Seq([GestureKind.Down, GestureKind.DragStart, GestureKind.Cancel], h.Kinds, "a second pointer cancels the carry");
        Check.True(h.Recognizer.Move(1, PointerKind.Touch, At(0, -40), InputTarget.Background) && h.Recognizer.Up(2, At(50, 50), BoardCard)
            && h.Recognizer.Up(1, At(0, -40), InputTarget.Background), "both pointers are swallowed until lifted");
        Check.False(h.Kinds.Contains(GestureKind.Drop) || h.Kinds.Contains(GestureKind.Tap), "no drop and no tap");
        h.Clear();
        h.Recognizer.Down(1, PointerKind.Touch, Origin, HandCard);
        h.Recognizer.Up(1, Origin, HandCard);
        Check.Seq([GestureKind.Down, GestureKind.Tap], h.Kinds, "once lifted, the pointers are read again");

        // A second pointer during a hold ends the hold.
        h.Clear();
        h.Recognizer.Down(1, PointerKind.Touch, Origin, HandCard);
        h.Clock.Advance(300);
        h.Recognizer.Down(2, PointerKind.Touch, At(50, 50), BoardCard);
        Check.Seq([GestureKind.Down, GestureKind.Hold, GestureKind.HoldEnd], h.Kinds, "a second pointer ends a hold");
        h.Recognizer.Up(1, Origin, HandCard); h.Recognizer.Up(2, At(50, 50), BoardCard);

        // Capture loss and an explicit cancel end the carry; a silent cancel reports nothing.
        foreach (var end in new Action<PointerRecognizer>[] { r => r.CaptureLost(7), r => r.Cancel(), r => r.Cancel(report: false) })
        {
            h.Clear();
            h.Recognizer.Down(7, PointerKind.Pen, Origin, HandCard);
            h.Recognizer.Move(7, PointerKind.Pen, At(0, -20), InputTarget.Background);
            end(h.Recognizer);
            Check.False(h.Recognizer.Carrying, "the carry ended");
            Check.False(h.Recognizer.Up(7, At(0, -20), InputTarget.Background), "a later release is not a drop");
            Check.False(h.Kinds.Contains(GestureKind.Drop), "no drop");
        }
        Check.Eq(GestureKind.DragStart, h.Seen[^1].Kind, "a silent cancel reports nothing");
    }

    private static void CheckHover()
    {
        var h = new Harness();
        h.Recognizer.Move(1, PointerKind.Mouse, Origin, HandCard);
        Check.Seq([GestureKind.HoverEnter], h.Kinds, "entering a card");
        h.Clock.Advance(299);
        h.Recognizer.Move(1, PointerKind.Mouse, At(2, 0), HandCard);
        Check.Seq([GestureKind.HoverEnter], h.Kinds, "no preview before 300 ms, and moving on the same card does not restart");
        h.Clock.Advance(1);
        Check.Seq([GestureKind.HoverEnter, GestureKind.Hover], h.Kinds, "the preview at 300 ms");
        h.Recognizer.Down(1, PointerKind.Mouse, At(2, 0), HandCard);
        Check.Seq([GestureKind.HoverEnter, GestureKind.Hover, GestureKind.Down, GestureKind.HoverEnd], h.Kinds, "a press ends the preview");
        h.Recognizer.Up(1, At(2, 0), HandCard);
        h.Clear();
        h.Recognizer.Move(1, PointerKind.Mouse, At(200, 0), BoardCard);
        Check.Seq([GestureKind.HoverExit, GestureKind.HoverEnter], h.Kinds, "moving to another card leaves the first");
        Check.Eq(HandCard, h.Seen[0].Target, "the card left");
        h.Recognizer.Leave(At(500, 0));
        h.Clock.Advance(400);
        Check.Seq([GestureKind.HoverExit, GestureKind.HoverEnter, GestureKind.HoverExit], h.Kinds, "leaving the table ends the hover before its preview");

        var touch = new Harness();
        touch.Recognizer.Move(1, PointerKind.Touch, Origin, HandCard);
        touch.Clock.Advance(400);
        Check.Seq([], touch.Kinds, "touch never hovers");

        var control = new Harness();
        control.Recognizer.Move(1, PointerKind.Mouse, Origin, InputTarget.Control);
        control.Clock.Advance(400);
        Check.Seq([GestureKind.HoverEnter], control.Kinds, "a control is entered but never previewed");
    }

    private static void CheckKeysAndInterrupt()
    {
        var h = new Harness();
        h.Recognizer.Down(1, PointerKind.Mouse, Origin, HandCard, PressButton.Secondary);
        h.Recognizer.Key(InputKey.Escape, InputTarget.Background);
        h.Recognizer.Back();
        Check.Seq([GestureKind.Back, GestureKind.Back, GestureKind.Back], h.Kinds, "secondary press, Escape and platform Back");
        // A right-click while the left button is still down, before the drag threshold: Back, and the left release is no tap or drop.
        h.Clear();
        h.Recognizer.Down(3, PointerKind.Mouse, Origin, HandCard);
        Check.True(h.Recognizer.Down(3, PointerKind.Mouse, At(2, 0), HandCard, PressButton.Secondary), "the secondary press is handled");
        Check.False(h.Recognizer.Pressed, "the pending press ended");
        h.Recognizer.Move(3, PointerKind.Mouse, At(3, 0), InputTarget.Background);
        Check.True(h.Recognizer.Up(3, At(3, 0), HandCard), "the primary release is swallowed");
        Check.Seq([GestureKind.Down, GestureKind.Back], h.Kinds, "Back, and no tap or drop after it");
        h.Clear();
        h.Recognizer.Down(3, PointerKind.Mouse, Origin, HandCard); h.Recognizer.Up(3, Origin, HandCard);
        Check.Seq([GestureKind.Down, GestureKind.Tap], h.Kinds, "once lifted, the mouse taps again");
        // A right-click during a carry still leaves the carry to Back (the view's Back cancels it).
        h.Clear();
        h.Recognizer.Down(4, PointerKind.Mouse, Origin, HandCard);
        h.Recognizer.Move(4, PointerKind.Mouse, At(0, -20), InputTarget.Background);
        h.Recognizer.Down(4, PointerKind.Mouse, At(0, -20), InputTarget.Background, PressButton.Secondary);
        Check.Seq([GestureKind.Down, GestureKind.DragStart, GestureKind.Back], h.Kinds, "a right-click during a carry is Back");
        Check.True(h.Recognizer.Carrying, "the carry is Back's to cancel");
        h.Recognizer.Cancel(report: false);

        h.Clear();
        Check.True(h.Recognizer.Key(InputKey.Activate, BoardCard), "Enter on a focused card is handled");
        Check.False(h.Recognizer.Key(InputKey.Activate, InputTarget.Control), "Enter on a focused button is the button's");
        Check.Seq([GestureKind.Tap], h.Kinds, "Enter taps the focused card only");

        h.Clear();
        h.Recognizer.Down(1, PointerKind.Touch, Origin, HandCard);
        h.Recognizer.Interrupt();
        h.Clock.Advance(400);
        Check.False(h.Recognizer.Up(1, Origin, HandCard), "after a redraw the press is forgotten");
        Check.Seq([GestureKind.Down], h.Kinds, "no hold and no tap after a redraw");
        h.Clear();
        h.Recognizer.Move(2, PointerKind.Mouse, Origin, HandCard);
        h.Recognizer.Interrupt();
        h.Clock.Advance(400);
        Check.Seq([GestureKind.HoverEnter], h.Kinds, "a redraw ends a pending hover preview");
        h.Recognizer.Move(2, PointerKind.Mouse, Origin, HandCard);
        Check.Seq([GestureKind.HoverEnter, GestureKind.HoverEnter], h.Kinds, "the next move hovers afresh");
    }

    // ----- Hit test -----

    private static void CheckHitTest()
    {
        var stage = new InputRect(0, 0, 360, 400);
        var active = new StageTarget("active", null, new InputRect(140, 200, 80, 100));
        var bench1 = new StageTarget(null, 1, new InputRect(60, 310, 60, 80));
        var bench2 = new StageTarget(null, 2, new InputRect(150, 310, 60, 80));
        var edge = new StageTarget(null, 3, new InputRect(300, 310, 60, 80));
        StageTarget[] all = [active, bench1, bench2, edge];
        Check.Seq([active], TableHitTest.Targets(new(150, 210), stage, all), "an exact hit");
        Check.Seq([bench2], TableHitTest.Targets(new(170, 299), stage, all, t => t.EmptyBench != null),
            "just inside an ineligible Active, the eligible Bench slot 11 dp away is found");
        Check.Seq([active, bench2], TableHitTest.Targets(new(190, 305), stage, all), "between two eligible targets, both: a tie for the chooser");
        Check.Seq([], TableHitTest.Targets(new(20, 20), stage, all), "nothing near");
        Check.Seq([], TableHitTest.Targets(new(370, 350), stage, all), "outside the stage");
        Check.Seq([], TableHitTest.Targets(new(150, 210), stage, all, t => t.EmptyBench != null), "an expanded area never makes the ineligible Active eligible");
        Check.Seq([bench1], TableHitTest.Targets(new(125, 395), stage, all, t => t.EmptyBench == 1), "within 24 dp of an eligible slot");
        Check.Seq([], TableHitTest.Targets(new(125, 395), stage, all, t => t.EmptyBench == 2), "26 dp from the other slot is too far");

        var row = new PickSlot(PickSlotKind.ChoiceRow, 0, new InputRect(40, 100, 200, 90));
        var first = new PickSlot(PickSlotKind.ChoiceSlot, 1, new InputRect(40, 100, 60, 90));
        var second = new PickSlot(PickSlotKind.ChoiceSlot, 2, new InputRect(140, 100, 60, 90));
        PickSlot[] slots = [row, first, second];
        Check.Eq(first, TableHitTest.PickSlotAt(new(60, 120), slots), "on a slot: the slot, not its row");
        Check.Eq(second, TableHitTest.PickSlotAt(new(206, 120), slots), "within 8 dp of a slot");
        Check.Eq(row, TableHitTest.PickSlotAt(new(120, 120), slots), "between slots: the row");
        Check.Eq(row, TableHitTest.PickSlotAt(new(120, 210), slots), "within 24 dp of the row");
        Check.Eq<PickSlot?>(null, TableHitTest.PickSlotAt(new(120, 240), slots), "away from the row");

        // The opening placement: the Active Spot, two Bench spots and the hand under them.
        var top = new PickSlot(PickSlotKind.OpeningActive, 0, new InputRect(100, 100, 100, 100));
        var left = new PickSlot(PickSlotKind.OpeningBench, 1, new InputRect(60, 220, 80, 80)); var right = new PickSlot(PickSlotKind.OpeningBench, 2, new InputRect(160, 220, 80, 80));
        var held = new PickSlot(PickSlotKind.OpeningHand, 0, new InputRect(0, 310, 300, 90));
        PickSlot[] board = [top, left, right, held];
        Check.Eq(top, TableHitTest.OpeningSpotAt(new(150, 199), board), "on a spot");
        Check.Eq(left, TableHitTest.OpeningSpotAt(new(145, 215), board), "between spots: the nearest");
        Check.Eq(right, TableHitTest.OpeningSpotAt(new(155, 260), board), "between two Bench spots: the nearest");
        Check.Eq(right, TableHitTest.OpeningSpotAt(new(200, 305), board), "above the hand, by a spot");
        Check.Eq(held, TableHitTest.OpeningSpotAt(new(200, 315), board), "on the hand, though a spot is near");
        Check.Eq<PickSlot?>(null, TableHitTest.OpeningSpotAt(new(30, 150), board), "away from every spot");
    }

    // ----- Router -----

    private sealed record Case(string Row, Gesture Gesture, Action<Facts> Setup, IntentKind Expected);

    private static Gesture G(GestureKind kind, InputTarget target, DropHit? drop = null, bool sideways = false) =>
        new(kind, target, sideways ? At(-30, 2) : At(2, -30), Origin, drop);
    private static DropHit Drop(CarryKind carry = CarryKind.Card, bool admitted = true, bool inside = true, int offers = 0, bool zone = false, int plays = 0, bool slot = false) =>
        new(carry, admitted, inside, offers, zone, plays, slot);
    private static InputTarget Card(TargetKind kind, string id) => InputTarget.Card(kind, id);

    private static IEnumerable<Case> Cases()
    {
        static void Nothing(Facts _) { }
        // Visible card: desktop hover / touch hold, and the hand's two holds.
        yield return new("Desktop hover", G(GestureKind.HoverEnter, HandCard), Nothing, IntentKind.Highlight);
        yield return new("Desktop hover", G(GestureKind.Hover, BoardCard), Nothing, IntentKind.Preview);
        yield return new("Desktop hover on an old render", G(GestureKind.Hover, BoardCard), f => f.Live = false, IntentKind.None);
        yield return new("Desktop hover: mouse-out closes", G(GestureKind.HoverExit, HandCard), Nothing, IntentKind.Unhover);
        yield return new("Desktop hover: a press closes", G(GestureKind.HoverEnd, BoardCard), Nothing, IntentKind.ClosePreview);
        yield return new("Hover over a control", G(GestureKind.HoverEnter, InputTarget.Control), Nothing, IntentKind.None);
        yield return new("Hand holds: the first hold expands", G(GestureKind.Hold, HandCard), Nothing, IntentKind.ExpandHand);
        yield return new("Hand holds: a hold on the expanded hand inspects", G(GestureKind.Hold, HandCard), f => f.HandExpanded = true, IntentKind.Preview);
        yield return new("Touch hold on a card in play", G(GestureKind.Hold, Card(TargetKind.BoardCard, "opp")), Nothing, IntentKind.Preview);
        yield return new("Touch hold on the parked card", G(GestureKind.Hold, Card(TargetKind.ParkedCard, "h1")), f => f.Targeting = true, IntentKind.Preview);
        yield return new("Touch hold: release closes", G(GestureKind.HoldEnd, HandCard), Nothing, IntentKind.ClosePreview);
        yield return new("Hand holds: a press away collapses", G(GestureKind.Down, BoardCard), f => f.HandExpanded = true, IntentKind.CollapseHand);
        yield return new("Hand holds: a press in the hand keeps it", G(GestureKind.Down, Card(TargetKind.HandCard, "h2")), f => f.HandExpanded = true, IntentKind.None);
        yield return new("Hand holds: the hand area keeps it", G(GestureKind.Down, new InputTarget(TargetKind.HandArea)), f => f.HandExpanded = true, IntentKind.None);
        yield return new("Hand holds: a hand pick keeps it open", G(GestureKind.Down, BoardCard), f => { f.HandExpanded = true; f.HandPick = true; }, IntentKind.None);

        // Current own card: tap/click; read-only or opponent card.
        yield return new("Current own card: a play that needs a target", G(GestureKind.Tap, HandCard), f => { f.Playable.Add("h1"); f.Targeted.Add("h1"); }, IntentKind.SelectSource);
        yield return new("Current own card: a play with no target", G(GestureKind.Tap, HandCard), f => f.Playable.Add("h1"), IntentKind.SelectSourceAndInspect);
        yield return new("Current own card in play: pinned rows", G(GestureKind.Tap, BoardCard), Nothing, IntentKind.Inspect);
        yield return new("Read-only hand card", G(GestureKind.Tap, HandCard), Nothing, IntentKind.Inspect);
        yield return new("Opponent card", G(GestureKind.Tap, Card(TargetKind.BoardCard, "opp")), Nothing, IntentKind.Inspect);
        yield return new("Opponent / AI turn: inspection stays", G(GestureKind.Tap, HandCard), f => { f.Phase = MatchPhase.Waiting; f.Admitted = false; f.Playable.Add("h1"); }, IntentKind.Inspect);
        yield return new("Before a match", G(GestureKind.Tap, HandCard), f => { f.Started = false; f.Phase = MatchPhase.NoMatch; }, IntentKind.Inspect);
        yield return new("Catch-up: not admitted", G(GestureKind.Tap, HandCard), f => { f.Admitted = false; f.Playable.Add("h1"); }, IntentKind.Inspect);
        yield return new("Token change: an old render's tap", G(GestureKind.Tap, HandCard), f => { f.Live = false; f.Playable.Add("h1"); }, IntentKind.None);
        yield return new("Inspection backdrop", G(GestureKind.Tap, new InputTarget(TargetKind.Backdrop)), f => { f.OverlayVisible = true; f.OverlayClosable = true; }, IntentKind.CloseOverlay);
        yield return new("Overlay content", G(GestureKind.Tap, new InputTarget(TargetKind.OverlayContent)), f => { f.OverlayVisible = true; f.OverlayClosable = true; }, IntentKind.None);
        yield return new("Revealed or discarded card: tap inspects", G(GestureKind.Tap, Card(TargetKind.ShownCard, "s1")), f => { f.OverlayVisible = true; f.OverlayClosable = true; }, IntentKind.Inspect);
        yield return new("Revealed or discarded card: hold previews", G(GestureKind.Hold, Card(TargetKind.ShownCard, "s1")), f => { f.OverlayVisible = true; f.OverlayClosable = true; }, IntentKind.Preview);
        yield return new("Explicit control", G(GestureKind.Tap, InputTarget.Control), f => f.Targeting = true, IntentKind.None);
        yield return new("Energy orb tap is its button's", G(GestureKind.Tap, new InputTarget(TargetKind.EnergyOrb)), f => f.CanAttachEnergy = true, IntentKind.None);
        yield return new("Error notice", G(GestureKind.Tap, new InputTarget(TargetKind.Notice)), Nothing, IntentKind.DismissNotice);

        // Own hand card: drag.
        yield return new("Own hand card: vertical drag carries", G(GestureKind.DragStart, HandCard), f => f.Playable.Add("h1"), IntentKind.CarryCard);
        yield return new("Own hand card: horizontal drag pans", G(GestureKind.DragStart, HandCard, sideways: true), f => f.Playable.Add("h1"), IntentKind.Pan);
        yield return new("Own hand card: read-only drag", G(GestureKind.DragStart, HandCard), Nothing, IntentKind.None);
        yield return new("Own hand card: drag while not admitted", G(GestureKind.DragStart, HandCard), f => { f.Playable.Add("h1"); f.Admitted = false; }, IntentKind.None);
        yield return new("Card in play: no drag", G(GestureKind.DragStart, BoardCard), Nothing, IntentKind.None);
        yield return new("Energy orb drag", G(GestureKind.DragStart, new InputTarget(TargetKind.EnergyOrb)), f => f.CanAttachEnergy = true, IntentKind.CarryEnergy);
        yield return new("Energy orb drag, nothing to attach", G(GestureKind.DragStart, new InputTarget(TargetKind.EnergyOrb)), Nothing, IntentKind.None);

        yield return new("Deck editor: drag the deck's row", G(GestureKind.DragStart, new InputTarget(TargetKind.CardRow), sideways: true), f => f.OverlayVisible = true, IntentKind.DragRow);
        yield return new("Deck editor: a tap on the row is its list's", G(GestureKind.Tap, new InputTarget(TargetKind.CardRow)), f => { f.OverlayVisible = true; f.OverlayClosable = true; }, IntentKind.None);

        // Drops.
        yield return new("Release on one eligible target", G(GestureKind.Drop, HandCard, Drop(offers: 1)), Nothing, IntentKind.Submit);
        yield return new("Release on several offers: chooser", G(GestureKind.Drop, HandCard, Drop(offers: 2)), Nothing, IntentKind.ChooseOffer);
        yield return new("Release inside the stage away from targets: park", G(GestureKind.Drop, HandCard, Drop()), Nothing, IntentKind.Park);
        yield return new("Release outside the stage: cancel", G(GestureKind.Drop, HandCard, Drop(inside: false)), Nothing, IntentKind.CancelTargeting);
        yield return new("Release after the publication changed: cancel", G(GestureKind.Drop, HandCard, Drop(admitted: false, offers: 1)), Nothing, IntentKind.CancelTargeting);
        yield return new("Energy released off every recipient", G(GestureKind.Drop, new InputTarget(TargetKind.EnergyOrb), Drop(CarryKind.Energy)), Nothing, IntentKind.CancelTargeting);
        yield return new("Energy released on its recipient", G(GestureKind.Drop, new InputTarget(TargetKind.EnergyOrb), Drop(CarryKind.Energy, offers: 1)), Nothing, IntentKind.Submit);
        yield return new("Play zone, one play", G(GestureKind.Drop, HandCard, Drop(zone: true, plays: 1)), Nothing, IntentKind.Play);
        yield return new("Play zone, several plays", G(GestureKind.Drop, HandCard, Drop(zone: true, plays: 2)), Nothing, IntentKind.ChoosePlay);
        yield return new("A target in the play zone wins", G(GestureKind.Drop, HandCard, Drop(offers: 1, zone: true, plays: 1)), Nothing, IntentKind.Submit);

        // Parked draft.
        yield return new("Parked draft: tap an eligible card", G(GestureKind.Tap, Card(TargetKind.BoardCard, "active")), f => { f.Targeting = true; f.Targets.Add("active"); }, IntentKind.Target);
        yield return new("Parked draft: tap an eligible empty slot", G(GestureKind.Tap, new InputTarget(TargetKind.EmptyBench, Number: 2)), f => { f.Targeting = true; f.EmptyTargets.Add(2); }, IntentKind.Target);
        yield return new("Parked draft: tap an ineligible empty slot", G(GestureKind.Tap, new InputTarget(TargetKind.EmptyBench, Number: 3)), f => { f.Targeting = true; f.EmptyTargets.Add(2); }, IntentKind.CancelTargeting);
        yield return new("Parked draft: tap an ineligible card", G(GestureKind.Tap, Card(TargetKind.BoardCard, "opp")), f => f.Targeting = true, IntentKind.CancelTargeting);
        yield return new("Parked draft: tap the table", G(GestureKind.Tap, InputTarget.Background), f => f.Targeting = true, IntentKind.CancelTargeting);
        yield return new("Parked draft: tap the hand area", G(GestureKind.Tap, new InputTarget(TargetKind.HandArea)), f => f.Targeting = true, IntentKind.CancelTargeting);
        yield return new("Parked draft: tap the parked card inspects it", G(GestureKind.Tap, Card(TargetKind.ParkedCard, "h1")), f => f.Targeting = true, IntentKind.Inspect);
        yield return new("Parked draft: a control's tap is not a backdrop tap", G(GestureKind.Tap, InputTarget.Control), f => f.Targeting = true, IntentKind.None);
        yield return new("Draft overlay: the chooser's scrim steps back", G(GestureKind.Tap, new InputTarget(TargetKind.Backdrop)), f => { f.Targeting = true; f.OverlayVisible = true; }, IntentKind.Back);
        yield return new("Draft overlay: a tap under an open overlay is not a cancel", G(GestureKind.Tap, InputTarget.Background), f => { f.Targeting = true; f.OverlayVisible = true; }, IntentKind.None);
        yield return new("An empty slot with no draft", G(GestureKind.Tap, new InputTarget(TargetKind.EmptyBench, Number: 1)), Nothing, IntentKind.None);
        yield return new("The table with no draft", G(GestureKind.Tap, InputTarget.Background), Nothing, IntentKind.None);

        // Escape, right-click, Android Back; cancellation.
        yield return new("Back", G(GestureKind.Back, InputTarget.Background), f => f.Targeting = true, IntentKind.Back);
        yield return new("Back during a choice", G(GestureKind.Back, HandCard), f => f.Phase = MatchPhase.Choosing, IntentKind.Back);
        yield return new("Pointer cancellation", G(GestureKind.Cancel, HandCard), Nothing, IntentKind.CancelGesture);

        // Required engine pending choice, opening placement, cardinality.
        yield return new("Choice on the board: tap a candidate", G(GestureKind.Tap, BoardCard), f => { f.Phase = MatchPhase.Choosing; f.PicksOnTable = true; f.Candidates.Add("b1"); }, IntentKind.PickEntry);
        yield return new("Choice on the board: tap another card inspects", G(GestureKind.Tap, Card(TargetKind.BoardCard, "b2")), f => { f.Phase = MatchPhase.Choosing; f.PicksOnTable = true; f.Candidates.Add("b1"); }, IntentKind.Inspect);
        yield return new("Hand pick: tap a candidate", G(GestureKind.Tap, HandCard), f => { f.Phase = MatchPhase.Choosing; f.PicksOnTable = true; f.HandPick = true; f.Candidates.Add("h1"); }, IntentKind.PickEntry);
        yield return new("List pick: tap a candidate", G(GestureKind.Tap, Card(TargetKind.CandidateCard, "c1")), f => f.Phase = MatchPhase.Choosing, IntentKind.PickEntry);
        yield return new("List pick: drag a candidate to the slots", G(GestureKind.DragStart, Card(TargetKind.CandidateCard, "c1"), sideways: true), f => { f.PicksBySlot = true; f.Candidates.Add("c1"); }, IntentKind.CarryPick);
        yield return new("Choice: dragging while peeking does nothing", G(GestureKind.DragStart, Card(TargetKind.CandidateCard, "c1")), f => { f.PicksBySlot = true; f.Peeking = true; f.Candidates.Add("c1"); }, IntentKind.None);
        yield return new("Choice cardinality: tap a filled slot", G(GestureKind.Tap, new InputTarget(TargetKind.ChoiceSlotCard, "c1", Entry: "e1")), Nothing, IntentKind.ReturnPick);
        yield return new("Candidate let go on a slot", G(GestureKind.Drop, HandCard, Drop(CarryKind.Pick, slot: true)), Nothing, IntentKind.DropPick);
        yield return new("Candidate let go elsewhere", G(GestureKind.Drop, HandCard, Drop(CarryKind.Pick)), Nothing, IntentKind.None);
        yield return new("Candidate let go after the publication changed", G(GestureKind.Drop, HandCard, Drop(CarryKind.Pick, admitted: false, slot: true)), Nothing, IntentKind.None);
        yield return new("Opening: tap a candidate", G(GestureKind.Tap, HandCard), f => { f.Phase = MatchPhase.Opening; f.Candidates.Add("h1"); }, IntentKind.PlaceOpening);
        yield return new("Opening: tap a placed card", G(GestureKind.Tap, Card(TargetKind.BoardCard, "h1")), f => { f.Phase = MatchPhase.Opening; f.Candidates.Add("h1"); }, IntentKind.PlaceOpening);
        yield return new("Opening: drag a placed card", G(GestureKind.DragStart, Card(TargetKind.BoardCard, "h1")), f => { f.Phase = MatchPhase.Opening; f.PicksBySlot = true; f.Candidates.Add("h1"); }, IntentKind.CarryPick);
        yield return new("Opening: an empty Bench spot has nothing to do", G(GestureKind.Tap, new InputTarget(TargetKind.EmptyBench, Number: 1)), f => f.Phase = MatchPhase.Opening, IntentKind.None);
        yield return new("Opening: drag a candidate (even sideways from the hand? no: the hand pans)", G(GestureKind.DragStart, HandCard, sideways: true),
            f => { f.Phase = MatchPhase.Opening; f.PicksBySlot = true; f.Candidates.Add("h1"); }, IntentKind.Pan);
        yield return new("Opening: drag a candidate up to the board", G(GestureKind.DragStart, HandCard), f => { f.Phase = MatchPhase.Opening; f.PicksBySlot = true; f.Candidates.Add("h1"); }, IntentKind.CarryPick);
    }

    private static void CheckInteractionTable()
    {
        int count = 0;
        foreach (var c in Cases())
        {
            var facts = new Facts();
            c.Setup(facts);
            var intent = IntentRouter.Route(c.Gesture, facts);
            Check.Eq(c.Expected, intent.Kind, $"{c.Row}: {c.Gesture.Kind} on {c.Gesture.Target.Kind} (rule: {IntentRouter.Match(c.Gesture, facts)?.When ?? "none"})");
            if (intent.Kind != IntentKind.None)
            {
                Check.Eq(c.Gesture.Target.CardId, intent.CardId, c.Row + ": the intent names the target's card");
                Check.Eq(c.Gesture.Target.Number, intent.Bench, c.Row + ": the intent names the target's Bench slot");
            }
            count++;
        }
        Check.True(count >= 70, "the table has its cases");
        // Every rule is reached by at least one case, so none is dead.
        var used = Cases().Select(c => { var f = new Facts(); c.Setup(f); return IntentRouter.Match(c.Gesture, f); }).OfType<IntentRule>().ToHashSet();
        foreach (var rule in IntentRouter.Rules)
            Check.True(used.Contains(rule), $"a case reaches the rule '{rule.Gesture} on {string.Join("/", rule.Targets)} when {rule.When}'");
    }

    private static void CheckModalityNeutral()
    {
        var facts = new Facts();
        facts.Playable.Add("h1"); facts.Targeted.Add("h1");
        List<IntentKind> Run(Action<PointerRecognizer> input)
        {
            var intents = new List<IntentKind>();
            var clock = new ManualScheduler();
            var recognizer = new PointerRecognizer(clock, g =>
            {
                var intent = IntentRouter.Route(g, facts);
                if (intent.Kind != IntentKind.None) intents.Add(intent.Kind);
                return intent.Kind is not (IntentKind.None or IntentKind.Pan);
            });
            input(recognizer);
            clock.Advance(50);
            return intents;
        }
        var tap = new[] { IntentKind.SelectSource };
        foreach (var kind in new[] { PointerKind.Mouse, PointerKind.Touch, PointerKind.Pen })
        {
            Check.Seq(tap, Run(r => { r.Down(1, kind, Origin, HandCard); r.Up(1, At(1, 1), HandCard); }), kind + " tap");
            Check.Seq([IntentKind.CarryCard], Run(r => { r.Down(1, kind, Origin, HandCard); r.Move(1, kind, At(0, -20), InputTarget.Background); r.Up(1, At(0, -150), InputTarget.Background); })
                .Take(1), kind + " drag");
        }
        Check.Seq(tap, Run(r => r.Key(InputKey.Activate, HandCard)), "Enter on the focused card");
        Check.Seq([IntentKind.Back], Run(r => r.Key(InputKey.Escape, InputTarget.Background)), "Escape");
        Check.Seq([IntentKind.Back], Run(r => r.Back()), "Android Back");
        Check.Seq([IntentKind.Back], Run(r => r.Down(1, PointerKind.Mouse, Origin, HandCard, PressButton.Secondary)), "right-click");

        // No pointer kind reaches the router: neither a gesture nor the facts carry one.
        foreach (var type in new[] { typeof(Gesture), typeof(InputTarget), typeof(DropHit), typeof(IIntentFacts), typeof(Intent) })
            foreach (var property in type.GetProperties())
                Check.False(property.PropertyType == typeof(PointerKind), type.Name + "." + property.Name + " carries a pointer kind");
        foreach (var method in typeof(IntentRouter).GetMethods())
            Check.False(method.GetParameters().Any(p => p.ParameterType == typeof(PointerKind)), "IntentRouter." + method.Name + " takes a pointer kind");
    }

    // ----- Page and sources -----

    private static string PagePath => Path.Combine(World.RepoRoot(), "docs/client/architecture/input-and-intents.md");

    /// <summary>The routing table as the page shows it.</summary>
    internal static IEnumerable<string> RuleRows()
    {
        int n = 0;
        foreach (var rule in IntentRouter.Rules)
            yield return $"| {++n} | `{rule.Gesture}` | {(rule.Targets.IsEmpty ? "any" : string.Join(", ", rule.Targets.Select(t => "`" + t + "`")))} | {rule.When} | `{rule.Intent}` | {rule.Row} |";
    }

    private static void CheckPage()
    {
        var lines = File.ReadAllLines(PagePath);
        int marker = Array.IndexOf(lines, "<!-- intent-rules -->");
        Check.True(marker >= 0, "the page marks its routing table");
        var table = lines.Skip(marker + 3).TakeWhile(l => l.StartsWith('|')).ToArray();
        var expected = RuleRows().ToArray();
        if (!table.SequenceEqual(expected))
            throw new Exception("The page's routing table differs from IntentRouter.Rules. Expected:\n" + string.Join("\n", expected));
    }

    private static void CheckClientSources()
    {
        string scene = Path.Combine(World.RepoRoot(), "clients/PocketEngine.Client.Avalonia");
        var files = Directory.GetFiles(scene, "*.cs");
        Check.True(files.Any(f => Path.GetFileName(f) == "TableInput.cs"), "the input adapter exists");
        var pointer = new Regex(@"\b(Pointer(Pressed|Released|Moved|Entered|Exited|CaptureLost)(Event)?\s*\+=|Pointer(Pressed|Released|Moved|Entered|Exited|CaptureLost)Event\b|PointerType\.|\bIPointer\b)");
        var names = new Regex(@"\.Name\s*(==|!=)|\.Name\s+is\b|Name\?\.StartsWith|\bname\.StartsWith|""parked_card""\s*[!=]=|==\s*""(opening|choice)_slot");
        foreach (string file in files)
        {
            string name = Path.GetFileName(file), text = File.ReadAllText(file);
            Check.False(Regex.IsMatch(text, @"\basync\s+void\b"), name + " has an async void (TD-17)");
            if (name == "TableInput.cs") continue;
            Check.False(pointer.IsMatch(text), name + " reads pointers itself (only TableInput does)");
            bool sceneFile = SceneDecompositionTests.SceneFiles.Contains(name) || name is "CardTile.cs" or "HandFan.cs" or "BattlefieldStage.cs";
            if (sceneFile) Check.False(names.IsMatch(text), name + " decides something by a control's name (TD-10)");
        }
        string tile = File.ReadAllText(Path.Combine(scene, "CardTile.cs"));
        Check.False(tile.Contains("DispatcherTimer", StringComparison.Ordinal) || tile.Contains("TimeSpan.FromMilliseconds(300)", StringComparison.Ordinal),
            "CardTile keeps a timer of its own");
        Check.False(Regex.IsMatch(File.ReadAllText(Path.Combine(scene, "TableInteraction.cs")), @"Math\.Max\(6|threshold"), "the view keeps a drag threshold of its own");
    }
}
