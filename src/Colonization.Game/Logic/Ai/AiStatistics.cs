using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Ai;

/// <summary>
/// hunk36 FUN_00027d44(n): recounts the per-nation report counters the computer players (and the reports) read.
/// Byte counters saturate at 255 (hunk36_start). Per nation n: 0x806A4 units, 0x806A8 colonies, 0x806AC
/// colonists (type 0), 0x806B0 colonists in colonies (population), 0x806B4 population + units standing in colonies,
/// 0x806B8 land defence strength, 0x806BC ship holds, 0x806C0 ships, 0x806C4 (word) land attack strength,
/// 0x806CC armed ships, 0x806D4 attack strength outside friendly settlements, 0x806D8 + n*19 units per type,
/// 0x8074A ships at the Europe entry columns, 0x8074E land units in the Europe column, 0x80742 average
/// colony size, and per land area (n*16 + area): 0x80782 units, 0x807C2 colonies, 0x80802 colonists + units in
/// colonies, 0x80842 defence, 0x80882 attack, 0x808C2 field attack. 0x80902[area] (all nations) gets
/// 1 settlement, 2 foreign European unit, 4 foreign colony, 8 own fortified unit in the open.
/// </summary>
public static class AiStatistics
{
    private static void Add(byte[] a, int i, int v)
    {
        int s = (short)(v + a[i]);
        a[i] = (byte)(s > 0xFE ? 0xFF : s);
    }

    /// <summary>Byte <paramref name="i"/> of the big-endian word table at 0x80752 (read bytewise here).</summary>
    internal static int Byte80752(GameState s, int i)
    {
        short w = s.Tail.Words80752[i >> 1];
        return (i & 1) == 0 ? (byte)(w >> 8) : (byte)w;
    }

