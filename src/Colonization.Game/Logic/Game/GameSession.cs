using Colonization.Game.Logic.Ai;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Combat;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Logic.Politics;
using Colonization.Game.Logic.Turn;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using EuropeStacks = Colonization.Game.Logic.Europe.UnitStacks;
using MapStacks = Colonization.Game.Logic.Units.UnitStacks;

namespace Colonization.Game.Logic.Game;

/// <summary>Construction options of a <see cref="GameSession"/>.</summary>
public sealed class GameSessionOptions
{
    /// <summary>Answers to questions raised during the turn (default: first option, proposed names).</summary>
    public IGameDecisions? Decisions { get; init; }
    /// <summary>The computer players (default: the ported AI, <see cref="AiComputerPlayer"/>).</summary>
    public IComputerPlayer? Computer { get; init; }
    /// <summary>The combat module (default: the ported combat, <see cref="GameCombat"/>; <see cref="NoCombat"/> disables attacks).</summary>
    public ICombat? Combat { get; init; }
    /// <summary>Clock for the reseeds the original takes from the timer (default: Environment.TickCount64).</summary>
    public Func<long>? Ticks { get; init; }
    /// <summary>The game was loaded from a save: the interrupted nation continues without repeating its upkeep.</summary>
    public bool Resumed { get; init; }
    /// <summary>Directory for the autosaves (slots 8, 9 and 10); null keeps them in memory only.</summary>
    public string? SaveDirectory { get; init; }
    /// <summary>Colony.txt names (null: colonies are founded unnamed unless a name is entered).</summary>
    public ColonyNames? ColonyNames { get; init; }
    /// <summary>Labels of the politics texts (optional).</summary>
    public GameLabels? Labels { get; init; }
    /// <summary>The computer players' planning state (not saved by the original; restored from <see cref="GameState.Extension"/> when null).</summary>
    public AiState? AiState { get; init; }
}

/// <summary>
/// The headless game: owns the state, rules and random generator, builds every logic module once and wires their
/// hooks together (<see cref="SessionServices"/>), runs the turn loop (<see cref="TurnSequencer"/>) and exposes the
/// player's commands. Popups, sounds and screen changes are queued as <see cref="GameMessage"/>s that the UI drains
/// with <see cref="DrainEvents"/>; questions are answered synchronously by <see cref="IGameDecisions"/>.
/// </summary>
public sealed class GameSession
{
    private readonly List<GameMessage> _events = [];
    private TurnPhase _phase;

    public GameSession(GameState state, GameRules rules, GameRandom random, GameSessionOptions? options = null)
    {
        options ??= new GameSessionOptions();
        State = state;
        Rules = rules;
        Random = random;
        Decisions = options.Decisions ?? new AutoDecisions();
        Computer = options.Computer ?? new AiComputerPlayer();
        Combat = options.Combat ?? GameCombat.Instance;
        Ticks = options.Ticks ?? (() => Environment.TickCount64);
        SaveDirectory = options.SaveDirectory;
        ColonyNames = options.ColonyNames;
        Map = WorldMap.FromGame(state);

        Services = new SessionServices(this);
        Politics = new PoliticsContext(state, rules, random, Services, Services, options.Labels, Map)
        {
            HallOfFameDirectory = options.SaveDirectory,
        };

        Units = new UnitContext(state, Map, rules, random);
        MapStacks = new MapStacks(Units);
        Path = new PathFinder(Units);
        Sight = new UnitSight(Units, MapStacks, Services);
        Mover = new UnitMover(Units, MapStacks, Sight, Services);
        GoTo = new GoTo(Units, MapStacks, Path, Mover, Services);
        Pioneer = new PioneerWork(Units, MapStacks, Services);
        Commands = new UnitCommands(Units, MapStacks, Mover, GoTo, Pioneer, Services);

        Colonies = new ColonyContext(state, rules, random, Map, new SessionColonyHooks(this));
        ColonyTurn = new ColonyTurn(Colonies);
        Founding = new ColonyFounding(Colonies);
        LandClaims = new ColonyLandClaims(state, Map, Colonies, Natives, MapStacks);

        Docks = new EuropeDocks(Market, EuropeStacks, random);
        Transit = new EuropeTransit(state, rules, EuropeStacks, random);
        TradeRoutes = new TradeRouteRunner(Market, Transit, EuropeStacks);

        King = new KingLogic(Politics);
        Independence = new IndependenceLogic(Politics);
        Congress = new CongressLogic(Politics);
        Calendar = new CalendarLogic(Politics);
        EndGame = new EndGameLogic(Politics);

        Ai = new AiContext(state, rules, random, Services, Map, options.AiState, Ticks, ColonyNames);
        Ai.Combat = new CombatOdds(this);
        // The module messages reach the UI when they are raised, as the original shows them.
        Colonies.Raised = DrainColonyEvents;
        Ai.Colonies.Raised = DrainColonyEvents;
        Natives.Posted = DrainModuleEvents;
        Ai.Natives.Posted = DrainModuleEvents;

        // A loaded game: FUN_00032b02 reseeds from the timer (FUN_00040402) after reading the file; a save written
        // by the port carries the session's RAM state instead, so that it continues exactly where it was saved.
        if (state.Extension != null && options.AiState == null) SessionRuntime.Restore(this, state.Extension);
        else if (options.Resumed) random.Randomize(Ticks());

        state.Header.Words49E[0] = 1;
        Turn = new TurnSequencer(this, options.Resumed);
        Diplomacy = new EuropeanDiplomacy(this);
    }

