using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Units;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Ai;

/// <summary>
/// hunk92 FUN_0005c9a8(colony): the computer's colony manager, run for each of its colonies by FUN_0004cc12 before
/// the units move. It measures the threat round the colony, sets the colony's goal flags (+0x1B: 4 = too many
/// soldiers, 8 = too few, 0x10 = room to grow, 0x20 = clear forest, 0x40 = defended, 0x80 = improve land), lets units
/// standing on the colony join it or residents leave as soldiers / dragoons / pioneers / scouts, records the goods it
/// wants (+0x8D), buys tools, has roads and improvements made by an instant phantom pioneer, re-allocates every
/// colonist (food first, then the best tiles, lumber, carpenters, experts, the remaining colonists by value), chooses
/// what to build, trains colonists in its schools, pays the king for a free farmer / fisherman and buys emergency
/// horses.
/// </summary>
public static class AiColony
{
    private const int Food = 0, Lumber = 5, Ore = 6, Horses = 8, Tools = 14, Muskets = 15, Hammers = 16;
    private const int JobNone = 0x12, Colonist = 0x13, PioneerJob = 0x14, SoldierJob = 0x15, ScoutJob = 0x16,
        DragoonJob = 0x17, Servant = 0x19, Criminal = 0x1A, Convert = 0x1B, NoSpecialty = 0x1C;

    /// <summary>0x76CF6: {building, expert job, goods produced, job} for the six factory chains.</summary>
    private static ReadOnlySpan<byte> Factories =>
    [
        3, 15, 14, 15,
        39, 14, 6, 14,
        32, 12, 4, 12,
        27, 9, 1, 9,
        24, 10, 2, 10,
        21, 11, 3, 11,
    ];

    private sealed class Run92
    {
        public required AiContext C;
        public required ColonyActions Act;
        public required Colony Col;
        public int Index, Owner, Area, Cap, RadiusN, RadiusClass;
        public int Def, Adjacent, Surplus, Water, Sea, A54, A58, A5A, A60, A68, A4C, Tories, Stance;
        public int Farm, EFarm, ESea;
        public bool ToolsOk, Declared, WantFood;
        public readonly short[] Counts = new short[32];
        public readonly short[] JobCounts = new short[32];
        public readonly int[] Saved = new int[Colony.MaxColonists];
        public readonly bool[] Placed = new bool[Colony.MaxColonists];
        public readonly int[] Avail = new int[19];

        public ColonyContext Ctx => Act.Context;
        public ColonyJobs Jobs => Act.Jobs;
        public ColonyProduction P => Act.Production;
        public int Pop => Col.Population;
        public bool Has(int b) => ColonyContext.Has(Col, b);
    }

    /// <summary>FUN_0005c9a8: runs the colony manager for colony <paramref name="colony"/>.</summary>
    public static void Run(AiContext c, int colony)
    {
        var col = c.Colony(colony);
        var act = new ColonyActions(c.State, c.Rules, c.Random, colony, c.Map);
        var r = new Run92 { C = c, Act = act, Col = col, Index = colony, Owner = (int)col.Owner };
        Setup(r);
        Threat(r);
        TileTallies(r);
        GoalFlags(r);
        Reassign(r);
        act.Refresh();
        Needs(r);
        Improvements(r);
        AllocateJobs(r);
        ChooseBuild(r);
        Train(r);
        KingTax(r);
        Tail(r);
    }

    // ------------------------------------------------------------------ 1. setup (0x5C9A8..0x5CA9A)

    private static void Setup(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        col.CustomHouseExports[0] = 0;
        col.CustomHouseExports[1] = 0;
        r.Act.ComputeClaims();                                         // FUN_0004f87c
        r.Cap = ColonyContext.Capacity(col);                           // FUN_0004dbb6
        r.RadiusClass = r.Ctx.RadiusClass(col);                        // FUN_0004d5b4
        r.RadiusN = ColonyTables.RadiusTiles[r.RadiusClass];           // 0x7837B
        if ((sbyte)col.Byte8C < 127) col.Byte8C++;
        if ((sbyte)col.Byte8F < 127) col.Byte8F++;
        r.ToolsOk = col.Stock[Tools] >= 20;
        r.Area = c.Map.LandArea(col.X, col.Y);                         // FUN_00021098
        r.Stance = c.Ai.AreaStance[(r.Area & 0x0F) + r.Owner * 16];    // 0x823AC
        r.Declared = (c.Header.GameFlags & 1) != 0;
        int sol = r.Ctx.SonsOfLiberty(col);                            // FUN_0004d3ae
        r.Tories = r.Declared ? 0 : (col.Population * (100 - sol) + 50) / 100;
        int s = c.Natives.NearestSettlement(col.X, col.Y, -1, r.Area, out _);   // FUN_0005b730
        if (s >= 0)
        {
            int tribe = (int)c.State.Settlements[s].Owner - 4;
            c.Ai.NearestTribe = (short)tribe;                          // 0x82724
            c.Ai.NearestTribeNation = (short)(tribe + 4);              // 0x82726
        }
    }

    // ------------------------------------------------------------------ 2. threat (0x5CA9A..0x5CC8A)

