using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Ai;

/// <summary>
/// hunk83 unit AI: FUN_00047ece (decide what a computer unit does next), its destination helper FUN_00047e98 and
/// the per-unit dispatcher FUN_0004b86a that carries the resulting orders out.
/// </summary>
public static class AiUnits
{
    /// <summary>FUN_00047e98: go-to order (11) to (x, y) with the AI's reason tag in +7.</summary>
    public static void SetDestination(AiContext c, int unit, int x, int y, char tag)
    {
        var u = c.Unit(unit);
        u.Orders = (UnitOrders)11;
        u.DestX = (byte)x;
        u.DestY = (byte)y;
        u.Byte07 = (byte)tag;
    }

    /// <summary>
    /// FUN_0004b86a(unit): a unit that still has moves and is on its way (orders 11) keeps going unless it is a
    /// warship next to a foreign unit; otherwise FUN_00047ece decides first (a warship waiting at the entry tile,
    /// tag 'E', leaves the 0x8074A count). Then the orders are executed: 7 found a colony, 8 plow/clear, 9 road,
    /// 11/12 go-to step, anything else ends the turn.
    /// </summary>
    public static void Dispatch(AiContext c, int unit)
    {
        var u = c.Unit(unit);
        int n = u.NationByte & 0x0F;
        bool think = u.Byte05 == 0 || (byte)u.Orders != 11;
        if (!think && ((int)c.TypeInfo(u).Flags & 1) != 0
            && NativeUnitAi.ForeignNeighbour(c.Natives, u.X, u.Y, n))
        {
            think = true;
            if (u.Byte07 == 'E' && n < 4) c.Ai.ShipsAtEntry[n]--;
        }
        if (think && Think(c, unit)) return;
        if (unit >= c.State.Units.Count) return;
        switch ((byte)u.Orders)
        {
            case 7:
                if (!c.Services.FoundColony(unit)) c.Stacks.EndMoves(unit);
                break;
            case 8:
                if (!c.Pioneer.PlowOrClear(unit)) c.Stacks.EndMoves(unit);
                break;
            case 9:
                if (!c.Pioneer.BuildRoad(unit)) c.Stacks.EndMoves(unit);
                break;
            case 11:
            case 12:
                c.GoTo.Step(unit);
                break;
            default:
                c.Stacks.EndMoves(unit);
                break;
        }
    }

    /// <summary>
    /// FUN_00047ece(unit): the computer unit's decision. Returns true when the unit no longer exists or joined a
    /// colony (the caller must not touch it again).
    /// </summary>
    public static bool Think(AiContext c, int unit) => new UnitThink(c, unit).Run();

    /// <summary>0x48142..0x48290 alone: whether the unit would look for a colony site (no state changes).</summary>
    public static bool WantsSite(AiContext c, int unit) => new UnitThink(c, unit).WantsSite();

    /// <summary>Report bytes indexed n*16+area; the original reads outside the arrays for area −1 (here 0).</summary>
    internal static int Rep(byte[] a, int n, int area) =>
        area < 0 || area > 15 || n < 0 || n > 3 ? 0 : a[n * 16 + area];

