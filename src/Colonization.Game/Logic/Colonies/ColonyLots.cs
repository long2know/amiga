using Colonization.Game.Rules;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Colonies;

/// <summary>Building lots of a colony and the building/job tables of hunk95 (0x78284, 0x78289, 0x7831f).</summary>
public static class ColonyLots
{
    public const int LotCount = 15;

    /// <summary>0x78284: number of lots of each size class.</summary>
    public static ReadOnlySpan<byte> ClassCounts => [7, 4, 2, 1, 1];
    /// <summary>0x78289: first lot of each size class.</summary>
    public static ReadOnlySpan<byte> ClassStarts => [0, 7, 11, 13, 14];

    /// <summary>0x7831f (FUN_0004e620): the job worked inside each building, -1 when none.</summary>
    public static ReadOnlySpan<sbyte> BuildingJob =>
    [
        21, 21, 21, 15, 15, 15, -1, -1, -1, 17, 17, 17, 18, 18, 18, -1, -1, -1, -1, -1, -1, 11, 11, 11, 10, 10, 10, 9, 9,
        9, 17, 17, 12, 12, 12, 13, 13, 16, 16, 14, 14, 14,
    ];

    /// <summary>0x825a8: size class of lot <paramref name="lot"/>.</summary>
    public static int LotClass(int lot)
    {
        for (int k = ClassStarts.Length - 1; k >= 0; k--)
            if (lot >= ClassStarts[k]) return k;
        return 0;
    }

    /// <summary>FUN_0004e620: job of building <paramref name="b"/>.</summary>
    public static int JobOf(int b) => b >= 0 && b < BuildingJob.Length ? BuildingJob[b] : -1;

    /// <summary>FUN_0004e5ec: first level of the building chain of <paramref name="b"/>.</summary>
    public static int Root(GameRules rules, int b)
    {
        for (int guard = 0; b >= 0 && guard < 8 && rules.Buildings[b].Previous >= 0; guard++) b = rules.Buildings[b].Previous;
        return b;
    }

    /// <summary>
    /// FUN_00065472: which building stands on each of the 15 lots (-1 = empty). The lots of each size class are
    /// shuffled with the random generator reseeded from the colony position (FUN_0004e5b6), so a colony always looks
    /// the same; every building family (Group) is given the next lot of its class. The original reseeds the global
    /// generator; the port uses a private generator with the same seed so the game sequence is unaffected.
    /// </summary>
    public static int[] Lots(GameRules rules, Colony c, int long826C2)
    {
        var rng = new GameRandom();
        rng.SeedFrom((short)(c.Y * 256 + c.X + (short)long826C2));
        var perm = new int[LotCount + 8];
        Array.Fill(perm, -1);
        for (int s = 0; s < LotCount; s++)
        {
            int k = LotClass(s), start = ClassStarts[k], size = ClassCounts[k];
            for (int guard = 0; guard < 1000; guard++)
            {
                int r = rng.Next(0, size - 1);
                // rand()·n/0x7FFF can reach n; such an index lands on the next class (or past the table) as in the original.
                if (start + r < perm.Length && perm[start + r] < 0)
                {
                    perm[start + r] = s;
                    break;
                }
            }
        }

        var familySlot = new int[32];
        Array.Fill(familySlot, -1);
        var counters = new int[5];
        for (int b = 0; b < rules.Buildings.Count && b < 42; b++)
        {
            var info = rules.Buildings[b];
            int g = info.Group, k = Math.Clamp((int)info.LayoutSize, 0, 4);
            if (g < 0 || g >= familySlot.Length || familySlot[g] >= 0) continue;
            familySlot[g] = ClassStarts[k] + counters[k]++;
        }

        var lots = new int[LotCount];
        Array.Fill(lots, -1);
        for (int b = 0; b < rules.Buildings.Count && b < 42; b++)
        {
            if (b != 0 && !c.HasBuilding((Building)b)) continue;
            int g = rules.Buildings[b].Group;
            if (g < 0 || g >= familySlot.Length || familySlot[g] < 0) continue;
            int slot = familySlot[g];
            int lot = slot < perm.Length ? perm[slot] : -1;
            if (lot >= 0 && lot < LotCount) lots[lot] = b;
        }
        return lots;
    }
}