    private static void Threat(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        int threat = 0, adj = 0;
        for (int dy = -5; dy <= 5; dy++)
            for (int dx = -5; dx <= 5; dx++)
            {
                int x = col.X + dx, y = col.Y + dy;
                if (!c.Map.InBounds(x, y)) continue;
                int head = c.Shared.Top(x, y);                         // FUN_00023908
                if (head < 0 || (c.Unit(head).NationByte & 0x0F) == r.Owner) continue;
                bool town = TileOwners.SettlementOwner(c.Map, x, y) >= 0;   // FUN_000211d6
                for (int u = head; u >= 0; u = c.Shared.Next(u))
                {
                    var unit = c.Unit(u);
                    if (AiContext.IsShip(unit.Type)) continue;
                    int owner = unit.NationByte & 0x0F;
                    int v = c.Strength(u, true);                       // FUN_00055cb4
                    if (owner < 4)
                    {
                        if (v < 2) v = 0;
                        if (c.IsHuman(owner)) v += v >> 1;
                        if (v != 0 && Math.Abs(dx) < 2 && Math.Abs(dy) < 2) adj++;
                    }
                    else
                    {
                        if (c.Natives.Tension(owner - 4, r.Owner) < 25) v = 0;       // FUN_00050cec
                        int home = unit.Home;
                        if (home < c.State.Settlements.Count && c.State.Settlements[home].Alarm[r.Owner] < 0x80) v = 0;
                    }
                    if (town) v >>= 1;
                    threat += (v * (8 - PathFinder.Distance(dx, dy))) >> 3;   // FUN_00025702
                }
            }
        col.Byte1E = (byte)(Math.Max(threat / (r.Ctx.LevelCount(col, 0) + 1), Math.Min(threat, 16)) >> 3);
        var tile = r.Ctx.TileUnits(col);
        int total = col.Population + tile.Count;
        int def = Math.Min(Math.Max((total - 1 < 0 ? total : total - 1) >> 1, (sbyte)col.Byte1E), total >> 1);
        if (r.Declared) def++;
        if (adj != 0 && total > 1) def = Math.Max(def, 1);
        col.Byte8E = (byte)def;
        foreach (int u in c.Shared.UnitsAt(col.X, col.Y))
        {
            var unit = c.Unit(u);
            if (AiContext.IsShip(unit.Type)) continue;
            if ((sbyte)unit.Home < 0) unit.Home = (byte)r.Index;
            if ((byte)c.TypeInfo(unit).Defense > 1 && def > 0) def--;
        }
        int homed = 0;
        for (int u = 0; u < c.State.Units.Count; u++)
        {
            var unit = c.Unit(u);
            if ((unit.NationByte & 0x0F) != r.Owner || AiContext.IsShip(unit.Type)) continue;
            if (unit.Home == r.Index && (byte)c.TypeInfo(unit).Defense > 1) homed++;
        }
        r.Def = def;
        r.Adjacent = adj;
        r.Surplus = def + homed - (sbyte)col.Byte8E;
    }

    // ------------------------------------------------------------------ 3. tile tallies (0x5CE0A..0x5CF64)

    private static void TileTallies(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        r.Water = r.Sea = r.A54 = r.A58 = r.A5A = r.A60 = r.A68 = r.A4C = 0;
        for (int i = 0; i < r.RadiusN; i++)
        {
            int x = col.X + Directions.Dx20(i), y = col.Y + Directions.Dy20(i);
            if (!c.Map.InBounds(x, y))
            {
                r.Water++;
                r.A54++;
                continue;
            }
            int t = c.Map.EffectiveType(x, y);                         // FUN_0002513a
            if (t is TerrainCodes.Ocean or TerrainCodes.SeaLane)
            {
                r.A54++;
                r.Sea++;
                r.Water++;
                r.A58++;
            }
            else if (t < 8 || t > 0x17)
            {
                int food = c.Rules.Terrain[t].Yields[0];               // 0x7A5D9
                if (food >= 3) r.A58++;
                if (food < 2) r.A54++;
            }
            else
            {
                r.A5A++;
                r.A54++;
                if (c.Rules.Terrain[t & 7].Yields[0] > 2) r.A60++;
            }
            if ((sbyte)col.TileWorkers[i] >= 0)
            {
                int f = c.Map.FlagsAt(x, y);                            // FUN_00020f4e
                if ((f & 0x0A) == 0) r.A68++;
                if (t < 8 && (f & 0x40) == 0) r.A4C++;
            }
        }
        if (r.Has(6)) r.Water = 0;
    }

    // ------------------------------------------------------------------ 4. goal flags (0x5CF64..0x5D1F2)

    private static void GoalFlags(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        int n = r.Owner;
        int pop = col.Population;
        int surplus = r.Surplus;
        col.Byte1B &= 7;
        if ((col.Flags & 0x10) != 0 && pop < 32)
        {
            col.Byte1B |= 0x10;
            col.Flags &= 0xEF;
        }
        if (r.Def > 0) col.Byte1B |= 0x40;
        int total = pop + r.Ctx.TileUnits(col).Count;
        int t = ((total * 3) >> 1) - c.Trait2(n) - (c.Header.Turn >> 7);
        int d = c.Trait2(n) + (r.Def != 0 ? 6 : 5);
        if (r.Stance == 4) d--;
        if (r.Stance == 0) t += 2;
        else if (r.Stance == 3) t += 1;
        int u52 = d != 0 ? t / d : 0;
        int area = r.Area & 0x0F;
        int f = c.Reports.Data80902[area];
        if (f == 0 && r.Stance != 0) u52 = 0;
        if ((f & 1) != 0)
        {
            if ((f & 6) == 0 || n == 2)
            {
                int rep = c.Reports.Data808C2[n * 16 + area];
                if (rep >= 2)
                {
                    int tribe = c.Ai.NearestTribe;
                    int s = c.Reports.Words806C4[n] * (n == 2 ? 4 : 2);
                    int v = rep * (n == 2 ? 8 : 4);
                    if (tribe >= 0 && tribe < 8 && c.Reports.Data80912[tribe] <= s
                        && c.Reports.Data8092A[tribe * 16 + area] < v
                        && (c.Natives.Tension(tribe, n) > 25 || n == 2))
                    {
                        // FUN_0003d8a6: relation bit 2 both ways.
                        c.Natives.SetRelation(n, tribe + 4, c.Natives.Relation(n, tribe + 4) | 2);
                        c.Natives.SetRelation(tribe + 4, n, c.Natives.Relation(tribe + 4, n) | 2);
                    }
                }
            }
            else u52 = Math.Min(u52, 1);
        }
        if (surplus < u52) col.Byte1B |= 8;
        if (u52 + (u52 > 1 ? 1 : 0) < surplus) col.Byte1B |= 4;
        if (r.A54 >= r.RadiusN - 1 && r.A5A > 1) col.Byte1B |= 0xA0;
        if (r.A58 < (pop + 3) >> 2 && r.A60 != 0 && r.A5A > 1) col.Byte1B |= 0xA0;
        if (r.A68 != 0 || r.A4C != 0) col.Byte1B |= 0x80;
        int rc2 = r.RadiusClass * 2;
        if (pop < 32 && pop < rc2 + AiUnits.RadiusCapacity(c, col) && pop - rc2 < r.RadiusN - r.Water)   // FUN_0004d5d4
            col.Byte1B |= 0x10;
    }

    // ------------------------------------------------------------------ 5. joining / leaving (0x5D1F2..0x5D5A0)

