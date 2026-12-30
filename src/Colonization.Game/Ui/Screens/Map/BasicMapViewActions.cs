using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using StackOps = Colonization.Game.Logic.Units.UnitStacks;

namespace Colonization.Game.Ui.Screens.Map;

/// <summary>
/// The main screen's game logic for the human player, built on Logic/Units (moves, go-to, pioneer work, sight),
/// Logic/Colonies (founding) and Logic/Europe (sailing to Europe, high-seas turn). Commands owned by screens or
/// subsystems that are not part of this class (colony, Europe, reports, Colonizopedia, save/load, options, trade
/// routes, combat, native villages, independence) are reported as <see cref="CommandState.Disabled"/>; override
/// <see cref="GetCommandState"/>/<see cref="Execute"/>/<see cref="OpenColony"/> or the virtual
/// <see cref="IUnitServices"/> members to wire them.
/// </summary>
public class BasicMapViewActions : IMapViewActions, IUnitServices
{
    private int _presetAnswer;
    private long _ticks;

    public BasicMapViewActions(GameState state, GameRules rules, GameRandom? random = null, ColonyNames? colonyNames = null)
    {
        State = state;
        Rules = rules;
        Random = random ?? new GameRandom();
        ColonyNames = colonyNames;
        Map = WorldMap.FromGame(state);
        Units = new UnitContext(state, Map, rules, Random);
        Stacks = new StackOps(Units);
        Sight = new UnitSight(Units, Stacks, this);
        Mover = new UnitMover(Units, Stacks, Sight, this);
        Path = new PathFinder(Units);
        GoToOrders = new GoTo(Units, Stacks, Path, Mover, this);
        Pioneer = new PioneerWork(Units, Stacks, this);
        Transit = new EuropeTransit(state, rules, Units.Shared, Random);
        Colonies = new ColonyContext(state, rules, Random, Map);
    }

    public GameState State { get; }
    public GameRules Rules { get; }
    public GameRandom Random { get; }
    public ColonyNames? ColonyNames { get; }
    public WorldMap Map { get; }
    public UnitContext Units { get; }
    public StackOps Stacks { get; }
    public UnitSight Sight { get; }
    public UnitMover Mover { get; }
    public PathFinder Path { get; }
    public GoTo GoToOrders { get; }
    public PioneerWork Pioneer { get; }
    public EuropeTransit Transit { get; }
    public ColonyContext Colonies { get; }

    public event Action<MapMessage>? Message;

    /// <summary>Raised when the scene should open another screen (colony after a ship docks…).</summary>
    public event Action<int>? ColonyOpened;

    /// <summary>Shows a popup over the map.</summary>
    public void Post(MapMessage message) => Message?.Invoke(message);

    private GameHeader H => State.Header;

    // ---- IMapViewActions -------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_00036be0 through <see cref="UnitMover.HumanMove"/>. Moves that need a question first (LANDFALL,
    /// LANDFALL2, SAILHOME) post the popup and replay the move with the chosen answer.
    /// </summary>
    public virtual MoveResult MoveUnit(int unit, int dx, int dy)
    {
        if (unit < 0 || unit >= State.Units.Count) return MoveResult.Refused;
        var u = State.Units[unit];
        int x = u.X + dx, y = u.Y + dy;
        H.ActiveUnit = (short)unit;
        if (_presetAnswer == 0 && !Mover.CheckMove(unit, x, y) &&
            Mover.LastCheck is MoveCheck.LandFall or MoveCheck.LandFall2 or MoveCheck.MapEdge or MoveCheck.HighSeasEast &&
            !(Mover.LastCheck is MoveCheck.MapEdge or MoveCheck.HighSeasEast && (H.GameFlags & Logic.Politics.GameFlagBits.Declared) != 0))
        {
            string section = Mover.LastCheck switch
            {
                MoveCheck.LandFall => "LANDFALL",
                MoveCheck.LandFall2 => "LANDFALL2",
                _ => "SAILHOME",
            };
            Post(new MapMessage(section, Answered: a =>
            {
                _presetAnswer = a;
                try { MoveUnit(unit, dx, dy); }
                finally { _presetAnswer = 0; }
            }));
            return MoveResult.Interacted;
        }
        int before = State.Units.Count;
        int ox = u.X, oy = u.Y;
        bool moved = Mover.HumanMove(dx, dy);
        if (!moved) return MoveResult.Refused;
        if (State.Units.Count != before || unit >= State.Units.Count) return MoveResult.Interacted;
        var after = State.Units[unit];
        return after.X == x && after.Y == y ? MoveResult.Moved : after.X == ox && after.Y == oy ? MoveResult.Interacted : MoveResult.Moved;
    }

