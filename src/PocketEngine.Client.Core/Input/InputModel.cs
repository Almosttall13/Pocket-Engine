namespace PocketEngine.Client.Core;

// The input model (Milestone 4 B3, client audit §4.4, TD-09): raw pointer, key and Back input becomes gestures in one recognizer, a hit
// tester gives each gesture a typed target, and the intent router turns gesture, target and the table's facts into what the player meant.
// Modality (mouse, touch, pen, keys) decides only how the recognizer reads raw input; it never reaches the router.

/// <summary>A point in the table view's coordinates, in logical pixels (dp).</summary>
public readonly record struct InputPoint(double X, double Y)
{
    public double DistanceTo(InputPoint other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));
}

/// <summary>A rectangle in logical pixels, with the few operations hit testing needs.</summary>
public readonly record struct InputRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public bool Contains(InputPoint point) => point.X >= X && point.X <= Right && point.Y >= Y && point.Y <= Bottom;
    public InputRect Inflate(double by) => new(X - by, Y - by, Width + 2 * by, Height + 2 * by);
    public InputRect Intersect(InputRect other)
    {
        double left = Math.Max(X, other.X), top = Math.Max(Y, other.Y), right = Math.Min(Right, other.Right), bottom = Math.Min(Bottom, other.Bottom);
        return right < left || bottom < top ? default : new(left, top, right - left, bottom - top);
    }
}

/// <summary>What produced a pointer: only the recognizer reads it.</summary>
public enum PointerKind { Mouse, Touch, Pen }

/// <summary>Which button a press used. Touch and pen contacts are Primary.</summary>
public enum PressButton { Primary, Secondary, Other }

/// <summary>The keys the table reads itself. Enter and Space activate the focused card; Escape is Back.</summary>
public enum InputKey { Activate, Escape }

/// <summary>What a gesture landed on, as the hit tester names it from its typed registries (never from control names).</summary>
public enum TargetKind
{
    /// <summary>The table itself: the stage between cards, a banner, anything that takes no input of its own.</summary>
    Background,
    /// <summary>The hand area around the hand's cards.</summary>
    HandArea,
    /// <summary>One of the player's hand cards.</summary>
    HandCard,
    /// <summary>A card in play on either board, or the Stadium.</summary>
    BoardCard,
    /// <summary>The card parked at the stage's edge while its targeting draft waits (C2).</summary>
    ParkedCard,
    /// <summary>A candidate card in the list pick tray (G3).</summary>
    CandidateCard,
    /// <summary>A card on the sheet of revealed cards or a discard pile: it can only be looked at.</summary>
    ShownCard,
    /// <summary>A card already in one of a choice's numbered slots; Entry names the answer.</summary>
    ChoiceSlotCard,
    /// <summary>One of the player's empty Bench slots; Number is the Bench number, from 1.</summary>
    EmptyBench,
    /// <summary>The Energy orb (this turn's Energy).</summary>
    EnergyOrb,
    /// <summary>The overlay's scrim around a drawer, inspection or chooser.</summary>
    Backdrop,
    /// <summary>Somewhere inside an open overlay that is not one of its controls.</summary>
    OverlayContent,
    /// <summary>A row of cards that a mouse drags sideways (the deck being changed). A finger scrolls it as the toolkit does, so for touch it is overlay content.</summary>
    CardRow,
    /// <summary>The error notice.</summary>
    Notice,
    /// <summary>An explicit control (a button, a scroll bar): it handles its own press and click.</summary>
    Control,
}

/// <summary>A typed hit: a kind and, for cards and slots, which one.</summary>
public sealed record InputTarget(TargetKind Kind, string? CardId = null, int? Number = null, string? Entry = null)
{
    public static readonly InputTarget Background = new(TargetKind.Background);
    public static readonly InputTarget Control = new(TargetKind.Control);
    /// <summary>A card the table draws as a tile: these take hover, hold, tap and drag.</summary>
    public bool IsCard => Kind is TargetKind.HandCard or TargetKind.BoardCard or TargetKind.ParkedCard or TargetKind.CandidateCard or TargetKind.ShownCard;
    public static InputTarget Card(TargetKind kind, string id) => new(kind, id);
}

/// <summary>The gestures the recognizer produces, whatever the modality.</summary>
public enum GestureKind
{
    /// <summary>A pointer went down (on anything). Used only for "a press elsewhere collapses the hand".</summary>
    Down,
    /// <summary>Press and release in place, or Enter/Space on a focused card.</summary>
    Tap,
    /// <summary>A touch or pen contact held still for the hold delay.</summary>
    Hold,
    /// <summary>The held contact was lifted or cancelled.</summary>
    HoldEnd,
    /// <summary>The mouse came over a target.</summary>
    HoverEnter,
    /// <summary>The mouse stayed over a card for the hover delay without a press.</summary>
    Hover,
    /// <summary>A press ended a hover that had shown its preview; the pointer is still over the card.</summary>
    HoverEnd,
    /// <summary>The mouse left a target.</summary>
    HoverExit,
    /// <summary>A press moved past the drag threshold. The router decides whether it carries something or is a pan.</summary>
    DragStart,
    /// <summary>The carried thing moved.</summary>
    DragMove,
    /// <summary>The carried thing was let go.</summary>
    Drop,
    /// <summary>The carry ended without a drop: capture lost, a second pointer, focus lost, the surface left Ready.</summary>
    Cancel,
    /// <summary>Escape, Android Back or a secondary press.</summary>
    Back,
}

/// <summary>What is being carried in a drag, decided when the router accepts its start.</summary>
public enum CarryKind { None, Card, Pick, Energy }

/// <summary>
/// What the hit tester found under a drop: whether it is on the stage, how many offers the eligible targets under it hold (exact hits first,
/// then the 24 dp expansion), whether it is in the play zone and how many offers play there, whether it is over a pick slot, and whether the
/// publication the carry started on is still the admitted one.
/// </summary>
public sealed record DropHit(CarryKind Carry, bool StampAdmitted, bool InsideStage, int TargetOffers, bool InPlayZone, int PlayOffers, bool OnPickSlot);

/// <summary>One gesture: its kind, its typed target, where it happened and started, and for a drop what the hit tester found.</summary>
public sealed record Gesture(GestureKind Kind, InputTarget Target, InputPoint Point = default, InputPoint Start = default, DropHit? Drop = null)
{
    /// <summary>A drag that started mostly sideways (a pan of the hand).</summary>
    public bool Horizontal => Math.Abs(Point.X - Start.X) > Math.Abs(Point.Y - Start.Y);
}

/// <summary>
/// The shared timing and geometry of the interaction table, in one place: hover and hold 300 ms, drag thresholds 6 px (mouse, or the
/// platform's if larger) and 10 dp (touch, pen), a tap that moved less than 10 dp, and the 24 dp drop expansion.
/// </summary>
public sealed record InputTiming(TimeSpan Hold, TimeSpan Hover, double MouseSlop, double TouchSlop, double TapTolerance, double DropExpansion)
{
    public static readonly InputTiming Default = new(TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300), 6, 10, 10, 24);
    public double SlopFor(PointerKind kind) => kind == PointerKind.Mouse ? MouseSlop : TouchSlop;
}

/// <summary>Runs an action once after a delay on the input thread. The client uses the UI dispatcher; tests use a manual clock.</summary>
public interface IInputScheduler
{
    IDisposable After(TimeSpan delay, Action action);
}
