using Colonization.Game.Logic.Colonies;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Ai;

/// <summary>hunk83 0x45FC8..0x466FF: the small evaluation routines of the computer players.</summary>
public static class AiAssessment
{
    /// <summary>
    /// FUN_00045fc8(n): how many more colonies the nation wants (0 when 48 colonies exist; 8 without colonies or
    /// without a colony that still has room to grow). The colonists per colony (0x806B4 − colonies) divided by
    /// 4 − leader trait, pulled half-way towards half the ship holds (0x806BC), minus a penalty for small
    /// average colonies (0x80742 below 7 − 3 × trait).
    /// </summary>
    public static int ColonyDemand(AiContext c, int n)
    {
        var r = c.Reports;
        int colonies = r.ColoniesPerNation[n];
        if (c.State.Colonies.Count >= GameState.MaxColonies) return 0;
        if (colonies == 0 || c.Ai.GrowingColonies[n] == 0) return 8;
        int trait = c.Trait1(n);
        short v = (short)((short)(r.PerNation806AC[2][n] - colonies) / (short)(4 - trait));
        short h = (short)(r.PerNation806AC[4][n] >> 1);
        if (h < v) v = (short)(v - ((short)(v - h + 1) >> 1));
        else if (v < h) v = (short)(((short)(h - v + 1) >> 1) + v);
        short t = (short)(trait * -3 + 7);
        if (r.Words80742[n] < t) v = (short)(v - (t - r.Words80742[n] + 1) * colonies);
        return v < 0 ? 0 : v;
    }

    /// <summary>
    /// FUN_00046098(n, area): attractiveness of a land area: the sign of (0x80D82[area]/12 − colonies there,
    /// natives 0x80772 included), +2 when no European colony is there, +4 when the nation has none there.
    /// </summary>
    public static int AreaValue(AiContext c, int n, int area)
    {
        if (area < 0) return 0;
        var r = c.Reports;
        int u = r.Data80772[area];
        for (int k = 0; k < 4; k++) u += r.Data807C2[k * 16 + area];
        u = (ushort)u;
        int d = (short)(c.State.Tail.Words80D82[area] / 12 - u);
        int s = d >= 1 ? 1 : d < 0 ? -1 : 0;
        if (u == r.Data80772[area]) s += 2;
        if (r.Data807C2[n * 16 + area] == 0) s += 4;
        return s;
    }

    /// <summary>
    /// FUN_0004612a(n, unit, area): the unit's suitability for founding (≤ 0): distance to the nearest own colony
    /// in the area (/5 − 1, or 2 when none), +2 pioneers, −2 soldiers, −3 dragoons, −2 colonists (−4 experts,
    /// −20 converts), plus (turn − last founding turn)/16 while more colonies are wanted.
    /// </summary>
    public static int FounderValue(AiContext c, int n, int unit, int area)
    {
        int s = 0;
        var u = c.Unit(unit);
        if (c.Reports.ColoniesPerNation[n] != 0)
        {
            int col = c.Natives.NearestColony(u.X, u.Y, n, area, out int dist);
            c.Ai.LastDistance = dist;
            s = col < 0 ? 2 : (short)dist / 5 - 1;
        }
        switch (u.Type)
        {
            case UnitType.Pioneer: s += 2; break;
            case UnitType.Soldier: s -= 2; break;
            case UnitType.Dragoon: s -= 3; break;
            case UnitType.Colonist:
                s -= ColonyTables.IsExpert((byte)u.Specialty) ? 4 : 2;
                if ((byte)u.Specialty == 0x1B) s -= 20;
                break;
        }
        if (ColonyDemand(c, n) != 0) s = ((short)(c.Header.Turn - c.Nation(n).Word46) >> 4) + s;
        return s > 0 ? 0 : (short)s;
    }

    /// <summary>FUN_00046218(n, unit): <see cref="ColonyDemand"/> + <see cref="AreaValue"/> + <see cref="FounderValue"/>.</summary>
    public static int SettleValue(AiContext c, int n, int unit)
    {
        int area = c.UnitArea(unit);
        int sum = FounderValue(c, n, unit, area) + AreaValue(c, n, area) + ColonyDemand(c, n);
        return sum is > short.MaxValue or < short.MinValue ? 0 : sum;
    }

    /// <summary>FUN_0004627c(unit): the highest unit type with AI flag 0x40 in the rest of the stack, else -1.</summary>
    public static int BestFlagged(AiContext c, int unit)
    {
        int best = -1;
        for (int i = unit; i >= 0; i = c.Stacks.Next(i))
            if (((byte)c.TypeInfo(c.Unit(i)).Flags & 0x40) != 0 &&
                (best < 0 || (byte)c.Unit(best).Type < (byte)c.Unit(i).Type))
                best = i;
        return best;
    }

