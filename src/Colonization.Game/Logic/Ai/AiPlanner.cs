using Colonization.Game.Logic.Colonies;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Ai;

/// <summary>
/// FUN_00046700(n): the strategic planner of a computer player, run once per turn after the persistent goals are
/// copied in (FUN_00045f38). It marks the coarse presence map, files targets (enemy ships, colonies and villages to
/// attack, blockade and landing beaches), the colony needs (goods to collect, pioneers, garrisons), the stance per
/// land area, and finally hands the best goal to every idle unit (orders 0x0B toward the goal, state '1'/'t'/'i').
/// Goal kinds: 0 naval target / harbour, 1 landing beach, 2 pick-up, 3 defend colony, 4 attack, 7 invasion beach.
/// </summary>
public static class AiPlanner
{
    public static void Plan(AiContext c, int n)
    {
        var ai = c.Ai;
        var st = c.State;
        var map = c.Map;
        var rep = c.Reports;
        int turn = c.Header.Turn;
        Array.Clear(ai.Coarse);
        Array.Clear(ai.AreaCounter);
        Array.Clear(ai.AreaSearch);
        var natives = new short[128];                                       // asStack_1a0[tribe*16 + area]
        short unitLoad = (short)Math.Min(Math.Max(rep.UnitsPerNation[n] >> 3, 3), 99); // hunk30_start
        var load = new short[AiState.GoalSlots];                             // asStack_a0
        Array.Fill(load, unitLoad);

        bool caravelOrTrader = false;                                        // sStack_1a
        for (int i = 0; i < st.Units.Count; i++)
        {
            var u = c.Unit(i);
            int t = (int)u.Type;
            bool ship = AiContext.IsShip(u.Type);
            if ((u.NationByte & 0x0F) == n)
            {
                int x = u.X, y = u.Y;
                if (u.Byte07 == 'A') u.Byte07 = (byte)'G';
                u.Byte04 &= 0xD1;
                if (u.Orders is UnitOrders.Fortify or UnitOrders.Fortified) u.Byte04 |= 2;
                bool armed = c.StackCount(i, 4) >= 2 || c.StackCount(i, 6) != 0;
                int pioneers = c.StackCount(i, 3);
                if (armed || pioneers != 0)
                {
                    bool carrier = true;
                    if (ship)
                    {
                        carrier = (byte)c.TypeInfo(u).Holds == u.HoldCount;
                        for (int j = c.Stacks.Head(i); carrier && j >= 0; j = c.Stacks.Next(j))
                        {
                            var o = c.Unit(j);
                            if (AiContext.IsShip(o.Type) && (byte)c.TypeInfo(o).Holds != o.HoldCount && j < i)
                                carrier = false;
                        }
                    }
                    if (carrier)
                    {
                        if (armed) u.Byte04 |= 0x0C;
                        if (pioneers != 0) u.Byte04 |= 0x04;
                    }
                }
                if (!caravelOrTrader && ship && (u.Byte04 & 0x0C) == 0)
                {
                    int caravels = rep.Data806D8[n * 0x13 + 13];
                    int merchantmen = rep.Data806D8[n * 0x13 + 14];
                    int galleons = rep.Data806D8[n * 0x13 + 15];
                    if (galleons + merchantmen < 2 || merchantmen == 0)
                    {
                        if (u.Type == UnitType.Caravel && caravels > 1)
                        {
                            u.Byte04 |= 0x20;
                            caravelOrTrader = true;
                        }
                    }
                    else if (u.Type == UnitType.Merchantman)
                    {
                        u.Byte04 |= 0x20;
                        caravelOrTrader = true;
                    }
                }
                if (!map.InBounds(x, y))
                {
                    u.Orders = UnitOrders.Sentry;
                    continue;
                }
                ai.Coarse[AiState.CoarseIndex(x, y)] |= (byte)(ColonyTables.JobOfUnitType(t) >= 0 ? 5 : 1); // FUN_0004da28
                byte ord = (byte)u.Orders;
                if (ord is 3 or 2 or 1 || (ord > 9 && u.Byte07 != '1')) u.Orders = UnitOrders.None;
                if (AiAssessment.EnemyNear(c, x, y, n, true) >= 0) u.Orders = UnitOrders.AiReserved;
                if (map.IsWater(x, y) && !ship) u.Orders = UnitOrders.Sentry;
            }
            else if (ship && (u.Type != UnitType.Frigate || (c.Header.GameFlags & 1) != 0) &&
                     (u.NationByte & (byte)(0x10 << n)) != 0 &&
                     ((c.Relation(n, u.NationByte & 0x0F) & 0x60) == 0x20 || u.Type == UnitType.Privateer))
            {
                AiGoals.Add(ai, n, u.X, u.Y, 0, 3);
            }
        }

        AiGoals.ClearNeeds(ai);
        ai.InvasionAreas = 0;
        ai.LandingAreas = 0;
        for (int ci = 0; ci < st.Colonies.Count; ci++)
        {
            var col = c.Colony(ci);
            if ((int)col.Owner == n) PlanOwnColony(c, n, ci, col);
            else PlanForeignColony(c, n, ci, col, turn);
        }

        for (int si = 0; si < st.Settlements.Count; si++)
        {
            var s = st.Settlements[si];                                      // FUN_00050c20
            int tribe = (int)s.Owner - 4;
            int area = map.LandArea(s.X, s.Y);
            int tension = c.Natives.Tension(tribe, n);
            if (area >= 0) natives[tribe * 16 + area] += s.Population;
            int ai16 = n * 16 + area;
            if (area >= 0 && rep.Data80782[ai16] + rep.Data807C2[ai16] != 0 &&
                (tension >= 0x4B || (c.Relation(n, (int)s.Owner) & 2) != 0))
                AiGoals.Add(ai, n, s.X, s.Y, 4, (sbyte)s.Mission >= 0 ? 4 : 2);
            if (area < 0) continue;
            int bit = 1 << area;
            if ((bit & ai.InvasionAreas) != 0 || (bit & ai.LandingAreas) != 0 || rep.Data807C2[ai16] != 0) continue;
            int best = -1, bx = -1, by = -1;
            for (int d = 0; d < 8; d++)
            {
                int tx = Directions.Dx8(d) + s.X, ty = Directions.Dy8(d) + s.Y;
                if (!map.IsWater(tx, ty) || map.Area(tx, ty) != 1) continue;
                int cnt = LandNeighboursIn(map, tx, ty, area);
                if (best < cnt)
                {
                    best = cnt;
                    bx = tx;
                    by = ty;
                }
            }
            if ((short)bx > 0)
            {
                AiGoals.Add(ai, n, bx, by, 1, 2);
                ai.LandingAreas |= (ushort)bit;
            }
        }

        PlanAreas(c, n, natives);
        AssignGoals(c, n, load, unitLoad);
    }

