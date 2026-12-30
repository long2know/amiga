using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Units;

/// <summary>
/// hunk46: the windowed breadth-first pathfinder FUN_0002c7c2 and its long-range wrapper FUN_0002d2ac.
/// All search state is kept between calls like the original globals, because the pathfinder reuses its cost grid
/// when asked again for the same target (the "cache" at 0x810F4/0x810F6).
/// </summary>
public sealed class PathFinder
{
    /// <summary>Half-size of the 16×16 search window centred on the target.</summary>
    public const int Window = 8;

    private readonly UnitContext _c;

    // 0x81206: 16x16 cost grid, index (x - (tx-8))*16 + (y - (ty-8)).
    private readonly byte[] _grid = new byte[256];
    // 0x8130C / 0x8140C: the BFS queue (bytes), 0x8150C tail (masked to 8 bits), 0x8150E head.
    private readonly byte[] _qx = new byte[256], _qy = new byte[256];
    private int _tail, _head;
    // 0x810F8: 15×18 region distance grid of FUN_0002d2ac.
    private readonly byte[] _regions = new byte[RouteMaps.RegionsX * RouteMaps.RegionsY];

    public PathFinder(UnitContext context) => _c = context;

    /// <summary>0x81306 / 0x81308: current search target.</summary>
    public int TargetX { get; set; }
    public int TargetY { get; set; }
    /// <summary>0x810F4 / 0x810F6: target the grid was computed for.</summary>
    public int CachedX { get; private set; } = -1;
    public int CachedY { get; private set; } = -1;
    /// <summary>0x77814: unit type searched for (13..18 = ship).</summary>
    public int UnitType { get; set; }
    /// <summary>0x77816: every step costs 1 (route maps and AI planning).</summary>
    public bool Uniform { get; set; }
    /// <summary>0x77818: nation whose borders/enemies are respected, -1 = none.</summary>
    public int Nation { get; set; } = -1;
    /// <summary>0x8130A: path cost (thirds) of the last search, 0 on a cache hit.</summary>
    public int Cost { get; private set; }
    /// <summary>0x81510 / 0x81512: region (4×4 block) of the intermediate waypoint chosen by <see cref="FarStep"/>.</summary>
    public int WaypointRegionX { get; private set; }
    public int WaypointRegionY { get; private set; }

    /// <summary>Forgets the cached grid (not in the original, which never resets 0x810F4; useful for tests).</summary>
    public void ResetCache()
    {
        CachedX = CachedY = -1;
        Array.Clear(_grid);
    }

    /// <summary>FUN_00025702: max(|dx|,|dy|) + min(|dx|,|dy|)/2.</summary>
    public static int Distance(int dx, int dy)
    {
        int a = Math.Abs(dx), b = Math.Abs(dy);
        return (short)(Math.Max(a, b) + (Math.Min(a, b) >> 1));
    }

    /// <summary>FUN_00025742.</summary>
    public static int Distance(int x1, int y1, int x2, int y2) => Distance(x1 - x2, y1 - y2);

    /// <summary>FUN_0002c758: the direction 0..7 whose (dx8, dy8) equals (sign dx, sign dy), 8 if none (dx = dy = 0).</summary>
    public static int DirectionOf(int dx, int dy)
    {
        int sx = Math.Sign(dx), sy = Math.Sign(dy);
        for (int d = 0; d < 8; d++)
            if (Directions.Dx8(d) == sx && Directions.Dy8(d) == sy) return d;
        return 8;
    }

    private int GridIndex(int x, int y) => (x - (TargetX - Window)) * 16 + (y - (TargetY - Window));

    private bool IsShipType => UnitContext.IsShip(UnitType);

    // FUN_00025176 compares the raw type; EffectiveType is what the pathfinder itself tests.
    private bool IsWaterEffective(int x, int y)
    {
        int t = _c.Map.EffectiveType(x, y);
        return t == TerrainCodes.Ocean || t == TerrainCodes.SeaLane;
    }

    private int Step(int x, int y, int nx, int ny, int fromX, int fromY, bool road, bool river, bool uniform, bool oneMove)
    {
        var map = _c.Map;
        if ((road && (map.FlagsAt(nx, ny) & TerrainCodes.RoadMask) != 0) || uniform) return 1;
        if (river && (map.Raw(nx, ny) & TerrainCodes.River) != 0 && (fromX == nx || fromY == ny)) return 1;
        if (oneMove) return 3;
        return _c.Terrain[map.EffectiveType(nx, ny)].MoveCost * 3;
    }

