using Colonization.Game.Engine;
using System.Globalization;
using Colonization.App.Hosting;
using Colonization.App.Input;

namespace Colonization.App.Headless;

/// <summary>
/// Scripted input for headless runs. One command per line; '#' starts a comment.
/// <code>
/// wait 50 | wait 500ms | wait 2s     advance ticks (50 per second)
/// move X Y                           pointer to (X,Y) in screen coordinates (320×200, or W×200 when widescreen)
/// click X Y [left|right|middle]      press, one tick, release
/// down X Y [button] / up X Y [button]
/// key NAME[+NAME...]                 e.g. key Enter, key Kp8, key Shift+A: press, one tick, release
/// keydown NAME / keyup NAME
/// text Some words                    typed characters (rest of the line), one tick
/// touch down|move ID X Y / touch up ID   raw touch contacts (through the gesture recognizer)
/// tap X Y | longpress X Y            touch gestures (→ left click / right click)
/// drag X1 Y1 X2 Y2 [TICKS]           one-finger drag (left button held while moving)
/// pinch X Y FROM TO [TICKS]          two fingers centred on (X,Y), spread from FROM to TO pixels apart
/// action LABEL                     activate the on-screen action-bar button LABEL (e.g. OK, Cancel, Menu)
/// choice LABEL                     pick the published choice (popup row, menu item) LABEL, or #N for entry N
/// screenshot [NAME]                  write NAME.png (default shot-0001.png ...)
/// quit                               stop the run
/// </code>
/// </summary>
public sealed class InputScript
{
    public abstract record Command(int Line);
    public sealed record Wait(int Line, int Ticks) : Command(Line);
    public sealed record Move(int Line, int X, int Y) : Command(Line);
    public sealed record Button(int Line, int X, int Y, MouseButton Which, bool? Pressed) : Command(Line);
    public sealed record Keys(int Line, Key[] Chord, bool? Pressed) : Command(Line);
    public sealed record Text(int Line, string Value) : Command(Line);
    public sealed record Screenshot(int Line, string? Name) : Command(Line);
    public sealed record Action(int Line, string Label) : Command(Line);
    public sealed record ChoiceCommand(int Line, string Label) : Command(Line);
    public enum TouchAction { Down, Move, Up }
    public sealed record Touch(int Line, TouchAction Action, int Id, int X, int Y) : Command(Line);
    public sealed record Tap(int Line, int X, int Y, bool Long) : Command(Line);
    public sealed record Drag(int Line, int X1, int Y1, int X2, int Y2, int Ticks) : Command(Line);
    public sealed record Pinch(int Line, int X, int Y, int From, int To, int Ticks) : Command(Line);
    public sealed record Quit(int Line) : Command(Line);

    public IReadOnlyList<Command> Commands { get; }

    private InputScript(List<Command> commands) => Commands = commands;

    public static InputScript Load(string path) => Parse(File.ReadAllText(path));

