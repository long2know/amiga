namespace Colonization.Game.Engine;

/// <summary>Mouse buttons as the game sees them (the Amiga mouse has left and right; middle is a PC extra).</summary>
[Flags]
public enum MouseButtons
{
    None = 0,
    Left = 1,
    Right = 2,
    Middle = 4,
}

/// <summary>What produced the pointer input. Hosts map touch gestures onto the button model:
/// tap → primary click, long-press → secondary (right) click, drag → held primary + movement,
/// pinch → <see cref="InputState.Zoom"/>.</summary>
public enum PointerKind
{
    Mouse,
    Touch,
    Pen,
}

/// <summary>Qualifier keys held while a key was typed.</summary>
[Flags]
public enum InputModifiers
{
    None = 0,
    Shift = 1,
    Ctrl = 2,
    Alt = 4,
    Amiga = 8,
}

/// <summary>
/// Key codes delivered to the game. The original reads IDCMP VANILLAKEY messages (hunk11 IDCMP handler →
/// key queue FUN_00019474), so printable keys — including the numeric keypad, which the game uses for
/// unit movement and popup navigation — arrive as their ASCII character ('0'..'9'). Function and
/// cursor keys use the PC-style extended codes the game compares against (F1 = 0x13B … F10 = 0x144,
/// Del = 0x153, see FUN_0001c1a0); the remaining extended codes follow the same 0x100 + scan-code scheme.
/// </summary>
public static class GameKeys
{
    public const int Backspace = 0x08;
    public const int Tab = 0x09;
    public const int Enter = 0x0D;
    public const int Escape = 0x1B;
    public const int Space = 0x20;

    public const int F1 = 0x13B, F2 = 0x13C, F3 = 0x13D, F4 = 0x13E, F5 = 0x13F;
    public const int F6 = 0x140, F7 = 0x141, F8 = 0x142, F9 = 0x143, F10 = 0x144;

    public const int Home = 0x147, Up = 0x148, PageUp = 0x149, Left = 0x14B, Right = 0x14D;
    public const int End = 0x14F, Down = 0x150, PageDown = 0x151, Insert = 0x152, Delete = 0x153;

    /// <summary>The popup engine's help key is F1 (FUN_0001c1a0); hosts map the Amiga Help key to it.</summary>
    public const int Help = F1;

    /// <summary>Virtual key (not an Amiga key): opens the menu strip, sent by touch hosts' "Menu" button
    /// in place of holding the right mouse button.</summary>
    public const int Menu = 0x200;

    /// <summary>Virtual keys (not Amiga keys) <see cref="ChoiceBase"/> + i: pick item i of the top scene's
    /// <see cref="ChoiceList"/> (a touch host's choice button).</summary>
    public const int ChoiceBase = 0x300, MaxChoices = 0x100;

    public static int Choice(int index) => (uint)index < MaxChoices
        ? ChoiceBase + index : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>The choice index a key picks, or −1.</summary>
    public static int ChoiceIndex(int key) => key is >= ChoiceBase and < ChoiceBase + MaxChoices ? key - ChoiceBase : -1;

    /// <summary>F-key code for 1..10.</summary>
    public static int Function(int n) => F1 + n - 1;

    /// <summary>True for keys that carry a printable character (VANILLAKEY range).</summary>
    public static bool IsCharacter(int key) => key >= 0x20 && key < 0x100 && key != 0x7F;

    /// <summary>
    /// The numeric-keypad digit a direction key stands for ('8' up, '2' down, '4' left, '6' right,
    /// '7'/'9'/'1'/'3' diagonals); the game logic only knows the digits. Other keys are returned unchanged.
    /// DEVIATION: cursor/navigation keys (not seen by the Amiga original) are folded onto the keypad.
    /// </summary>
    public static int ToKeypad(int key) => key switch
    {
        Up => '8',
        Down => '2',
        Left => '4',
        Right => '6',
        Home => '7',
        PageUp => '9',
        End => '1',
        PageDown => '3',
        _ => key,
    };