    public GameState State { get; }
    public GameRules Rules { get; }
    public GameRandom Random { get; }
    public WorldMap Map { get; }
    public IGameDecisions Decisions { get; set; }
    public IComputerPlayer Computer { get; set; }
    public ICombat Combat { get; set; }
    public Func<long> Ticks { get; }
    public string? SaveDirectory { get; set; }
    public ColonyNames? ColonyNames { get; }

    /// <summary>All cross-module hooks (unit services, politics UI/host, native contact and trade questions).</summary>
    public SessionServices Services { get; }
    public PoliticsContext Politics { get; }
    public NativeContext Natives => Politics.Natives;
    public EuropeMarket Market => Politics.Market;
    public EuropeStacks EuropeStacks => Politics.Stacks;
    public UnitContext Units { get; }
    public MapStacks MapStacks { get; }
    public PathFinder Path { get; }
    public UnitSight Sight { get; }
    public UnitMover Mover { get; }
    public GoTo GoTo { get; }
    public PioneerWork Pioneer { get; }
    public UnitCommands Commands { get; }
    public ColonyContext Colonies { get; }
    public ColonyTurn ColonyTurn { get; }
    public ColonyFounding Founding { get; }
    public ColonyLandClaims LandClaims { get; }
    public EuropeDocks Docks { get; }
    public EuropeTransit Transit { get; }
    public TradeRouteRunner TradeRoutes { get; }
    public KingLogic King { get; }
    public IndependenceLogic Independence { get; }
    public CongressLogic Congress { get; }
    public CalendarLogic Calendar { get; }
    public EndGameLogic EndGame { get; }
    public AiContext Ai { get; }
    public TurnSequencer Turn { get; }
    /// <summary>European meetings and treaties (FUN_00062c54, FUN_00062a6e).</summary>
    public EuropeanDiplomacy Diplomacy { get; }

    public GameHeader Header => State.Header;

    /// <summary>What the game waits for after the last <see cref="Run"/> or command.</summary>
    public TurnPhase Phase => _phase;

    /// <summary>The active unit (0x7A46E), -1 for none.</summary>
    public int ActiveUnit => Header.ActiveUnit;

    /// <summary>The human nation whose turn it is, or -1 outside a human turn.</summary>
    public int CurrentHumanNation => Turn.Human.Active ? Header.CurrentPlayer : -1;

    /// <summary>Messages queued since the last drain.</summary>
    public IReadOnlyList<GameMessage> PendingEvents => _events;

    /// <summary>Runs the game until the human must act (or the game ends).</summary>
    public TurnPhase Run() => _phase = Turn.Run();

    // ------------------------------------------------------------------------------------------- events

    /// <summary>
    /// Queues a message for the UI. A modal one is shown at once (<see cref="IGameDecisions.Show"/>): like the
    /// original, the logic waits until the player has acknowledged it.
    /// </summary>
    public void Post(GameMessage message)
    {
        _events.Add(message);
        if (message.IsModal) Decisions.Show(message);
    }

