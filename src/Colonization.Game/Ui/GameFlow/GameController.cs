using System.Reflection;
using Colonization.Game.Engine;
using Colonization.Game.Logic.Ai;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Turn;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Logic;
using Colonization.Game.Ui.Screens.ColonyView;
using Colonization.Game.Ui.Screens.Europe;
using Colonization.Game.Ui.Screens.Map;
using Colonization.Game.Ui.Screens.Woodcuts;

namespace Colonization.Game.Ui.GameFlow;

/// <summary>
/// Runs a game: the <see cref="GameSession"/> on a <see cref="LogicFiber"/> behind the <see cref="MapScene"/>.
/// Every player command becomes a logic job; while it runs, the logic's questions (<see cref="PopupDecisions"/>)
/// suspend it and are shown as the original popups, and the messages it posts are presented in order
/// (popups, woodcuts, music, screens). The host loop is never blocked: the job continues from the popup's
/// callback. The colony and Europe screens, reports, Colonizopedia, options, save/load and trade routes are
/// opened from the map's menu commands.
/// </summary>
public sealed partial class GameController : IMapViewActions, IMapViewSession, IDisposable
{
    private readonly SceneStack _stack;
    private readonly GameAssets _assets;
    private readonly GameRules _rules;
    private readonly GameLabels _labels;
    private readonly Dialogs _dialogs;
    private readonly GameRandom _random;
    private readonly string _saveDirectory;
    private readonly LogicFiber _fiber = new();
    private readonly PopupDecisions _decisions;
    private HashSet<int> _docked = [];
    private bool _presenting;
    private bool _disposed;
    private bool _gameOverShown;

    public GameController(SceneStack stack, GameAssets assets, GameState state, GameRules rules, GameLabels labels,
        Dialogs dialogs, GameRandom random, string saveDirectory, bool resumed = false, AiState? aiState = null)
    {
        _stack = stack;
        _assets = assets;
        _rules = rules;
        _labels = labels;
        _dialogs = dialogs;
        _random = random;
        _saveDirectory = saveDirectory;
        _decisions = new PopupDecisions(_fiber);
        Session = new GameSession(state, rules, random, new GameSessionOptions
        {
            Decisions = _decisions,
            Computer = new AiComputerPlayer(),
            Combat = Discover<ICombat>(typeof(NoCombat)),
            Ticks = () => stack.Clock.Ticks,
            Resumed = resumed,
            SaveDirectory = saveDirectory,
            ColonyNames = ColonyNames.Load(assets),
            Labels = labels,
            AiState = aiState,
        });
        Audio = new GameAudio(stack.Audio, state.Header);
        _stack.Ticked += OnTicked;
        Map = new MapScene(state, rules, labels, dialogs.Theme, dialogs, assets, this);
    }

    public GameSession Session { get; }
    public GameState State => Session.State;
    public GameAudio Audio { get; }
    public MapScene Map { get; }

    /// <summary>Called when the player leaves the game (retire, or a loaded game replaces it).</summary>
    public Action? Exited { get; set; }

    /// <summary>Called with a loaded game that replaces this one.</summary>
    public Action<GameState>? Loaded { get; set; }

    /// <summary>The human player the map shows (the viewing nation).</summary>
    public int Player => State.Header.HumanNation;

    private GameHeader H => State.Header;

    /// <summary>Pushes the map and runs the game to the first human decision.</summary>
    public void Start()
    {
        _stack.Push(Map);
        RunJob(() => Session.Run());
    }

    /// <summary>
    /// The implementations written by the combat and AI modules (non-abstract classes of this assembly other than
    /// the placeholder), created through a static <c>Instance</c>, a constructor taking no argument.
    /// </summary>
    private static T Discover<T>(Type fallback) where T : class
    {
        foreach (var t in typeof(T).Assembly.GetTypes())
        {
            if (t.IsAbstract || t.IsInterface || t == fallback || !typeof(T).IsAssignableFrom(t)) continue;
            if (t.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is T inst) return inst;
            if (t.GetConstructor(Type.EmptyTypes) != null) return (T)Activator.CreateInstance(t)!;
        }
        var f = fallback.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as T;
        return f ?? (T)Activator.CreateInstance(fallback)!;
    }

    private void OnTicked() => Audio.Tick(_stack.Clock.Ticks);

    // ---- logic jobs ------------------------------------------------------------------------------------------

    /// <summary>True while a job runs or its messages are being shown (the map takes no commands meanwhile).</summary>
    public bool Busy => _fiber.Busy || _presenting;

    /// <summary>Runs <paramref name="job"/> on the logic fiber and presents what it does; ignored while busy.</summary>
    public void RunJob(Action job)
    {
        if (_disposed || Busy) return;
        _docked = ShipsAtDocks();
        _presenting = true;
        _fiber.Start(job);
        Pump();
    }

    /// <summary>
    /// Shows the drained messages, then the pending request: a question resumes the job with the answer, a shown
    /// message (<see cref="ShowRequest"/>) resumes it once presented. Loops instead of recursing while the messages
    /// are presented synchronously, so a long turn of modal messages does not grow the stack.
    /// </summary>
    private void Pump()
    {
        while (!_disposed)
        {
            bool sync = true, finished = false;
            Present(Session.DrainEvents(), () =>
            {
                finished = true;
                if (!sync) Continue();
            });
            sync = false;
            if (!finished || !Step()) return;
        }

        void Continue()
        {
            if (Step()) Pump();
        }
    }

