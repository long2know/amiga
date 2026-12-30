using Colonization.Game.Engine;
using Colonization.Game.Logic.Turn;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.GameFlow;
using Colonization.Game.Ui.Screens.ColonyView;
using Colonization.Game.Ui.Screens.Europe;
using Colonization.Game.Ui.Screens.Map;
using Colonization.Game.Ui.Screens.NewGame;
using Xunit;

namespace Colonization.Game.Tests;

public class LogicFiberTests
{
    [Fact]
    public void SuspendHandsRequestsToTheCallerAndResumeContinues()
    {
        using var fiber = new LogicFiber();
        var answers = new List<object?>();
        fiber.Start(() =>
        {
            answers.Add(fiber.Suspend("first"));
            answers.Add(fiber.Suspend("second"));
        });
        Assert.True(fiber.Busy);
        Assert.Equal("first", fiber.Pending);
        fiber.Resume(1);
        Assert.Equal("second", fiber.Pending);
        fiber.Resume(2);
        Assert.False(fiber.Busy);
        Assert.Null(fiber.Pending);
        Assert.Equal([1, 2], answers);
    }

    [Fact]
    public void JobExceptionsSurfaceOnTheCaller()
    {
        using var fiber = new LogicFiber();
        fiber.Start(() => fiber.Suspend("q"));
        Assert.Throws<InvalidOperationException>(() => fiber.Start(() => { }));
        var ex = Assert.Throws<ArgumentException>(() =>
        {
            fiber.Resume(null);
            fiber.Start(() => throw new ArgumentException("boom"));
        });
        Assert.Equal("boom", ex.Message);
        Assert.False(fiber.Busy);
    }

    [Fact]
    public void DisposeAbandonsASuspendedJob()
    {
        var fiber = new LogicFiber();
        bool after = false;
        fiber.Start(() =>
        {
            fiber.Suspend("q");
            after = true;
        });
        fiber.Dispose();
        Thread.Sleep(50);
        Assert.False(after);
    }
}

/// <summary>A whole game through <see cref="GameLauncher"/> against the original data.</summary>
public class GameFlowTests
{
    private static string WorkDir(string name)
    {
        string dir = Path.Combine(Path.GetDirectoryName(UiData.ArchivePath!)!, "artifacts", "gameflow-tests", name);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Tick(SceneStack stack, InputState input, Action<InputState>? act = null)
    {
        input.BeginTick();
        act?.Invoke(input);
        stack.Update(input);
    }

    private static void Key(SceneStack stack, InputState input, int key) => Tick(stack, input, i => i.PushKey(key));

    private static void TapChoice(SceneStack stack, InputState input, int n)
    {
        var p = Assert.IsType<PopupScene>(stack.Top).Popup;
        int x = p.ChoiceX + 10, y = p.ChoiceY + (n - 1) * p.ChoiceRowHeight + 2;
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, true, PointerKind.Touch));
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, false, PointerKind.Touch));
    }

    /// <summary>Answers whatever the game shows with Enter until the map waits for the player.</summary>
    private static void Settle(SceneStack stack, InputState input, GameController game, int limit = 400)
    {
        for (int n = 0; n < limit; n++)
        {
            if (stack.Top == game.Map && !game.Busy) return;
            Key(stack, input, stack.Top is EuropeScene or ColonyScene ? GameKeys.Escape : GameKeys.Enter);
        }
        Assert.Fail($"The game did not settle; top scene: {stack.Top?.GetType().Name}");
    }

    private static GameController NewGame(SceneStack stack, InputState input, string saves)
    {
        UiData.Assets.Language = "ENG";
        var launcher = GameLauncher.Start(stack, UiData.Assets, saves, inlineWork: true);
        Tick(stack, input);
        TapChoice(stack, input, 1); // English
        TapChoice(stack, input, (int)MainMenuScene.MenuChoice.America);
        TapChoice(stack, input, 1); // difficulty
        TapChoice(stack, input, 2); // France
        for (int i = 0; i < 4 && launcher.Game == null; i++) Key(stack, input, GameKeys.Enter);
        for (int i = 0; i < 5 && launcher.Game == null; i++) Tick(stack, input);
        var game = Assert.IsType<GameController>(launcher.Game);
        Assert.Contains(game.Map, stack.Scenes);
        return game;
    }

    [UiDataFact]
    public void NewGameReachesTheMapAndPlaysTurns()
    {
        var stack = new SceneStack();
        var input = new InputState();
        var game = NewGame(stack, input, WorkDir("turns"));
        try
        {
            Settle(stack, input, game);
            Assert.Equal(TurnPhase.UnitCommand, game.Session.Phase);
            Assert.Equal(game.Player, game.Session.CurrentHumanNation);
            int unit = game.ActiveUnit;
            Assert.True(unit >= 0);
            Assert.Equal(game.Player, (int)game.State.Units[unit].Owner);

            int year = game.State.Header.Year;
            // Every unit is told to do nothing (space); the turn ends by itself, or with Enter when the
            // "End of Turn" option makes the map wait.
            for (int n = 0; n < 200 && game.State.Header.Year < year + 3; n++)
            {
                Key(stack, input, game.EndOfTurn ? GameKeys.Enter : ' ');
                Settle(stack, input, game);
            }
            Assert.True(game.State.Header.Year >= year + 3);
        }
        finally
        {
            game.Dispose();
        }
    }

    [UiDataFact]
    public void SaveAndLoadThroughTheGameMenu()
    {
        var stack = new SceneStack();
        var input = new InputState();
        string saves = WorkDir("save");
        var game = NewGame(stack, input, saves);
        Settle(stack, input, game);
        Assert.Null(game.Execute(MapCommand.SaveGame, game.ActiveUnit));
        Assert.Equal("SAVEGAME", Assert.IsType<PopupScene>(stack.Top).Popup.Section);
        TapChoice(stack, input, 1);
        Assert.Equal("SAVEGOOD", Assert.IsType<PopupScene>(stack.Top).Popup.Section);
        Key(stack, input, GameKeys.Enter);
        Assert.True(File.Exists(Path.Combine(saves, SaveSlots.FileName(0, assignAvailable: false))));

        GameState? loaded = null;
        game.Loaded = s => loaded = s;
        game.Execute(MapCommand.LoadGame, game.ActiveUnit);
        TapChoice(stack, input, 1);
        Assert.Equal("LOADGOOD", Assert.IsType<PopupScene>(stack.Top).Popup.Section);
        Key(stack, input, GameKeys.Enter);
        Assert.NotNull(loaded);
        Assert.Equal(game.State.Header.Year, loaded!.Header.Year);
        Assert.Equal(game.State.Units.Count, loaded.Units.Count);
        game.Dispose();
    }
}