    /// <summary>Queues a question and answers it through <see cref="Decisions"/>; returns the 1-based answer.</summary>
    public int Ask(GameMessage message)
    {
        message.Answer = Decisions.Ask(message);
        _events.Add(message);
        return message.Answer;
    }

    /// <summary>Returns and clears the queued messages.</summary>
    public IReadOnlyList<GameMessage> DrainEvents()
    {
        var list = _events.ToList();
        _events.Clear();
        return list;
    }

    /// <summary>Moves the native and colony module messages into the queue, in the order they were raised.</summary>
    public void DrainModuleEvents()
    {
        DrainNatives(Natives);
        DrainNatives(Ai.Natives);
        DrainColonyEvents();
    }

    private void DrainNatives(NativeContext ctx)
    {
        if (ctx.Messages.Count == 0) return;
        var list = ctx.Messages.ToList();
        ctx.Messages.Clear();
        foreach (var m in list)
        {
            if (m.Nation >= 0 && (m.Nation >= GameState.PlayerCount || !Politics.IsHuman(m.Nation))) continue;
            var g = new GameMessage(GameMessageKind.Native, m.Key, m.Nation)
            {
                Payload = m, Colony = m.Key == "INDIANSURPRISE" ? m.Value : -1,
            }.N(0, m.Value);
            int tn = m.Tribe >= 0 ? m.Tribe + 4 : -1;
            switch (m.Key)
            {
                case "SCREWED":          // hunk45 0x2C2B4: FUN_0003da50(tribe + 4)
                    g.S(0, Politics.NationAdjective(tn));
                    break;
                case "INDIANBURN":       // hunk90_start: FUN_0003d9ee(tribe + 4), FUN_0003da50(nation)
                    g.S(0, Politics.NationPlural(tn)).S(1, Politics.NationAdjective(m.Nation));
                    break;
                case "INDIANGRUDGE":     // FUN_00057ae8 0x57BA0: FUN_0003da50 / FUN_0003d9ee of the tribe
                    g.S(0, Politics.NationAdjective(tn)).S(1, Politics.NationPlural(tn));
                    break;
                case "INDIANSURPRISE":   // FUN_00056310 0x575AE: tribe plural, nearest colony name, tribe adjective
                    g.S(0, Politics.NationPlural(tn))
                        .S(1, m.Value >= 0 && m.Value < State.Colonies.Count ? State.Colonies[m.Value].Name : "")
                        .S(2, Politics.NationAdjective(tn));
                    break;
            }
            Post(g);
        }
    }

    /// <summary>Moves the colony events (human colonies only, as the original shows them) into the queue.</summary>
    public void DrainColonyEvents()
    {
        DrainColonies(Colonies);
        DrainColonies(Ai.Colonies);
    }

