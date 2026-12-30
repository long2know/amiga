using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Units;

/// <summary>
/// Multi-turn go-to orders (orders 3 go-to, 2 trade route, 11 AI go-to, 12 go-to ignoring borders): the step
/// chooser FUN_0002d784 (hunk 46) and the per-unit driver FUN_00037958 (hunk 62). The destination is +9/+0x0A, the
/// last step direction is kept in +0x0B.
/// </summary>
public sealed class GoTo
{
    private readonly UnitContext _c;
    private readonly UnitStacks _stacks;
    private readonly PathFinder _path;
    private readonly UnitMover _mover;
    private readonly IUnitServices _services;

    public GoTo(UnitContext context, UnitStacks stacks, PathFinder path, UnitMover mover, IUnitServices services)
    {
        _c = context;
        _stacks = stacks;
        _path = path;
        _mover = mover;
        _services = services;
    }

    private static bool IsWaterType(int t) => t is 0x19 or 0x1A;

    /// <summary>
    /// FUN_0002d784(unit): direction (0..7) of the unit's next step towards its destination, -1 if none (moves are
    /// then used up when the unit is stuck). Next to the destination the direction is direct; within 7 tiles the
    /// window pathfinder (limit 999) is tried; otherwise (or if that fails) the region route network
    /// (<see cref="PathFinder.FarStep"/>) gives an intermediate target searched with limit 998, falling back to the
    /// waypoint region's tile. If all fails, European units step greedily towards the target; computer units on
    /// AI go-to (11) that would turn back try random directions.
    /// </summary>
    public int NextDirection(int unit)
    {
        var map = _c.Map;
        var u = _c[unit];
        int dir = -1;
        int destX = u.DestX, destY = u.DestY, ux = u.X, uy = u.Y;
        _path.UnitType = (int)u.Type;
        bool ship = UnitContext.IsShip(u.Type);
        if (!map.InBounds(destX, destY) || (ux == destX && uy == destY))
            return Finish(u, dir);
        int owner = (int)u.Owner;
        bool human = _c.IsHuman(owner);
        int dx = destX - ux, dy = destY - uy;
        if (Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1)
            return Finish(u, PathFinder.DirectionOf(dx, dy));

        bool nearFailed = false;
        bool greedy = false;
        if (Math.Abs(dx) < 7 && Math.Abs(dy) < 7)
        {
            _path.TargetX = destX;
            _path.TargetY = destY;
            dir = _path.FindDirection(ux, uy, 999);
            if (dir >= 0) return Finish(u, dir);
            nearFailed = true;
        }
        if (!_path.FarStep(ux, uy, destX, destY) && nearFailed) greedy = true;
        else
        {
            dir = _path.FindDirection(ux, uy, 998);
            if (dir < 0)
            {
                _path.TargetX = _path.WaypointRegionX * 4 + 1;
                _path.TargetY = _path.WaypointRegionY * 4 + 1;
                if (_path.RegionTile(_path.TargetX, _path.TargetY, ship, out int fx, out int fy))
                {
                    _path.TargetX = fx;
                    _path.TargetY = fy;
                }
                dir = _path.FindDirection(ux, uy, 998);
            }
            if (dir < 0) greedy = true;
            else if (u.Byte05 != 0 && u.Orders == UnitOrders.Unused11 && u.Byte07 != 0x39 &&
                     (sbyte)u.Byte0B >= 0 && dir == ((sbyte)u.Byte0B ^ 4))
            {
                _path.TargetX = destX;
                _path.TargetY = destY;
                greedy = true;
            }
        }
        if (!greedy || owner >= 4) return Finish(u, dir);
        return Finish(u, Greedy(unit, dir, human, ship));
    }