    /// <summary>Handles the request the job waits on; true when the job was resumed and its messages need pumping.</summary>
    private bool Step()
    {
        if (_disposed) return false;
        switch (_fiber.Pending)
        {
            case AskRequest a:
                Ask(a.Message, answer =>
                {
                    if (_disposed) return;
                    _fiber.Resume(answer);
                    Pump();
                });
                return false;
            case EnterRequest e:
                Enter(e.Message, e.Proposed, text =>
                {
                    if (_disposed) return;
                    _fiber.Resume(text);
                    Pump();
                });
                return false;
            case ShowRequest:
                _fiber.Resume(null);
                return true;
            default:
                JobDone();
                return false;
        }
    }

    private void JobDone()
    {
        if (Session.Phase == TurnPhase.GameOver && !_gameOverShown)
        {
            _gameOverShown = true;
            _presenting = false;
            GameOver();
            return;
        }
        int arrived = ShipsAtDocks().FirstOrDefault(s => !_docked.Contains(s), -1);
        if (arrived >= 0 && Session.CurrentHumanNation >= 0)
        {
            // 0x38d82: a ship reaching the docks opens the Europe screen (with "Cargo from the New World" first
            // when it carries goods).
            var u = State.Units[arrived];
            void Open() => OpenEurope(arrived, () => _presenting = false);
            if (u.HoldCount > 0)
                WoodcutEvents.Trigger(_stack, _assets, _dialogs.Theme, H, WoodcutKind.CargoFromTheNewWorld, Audio.Music, Open);
            else Open();
            return;
        }
        _presenting = false;
    }

    private HashSet<int> ShipsAtDocks()
    {
        var set = new HashSet<int>();
        int n = Session.CurrentHumanNation;
        if (n < 0) return set;
        int dock = EuropeTiles.Docks + n;
        for (int i = 0; i < State.Units.Count; i++)
        {
            var u = State.Units[i];
            if (u.X == dock && u.Y == dock && EuropeTiles.IsShip(u.Type)) set.Add(i);
        }
        return set;
    }

    // ---- screens ---------------------------------------------------------------------------------------------

    /// <summary>The colony screen; afterwards the logic re-checks the active unit.</summary>
    public void OpenColonyScreen(int colony, Action? closed = null, bool readOnly = false, int panel = -1)
    {
        if (colony < 0 || colony >= State.Colonies.Count) { closed?.Invoke(); return; }
        var scene = new ColonyScene(State, colony, _assets, _rules, _labels, _dialogs, _random, Session.Map,
            abandon: c =>
            {
                Session.Founding.Remove(c);
                return true;
            }) { ReadOnly = readOnly };
        if (readOnly) scene.View.Mode = 1;   // 0x78389 = 1: the units panel
        else if (panel >= 0) scene.View.Mode = panel;
        _stack.Show(scene, _ => AfterScreen(closed));
        // hunk95 (end of the colony screen set-up): on the build panel with the "choose production" flag 0x80
        // (set when the item was already built or cannot be built) the production menu opens (FUN_000675f4).
        if (scene.View.Mode == 2 && (State.Colonies[colony].Flags & 0x80) != 0) scene.ChangeProduction();
    }

    /// <summary>The Europe screen of the human nation (<paramref name="arriving"/> = the ship that just docked).</summary>
    public void OpenEurope(int arriving = -1, Action? closed = null)
    {
        int n = Session.CurrentHumanNation >= 0 ? Session.CurrentHumanNation : Player;
        var scene = new EuropeScene(State, n, _assets, _rules, _labels, _dialogs, _random, arriving);
        _stack.Show(scene, _ => AfterScreen(closed));
    }

    private void AfterScreen(Action? closed)
    {
        closed?.Invoke();
        if (!Busy) RunJob(() => Session.Run());
    }

    // ---- IMapViewSession -------------------------------------------------------------------------------------

    public int ActiveUnit => Session.CurrentHumanNation >= 0 ? H.ActiveUnit : -1;
    public bool ViewMode => H.Word46C != 0;
    public bool EndOfTurn => Session.Turn.Human.Active && Session.Turn.Human.EndOfTurn;

    public void SetViewMode(bool view)
    {
        if (Busy) return;
        H.Word46C = (short)(view ? 1 : 0);
        if (!view) RunJob(() => Session.Run());
    }

    public void SelectUnit(int unit) => RunJob(() => Session.Activate(unit));

    // ---- IMapViewActions -------------------------------------------------------------------------------------

    public event Action<MapMessage>? Message;

    public MoveResult MoveUnit(int unit, int dx, int dy)
    {
        if (Busy || unit != H.ActiveUnit) return MoveResult.Refused;
        RunJob(() => Session.Move(dx, dy));
        return MoveResult.Moved;
    }

    public void GoTo(int unit, int x, int y)
    {
        if (unit != H.ActiveUnit) return;
        RunJob(() => Session.GoToTile(x, y));
    }

    public void GoToEurope(int unit)
    {
        if (unit != H.ActiveUnit) return;
        RunJob(() =>
        {
            var u = State.Units[unit];
            if (Session.Map.EffectiveType(u.X, u.Y) == 0x1A) Session.SailToEurope();
            else if (Session.Transit.FindNearestHighSeas(unit, out int x, out int y)) Session.GoToTile(x, y);
            else Session.Run();
        });
    }

    public int NextUnit(int player, int current) => ActiveUnit;

    public void FinishUnit(int unit)
    {
        if (unit == H.ActiveUnit) RunJob(() => Session.Skip());
    }

    public void EndTurn(int player) => RunJob(() => Session.EndTurn());

    public Scene? OpenColony(int colony)
    {
        if (!Busy) OpenColonyScreen(colony);
        return null;
    }

    private void Post(MapMessage m) => Message?.Invoke(m);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stack.Ticked -= OnTicked;
        _fiber.Dispose();
    }
}