    private static void Reassign(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        var ctx = r.Ctx;
        Array.Clear(r.Counts);
        Array.Clear(r.JobCounts);
        for (int w = 0; w < col.Population; w++)
        {
            int spec = ctx.Specialty(col, w);
            if (!ColonyTables.IsExpert(spec)) spec = Colonist;
            if (spec >= 0 && spec < r.Counts.Length) r.Counts[spec]++;
        }

        if (ctx.TileUnits(col).Count != 0 && (col.Byte1B & 0x10) != 0)
        {
            bool changed = true;
            while (changed && col.Population < 32)
            {
                changed = false;
                int end = col.Population + ctx.TileUnits(col).Count;
                for (int w = col.Population; w < end && !changed; w++)
                {
                    int occ = ctx.Occupation(col, w);
                    int spec = ctx.Specialty(col, w);
                    bool join = false;
                    if (occ is SoldierJob or DragoonJob)
                    {
                        if ((r.Def < 0 && (col.Byte1B & 8) == 0)
                            || (ColonyTables.IsExpert(spec) && spec != SoldierJob && (r.Counts[Colonist] != 0 || r.Counts[SoldierJob] != 0))
                            || (col.Byte1B & 4) != 0)
                        {
                            join = true;
                            r.Def++;
                            col.Byte1B &= 0xFB;
                            if (r.Counts[SoldierJob] != 0) r.Counts[SoldierJob]--;
                            else if (r.Counts[Colonist] != 0) r.Counts[Colonist]--;
                        }
                    }
                    else if (occ == PioneerJob)
                    {
                        if (((col.Byte1B & 0x80) != 0 && !r.ToolsOk) || r.Stance == 0)
                        {
                            join = true;
                            r.ToolsOk = true;
                        }
                    }
                    else if (occ == ScoutJob)
                    {
                        if (r.Stance == 0 || col.Stock[Horses] < 52) join = true;
                    }
                    else if (occ == Colonist) join = true;
                    if (join)
                    {
                        r.Jobs.SetJob(col, w, JobNone);                // FUN_0004e1b6
                        changed = true;
                    }
                }
            }
        }

        if (col.Population <= 1) return;
        int pop = col.Population;
        int job = Colonist;
        bool flag = false;
        if (col.Stock[Horses] > 101 && !(pop < 10 && pop < AiUnits.RadiusCapacity(c, col)) && (col.Byte1B & 0x10) == 0)
        {
            job = ScoutJob;
            flag = true;
        }
        bool b3 = r.Stance == 0 && pop > 10 && c.Random.Next(0, 3) == 0 && (col.Byte1B & 0x10) == 0;   // FUN_00040406
        if (b3 && c.Reports.Data806D8[r.Owner * 0x13 + 2] == 0 && AiAssessment.ColonyDemand(c, r.Owner) != 0
            && col.Stock[Tools] > 19)
        {
            job = PioneerJob;
            flag = true;
        }
        if (((col.Byte1B & 0x48) != 0 || b3) && col.Stock[Muskets] > 49)
        {
            job = col.Stock[Horses] > 51 ? DragoonJob : SoldierJob;
            flag = true;
        }
        if (!flag) return;
        int target = job == DragoonJob ? SoldierJob : job;
        int best = -1, chosen = -1, lastSpec = -1;
        for (int w = 0; w < pop; w++)
        {
            int spec = ctx.Specialty(col, w);
            lastSpec = spec;
            if (spec == Convert) continue;
            int s;
            if (spec == target) s = 4;
            else if (!ColonyTables.IsExpert(spec)) s = 1;
            else if (target == SoldierJob && (col.Byte1B & 0x40) == 0) s = -99;
            else s = 0;
            if (spec == Servant) s += 1;
            if (spec == Criminal) s += 2;
            if (s >= best)
            {
                best = s;
                chosen = w;
            }
        }
        if (chosen < 0) return;
        if (ColonyTables.IsExpert(lastSpec) && lastSpec != target) ctx.SetSpecialty(col, chosen, NoSpecialty);
        r.Jobs.SetJob(col, chosen, job);
    }

    // ------------------------------------------------------------------ 6. wanted goods (0x5D5A0..0x5D6E8)

    /// <summary>FUN_0005c946(g, flag): records (or forgets) the goods the colony wants in +0x8D.</summary>
    private static void Want(Run92 r, int g, bool flag)
    {
        var col = r.Col;
        if (col.Stock[g] >= r.Cap || r.P.Production[g] != 0) flag = false;
        if (flag) col.Byte8D = (byte)g;
        else if (col.Byte8D == g) col.Byte8D = 0xFF;
    }

    private static void Needs(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        int n = r.Owner;
        Want(r, Muskets, col.Stock[Muskets] < (c.Trait0(n) + 2) * 50);
        int old = col.Byte8D;
        Want(r, 13, col.Stock[13] < 100 && c.Market.SellPrice(n, 13) < 4 && (col.Flags & 0x20) != 0);
        Want(r, Horses, col.Stock[Horses] < 50);
        Want(r, Tools, !r.ToolsOk && (col.Byte1B & 0x80) != 0);
        bool m = col.Stock[Muskets] > 49;
        bool tools = col.Byte8D == Tools;
        Want(r, Muskets, !((r.Def < 1 || m)
                           && ((sbyte)col.Byte8E != 1 || m || tools)
                           && ((col.Byte1B & 8) == 0 || m || tools)
                           && (old != Muskets || col.Byte8D != Muskets)));
        var nat = c.Nation(n);
        if (r.Def == 0 && col.Stock[Muskets] >= 200 && nat.Byte49 < 20)
        {
            nat.Byte49++;
            col.Stock[Muskets] -= 50;
        }
    }

    // ------------------------------------------------------------------ 7. tools, roads, improvements (0x5D6E8..0x5DBF0)

    private static void Improvements(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        int n = r.Owner;
        var nat = c.Nation(n);
        int turn = c.Header.Turn;
        if (((col.Byte1B & 0x80) != 0 || turn % 10 == 0) && !r.ToolsOk)
        {
            int price = 20 * c.Market.SellPrice(n, Tools);
            if (nat.Gold >= price)
            {
                nat.Gold -= price;
                c.Market.RecordPurchase(n, Tools, 20);                 // FUN_0006e706
                col.Stock[Tools] += 20;
                r.ToolsOk = true;
            }
        }
        if (r.ToolsOk && turn % 7 == 0)
        {
            if (BuildRoadTowardsNeighbour(r))
            {
                col.Stock[Tools] -= (short)Math.Min(20, (int)col.Stock[Tools]);
                col.Byte8C = 0;
            }
        }
        if ((col.Byte1B & 0x80) != 0 && r.ToolsOk && turn % 7 != 0)
            ImproveTile(r);
    }

