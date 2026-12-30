using Colonization.Game.State;

namespace Colonization.Game.Logic.Colonies;

/// <summary>
/// FUN_00065346: at every full colony-screen redraw (FUN_000680c8, also on opening, FUN_0006c44a) the residents are
/// reordered by occupation (+0x20, ascending) with the routine FUN_000137ec. Specialties (+0x40), training timers
/// (FUN_0004ddfe / FUN_0004de38), the tile assignments (+0x70) and the selected colonist (0x826BC) follow.
/// </summary>
public static class ColonistOrder
{
    /// <summary>Sorts the residents of <paramref name="c"/>; returns the new index of <paramref name="selected"/>.</summary>
    public static int Sort(Colony c, int selected)
    {
        int n = c.Population;
        if (n < 2) return selected;
        var idx = new byte[n];
        var spec = new byte[n];
        var timers = new byte[n];
        var keys = new byte[n];
        for (int i = 0; i < n; i++)
        {
            idx[i] = (byte)i;
            spec[i] = c.Specialties[i];
            timers[i] = (byte)ColonyContext.Timer(c, i);
            keys[i] = c.Occupations[i];
        }
        SortByKey(idx, keys, n);
        var newPos = new byte[n];
        for (int i = 0; i < n; i++) newPos[idx[i]] = (byte)i;
        for (int i = 0; i < n; i++)
        {
            c.Specialties[newPos[i]] = spec[i];
            c.Occupations[i] = keys[i];
            ColonyContext.SetTimer(c, newPos[i], timers[i]);
        }
        // 0x65432 reads local_60[0x826BC] unconditionally; indices past the residents (units on the tile) are
        // left as they are instead of picking up stack garbage.
        if (selected >= 0 && selected < n) selected = newPos[selected];
        for (int s = 0; s < c.TileWorkers.Length; s++)
        {
            sbyte w = (sbyte)c.TileWorkers[s];
            if (w >= 0 && w < n) c.TileWorkers[s] = newPos[w];
        }
        return selected;
    }

    /// <summary>
    /// FUN_000137ec(a0 = items, a1 = keys, d0 = count): repeatedly takes the first element whose key is greater than
    /// the next one out of both arrays and re-inserts it just after the first remaining key greater than its own
    /// (or at the end); stops when the keys are in ascending (unsigned) order.
    /// </summary>
    public static void SortByKey(byte[] items, byte[] keys, int n)
    {
        bool again = true;
        while (again)
        {
            again = false;
            for (int i = 0; i < n - 1 && !again; i++)
            {
                byte k = keys[i];
                if (k <= keys[i + 1]) continue;
                byte v = items[i];
                int len = n - i - 1;
                Array.Copy(keys, i + 1, keys, i, len);
                Array.Copy(items, i + 1, items, i, len);
                int j = 0;
                bool found = false;
                while (j < n - 1 && !found)
                {
                    found = k < keys[j];
                    j++;
                }
                len = n - j - 1;
                if (len > 0)
                {
                    Array.Copy(keys, j, keys, j + 1, len);
                    Array.Copy(items, j, items, j + 1, len);
                }
                keys[j] = k;
                items[j] = v;
                again = true;
            }
        }
    }
}
