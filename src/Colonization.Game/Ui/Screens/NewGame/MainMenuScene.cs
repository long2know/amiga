using Colonization.Formats.Graphics;
using Colonization.Formats.Text;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.NewGame;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.World;

namespace Colonization.Game.Ui.Screens.NewGame;

/// <summary>
/// The game's root scene: hunk54 FUN_00035220 (start-up: music 0x38, PICKLANGUAGE on a blank screen with
/// the GameSmallENG dialogs, then the language's rules, labels and dialogs) and the opening menu
/// FUN_00034c4a (OPENMENU picture and palette, BEGINMENU popup). Its choices:
/// <list type="number">
/// <item>Start a game in the New World: five random world words 0x77944.. (FUN_00040406(3)), FUN_00034768(0).</item>
/// <item>Start a game in America: the same with FUN_00034768(1).</item>
/// <item>Customize New World: the words set to 1, FUN_0003591c (<see cref="CustomizeWorldScene"/>; Esc returns
/// to the menu), then FUN_00034768(0).</item>
/// <item>Load game: FUN_00027444 (<see cref="LoadGameMenu"/>).</item>
/// <item>View Hall of Fame: FUN_0003edea(0) (<see cref="HallOfFameScene"/>), then the menu again.</item>
/// <item>Quit (and any other result: the default case of the switch at 0x34f1c).</item>
/// </list>
/// FUN_00034768 / FUN_00033616 ask DIFFICULTY, PICKNATION, LEADERNAME (a cancel returns to the menu), show
/// NATION{n}A / NATION{n}B, then build the world under the "working" window (<see cref="WorkingScene"/>).
/// The finished <see cref="GameState"/> is handed to <see cref="OnStartGame"/>.
/// </summary>
public sealed class MainMenuScene : Scene
{
    /// <summary>FUN_00016182(0x38) at 0x35232: the start-up music.</summary>
    public const int StartupMusic = 0x38;
    /// <summary>BEGINMENU %STRING0 / %STRING1 (version and date strings of the Amiga release).</summary>
    public const string Version = "1.11", VersionDate = "31-May-95";

    public enum MenuChoice { NewWorld = 1, America = 2, Customize = 3, Load = 4, HallOfFame = 5, Quit = 6 }

    private static readonly string[] Languages = ["ENG", "FRE", "GER"];

    private readonly GameAssets _assets;
    private readonly string _saveDirectory;
    private readonly Func<long>? _ticks;
    private readonly bool _inlineWork;
    private readonly IndexedImage _picture;
    private readonly Palette _menuPalette;
    private readonly Palette _blankPalette;
    private bool _started;

    /// <param name="saveDirectory">Host directory standing for COLONIZATIONSAVES: (saves and HallFame.dat).</param>
    /// <param name="ticks">Timer for the re-seeds of rand() (FUN_00040402).</param>
    /// <param name="inlineWork">Build the world on the first update of the working window instead of a background task.</param>
    public MainMenuScene(GameAssets assets, string saveDirectory, Func<long>? ticks = null, GameRandom? random = null,
        bool inlineWork = false)
    {
        _assets = assets;
        _saveDirectory = saveDirectory;
        _ticks = ticks;
        _inlineWork = inlineWork;
        Random = random ?? new GameRandom((ushort)Environment.TickCount);
        _picture = assets.Picture("OpenMenu").Image;
        _menuPalette = assets.Palette("OpenMenu.pik");
        _blankPalette = assets.Palettes.Viceroy;
    }

    /// <summary>Receives the new or loaded game; the menu has finished when it is called.</summary>
    public Action<GameState>? OnStartGame { get; set; }

    public GameRandom Random { get; }

    /// <summary>The game handed to <see cref="OnStartGame"/> was loaded from a save (its turn resumes).</summary>
    public bool StartedFromSave { get; private set; }

    /// <summary>Null until the language is picked.</summary>
    public string? Language { get; private set; }
    public GameRules? Rules { get; private set; }
    public GameLabels? Labels { get; private set; }
    public Dialogs? Dialogs { get; private set; }

    /// <summary>The working window of the game being built, while it runs.</summary>
    public WorkingScene? Working { get; private set; }

    public override bool IsOpaque => true;
    public override Palette? Palette => Language == null ? _blankPalette : _menuPalette;

    public override void Update(InputState input, TimeSpan dt)
    {
        if (_started || Stack == null) return;
        _started = true;
        Stack.Audio.PlayMusic(StartupMusic);
        var english = new Dialogs(UiTheme.Load(_assets), SmallText(), pictures: Dialogs.PictureLoader(_assets));
        english.Show(Stack, "PICKLANGUAGE", r =>
        {
            // 0x35290: 1 = ENG, 2 = FRE, 3 = GER, anything else ENG (DAT_0007333a).
            SetLanguage(r.Choice is >= 1 and <= 3 ? Languages[r.Choice - 1] : "ENG");
            ShowMenu();
        });
    }