    private void DrainColonies(ColonyContext ctx)
    {
        if (ctx.Events.Count == 0) return;
        var list = ctx.Events.ToList();
        ctx.Events.Clear();
        foreach (var e in list)
        {
            int owner = e.Owner;
            if (owner >= 0 && (owner >= GameState.PlayerCount || !Politics.IsHuman(owner))) continue;
            string? key = ColonyNoticeKey(e);
            bool known = e.Colony >= 0 && e.Colony < State.Colonies.Count;
            var m = new GameMessage(GameMessageKind.Colony, key, owner)
            {
                X = known ? State.Colonies[e.Colony].X : -1, Y = known ? State.Colonies[e.Colony].Y : -1,
                Colony = e.Kind == ColonyEventKind.ColonyStarvedOut ? -1 : e.Colony, Unit = e.Colonist, Payload = e,
            };
            if (e.Name != null) m.S(0, e.Name);
            if (e.Goods is { } g) m.S(1, Rules.Cargo[(int)g].Name);
            int value = e.Value;
            switch (e.Kind)
            {
                case ColonyEventKind.BuildCompleted:     // FUN_0005f1b8 0x5F3D6: %STRING1 = FUN_0005057a(code)
                case ColonyEventKind.AlreadyBuilt:       // 0x60870: FUN_0005057a
                    m.S(1, BuildName(e.Value));
                    break;
                case ColonyEventKind.NeedTools:          // 0x608B0: %STRING1 build, NUMBER0 needed, NUMBER1 available
                    if (e.Colony >= 0 && e.Colony < State.Colonies.Count) m.S(1, BuildName((sbyte)State.Colonies[e.Colony].Production));
                    m.N(1, e.Extra);
                    break;
                case ColonyEventKind.WagonTrainLimit when owner >= 0:   // 0x5F2B0: %NUMBER0 = colonies (0x806A8)
                    value = State.Reports.ColoniesPerNation[owner];
                    break;
                case ColonyEventKind.SolBonusGained or ColonyEventKind.SolBonusLost when owner >= 0:
                    m.S(1, Politics.NationCountry(owner));                   // 0x5FCE0: FUN_0003d980(owner)
                    break;
                case ColonyEventKind.ToryPenalty:        // 0x6007C: %NUMBER0 = 10 - difficulty
                    value = 10 - (int)Header.Difficulty;
                    break;
                case ColonyEventKind.ColonistTaught or ColonyEventKind.ColonistTrained:
                    m.S(1, e.Value >= 0 && e.Value < Rules.Jobs.Count ? Rules.Jobs[e.Value].Name : "");
                    break;
                case ColonyEventKind.StockThreshold:     // 0x60CB2: %NUMBER0 = capacity
                    value = e.Extra;
                    break;
            }
            m.N(0, value);
            if (key != null && key != "VANISH" && e.Colony == _colonyTurn && e.Colony >= 0 && e.Colony < State.Colonies.Count)
                ColonyNotice(m);
            else Post(m);
            if (key != null && e.Kind == ColonyEventKind.StockThreshold && known) CargoTutorial(e);
        }
    }

    /// <summary>
    /// FUN_0005f834 0x60D48..0x60DEC: after a human colony's CARGOREADY notice, tutorial games (game flag 0x80) show
    /// TUTORIAL6 once (option bit 0x200) for a coastal colony (+0x1C bit 0x40): %NUMBER0 = stock, %STRING0 = goods,
    /// %STRING1 = colony, %STRING2 = home port (0x80574[owner]).
    /// </summary>
    private void CargoTutorial(ColonyEvent e)
    {
        var c = State.Colonies[e.Colony];
        int owner = (int)c.Owner;
        if (owner >= GameState.PlayerCount || !Politics.IsHuman(owner) || (Header.GameFlags & 0x80) == 0 ||
            (Header.OptionFlags & 0x200) != 0 || (c.Flags & 0x40) == 0 || e.Goods is not { } g) return;
        Post(new GameMessage(GameMessageKind.Info, "TUTORIAL6", owner) { Colony = e.Colony, Payload = new global::Colonization.Game.Logic.Units.TutorialPicture(0) }
            .N(0, e.Value).S(0, Rules.Cargo[(int)g].Name).S(1, c.Name).S(2, Rules.Nations[owner].HomePort));
        Header.OptionFlags |= 0x200;
    }

    private string BuildName(int code) => ColonyBuild.Decode(code, out int item) switch
    {
        BuildKind.Building => Rules.Buildings[item].Name,
        BuildKind.Unit => Rules.Units[item].Name,
        _ => "",
    };

    /// <summary>The colony whose turn runs (FUN_0005f834), -1 outside it.</summary>
    private int _colonyTurn = -1;
    /// <summary>0x82606: "Zoom to colony." was chosen during this colony's turn.</summary>
    private bool _zoomToColony;

    /// <summary>
    /// hunk93_start: a notice of a colony's turn is shown over the colony (FUN_000361ea centres the map on it).
    /// Until the player zooms, the notice offers "Continue turn." / "Zoom to colony." (Labels Misc[34]/[35]);
    /// zooming suppresses the choices for the rest of the colony's turn, whose end opens the colony screen.
    /// </summary>
    private void ColonyNotice(GameMessage m)
    {
        if (_zoomToColony)
        {
            Post(m);
            return;
        }
        m.ZoomChoice = true;
        if (Ask(m) != 2) return;
        _zoomToColony = true;
        // hunk93_start: param 2 (BUILT, NOMORE*, ALREADYHAVE, NEEDTOOLS) selects the build panel (0x78389 = 2).
        if (m.Key is "BUILT" or "NOMOREWAREHOUSE" or "NOMOREWAGONS" or "ALREADYHAVE" or "NEEDTOOLS" or "NEEDTOOLS0")
            _zoomPanel = 2;
    }