    /// <summary>
    /// Neighbour test shared by both phases: inside the window, on the map, of the right class (water in area 1 for
    /// ships, land otherwise) unless it is a European colony that is the start or the cached target, no rumour for
    /// native units. Returns false to skip.
    /// </summary>
    private bool Passable(int nx, int ny, int sx, int sy)
    {
        var map = _c.Map;
        if (Math.Abs(nx - TargetX) >= Window || Math.Abs(ny - TargetY) >= Window) return false;
        if (!map.InBounds(nx, ny)) return false;
        bool ship = IsShipType;
        bool water = IsWaterEffective(nx, ny);
        if (!(water == ship && (!ship || map.Area(nx, ny) == 1)))
        {
            if (TileOwners.ColonyOwner(map, nx, ny) < 0) return false;
            if (!((nx == sx && ny == sy) || (nx == CachedX && ny == CachedY))) return false;
        }
        if (UnitType >= 0x13 && map.HasRumour(nx, ny)) return false;
        return true;
    }

    /// <summary>Nation checks: false to skip; otherwise adds the +8 penalty for a human crossing enemy land.</summary>
    private bool NationAllows(int nx, int ny, ref int g)
    {
        if (Nation < 0) return true;
        int o = TileOwners.Occupant(_c.Map, nx, ny);
        if (o >= 0 && o != Nation) return false;
        if (TileOwners.EnemyImprovedOwner(_c.State, _c.Map, nx, ny, Nation) >= 0)
        {
            if (Nation >= 4 || !_c.IsHuman(Nation)) return false;
            g += 8;
        }
        return true;
    }

    /// <summary>
    /// FUN_0002c7c2: first step (0..7) of a shortest path from (sx, sy) to (<see cref="TargetX"/>, <see cref="TargetY"/>)
    /// within the 16×16 window round the target, or -1. Costs are in thirds of a move point; the search stops expanding
    /// at <paramref name="limit"/> and the found cost is left in <see cref="Cost"/>. Phase 1 floods costs outward from
    /// the target (reusing the grid if the target is unchanged and the start already reached); phase 2 picks the
    /// cheapest neighbour of the start, breaking ties by straight-line distance to the target.
    /// </summary>
    public int FindDirection(int sx, int sy, int limit)
    {
        var map = _c.Map;
        bool oneMove = _c.UnitTypes[UnitType].MovesThirds <= 3;
        Cost = 0;
        int startIndex = GridIndex(sx, sy);
        bool cacheHit = TargetX == CachedX && TargetY == CachedY && (uint)startIndex < 256 && _grid[startIndex] != 0;
        if (!cacheHit)
        {
            CachedX = TargetX;
            CachedY = TargetY;
            Array.Clear(_grid);
            _qx[0] = (byte)TargetX;
            _qy[0] = (byte)TargetY;
            _grid[GridIndex(TargetX, TargetY)] = 1;
            Cost = limit;
            _tail = 1;
            _head = 0;
            do
            {
                int x = _qx[_head], y = _qy[_head];
                _head++;
                int c = _grid[GridIndex(x, y)];
                if (c > Cost) continue;
                if (x == sx && y == sy)
                {
                    Cost = c;
                    continue;
                }
                bool road = (map.FlagsAt(x, y) & TerrainCodes.RoadMask) != 0;
                bool river = (map.Raw(x, y) & TerrainCodes.River) != 0;
                for (int d = 0; d < 8; d++)
                {
                    int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
                    if (!Passable(nx, ny, sx, sy)) continue;
                    int g = c;
                    if (!NationAllows(nx, ny, ref g)) continue;
                    int step = Step(x, y, nx, ny, x, y, road, river, Uniform, oneMove);
                    int n = g + step;
                    int ni = GridIndex(nx, ny);
                    if (_grid[ni] != 0 && _grid[ni] <= n) continue;
                    _grid[ni] = (byte)n;
                    _qx[_tail] = (byte)nx;
                    _qy[_tail] = (byte)ny;
                    _tail = (_tail + 1) & 0xFF;
                }
            } while (_head != _tail && _head < 0xE1);
        }

        int dir = -1;
        if (Cost < limit)
        {
            int best = 99, bestDist = 99;
            int start = (uint)startIndex < 256 ? _grid[startIndex] : 0;
            bool road = (map.FlagsAt(sx, sy) & TerrainCodes.RoadMask) != 0;
            bool river = (map.Raw(sx, sy) & TerrainCodes.River) != 0;
            for (int d = 0; d < 8; d++)
            {
                int nx = sx + Directions.Dx8(d), ny = sy + Directions.Dy8(d);
                if (!Passable(nx, ny, sx, sy)) continue;
                int g = _grid[GridIndex(nx, ny)];
                if (!NationAllows(nx, ny, ref g)) continue;
                if (g == 0 || g >= start) continue;
                int total = Step(sx, sy, nx, ny, sx, sy, road, river, false, oneMove) + g;
                if (total > best) continue;
                int dist = Distance(TargetX, TargetY, nx, ny);
                if (total < best)
                {
                    best = total;
                    dir = d;
                    bestDist = dist;
                }
                else if (dist < bestDist)
                {
                    dir = d;
                    bestDist = dist;
                }
            }
        }
        if (dir < 0)
        {
            TargetX = CachedX;
            TargetY = CachedY;
        }
        return dir;
    }