    /// <summary>
    /// hunk92_start (0x5C620): walks the route from the colony towards a random other colony of the owner in the
    /// same land area (one in k−2+1 chance each) and has a phantom pioneer finish a road on the first unroaded tile.
    /// The walk position carries over from one candidate colony to the next, as in the original.
    /// </summary>
    private static bool BuildRoadTowardsNeighbour(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        int n = r.Owner;
        int x = col.X, y = col.Y;
        int area = c.Map.LandArea(x, y);
        int k = c.Reports.Data807C2[n * 16 + (area & 0x0F)];
        if (k < 2) return false;
        int count = Math.Min((int)c.Header.ColonyCount, c.State.Colonies.Count);
        for (int j = 0; j < count; j++)
        {
            var other = c.Colony(j);
            if ((int)other.Owner != n || j == r.Index) continue;
            int tx = other.X, ty = other.Y;
            if (Math.Abs(tx - x) >= 7 && Math.Abs(ty - y) >= 7) continue;
            if (c.Map.LandArea(tx, ty) != area) continue;
            if (c.Random.Next(0, k - 2) != 0) continue;
            var path = c.Path;
            path.Uniform = true;                                       // 0x77816
            path.Nation = -1;                                          // 0x77818
            path.TargetX = tx;                                         // 0x81306
            path.TargetY = ty;                                         // 0x81308
            path.UnitType = 1;                                         // 0x77814
            bool none = true;
            do
            {
                int dir = path.FindDirection(x, y, 99);                // FUN_0002c7c2
                if (dir < 0 || dir == 8) break;
                x += Directions.Dx8(dir);
                y += Directions.Dy8(dir);
                if (x == tx && y == ty) break;
                if (TileOwners.SettlementOwner(c.Map, x, y) < 0 && (c.Map.FlagsAt(x, y) & 0x0A) == 0) none = false;
            } while (none);
            path.Uniform = false;
            if (none) continue;
            int occ = TileOwners.Occupant(c.Map, x, y);                // FUN_0002121c
            if (occ >= 0 && occ != n) continue;
            int enemy = TileOwners.EnemyImprovedOwner(c.State, c.Map, x, y, n);   // FUN_00021248
            if (enemy >= 0 && enemy != n) continue;
            int t = c.Map.EffectiveType(x, y);
            if ((sbyte)col.Byte8C < c.Rules.Terrain[t].WorkTurns + 2) return false;
            int u = c.Shared.Create(c.Rules, UnitType.Pioneer, n, x, y);       // FUN_00029dc2
            if (u < 0) return false;
            c.Unit(u).Byte16 = 99;
            c.Pioneer.BuildRoad(u);                                    // FUN_0003743e
            c.Natives.DeleteUnit(u);                                   // FUN_00029e82
            return true;
        }
        return false;
    }

    /// <summary>0x5D8B0..0x5DBF0: picks the best tile to plow / clear / road and has a phantom pioneer do it at once.</summary>
    private static void ImproveTile(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        var act = r.Act;
        int n = r.Owner;
        int area = r.Area & 0x0F;
        bool clearing = (col.Byte1B & 0x20) != 0;
        int best = int.MinValue, bx = -1, by = -1;
        for (int i = 0; i < r.RadiusN; i++)
        {
            int dx = Directions.Dx20(i), dy = Directions.Dy20(i);
            int x = col.X + dx, y = col.Y + dy;
            if (!c.Map.InBounds(x, y)) continue;
            if (TerrainCodes.IsWaterType(c.Map.Raw(x, y) & TerrainCodes.TypeMask)) continue;
            int cell = (dx + 2) * 5 + dy + 2;
            if (act.TileFlags[cell] != 0) continue;
            int t = c.Map.EffectiveType(x, y);
            int res = (int)c.Map.ResourceAt(x, y);                          // FUN_000212c2
            int v = res >= 0 && res < c.Rules.Resources.Count ? c.Rules.Resources[res].SiteValue : c.Rules.Terrain[t].SiteValue;
            bool forest = t >= 8 && t <= 0x17;
            int f = c.Map.FlagsAt(x, y);
            if (!clearing || !forest)
            {
                int w = (sbyte)col.TileWorkers[i];
                if (w >= 0)
                {
                    int occ = r.Ctx.Occupation(col, w);
                    int mask = occ < 4 ? 0x40 : 0x0A;
                    if ((f & mask) == 0) v *= 2;
                }
                if ((f & 0x0A) != 0 && (f & 0x40) != 0) continue;
            }
            else v *= 2;
            int claim = act.Claims[cell];
            if (claim >= 0)
            {
                int p = 4 - c.Natives.Tension(claim - 4, n);
                if (res >= 0) p *= 2;
                if ((c.Reports.Data80902[area] & 1) != 0 && (col.Flags & 0x20) == 0)
                {
                    if (!clearing) continue;
                    p *= 2;
                }
                if (c.Nation(n).Gold < 2000) p *= 2;
                else p >>= 1;
                v -= p;
            }
            if (v > best)
            {
                best = v;
                bx = x;
                by = y;
            }
        }
        if (bx < 0) return;
        if (TileOwners.Occupant(c.Map, bx, by) != n)
            for (int k = 0; k < 8; k++)
            {
                int o = TileOwners.Occupant(c.Map, bx + Directions.Dx8(k), by + Directions.Dy8(k));
                if (o >= 0 && o < 4 && c.IsHuman(o)) return;
            }
        int tt = c.Map.EffectiveType(bx, by);
        bool clear = tt >= 8 && tt <= 0x17 && clearing;
        if (c.Rules.Terrain[tt].WorkTurns + (clear ? 4 : 2) > (sbyte)col.Byte8C) return;
        int u = c.Shared.Create(c.Rules, UnitType.Pioneer, n, bx, by);
        if (u < 0) return;
        c.Unit(u).Byte16 = 99;
        bool done;
        int flags = c.Map.FlagsAt(bx, by);
        bool plowed = (flags & TerrainCodes.FlagPlowed) != 0, road = (flags & TerrainCodes.RoadMask) != 0;
        if (clear) done = c.Pioneer.PlowOrClear(u);                    // FUN_00037058
        else
        {
            int slot = ColonyContext.TileSlot(bx - col.X + 2, by - col.Y + 2);
            int worker = slot >= 0 ? (sbyte)col.TileWorkers[slot] : -1;
            int occ = worker >= 0 ? r.Ctx.Occupation(col, worker) : -1;
            if (occ >= 0 && occ < 4 && !plowed) done = c.Pioneer.PlowOrClear(u);
            else if (occ > 3 && !road) done = c.Pioneer.BuildRoad(u);
            else if (tt < 2 || tt > 7) done = !road && c.Pioneer.BuildRoad(u);
            else done = !plowed && c.Pioneer.PlowOrClear(u);
        }
        c.Natives.DeleteUnit(u);
        if (done)
        {
            col.Stock[Tools] -= (short)Math.Min(20, (int)col.Stock[Tools]);
            col.Byte8C = 0;
        }
    }

