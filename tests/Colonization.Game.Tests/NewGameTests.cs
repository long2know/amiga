using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.NewGame;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.NewGame;
using Colonization.Game.Tests.Ui;
using Colonization.Game.World;
using Xunit;

namespace Colonization.Game.Tests;

/// <summary>Hall of Fame file format and insertion (FUN_0003edea); no game data needed.</summary>
public class HallOfFameTests
{
    [Fact]
    public void InsertKeepsRatingOrderAndRoundTrips()
    {
        var h = HallOfFame.Parse(null);
        Assert.All(h.Entries, e => Assert.True(e.IsEmpty));
        h.Insert(new HallOfFameEntry { Name = "A", Nation = 0, Rating = 40, Score = 100, Year = 1700 });
        h.Insert(new HallOfFameEntry { Name = "B", Nation = 1, Rating = 60, Score = 200, Year = 1750 });
        h.Insert(new HallOfFameEntry { Name = "C", Nation = 2, Rating = 40, Score = 50, Year = 1760 });
        Assert.Equal(2, h.Inserted); // equal rating goes after the existing entry (bgt at 0x3eea4)
        Assert.Equal(["B", "A", "C"], h.Entries.Take(3).Select(e => e.Name));

        var bytes = h.ToBytes();
        Assert.Equal(0xd2, bytes.Length);
        Assert.Equal(0x3c, bytes[0x27]); // big-endian rating word (+0x26) of record 0 (60)
        var back = HallOfFame.Parse(bytes);
        Assert.Equal(h.Entries.Take(5).Select(e => (e.Name, e.Nation, e.Rating, e.Score, e.Year)),
            back.Entries.Take(5).Select(e => (e.Name, e.Nation, e.Rating, e.Score, e.Year)));
    }

    [Fact]
    public void FullTableDropsLowestIntoSentinel()
    {
        var h = new HallOfFame();
        for (int i = 0; i < 5; i++) h.Insert(new HallOfFameEntry { Name = $"P{i}", Nation = 0, Rating = (short)(50 + i) });
        h.Insert(new HallOfFameEntry { Name = "Low", Nation = 0, Rating = 1 });
        Assert.Equal(5, h.Inserted);
        Assert.Equal("Low", h.Entries[5].Name);
        Assert.Equal("P4", h.Entries[0].Name);
    }
}

