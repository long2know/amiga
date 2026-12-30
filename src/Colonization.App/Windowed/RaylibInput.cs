using System.Numerics;
using Colonization.App.Input;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Presentation;
using Raylib_cs;
using RlKey = Raylib_cs.KeyboardKey;

namespace Colonization.App.Windowed;

/// <summary>Polls Raylib keyboard/mouse state and converts it to host input events.</summary>
internal sealed class RaylibInput
{
    private static readonly (RlKey Raylib, Key Key)[] KeyMap = BuildKeyMap();

    private static (RlKey, Key)[] BuildKeyMap()
    {
        var map = new List<(RlKey, Key)>();
        for (int i = 0; i < 26; i++) map.Add((RlKey.A + i, Key.A + i));
        for (int i = 0; i < 10; i++) map.Add((RlKey.Zero + i, Key.D0 + i));
        for (int i = 0; i < 12; i++) map.Add((RlKey.F1 + i, Key.F1 + i));
        for (int i = 0; i < 10; i++) map.Add((RlKey.Kp0 + i, Key.Kp0 + i));
        map.AddRange([
            (RlKey.Escape, Key.Escape), (RlKey.Enter, Key.Enter), (RlKey.Space, Key.Space),
            (RlKey.Backspace, Key.Backspace), (RlKey.Tab, Key.Tab), (RlKey.Delete, Key.Delete),
            (RlKey.Insert, Key.Insert), (RlKey.Up, Key.Up), (RlKey.Down, Key.Down), (RlKey.Left, Key.Left),
            (RlKey.Right, Key.Right), (RlKey.Home, Key.Home), (RlKey.End, Key.End),
            (RlKey.PageUp, Key.PageUp), (RlKey.PageDown, Key.PageDown),
            (RlKey.Minus, Key.Minus), (RlKey.Equal, Key.Equals), (RlKey.LeftBracket, Key.LeftBracket),
            (RlKey.RightBracket, Key.RightBracket), (RlKey.Backslash, Key.Backslash),
            (RlKey.Semicolon, Key.Semicolon), (RlKey.Apostrophe, Key.Apostrophe), (RlKey.Grave, Key.Grave),
            (RlKey.Comma, Key.Comma), (RlKey.Period, Key.Period), (RlKey.Slash, Key.Slash),
            (RlKey.KpEnter, Key.KpEnter), (RlKey.KpAdd, Key.KpAdd), (RlKey.KpSubtract, Key.KpSubtract),
            (RlKey.KpMultiply, Key.KpMultiply), (RlKey.KpDivide, Key.KpDivide), (RlKey.KpDecimal, Key.KpDecimal),
            (RlKey.LeftShift, Key.LeftShift), (RlKey.RightShift, Key.RightShift),
            (RlKey.LeftControl, Key.LeftCtrl), (RlKey.RightControl, Key.RightCtrl),
            (RlKey.LeftAlt, Key.LeftAlt), (RlKey.RightAlt, Key.RightAlt),
        ]);
        return map.ToArray();
    }

    private static readonly (Raylib_cs.MouseButton Raylib, Input.MouseButton Button)[] Buttons =
    [
        (Raylib_cs.MouseButton.Left, Input.MouseButton.Left),
        (Raylib_cs.MouseButton.Right, Input.MouseButton.Right),
        (Raylib_cs.MouseButton.Middle, Input.MouseButton.Middle),
    ];

    private const int MaxTouchPoints = 10;

    private readonly TouchInput _touch = new();
    private readonly TouchPoint[] _touchPoints = new TouchPoint[MaxTouchPoints];
    private int _lastX = -1, _lastY = -1;
    private bool _barCapture;

    /// <summary>Action-bar button currently held down (−1 = none), for highlighting.</summary>
    public int PressedButton { get; private set; } = -1;