    /// <summary>Land neighbours of a sea tile that belong to the land area.</summary>
    private static int LandNeighboursIn(WorldMap map, int x, int y, int area)
    {
        int cnt = 0;
        for (int k = 0; k < 8; k++)
        {
            int nx = Directions.Dx8(k) + x, ny = Directions.Dy8(k) + y;
            if (!map.IsWater(nx, ny) && map.LandArea(nx, ny) == area) cnt++;
        }
        return cnt;
    }

    /// <summary>0x47258..0x476F6: own colonies (presence bit, harbour goal, the colony's need).</summary>
    private static void PlanOwnColony(AiContext c, int n, int ci, Colony col)
    {
        var ai = c.Ai;
        var rep = c.Reports;
        ai.Coarse[AiState.CoarseIndex(col.X, col.Y)] |= 2;
        if ((col.Flags & 0x40) == 0) return;
        if ((col.Byte1B & 3) != 0) AiGoals.Add(ai, n, col.X, col.Y, 0, (col.Byte1B & 2) != 0 ? 8 : 5);
        int value = 0, count = 0;
        bool need = false, military = false;
        int cap = ColonyContext.Capacity(col);                              // FUN_0004dbb6
        int area = c.Map.LandArea(col.X, col.Y);
        for (int j = c.Stacks.At(col.X, col.Y); j >= 0; j = c.Stacks.Next(j))
        {
            var u = c.Unit(j);
            if (u.Type == UnitType.Pioneer && (col.Byte1B & 0x80) == 0)
            {
                count++;
                value += 800;
                need = true;
            }
            if (area >= 0 && ai.AreaStance[n * 16 + area] == 0 && !AiContext.IsShip(u.Type) &&
                (byte)c.TypeInfo(u).Attack > 1 && u.Byte07 != 'G' && u.Byte07 != 'A')
            {
                value += 1500;
                count++;
                need = true;
                military = true;
            }
        }
        for (int g = 0; g < 16; g++)
        {
            short s = col.Stock[g];
            if (s >= cap) s = (short)(s * 2);
            else if (g == 8)                                                // horses: breeding stock stays
            {
                s = (short)(25 - cap + s);
                if (s < 0) s = 0;
            }
            int portion = Math.Min(s, cap);
            if (g is 0 or 5 or 13) continue;
            if (g is 14 or 15)
            {
                if ((col.Word90 & (1 << g)) == 0) continue;
                s -= 100;
            }
            if (s >= 0x4B) need = true;
            if (s >= 0)
            {
                value += c.Market.SellPrice(n, g) * s;              // 0x827A8 × stock (FUN_000114c8)
                count += (short)(portion + 25) / 100;
            }
        }
        if (need)
        {
            ai.NeedCounter[n]++;
            value += (sbyte)col.Byte8F * 8;
            if (value > 0x7FFF) value = 0x7FFF;
            AiGoals.AddNeed(ai, ci, value, count, military ? 1 : 0);
        }
        if ((sbyte)col.Byte8E <= 0) return;
        int top = c.Stacks.At(col.X, col.Y);
        int garrison = c.StackCount(top, 10);
        if (garrison < (sbyte)col.Byte8E) AiGoals.Add(ai, n, col.X, col.Y, 3, (sbyte)col.Byte8E - garrison + 2);
        // Draft the wanted garrison (+0x8E) from the units on the tile: artillery, soldiers, veteran soldiers,
        // dragoons, veteran dragoons (each lowers +0x8E and +0x1E; state 'A' = garrison, kept by the goal loop).
        ReleaseGarrison(c, col, top, u => u.Type == UnitType.Artillery);
        ReleaseGarrison(c, col, top, u => u.Type == UnitType.Soldier && (byte)u.Specialty != 0x15);
        ReleaseGarrison(c, col, top, u => u.Type == UnitType.Soldier && (byte)u.Specialty == 0x15);
        ReleaseGarrison(c, col, top, u => u.Type == UnitType.Dragoon && (byte)u.Specialty != 0x15);
        ReleaseGarrison(c, col, top, u => u.Type == UnitType.Dragoon && (byte)u.Specialty == 0x15);
    }

