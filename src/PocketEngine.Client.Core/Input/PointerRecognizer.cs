namespace PocketEngine.Client.Core;

/// <summary>
/// Turns raw pointer, key and Back input into <see cref="Gesture"/>s (Milestone 4 B3, TD-09). It is the one place that holds the tap slop, the
/// 300 ms hold (touch and pen) and the 300 ms hover (mouse only), so no control keeps timers or thresholds of its own. It knows nothing of
/// cards or the match: the client's adapter names each target through the hit tester and passes the gestures on to the intent router.
/// <para>
/// One pointer at a time: a second pointer while one is pressed or carrying cancels it (a carry is never turned into a drop) and both are
/// ignored until they are lifted. A press that moves past the drag threshold asks the sink whether that starts a carry; when the sink says
/// no (a horizontal pan of the hand, a card that cannot move), the press is dropped and the platform's own scrolling has the pointer.
/// </para>
/// </summary>
public sealed class PointerRecognizer
{
    private readonly IInputScheduler _scheduler;
    private readonly Func<Gesture, bool> _sink;
    private readonly HashSet<int> _suppressed = [];
    private Press? _press;
    private (int Pointer, InputTarget Target, InputPoint Start)? _carry;
    private InputTarget _hovered = InputTarget.Background;
    private IDisposable? _hoverTimer;
    private bool _hoverShown;

    private sealed class Press(int pointer, PointerKind kind, InputPoint start, InputTarget target)
    {
        public int Pointer { get; } = pointer;
        public PointerKind Kind { get; } = kind;
        public InputPoint Start { get; } = start;
        public InputTarget Target { get; } = target;
        public bool Held { get; set; }
        public IDisposable? Timer { get; set; }
    }

    /// <param name="sink">Receives each gesture; returns whether it was acted on (for DragStart: whether a carry began).</param>
    public PointerRecognizer(IInputScheduler scheduler, Func<Gesture, bool> sink, InputTiming? timing = null)
    {
        _scheduler = scheduler; _sink = sink; Timing = timing ?? InputTiming.Default;
    }

    public InputTiming Timing { get; set; }
    /// <summary>True while a pointer carries something.</summary>
    public bool Carrying => _carry != null;
    /// <summary>The pointer that carries something, if any.</summary>
    public int? CarryPointer => _carry?.Pointer;
    /// <summary>True while a press is tracked (before it becomes a tap, hold or carry).</summary>
    public bool Pressed => _press != null;
    /// <summary>The target the mouse is over.</summary>
    public InputTarget Hovered => _hovered;

    /// <summary>A pointer went down on <paramref name="target"/>. Returns true when the press must not reach the controls under it.</summary>
    public bool Down(int pointer, PointerKind kind, InputPoint at, InputTarget target, PressButton button = PressButton.Primary)
    {
        if (_suppressed.Contains(pointer)) return true;
        int? other = _carry?.Pointer ?? _press?.Pointer;
        if (other is int first && first != pointer)
        {
            // A second pointer: end what the first one was doing, never as a drop, and ignore both until they are lifted.
            _suppressed.Add(first); _suppressed.Add(pointer);
            EndPress(); EndCarry(emit: true);
            return true;
        }
        if (button == PressButton.Secondary)
        {
            // A secondary press during a primary one ends that press first (and its hold), so the later primary release is no tap: one
            // interaction, one action. The pointer is ignored until it is lifted. A carry is left to Back, which cancels it.
            if (_press is { } pending && pending.Pointer == pointer) { EndPress(); _suppressed.Add(pointer); }
            Emit(new(GestureKind.Back, target, at, at));
            return true;
        }
        if (button == PressButton.Other) return false;
        Emit(new(GestureKind.Down, target, at, at));
        // A press ends a hover preview (the card stays highlighted while the mouse is over it).
        _hoverTimer?.Dispose(); _hoverTimer = null;
        if (_hoverShown) { _hoverShown = false; Emit(new(GestureKind.HoverEnd, _hovered, at, at)); }
        EndPress();
        var press = _press = new Press(pointer, kind, at, target);
        if (kind != PointerKind.Mouse && target.IsCard)
            press.Timer = _scheduler.After(Timing.Hold, () =>
            {
                if (!ReferenceEquals(_press, press) || press.Held) return;
                press.Held = true;
                Emit(new(GestureKind.Hold, press.Target, press.Start, press.Start));
            });
        return false;
    }

