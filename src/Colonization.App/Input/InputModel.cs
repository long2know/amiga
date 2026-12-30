using Colonization.Game.Engine;

namespace Colonization.App.Input;

// Host-side raw input events (what Raylib / the headless script produce). GameInputAdapter folds them
// into the Game contract's InputState once per tick.

public enum MouseButton { Left, Right, Middle }

[Flags]
public enum KeyModifiers { None = 0, Shift = 1, Ctrl = 2, Alt = 4 }

/// <summary>Physical keys the game can see (Amiga keyboard incl. numeric keypad, plus PC extras).</summary>
public enum Key
{
    None,
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    Escape, Enter, Space, Backspace, Tab, Delete, Insert, Help,
    Up, Down, Left, Right, Home, End, PageUp, PageDown,
    Minus, Equals, LeftBracket, RightBracket, Backslash, Semicolon, Apostrophe, Grave, Comma, Period, Slash,
    Kp0, Kp1, Kp2, Kp3, Kp4, Kp5, Kp6, Kp7, Kp8, Kp9,
    KpEnter, KpAdd, KpSubtract, KpMultiply, KpDivide, KpDecimal,
    LeftShift, RightShift, LeftCtrl, RightCtrl, LeftAlt, RightAlt,
}

public abstract record InputEvent;
/// <summary>Pointer moved; coordinates are in screen space (320×200, or W×200 in the widescreen layout).</summary>
public sealed record MouseMoveEvent(int X, int Y, PointerKind Pointer = PointerKind.Mouse) : InputEvent;
public sealed record MouseButtonEvent(MouseButton Button, bool Pressed, int X, int Y, PointerKind Pointer = PointerKind.Mouse) : InputEvent;
/// <summary>Zoom request (pinch or mouse wheel): factor &gt; 1 zooms in, centred on (X,Y) in screen space.</summary>
public sealed record ZoomEvent(double Factor, int X, int Y, PointerKind Pointer) : InputEvent;
/// <summary>Mouse wheel: <paramref name="Steps"/> notches, + = towards the user (scroll down / zoom out).</summary>
public sealed record ScrollEvent(int Steps, int X, int Y) : InputEvent;
public sealed record KeyEvent(Key Key, bool Pressed, bool Repeat, KeyModifiers Modifiers) : InputEvent;
/// <summary>Typed character (after keyboard layout/shift processing).</summary>
public sealed record TextEvent(char Char) : InputEvent;

/// <summary>Input snapshot for one game tick: the events since the previous tick plus held state.</summary>
public sealed class InputFrame
{
    private readonly HashSet<Key> _keys = [];
    private readonly HashSet<MouseButton> _buttons = [];
    private readonly List<InputEvent> _events = [];

    public int MouseX { get; private set; }
    public int MouseY { get; private set; }
    /// <summary>Device that produced the latest pointer event.</summary>
    public PointerKind LastPointer { get; private set; }
    public IReadOnlyList<InputEvent> Events => _events;
    public bool IsKeyDown(Key k) => _keys.Contains(k);
    public bool IsButtonDown(MouseButton b) => _buttons.Contains(b);

    public KeyModifiers Modifiers =>
        (IsKeyDown(Key.LeftShift) || IsKeyDown(Key.RightShift) ? KeyModifiers.Shift : 0) |
        (IsKeyDown(Key.LeftCtrl) || IsKeyDown(Key.RightCtrl) ? KeyModifiers.Ctrl : 0) |
        (IsKeyDown(Key.LeftAlt) || IsKeyDown(Key.RightAlt) ? KeyModifiers.Alt : 0);

    /// <summary>Appends an event and updates the held state accordingly.</summary>
    public void Add(InputEvent e)
    {
        switch (e)
        {
            case MouseMoveEvent m: MouseX = m.X; MouseY = m.Y; LastPointer = m.Pointer; break;
            case ZoomEvent z: LastPointer = z.Pointer; break;
            case ScrollEvent: LastPointer = PointerKind.Mouse; break;
            case MouseButtonEvent b:
                MouseX = b.X; MouseY = b.Y; LastPointer = b.Pointer;
                if (b.Pressed) _buttons.Add(b.Button); else _buttons.Remove(b.Button);
                break;
            case KeyEvent k:
                if (k.Pressed) _keys.Add(k.Key); else _keys.Remove(k.Key);
                break;
        }
        _events.Add(e);
    }

    /// <summary>Starts the next tick: drops delivered events, keeps held state.</summary>
    public void NextTick() => _events.Clear();
}
