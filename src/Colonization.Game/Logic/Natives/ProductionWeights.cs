using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Natives;

/// <summary>Per-goods demand (0x8272A) and supply (0x8274A) weights of a native settlement.</summary>
public sealed record SettlementEconomy(int[] Demand, int[] Supply)
{
    /// <summary>Goods with the highest supply weight; ties pick the highest index (stable ascending bubble sort).</summary>
    public int MostSupplied()
    {
        int best = 0;
        for (int g = 1; g < Supply.Length; g++)
            if (Supply[g] >= Supply[best]) best = g;
        return best;
    }

    /// <summary>Goods with the highest demand weight (ties pick the highest index).</summary>
    public int MostDemanded()
    {
        int best = 0;
        for (int g = 1; g < Demand.Length; g++)
            if (Demand[g] >= Demand[best]) best = g;
        return best;
    }
}

/// <summary>FUN_0005849e (hunk89): what a native settlement produces and wants, from the 5×5 terrain around it.</summary>
public static class ProductionWeights
{
    public static SettlementEconomy Compute(NativeContext ctx, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        var map = ctx.Map;
        int tribe = ctx.TribeOf(s);
        var tr = ctx.State.Tribes[tribe];
        int sx = s.X, sy = s.Y;

        var mark = new bool[25];
        foreach (var c in ctx.State.Colonies)
        {
            for (int dy = 0; dy < 5; dy++)
            for (int dx = 0; dx < 5; dx++)
            {
                int rx = dx + sx - c.X, ry = dy + sy - c.Y;
                // Original quirk: the bounds test is applied to the colony-relative offset, not a map position.
                if (!map.InBounds(rx - 2, ry - 2)) continue;
                if (rx < 0 || ry < 0 || rx >= 5 || ry >= 5) continue;
                if ((dx == 2 && dy == 2) || ColonyWorker(c, dx, dy) >= 0) mark[dy * 5 + dx] = true;
            }
        }

        int mtn = 0, hills = 0, c1c = 0, c18 = 0, c1a = 0, c1e = 0, c20 = 0, c22 = 0, c24 = 0, c4 = 0;
        int food = 0, wa = 0;
        int level = tr.Level;
        for (int y = sy - 2; y <= sy + 2; y++)
        for (int x = sx - 2; x <= sx + 2; x++)
        {
            if (!map.InBounds(x, y) || mark[(y - sy + 2) * 5 + x - sx + 2]) continue;
            int t = map.EffectiveType(x, y);
            if (t == TerrainCodes.Mountains) mtn++;
            else if (t == TerrainCodes.HillsType) hills++;
            else if (t == TerrainCodes.Arctic) c1c += 4;
            else if (t >= 8 && t < 0x18)
            {
                food++;
                int fbase = t < 16 ? t - 8 : t - 16;
                if (fbase >= 3)
                {
                    c1a++;
                    c4++;
                    if (fbase == 5) c1e += 2;
                    else if (fbase == 4) c22 += 2;
                    else if (fbase == 3) c20 += 2;
                }
                else
                {
                    c18++;
                    c1c += 2;
                }
            }
            else if (t == TerrainCodes.Ocean || t == TerrainCodes.SeaLane)
            {
                wa += level + 1;
                while (wa >= 3)
                {
                    food += 2;
                    wa -= 3;
                }
            }
            else if (t < 8)
            {
                switch (t)
                {
                    case 5: c1e += 4; break;
                    case 7: c1e += 2; break;
                    case 4: c22 += 4; break;
                    case 6: c22 += 2; break;
                    case 3: c20 += 4; break;
                    case 0: c24 += 2; break;
                    case 2: c20 += 1; food += 2; break;
                }
                if (t > 1)
                {
                    food += 2;
                    if (t < 6)
                    {
                        food++;
                        if ((t & 4) != 0) c4 += 2;
                        else c1c += 2;
                    }
                    else c24 += 1;
                }
                else if (t == 1) c4 += 4;
                else c1c += 3;
            }
        }

        var d = new int[16];
        var w = new int[16];
        int pop = s.Population;
        int p = pop + 1;
        int L = level;
        int count = ctx.State.Reports.Data80922[tribe];
        w[0] = food * (p + L) / (7 - L);
        d[0] = (p * p * 4) >> (L > 1 ? 1 : 0);
        if (L > 1) w[7] = mtn * (L > 2 ? 8 : 4) + tr.Words0A[1] / Math.Max(count, 1);
        if (L != 0) w[6] = c24 + mtn + hills * 2;
        w[4] = ((c1a >> 1) + c18 * 2) / (L + 1);
        w[12] = ((w[4] + L) * 2 / 4) * 2;
        w[3] = c20;
        w[2] = c22;
        w[1] = c1e;
        d[11] = c1c + (c4 >> 1) + (p + L) * p;
        w[11] = ((L + w[3]) * 2 / 4) * 2;
        d[3] = c4 + w[11];
        d[2] = c1c * 2 + (6 - L) * p + 5;
        d[10] = p * 4 + (5 - L) * 2 + 4;
        d[12] = w[4] + c1c * 8;
        d[9] = c4 * 2 + L * 8 + p * 4;
        d[13] = (pop + 4) * (L + 2) + 8;
        d[14] = NativeContext.Asl16(L * p, (c1c >> 1) + 1);
        w[15] = 0;
        d[15] = (7 - (sbyte)tr.Bytes00[7] - L) * 4;
        w[8] = tr.Words0A[0] / ((count >> 1) + 1);
        d[8] = (9 - (sbyte)tr.Bytes00[8] - L) * 4;

        for (int g = 0; g < 16; g++) d[g] = Math.Clamp(d[g], 0, 50);
        if (s.IsCapital)
        {
            for (int g = 0; g < 8; g++) d[g] *= 2;
            for (int g = 13; g < 16; g++) d[g] += d[g] >> 1;
            for (int g = 7; g < 16; g++) w[g] *= 2;
        }

        for (int g = 0; g < 16; g++)
        {
            int ow = w[g], od = d[g];
            int stock = tr.Words0A[2 + g];
            if (stock > 0) d[g] -= (stock + 50) / 100 * 2;
            else if (stock < 0) w[g] += (stock + 50) / 100 * 2;
            int ww = w[g], dd = d[g];
            w[g] = Math.Max(ww - (dd >> 1), ow > 0 ? 1 : 0);
            d[g] = Math.Max(dd - (ww >> 1), od > 0 ? 1 : 0);
        }
        return new SettlementEconomy(d, w);
    }

    // The colony worker on the Dx20 ring position (dx − 2, dy − 2), or −1.
    private static int ColonyWorker(Colony c, int dx, int dy)
    {
        for (int i = 0; i < 20; i++)
            if (Directions.Dx20(i) == dx - 2 && Directions.Dy20(i) == dy - 2)
                return (sbyte)c.TileWorkers[i];
        return -1;
    }
}