    /// <summary>The colony screen panel (0x78389) chosen by the notice that zoomed, -1 for the default.</summary>
    private int _zoomPanel = -1;

    /// <summary>The colony-screen message of "Zoom to colony." (Payload = <see cref="ZoomToColony"/>, Numbers[0] = panel).</summary>
    public const string ZoomToColony = "ZoomToColony";

    /// <summary>FUN_0005f834 entry: the colony's turn starts (0x82606 = 0).</summary>
    internal void BeginColonyTurn(int colony)
    {
        _colonyTurn = colony;
        _zoomToColony = false;
        _zoomPanel = -1;
    }

    /// <summary>FUN_0005f834 end (0x60E2C): after "Zoom to colony." the colony screen opens (FUN_0006c44a).</summary>
    internal void EndColonyTurn()
    {
        int colony = _colonyTurn;
        bool zoom = _zoomToColony;
        _colonyTurn = -1;
        _zoomToColony = false;
        if (zoom && colony >= 0 && colony < State.Colonies.Count)
            Post(new GameMessage(GameMessageKind.Screen, null, (int)State.Colonies[colony].Owner)
            {
                Colony = colony, Screen = GameScreen.Colony, Payload = ZoomToColony,
            }.N(0, _zoomPanel));
    }

    /// <summary>
    /// GameENG.txt key of a colony event as FUN_0005f834 shows it, honouring the Colony Report Options (0x7A460),
    /// or null when the original shows nothing.
    /// </summary>
    public string? ColonyNoticeKey(ColonyEvent e)
    {
        int options = Header.Flags460;
        bool autumn = State.Header.Season != 0;
        bool sons = (options & 0x100) == 0, rebels = (options & 0x200) == 0, trained = (options & 0x80) == 0;
        int level = e.Colony >= 0 && e.Colony < State.Colonies.Count ? State.Colonies[e.Colony].Bytes95[0] : 0;
        return e.Kind switch
        {
            // FUN_0005f834 0x60440..: no death → FOOD1/FOOD2, the last colonist → VANISH, else STARVE1/STARVE2;
            // the 2 variants are the autumn ones (0x7A468 != 0).
            ColonyEventKind.Famine => autumn ? "FOOD2" : "FOOD1",
            ColonyEventKind.ColonistStarved => autumn ? "STARVE2" : "STARVE1",
            ColonyEventKind.ColonyStarvedOut => "VANISH",
            // 0x5FD3A..: REBELMAJORITY/REBELUNANIMOUS/TORYMINORITY/TORYMAJORITY (option 0x200), SONSUP/SONSDOWN (0x100).
            ColonyEventKind.SolBonusGained when rebels => e.Extra == 2 ? "REBELUNANIMOUS" : "REBELMAJORITY",
            ColonyEventKind.SolBonusLost when rebels => e.Extra == 2 ? "TORYMINORITY" : "TORYMAJORITY",
            ColonyEventKind.SolChanged when sons => e.Extra < 0 ? "SONSDOWN" : "SONSUP",
            ColonyEventKind.ToryPenalty when (options & 8) == 0 => "INEFFICIENT",
            ColonyEventKind.ToryPenaltyLifted when (options & 8) == 0 => "EFFICIENT",
            // 0x600F0..: TRAINFAIL always, the lessons with option 0x80.
            ColonyEventKind.NoStudents => "TRAINFAIL",
            ColonyEventKind.ColonistTaught when trained => e.Extra switch
            {
                (int)Job.Criminal => "TRAINCRIMINAL",
                (int)Job.IndenturedServant => "TRAININDENTURED",
                _ => "TRAINPROFESSION",
            },
            ColonyEventKind.ColonistTrained when trained => "TRAINPROFESSION",
            ColonyEventKind.FoodWarning when (options & 0x40) == 0 => "FOODLOW",
            // 0x6047A..: raw-material shortages (option 0x20).
            ColonyEventKind.InputShortage when (options & 0x20) == 0 => e.Goods switch
            {
                Goods.Lumber => "LUMBER", Goods.Cotton => "COTTON", Goods.Tobacco => "TOBACCO",
                Goods.Sugar => "CANESUGAR", Goods.Furs => "FURS", Goods.Ore => "ORE", Goods.Tools => "TOOLS",
                _ => null,
            },
            ColonyEventKind.AlreadyBuilt => "ALREADYHAVE",
            // 0x608B0: option 0x10; NEEDTOOLS0 when no tools at all.
            ColonyEventKind.NeedTools when (options & 0x10) == 0 => e.Extra == 0 ? "NEEDTOOLS0" : "NEEDTOOLS",
            // 0x60BC6: SPOIL1 (one goods) / SPOIL2 (several), +2 when the warehouse cannot grow (level ≥ 2).
            ColonyEventKind.GoodsSpoiled => $"SPOIL{(e.Extra > 1 ? 2 : 1) + (level >= 2 ? 2 : 0)}",
            // 0x60C50: option 4; CARGOREADY1/2 when the stock reached the capacity (2: largest warehouse).
            ColonyEventKind.StockThreshold when (options & 4) == 0 =>
                e.Value != e.Extra ? "CARGOREADY0" : level >= 2 ? "CARGOREADY2" : "CARGOREADY1",
            _ => ColonyEventKey(e.Kind),
        };
    }

