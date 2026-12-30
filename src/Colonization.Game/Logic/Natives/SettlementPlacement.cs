using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Natives;

/// <summary>Initial tribes and dwellings for a new game (hunk91_start @ 0x5BD38).</summary>
public static class SettlementPlacement
{
    /// <summary>0x823EC: 15×18 grid of 5×5 map blocks already holding a dwelling (index x/5·18 + y/5).</summary>
    public const int GridWidth = 15, GridHeight = 18;

    /// <summary>
    /// hunk91_start: resets the eight tribes (level from @TRIBES, random starting tension, cleared stocks), places the
    /// dwellings (random map: one capital per tribe then scattered villages; America map: the Tribe.txt sites), puts a
    /// brave next to every dwelling and accumulates the tribes' mountain value. <paramref name="sites"/> is required
    /// when <see cref="GameHeader.StartParameter"/> is nonzero. Returns the number of dwellings.
    /// </summary>
    public static int Place(NativeContext ctx, IReadOnlyList<int> tribeLevels, IReadOnlyList<IReadOnlyList<(int X, int Y)>>? sites = null)
    {
        var st = ctx.State;
        var map = ctx.Map;
        ctx.Randomize();
        var grid = new byte[GridWidth * GridHeight];
        Array.Clear(st.Reports.Data80922);

        for (int t = 0; t < 8; t++)
        {
            var tr = st.Tribes[t];
            tr.Bytes00[2] = (byte)tribeLevels[t];
            tr.Bytes00[1] = 1;
            tr.Bytes00[0] = 1;
            for (int i = 4; i <= 8; i++) tr.Bytes00[i] = 0;
            tr.Words0A[0] = 0;
            tr.Words0A[1] = 0;
            for (int n = 0; n < 4; n++)
            {
                int r = ctx.Random.Next(0, 14);
                tr.Tension[n] = (short)(r + (n < 4 && st.Players[n].Control == PlayerControl.Human ? ctx.Difficulty * 2 : 0));
                tr.Bytes36[n] = 0;
            }
            for (int i = 0; i < 12; i++) tr.Bytes36[4 + i] = 0;
            for (int g = 0; g < 16; g++) tr.Words0A[2 + g] = 0;
        }

        bool random = st.Header.StartParameter == 0;
        int total = 0;
        for (int t = 0; t < 8; t++)
        {
            if (random) total += PlaceCapital(ctx, t, grid);
            else if (sites != null && t < sites.Count) PlaceSites(ctx, t, sites[t]);
        }
        if (random) Scatter(ctx, grid, total);
        PlaceBraves(ctx);
        AccumulateMountains(ctx);
        return st.Settlements.Count;
    }

    private static bool Land(WorldMap map, int x, int y) => !map.IsWater(x, y);

    // FUN_0002513a < 0x18 and sub-type 0 or 2..6: tiles that may hold a dwelling.
    private static bool SiteTerrain(WorldMap map, int x, int y)
    {
        int t = map.EffectiveType(x, y);
        if (t >= 0x18) return false;
        int k = t & 7;
        return (k > 1 && k < 7) || k == 0;
    }

    private static int PlaceCapital(NativeContext ctx, int t, byte[] grid)
    {
        var map = ctx.Map;
        int iter = 0, x = 0, y = 0;
        bool found = false;
        do
        {
            iter++;
            x = ctx.Random.Next(8, map.Width - 8);
            y = ctx.Random.Next(12, map.Height - 12);
            if (!Land(map, x, y) || (map.Raw(x, y) & 0x20) != 0) continue;
            ctx.NearestSettlement(x, y, -1, -1, out int dist);
            if (dist != 0 && dist >= 90 - (iter >> 2) && (dist > 7 || iter >= (8 - dist) * 1000)
                && (t > 1 || iter >= x * 8) && (grid[(x / 5) * GridHeight + y / 5] == 0 || iter > 9999))
                found = true;
        } while (!found && iter < 12000);
        if (!found) return 0;
        var tr = ctx.State.Tribes[t];
        tr.Bytes00[0] = (byte)x;
        tr.Bytes00[1] = (byte)y;
        int s = ctx.CreateSettlement(t + 4, x, y);
        if (s >= 0) ctx.State.Settlements[s].Flags |= 4;
        ctx.State.Reports.Data80922[t]++;
        grid[(x / 5) * GridHeight + y / 5] = 1;
        return 1;
    }