    /// <summary>Direction (dx, dy) for a keypad digit or cursor key, or null.</summary>
    public static (int Dx, int Dy)? Direction(int key) => ToKeypad(key) switch
    {
        '1' => (-1, 1),
        '2' => (0, 1),
        '3' => (1, 1),
        '4' => (-1, 0),
        '6' => (1, 0),
        '7' => (-1, -1),
        '8' => (0, -1),
        '9' => (1, -1),
        _ => null,
    };
}

/// <summary>
/// Input state for one game tick, mirroring the original's polled globals: mouse position
/// (DAT_0007792c/2e, 320×200 screen coordinates), held buttons (DAT_0007792a), press/release edges
/// (DAT_00077930/38) — see FUN_0002fb5e — and the 10-entry typed-key queue (FUN_00019474 enqueue,
/// FUN_00019432 dequeue).
/// The host calls <see cref="BeginTick"/>, then feeds the tick's events, then runs the game.
/// </summary>
public sealed class InputState
{
    /// <summary>Queue capacity of the original key buffer; further keys are dropped.</summary>
    public const int KeyQueueCapacity = 10;

    private readonly Queue<int> _keys = new();

    /// <summary>Pixels the pointer must travel while held before it counts as a drag.</summary>
    public const int DragThreshold = 3;

    private int _mouseX, _mouseY, _dragStartX, _dragStartY;
    private MouseButtons _held, _pressed, _released, _ignored;
    private bool _dragging;
    private Rect? _view;

    /// <summary>Width of the game screen (320, or wider in widescreen layouts); the pointer is clamped to it.</summary>
    public int ScreenWidth { get; set; } = Surface.ScreenWidth;

    /// <summary>Pointer position in the coordinates of the active view (the screen when none, see <see cref="BeginView"/>).</summary>
    public int MouseX => _view is { } v ? Math.Clamp(_mouseX - v.X, 0, v.W - 1) : _mouseX;
    public int MouseY => _view is { } v ? Math.Clamp(_mouseY - v.Y, 0, v.H - 1) : _mouseY;

    /// <summary>Pointer position on the whole screen, whatever view is active.</summary>
    public int ScreenX => _mouseX;
    public int ScreenY => _mouseY;

    /// <summary>
    /// Widescreen: while the scope is open, coordinates are relative to <paramref name="view"/> (a 320×200 screen
    /// centred on a wider one) and clamped to it, as the original pointer was clamped to its screen; a button pressed
    /// outside the view is hidden from the scene until it is released (the side areas are inert).
    /// </summary>
    public ViewScope BeginView(Rect view)
    {
        var scope = new ViewScope(this, _view);
        _view = view;
        var outside = _pressed & ~_ignored;
        if (outside != MouseButtons.None && !view.Contains(_mouseX, _mouseY)) _ignored |= outside;
        return scope;
    }

    public readonly struct ViewScope : IDisposable
    {
        private readonly InputState? _input;
        private readonly Rect? _previous;
        internal ViewScope(InputState input, Rect? previous) => (_input, _previous) = (input, previous);
        public void Dispose()
        {
            if (_input != null) _input._view = _previous;
        }
    }

    /// <summary>Device of the last pointer event (lets UI enlarge hit areas or skip hover feedback).</summary>
    public PointerKind Pointer { get; private set; } = PointerKind.Mouse;

    /// <summary>Where the primary button went down (screen coordinates).</summary>
    public int DragStartX => _view is { } v ? _dragStartX - v.X : _dragStartX;
    public int DragStartY => _view is { } v ? _dragStartY - v.Y : _dragStartY;

    /// <summary>True once the held primary button moved beyond <see cref="DragThreshold"/>.</summary>
    public bool IsDragging => _dragging && (_ignored & MouseButtons.Left) == 0;

    /// <summary>Pointer movement during this tick (for drag scrolling).</summary>
    public int DeltaX { get; private set; }
    public int DeltaY { get; private set; }

    /// <summary>Zoom steps this tick: + zoom in, − zoom out (mouse wheel notches or pinch steps).</summary>
    public int Zoom { get; private set; }

    /// <summary>Wheel scroll steps this tick (+ down / − up), used by lists.</summary>
    public int Scroll { get; private set; }