    /// <summary>GameENG.txt key of a colony event shown regardless of the report options.</summary>
    public static string? ColonyEventKey(ColonyEventKind kind) => kind switch
    {
        ColonyEventKind.NewColonist => "NEWCOLONIST",
        ColonyEventKind.TooManyColonies => "TOOMANYCOLONIES",
        ColonyEventKind.ResourceDepleted => "DEPLETION",
        ColonyEventKind.WarehouseAtMaximum => "NOMOREWAREHOUSE",
        ColonyEventKind.WagonTrainLimit => "NOMOREWAGONS",
        ColonyEventKind.BuildCompleted => "BUILT",
        _ => null,
    };

    // ------------------------------------------------------------------------------------------- saving

    /// <summary>
    /// Autosave (FUN_00038e1e 0x38F8A/0x38FB4): the game is written to <paramref name="slot"/> (8: every ten years,
    /// 9: every turn, 10: before the final scoring) when a save directory is set; an Autosave message is posted.
    /// </summary>
    public void Autosave(int slot)
    {
        byte[] data = Save();
        if (SaveDirectory != null)
        {
            Directory.CreateDirectory(SaveDirectory);
            File.WriteAllBytes(SaveSlots.HostPath(SaveDirectory, slot), data);
        }
        Post(new GameMessage(GameMessageKind.Autosave, null, Header.HumanNation) { Slot = slot });
    }

    /// <summary>The current game as .sav bytes.</summary>
    public byte[] Save()
    {
        State.Extension = SessionRuntime.Capture(this);
        return SaveGame.Write(State);
    }

    /// <summary>Writes the game to a save slot of <see cref="SaveDirectory"/> (or to <paramref name="path"/>).</summary>
    public void Save(int slot, string? path = null)
    {
        path ??= SaveSlots.HostPath(SaveDirectory ?? throw new InvalidOperationException("No save directory."), slot);
        File.WriteAllBytes(path, Save());
    }

    // ------------------------------------------------------------------------------------------- commands

    private bool HumanTurn => _phase != TurnPhase.GameOver && Turn.Human.Active;

    private bool UnitCommand(out int unit)
    {
        unit = Header.ActiveUnit;
        return HumanTurn && unit >= 0 && unit < State.Units.Count;
    }

    private TurnPhase Continue()
    {
        DrainModuleEvents();
        Turn.Human.PlayerActed();
        return Run();
    }

    /// <summary>Moves the active unit one tile (FUN_00036be0); returns the phase after the move.</summary>
    public TurnPhase Move(int dx, int dy)
    {
        if (!UnitCommand(out _)) return _phase;
        Mover.HumanMove(dx, dy);
        return Continue();
    }