    /// <summary>FUN_00020582 tail: go-to orders (3) to (x, y), then the first step (FUN_00037958).</summary>
    public virtual void GoTo(int unit, int x, int y)
    {
        if (unit < 0 || unit >= State.Units.Count || !Map.InBounds(x, y)) return;
        var u = State.Units[unit];
        u.Orders = UnitOrders.GoTo;
        u.DestX = (byte)x;
        u.DestY = (byte)y;
        RunGoTo(unit);
    }

    /// <summary>FUN_0002893a choice 999: go-to orders to the nearest high seas (FUN_00038576), then the first step.</summary>
    public virtual void GoToEurope(int unit)
    {
        if (unit < 0 || unit >= State.Units.Count) return;
        if (Transit.FindNearestHighSeas(unit, out _, out _)) RunGoTo(unit);
    }

    /// <summary>
    /// FUN_00025034: carries out standing orders of the player's units (go-to, plow/clear, road) and returns the
    /// next unit after <paramref name="current"/> (by index, wrapping) that can still move without orders.
    /// </summary>
    public virtual int NextUnit(int player, int current)
    {
        H.CurrentPlayer = (short)player;
        int n = State.Units.Count;
        for (int i = 0; i < n && i < State.Units.Count; i++)
        {
            var u = State.Units[i];
            if ((int)u.Owner != player || !Map.InBounds(u.X, u.Y) || Stacks.MovesLeft(i) <= 0) continue;
            switch (u.Orders)
            {
                case UnitOrders.GoTo or UnitOrders.TradeRoute:
                    RunGoTo(i);
                    break;
                case UnitOrders.Plow:
                    if (Pioneer.PlowOrClear(i)) Pioneer.UseTools(i);
                    break;
                case UnitOrders.BuildRoad:
                    if (Pioneer.BuildRoad(i)) Pioneer.UseTools(i);
                    break;
            }
        }
        n = State.Units.Count;
        for (int k = 1; k <= n; k++)
        {
            int i = ((current < 0 ? -1 : current) + k) % n;
            if (i < 0) i += n;
            if (State.Units[i].Orders == UnitOrders.None && Stacks.CanActivate(i)) return i;
        }
        return -1;
    }

    /// <summary>FUN_000250e4.</summary>
    public virtual void FinishUnit(int unit)
    {
        if (unit >= 0 && unit < State.Units.Count) Stacks.EndMoves(unit);
    }

    /// <summary>
    /// End of the human's turn: the high seas advance (FUN_00038b1c), fortifying units become fortified, moves
    /// are restored and the calendar advances (FUN_00038e1e at 0x390c2).
    /// </summary>
    public virtual void EndTurn(int player)
    {
        Transit.ProcessTurn(player);
        foreach (var u in State.Units)
        {
            if ((int)u.Owner != player) continue;
            if (u.Orders == UnitOrders.Fortify) u.Orders = UnitOrders.Fortified;
            u.Byte05 = 0;
        }
        AdvanceCalendar(H);
    }

    /// <summary>FUN_00038e1e (0x390c2): one turn later; from 1600 there are two seasons per year.</summary>
    public static void AdvanceCalendar(GameHeader h)
    {
        h.Turn++;
        if (h.Year >= 1600)
        {
            if (h.Season == Season.Spring)
            {
                h.Season = Season.Autumn;
                return;
            }
            h.Season = Season.Spring;
        }
        h.Year++;
    }