    private static void ReleaseGarrison(AiContext c, Colony col, int top, Func<Unit, bool> match)
    {
        for (int j = top; j >= 0 && (sbyte)col.Byte8E > 0; j = c.Stacks.Next(j))
        {
            var u = c.Unit(j);
            if (!match(u)) continue;
            col.Byte8E--;
            if (col.Byte1E != 0) col.Byte1E--;
            u.Byte07 = (byte)'A';
        }
    }

    /// <summary>0x46B62..0x47256: colonies of other nations (attack, blockade and invasion goals).</summary>
    private static void PlanForeignColony(AiContext c, int n, int ci, Colony col, int turn)
    {
        var ai = c.Ai;
        var map = c.Map;
        var rep = c.Reports;
        int owner = (int)col.Owner;
        int area = map.LandArea(col.X, col.Y);
        int diff = c.Difficulty;
        if ((short)(turn * diff) <= 0xB4 && n < 4 && (map.VisibilityAt(col.X, col.Y) & (0x10 << n)) == 0 &&
            owner < 4 && st(c).Players[owner].Control == PlayerControl.Human)
        {
            // Early in the game a human colony the computer has not seen is left alone.
        }
        else
        {
            int rel = c.Relation(n, owner);
            bool peace = (rel & 0x48) == 0x40;
            int a16 = n * 16 + area;
            if (area >= 0 && rep.Data80782[a16] + rep.Data807C2[a16] != 0 && ((turn + ci) & 3) != 0)
            {
                int top0 = c.Stacks.At(col.X, col.Y);
                if (c.StackCount(top0, 2) + (sbyte)col.Population > 6 - turn / 50)
                    AiGoals.Add(ai, n, col.X, col.Y, 4, peace ? 3 : 5);
            }
            if (peace) return;
            int top = c.Stacks.At(col.X, col.Y);
            if ((col.Flags & 0x40) != 0 && (((turn + top) & 3) != 0 || c.StackCount(top, 13) != 0))
            {
                int best = 0, bx = 0, by = 0;
                for (int dy = -2; dy < 3; dy++)
                    for (int dx = -2; dx < 3; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        if (Math.Abs(dx) != 2 && Math.Abs(dy) != 2) continue;
                        int tx = dx + col.X, ty = dy + col.Y;
                        if (!map.InBounds(tx, ty) || !map.IsWater(tx, ty) || map.Area(tx, ty) != 1) continue;
                        int cnt = 0;
                        for (int k = 0; k < 8; k++)
                        {
                            int nx = Directions.Dx8(k) + tx, ny = Directions.Dy8(k) + ty;
                            if (map.InBounds(nx, ny) && map.IsWater(nx, ny) && map.Area(nx, ny) == 1 &&
                                Math.Abs(nx - col.X) < 2 && Math.Abs(ny - col.Y) < 2)
                                cnt++;
                        }
                        if (best < cnt)
                        {
                            best = cnt;
                            bx = tx;
                            by = ty;
                        }
                    }
                if (best > 0) AiGoals.Add(ai, n, bx, by, 0, Math.Min(((sbyte)col.Population + 4) >> 3, 2) + 2);
            }
        }

        // 0x46EC8: invasion / landing beaches next to foreign colonies.
        if ((short)(turn * diff) <= 200 && n < 4 && (map.VisibilityAt(col.X, col.Y) & (0x10 << n)) == 0) return;
        if (area < 0) return;
        int o16 = owner * 16 + area, n16 = n * 16 + area;
        bool invade = rep.Data807C2[n16] < rep.Data807C2[o16] && rep.Data80802[o16] > 7;
        bool land = rep.Data807C2[n16] == 0 && rep.Data80802[o16] < 8;
        if (!invade && !land) return;
        int score = -99, sx = col.X, sy = col.Y;
        for (int dx = -3; dx < 4; dx++)
            for (int dy = -3; dy < 4; dy++)
            {
                int tx = col.X + dx, ty = dy + col.Y;
                if (!map.IsWater(tx, ty) || map.Area(tx, ty) != 1) continue;
                int cnt = LandNeighboursIn(map, tx, ty, area);
                if (cnt == 0) continue;
                int v = (Math.Abs(dy) + Math.Abs(dx) + cnt) * 2;
                if (score <= v)
                {
                    sx = tx;
                    sy = ty;
                    score = v;
                }
            }
        if (score <= 0 || Units.TileOwners.UnitOwner(map, sx, sy) >= 0) return;
        if (invade) ai.InvasionAreas |= (ushort)(1 << area);
        else ai.LandingAreas |= (ushort)(1 << area);
        int prio = invade ? 3 : 2;
        int all = rep.Data807C2[area] + rep.Data807C2[0x10 + area] + rep.Data807C2[0x20 + area] + rep.Data807C2[0x30 + area];
        if (owner < 4 && st(c).Players[owner].Control == PlayerControl.Human)
        {
            prio++;
            if (rep.Data807C2[o16] == all)
            {
                short room = c.State.Tail.Words80D82[area];
                if (room >= 0x10) prio++;
                if (room >= 0x40) prio++;
            }
        }
        if (all * 16 > c.State.Tail.Words80D82[area]) prio--;
        if ((c.Relation(n, owner) & 0x60) == 0x20) prio++;
        if (turn < 150) prio *= 2;
        int head = c.Stacks.At(col.X, col.Y);
        if (c.StackCount(head, 2) + (sbyte)col.Population <= 6 - turn / 50) return;
        AiGoals.Add(ai, n, sx, sy, invade ? 7 : 1, prio);
    }