    /// <summary>Moves the active unit in direction 0..7 (N, NE, E, SE, S, SW, W, NW).</summary>
    public TurnPhase Move(Direction direction)
    {
        var (dx, dy) = direction switch
        {
            Direction.N => (0, -1), Direction.NE => (1, -1), Direction.E => (1, 0), Direction.SE => (1, 1),
            Direction.S => (0, 1), Direction.SW => (-1, 1), Direction.W => (-1, 0), _ => (-1, -1),
        };
        return Move(dx, dy);
    }

    /// <summary>A unit of the current player is clicked: it is woken and becomes the active unit.</summary>
    public TurnPhase Activate(int unit)
    {
        if (!HumanTurn || unit < 0 || unit >= State.Units.Count) return _phase;
        var u = State.Units[unit];
        if ((u.NationByte & 0x0F) != Header.CurrentPlayer) return _phase;
        if (u.Orders is UnitOrders.Sentry or UnitOrders.Fortified) Commands.Clear(unit);
        Turn.Human.Activate(unit);
        return Continue();
    }

    /// <summary>'S': sentry.</summary>
    public TurnPhase Sentry() => Order(u => Commands.Sentry(u));

    /// <summary>'F': fortify.</summary>
    public TurnPhase Fortify() => Order(u => Commands.Fortify(u));

    /// <summary>'P': plow or clear forest.</summary>
    public TurnPhase Plow() => Order(u => Commands.Plow(u));

    /// <summary>'R': build a road.</summary>
    public TurnPhase Road() => Order(u => Commands.Road(u));

    /// <summary>Go to a tile (standing order 3).</summary>
    public TurnPhase GoToTile(int x, int y) => Order(u => Commands.GoTo(u, x, y));

    /// <summary>Space: no more moves this turn.</summary>
    public TurnPhase Skip() => Order(u => Commands.Skip(u));

    /// <summary>'W': wait, the next unit becomes active.</summary>
    public TurnPhase Wait() => Order(u => Mover.Activate(Commands.Wait(u)));

    /// <summary>Disband the active unit (answer already confirmed by the UI).</summary>
    public TurnPhase Disband() => Order(u => Commands.Disband(u));

    /// <summary>Clears the active unit's orders.</summary>
    public TurnPhase ClearOrders() => Order(u => Commands.Clear(u));

    /// <summary>Sails the active ship to Europe (the SAILHOME answer "yes").</summary>
    public TurnPhase SailToEurope() => Order(u => Services.SailToEurope(u, true));

    private TurnPhase Order(Action<int> action)
    {
        if (!UnitCommand(out int unit)) return _phase;
        action(unit);
        return Continue();
    }

    /// <summary>
    /// 'B' (FUN_0001eb24): the active colonist builds a colony on its tile after the original's checks
    /// (NOCOLONIESEITHER, TOOMANYCOLONIES, SEACOLONY, TOONEAR, TOOMOUNTAIN, TOONEARBUILD, NOPORT and the
    /// tutorial TUTNOSPACES / TUTNOLUMBER questions, where answer 2 continues). Returns true if the colony was
    /// founded.
    /// </summary>
    public bool BuildColony()
    {
        if (!UnitCommand(out int unit)) return false;
        bool founded = TryBuildColony(unit);
        Continue();
        return founded;
    }