/// <summary>The start-up flow against the original data.</summary>
public class NewGameTests
{
    private static string WorkDir(string name)
    {
        string dir = Path.Combine(Path.GetDirectoryName(UiData.ArchivePath!)!, "artifacts", "newgame-tests", name);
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

    private static void Tap(SceneStack stack, InputState input, int x, int y)
    {
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, true, PointerKind.Touch));
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, false, PointerKind.Touch));
    }

    /// <summary>Taps choice <paramref name="n"/> (1-based) of the popup on top.</summary>
    private static void TapChoice(SceneStack stack, InputState input, int n)
    {
        var p = Assert.IsType<PopupScene>(stack.Top).Popup;
        Tap(stack, input, p.ChoiceX + 10, p.ChoiceY + (n - 1) * p.ChoiceRowHeight + 2);
    }

    private static string TopSection(SceneStack stack) => Assert.IsType<PopupScene>(stack.Top).Popup.Section;

    private static MainMenuScene NewMenu(SceneStack stack, string saveDir)
    {
        UiData.Assets.Language = "ENG";
        var menu = new MainMenuScene(UiData.Assets, saveDir, ticks: () => 1234, random: new GameRandom(7), inlineWork: true);
        stack.Push(menu);
        return menu;
    }

    private static void Shot(SceneStack stack, string name)
    {
        var s = new Surface();
        stack.Render(s);
        PngWriter.WriteIndexed(Path.Combine(UiData.ScreenshotDir(), name + ".png"), s.Image, stack.Palette!.Colors);
    }

    [UiDataFact]
    public void CreateIsDeterministicAndComplete()
    {
        var assets = UiData.Assets;
        assets.Language = "ENG";
        var rules = GameRules.Load(assets);
        var options = new NewGameOptions(false, Difficulty.Conquistador, Nation.France, "Tester",
            new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 1, Climate = 1, Erosion = 1 });
        GameState Make() => new NewGameSetup(assets, rules, new GameRandom(42), () => 99).Create(options);
        var a = Make();
        var b = Make();
        Assert.Equal(SaveGame.Write(a), SaveGame.Write(b));

        Assert.Equal(NewGameSetup.StartYear, a.Header.Year);
        Assert.Equal((short)Nation.France, a.Header.HumanNation);
        Assert.Equal("Tester", a.Players[(int)Nation.France].LeaderName);
        Assert.Equal(PlayerControl.Human, a.Players[(int)Nation.France].Control);
        Assert.All(Enumerable.Range(0, 4).Where(n => n != 1), n => Assert.Equal(PlayerControl.Computer, a.Players[n].Control));
        for (int n = 0; n < 4; n++) Assert.Contains(a.Units, u => (int)u.Owner == n);
        Assert.NotEmpty(a.Settlements);

        // The game survives a save/load round trip.
        Assert.Equal(SaveLoadResult.Ok, SaveGame.TryRead(SaveGame.Write(a), out var loaded));
        Assert.Equal(a.Units.Count, loaded!.Units.Count);
    }

    [UiDataFact]
    public void MenuToNewGameByTaps()
    {
        var stack = new SceneStack();
        var input = new InputState();
        var menu = NewMenu(stack, WorkDir("newgame"));
        GameState? started = null;
        menu.OnStartGame = g => started = g;

        Tick(stack, input);
        Assert.Equal("PICKLANGUAGE", TopSection(stack));
        Shot(stack, "newgame-language");
        TapChoice(stack, input, 1);
        Assert.Equal("ENG", menu.Language);
        Assert.Equal("BEGINMENU", TopSection(stack));
        Shot(stack, "newgame-menu");

        TapChoice(stack, input, (int)MainMenuScene.MenuChoice.NewWorld);
        Assert.Equal("DIFFICULTY", TopSection(stack));
        Shot(stack, "newgame-difficulty");
        TapChoice(stack, input, 2);
        Assert.Equal("PICKNATION", TopSection(stack));
        Shot(stack, "newgame-nation");
        TapChoice(stack, input, 3);
        Assert.Equal("LEADERNAME", TopSection(stack));
        Shot(stack, "newgame-leader");
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal("NATION2A", TopSection(stack));
        Shot(stack, "newgame-nation2a");
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal("NATION2B", TopSection(stack));
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));

        var working = Assert.IsType<WorkingScene>(stack.Top);
        working.Report(15);
        Shot(stack, "newgame-working");
        Tick(stack, input);
        Assert.Null(working.Error);
        Assert.NotNull(started);
        Assert.True(menu.IsFinished);
        Assert.Equal(Difficulty.Explorer, started!.Header.Difficulty);
        Assert.Equal((short)Nation.Spain, started.Header.HumanNation);
        Assert.Equal(menu.Rules!.Nations[2].LeaderName, started.Players[2].LeaderName);
        Assert.Contains(started.Units, u => u.Owner == Nation.Spain);
    }

    [UiDataFact]
    public void CancelledDifficultyReturnsToMenuAndQuitRequestsExit()
    {
        var stack = new SceneStack();
        var input = new InputState();
        var menu = NewMenu(stack, WorkDir("cancel"));
        Tick(stack, input);
        TapChoice(stack, input, 1);
        TapChoice(stack, input, (int)MainMenuScene.MenuChoice.America);
        Assert.Equal("DIFFICULTY", TopSection(stack));
        Tick(stack, input, i => i.PushKey(GameKeys.Escape));
        Assert.Equal("BEGINMENU", TopSection(stack));
        TapChoice(stack, input, (int)MainMenuScene.MenuChoice.Quit);
        Assert.True(stack.QuitRequested);
        Assert.True(menu.IsFinished);
    }

    [UiDataFact]
    public void CustomizeByTapsAndKeys()
    {
        var stack = new SceneStack();
        var input = new InputState();
        var menu = NewMenu(stack, WorkDir("customize"));
        Tick(stack, input);
        TapChoice(stack, input, 1);
        TapChoice(stack, input, (int)MainMenuScene.MenuChoice.Customize);
        var c = Assert.IsType<CustomizeWorldScene>(stack.Top);
        Assert.Equal([1, 1, 1, 1, 1], c.Values);

        var (x, y) = CustomizeWorldScene.CellOrigin(2, 0);
        Tap(stack, input, x + 5, y + 5);
        Assert.Equal(2, c.Cursor);
        Assert.Equal(0, c.Values[2]);
        Tick(stack, input, i => i.PushKey(GameKeys.Tab));
        Tick(stack, input, i => i.PushKey(GameKeys.Space));
        Assert.Equal(3, c.Cursor);
        Assert.Equal(2, c.Values[3]);
        Tick(stack, input, i => i.PushKey(GameKeys.Down)); // keypad 2: +1 wraps
        Assert.Equal(0, c.Values[3]);
        Shot(stack, "newgame-customize");
        Assert.Equal(new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 0, Climate = 0, Erosion = 1 }, c.Options);

        Tick(stack, input, i => i.PushKey(GameKeys.Escape));
        Assert.True(c.Cancelled);
        Assert.Equal("BEGINMENU", TopSection(stack));
    }

    [UiDataFact]
    public void LoadGameListsSlotsAndStartsLoadedGame()
    {
        var assets = UiData.Assets;
        assets.Language = "ENG";
        var rules = GameRules.Load(assets);
        var dir = WorkDir("load");
        var g = new NewGameSetup(assets, rules, new GameRandom(3), () => 5).Create(new NewGameOptions(false,
            Difficulty.Governor, Nation.Netherlands, "Peter Minuit", new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 1, Climate = 1, Erosion = 1 }));
        SaveGame.Write(g, SaveSlots.HostPath(dir, 1));

        var stack = new SceneStack();
        var input = new InputState();
        var menu = NewMenu(stack, dir);
        GameState? started = null;
        menu.OnStartGame = s => started = s;
        Tick(stack, input);
        TapChoice(stack, input, 1);
        TapChoice(stack, input, (int)MainMenuScene.MenuChoice.Load);
        var list = Assert.IsType<PopupScene>(stack.Top).Popup;
        Assert.Equal("LOADGAME", list.Section);
        Assert.Equal(LoadGameMenu.EmptySlot("ENG"), list.Choices[0].Label);
        string line = list.Choices[1].Label;
        Assert.StartsWith(rules.Difficulties[3] + " Peter Minuit " + menu.Labels!.Misc[LoadGameMenu.OfTheMisc] + " "
            + rules.Nations[3].Nationality + ",", line);
        Assert.EndsWith("1492", line);
        Shot(stack, "newgame-load");

        TapChoice(stack, input, 2);
        Assert.Equal("LOADGOOD", TopSection(stack));
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.NotNull(started);
        Assert.Equal(SaveGame.Write(g), SaveGame.Write(started!));
    }

    [UiDataFact]
    public void HallOfFameShowsTableAndClosesOnTap()
    {
        var dir = WorkDir("hof");
        var h = new HallOfFame();
        h.Insert(new HallOfFameEntry { Name = "John Smith", Nation = 0, Difficulty = 2, Year = 1776, Score = 1234, Rating = 87, Free = 1, President = 1 });
        h.Insert(new HallOfFameEntry { Name = "Peter Minuit", Nation = 3, Difficulty = 0, Year = 1600, Score = 321, Rating = 12 });
        Assert.True(h.Save(dir));

        var stack = new SceneStack();
        var input = new InputState();
        var menu = NewMenu(stack, dir);
        Tick(stack, input);
        TapChoice(stack, input, 1);
        TapChoice(stack, input, (int)MainMenuScene.MenuChoice.HallOfFame);
        var hof = Assert.IsType<HallOfFameScene>(stack.Top);
        Assert.Equal("John Smith", hof.Table.Entries[0].Name);
        var labels = menu.Labels!;
        var rules = menu.Rules!;
        Assert.Equal(($"1.  {rules.Difficulties[2]} John Smith {labels.Misc[19]} {labels.Misc[191]} {rules.Nations[0].Nationality}", 10),
            hof.Line1(0, hof.Table.Entries[0]));
        Assert.Equal($"{labels.Misc[195]}, {rules.Nations[0].IndependentName} {labels.Misc[193]} {labels.Misc[194]} 1776.  {labels.Misc[198]}: 1234",
            hof.Line2(hof.Table.Entries[0]));
        Assert.Equal($"{labels.Misc[197]}, {rules.Nations[3].Nationality} {labels.Misc[95]} {labels.Misc[193]} {labels.Misc[194]} 1600.  {labels.Misc[198]}: 321",
            hof.Line2(hof.Table.Entries[1]));
        Shot(stack, "newgame-halloffame");
        Tap(stack, input, 160, 100);
        Assert.Equal("BEGINMENU", TopSection(stack));
    }
}
