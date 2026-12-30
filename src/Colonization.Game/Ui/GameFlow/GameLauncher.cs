using Colonization.Game.Engine;
using Colonization.Game.State;
using Colonization.Game.Ui.Screens.NewGame;

namespace Colonization.Game.Ui.GameFlow;

/// <summary>
/// What a host starts: the main menu (<see cref="MainMenuScene"/>), then the game it creates or loads
/// (<see cref="GameController"/> over the map). A game loaded from the game menu replaces the running one;
/// leaving a game (retire, the end of the game) returns to the main menu — DEVIATION: the original quits to DOS
/// there, which would end a browser session.
/// </summary>
public sealed class GameLauncher : IDisposable
{
    private readonly SceneStack _stack;
    private readonly GameAssets _assets;
    private readonly string _saveDirectory;
    private readonly bool _inlineWork;

    /// <param name="saveDirectory">Host directory standing for COLONIZATIONSAVES:.</param>
    /// <param name="inlineWork">Build new worlds on the scene thread (headless/scripted runs).</param>
    public GameLauncher(SceneStack stack, GameAssets assets, string saveDirectory, bool inlineWork = false)
    {
        _stack = stack;
        _assets = assets;
        _saveDirectory = saveDirectory;
        _inlineWork = inlineWork;
    }

    /// <summary>The running game, if any.</summary>
    public GameController? Game { get; private set; }

    /// <summary>The main menu currently shown (null while a game runs).</summary>
    public MainMenuScene? Menu { get; private set; }

    /// <summary>Raised when a game starts (tests and scripted runs).</summary>
    public event Action<GameController>? GameStarted;

    /// <summary>Creates a launcher and shows the main menu on <paramref name="stack"/>.</summary>
    public static GameLauncher Start(SceneStack stack, GameAssets assets, string saveDirectory, bool inlineWork = false)
    {
        var launcher = new GameLauncher(stack, assets, saveDirectory, inlineWork);
        launcher.ShowMainMenu();
        return launcher;
    }

    public void ShowMainMenu()
    {
        EndGame();
        var menu = new MainMenuScene(_assets, _saveDirectory, () => _stack.Clock.Ticks, inlineWork: _inlineWork);
        menu.OnStartGame = state => Play(menu, state);
        Menu = menu;
        _stack.Push(menu);
    }

    private void Play(MainMenuScene menu, GameState state)
    {
        if (menu.Rules == null || menu.Labels == null || menu.Dialogs == null) return;
        Menu = null;
        // The menu reads GameSmall{LANG}.txt; the game proper uses the full Game{LANG}.txt.
        Play(state, menu.StartedFromSave, menu.Rules, menu.Labels, Framework.Dialogs.Load(_assets), menu.Random);
    }

    private void Play(GameState state, bool resumed, Rules.GameRules rules, Rules.GameLabels labels,
        Framework.Dialogs dialogs, Logic.GameRandom random)
    {
        EndGame();
        var game = new GameController(_stack, _assets, state, rules, labels, dialogs, random, _saveDirectory, resumed);
        game.Exited = ShowMainMenu;
        game.Loaded = loaded => Play(loaded, true, rules, labels, dialogs, random);
        Game = game;
        game.Start();
        GameStarted?.Invoke(game);
    }

    private void EndGame()
    {
        foreach (var scene in _stack.Scenes.ToList())
            if (scene is IDisposable d)
                d.Dispose();
        Game?.Dispose();
        Game = null;
        _stack.Clear();
    }

    public void Dispose() => EndGame();
}