    private bool TryBuildColony(int unit)
    {
        var u = State.Units[unit];
        int n = u.NationByte & 0x0F;
        int x = u.X, y = u.Y;
        if ((Header.GameFlags & GameFlagBits.Declared) != 0)
        {
            Info("NOCOLONIESEITHER", n, unit);
            return false;
        }
        if (State.Colonies.Count >= 0x30 || State.Reports.ColoniesPerNation[n] >= 0x26)
        {
            Info("TOOMANYCOLONIES", n, unit);
            return false;
        }
        int existing = State.Colonies.FindIndex(c => c.X == x && c.Y == y);
        if (existing >= 0)
        {
            if ((int)State.Colonies[existing].Owner == n) JoinColony(existing, unit);
            return false;
        }
        if (Map.IsWater(x, y))
        {
            Info("SEACOLONY", n, unit);
            return false;
        }
        if (Natives.NearestColony(x, y, -1, -1, out int dist) >= 0 && dist == 1)
        {
            Info("TOONEAR", n, unit);
            return false;
        }
        if (Map.EffectiveType(x, y) == TerrainCodes.Mountains)
        {
            Info("TOOMOUNTAIN", n, unit);
            return false;
        }
        int spaces = 0;
        bool forest = false;
        for (int i = 0; i < 9; i++)
        {
            int tx = x + Directions.Dx8(i), ty = y + Directions.Dy8(i);
            foreach (int o in MapStacks.UnitsAt(tx, ty))
                if (State.Units[o].Orders == UnitOrders.BuildColony)
                {
                    Info("TOONEARBUILD", n, unit);
                    return false;
                }
            int t = Map.EffectiveType(tx, ty);
            if (t != 0x19 && t != 0x1A && t != 1 && t != 0x18 && Map.SettlementTribe(tx, ty) < 0) spaces++;
            if (Map.ResourceAt(tx, ty) != MapResource.None) spaces++;
            if (t > 7 && t < 0x18) forest = true;
        }
        bool port = TileQueries.TouchesWater(Map, x, y, out int wx, out int wy) && Map.Area(wx, wy) == 1;
        if (!port && Question("NOPORT", n, unit) != 2) return false;
        if ((int)Header.Difficulty < 2)
        {
            if (spaces < 4 && Question("TUTNOSPACES", n, unit) != 2) return false;
            if (!forest && Question("TUTNOLUMBER", n, unit) != 2) return false;
        }
        u.Orders = UnitOrders.BuildColony;
        bool ok = Services.FoundColony(unit);
        if (!ok && unit < State.Units.Count && State.Units[unit] == u) u.Orders = UnitOrders.None;
        return ok;
    }

    /// <summary>
    /// FUN_00060e66(colony, unit), 'B' on one of the player's colonies: the colony is selected (FUN_0004d13e), its
    /// land claims recomputed (FUN_0004f87c) and the unit joins it as colonist w = population + its index among the
    /// units on the colony square (FUN_0004dacc) with job 0 through FUN_000683a2: refused with FULL when the colony
    /// already has 32 colonists (FUN_0006513c code 4); otherwise FUN_0004e1b6 sets the job, and in tutorial games
    /// (game flag 0x80) TUTORIAL7 is shown once (option byte 0x7A462 bit 2) when a colony of three or more colonists
    /// still lacks a stockade (FUN_0004d4c6(0)). The UI refresh FUN_00050bd6 / FUN_00023704 has no headless effect.
    /// </summary>
    public bool JoinColony(int colony, int unit)
    {
        var c = State.Colonies[colony];
        LandClaims.Compute(colony);
        int k = Colonies.TileUnits(c).IndexOf(unit);
        if (k < 0) return false;
        int w = c.Population + k;
        if (ColonyJobs.Mode(c, w, 0) == 3 && c.Population > 31)
        {
            Post(new GameMessage(GameMessageKind.Info, "FULL", (int)c.Owner) { Colony = colony, Unit = unit }.S(0, c.Name));
            return false;
        }
        if (new ColonyJobs(Colonies).SetJob(c, w, 0) < 0) return false;
        if ((Header.GameFlags & 0x80) != 0 && (Header.OptionFlags & 0x400) == 0 && c.Population > 2 &&
            !c.HasBuilding(Building.Stockade))
        {
            Post(new GameMessage(GameMessageKind.Info, "TUTORIAL7", (int)c.Owner) { Colony = colony }.S(0, c.Name));
            Header.OptionFlags |= 0x400;
        }
        return true;
    }

    private void Info(string key, int n, int unit) =>
        Post(new GameMessage(GameMessageKind.Info, key, n) { Unit = unit });

    private int Question(string key, int n, int unit) =>
        Ask(new GameMessage(GameMessageKind.Question, key, n) { Unit = unit });

    /// <summary>End Turn: the human loop ends and the game runs to the next human decision.</summary>
    public TurnPhase EndTurn()
    {
        if (!HumanTurn) return _phase;
        Turn.Human.End();
        return Run();
    }
}

/// <summary>The eight move directions of the numeric keypad.</summary>
public enum Direction { N, NE, E, SE, S, SW, W, NW }