    private static GameState st(AiContext c) => c.State;

    /// <summary>0x47980..0x47B8C: the stance per land area and the foreign presence (0x8258E).</summary>
    private static void PlanAreas(AiContext c, int n, short[] natives)
    {
        var ai = c.Ai;
        var rep = c.Reports;
        var st = c.State;
        for (int a = 0; a < 16; a++)
        {
            int n16 = n * 16 + a;
            int total = 0, weaker = 0, stronger = 0;
            for (int k = 0; k < 4; k++)
            {
                int k16 = k * 16 + a;
                total += rep.Data807C2[k16];
                if (k == n || (rep.Data807C2[k16] == 0 && rep.Data80782[k16] == 0)) continue;
                if ((c.Relation(n, k) & 0x60) != 0x20 && (c.Relation(n, k) & 0x48) == 0x40) continue;
                if (rep.Data80842[k16] < rep.Data80842[n16] || rep.Data807C2[n16] == 0) weaker++;
                else stronger++;
            }
            for (int t = 4; t < 12; t++)
            {
                int tribe = t - 4;
                int strength = rep.Data8092A[tribe * 16 + a];
                if (strength == 0 && natives[tribe * 16 + a] == 0) continue;
                if (c.Natives.Tension(tribe, n) < 0x4B && (c.Relation(n, t) & 2) == 0) continue;
                if (strength < rep.Data80842[n16] || rep.Data807C2[n16] == 0) weaker++;
                else stronger++;
            }
            byte stance = (byte)(st.Tail.Words80D82[a] < (short)((rep.Data807C2[n16] + total) * 20) ? 0 : 6);
            if (weaker != 0) stance = 4;
            if (stronger != 0) stance = 3;
            if (rep.Data80782[n16] == 0 && rep.Data807C2[n16] == 0) stance = 4;
            ai.AreaStance[n16] = stance;
            for (int ci = 0; ci < st.Colonies.Count; ci++)
            {
                var col = st.Colonies[ci];
                if ((int)col.Owner == n || c.Map.LandArea(col.X, col.Y) != a) continue;
                int pop = (sbyte)col.Population;
                if (pop >= ai.AreaSearch[a]) ai.AreaSearch[a] = (byte)pop;
            }
            int others = 0;
            for (int k = 0; k < 4; k++)
                if (k != n) others += rep.Data80782[k * 16 + a];
            if (others > 3) others = 4;
            if (others >= ai.AreaSearch[a]) ai.AreaSearch[a] = (byte)others;
        }
    }