    // ------------------------------------------------------------------ 8. job allocation (0x5DC22..0x5E7A0)

    private static void Place(Run92 r, int w)
    {
        r.Placed[w] = true;
        r.Act.Refresh();                                               // FUN_0004f0a8
    }

    private static void AllocateJobs(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        var act = r.Act;
        var ctx = r.Ctx;
        int pop = col.Population;
        Array.Clear(r.Placed);
        for (int w = 0; w < pop; w++)
        {
            r.Saved[w] = ctx.Specialty(col, w);                        // FUN_0004dfb2
            ColonyContext.SetTimer(col, w, 0);                         // FUN_0004de38
            r.Jobs.SetJob(col, w, JobNone);
        }
        for (int i = 0; i < 20; i++) col.TileWorkers[i] = 0xFF;
        for (int j = 0; j < 19; j++) r.Avail[j] = (int)act.Availability(0, j);   // FUN_00050684
        act.Refresh();

        bool b22 = pop < r.RadiusN * 2;
        bool b3 = col.Stock[Horses] > 1 && col.Stock[Horses] < r.Cap;
        bool b4 = b22 || b3;
        if (b4 || col.Stock[Food] < 75) FoodPhase(r, b22, b3, b4);
        act.AiPlacement = true;                                        // 0x783B0

        bool lumberSet = false;
        if ((r.Water == 0 || pop < r.RadiusN - r.Water) && pop < AiUnits.RadiusCapacity(c, col))
        {
            int best = -1, pick = -1;
            for (int w = 0; w < pop; w++)
            {
                if (r.Placed[w] || act.BestTile(w, -2) != 0) continue;
                int s = act.BestScore << 2;
                if (!ColonyTables.IsExpert(r.Saved[w])) s++;
                if (r.Saved[w] == 0) s += 2;                           // == 0x82702, never written (always 0)
                if (s > best && act.BestYield >= 2)
                {
                    best = s;
                    pick = w;
                }
            }
            if (pick >= 0 && act.BestTile(pick, -1) == 0)
            {
                Place(r, pick);
                lumberSet = ctx.Occupation(col, pick) == Lumber;
            }
        }

        bool lumberFlag = (col.Byte1D & 0x80) == 0;
        if (lumberFlag) LumberPhase(r, lumberSet);
        TileExperts(r, lumberFlag);
        BuildingExperts(r);
        Remaining(r, lumberFlag ? 1 : 0);
    }

    private static void FoodPhase(Run92 r, bool b22, bool b3, bool b4)
    {
        var col = r.Col;
        var act = r.Act;
        int pop = col.Population;
        for (int w = 0; w < pop && (b22 || r.P.Production[Food] <= r.P.Consumption[Food] || b3); w++)
        {
            if (r.Placed[w]) continue;
            int spec = r.Saved[w];
            if (!(spec == 0 || (spec == 8 && r.Has(6)))) continue;
            if (act.BestTile(w, spec) != 0) continue;                 // FUN_0004fa4c
            if (act.BestYield < 3)
            {
                ColonyJobs.ReleaseTile(col, w);                        // FUN_0004e7e0
                r.Jobs.SetJob(col, w, JobNone);
                return;
            }
            Place(r, w);
        }
        for (int k = 0; k < 2; k++)
            for (int w = 0; w < pop
                 && ((r.P.Deficit[Food] != 0 && r.P.Deficit[Food] * 16 >= col.Stock[Food]) || b4); w++)
            {
                if (r.Placed[w]) continue;
                bool sated = r.P.Deficit[Food] * 16 < col.Stock[Food];
                int spec = r.Saved[w];
                if (ColonyTables.IsExpert(spec) && (sated || k == 0)) continue;
                if (sated && k == 0 && spec != Convert) continue;
                if (act.BestTile(w, -1) != 0) continue;
                if (act.BestYield < 3 || (sated && act.BestYield < 5))
                {
                    ColonyJobs.ReleaseTile(col, w);
                    r.Jobs.SetJob(col, w, JobNone);
                    return;
                }
                Place(r, w);
            }
    }

    private static void LumberPhase(Run92 r, bool lumberSet)
    {
        var c = r.C;
        var col = r.Col;
        var act = r.Act;
        var ctx = r.Ctx;
        int pop = col.Population;
        if (!lumberSet && col.Stock[Lumber] < 10)
            for (int k = 0; k < 3; k++)
                for (int w = 0; w < pop && r.P.Production[Lumber] == 0; w++)
                {
                    if (r.Placed[w]) continue;
                    if (k == 0 && r.Saved[w] != Lumber) continue;
                    if (k == 1 && ColonyTables.IsExpert(r.Saved[w])) continue;
                    if (act.BestTile(w, Lumber) != 0) continue;
                    Place(r, w);
                    lumberSet = true;
                }
        // The lumber cheat (0x5E066): 100 free lumber every eighth turn, for 200 gold when there is any.
        if (!lumberSet && col.Stock[Lumber] < 2 && (c.Header.Turn & 7) == 0)
        {
            col.Stock[Lumber] += 100;
            var nat = c.Nation(r.Owner);
            if (nat.Gold >= 200) nat.Gold -= 200;
        }
        if (col.Stock[Lumber] + r.P.Production[Lumber] < 2) return;
        for (int k = 0; k < 4; k++)
            for (int w = 0; w < pop && r.P.Production[Hammers] == 0; w++)
            {
                if (r.Placed[w]) continue;
                int saved = r.Saved[w];
                if (k == 0 && saved != 0x0D) continue;
                if (k == 1 && saved != NoSpecialty) continue;
                if (k == 2 && saved != Servant) continue;
                if (saved is Criminal or Servant) ctx.SetSpecialty(col, w, NoSpecialty);
                if (!ColonyTables.IsExpert(saved) && r.Counts[0x0D] == 0 && pop >= 6
                    && c.Random.Next(0, 16 - c.Difficulty) == 0)
                    ctx.SetSpecialty(col, w, 0x0D);
                r.Jobs.SetJob(col, w, 0x0D);
                r.JobCounts[0x0D]++;
                Place(r, w);
            }
    }