    /// <summary>A physical keyboard is attached/used (hosts clear it on touch-only devices).</summary>
    public bool HasKeyboard { get; set; } = true;

    /// <summary>Buttons currently down.</summary>
    public MouseButtons Held => _held & ~_ignored;

    /// <summary>Buttons that went down during this tick.</summary>
    public MouseButtons Pressed => _pressed & ~_ignored;

    /// <summary>Buttons that went up during this tick.</summary>
    public MouseButtons Released => _released & ~_ignored;

    /// <summary>Qualifiers currently held.</summary>
    public InputModifiers Modifiers { get; set; }

    public bool IsHeld(MouseButtons b) => (Held & b) != 0;
    public bool WasPressed(MouseButtons b) => (Pressed & b) != 0;
    public bool WasReleased(MouseButtons b) => (Released & b) != 0;

    /// <summary>Number of queued keys.</summary>
    public int PendingKeys => _keys.Count;

    /// <summary>Starts a tick: clears the button edges (held state and queued keys persist).</summary>
    public void BeginTick()
    {
        _ignored &= _held;
        _pressed = MouseButtons.None;
        _released = MouseButtons.None;
        DeltaX = DeltaY = 0;
        Zoom = 0;
        Scroll = 0;
        if ((_held & MouseButtons.Left) == 0) _dragging = false;
    }

    /// <summary>Moves the pointer; coordinates are clamped to the screen (320×200, or <see cref="ScreenWidth"/> wide).</summary>
    public void MoveMouse(int x, int y, PointerKind kind = PointerKind.Mouse)
    {
        x = Math.Clamp(x, 0, ScreenWidth - 1);
        y = Math.Clamp(y, 0, Surface.ScreenHeight - 1);
        DeltaX += x - _mouseX;
        DeltaY += y - _mouseY;
        _mouseX = x;
        _mouseY = y;
        Pointer = kind;
        if ((_held & MouseButtons.Left) != 0 && !_dragging &&
            (Math.Abs(x - _dragStartX) > DragThreshold || Math.Abs(y - _dragStartY) > DragThreshold))
            _dragging = true;
    }

    /// <summary>Pointer button change at a position (tap/long-press arrive as Left/Right).</summary>
    public void SetPointer(int x, int y, MouseButtons button, bool down, PointerKind kind = PointerKind.Mouse)
    {
        MoveMouse(x, y, kind);
        SetButton(button, down);
    }

    public void AddZoom(int steps) => Zoom += steps;
    public void AddScroll(int steps) => Scroll += steps;

    public void SetButton(MouseButtons button, bool down)
    {
        if (down && (button & MouseButtons.Left) != 0 && (_held & MouseButtons.Left) == 0)
        {
            _dragStartX = _mouseX;
            _dragStartY = _mouseY;
            _dragging = false;
        }
        if (down && (_held & button) != button)
        {
            _pressed |= button & ~_held;
            _held |= button;
        }
        else if (!down && (_held & button) != 0)
        {
            _released |= button & _held;
            _held &= ~button;
        }
    }

    /// <summary>Enqueues a typed key (FUN_00019474); dropped when the queue is full. Returns false if dropped.</summary>
    public bool PushKey(int key)
    {
        if (key <= 0 || _keys.Count >= KeyQueueCapacity) return false;
        _keys.Enqueue(key);
        return true;
    }

    /// <summary>Enqueues every character of a string (text input / scripted typing).</summary>
    public void PushText(string text)
    {
        foreach (char c in text) PushKey(c == '\n' ? GameKeys.Enter : c);
    }

    /// <summary>Dequeues the next key (FUN_00019432 / FUN_00013362); false when none is waiting.</summary>
    public bool TryReadKey(out int key)
    {
        if (_keys.Count == 0)
        {
            key = 0;
            return false;
        }
        key = _keys.Dequeue();
        return true;
    }

    /// <summary>Next key without removing it (FUN_0001334a); 0 when none.</summary>
    public int PeekKey() => _keys.Count == 0 ? 0 : _keys.Peek();

    public void ClearKeys() => _keys.Clear();
}
