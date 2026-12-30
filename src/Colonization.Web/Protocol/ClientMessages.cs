using System.Buffers.Binary;
using System.Text;
using Colonization.Game.Engine;

namespace Colonization.Web.Protocol;

public enum PointerAction : byte { Move = 0, Down = 1, Up = 2 }

/// <summary>Input decoded from a client message, applied to the game's <see cref="InputState"/> by the session.</summary>
public abstract record ClientInput;
public sealed record PointerInput(PointerAction Action, PointerKind Kind, MouseButtons Button, int X, int Y) : ClientInput;
/// <summary>Key press/release: DOM <c>KeyboardEvent.code</c> and <c>.key</c>, modifiers; <paramref name="Virtual"/> for on-screen controls.</summary>
public sealed record KeyInput(bool Down, bool Repeat, InputModifiers Modifiers, string Code, string Key, bool Virtual = false) : ClientInput;
public sealed record TextInput(string Text) : ClientInput;
public sealed record ZoomInput(int Steps) : ClientInput;
/// <summary>Game key code injected by an on-screen button (d-pad digit, order letter, <see cref="GameKeys.Menu"/>, context action).</summary>
public sealed record ActionInput(int Key) : ClientInput;
public sealed record ScrollInput(int Steps) : ClientInput;
/// <summary>Choice button: item <paramref name="Index"/> of the choice list the server published as <paramref name="ListId"/>.</summary>
public sealed record ChoiceInput(int Index, uint ListId) : ClientInput;
public sealed record AckInput(uint Sequence) : ClientInput;
public sealed record KeyframeRequestInput : ClientInput;
/// <summary>Display mode: <paramref name="DrawLists"/> = Enhanced (DRAWLIST messages instead of FRAME).</summary>
public sealed record DisplayInput(bool DrawLists) : ClientInput;
/// <summary>Widescreen: the logical screen width the client wants (clamped by the server).</summary>
public sealed record ScreenInput(int Width) : ClientInput;

/// <summary>Parses client → server binary messages (see docs/WEB.md). Returns null for malformed input.</summary>
public static class ClientMessageParser
{
    public const int MaxTextLength = 64;

    public static ClientInput? Parse(ReadOnlySpan<byte> m)
    {
        if (m.Length == 0 || m.Length > WireProtocol.MaxClientMessage) return null;
        try
        {
            switch (m[0])
            {
                case WireProtocol.Pointer when m.Length >= 8:
                {
                    if (m[1] > 2) return null;
                    var kind = m[2] switch { 1 => PointerKind.Touch, 2 => PointerKind.Pen, _ => PointerKind.Mouse };
                    var button = m[3] switch { 1 => MouseButtons.Right, 2 => MouseButtons.Middle, _ => MouseButtons.Left };
                    int x = Math.Clamp((int)BinaryPrimitives.ReadInt16LittleEndian(m[4..]), 0, WideScreen.MaxWidth - 1);
                    int y = Math.Clamp((int)BinaryPrimitives.ReadInt16LittleEndian(m[6..]), 0, Surface.ScreenHeight - 1);
                    return new PointerInput((PointerAction)m[1], kind, button, x, y);
                }
                case WireProtocol.Key when m.Length >= 5:
                {
                    int codeLen = m[4];
                    if (m.Length < 5 + codeLen) return null;
                    string code = Encoding.UTF8.GetString(m.Slice(5, codeLen));
                    string key = Encoding.UTF8.GetString(m[(5 + codeLen)..]);
                    if (code.Length > 32 || key.Length > 32) return null;
                    var mods = (InputModifiers)(m[3] & 0x0F);
                    return new KeyInput((m[1] & 1) != 0, (m[2] & 1) != 0, mods, code, key, (m[2] & 2) != 0);
                }
                case WireProtocol.Text when m.Length > 1:
                {
                    string text = Encoding.UTF8.GetString(m[1..]);
                    return text.Length > MaxTextLength ? new TextInput(text[..MaxTextLength]) : new TextInput(text);
                }
                case WireProtocol.Zoom when m.Length >= 2:
                    return new ZoomInput(Math.Clamp((int)(sbyte)m[1], -8, 8));
                case WireProtocol.Scroll when m.Length >= 2:
                    return new ScrollInput(Math.Clamp((int)(sbyte)m[1], -16, 16));
                case WireProtocol.Ack when m.Length >= 5:
                    return new AckInput(BinaryPrimitives.ReadUInt32LittleEndian(m[1..]));
                case WireProtocol.Action when m.Length >= 3:
                {
                    int key = BinaryPrimitives.ReadUInt16LittleEndian(m[1..]);
                    // Choice keys only arrive as CHOICE messages, which carry the list they refer to.
                    return key is > 0 and < GameKeys.ChoiceBase ? new ActionInput(key) : null;
                }
                case WireProtocol.Choice when m.Length >= 6:
                    // A u8 index covers all GameKeys.MaxChoices (256) entries.
                    return new ChoiceInput(m[1], BinaryPrimitives.ReadUInt32LittleEndian(m[2..]));
                case WireProtocol.Display when m.Length >= 2 && m[1] <= 1:
                    return new DisplayInput(m[1] == 1);
                case WireProtocol.Screen when m.Length >= 3:
                    return new ScreenInput(WideScreen.Clamp(BinaryPrimitives.ReadUInt16LittleEndian(m[1..])));
                case WireProtocol.KeyframeRequest:
                    return new KeyframeRequestInput();
            }
        }
        catch (ArgumentException)
        {
        }
        return null;
    }
}

/// <summary>
/// Browser keys → game key codes (<see cref="GameKeys"/>, VANILLAKEY semantics): printable characters
/// (after layout/shift) arrive as their character, numeric-keypad digits always as digits (unit movement,
/// regardless of NumLock), function/cursor/editing keys as the extended codes.
/// </summary>
public static class KeyMap
{
    public static int ToGameKey(string code, string key)
    {
        if (code.Length == 7 && code.StartsWith("Numpad", StringComparison.Ordinal) && char.IsAsciiDigit(code[6])) return code[6];
        switch (key)
        {
            case "Enter": return GameKeys.Enter;
            case "Escape" or "Esc": return GameKeys.Escape;
            case "Backspace": return GameKeys.Backspace;
            case "Tab": return GameKeys.Tab;
            case "Delete" or "Del": return GameKeys.Delete;
            case "Insert": return GameKeys.Insert;
            case "Help": return GameKeys.Help;
            case "ArrowUp" or "Up": return GameKeys.Up;
            case "ArrowDown" or "Down": return GameKeys.Down;
            case "ArrowLeft" or "Left": return GameKeys.Left;
            case "ArrowRight" or "Right": return GameKeys.Right;
            case "Home": return GameKeys.Home;
            case "End": return GameKeys.End;
            case "PageUp": return GameKeys.PageUp;
            case "PageDown": return GameKeys.PageDown;
            case "Spacebar": return GameKeys.Space;
        }
        if (key.Length == 2 && key[0] == 'F' && char.IsAsciiDigit(key[1]) && key[1] != '0') return GameKeys.Function(key[1] - '0');
        if (key == "F10") return GameKeys.F10;
        if (key.Length == 1 && key[0] >= 0x20 && key[0] < 0x100 && key[0] != 0x7F) return key[0];
        // Unidentified keys (virtual keyboards) fall back to the physical code.
        return code switch
        {
            "Enter" or "NumpadEnter" => GameKeys.Enter,
            "Escape" => GameKeys.Escape,
            "Backspace" => GameKeys.Backspace,
            "Space" => GameKeys.Space,
            _ => 0,
        };
    }
}