    public virtual CommandState GetCommandState(MapCommand command, int unit) => command switch
    {
        MapCommand.Activate or MapCommand.Wait or MapCommand.Fortify or MapCommand.Sentry or MapCommand.NoOrders
            or MapCommand.ClearForest or MapCommand.PlowFields or MapCommand.BuildRoad or MapCommand.GoToPlace
            or MapCommand.GoToPort or MapCommand.ReturnToEurope or MapCommand.DisbandUnit
            or MapCommand.DumpOverboard or MapCommand.FortifyAlt => unit >= 0 ? CommandState.Enabled : CommandState.Disabled,
        MapCommand.BuildColony => unit >= 0 && ColonyNames != null ? CommandState.Enabled : CommandState.Disabled,
        MapCommand.ExitToDos or MapCommand.Retire or MapCommand.MovePieces or MapCommand.ViewPieces
            or MapCommand.FindColony or MapCommand.ZoomIn or MapCommand.ZoomOut or MapCommand.Zoom0 or MapCommand.Zoom1
            or MapCommand.Zoom2 or MapCommand.Zoom3 or MapCommand.ShowHiddenTerrain or MapCommand.CenterView
            => CommandState.Enabled,
        _ => CommandState.Disabled,
    };

    /// <summary>The unit orders of FUN_0001fd9e that change the game in place.</summary>
    public virtual Scene? Execute(MapCommand command, int unit)
    {
        if (unit < 0 || unit >= State.Units.Count) return null;
        var u = State.Units[unit];
        switch (command)
        {
            case MapCommand.Sentry:
                u.Orders = UnitOrders.Sentry;
                break;
            case MapCommand.Fortify or MapCommand.FortifyAlt:
                u.Orders = UnitOrders.Fortify;
                Stacks.EndMoves(unit);
                break;
            case MapCommand.NoOrders:
                u.Orders = UnitOrders.None;
                Stacks.EndMoves(unit);
                break;
            case MapCommand.Activate:
                u.Orders = UnitOrders.None;
                Mover.Activate(unit);
                break;
            case MapCommand.ClearForest or MapCommand.PlowFields:
                u.Orders = UnitOrders.Plow;
                Byte16Reset(u);
                if (Pioneer.PlowOrClear(unit)) Pioneer.UseTools(unit);
                break;
            case MapCommand.BuildRoad:
                u.Orders = UnitOrders.BuildRoad;
                Byte16Reset(u);
                if (Pioneer.BuildRoad(unit)) Pioneer.UseTools(unit);
                break;
            case MapCommand.ReturnToEurope:
                SailToEurope(unit, true);
                break;
            case MapCommand.DisbandUnit:
                if (UnitContext.IsShip(u.Type) && Map.IsWater(u.X, u.Y) && Stacks.Stack(unit).Any(o => o != unit))
                    Post(new MapMessage("DISBANDSHIP"));
                else
                {
                    Units.Shared.Delete(unit);
                    if (H.ActiveUnit == unit) H.ActiveUnit = -1;
                }
                break;
            case MapCommand.DumpOverboard:
                for (int s = 0; s < u.HoldCount; s++) u.CargoAmounts[s] = 0;
                u.HoldCount = 0;
                break;
            case MapCommand.BuildColony:
                BuildColony(unit);
                break;
        }
        return null;
    }

    private static void Byte16Reset(Unit u) => u.Byte16 = 0;

