using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Turn;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.GameFlow;
using Colonization.Game.Ui.Screens.ColonyView;
using Colonization.Game.Ui.Screens.Europe;
using Colonization.Game.Ui.Screens.NewGame;

namespace Colonization.Game.Tests.Playtest;

/// <summary>
/// Plays a game like a human through <see cref="GameLauncher"/> (inline logic): every popup the game shows is logged
/// and answered by <see cref="Policy"/>, screenshots of what the player sees are written on request, and stalls
/// (the same popup over and over, a turn that never ends) fail the run.
/// </summary>
public sealed class PlaytestDriver : IDisposable
{
    public PlaytestDriver(string name, int nation = 2, int difficulty = 1, int seedScene = 0)
    {
        Dir = Path.Combine(Path.GetDirectoryName(UiData.ArchivePath!)!, "artifacts", "playtest", name);
        if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true);
        Directory.CreateDirectory(Dir);
        Log = new StreamWriter(Path.Combine(Dir, "log.txt")) { AutoFlush = true };
        UiData.Assets.Language = "ENG";
        Launcher = GameLauncher.Start(Stack, UiData.Assets, Path.Combine(Dir, "saves"), inlineWork: true);
        Tick();
        TapChoice(1); // English
        TapChoice((int)MainMenuScene.MenuChoice.America);
        TapChoice(difficulty);
        TapChoice(nation);
        for (int i = 0; i < 4 && Launcher.Game == null; i++) Key(GameKeys.Enter);
        for (int i = 0; i < 5 && Launcher.Game == null; i++) Tick();
        Game = Launcher.Game ?? throw new InvalidOperationException("no game");
        Settle();
    }

    public string Dir { get; }
    public StreamWriter Log { get; }
    public SceneStack Stack { get; } = new();
    public InputState Input { get; } = new();
    public GameLauncher Launcher { get; }
    public GameController Game { get; private set; }
    public GameSession S => Game.Session;
    public GameState St => Game.State;
    public int Me => Game.Player;
    public NationState Nation => St.Nations[Me];

    /// <summary>Answer for a popup (1-based choice), null for the default (Enter).</summary>
    public Func<Popup, int?>? Policy { get; set; }

    /// <summary>Every popup shown: section and text.</summary>
    public List<(int Year, string Section, string Text, int Answer)> Popups { get; } = [];

    /// <summary>Other scenes passed while settling (woodcuts, reports...).</summary>
    public List<string> Scenes { get; } = [];

    /// <summary>Called for every popup before it is answered (the logic waits behind it).</summary>
    public Action<Popup>? Seen { get; set; }

    /// <summary>Called on every tick of a map animation (unit slide, combat).</summary>
    public Action? Animating { get; set; }

    public bool ShotEveryPopup { get; set; }
    public int ShotCount { get; private set; }

    public void W(string line) => Log.WriteLine($"[{St.Header.Year} {St.Header.Season}] {line}");

    public void Tick(Action<InputState>? act = null)
    {
        Input.BeginTick();
        act?.Invoke(Input);
        Stack.Update(Input);
    }

    public void Key(int key) => Tick(i => i.PushKey(key));

    public void TapChoice(int n)
    {
        var p = ((PopupScene)Stack.Top!).Popup;
        int x = p.ChoiceX + 10, y = p.ChoiceY + (n - 1) * p.ChoiceRowHeight + 2;
        Tick(i => i.SetPointer(x, y, MouseButtons.Left, true, PointerKind.Touch));
        Tick(i => i.SetPointer(x, y, MouseButtons.Left, false, PointerKind.Touch));
    }

    public static string PopupText(Popup p) =>
        string.Join(" | ", p.Lines.Select(l => l.Text)) +
        (p.Choices.Count > 0 ? " || " + string.Join(" / ", p.Choices.Select(c => c.Text)) : "");

    /// <summary>Answers whatever is shown until the map waits for the player.</summary>
    public void Settle(int limit = 3000)
    {
        string last = "";
        int repeats = 0;
        int animated = 0;
        for (int n = 0; n < limit; n++)
        {
            var top = Stack.Top;
            if (top == Game.Map && !Game.Busy) return;
            if (top == Game.Map && Game.Map.Animating && animated++ < 1_000_000)
            {
                // Unit slides take ticks without being a stall.
                Animating?.Invoke();
                Tick();
                n--;
                continue;
            }
            if (top is PopupScene ps)
            {
                var p = ps.Popup;
                string text = PopupText(p);
                string sig = p.Section + text;
                repeats = sig == last ? repeats + 1 : 0;
                last = sig;
                if (repeats > 40) throw new InvalidOperationException($"Popup loop: {p.Section}: {text} [{DescribeActive()}]");
                Seen?.Invoke(p);
                if (ShotEveryPopup) Shot("popup-" + p.Section);
                int? choice = p.Choices.Count > 0 ? Policy?.Invoke(p) : null;
                Popups.Add((St.Header.Year, p.Section, text, choice ?? 0));
                W($"POPUP {p.Section}: {text}{(choice is { } c ? $" => {c}" : "")}");
                if (choice is { } ch && ch >= 1 && ch <= p.Choices.Count) TapChoice(ch);
                else Key(GameKeys.Enter);
                continue;
            }
            if (top is EuropeScene or ColonyScene)
            {
                W($"SCENE {top.GetType().Name} (closed)");
                Key(GameKeys.Escape);
                continue;
            }
            if (top != Game.Map && top != null)
            {
                string name = top.GetType().Name;
                if (Scenes.Count == 0 || Scenes[^1] != name || repeats == 0) { Scenes.Add(name); W($"SCENE {name}"); }
                if (ShotEveryPopup) Shot("scene-" + name);
                repeats = name == last ? repeats + 1 : 0;
                last = name;
                if (repeats > 400) throw new InvalidOperationException($"Scene stuck: {name}");
                Key(GameKeys.Enter);
                continue;
            }
            Tick();
        }
        throw new InvalidOperationException($"The game did not settle; top scene: {Stack.Top?.GetType().Name}");
    }

    public string DescribeActive()
    {
        int a = St.Header.ActiveUnit;
        if (a < 0 || a >= St.Units.Count) return "no active unit";
        var u = St.Units[a];
        return $"unit {a} {u.Type} nation {u.NationByte & 15} at {u.X},{u.Y} orders {u.Orders} dest {u.DestX},{u.DestY} moves {u.Byte05}";
    }

    /// <summary>Runs a player command on the logic and settles.</summary>
    public void Do(Action<GameSession> job)
    {
        Game.RunJob(() => job(S));
        Settle();
    }

    public string Shot(string name, int ticks = 3)
    {
        for (int i = 0; i < ticks; i++) Tick();
        var s = new Surface();
        Stack.Render(s);
        var pal = Stack.Palette ?? UiData.Assets.Palette("Viceroy.pal");
        string file = Path.Combine(Dir, $"{++ShotCount:D4}-{name}.png");
        PngWriter.WriteIndexed(file, s.Image, pal.Colors);
        return file;
    }

    public void Dispose()
    {
        Game?.Dispose();
        Log.Dispose();
    }
}