    public static InputScript Parse(string source)
    {
        var list = new List<Command>();
        var lines = source.Split('\n');
        for (int n = 0; n < lines.Length; n++)
        {
            int line = n + 1;
            string raw = lines[n].TrimEnd('\r');
            string trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            int sp = trimmed.IndexOf(' ');
            string verb = (sp < 0 ? trimmed : trimmed[..sp]).ToLowerInvariant();
            string rest = sp < 0 ? "" : trimmed[(sp + 1)..];
            if (verb != "text")
            {
                int hash = rest.IndexOf('#');
                if (hash >= 0) rest = rest[..hash];
            }
            string[] a = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            try
            {
                list.Add(verb switch
                {
                    "wait" => new Wait(line, ParseDuration(Arg(a, 0))),
                    "move" => new Move(line, Int(Arg(a, 0)), Int(Arg(a, 1))),
                    "click" => new Button(line, Int(Arg(a, 0)), Int(Arg(a, 1)), ParseButton(a), null),
                    "down" => new Button(line, Int(Arg(a, 0)), Int(Arg(a, 1)), ParseButton(a), true),
                    "up" => new Button(line, Int(Arg(a, 0)), Int(Arg(a, 1)), ParseButton(a), false),
                    "key" => new Keys(line, ParseChord(Arg(a, 0)), null),
                    "keydown" => new Keys(line, ParseChord(Arg(a, 0)), true),
                    "keyup" => new Keys(line, ParseChord(Arg(a, 0)), false),
                    "text" => new Text(line, rest),
                    "touch" => ParseTouch(line, a),
                    "tap" => new Tap(line, Int(Arg(a, 0)), Int(Arg(a, 1)), false),
                    "longpress" => new Tap(line, Int(Arg(a, 0)), Int(Arg(a, 1)), true),
                    "drag" => new Drag(line, Int(Arg(a, 0)), Int(Arg(a, 1)), Int(Arg(a, 2)), Int(Arg(a, 3)), a.Length > 4 ? ParseDuration(a[4]) : 10),
                    "pinch" => new Pinch(line, Int(Arg(a, 0)), Int(Arg(a, 1)), Int(Arg(a, 2)), Int(Arg(a, 3)), a.Length > 4 ? ParseDuration(a[4]) : 10),
                    "action" => new Action(line, rest.Trim().Length > 0 ? rest.Trim() : throw new FormatException("action expects a label")),
                    "choice" => new ChoiceCommand(line, rest.Trim().Length > 0 ? rest.Trim() : throw new FormatException("choice expects a label")),
                    "screenshot" => new Screenshot(line, a.Length > 0 ? a[0] : null),
                    "quit" or "exit" => new Quit(line),
                    _ => throw new FormatException($"unknown command '{verb}'"),
                });
            }
            catch (FormatException ex)
            {
                throw new FormatException($"Script line {line}: {ex.Message}", ex);
            }
        }
        return new InputScript(list);
    }

    private static Touch ParseTouch(int line, string[] a) => Arg(a, 0).ToLowerInvariant() switch
    {
        "down" => new Touch(line, TouchAction.Down, Int(Arg(a, 1)), Int(Arg(a, 2)), Int(Arg(a, 3))),
        "move" => new Touch(line, TouchAction.Move, Int(Arg(a, 1)), Int(Arg(a, 2)), Int(Arg(a, 3))),
        "up" => new Touch(line, TouchAction.Up, Int(Arg(a, 1)), 0, 0),
        var v => throw new FormatException($"unknown touch action '{v}'"),
    };

    private static string Arg(string[] a, int i) => i < a.Length ? a[i] : throw new FormatException("missing argument");

    private static int Int(string s) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : throw new FormatException($"'{s}' is not a number");

    private static int ParseDuration(string s)
    {
        s = s.ToLowerInvariant();
        if (s.EndsWith("ms")) return (int)Math.Ceiling(Int(s[..^2]) * Clock.TicksPerSecond / 1000.0);
        if (s.EndsWith('s')) return Int(s[..^1]) * Clock.TicksPerSecond;
        int t = Int(s);
        return t >= 0 ? t : throw new FormatException("negative wait");
    }

    private static MouseButton ParseButton(string[] a) =>
        a.Length < 3 ? MouseButton.Left : a[2].ToLowerInvariant() switch
        {
            "left" or "l" => MouseButton.Left,
            "right" or "r" => MouseButton.Right,
            "middle" or "m" => MouseButton.Middle,
            var b => throw new FormatException($"unknown button '{b}'"),
        };

    private static Key[] ParseChord(string s) => s.Split('+').Select(ParseKey).ToArray();

    public static Key ParseKey(string name)
    {
        string n = name.Trim();
        if (n.Length == 1 && char.IsAsciiDigit(n[0])) return Key.D0 + (n[0] - '0');
        var alias = n.ToLowerInvariant() switch
        {
            "return" => Key.Enter,
            "esc" => Key.Escape,
            "shift" => Key.LeftShift,
            "ctrl" or "control" => Key.LeftCtrl,
            "alt" => Key.LeftAlt,
            "del" => Key.Delete,
            "pgup" => Key.PageUp,
            "pgdn" => Key.PageDown,
            _ => Key.None,
        };
        if (alias != Key.None) return alias;
        if (Enum.TryParse<Key>(n, ignoreCase: true, out var k) && k != Key.None && !int.TryParse(n, out _)) return k;
        throw new FormatException($"unknown key '{name}'");
    }
}
