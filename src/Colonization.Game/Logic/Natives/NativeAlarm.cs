using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Natives;

/// <summary>Tribe tension, per-settlement alarm, mission burning and military pressure (hunk90).</summary>
public static class NativeAlarm
{
    /// <summary>
    /// FUN_0005b4ae(tribe, nation, delta, reason): change tribe tension (clamped 0..100). Positive changes are halved for
    /// France and again with Pocahontas. At 100 the tribe may burn the nation's missions. When the tension band (T/5)
    /// drops, the alarm of every settlement of the tribe is capped. Returns the new tension.
    /// </summary>
    public static int AddTension(NativeContext ctx, int tribe, int nation, int delta)
    {
        if (tribe < 0 || tribe >= GameState.TribeCount || nation < 0 || nation >= GameState.PlayerCount)
            return 0;
        var t = ctx.State.Tribes[tribe];
        int old = Math.Clamp((int)t.Tension[nation], 0, 100);
        int oldAtt = NativeContext.Attitude(old);
        if (nation == (int)Nation.France && delta > 0) delta >>= 1;
        if (ctx.HasFather(nation, FoundingFather.Pocahontas) && delta > 0) delta >>= 1;

        int now = Math.Clamp(t.Tension[nation] + delta, 0, 100);
        t.Tension[nation] = (short)now;
        int newAtt = NativeContext.Attitude(now);
        int tribeNation = tribe + 4;
        if (delta < 0)
        {
            ctx.ClearRelationBits(tribeNation, nation, 4);
            if (now < 75) ctx.ClearRelationBits(tribeNation, nation, 2);
        }

        if (now >= 100)
        {
            if ((ctx.Relation(tribeNation, nation) & 0x40) != 0)
            {
                int r = ctx.Random.Next(0, 10);
                int limit = ctx.IsHuman(nation) ? ctx.Difficulty + 1 : 2;
                if (r <= limit) BurnMissions(ctx, tribe, nation);
            }
            return now;
        }

        if (Math.Min(now, 99) / 5 == old / 5) return now;
        if (delta >= 0) return now;
        int n2 = newAtt >> 1, o2 = oldAtt >> 1;
        foreach (var s in ctx.State.Settlements)
        {
            if ((int)s.Owner != tribeNation) continue;
            if (o2 - n2 > 1) s.Alarm[nation] = 0;
            else s.Alarm[nation] = (short)Math.Min((int)s.Alarm[nation], n2 == 0 ? 0x20 : 0x60);
        }
        return now;
    }

    /// <summary>hunk90_start(tribe, nation): burn the nation's missions in the tribe's villages ("INDIANBURN" to a human).</summary>
    public static bool BurnMissions(NativeContext ctx, int tribe, int nation)
    {
        bool any = false;
        foreach (var s in ctx.State.Settlements)
        {
            if ((int)s.Owner != tribe + 4 || (s.Mission & 0x0F) != nation || s.Mission == 0xFF) continue;
            any = true;
            s.Mission = 0xFF;
        }
        if (any && ctx.IsHuman(nation)) ctx.Post("INDIANBURN", nation, tribe);
        return any;
    }

    /// <summary>
    /// FUN_0005b7c8(settlement): the European nation exerting the most military pressure on a village and its strength.
    /// Counts armed land units on the 20 surrounding tiles and nearby colonies, adjusted by an existing mission.
    /// </summary>
    public static (int Nation, int Strength) MilitaryPressure(NativeContext ctx, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        var map = ctx.Map;
        int level = ctx.State.Tribes[ctx.TribeOf(s)].Level;
        int area = map.LandArea(s.X, s.Y);
        var mil = new int[4];
        for (int d = 0; d < 20; d++)
        {
            int dx = Directions.Dx20(d), dy = Directions.Dy20(d);
            int x = s.X + dx, y = s.Y + dy;
            if (!map.InBounds(x, y) || map.IsWater(x, y) || (map.FlagsAt(x, y) & TerrainCodes.FlagUnit) == 0) continue;
            int head = ctx.UnitsAt(x, y).FirstOrDefault(-1);
            if (head < 0) continue;
            int owner = (int)ctx.State.Units[head].Owner;
            if (owner >= 4) continue;
            int sum = 0;
            foreach (int u in ctx.UnitsAt(x, y))
            {
                var unit = ctx.State.Units[u];
                int a = ctx.AttackOf(unit.Type);
                if (!NativeContext.IsShip(unit.Type) && a > 1) sum += a;
            }
            if (TileQueries.SettlementOwner(map, x, y) >= 0) sum >>= 1;
            if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1) sum >>= 1;
            mil[owner] += sum;
        }

        int best = 0, bestNation = -1;
        foreach (var c in ctx.State.Colonies)
        {
            int dist = NativeContext.Distance(c.X - s.X, c.Y - s.Y);
            if (dist > 6) continue;
            int o = (int)c.Owner;
            if (o < 0 || o >= 4) continue;
            int dd = 0, wt = 1, div = 1;
            if (ctx.IsHuman(o))
            {
                dd = ctx.Difficulty;
                (wt, div) = ctx.Difficulty switch { 0 => (1, 2), 1 => (3, 4), 2 => (1, 1), 3 => (3, 2), _ => (2, 1) };
            }
            int bits = 0;
            for (int b = 0; b < 6; b++) bits += System.Numerics.BitOperations.PopCount(c.Buildings[b]);
            int e = dd + ((bits * wt / div - 8) >> 2);
            int pop = c.Population;
            int six = Math.Min(pop, 6);
            int pp = six + (pop - six) * 2;
            int h = Math.Min(pop >> 1, level);
            int v = ((pp + h + e) * 2 - dist - 1) / (dist + 4);
            if (map.LandArea(c.X, c.Y) != area) v >>= 1;
            v += mil[o];
            if (o == (int)Nation.France) v >>= 1;
            if (ctx.HasFather(o, FoundingFather.Pocahontas)) v >>= 1;
            if (v > best)
            {
                best = v;
                bestNation = o;
            }
        }

        if (best > 0 && s.Mission != 0xFF)
        {
            bool jesuit = (s.Mission & 0x10) != 0;
            if ((s.Mission & 0x0F) != bestNation) best = jesuit ? best * 2 : best + (best >> 1);
            else best = jesuit ? best >> 1 : best - (best >> 2);
        }
        return (bestNation, best);
    }
}
