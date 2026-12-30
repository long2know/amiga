using Colonization.Game.Logic.Politics;

namespace Colonization.Game.Logic.Game;

/// <summary>Where a <see cref="GameMessage"/> came from.</summary>
public enum GameMessageKind
{
    /// <summary>Informational popup (FUN_0001d098 / FUN_0001d0c0 / FUN_0001d0f2).</summary>
    Info,
    /// <summary>Choice popup (FUN_0001d106); <see cref="GameMessage.Answer"/> holds the 1-based answer given.</summary>
    Question,
    /// <summary>Text entry (FUN_0001bb76, e.g. the colony name of FUN_000376a2).</summary>
    Input,
    /// <summary>A sound effect / music cue (FUN_000394fa effect, FUN_0003f4fe music); no text.</summary>
    Sound,
    /// <summary>A screen the original opens (Europe, colony); no text.</summary>
    Screen,
    /// <summary>The original wrote an autosave (slots 8/9/10).</summary>
    Autosave,
    /// <summary>A colony turn event (<see cref="Colonies.ColonyEvent"/> in <see cref="GameMessage.Payload"/>).</summary>
    Colony,
    /// <summary>A notification from the native code (<see cref="Natives.NativeMessage"/> etc. in the payload).</summary>
    Native,
    /// <summary>
    /// FUN_000268b8 from FUN_00023dd4: a visible unit slides from (<see cref="GameMessage.Numbers"/>[0],
    /// [1]) to (<see cref="GameMessage.X"/>, <see cref="GameMessage.Y"/>); the payload is a copy of the unit as drawn.
    /// </summary>
    Move,
}

/// <summary>Screens the turn code asks the UI to open.</summary>
public enum GameScreen
{
    None,
    /// <summary>0x77D52 / FUN_00072e0a: the Europe screen (ship refitted in Europe, immigrant waiting at the docks).</summary>
    Europe,
    /// <summary>FUN_0006c44a: the colony screen (new colony, ship docking).</summary>
    Colony,
}

/// <summary>
/// One structured message raised by the game logic, in the order the original shows them. <see cref="Key"/> is the
/// GameENG.txt section name (null when the original shows no text or the text is composed by the UI from
/// <see cref="Payload"/>); %STRINGn / %NUMBERn values are in <see cref="Strings"/> / <see cref="Numbers"/>.
/// </summary>
public sealed class GameMessage
{
    public GameMessage(GameMessageKind kind, string? key, int nation = -1)
    {
        Kind = kind;
        Key = key;
        Nation = nation;
    }

    public GameMessageKind Kind { get; }
    public string? Key { get; }
    /// <summary>Nation the message is addressed to / about (−1 = none).</summary>
    public int Nation { get; }
    public int Unit { get; init; } = -1;
    public int Colony { get; init; } = -1;
    public int X { get; init; } = -1;
    public int Y { get; init; } = -1;
    public string?[] Strings { get; } = new string?[5];
    public int[] Numbers { get; } = new int[4];
    /// <summary>%STRINGn slots the original fills from a GameENG list section (e.g. @GREATKINGS line n); the UI may
    /// localise them, <see cref="Strings"/> holds the English text.</summary>
    public List<TextListRef> ListStrings { get; } = [];
    /// <summary>Option texts (when the original builds the menu at run time); empty = the options of the key.</summary>
    public List<string> Options { get; } = [];
    /// <summary>
    /// hunk93_start: a colony notice asking "Continue turn." (1) / "Zoom to colony." (2) (Labels Misc[34]/[35]).
    /// </summary>
    public bool ZoomChoice { get; set; }
    /// <summary>Sound effect (Kind Sound: effect number) or music track (<see cref="Music"/>).</summary>
    public int Sound { get; init; } = -1;
    public int Music { get; init; } = -1;
    public GameScreen Screen { get; init; }
    /// <summary>Autosave slot written (Kind Autosave).</summary>
    public int Slot { get; init; } = -1;
    /// <summary>The module's own event record (PoliticsEvent, ColonyEvent, NativeMessage, ContactMessage, ...).</summary>
    public object? Payload { get; init; }
    /// <summary>Answer given to a question (1-based) or the text entered.</summary>
    public int Answer { get; set; }
    public string? Text { get; set; }

    public GameMessage S(int i, string? s)
    {
        Strings[i] = s;
        return this;
    }

    public GameMessage N(int i, int n)
    {
        Numbers[i] = n;
        return this;
    }

    /// <summary>
    /// The original stops for this message: popups (FUN_0001d098 / FUN_0001d0c0 / FUN_0001d0f2 wait for a click),
    /// woodcuts, screens and the unit slides / combat animations. Plain sounds and autosave notices do not wait.
    /// </summary>
    public bool IsModal => Kind switch
    {
        GameMessageKind.Info or GameMessageKind.Native or GameMessageKind.Screen or GameMessageKind.Move => true,
        GameMessageKind.Colony => Key != null,
        GameMessageKind.Sound => Payload is Combat.CombatCue,
        _ => false,
    };

    public override string ToString() => $"{Kind} {Key} n={Nation}";
}

/// <summary>
/// Answers the questions the original asks during the turn (choice boxes, name entry). The UI implements it by
/// showing the popup modally; headless runs use <see cref="AutoDecisions"/>.
/// </summary>
public interface IGameDecisions
{
    /// <summary>FUN_0001d106: the 1-based option chosen.</summary>
    int Ask(GameMessage message);

    /// <summary>FUN_0001bb76: the text entered; <paramref name="proposed"/> is the default shown.</summary>
    string Enter(GameMessage message, string proposed);

    /// <summary>
    /// A modal message (<see cref="GameMessage.IsModal"/>) was just posted: an interactive host shows everything
    /// queued so far and returns when the player has acknowledged it, so that the screen shows the state of that
    /// moment. Headless decisions return at once.
    /// </summary>
    void Show(GameMessage message) { }
}

/// <summary>Headless decisions: answer 1 (or a per-key override) and accept every proposed name.</summary>
public sealed class AutoDecisions : IGameDecisions
{
    public Dictionary<string, int> Answers { get; } = new(StringComparer.Ordinal);
    public int Default { get; set; } = 1;

    public int Ask(GameMessage message) =>
        message.Key != null && Answers.TryGetValue(message.Key, out int a) ? a : Default;

    public string Enter(GameMessage message, string proposed) => proposed;
}