    private static void TileExperts(Run92 r, bool flag)
    {
        var col = r.Col;
        int pop = col.Population;
        for (int w = 0; w < pop; w++)
        {
            int spec = r.Saved[w];
            if (r.Placed[w] || !ColonyTables.IsExpert(spec) || spec >= 9 || spec is 0 or 8) continue;
            if (spec == Lumber)
            {
                if (!flag) flag = true;
                else if ((col.Byte1B & 0x20) == 0 && r.P.Shortage[Lumber] == 0) continue;
            }
            if (col.Stock[spec] <= r.Cap && r.Act.BestTile(w, spec) == 0) Place(r, w);
        }
    }

    private static void BuildingExperts(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        int pop = col.Population;
        for (int w = 0; w < pop; w++)
        {
            int spec = r.Saved[w];
            if (r.Placed[w] || !ColonyTables.IsExpert(spec) || spec < 9 || spec > 17) continue;
            if (r.Avail[spec] == 0 || r.JobCounts[spec] >= 3) continue;
            bool place;
            switch (spec)
            {
                case 13:
                    if ((col.Byte1D & 0x80) != 0 && r.Counts[13] > 1)
                    {
                        r.Ctx.SetSpecialty(col, w, NoSpecialty);
                        r.Saved[w] = NoSpecialty;
                        r.Counts[13]--;
                        place = false;
                    }
                    else place = r.P.Shortage[Lumber] == 0 && col.Stock[Lumber] + r.P.Production[Lumber] != 0;
                    break;
                case 16:
                    if ((c.Header.GameFlags & 0x100) != 0)
                    {
                        r.Ctx.SetSpecialty(col, w, NoSpecialty);
                        r.Saved[w] = NoSpecialty;
                        r.Counts[16]--;
                        place = false;
                    }
                    else place = true;
                    break;
                case 17:
                    place = !r.Declared;
                    break;
                default:
                {
                    int input = ColonyTables.InputOf(spec);            // 0x782F8
                    if (input < 0 || r.P.Shortage[input] != 0) continue;
                    place = col.Stock[input] > 0 || r.P.Production[input] != 0;
                    break;
                }
            }
            if (!place) continue;
            r.Jobs.SetJob(col, w, spec);
            r.JobCounts[spec]++;
            Place(r, w);
        }
    }

    private static readonly sbyte[] RawOfJob = [1, 2, 3, 4, 5, 6, 14, -1, -1];

    private static void Remaining(Run92 r, int a)
    {
        var c = r.C;
        var col = r.Col;
        var act = r.Act;
        int n = r.Owner;
        int human = c.Header.HumanNation;
        var rank = c.Natives.Ranking;
        bool humanRankOk = human >= 0 && human < 4;
        int pop = col.Population;
        for (int w = 0; w < pop; w++)
        {
            if (r.Placed[w]) continue;
            act.BestTile(w, -2);
            int best = 0, bj = 0x0D;
            for (int job = 9; job <= 17; job++)
            {
                if (r.Avail[job] == 0 || r.JobCounts[job] >= 3) continue;
                r.Jobs.SetJob(col, w, job);
                int raw = RawOfJob[job - 9];
                var p = ColonyProduction.Compute(r.Ctx, col);
                if (raw >= 0)
                {
                    a = col.Stock[raw] + p.Production[raw] - p.Consumption[raw];
                    if (a < 0) continue;
                    if (a == 0) a = 1;
                }
                int y = Math.Min(ColonyProduction.IndoorYield(r.Ctx, col, w, out int g), a);   // FUN_0004ee5a
                int val;
                if (g < 16)
                {
                    if (g is 14 or 15)
                    {
                        val = c.Market.SellPrice(n, g) + 4;
                        if (c.Header.Turn > 49 && humanRankOk && rank[human] <= rank[n]) val *= 2;
                    }
                    else val = c.Market.SellPrice(n, g) - c.Market.SellPrice(n, g - 8);
                }
                else
                {
                    int pg = g >= 0 && g < p.Production.Length ? p.Production[g] : 0;
                    val = 3;
                    if (job == 0x11) val = StatesmanValue(r, pg, human, humanRankOk);
                    else if (job == 0x0D) val = Math.Max(1, (5 - pg / 3) >> ((col.Byte1D & 0x80) != 0 ? 1 : 0));
                    else if (job == 0x10) val = Math.Max(1, 3 + 6 - c.Header.Turn / 100 - (pg >> 1));
                }
                int sc = (y * 8 + 5) * val;
                if (sc > best)
                {
                    best = sc;
                    bj = job;
                }
            }
            r.Jobs.SetJob(col, w, JobNone);
            if (act.BestScore < best)
            {
                r.Jobs.SetJob(col, w, bj);
                r.JobCounts[bj]++;
            }
            else
            {
                act.BestTile(w, -1);
                if (act.BestYield == 0)
                {
                    var p = ColonyProduction.Compute(r.Ctx, col);
                    int j = !r.Has(0x25) || !(p.Consumption[Lumber] < col.Stock[Lumber] + p.Production[Lumber])
                            || r.JobCounts[16] > 2 ? 0x0D : 0x10;
                    r.Jobs.SetJob(col, w, j);
                    r.JobCounts[j]++;
                }
            }
            act.Refresh();
        }
    }

    /// <summary>0x5E5A0..0x5E680: worth of a statesman's bells.</summary>
    private static int StatesmanValue(Run92 r, int produced, int human, bool humanRankOk)
    {
        var c = r.C;
        var col = r.Col;
        int n = r.Owner;
        var rank = c.Natives.Ranking;
        int pop = col.Population;
        int s = col.Bytes95[1] * 4 + r.Ctx.LevelCount(col, 0x13) * 4 + r.Tories + 7;
        if (r.Tories > 9) s *= 2;
        if (c.HasFather(n, FoundingFather.ThomasJefferson)) s *= 2;
        int year = c.Header.Year;
        if (year < 1540) s = 0;
        if (year > 1600) s *= 2;
        if (year > 1700) s *= 2;
        if (r.Declared) s = 0;
        if (pop < 4) s >>= 1;
        if (pop < 6) s >>= 1;
        if (humanRankOk)
        {
            if (rank[human] < rank[n]) s >>= 1;
            if (rank[n] < rank[human]) s *= 2;
        }
        if ((c.Nation(n).Flags & 4) != 0) s >>= 1;
        return ColonyTables.Clamp(s - produced, 1, 100);
    }

