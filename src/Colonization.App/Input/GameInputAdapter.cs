using Colonization.Game.Engine;

namespace Colonization.App.Input;

/// <summary>
/// Folds one tick of host events (<see cref="InputFrame"/>) into the Game contract's <see cref="InputState"/>:
/// pointer moves/buttons with their device, wheel → <see cref="InputState.AddScroll"/> and
/// <see cref="InputState.AddZoom"/>, pinch factors → whole zoom steps, and keys → the game's key queue
/// (printable characters as typed text, VANILLAKEY style; function/cursor/editing keys as <see cref="GameKeys"/>).
/// </summary>
public sealed class GameInputAdapter
{
    /// <summary>Pinch factor that counts as one zoom step (same as one wheel notch).</summary>
    public const double ZoomStepFactor = 1.25;

    private double _zoomRemainder;
    private readonly List<char> _keypadChars = [];

    /// <summary>Calls <see cref="InputState.BeginTick"/>, then applies the frame's events.</summary>
    public void Apply(InputFrame frame, InputState state)
    {
        state.BeginTick();
        _keypadChars.Clear();
        foreach (var e in frame.Events)
            switch (e)
            {
                case MouseMoveEvent m:
                    state.MoveMouse(m.X, m.Y, m.Pointer);
                    break;
                case MouseButtonEvent b:
                    state.SetPointer(b.X, b.Y, b.Button switch
                    {
                        MouseButton.Right => MouseButtons.Right,
                        MouseButton.Middle => MouseButtons.Middle,
                        _ => MouseButtons.Left,
                    }, b.Pressed, b.Pointer);
                    break;
                case ScrollEvent w:
                    state.MoveMouse(w.X, w.Y, PointerKind.Mouse);
                    state.AddScroll(w.Steps);
                    state.AddZoom(-w.Steps);
                    break;
                case ZoomEvent z:
                    state.MoveMouse(z.X, z.Y, z.Pointer);
                    _zoomRemainder += Math.Log(z.Factor) / Math.Log(ZoomStepFactor);
                    int steps = (int)Math.Truncate(_zoomRemainder);
                    if (steps != 0)
                    {
                        state.AddZoom(steps);
                        _zoomRemainder -= steps;
                    }
                    break;
                case KeyEvent { Pressed: true } k:
                    Key(k, frame, state);
                    break;
                case TextEvent t:
                    // Characters typed with Ctrl/Alt held are delivered from the key events instead
                    // (shortcuts); keypad digits were already queued from their key event.
                    if (HasCommandModifier(frame.Modifiers)) break;
                    if (_keypadChars.Remove(t.Char)) break;
                    if (t.Char >= 0x20 && t.Char != 0x7F && t.Char < 0x100) state.PushKey(t.Char);
                    break;
            }
        state.Modifiers = Modifiers(frame);
    }

    private static bool HasCommandModifier(KeyModifiers m) => (m & (KeyModifiers.Ctrl | KeyModifiers.Alt)) != 0;

    /// <summary>Alt (and Ctrl) stand in for the Amiga keys used by menu shortcuts.</summary>
    private static InputModifiers Modifiers(InputFrame frame)
    {
        var m = frame.Modifiers;
        var r = InputModifiers.None;
        if (m.HasFlag(KeyModifiers.Shift)) r |= InputModifiers.Shift;
        if (m.HasFlag(KeyModifiers.Ctrl)) r |= InputModifiers.Ctrl;
        if (m.HasFlag(KeyModifiers.Alt)) r |= InputModifiers.Alt | InputModifiers.Amiga;
        return r;
    }

    private void Key(KeyEvent k, InputFrame frame, InputState state)
    {
        if (k.Key is >= Input.Key.Kp0 and <= Input.Key.Kp9)
        {
            // The original sees keypad digits as characters (unit movement); with NumLock off the OS
            // sends no character, so the digit always comes from the key event.
            char digit = (char)('0' + (k.Key - Input.Key.Kp0));
            state.PushKey(digit);
            _keypadChars.Add(digit);
            return;
        }
        int code = ToGameKey(k.Key);
        if (code != 0)
        {
            state.PushKey(code);
            return;
        }
        if (HasCommandModifier(k.Modifiers) && ToCharacter(k.Key) is char c and not '\0') state.PushKey(c);
    }

    /// <summary>Non-character keys → <see cref="GameKeys"/> codes (0 for keys delivered as text).</summary>
    public static int ToGameKey(Key key) => key switch
    {
        Input.Key.Escape => GameKeys.Escape,
        Input.Key.Enter or Input.Key.KpEnter => GameKeys.Enter,
        Input.Key.Backspace => GameKeys.Backspace,
        Input.Key.Tab => GameKeys.Tab,
        Input.Key.Delete => GameKeys.Delete,
        Input.Key.Insert => GameKeys.Insert,
        Input.Key.Help => GameKeys.Help,
        >= Input.Key.F1 and <= Input.Key.F10 => GameKeys.Function(key - Input.Key.F1 + 1),
        Input.Key.Up => GameKeys.Up,
        Input.Key.Down => GameKeys.Down,
        Input.Key.Left => GameKeys.Left,
        Input.Key.Right => GameKeys.Right,
        Input.Key.Home => GameKeys.Home,
        Input.Key.End => GameKeys.End,
        Input.Key.PageUp => GameKeys.PageUp,
        Input.Key.PageDown => GameKeys.PageDown,
        _ => 0,
    };

    /// <summary>Unshifted character of a printable key ('\0' if none).</summary>
    public static char ToCharacter(Key key) => key switch
    {
        >= Input.Key.A and <= Input.Key.Z => (char)('a' + (key - Input.Key.A)),
        >= Input.Key.D0 and <= Input.Key.D9 => (char)('0' + (key - Input.Key.D0)),
        >= Input.Key.Kp0 and <= Input.Key.Kp9 => (char)('0' + (key - Input.Key.Kp0)),
        Input.Key.Space => ' ',
        Input.Key.Minus or Input.Key.KpSubtract => '-',
        Input.Key.Equals => '=',
        Input.Key.LeftBracket => '[',
        Input.Key.RightBracket => ']',
        Input.Key.Backslash => '\\',
        Input.Key.Semicolon => ';',
        Input.Key.Apostrophe => '\'',
        Input.Key.Grave => '`',
        Input.Key.Comma => ',',
        Input.Key.Period or Input.Key.KpDecimal => '.',
        Input.Key.Slash or Input.Key.KpDivide => '/',
        Input.Key.KpAdd => '+',
        Input.Key.KpMultiply => '*',
        _ => '\0',
    };
}
