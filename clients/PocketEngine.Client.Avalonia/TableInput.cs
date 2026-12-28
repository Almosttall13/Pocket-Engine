using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The typed target registry (Milestone 4 B3, TD-10): what a control is for input, set by whoever creates it. The hit tester walks up from the
/// control under the pointer to the first registered target; control names never decide anything.
/// </summary>
public static class InputTargets
{
    public static readonly AttachedProperty<InputTarget?> TargetProperty =
        AvaloniaProperty.RegisterAttached<Control, Control, InputTarget?>("Target");

    public static void Set(Control control, InputTarget target) => control.SetValue(TargetProperty, target);
    public static InputTarget? Get(Control control) => control.GetValue(TargetProperty);

    /// <summary>
    /// The target a visual belongs to and the control that registered it: the nearest card tile or registered control above it, or an explicit
    /// control (a button, a scroll bar) that handles its own input. Inside the overlay anything else is its content; the scrim itself is the
    /// backdrop. Everything else is the table's background.
    /// </summary>
    public static (InputTarget Target, Control? Control) Resolve(Visual? visual, Visual root)
    {
        for (var at = visual; at != null && !ReferenceEquals(at, root); at = at.GetVisualParent())
        {
            if (at is not Control control) continue;
            if (control is CardTile tile) return (tile.Target, tile);
            if (Get(control) is { } target)
                return target.Kind == TargetKind.Backdrop && !ReferenceEquals(control, visual) ? (new InputTarget(TargetKind.OverlayContent), control) : (target, control);
            if (control is Button or ScrollBar or Thumb or TextBox) return (InputTarget.Control, control);
        }
        return (InputTarget.Background, null);
    }
}

/// <summary>Runs the recognizer's hold and hover timers on the UI dispatcher.</summary>
internal sealed class DispatcherInputScheduler : IInputScheduler
{
    public static readonly DispatcherInputScheduler Instance = new();
    public IDisposable After(TimeSpan delay, Action action) => DispatcherTimer.RunOnce(action, delay);
}

/// <summary>
/// The table's one input adapter (Milestone 4 B3, TD-09): every pointer, key and Back event the table reads comes here, at the view, and goes
/// to the <see cref="PointerRecognizer"/> with a typed target from <see cref="InputTargets"/>. Its gestures go to the view, which hit-tests
/// drops and asks the <see cref="IntentRouter"/> what they mean. Cards, slots and the board keep no pointer handlers of their own.
/// </summary>
internal sealed class TableInput
{
    private readonly Control _view;
    private readonly Dictionary<InputTarget, Control> _controls = [];
    private IPointer? _carryPointer;
    private IPointer? _movePointer;
    private int? _finishing;
    /// <summary>A press on what is under the pointer: true when it only ended the cards' motion, and does nothing else until it is lifted.</summary>
    public Func<Visual?, bool>? MotionTap { get; init; }
    /// <summary>Something was pressed, wherever it is; the press still does what it does.</summary>
    public Action? AnyPress { get; init; }

    public TableInput(Control view, Func<Gesture, bool> gestures)
    {
        _view = view;
        Recognizer = new PointerRecognizer(DispatcherInputScheduler.Instance, gestures);
        view.AddHandler(InputElement.PointerPressedEvent, Pressed, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.PointerMovedEvent, Moved, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.PointerReleasedEvent, Released, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.PointerCaptureLostEvent, CaptureLost, RoutingStrategies.Direct, handledEventsToo: true);
        view.AddHandler(InputElement.PointerExitedEvent, (_, e) => { if (ReferenceEquals(e.Source, _view)) Recognizer.Leave(Point(e)); }, RoutingStrategies.Direct);
        view.LostFocus += (_, e) => { if (ReferenceEquals(e.Source, _view) && Recognizer.Carrying) Recognizer.Cancel(); };
    }

    public PointerRecognizer Recognizer { get; }
    public bool Carrying => Recognizer.Carrying;
    /// <summary>Where the table, or a screen over it, was last pressed.</summary>
    public Point LastPress { get; private set; }

    /// <summary>The control a target was last seen on (for a preview's placement, or focus).</summary>
    public Control? ControlOf(InputTarget target) => _controls.GetValueOrDefault(target);

    /// <summary>The table was drawn again: presses and hovers end, and the controls they named are forgotten.</summary>
    public void Interrupt() { Recognizer.Interrupt(); _controls.Clear(); }

    /// <summary>Takes the pointer that started a carry, so its moves and release come here wherever it goes.</summary>
    public void CaptureCarry()
    {
        _carryPointer = _movePointer;
        _carryPointer?.Capture(_view);
    }