    // ------------------------------------------------------------------ 9. build choice (0x5E7A0..0x5EDC8)

    /// <summary>FUN_0005c85a(b): selects building b, or its first buildable predecessor. 0 = selected (chain ends).</summary>
    private static int Try(Run92 r, int b)
    {
        int result = 1;
        if (b >= 0 && b < r.C.Rules.Buildings.Count && !r.Has(b))
        {
            result = 0;
            if (r.Act.Build.CanBuild(r.Col, b)) r.Col.Production = (byte)b;   // FUN_00050892
            else if (Try(r, r.C.Rules.Buildings[b].Previous) != 0) result = 1;
        }
        if (result == 0) r.Col.Flags &= 0x7F;
        return result;
    }

    /// <summary>FUN_0005c934(t): selects unit type t.</summary>
    private static void SelectUnit(Run92 r, int type)
    {
        r.Col.Flags &= 0x7F;
        r.Col.Production = (byte)(type + 31);
    }

    /// <summary>FUN_0004d546: last building of the upgrade chain starting at b.</summary>
    private static int ChainTop(Rules.GameRules rules, int b)
    {
        for (int guard = 0; guard < 8 && b >= 0 && b < rules.Buildings.Count && rules.Buildings[b].Next >= 0; guard++)
            b = rules.Buildings[b].Next;
        return b;
    }

    private static void ChooseBuild(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        var ctx = r.Ctx;
        int n = r.Owner;
        int pop = col.Population;
        int farm = r.Act.Residents(0).Count + r.Act.Residents(8).Count;   // FUN_0004e4b8
        int eF = 0, eS = 0;                                            // FUN_0004e4ee
        for (int w = 0; w < pop; w++)
        {
            if (col.Specialties[w] == 0) eF++;
            if (col.Specialties[w] == 8) eS++;
        }
        r.EFarm = eF;
        r.ESea = eS;
        r.Farm = farm;
        r.WantFood = (farm > pop >> 1 && farm > 1) || r.P.Shortage[Food] != 0;
        col.Byte1D &= 0x7F;
        col.Production = 0xFF;
        int experts = 0, skill = 0;
        int all = pop + ctx.TileUnits(col).Count;
        for (int w = 0; w < all; w++)
        {
            int spec = w < pop ? r.Saved[w] : ctx.Specialty(col, w);
            if (!ColonyTables.IsExpert(spec)) continue;
            experts++;
            if (spec >= 0 && spec < c.Rules.Jobs.Count) skill = Math.Max(skill, c.Rules.Jobs[spec].SkillLevel % 4);
        }
        if (!BuildChain(r, experts, skill)) return;
        col.Byte1D |= 0x80;
    }

    /// <summary>The build chain; false when a choice ended it without setting +0x1D bit 7.</summary>
    private static bool BuildChain(Run92 r, int experts, int skill)
    {
        var c = r.C;
        var col = r.Col;
        int n = r.Owner;
        int pop = col.Population;
        int human = c.Header.HumanNation;
        var rep = c.Reports;
        var p = r.P;
        if (r.RadiusN - r.Water <= pop || (r.Water != 0 && r.WantFood))
            if (Try(r, 6) == 0)
            {
                r.WantFood = false;
                return false;
            }
        if (Try(r, 0) == 0) return false;
        if (col.Stock[Horses] > 1 && Try(r, 0x11) == 0) return false;
        if (pop <= 3) return true;
        if (col.Bytes95[0] < pop / 6 && col.Bytes95[0] == 0 && Try(r, 0x10) == 0) return false;
        int humanArmed = human >= 0 && human < 4 ? rep.Data806CC[human] : 0;
        if (pop > 5 && ((col.Byte1B & 3) != 0 || rep.Data806CC[n] < humanArmed - 2 || pop > 11) && Try(r, 0x12) == 0)
            return false;
        int area = r.Area & 0x0F;
        if ((col.Flags & 0x20) == 0 && c.Header.Year < 1600 && (rep.Data80902[area] & 1) != 0
            && c.Natives.Tension(c.Ai.NearestTribe, n) < 50 && r.Adjacent == 0)
        {
            SelectUnit(r, (int)UnitType.WagonTrain);
            return false;
        }
        if (skill >= 1 && pop + experts >= 4 && Try(r, 0x0C) == 0) return false;
        if (pop < 6) col.Byte1D |= 0x80;
        int diff = c.Difficulty;
        if ((((c.Market.SellPrice(n, Muskets) + diff / 2 >= 4 || c.Header.Turn > 80) && pop >= 6
              && (col.Stock[Tools] >= 40 || p.Production[Tools] != 0)) || r.Counts[15] != 0) && Try(r, 3) == 0)
            return false;
        if (r.Counts[16] != 0 && Try(r, 0x25) == 0) return false;
        if (Try(r, 0x24) == 0) return false;
        if (Try(r, 1) == 0) return false;
        if (c.Market.SellPrice(n, Muskets) >= 4 && pop >= 4 && (col.Stock[Ore] >= 40 || p.Production[Ore] != 0)
            && Try(r, 0x28) == 0) return false;
        if (col.Bytes95[0] < pop / 6 && Try(r, 0x10) == 0) return false;
        if (p.Production[18] >= 24 && Try(r, 0x14) == 0) return false;
        if (p.Production[18] >= 4 && Try(r, 0x14) == 0) return false;
        if (skill >= 2 && pop + experts >= 10 && Try(r, 0x0D) == 0) return false;
        if (pop < 8) return true;
        if (skill >= 3 && pop + experts >= 16 && Try(r, 0x0E) == 0) return false;
        if (Try(r, 0x25) == 0) return false;
        if (pop >= 10 && Try(r, 2) == 0) return false;

        bool lvl3 = false;
        for (int k = 5; k >= 0; k--)
            if (r.Ctx.LevelCount(col, Factories[k * 4]) == 3) lvl3 = true;
        int armed = rep.Data806CC[n];
        int galleons = rep.Data806D8[n * 0x13 + 0x0F];
        int frigates = rep.Data806D8[n * 0x13 + 0x11];
        if (lvl3 && (col.Flags & 0x40) != 0)
        {
            if (Try(r, 8) == 0) return false;
            if (r.Has(8))
            {
                if (rep.PerNation806AC[4][n] <= rep.ColoniesPerNation[n] + (rep.PerNation806AC[2][n] >> 1))
                {
                    SelectUnit(r, (int)UnitType.Galleon);
                    return false;
                }
                if ((frigates > 0 || armed == 0) && armed < 4)
                {
                    SelectUnit(r, (int)UnitType.Privateer);
                    return false;
                }
                if (frigates < 1)
                {
                    SelectUnit(r, (int)UnitType.Frigate);
                    return false;
                }
            }
        }
        int artillery = 0;
        foreach (int u in c.Shared.UnitsAt(col.X, col.Y))
            if (c.Unit(u).Type == UnitType.Artillery) artillery++;
        if (lvl3 && (artillery == 0 || r.Def == 0))
        {
            if (col.Stock[Tools] != 0 && Try(r, 3) == 0) return false;
            SelectUnit(r, (int)UnitType.Artillery);
            return false;
        }
        var rules = c.Rules;
        for (int k = 5; k >= 0; k--)
            if (FactoryBehind(r, k) && Try(r, ChainTop(rules, Factories[k * 4])) == 0) return false;   // FUN_0005c8c8
        if (Try(r, 0x26) == 0) return false;
        if (r.Has(8))
        {
            if (galleons < Math.Min(armed, 8))
            {
                SelectUnit(r, (int)UnitType.Galleon);
                return false;
            }
            if (armed < 8)
            {
                SelectUnit(r, (int)UnitType.Frigate);
                return false;
            }
        }
        if (pop < 10) col.Flags |= 0x10;
        if (artillery < 3)
        {
            if (Try(r, 3) == 0) return false;
            if (p.Production[Muskets] != 0 && Try(r, 5) == 0) return false;
            SelectUnit(r, (int)UnitType.Artillery);
            return false;
        }
        col.Production = 0xFF;
        return true;
    }