    /// <summary>
    /// FUN_000462e2(n, x, y, explore, artillery): the best of the 9 tiles around (x, y) (8 = stay) for a land unit
    /// to stand on: free tiles or a lone own unit of the other kind (artillery vs not); the score is the terrain
    /// defence bonus plus, when exploring, for each free land neighbour not owned by a human at war with us,
    /// 16 × <see cref="AreaValue"/> of the tile's area + the neighbour's visibility nibble.
    /// </summary>
    public static int BestStandingTile(AiContext c, int n, int x, int y, bool explore, bool artillery)
    {
        short best = -1;
        int dir = 8;
        var map = c.Map;
        for (int d = 0; d <= 8; d++)
        {
            int tx = Directions.Dx8(d) + x, ty = Directions.Dy8(d) + y;
            bool free = false;
            int occ = Units.TileOwners.Occupant(map, tx, ty);
            if (occ < 0) free = true;
            else if (TileQueries.SettlementOwner(map, tx, ty) < 0 && occ == n)
            {
                int top = c.Stacks.At(tx, ty);
                if (c.StackCount(top, 2) == 1 && ((c.Unit(top).Type == UnitType.Artillery) != artillery)) free = true;
            }
            if (!map.InBounds(tx, ty) || map.IsWater(tx, ty) || (d != 8 && !free)) continue;
            short score = (byte)c.Rules.Terrain[map.EffectiveType(tx, ty)].DefenseBonus;
            for (int k = 0; k < 8; k++)
            {
                int nx = Directions.Dx8(k) + tx, ny = Directions.Dy8(k) + ty;
                if (!map.InBounds(nx, ny) || map.IsWater(nx, ny)) continue;
                if (Units.TileOwners.UnitOwner(map, nx, ny) >= 0) continue;
                int o = (sbyte)map.Owner(nx, ny);
                if (o >= 0 && o < 4 && c.IsHuman(o) && (c.Relation(n, o) & 0x40) != 0) continue;
                if (explore)
                {
                    int vis = map.VisibilityAt(nx, ny);
                    int area = map.LandArea(tx, ty);
                    score = (short)(AreaValue(c, n, area) * 16 + (vis & 0xF) + score);
                }
            }
            if (best < score)
            {
                best = score;
                dir = d;
            }
        }
        return dir;
    }

    /// <summary>
    /// FUN_00046508(n, other, natives, unit): <paramref name="other"/> if it is a European nation, or a tribe that
    /// is hostile (tension &gt; 0x4A, or the native unit's home village alarm toward us &gt; 0x7F) when natives
    /// count; else -1.
    /// </summary>
    public static int Enemy(AiContext c, int n, int other, bool natives, int unit)
    {
        if (other <= 3) return other;
        if (!natives) return -1;
        bool hostile = c.Natives.Tension(other - 4, n) > 0x4A;
        if (unit >= 0)
        {
            int home = (sbyte)c.Unit(unit).Home;
            if (home >= 0 && home < c.State.Settlements.Count && c.State.Settlements[home].Alarm[n] > 0x7F) hostile = true;
        }
        return hostile ? other : -1;
    }

    /// <summary>
    /// FUN_0004658c(x, y, n, natives): an enemy (<see cref="Enemy"/>) next to (x, y) on the same kind of surface:
    /// a unit's owner (at sea only when the stack has an armed ship) or a settlement's owner. 0x825A6 keeps the
    /// first settlement owner found.
    /// </summary>
    public static int EnemyNear(AiContext c, int x, int y, int n, bool natives)
    {
        int res = -1;
        var map = c.Map;
        bool water = map.IsWater(x, y);
        c.Ai.NeighbourNation = -1;
        for (int d = 0; d < 8 && res < 0; d++)
        {
            int nx = Directions.Dx8(d) + x, ny = Directions.Dy8(d) + y;
            if (map.IsWater(nx, ny) != water) continue;
            int o = Units.TileOwners.UnitOwner(map, nx, ny);
            if (o >= 0 && o != n)
            {
                int top = o < 4 ? -1 : c.Stacks.At(nx, ny);
                res = Enemy(c, n, o, natives, top);
                if (res >= 0 && water)
                {
                    bool armed = false;
                    for (int i = c.Stacks.At(nx, ny); i >= 0; i = c.Stacks.Next(i))
                        if (AiContext.IsShip(c.Unit(i).Type) && c.TypeInfo(c.Unit(i)).Attack != 0) armed = true;
                    if (!armed) res = -1;
                }
            }
            int so = TileQueries.SettlementOwner(map, nx, ny);
            if (so >= 0 && so != n)
            {
                res = Enemy(c, n, so, natives, -1);
                if (res < 4 && c.Ai.NeighbourNation < 0) c.Ai.NeighbourNation = (short)res;
            }
        }
        return res;
    }
}