    /// <summary>
    /// FUN_0002d002: path cost from (x, y) to (tx, ty) for a land (type 1) or sea (type 13) unit ignoring nations:
    /// 0 for the same tile, -1 when 8+ apart on an axis or unreachable within <paramref name="limit"/>.
    /// </summary>
    public int PathCost(int x, int y, int tx, int ty, bool sea, int limit)
    {
        if (x == tx && y == ty) return 0;
        if (Math.Abs(x - tx) >= Window || Math.Abs(y - ty) >= Window) return -1;
        int saved = Nation;
        UnitType = sea ? 13 : 1;
        TargetX = tx;
        TargetY = ty;
        Nation = -1;
        int r = FindDirection(x, y, limit);
        if (r >= 0) r = Cost;
        Nation = saved;
        return r;
    }

    /// <summary>
    /// The <see cref="PathLength"/> adapter for <see cref="RouteMaps.Compute"/>: hunk35 sets the uniform-cost flag and
    /// calls FUN_0002d002 with limit 9.
    /// </summary>
    public int RouteLength(int x, int y, int tx, int ty, bool sea)
    {
        bool saved = Uniform;
        Uniform = true;
        try
        {
            return PathCost(x, y, tx, ty, sea, 9);
        }
        finally
        {
            Uniform = saved;
        }
    }

    /// <summary>
    /// hunk46_start: first tile of the 2×2 block at (x, y), column-major, whose raw water class equals
    /// <paramref name="sea"/> (and lies in ocean area 1 for sea). Returns false if none.
    /// </summary>
    public bool RegionTile(int x, int y, bool sea, out int fx, out int fy)
    {
        for (int ix = x; ix <= x + 1; ix++)
            for (int iy = y; iy <= y + 1; iy++)
            {
                if (_c.Map.IsWater(ix, iy) != sea) continue;
                if (sea && _c.Map.Area(ix, iy) != 1) continue;
                fx = ix;
                fy = iy;
                return true;
            }
        fx = fy = 0;
        return false;
    }

    private byte[] Routes(bool sea) => sea ? _c.Map.State.SeaRoutes : _c.Map.State.LandRoutes;

    private static bool RegionInRange(int rx, int ry) =>
        rx >= 0 && rx < RouteMaps.RegionsX && ry >= 0 && ry < RouteMaps.RegionsY;

    /// <summary>
    /// FUN_0002d0ba: connects (x, y) to the route network. If its own region has routes and the region's
    /// representative tile is reachable (FUN_0002d002, limit 18), that region is used (sets the target to it and
    /// returns true). Otherwise the nearest neighbouring region with routes whose representative tile is reachable.
    /// </summary>
    public bool AttachToRegion(int x, int y, bool sea)
    {
        var routes = Routes(sea);
        int rx = x >> 2, ry = y >> 2;
        int found = -1;
        if (routes[rx * RouteMaps.RegionsY + ry] != 0) found = 8;
        if (found == 8)
        {
            if (!RegionTile(rx * 4 + 1, ry * 4 + 1, sea, out int fx, out int fy) || PathCost(fx, fy, x, y, sea, 0x12) < 0)
                found = -1;
        }
        if (found < 0)
        {
            int best = 99;
            for (int d = 0; d < 8; d++)
            {
                int nrx = rx + Directions.Dx8(d), nry = ry + Directions.Dy8(d);
                if (!RegionInRange(nrx, nry) || routes[nrx * RouteMaps.RegionsY + nry] == 0) continue;
                int dist = Distance(x - (nrx * 4 + 1), y - (nry * 4 + 1));
                if (dist >= best) continue;
                if (!RegionTile(nrx * 4 + 1, nry * 4 + 1, sea, out int fx, out int fy)) continue;
                if (PathCost(fx, fy, x, y, sea, 0x12) < 0) continue;
                best = dist;
                found = d;
            }
        }
        if (found >= 0)
        {
            TargetX = rx + Directions.Dx8(found);
            TargetY = ry + Directions.Dy8(found);
        }
        return found >= 0;
    }