    /// <summary>The Build Colony order: SEACOLONY on water, otherwise the COLONY name prompt and FUN_00060f62.</summary>
    protected virtual void BuildColony(int unit)
    {
        var u = State.Units[unit];
        if (Map.IsWater(u.X, u.Y))
        {
            Post(new MapMessage("SEACOLONY"));
            return;
        }
        int nation = (int)u.Owner;
        var player = State.Players[nation];
        short counter = player.Word32;
        string name = ColonyNames?.Next(nation, ref counter) ?? ColonyNames.Fallback;
        Post(new MapMessage("COLONY", DefaultText: name, Entered: text =>
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            player.Word32 = counter;
            int x = u.X, y = u.Y;
            int c = new ColonyFounding(Colonies).Found(nation, x, y, unit, text.Trim());
            if (c >= 0) ColonyOpened?.Invoke(c);
        }));
    }

    public virtual Scene? OpenColony(int colony) => null;

    private void RunGoTo(int unit)
    {
        int guard = 32;
        while (guard-- > 0 && unit < State.Units.Count)
        {
            var u = State.Units[unit];
            if (u.Orders is not (UnitOrders.GoTo or UnitOrders.TradeRoute) || Stacks.MovesLeft(unit) <= 0) return;
            int count = State.Units.Count, x = u.X, y = u.Y, used = u.Byte05;
            GoToOrders.Step(unit);
            if (State.Units.Count != count) return;
            if (u.X == x && u.Y == y && u.Byte05 == used) return;
        }
    }

    // ---- IUnitServices: the UI part --------------------------------------------------------------------------

    public long Ticks => _ticks++;

    void IUnitServices.Message(string key, int unit) => Post(new MapMessage(key, v => UnitVariables(v, unit)));

    int IUnitServices.Choose(string key, int unit)
    {
        if (_presetAnswer != 0) return _presetAnswer;
        Post(new MapMessage(key, v => UnitVariables(v, unit)));
        return 1;
    }

    private void UnitVariables(Ui.Framework.PopupVariables v, int unit)
    {
        if (unit < 0 || unit >= State.Units.Count) return;
        v.SetString(0, Rules.Units[(int)State.Units[unit].Type].Name);
    }

    void IUnitServices.OpenColony(int colony) => ColonyOpened?.Invoke(colony);

    public virtual void ArrivedInColony(int unit, int colony) { }
    public virtual void Hint(int id) { }
    /// <summary>FUN_0003f4fe(6): the score event of the first Pacific sighting (owned by Politics).</summary>
    public virtual void PacificSighted() { }

    /// <summary>FUN_0001d360: LANDHO asks for the name of the new land (player +0x18).</summary>
    public virtual void LandHo()
    {
        var p = State.Players[H.CurrentPlayer];
        Post(new MapMessage("LANDHO", DefaultText: p.CountryName.Length > 0 ? p.CountryName : null, Entered: t =>
        {
            if (!string.IsNullOrWhiteSpace(t)) p.CountryName = t.Trim();
        }));
    }

    public virtual void AnimateMove(int unit, int fromX, int fromY, int x, int y) { }
    public virtual void Redraw(int x, int y, int w, int h) { }
    public virtual void ShowUnit(int unit) { }

    /// <summary>FUN_00038470 via <see cref="EuropeTransit.SailToEurope"/>.</summary>
    public virtual void SailToEurope(int unit, bool announce)
    {
        if (unit < 0 || unit >= State.Units.Count) return;
        Transit.SailToEurope(unit);
        if (H.ActiveUnit == unit) H.ActiveUnit = -1;
    }

    // ---- IUnitServices: other subsystems (headless defaults; see the class summary) --------------------------

    /// <summary>FUN_0005abde: without the natives screen the unit stops at the village.</summary>
    public virtual bool EnterVillage(int unit, int x, int y) => true;

    /// <summary>FUN_00039dc2: without diplomacy the unit stops at the foreign colony.</summary>
    public virtual bool EnterForeignColony(int unit, int colony) => true;

    /// <summary>Attack diplomacy; without combat wired no attack is started.</summary>
    public virtual bool ConfirmAttack(int unit, int x, int y, int defender) => false;

    public virtual void Attack(int unit, int x, int y, bool visible) { }
    public virtual int TribeAttitude(int tribe, int nation) => 0;
    public virtual void MeetTribe(int tribe) { }
    public virtual void ExploreRumour(int unit, int x, int y) { }
    public virtual void MeetForeign(int unit, int x, int y, int nation) { }
    public virtual void TreasureArrived(int nation, int unit) { }
    public virtual void ColonySeen(int colony, int nation) { }
    public virtual void PioneerColonyBonus(int unit, int x, int y, bool road) { }
    public virtual void WorkOnNativeLand(int unit, int x, int y, bool road) { }
}
