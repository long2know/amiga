namespace Colonization.Game.World;

/// <summary>
/// hunk53_start (0x31960): labels 8-connected water and land regions into layer 2's low nibble.
/// Water is labelled first (pass 1), then land (pass 0). Labels 1..15 are kept, larger provisional labels are
/// compacted into free slots; when no slot is left the region gets 15 and the pass's bit is set in the result.
/// Land regions touching the first or last map row start at provisional label 17 so they never claim a
/// small label directly. Tiles that get no label (other pass, outside the map) keep their previous layer-2 byte.
/// </summary>
public static class AreaLabeler
{
    private const int CountSlots = 0x3FF0;
    private const int SearchLimit = 0x3FF2;

    /// <summary>Runs the labelling. <paramref name="landCounts"/> receives counts[0..15] of the land pass
    /// (global 0x80D82: tiles per land area). Returns the overflow mask (bit 1 water, bit 0 land).</summary>
    public static int Label(WorldMap map, short[] landCounts)
    {
        int w = map.Width, h = map.Height;
        int result = 0;
        var counts = new short[SearchLimit + 1];
        var grid = new short[w * h + 1];

        for (int pass = 1; pass >= 0; pass--)
        {
            Array.Clear(counts);
            Array.Clear(grid);
            int cur = 0, next = 0;
            bool prevMatched = false;
            for (int y = 1; y < h - 1; y++)
            {
                // cur/prevMatched deliberately carry over from the end of one row to the start of the next.
                for (int x = w - 2; x >= 1; x--)
                {
                    if (!map.InBounds(x, y) || (map.IsWater(x, y) ? 1 : 0) != pass)
                    {
                        cur = 0;
                        prevMatched = false;
                        continue;
                    }
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int l = grid[(y - 1) * w + x + dx];
                        if (l == 0) continue;
                        if (cur != 0 && l != cur)
                        {
                            int lo = Math.Min(l, cur), hi = Math.Max(l, cur);
                            counts[lo] += counts[hi];
                            counts[hi] = 0;
                            for (int yy = 1; yy <= y; yy++)
                                for (int xx = 1; xx <= w; xx++)
                                {
                                    int i = yy * w + xx;
                                    if (i < grid.Length && grid[i] == hi) grid[i] = (short)lo;
                                }
                            l = lo;
                        }
                        cur = l;
                    }
                    if (cur == 0)
                    {
                        if (!prevMatched)
                        {
                            int s = (y == 1 || y == h - 2) && pass == 0 ? 16 : 0;
                            do s++; while (counts[s] != 0 && s < SearchLimit);
                            next = s >= CountSlots ? CountSlots - 1 : s;
                        }
                        cur = next;
                    }
                    grid[y * w + x] = (short)cur;
                    counts[cur]++;
                    prevMatched = true;
                }
            }

            for (int i = 0; i < w * h; i++)
            {
                int v = grid[i];
                if (v == 0) continue;
                if (v > 15)
                {
                    int c = counts[v];
                    if (c <= 0)
                        v = -c;
                    else
                    {
                        int f = 1;
                        while (counts[f] != 0) f++;
                        if (f <= 15)
                        {
                            counts[f] = counts[v];
                            counts[v] = (short)-f;
                            v = f;
                        }
                        else
                        {
                            result |= 1 << pass;
                            v = 15;
                        }
                    }
                    grid[i] = (short)v;
                }
                map.Areas[i] = (byte)v;
            }
        }
        Array.Copy(counts, landCounts, Math.Min(16, landCounts.Length));
        return result;
    }
}