    public override void Render(Surface s)
    {
        s.Clear(0);
        if (Language != null) s.Blit(_picture, 0, 0);
    }

    /// <summary>Loads the rules, labels and popup texts of a language (also used by tests to skip PICKLANGUAGE).</summary>
    public void SetLanguage(string language)
    {
        Language = language;
        _assets.Language = language;
        Rules = GameRules.Load(_assets);
        Labels = GameLabels.Load(_assets);
        Dialogs = new Dialogs(UiTheme.Load(_assets), SmallText(), pictures: Dialogs.PictureLoader(_assets));
    }

    private TextFileSections SmallText() =>
        new(GameText.Decode(_assets.Bytes($"GameSmall{_assets.Language}.txt")));

    /// <summary>0x34ef0: the BEGINMENU popup over the OPENMENU picture.</summary>
    public void ShowMenu()
    {
        if (Stack == null || Dialogs == null) return;
        Dialogs.Variables.SetString(0, Version).SetString(1, VersionDate).SetString(2, "");
        Dialogs.Show(Stack, "BEGINMENU", r => Choose((MenuChoice)r.Choice));
    }

    /// <summary>The switch at 0x34f1c.</summary>
    public void Choose(MenuChoice choice)
    {
        if (Stack == null || Dialogs == null || Rules == null || Labels == null) return;
        switch (choice)
        {
            case MenuChoice.NewWorld:
            case MenuChoice.America:
            {
                var world = NewGameOptions.RandomWorld(Random);
                StartNewGame(choice == MenuChoice.America, world);
                break;
            }
            case MenuChoice.Customize:
            {
                var customize = new CustomizeWorldScene(_assets, Dialogs.Theme, Labels, [1, 1, 1, 1, 1]);
                Stack.Show(customize, c =>
                {
                    if (c.Cancelled) ShowMenu();
                    else StartNewGame(false, c.Options);
                });
                break;
            }
            case MenuChoice.Load:
                LoadGameMenu.Show(Stack, Dialogs, Rules, Labels, _saveDirectory, (outcome, state) =>
                {
                    // DEVIATION: a read error (FUN_00027444 returns 2) quits the original; the port returns to the menu.
                    if (outcome == LoadGameMenu.Outcome.Loaded && state != null)
                    {
                        StartedFromSave = true;
                        Start(state);
                    }
                    else ShowMenu();
                });
                break;
            case MenuChoice.HallOfFame:
                Stack.Show(new HallOfFameScene(Dialogs.Theme, Rules, Labels, _saveDirectory, palette: _menuPalette),
                    _ => ShowMenu());
                break;
            default:
                Stack.QuitRequested = true;
                Finish();
                break;
        }
    }

    /// <summary>
    /// FUN_00034768: the header defaults (<see cref="NewGameSetup.Begin"/>), the picks of FUN_00033616, then the
    /// world built under the working window.
    /// </summary>
    private void StartNewGame(bool america, WorldOptions world)
    {
        var stack = Stack!;
        var dialogs = Dialogs!;
        var rules = Rules!;
        var setup = new NewGameSetup(_assets, rules, Random, _ticks);
        var g = new GameState();
        setup.Begin(g, america);

        // FUN_00035c60: DIFFICULTY (choice 1..5; 0 = cancelled → menu).
        dialogs.Show(stack, "DIFFICULTY", d =>
        {
            if (d.Choice < 1) { ShowMenu(); return; }
            var difficulty = (Difficulty)Math.Min(d.Choice - 1, 4);
            // FUN_00035ca0: PICKNATION.
            dialogs.Show(stack, "PICKNATION", p =>
            {
                if (p.Choice < 1) { ShowMenu(); return; }
                int nation = p.Choice - 1;
                if (nation > 3) nation = 0;
                // FUN_0001d172: LEADERNAME, default the nation's leader (0x7a4ea + n*0x34).
                dialogs.TextInput(stack, "LEADERNAME", g.Players[nation].LeaderName, NewGameOptions.MaxLeaderName, l =>
                {
                    if (l.Cancelled) { ShowMenu(); return; }
                    string name = l.Text ?? g.Players[nation].LeaderName;
                    NewGameSetup.ApplyPicks(g, difficulty, (Nation)nation, name);
                    dialogs.Show(stack, $"NATION{nation}A", _ =>
                        dialogs.Show(stack, $"NATION{nation}B", _ => Build(setup, g, america, world)));
                });
            });
        });
    }

    private void Build(NewGameSetup setup, GameState g, bool america, WorldOptions world)
    {
        var working = new WorkingScene(Dialogs!.Theme, america, report =>
        {
            setup.Progress += report;
            setup.Populate(g, world);
        }, _inlineWork);
        Working = working;
        Stack!.Show(working, w =>
        {
            Working = null;
            if (w.Error != null) throw new InvalidOperationException("New game creation failed.", w.Error);
            Start(g);
        });
    }

    private void Start(GameState g)
    {
        Finish();
        OnStartGame?.Invoke(g);
    }
}