    /// <summary>A pointer moved; <paramref name="over"/> is the target under it. Returns true when the move belongs to a carry.</summary>
    public bool Move(int pointer, PointerKind kind, InputPoint at, InputTarget over)
    {
        if (_suppressed.Contains(pointer)) return true;
        if (_carry is { } carry && carry.Pointer == pointer) { Emit(new(GestureKind.DragMove, carry.Target, at, carry.Start)); return true; }
        if (_press is { } press && press.Pointer == pointer)
        {
            // Once held, the contact stays a hold (its preview shows) until it is lifted, whatever it does.
            if (press.Held || at.DistanceTo(press.Start) < Timing.SlopFor(press.Kind)) return false;
            EndPress();
            if (!Emit(new(GestureKind.DragStart, press.Target, at, press.Start))) return false;
            _carry = (pointer, press.Target, press.Start);
            return true;
        }
        if (kind == PointerKind.Mouse && _press == null && _carry == null) HoverOver(over, at);
        return false;
    }

    /// <summary>A pointer was lifted over <paramref name="over"/>. Returns true when the release must not reach the controls under it.</summary>
    public bool Up(int pointer, InputPoint at, InputTarget over, PressButton button = PressButton.Primary)
    {
        if (_suppressed.Remove(pointer)) return true;
        if (_carry is { } carry && carry.Pointer == pointer)
        {
            _carry = null;
            Emit(new(GestureKind.Drop, carry.Target, at, carry.Start));
            return true;
        }
        if (_press is not { } press || press.Pointer != pointer) return false;
        _press = null; press.Timer?.Dispose();
        if (press.Held) { Emit(new(GestureKind.HoldEnd, press.Target, at, press.Start)); return true; }
        if (button != PressButton.Primary || at.DistanceTo(press.Start) >= Timing.TapTolerance || over != press.Target) return false;
        return Emit(new(GestureKind.Tap, press.Target, at, press.Start));
    }

    /// <summary>The pointer lost its capture to something else (a scroll took it, the window lost it): a carry is cancelled, a press dropped.</summary>
    public void CaptureLost(int pointer)
    {
        if (_carry?.Pointer == pointer) EndCarry(emit: true);
        if (_press?.Pointer == pointer) EndPress();
    }

    /// <summary>The mouse left the table.</summary>
    public void Leave(InputPoint at) => HoverOver(InputTarget.Background, at);

    /// <summary>A key: Enter or Space taps the focused card (other focused controls handle it themselves); Escape is Back.</summary>
    public bool Key(InputKey key, InputTarget focused) => key switch
    {
        InputKey.Escape => Emit(new(GestureKind.Back, focused)),
        InputKey.Activate when focused.IsCard => Emit(new(GestureKind.Tap, focused)),
        _ => false,
    };

    /// <summary>The platform's Back (Android).</summary>
    public bool Back() => Emit(new(GestureKind.Back, InputTarget.Background));

    /// <summary>
    /// Ends a press and a carry (focus lost, the surface left Ready, the publication changed under it). With <paramref name="report"/> the carry's
    /// end is reported as a Cancel gesture; without, the caller has already dealt with it.
    /// </summary>
    public void Cancel(bool report = true) { EndPress(); EndCarry(emit: report); }

    /// <summary>
    /// The table was drawn again: what a press or hover was tracking is gone, so their timers stop without a gesture (the previews went with the
    /// old drawing). A carry is the view's to keep or cancel. The next mouse move hovers afresh.
    /// </summary>
    public void Interrupt()
    {
        if (_press is { } press) { press.Timer?.Dispose(); _press = null; }
        _hoverTimer?.Dispose(); _hoverTimer = null; _hoverShown = false; _hovered = InputTarget.Background;
    }

    private void HoverOver(InputTarget over, InputPoint at)
    {
        if (over == _hovered) return;
        var previous = _hovered;
        _hoverTimer?.Dispose(); _hoverTimer = null; _hoverShown = false;
        _hovered = over;
        if (previous.Kind != TargetKind.Background) Emit(new(GestureKind.HoverExit, previous, at, at));
        if (over.Kind == TargetKind.Background) return;
        Emit(new(GestureKind.HoverEnter, over, at, at));
        if (!over.IsCard) return;
        _hoverTimer = _scheduler.After(Timing.Hover, () =>
        {
            if (_hovered != over || _press != null || _carry != null) return;
            _hoverTimer = null; _hoverShown = true;
            Emit(new(GestureKind.Hover, over, at, at));
        });
    }

    private void EndPress()
    {
        if (_press is not { } press) return;
        _press = null; press.Timer?.Dispose();
        if (press.Held) Emit(new(GestureKind.HoldEnd, press.Target, press.Start, press.Start));
    }

    private void EndCarry(bool emit)
    {
        if (_carry is not { } carry) return;
        _carry = null;
        if (emit) Emit(new(GestureKind.Cancel, carry.Target, carry.Start, carry.Start));
    }

    private bool Emit(Gesture gesture) => _sink(gesture);
}