    /// <summary>Ends a carry: the recognizer forgets it without reporting it, and the pointer is let go.</summary>
    public void ReleaseCarry()
    {
        Recognizer.Cancel(report: false);
        var pointer = _carryPointer; _carryPointer = null;
        if (pointer?.Captured is { } captured && ReferenceEquals(captured, _view)) pointer.Capture(null);
    }

    /// <summary>A key from the window: Enter and Space on a focused card tap it, Escape is Back.</summary>
    public bool KeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) return Recognizer.Key(InputKey.Escape, InputTarget.Background);
        if (e.Key is not (Key.Enter or Key.Space)) return false;
        var focused = Resolve(e.Source as Visual);
        return Recognizer.Key(InputKey.Activate, focused);
    }

    private InputTarget Resolve(Visual? visual)
    {
        var (target, control) = InputTargets.Resolve(visual, _view);
        if (control != null && target.Kind != TargetKind.Background) _controls[target] = control;
        return target;
    }

    private InputTarget Under(PointerEventArgs e)
    {
        // Uncaptured, the event's source is what is under the pointer; captured (a press, a carry), it is the capturer, so hit-test instead.
        var source = e.Pointer.Captured == null ? e.Source as Visual : _view.InputHitTest(e.GetPosition(_view)) as Visual;
        return Resolve(source);
    }

    private InputPoint Point(PointerEventArgs e)
    {
        var at = e.GetPosition(_view);
        return new(at.X, at.Y);
    }

    private static PointerKind Kind(IPointer pointer) => pointer.Type switch
    {
        PointerType.Touch => PointerKind.Touch,
        PointerType.Pen => PointerKind.Pen,
        _ => PointerKind.Mouse,
    };

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        var properties = e.GetCurrentPoint(_view).Properties;
        var button = properties.IsRightButtonPressed ? PressButton.Secondary
            : e.Pointer.Type != PointerType.Mouse || properties.IsLeftButtonPressed ? PressButton.Primary : PressButton.Other;
        _movePointer = e.Pointer; LastPress = e.GetPosition(_view); AnyPress?.Invoke();
        if (MotionTap?.Invoke(e.Source as Visual) == true) { _finishing = e.Pointer.Id; e.Handled = true; return; }
        var target = Resolve(e.Source as Visual);
        // The toolkit scrolls a row by touch and pen, with its inertia; only a mouse needs the table to drag it.
        if (target.Kind == TargetKind.CardRow && e.Pointer.Type != PointerType.Mouse) target = new InputTarget(TargetKind.OverlayContent);
        if (Recognizer.Down(e.Pointer.Id, Kind(e.Pointer), Point(e), target, button)) e.Handled = true;
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        _movePointer = e.Pointer;
        // A mouse reports a second button pressed while another is held as a move, not a press: a right-click during a drag is still Back.
        if (e.GetCurrentPoint(_view).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
        {
            if (Recognizer.Down(e.Pointer.Id, PointerKind.Mouse, Point(e), InputTarget.Background, PressButton.Secondary)) e.Handled = true;
            return;
        }
        // The platform may ask for a larger mouse drag threshold than the table's 6 px.
        if (e.Pointer.Type == PointerType.Mouse)
        {
            double platform = Application.Current?.PlatformSettings?.GetTapSize(PointerType.Mouse).Width ?? 0;
            if (platform > Recognizer.Timing.MouseSlop) Recognizer.Timing = Recognizer.Timing with { MouseSlop = platform };
        }
        bool carrying = Recognizer.Carrying;
        var over = carrying || Recognizer.Pressed || e.Pointer.Type != PointerType.Mouse ? InputTarget.Background : Under(e);
        if (Recognizer.Move(e.Pointer.Id, Kind(e.Pointer), Point(e), over)) e.Handled = true;
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (_finishing == e.Pointer.Id) { _finishing = null; e.Handled = true; return; }
        bool carrying = Recognizer.CarryPointer == e.Pointer.Id;
        var button = e.Pointer.Type != PointerType.Mouse || e.InitialPressMouseButton == MouseButton.Left ? PressButton.Primary : PressButton.Other;
        var over = carrying ? InputTarget.Background : Under(e);
        if (Recognizer.Up(e.Pointer.Id, Point(e), over, button)) e.Handled = true;
        if (carrying) ReleaseCarry();
    }

    private void CaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        // A carry captures the pointer to the table; losing it to anything else (the window, the pointer going away) cancels it. The event is
        // direct, so the table hears only of its own capture.
        if (ReferenceEquals(e.Pointer.Captured, _view)) return;
        Recognizer.CaptureLost(e.Pointer.Id);
    }
}