    private static void PlaceSites(NativeContext ctx, int t, IReadOnlyList<(int X, int Y)> list)
    {
        var map = ctx.Map;
        bool capital = true;
        foreach (var (sx, sy) in list)
        {
            if (sx < 1) break;
            int tries = 0, x, y;
            bool found = false;
            do
            {
                tries++;
                int a = ctx.Random.Next(-1, 1), b = ctx.Random.Next(-1, 1), c = ctx.Random.Next(-1, 1), d = ctx.Random.Next(-1, 1);
                x = sx + b + a;
                y = d + c + sy;
                if (!map.InBounds(x, y) || (map.FlagsAt(x, y) & 3) != 0 || !SiteTerrain(map, x, y)) continue;
                ctx.NearestSettlement(x, y, -1, -1, out int dist);
                int r = tries < 33 ? 3 : tries < 66 ? 2 : 1;
                if (r < dist) found = true;
            } while (!found && tries < 100);
            if (!found) continue;
            int s = ctx.CreateSettlement(t + 4, x, y);
            if (capital && s >= 0)
            {
                ctx.State.Settlements[s].Flags |= 4;
                capital = false;
            }
        }
    }

    private static void Scatter(NativeContext ctx, byte[] grid, int total)
    {
        var st = ctx.State;
        var map = ctx.Map;
        int tries = 0;
        var cand = new List<(int X, int Y)>();
        while (total < 270 && tries < 2160 && st.Settlements.Count < GameState.MaxSettlements)
        {
            int t;
            do t = ctx.Random.Next(0, 7);
            while (st.Reports.Data80922[t] == 0);
            int cx = st.Tribes[t].Bytes00[0] / 5, cy = st.Tribes[t].Bytes00[1] / 5;
            tries++;
            bool free = false;
            do
            {
                int d = ctx.Random.Next(0, 7);
                int nx = Directions.Dx8(d) + cx, ny = Directions.Dy8(d) + cy;
                if (nx < 0 || nx > GridWidth - 1 || ny < 0 || ny > GridHeight - 1) break;
                cx = nx;
                cy = ny;
                if (grid[cx * GridHeight + cy] == 0) free = true;
            } while (!free);
            if (!free) continue;

            cand.Clear();
            int bx = cx * 5, by = cy * 5;
            for (int y = by + 1; y < by + 4; y++)
            for (int x = bx + 1; x < bx + 4; x++)
            {
                if (!map.InBounds(x, y) || (map.FlagsAt(x, y) & 3) != 0 || !SiteTerrain(map, x, y)) continue;
                bool crowded = false;
                for (int k = 0; k < 9 && !crowded; k++)
                    if ((map.FlagsAt(x + Directions.Dx8(k), y + Directions.Dy8(k)) & 3) != 0) crowded = true;
                if (!crowded) cand.Add((x, y));
            }
            if (cand.Count != 0)
            {
                var (px, py) = cand[ctx.Random.Next(0, cand.Count - 1)];
                int near = ctx.NearestSettlement(px, py, -1, -1, out _);
                ctx.CreateSettlement((int)st.Settlements[near].Owner, px, py);
            }
            grid[cx * GridHeight + cy] = 1;
            total++;
        }
    }

    private static void PlaceBraves(NativeContext ctx)
    {
        var st = ctx.State;
        var map = ctx.Map;
        for (int i = 0; i < st.Settlements.Count; i++)
        {
            var s = st.Settlements[i];
            int area = map.Area(s.X, s.Y);
            int tries = 0, x, y;
            bool ok;
            do
            {
                x = ctx.Random.Next(-2, 2) + s.X;
                y = ctx.Random.Next(-2, 2) + s.Y;
                ok = map.InBounds(x, y);
                if (ok)
                {
                    if (map.Area(x, y) != area) ok = false;
                    if (map.IsWater(x, y)) ok = false;
                    if ((map.FlagsAt(x, y) & 3) != 0) ok = false;
                }
                tries++;
            } while (!ok && tries < 100);
            if (!ok) continue;
            int u = ctx.CreateUnit(UnitType.Braves, (int)s.Owner, x, y);
            if (u >= 0) st.Units[u].Home = (byte)i;
        }
    }

    private static void AccumulateMountains(NativeContext ctx)
    {
        var st = ctx.State;
        foreach (var s in st.Settlements)
        {
            var tr = st.Tribes[ctx.TribeOf(s)];
            for (int y = s.Y - 2; y <= s.Y + 2; y++)
            for (int x = s.X - 2; x <= s.X + 2; x++)
                if (ctx.Map.InBounds(x, y) && ctx.Map.EffectiveType(x, y) == 0x1B)
                    tr.Words0A[1] = (short)(tr.Words0A[1] + tr.Bytes00[2]);
        }
    }
}