    /// <summary>0x47B8E..0x47E96: every idle unit takes the nearest worthwhile goal (distance × load / (priority + 1)).</summary>
    private static void AssignGoals(AiContext c, int n, short[] load, short unitLoad)
    {
        var ai = c.Ai;
        var map = c.Map;
        var rep = c.Reports;
        var goals = ai.Goals[n];
        for (int i = 0; i < c.State.Units.Count; i++)
        {
            var u = c.Unit(i);
            if ((u.NationByte & 0x0F) != n || u.Byte07 == 'A') continue;
            if ((byte)u.Orders < 10) u.Byte07 = (byte)'?';
            if (u.Orders is not (UnitOrders.None or UnitOrders.Fortify or UnitOrders.Fortified)) continue;
            if (u.Byte07 is (byte)'t' or (byte)'i') u.Byte07 = (byte)'?';
            bool ship = AiContext.IsShip(u.Type);
            int area = map.LandArea(u.X, u.Y);
            if (u.Type is UnitType.Soldier or UnitType.Dragoon)
            {
                int units = area >= 0 ? rep.Data80782[n * 16 + area] : 0;
                if (units < 3 && (units < 2 || area < 0 || rep.Data807C2[n * 16 + area] == 0)) continue;
            }
            int best = 9999, bi = -1;
            int typeFlags = (byte)c.TypeInfo(u).Flags;
            bool fortified = u.Orders is UnitOrders.Fortify or UnitOrders.Fortified;
            for (int g = 0; g < AiState.GoalSlots; g++)
            {
                var goal = goals[g];
                if (goal.Kind == -1 || (typeFlags & (1 << (goal.Kind & 0x1F))) == 0) continue;
                if (map.LandArea(goal.X, goal.Y) != area && !ship) continue;
                if (goal.Kind == 1 && (u.Byte04 & 4) == 0) continue;
                if (goal.Kind == 7 && (u.Byte04 & 8) == 0) continue;
                short v = (short)((short)(load[g] * AiContext.Distance(u.X, u.Y, goal.X, goal.Y)) / (short)(goal.Priority + 1));
                bool may = !fortified || ship ||
                           (Units.TileOwners.ColonyOwner(map, u.X, u.Y) < 0 && goal.Priority > 2 &&
                            (v <= goal.Priority * unitLoad || load[g] == unitLoad));
                if (may && v < best && v / unitLoad <= (goal.Priority * 3) >> 1)
                {
                    best = v;
                    bi = g;
                }
            }
            if (bi < 0) continue;
            var chosen = goals[bi];
            u.Byte07 = chosen.Kind switch { 1 => (byte)'t', 7 => (byte)'i', _ => (byte)'1' };
            u.Orders = (UnitOrders)0x0B;
            u.DestX = (byte)chosen.X;
            u.DestY = (byte)chosen.Y;
            if (chosen.Kind != 4) load[bi]++;
        }
    }
}
