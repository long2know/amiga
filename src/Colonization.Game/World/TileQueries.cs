using Colonization.Game.Rules;

namespace Colonization.Game.World;

/// <summary>Tile-level queries over a <see cref="WorldMap"/> shared by movement, AI, colonies and the UI.</summary>
public static class TileQueries
{
    /// <summary>
    /// FUN_0004d1c2: true if any in-bounds 8-neighbour is water. <paramref name="wx"/>/<paramref name="wy"/> receive the
    /// water neighbour with the smallest area id (area 0 counts as 16, ties keep the first) — the original stores it at
    /// 0x826fa/0x826fc; they are -1 when no water neighbour exists.
    /// </summary>
    public static bool TouchesWater(WorldMap map, int x, int y, out int wx, out int wy)
    {
        wx = wy = -1;
        bool found = false;
        int best = -1;
        for (int d = 0; d < 8; d++)
        {
            int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
            if (!map.InBounds(nx, ny) || !map.IsWater(nx, ny)) continue;
            found = true;
            int a = map.Area(nx, ny);
            if (a == 0) a = 16;
            if (best >= 0 && a >= best) continue;
            best = a;
            wx = nx; wy = ny;
        }
        return found;
    }

    /// <summary>Coastal tile: a land tile with at least one water 8-neighbour (FUN_0004d1c2 on land).</summary>
    public static bool IsCoastal(WorldMap map, int x, int y) =>
        map.InBounds(x, y) && !map.IsWater(x, y) && TouchesWater(map, x, y, out _, out _);

    /// <summary>Water tile with at least one in-bounds land 8-neighbour (the renderer's "coastal water").</summary>
    public static bool IsShoreWater(WorldMap map, int x, int y)
    {
        if (!map.IsWater(x, y)) return false;
        foreach (var (nx, ny) in Neighbours8(map, x, y))
            if (!map.IsWater(nx, ny)) return true;
        return false;
    }

    public static bool IsOcean(WorldMap map, int x, int y) => map.EffectiveType(x, y) == TerrainCodes.Ocean;

    /// <summary>Sea lane / high seas (type 0x1A): tiles from which ships may sail to Europe.</summary>
    public static bool IsHighSeas(WorldMap map, int x, int y) => map.EffectiveType(x, y) == TerrainCodes.SeaLane;

    /// <summary>Alias of <see cref="IsHighSeas"/>: the original stores high seas as the "sea lane" terrain.</summary>
    public static bool IsSeaLane(WorldMap map, int x, int y) => IsHighSeas(map, x, y);

    /// <summary>Pacific flag (L1 bit 0x20) set by the generator tail on west-coast water.</summary>
    public static bool IsPacific(WorldMap map, int x, int y) => (map.FlagsAt(x, y) & TerrainCodes.FlagPacific) != 0;

    /// <summary>hunk62 water classification: 0 land, 1 sea lane, 2 ocean, 5 ocean with a fish resource.</summary>
    public static int WaterClass(WorldMap map, int x, int y)
    {
        int t = map.EffectiveType(x, y);
        if (t == TerrainCodes.SeaLane) return 1;
        if (t != TerrainCodes.Ocean) return 0;
        return map.ResourceAt(x, y) > MapResource.DepletedMine ? 5 : 2;
    }

    /// <summary>In-bounds neighbours in the original dx8/dy8 order (N, NE, E, SE, S, SW, W, NW).</summary>
    public static IEnumerable<(int X, int Y)> Neighbours8(WorldMap map, int x, int y)
    {
        for (int d = 0; d < 8; d++)
        {
            int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
            if (map.InBounds(nx, ny)) yield return (nx, ny);
        }
    }

    /// <summary>In-bounds orthogonal neighbours in the original dx4/dy4 order.</summary>
    public static IEnumerable<(int X, int Y)> Neighbours4(WorldMap map, int x, int y)
    {
        for (int d = 0; d < 4; d++)
        {
            int nx = x + Directions.Dx4(d), ny = y + Directions.Dy4(d);
            if (map.InBounds(nx, ny)) yield return (nx, ny);
        }
    }

    /// <summary>Index 0..7 of the dx8/dy8 direction from (x,y) to an adjacent tile, or -1.</summary>
    public static int DirectionTo(int x, int y, int tx, int ty)
    {
        for (int d = 0; d < 8; d++)
            if (x + Directions.Dx8(d) == tx && y + Directions.Dy8(d) == ty) return d;
        return -1;
    }

    /// <summary>Tile distance with diagonal moves (Chebyshev), as used for "within n tiles" tests.</summary>
    public static int Distance(int x0, int y0, int x1, int y1) => Math.Max(Math.Abs(x0 - x1), Math.Abs(y0 - y1));

    /// <summary>
    /// hunk47_start: movement cost in thirds of a movement point to move from (x0,y0) to the adjacent (x1,y1):
    /// terrain MoveCost*3; 1 if both tiles have a road (or settlement), or both have a river and the move is orthogonal;
    /// capped at 3 when entering a settlement tile.
    /// </summary>
    public static int MoveCost(WorldMap map, GameRules rules, int x0, int y0, int x1, int y1)
    {
        int cost = rules.Terrain[map.EffectiveType(x1, y1)].MoveCostThirds;
        if ((map.FlagsAt(x0, y0) & TerrainCodes.RoadMask) != 0 && (map.FlagsAt(x1, y1) & TerrainCodes.RoadMask) != 0)
            cost = 1;
        if ((map.Raw(x0, y0) & TerrainCodes.River) != 0 && (map.Raw(x1, y1) & TerrainCodes.River) != 0 &&
            (x0 == x1 || y0 == y1))
            cost = 1;
        if (SettlementOwner(map, x1, y1) >= 0) cost = Math.Min(cost, 3);
        return cost;
    }

    /// <summary>FUN_000211d6: owner of the settlement (colony or village, flag 2) on the tile, else -1.</summary>
    public static int SettlementOwner(WorldMap map, int x, int y)
    {
        if (!map.InBounds(x, y) || (map.FlagsAt(x, y) & TerrainCodes.FlagSettlement) == 0) return -1;
        return (sbyte)map.Owner(x, y);
    }

    /// <summary>Rule-table row for the tile (index = effective terrain type 0..28); yields via
    /// <see cref="TerrainType.Yield"/>.</summary>
    public static TerrainType Terrain(WorldMap map, GameRules rules, int x, int y) => rules.Terrain[map.EffectiveType(x, y)];

    /// <summary>Base production of <paramref name="yield"/> on the tile, before river/road/plow/resource bonuses.</summary>
    public static int BaseYield(WorldMap map, GameRules rules, int x, int y, TerrainYield yield) =>
        Terrain(map, rules, x, y).Yield(yield);
}