    /// <summary>
    /// Appends this frame's events to <paramref name="frame"/>. Pointer positions are mapped through
    /// <paramref name="viewport"/> (physical pixels; <paramref name="dpi"/> converts Raylib's logical
    /// coordinates). Host shortcuts (Alt+Enter, Ctrl+M, F11, F12) are returned as flags, not passed on.
    /// </summary>
    /// <remarks>
    /// Presses that start on the action bar of <paramref name="layout"/> are kept from the game; releasing
    /// over the same button returns its index in <paramref name="activated"/> (−1 otherwise).
    /// </remarks>
    public HostShortcuts Poll(InputFrame frame, ActionBarLayout layout, Vector2 dpi, double time, bool mouseAsTouch, out int activated)
    {
        var shortcuts = HostShortcuts.None;
        var viewport = layout.Viewport;
        _touch.ScreenWidth = viewport.GameWidth;
        var mouse = Raylib.GetMousePosition() * dpi;
        var (mouseX, mouseY) = viewport.WindowToGamePixel(mouse.X, mouse.Y);
        activated = -1;

        int touchCount = Math.Min(Raylib.GetTouchPointCount(), MaxTouchPoints);
        if (!_barCapture && (layout.Buttons.Count > 0 || layout.Choices != null) && Raylib.IsMouseButtonPressed(Raylib_cs.MouseButton.Left) &&
            layout.OnBar(mouse.X, mouse.Y) && !_touch.IsActive)
        {
            _barCapture = true;
            PressedButton = layout.HitTest(mouse.X, mouse.Y);
        }
        if (_barCapture)
        {
            if (!Raylib.IsMouseButtonDown(Raylib_cs.MouseButton.Left) && touchCount == 0)
            {
                if (PressedButton >= 0 && layout.HitTest(mouse.X, mouse.Y) == PressedButton) activated = PressedButton;
                _barCapture = false;
                PressedButton = -1;
            }
            else if (PressedButton >= 0 && layout.HitTest(mouse.X, mouse.Y) != PressedButton) PressedButton = -1;
        }
        else if (touchCount > 0 || _touch.IsActive && !mouseAsTouch)
        {
            // Real multi-touch (platforms where Raylib reports touch points); mouse buttons are emulated then.
            for (int i = 0; i < touchCount; i++)
            {
                var p = Raylib.GetTouchPosition(i) * dpi;
                var (gx, gy) = viewport.WindowToGame(p.X, p.Y);
                _touchPoints[i] = new TouchPoint(Raylib.GetTouchPointId(i), gx, gy);
            }
            _touch.Update(time, _touchPoints.AsSpan(0, touchCount), frame, viewport.ScaleX > 0 ? dpi.X / viewport.ScaleX : 0);
            _lastX = mouseX; _lastY = mouseY;
        }
        else
        {
            if (mouseAsTouch)
            {
                // Touchscreens on desktop arrive as a mouse (GLFW has no multi-touch): left button = one contact.
                int n = 0;
                if (Raylib.IsMouseButtonDown(Raylib_cs.MouseButton.Left))
                {
                    var (gx, gy) = viewport.WindowToGame(mouse.X, mouse.Y);
                    _touchPoints[n++] = new TouchPoint(0, gx, gy);
                }
                _touch.Update(time, _touchPoints.AsSpan(0, n), frame, viewport.ScaleX > 0 ? dpi.X / viewport.ScaleX : 0);
                _lastX = mouseX; _lastY = mouseY;
            }
            else if (mouseX != _lastX || mouseY != _lastY)
            {
                frame.Add(new MouseMoveEvent(mouseX, mouseY));
                _lastX = mouseX; _lastY = mouseY;
            }
            foreach (var (rl, b) in Buttons)
            {
                if (mouseAsTouch && b == Input.MouseButton.Left) continue;
                if (Raylib.IsMouseButtonPressed(rl)) frame.Add(new MouseButtonEvent(b, true, mouseX, mouseY));
                if (Raylib.IsMouseButtonReleased(rl)) frame.Add(new MouseButtonEvent(b, false, mouseX, mouseY));
            }
            // Raylib: + = away from the user; ScrollEvent: + = towards (scroll down / zoom out).
            int wheel = (int)Math.Round(Raylib.GetMouseWheelMove());
            if (wheel != 0) frame.Add(new ScrollEvent(-wheel, mouseX, mouseY));
        }
        foreach (var (rl, key) in KeyMap)
        {
            bool pressed = Raylib.IsKeyPressed(rl), repeat = !pressed && Raylib.IsKeyPressedRepeat(rl);
            if (pressed || repeat)
            {
                var mods = frame.Modifiers;
                if (key is Key.Enter or Key.KpEnter && mods.HasFlag(KeyModifiers.Alt)) { if (pressed) shortcuts |= HostShortcuts.ToggleFullscreen; continue; }
                if (key == Key.M && mods.HasFlag(KeyModifiers.Ctrl)) { if (pressed) shortcuts |= HostShortcuts.ToggleMute; continue; }
                if (key == Key.F12) { if (pressed) shortcuts |= HostShortcuts.Screenshot; continue; }
                if (key == Key.F11) { if (pressed) shortcuts |= HostShortcuts.CycleFilter; continue; }
                frame.Add(new KeyEvent(key, true, repeat, mods));
            }
            else if (Raylib.IsKeyReleased(rl) && frame.IsKeyDown(key))
                frame.Add(new KeyEvent(key, false, false, frame.Modifiers));
        }
        if ((shortcuts & HostShortcuts.ToggleMute) == 0)
            for (int c = Raylib.GetCharPressed(); c != 0; c = Raylib.GetCharPressed())
                if (c <= char.MaxValue) frame.Add(new TextEvent((char)c));
        while (Raylib.GetCharPressed() != 0) { }
        return shortcuts;
    }
}

[Flags]
internal enum HostShortcuts { None = 0, ToggleFullscreen = 1, ToggleMute = 2, Screenshot = 4, CycleFilter = 8 }