    /// <summary>0x2DA10..0x2DE38: greedy step towards the current target for European units.</summary>
    private int Greedy(int unit, int dir, bool human, bool ship)
    {
        var map = _c.Map;
        var u = _c[unit];
        int owner = (int)u.Owner;
        int ux = u.X, uy = u.Y;
        int tdx = _path.TargetX - ux, tdy = _path.TargetY - uy;
        int adx = Math.Abs(tdx), ady = Math.Abs(tdy);
        int current = adx + ady + Math.Max(adx, ady);
        if (tdx == 0 && tdy == 0)
        {
            // At the intermediate target: orders end; a computer ship jumps to the destination with its cargo.
            u.Orders = UnitOrders.None;
            if (!human && ship)
            {
                _stacks.GatherShip(unit);
                _stacks.MoveStack(unit, u.DestX, u.DestY);
            }
            _stacks.EndMoves(unit);
            return dir;
        }

        int best = 9999;
        dir = 8;
        bool roadHere = (map.FlagsAt(ux, uy) & TerrainCodes.RoadMask) != 0;
        bool riverHere = (map.Raw(ux, uy) & 0x40) != 0;
        for (int d = 0; d < 8; d++)
        {
            int nx = ux + Directions.Dx8(d), ny = uy + Directions.Dy8(d);
            int ex = Math.Abs(tdx - Directions.Dx8(d)), ey = Math.Abs(tdy - Directions.Dy8(d));
            int span = ex + ey + Math.Max(ex, ey);
            if (human && span > current) continue;
            if (!map.InBounds(nx, ny)) continue;
            int t = map.EffectiveType(nx, ny);
            int occupant = TileOwners.Occupant(map, nx, ny);
            bool open = (occupant < 0 || occupant == owner) && IsWaterType(t) == ship && (!ship || map.Area(nx, ny) == 1);
            if (!open && !(TileOwners.ColonyOwner(map, nx, ny) == owner && nx == u.DestX && ny == u.DestY)) continue;
            int cost;
            if (roadHere && (map.FlagsAt(nx, ny) & TerrainCodes.RoadMask) != 0) cost = 1;
            // 0x2DC62: the original's branch makes any step within the same row cost 1 (river or not).
            else if ((riverHere && (map.Raw(nx, ny) & 0x40) != 0 && ux == nx) || uy == ny) cost = 1;
            else if (_stacks.MovesThirds(unit) <= 1) cost = 3;
            else cost = _c.Terrain[t].MoveCost * 3;
            int score = span * 4 + ex + cost + ey;
            if (score < best)
            {
                best = score;
                dir = d;
            }
        }

        if ((sbyte)u.Byte0B >= 0 && dir == ((sbyte)u.Byte0B ^ 4))
        {
            dir = -1;
            if (u.Orders == UnitOrders.Unused11 && u.Byte07 != 0x39)
            {
                for (int tries = 0; tries < 8 && dir < 0; tries++)
                {
                    dir = _c.Random.Next(0, 7);
                    int nx = ux + Directions.Dx8(dir), ny = uy + Directions.Dy8(dir);
                    int occupant = TileOwners.Occupant(map, nx, ny);
                    if (!((occupant < 0 || occupant == owner) && map.IsWater(nx, ny) == ship &&
                          (!ship || map.Area(nx, ny) == 1) && map.InBounds(nx, ny)))
                        dir = -1;
                }
            }
            if (dir < 0) _stacks.EndMoves(unit);
        }
        if (dir == 8)
        {
            _stacks.EndMoves(unit);
            dir = -1;
        }
        return dir;
    }

    private static int Finish(Unit u, int dir)
    {
        u.Byte0B = (byte)dir;
        return dir;
    }

    /// <summary>
    /// FUN_00037958(unit): one go-to step. Humans move through <see cref="UnitMover.HumanMove"/> (on the active unit),
    /// others through <see cref="UnitMover.MoveUnit"/>. On arrival on high seas a human (or a unit tagged 'E' in +7)
    /// sails to Europe (in the war of independence only the rebels' man-o-wars); orders end except trade routes (2)
    /// and border-ignoring go-to (12); AI go-to (11) also ends the turn.
    /// </summary>
    public void Step(int unit)
    {
        var u = _c[unit];
        var h = _c.State.Header;
        _path.Nation = u.Orders == UnitOrders.Unused12 ? -1 : (int)u.Owner;
        int dir = NextDirection(unit);
        int count = _c.UnitCount;
        if (dir < 0 || dir > 7)
        {
            if (dir != 8 || u.Orders != UnitOrders.TradeRoute) u.Orders = UnitOrders.None;
        }
        else
        {
            int owner = (int)u.Owner;
            if (owner < 4 && _c.IsHuman(owner))
            {
                if (!_mover.HumanMove(Directions.Dx8(dir), Directions.Dy8(dir))) u.Orders = UnitOrders.None;
            }
            else _mover.MoveUnit(unit, u.X + Directions.Dx8(dir), u.Y + Directions.Dy8(dir));

            if (count == _c.UnitCount && u.X == u.DestX && u.Y == u.DestY)
            {
                int cur = h.CurrentPlayer;
                if (_c.Map.EffectiveType(u.X, u.Y) == 0x1A && u.Orders != UnitOrders.Unused12 &&
                    ((cur < 4 && _c.IsHuman(cur)) || u.Byte07 == 0x45) &&
                    ((h.GameFlags & 1) == 0 || (cur == h.Words4AE[0] && u.Type == State.UnitType.ManOWar)))
                {
                    h.ActiveUnit = (short)unit;
                    _services.SailToEurope(unit, h.ViewNation == (int)u.Owner);
                }
                if (u.Type == State.UnitType.Pioneer)
                {
                    u.CargoAmounts[1] = 0;
                    u.CargoAmounts[2] = 0xFF;
                }
                if (u.Orders == UnitOrders.Unused11) _stacks.EndMoves(unit);
                if (u.Orders is not (UnitOrders.TradeRoute or UnitOrders.Unused12)) u.Orders = UnitOrders.None;
            }
        }
        _path.Nation = -1;
    }
}