    /// <summary>
    /// FUN_0002d2ac: long-range planning over the region route maps (0x80DA2 land / 0x80EB0 sea). Attaches the start
    /// (its region is kept in <see cref="WaypointRegionX"/>/<see cref="WaypointRegionY"/>, 0x81510/0x81512) and the
    /// destination to the network, floods region distances from the destination region until the start region is
    /// dequeued, then picks the start region's linked neighbour with the smallest distance (ties: centre closer to
    /// the destination). Returns true if the start region was reached; the target is then that neighbour's
    /// representative tile (its centre if it has none), otherwise the destination.
    /// (The "Far:" debug overlay behind debug flags 0x7781C / 0x76D41 bit 5 is not ported.)
    /// </summary>
    public bool FarStep(int x, int y, int destX, int destY)
    {
        TargetX = destX;
        TargetY = destY;
        bool sea = IsShipType;
        if (!AttachToRegion(x, y, sea))
        {
            TargetX = destX;
            TargetY = destY;
            return false;
        }
        int srx = TargetX, sry = TargetY;
        WaypointRegionX = srx;
        WaypointRegionY = sry;
        AttachToRegion(destX, destY, sea);

        var routes = Routes(sea);
        Array.Clear(_regions);
        _qx[0] = (byte)TargetX;
        _qy[0] = (byte)TargetY;
        _tail = 1;
        _head = 0;
        _regions[TargetX * RouteMaps.RegionsY + TargetY] = 1;
        bool reached = false;
        do
        {
            int cx = _qx[_head], cy = _qy[_head];
            _head = (_head + 1) & 0xFF;
            if (cx == srx && cy == sry)
            {
                reached = true;
                break;
            }
            int c = _regions[cx * RouteMaps.RegionsY + cy];
            int bits = routes[cx * RouteMaps.RegionsY + cy];
            for (int d = 0; d < 8; d++)
            {
                if ((bits & (1 << d)) == 0) continue;
                int ni = (cx + Directions.Dx8(d)) * RouteMaps.RegionsY + cy + Directions.Dy8(d);
                if ((uint)ni >= (uint)_regions.Length || _regions[ni] != 0) continue;
                _regions[ni] = (byte)(c + 1);
                _qx[_tail] = (byte)(cx + Directions.Dx8(d));
                _qy[_tail] = (byte)(cy + Directions.Dy8(d));
                _tail = (_tail + 1) & 0xFF;
            }
        } while (_tail != _head);

        bool ok = false;
        int wx = 0, wy = 0;
        if (reached)
        {
            int best = 99, bestDist = 0, pick = -1;
            int bits = routes[srx * RouteMaps.RegionsY + sry];
            for (int d = 0; d < 8; d++)
            {
                if ((bits & (1 << d)) == 0) continue;
                int nx = srx + Directions.Dx8(d), ny = sry + Directions.Dy8(d);
                int ni = nx * RouteMaps.RegionsY + ny;
                int v = (uint)ni < (uint)_regions.Length ? _regions[ni] : 0;
                if (v == 0) continue;
                if (v < best)
                {
                    best = v;
                    pick = d;
                    bestDist = Distance(destX, destY, nx * 4 + 1, ny * 4 + 1);
                }
                else if (v == best)
                {
                    int dist = Distance(destX, destY, nx * 4 + 1, ny * 4 + 1);
                    if (dist < bestDist)
                    {
                        pick = d;
                        bestDist = dist;
                    }
                }
            }
            if (pick >= 0)
            {
                wx = (srx + Directions.Dx8(pick)) * 4 + 1;
                wy = (sry + Directions.Dy8(pick)) * 4 + 1;
                ok = true;
                if (RegionTile(wx, wy, sea, out int fx, out int fy))
                {
                    wx = fx;
                    wy = fy;
                }
            }
        }
        TargetX = ok ? wx : destX;
        TargetY = ok ? wy : destY;
        return reached;
    }
}