    /// <summary>FUN_0004d25c with area −2: the nearest colony (−1 nation = any) in the tile's own land area with flag 0x40 (coastal).</summary>
    internal static int NearestCoastalColony(AiContext c, int x, int y, int nation, out int distance)
    {
        int area = c.Map.LandArea(x, y);
        distance = 9999;
        int best = -1;
        for (int i = 0; i < c.State.Colonies.Count; i++)
        {
            var col = c.State.Colonies[i];
            if (nation >= 0 && (int)col.Owner != nation) continue;
            if ((col.Flags & 0x40) == 0) continue;
            if (c.Map.LandArea(col.X, col.Y) != area) continue;
            int d = AiContext.Distance(x, y, col.X, col.Y);
            if (d <= distance)
            {
                distance = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>FUN_0002507a(unit): the nearest other unit of the same nation (ties keep the later one).</summary>
    internal static int NearestOwnUnit(AiContext c, int unit, out int distance)
    {
        var u = c.Unit(unit);
        int n = u.NationByte & 0x0F;
        distance = 9999;
        int best = -1;
        for (int i = 0; i < c.State.Units.Count; i++)
        {
            if (i == unit) continue;
            var o = c.Unit(i);
            if ((o.NationByte & 0x0F) != n) continue;
            int d = AiContext.Distance(u.X, u.Y, o.X, o.Y);
            if (d <= distance)
            {
                distance = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>FUN_0004d5d4: work radius class of a colony as the number of colonists its land supports.</summary>
    internal static int RadiusCapacity(AiContext c, Colony col) => c.Colonies.RadiusClass(col) switch
    {
        2 => 8,
        3 => 12,
        _ => 32,
    };

    private sealed class UnitThink
    {
        private readonly AiContext c;
        private readonly int unit;
        private readonly Unit u;
        private readonly int n;
        private readonly int x, y;
        private readonly int type;
        private readonly UnitTypeInfo info;
        private readonly bool gameFlag;
        private readonly WorldMap map;
        private readonly GameRandom rnd;

        private bool transport, ship, onWater;
        private int anyCol, anyDist, ownCol, ownDist, ownArea, sett, settDist, att, alarm;
        private int curRaw, curFlags, area, stance, sv;
        private bool settle;
        private bool warA, warB, garrison;
        private int c2, c3, c4, c5, c6, rest, freeHolds, maxGood = -1, bits, goal1, goal7;
        private int dir = 8;

        public UnitThink(AiContext ctx, int unit)
        {
            c = ctx;
            this.unit = unit;
            u = c.Unit(unit);
            n = u.NationByte & 0x0F;
            x = u.X;
            y = u.Y;
            type = (int)u.Type;
            info = c.TypeInfo(u);
            gameFlag = (c.Header.GameFlags & 1) != 0;
            map = c.Map;
            rnd = c.Random;
        }

        private int Attack => (byte)info.Attack;
        private int Holds => (byte)info.Holds;
        private int Rep(byte[] a, int area) => AiUnits.Rep(a, n, area);
        private int RepHuman(byte[] a, int area) => AiUnits.Rep(a, c.Header.HumanNation, area);
        private void SetDest(int dx, int dy, char tag) => SetDestination(c, unit, dx, dy, tag);
        private void SetDest(Colony col, char tag) => SetDestination(c, unit, col.X, col.Y, tag);

        public bool Run()
        {
            byte orders = (byte)u.Orders;
            if (!(orders is 0 or 5 or 6 || orders > 9)) return Tail();
            if (!map.InBounds(x, y))
            {
                u.Byte07 = (byte)'@';
                return Tail();
            }
            Prologue();
            return Decide();
        }

        public bool WantsSite()
        {
            Prologue();
            return SettleFlag();
        }

        private void Prologue()
        {
            transport = u.Byte07 is (byte)'t' or (byte)'i';
            anyCol = c.Natives.NearestColony(x, y, -1, -1, out anyDist);
            ownCol = c.Natives.NearestColony(x, y, n, -1, out ownDist);
            ownArea = ownCol < 0 ? -2 : map.LandArea(c.Colony(ownCol).X, c.Colony(ownCol).Y);
            sett = c.Natives.NearestSettlement(x, y, -1, -1, out settDist);
            if (sett >= 0)
            {
                var s = c.State.Settlements[sett];
                att = NativeContext.Attitude(c.Natives.Tension(c.Natives.TribeOf(s), n));
                alarm = n < 4 ? s.Alarm[n] : 0;
            }
            ship = AiContext.IsShip(u.Type);
            int et = map.EffectiveType(x, y);
            onWater = et is TerrainCodes.Ocean or TerrainCodes.SeaLane;
            curRaw = map.Raw(x, y);
            curFlags = map.FlagsAt(x, y);
            area = map.LandArea(x, y);
            stance = area < 0 ? 5 : c.Ai.AreaStance[n * 16 + area];
            sv = AiAssessment.SettleValue(c, n, unit);
        }

        /// <summary>
        /// 0x48142..0x48290: whether the unit looks for a colony site. Each test overrides the previous result (the
        /// original assigns d6 in sequence; later tests win), so e.g. an enemy nearby vetoes an idle soldier.
        /// </summary>
        private bool SettleFlag()
        {
            byte spec = (byte)u.Specialty;
            bool f = type is 0 or 2;
            if (spec == 0x1b) f = false;
            if (type is 1 or 4)
            {
                if ((byte)u.Orders == 0) f = true;
                if ((byte)u.Orders == 11 && AiContext.Distance(x, y, u.DestX, u.DestY) > 12) f = true;
                if (AiAssessment.AreaValue(c, n, area) > 2) f = true;
                if (AiAssessment.EnemyNear(c, x, y, n, false) >= 0) f = false;
                if (spec == 0x15) f = false;
                if (Rep(c.Reports.Data807C2, area) == 0 && Rep(c.Reports.Data80882, area) < 8) f = true;
                if (type == 4 && area >= 0 && (c.Reports.Data80902[area] & 4) != 0) f = false;
            }
            if (type == 5)
            {
                if (u.Byte07 == '2') f = true;
                if (stance == 0) f = false;
                if (Rep(c.Reports.Data807C2, area) == 0 && c.Header.Turn % 15 == 0) f = true;
                if (ownDist > 12 && anyDist > 2) f = true;
                // 0x48274..0x48290: never with an enemy near or after 1650.
                if (AiAssessment.EnemyNear(c, x, y, n, false) >= 0 || c.Header.Year > 1650) f = false;
            }
            return f;
        }

        private bool Decide()
        {
            bool b = SettleFlag();
            if (!ship && Attack > 1 && (sbyte)u.Home < 0 && ownDist < 9 && ownArea == area) u.Home = (byte)ownCol;
            settle = b && sv != 0;
            if (type == 0 && ownDist == 0 && (c.Colony(ownCol).Byte1B & 0x10) != 0) settle = false;
            if (settle && area >= 0 && ++c.Ai.AreaCounter[area] > (type != 0 ? 1 : 0) + 2) settle = false;
            if (gameFlag) settle = false;

            warA = type != 18;
            if (type == 17)
            {
                var d = c.Reports.Data806D8;
                if (c.Reports.PerNation806AC[4][n] - 3 * d[0x11 + n * 0x13] - d[0x10 + n * 0x13] > 3) warA = false;
                if (NativeUnitAi.ForeignNeighbour(c.Natives, x, y, n)) warA = false;
            }
            if (type == 16) warA = !(c.Ai.ThreatenedColonies < 2 && c.Ai.ThreatenedPopulation < 7);
            warB = warA || (type == 18 && ((unit & 1) != 0 || c.Reports.Data806D8[0x12 + n * 0x13] == 1));

            bool notGarrison = ship || Attack < 2 || type == 4 || type == 8 || ownDist != 0
                               || (c.Colony(ownCol).Byte8E < 1 && u.Byte07 != 'A');
            if (!notGarrison)
            {
                int count = 0;
                for (int i = c.Stacks.Head(unit); i >= 0; i = c.Stacks.Next(i))
                {
                    var o = c.Unit(i);
                    if ((byte)c.TypeInfo(o).Attack > 1 && !AiContext.IsShip(o.Type) && (int)o.Type is not (4 or 8)) count++;
                }
                if (u.Byte07 == 'A') return Step(8);
                if (count < 2)
                {
                    c.Colony(ownCol).Byte8E--;
                    u.Byte07 = (byte)'G';
                    return Step(8);
                }
                garrison = true;
                return LocalStep();
            }

            if (stance != 0 || transport || ship || (type != 2 && Attack < 2) || ownArea != area)
            {
                if (TryLearn()) return Step(dir);
                return SiteOrJoin();
            }
            if (ownDist != 0)
            {
                SetDest(c.Colony(ownCol), 'V');
                return Tail();
            }
            u.Byte07 = (byte)'V';
            return Step(8);
        }

        /// <summary>Scouts speak with the chief; free colonists learn a trade in a neighbouring village ('L').</summary>
        private bool TryLearn()
        {
            if (sett < 0 || settDist != 1) return false;
            var s = c.State.Settlements[sett];
            bool go;
            if (type == 5) go = (s.Flags & 8) == 0 && att < 25 && alarm == 0;
            else
            {
                byte spec = (byte)u.Specialty;
                go = ColonyTables.JobOfUnitType(type) >= 0 && Attack < 2 && type != 3
                     && spec is 0x1c or 0x19 && (s.Flags & 2) == 0 && att <= 24 && alarm <= 63;
            }
            if (!go) return false;
            dir = PathFinder.DirectionOf(s.X - x, s.Y - y);
            u.Byte07 = (byte)'L';
            return true;
        }

        private bool SiteOrJoin()
        {
            int pr6 = AiGoals.PriorityAt(c.Ai, n, x, y, 6);
            if (settle) AiGoals.ClearPersistentNear(c.Ai, n, 6, x, y, 0);
            bool searching = settle;
            while (true)
            {
                if (searching)
                {
                    if (u.CargoAmounts[1] == 0)
                    {
                        u.CargoAmounts[2] = 0xFF;
                        if (sv != 0 && u.CargoAmounts[0] < 127) u.CargoAmounts[0]++;
                        int s8 = (area >= 0 ? c.Ai.AreaSearch[area] : 0) * 8 + u.CargoAmounts[0];
                        if (Search(s8, pr6, out bool done)) return done;
                    }
                    else u.CargoAmounts[1]--;
                }
                if (type != 0 || searching) return Cargo();
                var join = Join(out bool gone);
                if (join) return gone || Tail();
                if (ownDist == 0)
                {
                    u.Byte07 = (byte)'=';
                    u.Type = UnitType.Pioneer;
                    u.CargoAmounts[5] = 20;
                    c.Stacks.EndMoves(unit);
                    return Tail();
                }
                if (gameFlag) return Cargo();
                searching = settle = true;
            }
        }

        /// <summary>0x48700: the best colony site within 1..3 tiles. True when a site was chosen (tail follows).</summary>
        private bool Search(int s8, int pr6, out bool result)
        {
            result = false;
            int shift = AiStatistics.Byte80752(c.State, area) switch
            {
                < 9 => 0,
                < 25 => 1,
                < 49 => 2,
                _ => 3,
            };
            int r = s8 > 63 ? 1 : s8 > 31 ? 2 : 3;
            int best = -999, bestVis = 0, bx = 0, by = 0;
            for (int ty = y - r; ty <= y + r; ty++)
            {
                for (int tx = x - r; tx <= x + r; tx++)
                {
                    if (!map.InBounds(tx, ty)) continue;
                    int occ = TileOwners.Occupant(map, tx, ty);
                    if (occ >= 0 && occ != n) continue;
                    if (map.LandArea(tx, ty) != area) continue;
                    int vis = map.VisibilityAt(tx, ty) & 0xF;
                    int s = vis * 4;
                    if (tx == 0 && ty == 0) s += 16;
                    if (map.EffectiveType(tx, ty) == TerrainCodes.Mountains) continue;
                    // 0x48810..0x48834: only tiles next to the ocean (area 1, FUN_0004d1c2 + FUN_00020fba) qualify.
                    if (!TileQueries.TouchesWater(map, tx, ty, out int wx, out int wy) || map.Area(wx, wy) != 1) continue;
                    {
                        int col = c.Natives.NearestColony(tx, ty, -1, area, out int d);
                        if (col >= 0)
                        {
                            if (d < 2) continue;
                            if ((int)c.Colony(col).Owner == n)
                            {
                                if (d == 2) continue;
                                if (d < 9) s -= (9 - d) * (9 - d);
                            }
                            else
                            {
                                if (d == 2) s -= 20;
                                int thr = Rep(c.Reports.Data807C2, area) == 0 ? 5 : 7;
                                if (d < thr) s -= (thr - d) * (thr - d);
                            }
                        }
                    }
                    bool free = true;
                    for (int k = 0; free && k < 9; k++)
                        for (int o = c.Stacks.At(tx + Directions.Dx8(k), ty + Directions.Dy8(k)); o >= 0; o = c.Stacks.Next(o))
                            if ((byte)c.Unit(o).Orders == 7 && o != unit) free = false;
                    if (!free) continue;
                    s -= SettlementPenalty(tx, ty, s8);
                    if (settle && vis > 3)
                    {
                        if (Rep(c.Reports.Data807C2, area) == 0) s += s >> 1;
                        if (type == 0) s *= 2;
                        s += s8 >> shift;
                        if (pr6 != 0) s += 16;
                    }
                    if (best <= s)
                    {
                        best = s;
                        bx = tx;
                        by = ty;
                        bestVis = vis;
                    }
                }
            }
            if (bestVis <= 0) return false;
            if (settle)
            {
                if (bx == x && by == y) u.Orders = (UnitOrders)7;
                else SetDest(bx, by, '2');
                result = Tail();
                return true;
            }
            AiGoals.AddPersistent(c.Ai, n, x, y, 6, 2);
            return false;
        }

        private int SettlementPenalty(int tx, int ty, int s8)
        {
            int si = c.Natives.NearestSettlement(tx, ty, -1, -1, out int d);
            if (si < 0) return 0;
            var s = c.State.Settlements[si];
            int setArea = map.LandArea(s.X, s.Y);
            if (Rep(c.Reports.Data807C2, setArea) == 0) d++;
            if (d >= 6) return 0;
            int tribe = c.Natives.TribeOf(s);
            int v = (NativeContext.Attitude(c.Natives.Tension(tribe, n)) + c.State.Tribes[tribe].Level + 3) * 2;
            if (area != setArea) v >>= 1;
            int p = v >> 1;
            if (d < 5) p += v;
            if (d < 4) p += v * 2;
            if (d < 3) p += v * 4;
            if (d < 2) p += v * 8;
            if ((s.Flags & 4) != 0) p *= 2;
            if (n == 1) p >>= 1;
            if (c.HasFather(n, FoundingFather.Pocahontas)) p >>= 1;
            if (n == 2) p >>= 2;
            if (s8 > 40) p >>= 1;
            return Math.Max(p - Rep(c.Reports.Data80882, setArea), 0);
        }

        /// <summary>0x48b7c: the colony a free colonist should join. True when one was chosen.</summary>
        private bool Join(out bool gone)
        {
            gone = false;
            int best = -1, bestV = 9999;
            for (int i = 0; i < c.State.Colonies.Count; i++)
            {
                var col = c.Colony(i);
                if ((int)col.Owner != n || map.LandArea(col.X, col.Y) != area) continue;
                if ((col.Byte1B & 0x10) == 0 && (byte)u.Specialty != 0x1b) continue;
                int cap = Math.Min(RadiusCapacity(c, col), 16);
                int v = AiContext.Distance(x, y, col.X, col.Y) >> 1;
                if (cap - col.Population > 0) v *= cap - col.Population;
                if (cap <= col.Population) v *= 2;
                if (c.StackCount(c.Stacks.At(col.X, col.Y), 2) + col.Population >= cap + 2) continue;
                if (v < bestV)
                {
                    bestV = v;
                    best = i;
                }
            }
            if (best < 0) return false;
            var target = c.Colony(best);
            if (target.X == x && target.Y == y)
            {
                c.Stacks.EndMoves(unit);
                c.Jobs.JoinColony(target, unit, 0);
                gone = true;
                return true;
            }
            SetDest(target, '3');
            return true;
        }

        /// <summary>0x48d88: loading and unloading in an own colony, then the ship and land logic.</summary>
        private bool Cargo()
        {
            if (Holds != 0 && ownDist == 0 && (ship || (sbyte)u.Home == ownCol))
            {
                var col = c.Colony(ownCol);
                for (int i = c.Stacks.Head(unit); i >= 0; i = c.Stacks.Next(i))
                    if ((byte)c.Unit(i).Orders == 1) c.Unit(i).Orders = 0;
                while (u.HoldCount != 0)
                {
                    int amt = UnitCargo.Unload(u, 0, out Goods g);
                    col.Stock[(int)g] += (short)amt;
                }
                if (ship)
                {
                    u.Home = 0xFF;
                    col.Byte8F = 0;
                }
                int free = Holds - u.HoldCount;
                if (type == 12) free = Math.Min(free, 1);
                if (ship && (col.Byte1B & 2) != 0 && type < 15 && ++u.Byte16 < 10 - Holds)
                {
                    u.Byte07 = (byte)'C';
                    return Step(8);
                }
                if (ship && warB && (u.Byte04 & 0x20) == 0)
                {
                    for (int i = c.Stacks.Head(unit); i >= 0 && c.Ai.NeedCounter[n] < 25; i = c.Stacks.Next(i))
                    {
                        var o = c.Unit(i);
                        var oi = c.TypeInfo(o);
                        if (AiContext.IsShip(o.Type) || (byte)oi.Size > free) continue;
                        bool board = ((byte)oi.Attack > 1 && o.Byte07 != 'G' && o.Byte07 != 'A' && stance == 0)
                                     || (o.Type == UnitType.Pioneer && !(sv == 0 && stance != 0));
                        if (!board) continue;
                        o.Orders = (UnitOrders)1;
                        free -= (byte)oi.Size;
                    }
                    c.Ai.NeedCounter[n] = 0;
                }
                LoadGoods(col, free);
            }
            if (!ship) return Land();
            return Ship();
        }

        private void LoadGoods(Colony col, int free)
        {
            int cap = ColonyContext.Capacity(col);
            while (free > 0 && warA)
            {
                int bestG = -1, bestS = -1;
                for (int g = 0; g < 16; g++)
                {
                    int v = col.Stock[g];
                    if (v < cap || g == 0)
                    {
                        if (g == 8) v = Math.Max(v + 23 - cap, 0);
                    }
                    else v *= 2;
                    if (g == 5) continue;
                    if (g is 14 or 15)
                    {
                        if (!ship || (col.Word90 & (1 << g)) == 0) continue;
                        v -= 100;
                    }
                    if (ship && g is 13 or 0) continue;
                    if (v == 0) continue;
                    int score;
                    int bid = c.Market.Bid(n, g);
                    if (ship) score = v * bid;
                    else
                    {
                        int m = bid;
                        while (m > 1)
                        {
                            if (rnd.Next(0, 3) != 0) break;
                            m--;
                        }
                        int thr = g == 13 ? 8 : 4;
                        score = m < thr ? (thr - m) * v - 5 * (m - 1) : -1;
                        if (v < 50) score = -1;
                    }
                    if (score > bestS)
                    {
                        bestS = score;
                        bestG = g;
                    }
                }
                if (bestG < 0) break;
                int amount = Math.Min((int)col.Stock[bestG], 100);
                col.Stock[bestG] -= (short)amount;
                UnitCargo.Load(c.Rules, u, (Goods)bestG, amount);
                free--;
                if (ship) u.Home = (byte)ownCol;
                else u.CargoAmounts[4] = 1;
            }
        }

        private bool Ship()
        {
            var amounts = new int[16];
            for (int s = 0; s < u.HoldCount; s++)
            {
                int g = (int)u.GetCargoType(s);
                if (g > 12 || g == 8)
                {
                    amounts[g] += u.CargoAmounts[s];
                    if (g > maxGood) maxGood = g;
                }
            }
            c.Stacks.GatherShip(unit);
            c2 = c.StackCount(unit, 2) - 1;
            c3 = c.StackCount(unit, 3);
            c4 = c.StackCount(unit, 4);
            c6 = c.StackCount(unit, 6);
            c5 = c.StackCount(unit, 5);
            rest = c2 - c3 - c4 - c5;
            if (gameFlag) c4 += c.StackCount(unit, 12);
            c.Stacks.MoveStack(unit, x, y);
            goal7 = AiGoals.PriorityAt(c.Ai, n, x, y, 7);
            goal1 = AiGoals.PriorityAt(c.Ai, n, x, y, 1);
            int bf = AiAssessment.BestFlagged(c, unit);
            if (bf >= 0)
            {
                if (AiAssessment.ColonyDemand(c, n) + AiAssessment.FounderValue(c, n, bf, -1) < 1)
                {
                    if (goal1 == 0)
                    {
                        rest += c3;
                        c3 = 0;
                    }
                }
                else
                {
                    freeHolds = rest;
                    c3 += rest;
                    rest = 0;
                }
            }
            LandingBits();
            if (bits != 0) Disembark();
            if (!transport && (rest != 0 || ((c2 != c3 || c.Ai.NeedCounter[n] > 24) && bits == 0)))
                if (ColonyDestination()) return Tail();

            var h = c.Header;
            if (gameFlag && type == 18 && !transport && c2 == 0 && h.RoyalForce[2] == 0 && c.Ai.ShipsAtEntry[n] == 0
                && h.RoyalForce[0] + h.RoyalForce[1] + h.RoyalForce[3] != 0)
                return HighSeas();
            if (c2 == 0 && maxGood < 0 && warB && !transport && c.Ai.ShipsAtEntry[n] < c.Ai.UnitsInEurope[n])
                return HighSeas();
            if (u.HoldCount != 0 && !transport)
            {
                if (maxGood >= 0)
                {
                    if (Deliver(amounts)) return Tail();
                    while (u.HoldCount != 0)
                    {
                        int amt = UnitCargo.Unload(u, 0, out Goods g);
                        c.Market.RecordSale(n, (int)g, amt);
                        int gold = (short)((byte)c.Market.Bid(n, (int)g) * amt);
                        var ns = c.Nation(n);
                        ns.Gold += gold;
                        ns.TradeTotals[(int)g] += gold;
                        ns.TradeTotals[16 + (int)g] += amt;
                    }
                }
                if (Holds == u.HoldCount || u.HoldCount > 1) return HighSeas();
            }
            return Land();
        }

        /// <summary>
        /// FUN_00038576 (0x49BF2/0x49C2E/0x4A014/0x4A1F4): AI go-to (11) to the nearest sea lane, tag 'E'; on
        /// success the nation's 0x8074A count goes up (0x386E8; kept here because the count is AI state).
        /// </summary>
        private bool HighSeas()
        {
            if (c.Transit.FindNearestHighSeas(unit, out _, out _) && n < 4) c.Ai.ShipsAtEntry[n]++;
            return Tail();
        }

        /// <summary>0x49680: which units of the ship's stack may land next to it (TypeFlags bits).</summary>
        private void LandingBits()
        {
            var ai = c.Ai;
            var rep = c.Reports;
            int h = map.Height;
            bool emptyTest = ai.EmptyAreas != 0;
            for (int k = 0; k < 8; k++)
            {
                int tx = x + Directions.Dx8(k), ty = y + Directions.Dy8(k);
                if (!map.InBounds(tx, ty) || map.IsWater(tx, ty)) continue;
                int occ = TileOwners.Occupant(map, tx, ty);
                if (occ >= 0 && occ != n) continue;
                int a = map.LandArea(tx, ty);
                int b = 0;
                if (a >= 0 && ai.AreaStance[n * 16 + a] != 0 && ty > 1 && ty <= h - 3)
                {
                    int r807c2 = Rep(rep.Data807C2, a), r80782 = Rep(rep.Data80782, a);
                    int w = c.State.Tail.Words80D82[a];
                    int turnTest = c.Header.Turn >> 4;
                    if ((byte)u.Orders == 11 && map.LandArea(u.DestX, u.DestY) == a) b = 0xFFFF;
                    if (c5 != 0 && ((r807c2 == 0 && w > 10) || r80782 < w >> 3)) b |= 0x20;
                    if (c3 != 0)
                    {
                        if (AiAssessment.AreaValue(c, n, a) > 0) b |= 0x40;
                        if (r80782 == 0) b |= 0x40;
                        bool keep = true;
                        if (ownCol >= 0 && ownArea == a)
                        {
                            if (ownDist < 8 - r807c2) b &= ~0x40;
                            if (ownDist > 11) keep = false;
                        }
                        if (keep && emptyTest && turnTest < r80782 + r807c2 * 4 && ai.NeedCounter[n] < 20) b &= ~0x40;
                        if (freeHolds != 0 && ai.AreaCounter[a] > 1) b &= ~0x40;
                        if (goal7 != 0 || goal1 != 0 || (ai.LandingAreas & (1 << a)) != 0) b |= 0x40;
                    }
                    if (c4 != 0 && gameFlag && RepHuman(rep.Data807C2, a) != 0) b |= 0x10;
                    if (c4 != 0 && !gameFlag)
                    {
                        // 0x49620: the stance of the tile's land area (a5 = 0x823AC + n*16 + a, set at 0x4943C).
                        if (ai.AreaStance[n * 16 + a] == 4) b |= 0x10;
                        if (c6 == 0 && emptyTest && turnTest < r80782 + r807c2 * 4 && ai.NeedCounter[n] < 20) b &= ~0x10;
                        if (r807c2 == 0 && (rep.Data80902[a] & 4) != 0 && anyDist < 7) b |= 0x10;
                        if ((rep.Data80902[a] & 8) != 0) b |= 0x10;
                    }
                    if (c4 != 0 && (goal7 != 0 || goal1 != 0 || (ai.InvasionAreas & (1 << a)) != 0)) b |= 0x10;
                }
                bits = b;
            }
            if (ai.Withdrawn) bits = 0;
        }

        /// <summary>0x49a3c: units of the stack whose type flags match the landing bits step ashore.</summary>
        private bool Disembark()
        {
            if (goal1 != 0 || goal7 != 0) transport = false;
            bool any = false, moved;
            do
            {
                moved = false;
                for (int i = c.Stacks.Head(unit); i >= 0; i = c.Stacks.Next(i))
                {
                    var o = c.Unit(i);
                    if (AiContext.IsShip(o.Type)) continue;
                    int d = AiAssessment.BestStandingTile(c, n, x, y, (bits & 0x40) != 0, o.Type == UnitType.Artillery);
                    if (((int)c.TypeInfo(o).Flags & bits) == 0 || d == 8) continue;
                    o.Byte05 = 0;
                    c.Mover.MoveUnit(i, x + Directions.Dx8(d), y + Directions.Dy8(d));
                    if (i < c.State.Units.Count) c.Stacks.EndMoves(i);
                    moved = any = true;
                    break;
                }
            } while (moved);
            if (any) c.Stacks.EndMoves(unit);
            return any;
        }

        /// <summary>0x49b6a: the colony the ship should sail to ('4').</summary>
        private bool ColonyDestination()
        {
            int human = c.Header.HumanNation;
            int best = -9999, bestCol = -1, bx = 0, by = 0;
            for (int i = 0; i < c.State.Colonies.Count; i++)
            {
                var col = c.Colony(i);
                if ((int)col.Owner != n) continue;
                if (col.X == x && col.Y == y) continue;
                int a = map.LandArea(col.X, col.Y);
                int st = a < 0 ? 5 : c.Ai.AreaStance[n * 16 + a];
                if (c3 != 0 && st == 0) continue;
                int s;
                if (c4 == 0)
                {
                    int cap16 = Math.Min(RadiusCapacity(c, col), 16);
                    int p = Math.Min((int)col.Population, 16);
                    s = (cap16 - col.Population) * 2 + rnd.Next(0, 8) + (17 - p) * (17 - p) * 4 + 8;
                    if (RepHuman(c.Reports.Data807C2, a) != 0) s += 20;
                    s += (col.Byte1B & 0x10) != 0 ? 25 : -25;
                }
                else
                {
                    if (st == 0) continue;
                    s = (a < 0 ? 0 : c.Reports.Data80902[a] & 7) * 8;
                    if (c.Ai.ArmedAreas != 0 && c4 > 1) s -= c4 * c.Ai.ArmedAreas * 8;
                    if (RepHuman(c.Reports.Data807C2, a) != 0) s += 50;
                    if ((col.Byte1B & 0x40) != 0) s += 60;
                    else if (c.Ai.EmptyAreas < 2 || c.Ai.NeedCounter[n] > 19) s += (col.Byte1B & 8) != 0 ? 45 : -15;
                    else s -= 45;
                }
                s += (sbyte)col.Byte8F;
                if ((col.Byte1B & 2) != 0)
                {
                    if (type != 16) s -= 50;
                }
                else if ((col.Byte1B & 1) != 0 && type < 17) s += (byte)info.Defense * 2 - 20;
                int tx = col.X, ty = col.Y;
                if ((col.Flags & 0x40) == 0)
                {
                    int sub = NearestCoastalColony(c, col.X, col.Y, n, out _);
                    if (sub < 0) continue;
                    tx = c.Colony(sub).X;
                    ty = c.Colony(sub).Y;
                }
                s = s - AiContext.Distance(x, y, tx, ty) / 2 - 1;
                if (best <= s)
                {
                    best = s;
                    bestCol = i;
                    bx = tx;
                    by = ty;
                }
            }
            if (bestCol < 0 || best <= (c4 != 0 ? 0 : -999)) return false;
            SetDest(bx, by, '4');
            return true;
        }

        /// <summary>0x49d6c: the own coastal colony to deliver the carried trade goods to ('P').</summary>
        private bool Deliver(int[] amounts)
        {
            int best = -1, bestCol = -1;
            for (int i = 0; i < c.State.Colonies.Count; i++)
            {
                var col = c.Colony(i);
                if ((int)col.Owner != n) continue;
                if (i == ownCol && ownDist == 0) continue;
                if ((col.Flags & 0x40) == 0 || i == (sbyte)u.Home) continue;
                int cap = ColonyContext.Capacity(col);
                if (maxGood == 8 && cap < amounts[8] + col.Stock[8]) continue;
                int s = 0;
                bool reject = false;
                for (int g = 0; g < 16; g++)
                {
                    if (amounts[g] == 0) continue;
                    if ((col.Word90 & (1 << g)) != 0 && col.Stock[g] > 99)
                    {
                        reject = true;
                        break;
                    }
                    int t = col.Stock[g] + amounts[g];
                    if (cap <= t) s -= (t - cap) * c.Market.Bid(n, g) * 4;
                    if (col.Byte8D == g) s += (sbyte)col.Byte8F * 4 + 32;
                    s = s + cap - col.Stock[g] - 1;
                }
                if (reject) continue;
                int a = map.LandArea(col.X, col.Y);
                if (maxGood == 15)
                {
                    if (RepHuman(c.Reports.Data807C2, a) != 0) s += 16;
                    for (int k = 0; k < 20; k++)
                    {
                        int occ = TileOwners.Occupant(map, col.X + Directions.Dx20(k), col.Y + Directions.Dy20(k));
                        if (occ < 0) continue;
                        if (occ < 4) s += 24;
                        else s += NativeContext.Attitude(c.Natives.Tension(occ - 4, n)) * 16;
                    }
                }
                if ((col.Byte1B & 2) != 0)
                {
                    if (type < 16) s = (byte)info.Defense * 8 + s - 80;
                }
                else if ((col.Byte1B & 1) != 0 && type < 16) s = (byte)info.Defense * 2 + s - 20;
                s /= AiContext.Distance(x, y, col.X, col.Y) / 4 + 1;
                if (best <= s)
                {
                    best = s;
                    bestCol = i;
                }
            }
            if (bestCol < 0) return false;
            SetDest(c.Colony(bestCol), 'P');
            return true;
        }

        /// <summary>0x4a020: ship needs, then the land-unit goals.</summary>
        private bool Land()
        {
            if (ship && (warA || warB) && c2 == 0 && !transport)
            {
                var needs = c.Ai.Needs;
                int best = -1, bi = -1;
                for (int i = 0; i < needs.Length; i++)
                {
                    ref var nd = ref needs[i];
                    if (nd.Colony < 0 || (sbyte)nd.A <= 0 || nd.Colony >= c.State.Colonies.Count) continue;
                    var col = c.Colony(nd.Colony);
                    if (nd.Colony == (sbyte)u.Home) continue;
                    if ((col.Byte1B & 2) != 0 && type < 16) continue;
                    int v = nd.Priority / (AiContext.Distance(x, y, col.X, col.Y) / 4 + 1);
                    if (best <= v)
                    {
                        if (!warA && nd.B == 0) continue;
                        best = v;
                        bi = i;
                    }
                }
                if (bi >= 0)
                {
                    ref var nd = ref needs[bi];
                    int a = (sbyte)nd.A;
                    int newA = Math.Max(u.HoldCount + a - Holds, 0);
                    nd.Priority = (short)(nd.Priority * newA / a);
                    nd.A = (byte)newA;
                    var col = c.Colony(nd.Colony);
                    if (newA == 0) nd.Colony = -1;
                    SetDest(col, '5');
                    return Tail();
                }
            }
            if (transport) return HighSeas();
            bool landLogic = !ship || c2 != 0 || maxGood >= 0 || !warB
                             || ((u.Byte04 & 0x20) == 0 && ((unit + c.Header.Turn) & 31) != 0);
            if (!landLogic) return HighSeas();
            switch (type)
            {
                case 12: return Wagon();
                case 10: return Treasure();
                case 3: return Missionary();
            }
            if (type is 5 or 2 && stance == 0 && ownArea == area && ownCol >= 0)
            {
                SetDest(c.Colony(ownCol), 'N');
                return Tail();
            }
            if (settle)
            {
                if ((byte)u.Orders == 11) return Tail();
                if ((sbyte)u.CargoAmounts[2] < 0) u.CargoAmounts[2] = (byte)(rnd.Next(1, 20) - 1);
                int tx, ty;
                if (u.Byte07 == '8' && u.CargoAmounts[1] != 0)
                {
                    tx = u.DestX;
                    ty = u.DestY;
                }
                else
                {
                    int k = u.CargoAmounts[2];
                    tx = x + Directions.Dx20(k) * 4;
                    ty = y + Directions.Dy20(k) * 4;
                }
                if (map.InBounds(tx, ty) && (c.Ai.Coarse[AiState.CoarseIndex(tx, ty)] & 6) == 0
                    && map.LandArea(tx, ty) == area && TileOwners.Occupant(map, tx, ty) < 0)
                {
                    u.CargoAmounts[1] = (byte)Math.Max(Math.Abs(tx - x) * 4, Math.Abs(ty - y) * 4);
                    if (u.CargoAmounts[0] > 8) u.CargoAmounts[0] -= 8;
                    SetDest(tx, ty, '8');
                    return Tail();
                }
            }
            if (!ship && Attack > 1 && (sbyte)u.Home >= 0 && (sbyte)u.Home < c.State.Colonies.Count)
            {
                var home = c.Colony((sbyte)u.Home);
                if ((home.Byte1B & 4) != 0 && (home.Byte1E != 0 || type != 4) && map.LandArea(home.X, home.Y) == area)
                {
                    home.Byte1B &= 0xFB;
                    if (home.Byte1E != 0) home.Byte1E--;
                    SetDest(home, 'W');
                    return Tail();
                }
            }
            if (type == 2 && !settle)
            {
                bool road = true;
                if (sett >= 0)
                {
                    int tribe = c.Natives.TribeOf(c.State.Settlements[sett]);
                    if (settDist <= c.Natives.ClaimRadius(tribe) && att < 3) road = false;
                }
                if (anyCol >= 0 && (int)c.Colony(anyCol).Owner != n && anyDist < 3) road = false;
                if (road)
                {
                    u.Orders = (UnitOrders)9;
                    u.Byte07 = (byte)'R';
                    return Tail();
                }
            }
            byte o = (byte)u.Orders;
            if (o is 0 or 10 or 5 or 6 || (o == 11 && u.DestX == x && u.DestY == y)
                || NativeUnitAi.ForeignNeighbour(c.Natives, x, y, n))
                return LocalStep();
            return Tail();
        }

        private bool Wagon()
        {
            if (u.CargoAmounts[4] == 0)
            {
                if (ownDist == 0)
                {
                    if ((sbyte)u.Home < 0) u.Home = (byte)ownCol;
                    if ((sbyte)u.Home == ownCol)
                    {
                        u.Byte07 = (byte)'U';
                        return Step(8);
                    }
                }
                if ((sbyte)u.Home < 0)
                {
                    if (area != ownArea)
                    {
                        c.Natives.DeleteUnit(unit);
                        return true;
                    }
                    u.Home = (byte)ownCol;
                    SetDest(c.Colony(ownCol), '5');
                }
                else SetDest(c.Colony((sbyte)u.Home), '5');
                return Tail();
            }
            int best = -1, bestD = 9999;
            for (int i = 0; i < c.State.Settlements.Count; i++)
            {
                var s = c.State.Settlements[i];
                if (map.LandArea(s.X, s.Y) != area) continue;
                int d = AiContext.Distance(x, y, s.X, s.Y);
                if ((s.Flags & 4) != 0) d = Math.Max(d >> 1, 1);
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            if (best < 0)
            {
                c.Natives.DeleteUnit(unit);
                return true;
            }
            var t = c.State.Settlements[best];
            SetDest(t.X, t.Y, '4');
            return Tail();
        }

        private bool Treasure()
        {
            if (ownDist == 0)
            {
                int amount = (byte)u.Specialty * 100;
                c.Nation(n).Gold += amount;
                if (!gameFlag) c.Services.TreasureFleet(n, unit, amount);
                c.Natives.DeleteUnit(unit);
                return true;
            }
            if (ownCol >= 0 && area == ownArea)
            {
                SetDest(c.Colony(ownCol), '5');
                return Tail();
            }
            int o = NearestOwnUnit(c, unit, out _);
            if (o >= 0 && map.LandArea(c.Unit(o).X, c.Unit(o).Y) == area)
            {
                SetDest(c.Unit(o).X, c.Unit(o).Y, '!');
                return Tail();
            }
            if (AiAssessment.EnemyNear(c, x, y, n, false) == c.Header.HumanNation)
            {
                c.Natives.DeleteUnit(unit);
                return true;
            }
            return Tail();
        }

        private bool Missionary()
        {
            int human = c.Header.HumanNation;
            int best = -999, bi = -1;
            for (int i = 0; i < c.State.Settlements.Count; i++)
            {
                var s = c.State.Settlements[i];
                if (map.LandArea(s.X, s.Y) != area) continue;
                int tribe = c.Natives.TribeOf(s);
                if ((s.Mission & 0x0F) == n && s.Mission != 0xFF)
                {
                    if (!(c.Nation(n).Gold > 2499 && c.Natives.Tension(tribe, human) < 75
                          // hunk74_start(0x82724 = tribe index, human): the tribe index is read as a nation number.
                          && (c.Natives.Relation(tribe, human) & 0x20) != 0
                          && c.Natives.Ranking[n] < c.Natives.Ranking[human]))
                        continue;
                }
                int d = AiContext.Distance(x, y, s.X, s.Y);
                int v = (c.Natives.Tension(tribe, n) << 3) / (d + 1);
                if ((s.Flags & 4) != 0) v += v >> 1;
                if (v > best)
                {
                    best = v;
                    bi = i;
                }
            }
            if (bi < 0)
            {
                u.Type = (UnitType)0;
                return Tail();
            }
            var t = c.State.Settlements[bi];
            SetDest(t.X, t.Y, 'J');
            return Tail();
        }

        /// <summary>0x4a980: one step to the best neighbouring tile (or stay).</summary>
        private bool LocalStep()
        {
            bool explore = AiAssessment.EnemyNear(c, x, y, n, true) < 0 || (!ship && Attack == 0);
            if (ship && gameFlag) explore = false;
            int w = map.Width, h = map.Height;
            if (ship && explore && c3 + c4 != 0 && bits == 0 && !gameFlag)
            {
                if ((u.Byte04 & 0x10) == 0)
                {
                    if (rnd.Next(0, 16) == 0)
                    {
                        int rx = rnd.Next(2, w - 3);
                        int ry = rnd.Next(2, h - 3);
                        if (map.IsWater(rx, ry) && map.Area(rx, ry) == 1 && AiContext.Distance(x, y, rx, ry) > 7)
                        {
                            u.Byte04 |= 0x10;
                            SetDest(rx, ry, 'D');
                            return Tail();
                        }
                    }
                }
                else if (rnd.Next(0, 48) == 0) u.Byte04 &= 0xEF;
            }

            int best = -999, attackBest = 0;
            dir = 8;
            for (int d = 0; d < 8; d++)
            {
                int tx = x + Directions.Dx8(d), ty = y + Directions.Dy8(d);
                if (!map.InBounds(tx, ty)) continue;
                int et = map.EffectiveType(tx, ty);
                bool water = et is TerrainCodes.Ocean or TerrainCodes.SeaLane;
                if (water && !(ship && map.Area(tx, ty) == 1)) continue;
                int owner = (sbyte)map.Owner(tx, ty);
                int top = c.Stacks.At(tx, ty);
                if (onWater && !ship && top >= 0 && owner != n) continue;
                if (ship && !water) continue;
                if (!ScoreTile(d, tx, ty, et, owner, top, explore, out int s, out int attack)) continue;
                if (best < s)
                {
                    best = s;
                    dir = d;
                    attackBest = attack;
                }
            }

            if (attackBest == 0 && !garrison)
            {
                if (((int)info.Flags & 1) != 0 && ownDist != 0)
                {
                    int p = AiGoals.PriorityAt(c.Ai, n, x, y, 0);
                    if (p != 0 && p < 5 && c.StackCount(unit, 2) < 2)
                    {
                        u.Byte07 = (byte)'B';
                        return Step(8);
                    }
                }
                if (((int)info.Flags & 4) != 0 && AiGoals.PriorityAt(c.Ai, n, x, y, 2) != 0 && c.StackCount(unit, 2) < 2)
                {
                    u.Byte07 = (byte)'e';
                    return Step(8);
                }
                if (Attack > 1 && !ship && c.Stacks.Head(unit) == c.Stacks.Bottom(unit))
                {
                    for (int k = 0; k < 8; k++)
                    {
                        int o = TileOwners.ColonyOwner(map, x + Directions.Dx8(k), y + Directions.Dy8(k));
                        if (o >= 0 && o != n)
                        {
                            u.Byte07 = (byte)'F';
                            return Step(8);
                        }
                    }
                }
                u.Byte07 = (byte)'9';
                return Step(dir);
            }
            if (attackBest == 0)
            {
                c.Colony(ownCol).Byte8E--;
                u.Byte07 = (byte)'G';
                return Step(8);
            }
            if (c.Stacks.MovesThirds(unit) - u.Byte05 < 3) dir = 8;
            u.Byte07 = (byte)'9';
            return Step(dir);
        }

        private bool ScoreTile(int d, int tx, int ty, int et, int owner, int top, bool explore, out int s, out int attack)
        {
            s = 0;
            attack = 0;
            var terrain = c.Rules.Terrain[et];
            int tRaw = map.Raw(tx, ty), tFlags = map.FlagsAt(tx, ty);
            bool river = (curRaw & TerrainCodes.River) != 0 && (tRaw & TerrainCodes.River) != 0;
            bool road = (curFlags & TerrainCodes.FlagRoad) != 0 && (tFlags & TerrainCodes.FlagRoad) != 0;
            int r;
            if (type == 5)
            {
                r = rnd.Next(1, 8);
                if (river && (d & 1) == 0) r += 2;
                else if (road) r += 1;
                else r -= (byte)terrain.MoveCost * 3;
            }
            else if (!settle && ((u.NationByte >> 4) != 0 || onWater))
            {
                r = rnd.Next(1, 5);
                if (top < 0 || owner != n) r += (byte)terrain.DefenseBonus * 4;
            }
            else if (!settle && ((int)info.Flags & 0x30) == 0)
            {
                r = rnd.Next(1, 3);
                r += gameFlag ? -(byte)terrain.DefenseBonus : (byte)terrain.DefenseBonus;
            }
            else if (!settle)
            {
                r = rnd.Next(1, 3);
                if (river) r += 1;
                else if (road) r += 1;
                else r -= (byte)terrain.MoveCost;
            }
            else r = ((map.VisibilityAt(tx, ty) & 0xF) + rnd.Next(1, 4)) >> 1;
            if (et == TerrainCodes.SeaLane) r -= 16;

            if (!ship && Attack > 1)
            {
                int co = TileOwners.ColonyOwner(map, tx, ty);
                if (co >= 0)
                {
                    if (co == n)
                    {
                        if (ownCol >= 0)
                        {
                            int f = c.Colony(ownCol).Byte1B;
                            if ((f & 0x40) != 0) r += 10;
                            else if ((f & 4) != 0) r += 6;
                            else if ((f & 0x10) != 0) r += 3;
                        }
                    }
                    else r += 16;
                }
            }

            s = r;
            bool target = top >= 0 || TileOwners.Occupant(map, tx, ty) >= 0;
            if (target && owner != n)
            {
                if (owner < 4)
                {
                    if ((c.Relation(n, owner) & 0x40) != 0 && type != 16 && (top < 0 || (int)c.Unit(top).Type != 16))
                        return false;
                    if (gameFlag && owner >= 0 && c.State.Players[owner].Control != PlayerControl.Human) return false;
                }
                else
                {
                    int tribe = owner - 4;
                    if (c.Natives.Tension(tribe, n) < 75 && (c.Relation(n, owner) & 2) == 0) return false;
                    if ((c.Relation(n, owner) & 2) != 0) s = r * 2;
                    if (Rep(c.Reports.Data807C2, area) == 0) return false;
                }
                if (Attack == 0) return false;
                attack = 1;
                int odds = c.Combat.Odds(unit, tx, ty);
                int hammers = c.StackCount(top, 0);
                int own = c.StackCount(unit, 2);
                int div = own > 0 ? own : 1;
                int hr = (byte)info.HammersRaw == 0 ? 1 : (byte)info.HammersRaw;
                int v = (short)((short)(odds * (short)((hammers + 1) / div)) / hr);
                bool colony = TileOwners.ColonyOwner(map, tx, ty) >= 0;
                bool village = map.SettlementTribe(tx, ty) >= 0;
                if (colony) v *= 3;
                if (village) v *= 2;
                if (type == 11 && !village && !colony) v = 0;
                if (n == c.Header.Words4AE[0] && !village && !colony && ownDist == 0) v >>= 1;
                int v2 = ((int)info.Flags & 0x10) != 0 && stance == 4 ? v * 3 : v;
                if (type is 1 or 4 && colony)
                {
                    int m11 = c.StackCount(top, 11);
                    if (m11 != 0)
                    {
                        int sum = 0;
                        for (int k = 0; k < 8; k++)
                        {
                            int o = c.Stacks.At(tx + Directions.Dx8(k), ty + Directions.Dy8(k));
                            if (o >= 0 && (c.Unit(o).NationByte & 0x0F) == n) sum += c.StackCount(o, 11);
                        }
                        if (sum <= m11) return false;
                    }
                }
                if (v2 > 999 || v2 < 0) v2 = 1000;
                if (v2 < 12 && !ship) s -= 999;
                else s += Math.Max(v2, 1) * 4;
            }

            int last = (sbyte)u.Byte0B;
            if (last >= 0 && last < 8)
            {
                int diff = Math.Abs(last - d);
                if (diff > 4) diff = 8 - diff;
                s -= 2 * diff * diff;
            }

            for (int k = 0; k < 8; k++)
            {
                int nx = tx + Directions.Dx8(k), ny = ty + Directions.Dy8(k);
                int o = TileOwners.UnitOwner(map, nx, ny);
                if (o >= 0 && o != n && (c.Relation(n, o) & 0x60) == 0x20 && Attack == 0)
                    for (int i = c.Stacks.At(nx, ny); i >= 0; i = c.Stacks.Next(i))
                        if ((byte)c.TypeInfo(c.Unit(i)).Attack != 0) s -= 10;
                if (ship && map.InBounds(nx, ny))
                {
                    int col = c.Colonies.ColonyAt(nx, ny);
                    if (col >= 0 && (c.Relation(n, (int)c.Colony(col).Owner) & 0x60) == 0x20)
                    {
                        var cc = c.Colony(col);
                        int k2 = 0;
                        if (ColonyContext.Has(cc, 1)) k2 = 20;
                        if (ColonyContext.Has(cc, 2)) k2 = 40;
                        for (int i = c.Stacks.At(nx, ny); i >= 0; i = c.Stacks.Next(i))
                            if (c.Unit(i).Type == UnitType.Artillery) k2 += 30;
                        s -= k2 * u.HoldCount;
                    }
                }
            }

            if (explore)
            {
                int px = x + Directions.Dx8(d) * 4, py = y + Directions.Dy8(d) * 4;
                int ci = AiState.CoarseIndex(px, py);
                if (ci >= 0 && ci < AiState.CoarseSize && c.Ai.Coarse[ci] == 0 && !map.IsWater(px, py) && map.InBounds(px, py))
                    s += 8;
                if (ship && d > 4 && d < 8 && x > map.Width >> 1) s += 4;
                for (int k = 0; k < 8; k++)
                {
                    int nx = px + Directions.Dx8(k), ny = py + Directions.Dy8(k);
                    if (!map.InBounds(nx, ny)) continue;
                    if (n < 4 && (map.VisibilityAt(nx, ny) & TerrainCodes.VisibleBit(n)) == 0 && (!map.IsWater(nx, ny) || ship))
                        s += 2;
                    if (TileOwners.UnitOwner(map, nx, ny) >= 0) s -= 2;
                    if (settle) s += (byte)c.Rules.Terrain[map.EffectiveType(nx, ny)].SiteValue;
                }
            }
            return true;
        }

        /// <summary>0x4b6ec: remember the direction; stay (fortify/sentry) or move one tile.</summary>
        private bool Step(int d)
        {
            u.Byte0B = (byte)d;
            if (d == 8)
            {
                if ((byte)u.Orders is not (5 or 6)) u.Orders = (UnitOrders)5;
                if ((u.Byte04 & 2) != 0) u.Orders = (UnitOrders)6;
            }
            else
            {
                int tx = x + Directions.Dx8(d), ty = y + Directions.Dy8(d);
                if (map.InBounds(tx, ty))
                {
                    u.Orders = (UnitOrders)12;
                    u.DestX = (byte)tx;
                    u.DestY = (byte)ty;
                }
            }
            return Tail();
        }

        /// <summary>0x4b774: idle units fortify (unless next to a colony at war), arrived units end their moves.</summary>
        private bool Tail()
        {
            byte o = (byte)u.Orders;
            if (o is 10 or 0)
            {
                u.Byte07 = (byte)'0';
                u.Orders = (UnitOrders)5;
                o = 5;
            }
            if (o == 5)
            {
                for (int k = 0; k < 8; k++)
                {
                    int co = TileOwners.ColonyOwner(map, u.X + Directions.Dx8(k), u.Y + Directions.Dy8(k));
                    if (co >= 0 && co != n && (c.Relation(n, co) & 0x40) != 0)
                    {
                        u.Orders = 0;
                        break;
                    }
                }
            }
            if ((byte)u.Orders == 11 && u.DestX == u.X && u.DestY == u.Y)
            {
                if (AiContext.IsShip(u.Type) && u.Byte07 == '1') u.Byte07 = (byte)'B';
                c.Stacks.EndMoves(unit);
            }
            return false;
        }
    }
}
