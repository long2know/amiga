using Colonization.Game.State;

namespace Colonization.Game.World;

/// <summary>
/// Shortest-path length query used by the route cache: number of steps from (x,y) to (tx,ty) over land
/// (<paramref name="sea"/> false) or water, or a negative value if no path exists within the search limit.
/// The original is FUN_0002c7c2 (hunk46) called through FUN_0002d002 with limit 9.
/// </summary>
public delegate int PathLength(int x, int y, int tx, int ty, bool sea);

/// <summary>
/// FUN_000279a8 (hunk35): the coarse 4×4-tile region connectivity used by the AI's long-range route planning,
/// and the per-area land statistics. Region (rx, ry), rx 0..14, ry 0..17, is byte rx*18+ry of a 0x10E buffer;
/// bit d (0..7, the dx8/dy8 directions N, NE, E, ...) is set when the neighbouring region is reachable in 1..7 steps.
/// </summary>
public static class RouteMaps
{
    public const int RegionsX = 15, RegionsY = 18;

    /// <summary>Computes land (0x80DA2) and sea (0x80EB0) route bits into <paramref name="map"/>'s state and the area
    /// statistics into <paramref name="tail"/>.</summary>
    public static void Compute(WorldMap map, PathLength path, TailState tail)
    {
        int cx = 0, cy = 0, nx = 0, ny = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            bool sea = pass != 0;
            byte[] buf = sea ? map.State.SeaRoutes : map.State.LandRoutes;
            Array.Clear(buf);
            for (int rx = 0; rx < RegionsX; rx++)
                for (int ry = 0; ry < RegionsY; ry++)
                {
                    int x0 = rx * 4 + 1, y0 = ry * 4 + 1;
                    int area = RegionCentre(map, x0, y0, sea, ref cx, ref cy);
                    if (area < 0) continue;
                    for (int d = 0; d < 4; d++)
                    {
                        int px = x0 + Directions.Dx8(d) * 4, py = y0 + Directions.Dy8(d) * 4;
                        if (!map.InBounds(px, py)) continue;
                        if (RegionCentre(map, px, py, sea, ref nx, ref ny) != area) continue;
                        int dist = Distance(cx, cy, nx, ny, sea, path);
                        if (dist <= 0 || dist >= 8) continue;
                        buf[rx * RegionsY + ry] |= (byte)(1 << d);
                        int orx = rx + Directions.Dx8(d), ory = ry + Directions.Dy8(d);
                        if (orx < 0 || ory < 0 || orx >= RegionsX || ory >= RegionsY) continue;
                        buf[orx * RegionsY + ory] |= (byte)(1 << ((d + 4) & 7));
                    }
                }
        }
        ComputeAreaStatistics(map, tail);
    }

    /// <summary>
    /// hunk35_start: first tile of the 2×2 block at (x0,y0) (column-major) whose water class matches; water must be in
    /// area 1 (the main ocean). Returns the area of the last tile of the right class examined (-1 if none). The position
    /// is only updated when a tile is accepted, so a rejected ocean block keeps the previous position like the original.
    /// </summary>
    private static int RegionCentre(WorldMap map, int x0, int y0, bool sea, ref int px, ref int py)
    {
        int area = -1;
        for (int x = x0; x <= x0 + 1; x++)
            for (int y = y0; y <= y0 + 1; y++)
            {
                if (map.IsWater(x, y) != sea) continue;
                area = map.Area(x, y);
                if (sea && area != 1) continue;
                px = x; py = y;
                return area;
            }
        return area;
    }

    /// <summary>FUN_0002d002: 0 for the same tile, -1 if 8 or more tiles apart on either axis, else the path length.</summary>
    public static int Distance(int x, int y, int tx, int ty, bool sea, PathLength path)
    {
        if (x == tx && y == ty) return 0;
        if (Math.Abs(x - tx) >= 8 || Math.Abs(y - ty) >= 8) return -1;
        return path(x, y, tx, ty, sea);
    }

    /// <summary>
    /// Tail of FUN_000279a8: 0x80D82 words = land tiles per area; 0x80752 bytes 0..15 = tiles per area whose base terrain
    /// is plains, prairie, grassland or savannah (bytes 16..31 are left untouched).
    /// </summary>
    public static void ComputeAreaStatistics(WorldMap map, TailState tail)
    {
        var land = new short[16];
        byte[] fertile = LoadBytes80752(tail);
        Array.Clear(fertile, 0, 16);
        for (int y = 0; y <= map.Height; y++)
            for (int x = map.Width - 1; x >= 0; x--)
            {
                if (!map.InBounds(x, y)) continue;
                int t = map.EffectiveType(x, y);
                int a = map.LandArea(x, y);
                if (a < 0) continue;
                if (t < 0x18 && (t & 7) >= 2 && (t & 7) <= 5) fertile[a]++;
                land[a]++;
            }
        land.CopyTo(tail.Words80D82, 0);
        StoreBytes80752(fertile, tail);
    }

    /// <summary>The 32 bytes at 0x80752 as stored in memory (big-endian words of <see cref="TailState.Words80752"/>).</summary>
    public static byte[] LoadBytes80752(TailState tail)
    {
        var b = new byte[32];
        for (int i = 0; i < 16; i++)
        {
            b[2 * i] = (byte)(tail.Words80752[i] >> 8);
            b[2 * i + 1] = (byte)tail.Words80752[i];
        }
        return b;
    }

    public static void StoreBytes80752(ReadOnlySpan<byte> bytes, TailState tail)
    {
        for (int i = 0; i < 16 && 2 * i + 1 < bytes.Length; i++)
            tail.Words80752[i] = (short)((bytes[2 * i] << 8) | bytes[2 * i + 1]);
    }
}