    public static void Recompute(AiContext c, int n)
    {
        var r = c.Reports;
        var s = c.State;
        var map = c.Map;
        var pn = r.PerNation806AC;
        r.UnitsPerNation[n] = 0;
        r.ColoniesPerNation[n] = 0;
        foreach (var a in pn) a[n] = 0;
        r.Data806CC[n] = 0;
        r.Words806C4[n] = 0;
        r.Data806D4[n] = 0;
        for (int i = 0; i < 0x13; i++) r.Data806D8[n * 0x13 + i] = 0;
        c.Ai.ShipsAtEntry[n] = 0;
        c.Ai.UnitsInEurope[n] = 0;
        r.Words80742[n] = 0;
        Array.Clear(r.Data80902);
        int b = n * 16;
        foreach (var a in new[] { r.Data80782, r.Data807C2, r.Data80802, r.Data80842, r.Data80882, r.Data808C2 })
            Array.Clear(a, b, 16);

        for (int i = 0; i < s.Units.Count; i++)
        {
            var u = s.Units[i];
            int area = c.UnitArea(i);
            int t = (byte)u.Type;
            if ((u.NationByte & 0x0F) == n)
            {
                if (t < 0x13) Add(r.Data806D8, n * 0x13 + t, 1);
                bool ship = AiContext.IsShip(u.Type);
                if (!ship)
                {
                    if ((byte)(n + 'x') == u.X) c.Ai.UnitsInEurope[n]++;
                    if ((byte)c.TypeInfo(u).Defense > 1 && u.Orders is UnitOrders.Fortify or UnitOrders.Fortified &&
                        Units.TileOwners.ColonyOwner(map, u.X, u.Y) < 0 && area >= 0)
                        r.Data80902[area] |= 8;
                }
                else
                {
                    if ((byte)(n + 'p') == u.X) c.Ai.ShipsAtEntry[n]++;
                    if (u.X == (byte)(n + 't')) c.Ai.ShipsAtEntry[n]++;
                    Add(pn[4], n, (byte)c.TypeInfo(u).Holds);
                    Add(pn[5], n, 1);
                    if (c.TypeInfo(u).Attack != 0) r.Data806CC[n]++;
                }
                if ((sbyte)u.Home < 0) u.Home = (byte)c.Shared.ColonyAt(u.X, u.Y);
                r.UnitsPerNation[n]++;
                if (area >= 0) r.Data80782[b + area]++;
                if (u.Type == UnitType.Colonist) pn[0][n]++;
                if (Colonies.ColonyTables.JobOfUnitType(t) >= 0)
                {
                    Add(pn[2], n, 1);
                    if (area >= 0) Add(r.Data80802, b + area, 1);
                }
                if (ship) continue;
                int def = c.Strength(i, false);
                Add(pn[3], n, def);
                if (area >= 0) Add(r.Data80842, b + area, def);
                int att = c.Strength(i, true);
                r.Words806C4[n] = (short)(r.Words806C4[n] + att);
                if (area >= 0) Add(r.Data80882, b + area, att);
                if (TileQueries.SettlementOwner(map, u.X, u.Y) >= 0)
                {
                    if (n < 4 && c.IsHuman(n)) continue;
                    if (u.Byte07 is 0x41 or 0x47) continue;
                }
                Add(r.Data806D4, n, att);
                if (area >= 0) Add(r.Data808C2, b + area, att);
            }
            else if (area >= 0 && (u.NationByte & 0x0F) < 4)
                r.Data80902[area] |= 2;
        }

        c.Ai.PrivateerThreatened = 0;
        c.Ai.PrivateerPopulation = 0;
        c.Ai.ThreatenedColonies = 0;
        c.Ai.ThreatenedPopulation = 0;
        for (int k = 0; k < s.Colonies.Count; k++)
        {
            var col = s.Colonies[k];
            int area = map.LandArea(col.X, col.Y);
            if ((int)col.Owner != n)
            {
                if (area >= 0) r.Data80902[area] |= 4;
                continue;
            }
            r.ColoniesPerNation[n]++;
            r.Words80742[n] = (short)(r.Words80742[n] + (sbyte)col.Population);
            Add(pn[2], n, (sbyte)col.Population);
            Add(pn[1], n, (sbyte)col.Population);
            if (area >= 0)
            {
                r.Data807C2[b + area]++;
                Add(r.Data80802, b + area, (sbyte)col.Population);
            }
            col.Byte1B &= 0xFC;
            for (int dy = -5; dy < 6; dy++)
                for (int dx = -5; dx < 6; dx++)
                {
                    int x = col.X + dx, y = col.Y + dy;
                    if (!map.InBounds(x, y)) continue;
                    int top = c.Stacks.At(x, y);
                    if (top < 0 || (c.Unit(top).NationByte & 0x0F) == n) continue;
                    for (int i = top; i >= 0; i = c.Stacks.Next(i))
                    {
                        var u = c.Unit(i);
                        if (!AiContext.IsShip(u.Type) || c.TypeInfo(u).Attack == 0) continue;
                        int cost = c.Path.PathCost(col.X, col.Y, x, y, true, 8);
                        if (cost >= 0 && cost < 6) col.Byte1B |= (byte)((u.Type == UnitType.Frigate ? 1 : 0) + 1);
                    }
                }
            if ((col.Byte1B & 2) != 0)
            {
                c.Ai.ThreatenedColonies++;
                c.Ai.ThreatenedPopulation = (short)(c.Ai.ThreatenedPopulation + (sbyte)col.Population);
            }
            if ((col.Byte1B & 1) != 0)
            {
                c.Ai.PrivateerThreatened++;
                c.Ai.PrivateerPopulation = (short)(c.Ai.PrivateerPopulation + (sbyte)col.Population);
            }
        }
        foreach (var st in s.Settlements)
        {
            int area = map.LandArea(st.X, st.Y);
            if (area >= 0) r.Data80902[area] |= 1;
        }
        for (int a = 0; a < 16; a++)
            if (Byte80752(s, a) > 7 && r.Data807C2[b + a] == 0) c.Ai.EmptyAreas++;
        if (r.ColoniesPerNation[n] != 0)
            r.Words80742[n] = (short)(r.Words80742[n] / r.ColoniesPerNation[n]);
    }
}