    /// <summary>FUN_0005c8c8(k): the factory chain k has fewer levels than its output deserves.</summary>
    private static bool FactoryBehind(Run92 r, int k)
    {
        int g = Factories[k * 4 + 2];
        int score = 0;
        if ((ushort)r.P.Production[g] > 2) score = 2;
        if ((ushort)r.P.Production[g] > 7) score = 3;
        if (r.Col.Stock[g] > 99) score = 3;
        return r.Ctx.LevelCount(r.Col, Factories[k * 4]) < score;
    }

    // ------------------------------------------------------------------ 10. schooling (0x5EDC8..0x5EF50)

    private static void Train(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        var ctx = r.Ctx;
        int level = ctx.LevelCount(col, (int)Building.Schoolhouse);    // FUN_0004d4d4
        if (level == 0 || (sbyte)col.Byte8C < (level + (level == 3 ? 1 : 0)) * 4) return;
        int pick = -1;
        if (col.Population < 10 && r.ESea + r.EFarm <= r.Farm) pick = r.ESea < r.Sea ? 8 : 0;
        for (int k = 0; k < 6; k++)
        {
            int bld = Factories[k * 4];
            if (ctx.LevelCount(col, bld) >= (bld != 3 ? 2 : 1) && r.P.Production[Factories[k * 4 + 2]] != 0
                && r.Counts[Factories[k * 4 + 1]] == 0)
                pick = k;                                              // the index, not the job (original quirk)
        }
        var list = new List<int>();
        int all = col.Population + ctx.TileUnits(col).Count;
        for (int w = 0; w < all; w++)
        {
            int occ = ctx.Occupation(col, w);
            int spec = ctx.Specialty(col, w);
            if (ColonyTables.IsExpert(spec) && (spec == occ || occ == Colonist)) continue;
            if (spec == Convert || list.Count >= 25) continue;
            list.Add(w);
        }
        if (list.Count == 0) return;
        int chosen = list[c.Random.Next(0, list.Count - 1)];
        ctx.SetSpecialty(col, chosen, pick >= 0 ? pick : ctx.Occupation(col, chosen));   // FUN_0004dffc
        col.Byte8C = 0;
    }

    // ------------------------------------------------------------------ 11. king's tax colonist (0x5EF50..0x5F03E)

    private static void KingTax(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        var ctx = r.Ctx;
        var nat = c.Nation(r.Owner);
        if (!r.WantFood || nat.TaxRate > 25 || nat.Gold < c.Rules.Jobs[0].EuropePrice) return;
        int bits = 0, last = -1;
        for (int w = 0; w < col.Population; w++)
        {
            int spec = ctx.Specialty(col, w);
            if (spec == 0) bits |= 1;
            if (spec == 8) bits |= 2;
            if (!ColonyTables.IsExpert(spec) && spec != Convert) last = w;
        }
        if (last < 0) return;
        int give = NoSpecialty;
        if ((bits & 2) == 0 && r.Has(6)) give = 8;
        else if ((bits & 1) == 0) give = 0;
        if (give == NoSpecialty) return;
        ctx.SetSpecialty(col, last, give);
        // Original quirk: the price is read from the job table at the colonist's index (0x802F6 + last*8).
        if (last < c.Rules.Jobs.Count) nat.Gold -= c.Rules.Jobs[last].EuropePrice;
        // 0x5f034 FUN_00070a34("KINGTAX", 1): the tax rises by one point (at most 75); the message and the goods
        // choice are only for a human nation (0x7A51B), so a computer power's raise is silent.
        nat.TaxRate = (byte)Math.Min((sbyte)nat.TaxRate + 1, EuropeTax.MaxTaxRate);
    }

    // ------------------------------------------------------------------ 12. emergency horses (0x5F03E..0x5F0AA)

    private static void Tail(Run92 r)
    {
        var c = r.C;
        var col = r.Col;
        if (col.Stock[Horses] < 2 && c.Header.Turn >= 40)
        {
            int head = c.Shared.Top(col.X, col.Y);                     // FUN_00023908
            var nat = c.Nation(r.Owner);
            if (head >= 0 && (byte)c.TypeInfo(c.Unit(head)).Holds > 0 && nat.Gold >= 10)
            {
                nat.Gold -= 10;
                col.Stock[Horses] = 2;
            }
        }
        r.Act.AiPlacement = false;                                     // 0x783B0
    }
}
