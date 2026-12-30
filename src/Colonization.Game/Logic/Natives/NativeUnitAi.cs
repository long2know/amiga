using Colonization.Game.State;
using Colonization.Game.World;
using Colonization.Game.Logic.Units;

namespace Colonization.Game.Logic.Natives;

/// <summary>
/// What the brave AI needs from the unit-movement and combat code. <see cref="Move"/> is hunk47_start, which also
/// starts the attack (combat resolution) when the target tile holds a foreign unit or settlement.
/// </summary>
public interface INativeUnitServices
{
    /// <summary>FUN_0002d784(unit): next go-to direction towards (+9, +0xA), or −1.</summary>
    int NextStep(int unit);

    /// <summary>FUN_0002ec6e(unit, dir) → hunk47_start(unit, x, y): move onto (x, y) or attack what is there.</summary>
    void Move(int unit, int x, int y);

    /// <summary>FUN_00064962(unit, x, y): the brave meets the foreign nation of 0x810C0 (<paramref name="nation"/>).</summary>
    void MeetForeign(int unit, int x, int y, int nation);
}

/// <summary>Serves <see cref="INativeUnitServices"/> with the ported unit code (GoTo / UnitMover / IUnitServices).</summary>
public sealed class UnitMoverNativeServices(UnitMover mover, GoTo goTo, IUnitServices services) : INativeUnitServices
{
    public int NextStep(int unit) => goTo.NextDirection(unit);
    public void Move(int unit, int x, int y) => mover.MoveUnit(unit, x, y);
    public void MeetForeign(int unit, int x, int y, int nation) => services.MeetForeign(unit, x, y, nation);
}

/// <summary>Bits of the per-direction flags word of FUN_00056310 (F_-16 / F_-20).</summary>
[Flags]
public enum BraveMoveFlags
{
    None = 0,
    /// <summary>The tile belongs to another nation.</summary>
    ForeignLand = 0x01,
    /// <summary>A foreign unit or settlement is on the tile.</summary>
    Occupied = 0x02,
    /// <summary>The land owner is a European nation the tribe hates (tension ≥ 75).</summary>
    Hated = 0x04,
    /// <summary>The brave attacks what is on the tile.</summary>
    Attack = 0x08,
    /// <summary>A loaded wagon train is on the tile.</summary>
    Plunder = 0x10,
    /// <summary>The land owner's alarm is high (or it is the main threat).</summary>
    Alarmed = 0x40,
    /// <summary>A friendly visit to a nearby European colony/wagon train.</summary>
    Visit = 0x80,
}

/// <summary>The decision of FUN_00056310 for one brave.</summary>
/// <param name="Direction">0..7, 8 = stay (moves spent), −1 = the unit was deleted (no valid home).</param>
/// <param name="Flags">Flags of the chosen direction.</param>
/// <param name="Score">Score of the chosen direction (−1 when none qualified).</param>
/// <param name="Visible">The move is shown to the human (debug option 0x76D41 bit 1).</param>
/// <param name="TargetNation">Owner of the target tile when it was occupied (flags 2 / 8), else −1.</param>
/// <param name="SurpriseColony">Colony named by INDIANSURPRISE (human target), else −1.</param>
/// <param name="Met">FUN_00064962 was called (pending visit); the nation is <see cref="NativeContext.ContactNation"/>.</param>
/// <param name="GoTo">The direction came from the go-to towards the nearest colony.</param>
public sealed record BraveDecision(int Direction, BraveMoveFlags Flags, int Score, bool Visible, int TargetNation,
    int SurpriseColony, bool Met, bool GoTo)
{
    public bool Deleted => Direction < 0;
    public bool Attack => (Flags & BraveMoveFlags.Attack) != 0 && Direction is >= 0 and < 8;
}

/// <summary>Brave (native unit) movement AI of hunk89: FUN_00056310, FUN_00057792 and the tribe's move loop.</summary>
public static class NativeUnitAi
{
    /// <summary>
    /// FUN_00057792(unit): <see cref="Think"/>, then either FUN_0002ec6e (move/attack in that direction) or, for
    /// direction 8, FUN_000250e4 (moves spent).
    /// </summary>
    public static BraveDecision Move(NativeContext ctx, int unit, INativeUnitServices services)
    {
        var d = Think(ctx, unit, services);
        // DEVIATION: the original passes direction −1 (unit deleted) to FUN_0002ec6e, which then indexes the
        // direction tables at −1 with a stale unit record; nothing is done here.
        if (d.Direction < 0) return d;
        if (d.Direction != 8)
        {
            var u = ctx.State.Units[unit];
            services.Move(unit, u.X + Directions.Dx8(d.Direction), u.Y + Directions.Dy8(d.Direction));
        }
        else SpendMoves(ctx, unit);
        return d;
    }

    /// <summary>
    /// FUN_00057e0e 0x57D7A..0x57E06: the tribe's move loop. The stall counters (+0x16) of the tribe's units are
    /// cleared; then, repeatedly from the first unit, each unit that may still move (FUN_00024f18) moves until it
    /// cannot, a unit that has tried more than 20 times being stopped (FUN_000250e4). The scan restarts after every
    /// unit that moved, until a full pass moves nothing.
    /// </summary>
    public static List<BraveDecision> MoveAll(NativeContext ctx, int tribe, INativeUnitServices services)
    {
        var st = ctx.State;
        int nation = tribe + 4;
        st.Header.CurrentPlayer = (short)nation;
        foreach (var u in st.Units)
            if ((u.NationByte & 0x0F) == nation) u.Byte16 = 0;
        var list = new List<BraveDecision>();
        bool moved;
        do
        {
            moved = false;
            for (int i = 0; !moved && i < st.Units.Count; i++)
                while (CanMove(ctx, i, nation))
                {
                    var u = st.Units[i];
                    u.Byte16++;
                    if (u.Byte16 <= 20)
                    {
                        list.Add(Move(ctx, i, services));
                        moved = true;
                    }
                    else
                    {
                        SpendMoves(ctx, i);
                        u.Byte16 = 0;
                    }
                }
        } while (moved);
        return list;
    }

    /// <summary>
    /// FUN_00024f18(unit): a unit of the current player on the map (x &lt; 0x80) with moves left; units with +4 bit 7
    /// set only when artillery.
    /// </summary>
    public static bool CanMove(NativeContext ctx, int unit, int nation)
    {
        if (unit < 0 || unit >= ctx.State.Units.Count) return false;
        var u = ctx.State.Units[unit];
        if ((sbyte)u.X < 0 || (u.NationByte & 0x0F) != nation) return false;
        if ((u.Byte04 & 0x80) != 0 && u.Type != UnitType.Artillery) return false;
        return u.Byte05 < ctx.MovesOf(u);
    }

    /// <summary>
    /// FUN_00056310(unit): scores the 8 neighbouring tiles and the unit's own tile (direction 8) and returns the best.
    /// See the method body for the scoring terms; Random is called in the original order (per direction: the wagon
    /// train test Random(50, 100), the timid-attack test Random(0, 7), the stay test Random(0, 4·(level+1)) and the
    /// final noise Random(1, 5); after the loop the musket test Random(0, difficulty)).
    /// </summary>
    public static BraveDecision Think(NativeContext ctx, int unit, INativeUnitServices services)
    {
        var st = ctx.State;
        var map = ctx.Map;
        var units = st.Units;
        var self = units[unit];
        short turnAdj = (short)(st.Header.Turn - st.Header.Turn / 25);
        int x = self.X, y = self.Y;
        int owner = self.NationByte & 0x0F;
        int tribe = owner - 4;
        var tr = st.Tribes[tribe];
        int hereRoad = map.FlagsAt(x, y) & 0x0A;
        int hereRiver = map.Raw(x, y) & 0x40;
        bool nextToForeign = ForeignNear(ctx, x, y, owner);
        int nextNation = ctx.ContactNation;
        int area = map.Area(x, y);

        bool visible = false;
        if (ctx.ShowNativeMoves)
        {
            int human = st.Header.HumanNation;
            if (st.Header.Word47E != 0 || human >= 4 || (map.VisibilityAt(x, y) & (byte)(0x10 << human)) != 0)
            {
                self.NationByte |= (byte)(0x10 << (human & 0x3F));
                visible = true;
            }
        }

        int colony = ctx.NearestColony(x, y, -1, area, out _);
        int home = (sbyte)self.Home;
        if (home < 0 || home >= st.Settlements.Count)
        {
            ctx.DeleteUnit(unit);
            return new BraveDecision(-1, 0, -1, visible, -1, -1, false, false);
        }
        var village = st.Settlements[home];
        int homeIfSameArea = map.Area(village.X, village.Y) == area ? home : -1;

        // F_-28: distance from the home village to the nearest colony when within max(2, population / 2).
        int colonyDist = -1;
        Colony? col = colony >= 0 ? st.Colonies[colony] : null;
        if (col != null)
        {
            int d = NativeContext.Distance(col.X, col.Y, village.X, village.Y);
            colonyDist = d > Math.Max(2, (sbyte)col.Population >> 1) ? -1 : d;
        }

        // Threat around the village: armed European land units on the 8 neighbouring land tiles.
        int threat = 0, threatNation = -1;
        for (int k = 0; k < 8; k++)
        {
            int nx = village.X + Directions.Dx8(k), ny = village.Y + Directions.Dy8(k);
            int o = (sbyte)map.Owner(nx, ny);
            if (o < 0 || o >= 4 || map.IsWater(nx, ny)) continue;
            int n = 0;
            foreach (int v in ctx.UnitsAt(nx, ny))
            {
                var t = units[v].Type;
                if (!NativeContext.IsShip(t) && ctx.AttackOf(t) > 1) n++;
            }
            if (n > 0)
            {
                int c = ctx.Stacks.ColonyAt(nx, ny);
                if (c >= 0) n -= (sbyte)st.Colonies[c].Population >> 2;
            }
            if (n > 0)
            {
                threat += n;
                threatNation = o;
            }
        }
        if (threat < 2)
        {
            threat = 0;
            threatNation = -1;
        }

        int angry = 0;
        for (int n = 0; n < 4; n++)
        {
            if (ctx.Tension(tribe, n) >= 75) angry++;
            if (village.Alarm[n] >= 0x80) angry++;
        }

        int best = -1, bestDir = 8;
        var bestFlags = BraveMoveFlags.None;
        bool attacking = false;
        bool alarmed = false, hated = false;
        int alarm = 0;
        int stack = ctx.UnitsAt(x, y).Count;
        short age = (short)(turnAdj - CreationTurn(self));

        for (int dir = 0; dir < 9; dir++)
        {
            int tx = x + Directions.Dx8(dir), ty = y + Directions.Dy8(dir);
            int type = map.EffectiveType(tx, ty);
            int score = 200;
            var flags = BraveMoveFlags.None;
            if (type is TerrainCodes.Ocean or TerrainCodes.SeaLane || map.HasRumour(tx, ty) || type == TerrainCodes.Arctic)
                continue;
            int landOwner = (sbyte)map.Owner(tx, ty);
            int unitOwner = TileOwners.UnitOwner(map, tx, ty);
            int settlementOwner = TileOwners.SettlementOwner(map, tx, ty);
            int road = map.FlagsAt(tx, ty) & 0x0A;
            int river = map.Raw(tx, ty) & 0x40;
            bool resource = map.ResourceAt(tx, ty) != MapResource.None;

            if (landOwner < 0 || landOwner == owner)
            {
                hated = false;
                alarmed = false;
                alarm = 0;
            }
            else
            {
                alarm = NativeContact.DwellingWord(ctx, home * Settlement.Size + 10 + 2 * landOwner);
                bool d6;
                if (landOwner >= 4) d6 = false;
                else
                {
                    alarmed = alarm >= 0x80;
                    d6 = ctx.Tension(tribe, landOwner) >= 75;
                    if (d6) alarmed = true;
                    if (landOwner == threatNation) alarmed = true;
                }
                hated = d6;
                flags = d6 ? BraveMoveFlags.ForeignLand | BraveMoveFlags.Hated : BraveMoveFlags.ForeignLand;
                // F_-1a is not reset for other tribes' land: the value of an earlier direction is used.
                if (alarmed) flags |= BraveMoveFlags.Alarmed;
            }

            int occ = unitOwner >= 0 ? unitOwner : settlementOwner;
            if (occ == owner) occ = -1;
            bool occupied = false;
            if (occ >= 0)
            {
                flags |= BraveMoveFlags.Occupied;
                occupied = true;
            }

            // A European colony or wagon train next to the tile invites a visit.
            int near = -1, nearScore = -1;
            if (!occupied)
                for (int k = 0; k < 8; k++)
                {
                    int nx = tx + Directions.Dx8(k), ny = ty + Directions.Dy8(k);
                    if (nx == x && ny == y) continue;
                    int w = 100;
                    int s = TileOwners.SettlementOwner(map, nx, ny);
                    if (s < 0)
                    {
                        int top = ctx.Stacks.Top(nx, ny);
                        if (top < 0) continue;
                        int o = units[top].NationByte & 0x0F;
                        if (o == (byte)owner || units[top].Type != UnitType.WagonTrain) continue;
                        s = o;
                        w = 50;
                    }
                    if (s < 0 || s >= 4) continue;
                    int v = w + (ctx.Tension(tribe, s) >> 1);
                    if (v >= nearScore)
                    {
                        near = s;
                        nearScore = v;
                    }
                }
            int distHome = NativeContext.Distance(tx, ty, village.X, village.Y);
            if (near >= 0)
            {
                alarm = village.Alarm[near];
                alarmed = alarm >= 0x80;
                hated = ctx.Tension(tribe, near) >= 75;
                if (!alarmed && !hated && age < distHome * 2 + 5) continue;
                score = age * 2 + nearScore + 200;
                if (!hated) flags |= BraveMoveFlags.Visit;
            }
            if (!occupied && near < 0 && colonyDist >= 0)
            {
                int wait = st.Reports.PerNation806AC[2][(byte)col!.Owner & 3] >> 3;
                if (age >= colonyDist * 2 + wait + 5)
                {
                    int dc = NativeContext.Distance(tx - col.X, ty - col.Y);
                    if (dc < 12) score += 10 * (12 - dc);
                }
            }

            bool bonus = false;
            if (occupied)
            {
                if (landOwner >= 4) continue;
                int t = Math.Min(100, RawTension(ctx, tribe, landOwner));
                if (unitOwner < 0 && settlementOwner < 0) score += t - 50;
                else
                {
                    bool worth = false, treasure = false, d4 = false;
                    bool alone = stack == 1;
                    if (unitOwner >= 0)
                    {
                        score += ctx.TerrainDefenseOf(type) * 4;
                        foreach (int v in ctx.UnitsAt(tx, ty))
                        {
                            var o = units[v];
                            switch ((byte)o.Type)
                            {
                                case 0:
                                    score += 5;
                                    worth = alone;
                                    break;
                                case 1:
                                case 4:
                                    if (distHome <= 1) score += threat * 4 + 20;
                                    break;
                                case 2:
                                    score += 10;
                                    worth = alone;
                                    break;
                                case 5:
                                    score += 10;
                                    break;
                                case 10:
                                    if (alone)
                                    {
                                        score += 50;
                                        worth = true;
                                    }
                                    treasure = true;
                                    break;
                                case 11:
                                    score += 35;
                                    d4 = true;
                                    worth = alone;
                                    break;
                                case 12:
                                    score += 2;
                                    if (o.HoldCount != 0)
                                    {
                                        d4 = true;
                                        flags |= BraveMoveFlags.Plunder;
                                        score += 8;
                                    }
                                    if (!d4 && ctx.Random.Next(50, 100) >= t) break;
                                    if (o.Link18 < 0 && o.Link1A < 0)
                                    {
                                        score += 10;
                                        d4 = true;
                                        worth = true;
                                    }
                                    break;
                            }
                        }
                    }
                    if (settlementOwner >= 0)
                    {
                        if (t >= 75) score += 20;
                        if (t >= 50) score += 10;
                    }
                    if (t <= 25 && !alarmed)
                    {
                        if (!worth || !treasure || ctx.Random.Next(0, 7) != 0) continue;
                    }
                    else if (settlementOwner < 0 && alarm >= 32) alarmed = true;
                    score += t - 50;
                    if (!worth && !alarmed) continue;
                    flags |= BraveMoveFlags.Attack;
                    attacking = true;
                }
            }

            // Own village: arming and mounting opportunities.
            if (settlementOwner == owner)
            {
                if ((sbyte)tr.Bytes00[7] > 0 && self.Type is UnitType.Braves or UnitType.MountedBraves)
                {
                    score += 20;
                    bonus = true;
                }
                if (tr.Words0A[0] >= 25 && ctx.MovesOf(self) <= 3)
                {
                    score += 20;
                    bonus = true;
                }
            }

            if (dir != 8)
            {
                if (unitOwner >= 0 && unitOwner == owner)
                {
                    int top = ctx.Stacks.Top(tx, ty);
                    if (top >= 0 && ctx.Stacks.Next(top) >= 0 && settlementOwner < 0) continue;
                    score -= 40;
                }
                int last = (sbyte)self.Byte0B;
                if (last == dir) score += 4;
                else if (Adjacent(dir, last)) score += 3;
                else if ((sbyte)(self.Byte0B ^ 4) == dir) score -= 6;
                if (road != 0 && hereRoad != 0) score += 4;
                else if ((dir & 1) == 0 && river != 0 && hereRiver != 0) score += 4;
            }
            else
            {
                score -= 40 * (stack - 1);
                if (attacking || ctx.Random.Next(0, (tr.Level + 1) * 4) == 0) score -= 25;
                if (angry == 0)
                {
                    if (nextToForeign)
                    {
                        if (nextNation < 4)
                        {
                            int t = RawTension(ctx, tribe, nextNation);
                            if (NativeContext.Attitude(t) > 0) score += ((t - 50) >> 1) + 8;
                        }
                    }
                    else if (!bonus) continue;
                }
                else if (nextToForeign)
                {
                    if (nextNation < 4 && RawTension(ctx, tribe, nextNation) >= 95) score += 16;
                    else if (nextNation < 4)
                    {
                        int t = RawTension(ctx, tribe, nextNation);
                        if (NativeContext.Attitude(t) > 0) score += ((t - 50) >> 1) + 5;
                    }
                }
            }

            if (homeIfSameArea >= 0)
            {
                int dh = NativeContext.Distance(tx - village.X, ty - village.Y);
                if (dh > 2)
                {
                    int p = dh * 3;
                    if (angry != 0) p >>= 1;
                    if (NativeContact.IsArmed(self.Type)) p >>= 1;
                    if (NativeContact.IsMounted(self.Type)) p >>= 2;
                    score -= p;
                }
            }

            if (ForeignNeighbour(ctx, tx, ty, owner))
            {
                int n = ctx.ContactNation;
                if (n < 4)
                {
                    if ((ctx.Relation(owner, n) & 0x20) == 0) score += 50;
                    if (NativeContext.Attitude(RawTension(ctx, tribe, n)) > 0) score += (RawTension(ctx, tribe, n) - 50) >> 2;
                }
                else score -= 25;
            }

            if (angry == 0)
            {
                if (landOwner < 0) score += 5;
                if (col != null && map.Area(tx, ty) == area)
                {
                    int dc = NativeContext.Distance(tx - col.X, ty - col.Y);
                    int t = RawTension(ctx, tribe, (byte)col.Owner);
                    if (dc < 12) score += ((12 - dc) * Math.Max(1, NativeContext.Attitude(t) + 1)) >> 2;
                }
            }
            else
            {
                if (alarmed || hated)
                {
                    score += 5;
                    if (resource) score += 10;
                    if (ctx.Stacks.ColonyAt(tx, ty) >= 0) score += 500;
                    else if (unitOwner >= 0)
                    {
                        // hunk86_start receives the brave's nation as its attacker *unit* index (original quirk).
                        int def = ChooseDefender(ctx, ctx.Stacks.Top(tx, ty), owner);
                        // DEVIATION: with no eligible defender the original reads unit record −1; nothing is added.
                        if (def >= 0)
                        {
                        int a = (ctx.AttackStrength(self) * 3) >> 1;
                        int dv = DefenseStrength(ctx, def, unit);
                        if (units[def].Type == UnitType.Artillery) dv >>= 3;
                        foreach (int v in ctx.Stacks.UnitsAt(units[def].X, units[def].Y))
                            score += (byte)units[v].Type switch
                            {
                                0 => 4,
                                1 => -2,
                                2 or 3 or 5 => 8,
                                4 => -1,
                                10 or 11 or 12 => 16,
                                _ => 0,
                            };
                        score += a >= dv ? a - dv + 30 : (a - dv) * 2;
                        }
                    }
                }
                else if (settlementOwner >= 0) continue;
                if (col != null)
                {
                    int dc = NativeContext.Distance(tx - col.X, ty - col.Y);
                    if (map.Area(tx, ty) == area)
                    {
                        int rel = ctx.Relation(owner, (byte)col.Owner);
                        if (RawTension(ctx, tribe, (byte)col.Owner) < 75)
                        {
                            int t = RawTension(ctx, tribe, (byte)col.Owner);
                            if (dc < 12) score += ((12 - dc) * Math.Max(1, NativeContext.Attitude(t) + 1)) >> 2;
                        }
                        else if ((rel & 0x20) != 0) score -= dc * 2;
                    }
                }
            }

            int final = Math.Max(0, (int)(short)(score + ctx.Random.Next(1, 5)));
            if (final > best)
            {
                best = final;
                bestDir = dir;
                bestFlags = flags;
            }
        }

        return Decide(ctx, unit, services, best, bestDir, bestFlags, visible, colony, colonyDist, age);
    }

    /// <summary>FUN_00056310 0x573CA..0x5778C: acting on the chosen direction.</summary>
    private static BraveDecision Decide(NativeContext ctx, int unit, INativeUnitServices services, int best, int dir,
        BraveMoveFlags flags, bool visible, int colony, int colonyDist, short age)
    {
        var st = ctx.State;
        var u = st.Units[unit];
        int x = u.X, y = u.Y;
        int owner = u.NationByte & 0x0F;
        var tr = st.Tribes[owner - 4];
        u.Byte0B = (byte)dir;
        if (dir == 8) NativeTurn.StayPut(ctx, unit);
        else u.Orders = 0;

        int target = -1, surprise = -1;
        BraveDecision Result(int d, bool met = false, bool goTo = false) =>
            new(d, flags, best, visible, target, surprise, met, goTo);
        BraveDecision Stay(bool met = false)
        {
            SpendMoves(ctx, unit);
            return Result(8, met);
        }

        if ((flags & (BraveMoveFlags.Occupied | BraveMoveFlags.Attack)) != 0)
        {
            int tx = x + Directions.Dx8(dir), ty = y + Directions.Dy8(dir);
            target = (sbyte)ctx.Map.Owner(tx, ty);
            // Words0A[18 + nation]: 2 = the tribe has been told to stop (raids on this nation are off), 1 = raided.
            int off = 0x2E + 2 * target;
            if (NativeContact.TribeWord(tr, off) == 2) return Stay();
            NativeContact.SetTribeWord(tr, off, 1);
            if (ctx.MovesOf(u) - u.Byte05 < 3) return Stay();
            // DEVIATION: an unowned target (−1) reads Players[−1] in the original; it is treated as not human.
            if ((flags & BraveMoveFlags.Attack) != 0 && target < 4 && ctx.IsHuman(target))
            {
                surprise = ctx.NearestColony(tx, ty, target, -1, out _);
                if (surprise >= 0) ctx.Post("INDIANSURPRISE", target, owner - 4, surprise);
            }
        }
        if ((flags & (BraveMoveFlags.Occupied | BraveMoveFlags.Attack | BraveMoveFlags.Hated)) != 0)
        {
            u.Byte04 &= unchecked((byte)~8);
            flags &= ~BraveMoveFlags.Visit;
        }
        if ((u.Byte04 & 8) != 0)
        {
            u.Byte04 &= unchecked((byte)~8);
            services.MeetForeign(unit, u.X, u.Y, ctx.ContactNation);
            if (unit < st.Units.Count && ReferenceEquals(st.Units[unit], u)) SpendMoves(ctx, unit);
            return Result(8, met: true);
        }
        if ((flags & BraveMoveFlags.Visit) != 0)
        {
            u.CargoAmounts[2] = (byte)(st.Header.Turn >> 8);
            u.CargoAmounts[3] = (byte)st.Header.Turn;
            u.Byte04 |= 8;
        }
        if ((flags & (BraveMoveFlags.Occupied | BraveMoveFlags.Attack | BraveMoveFlags.Visit)) == 0 && colonyDist >= 0)
        {
            var col = st.Colonies[colony];
            int wait = st.Reports.PerNation806AC[2][(byte)col.Owner & 3] >> 3;
            if (age >= (colonyDist * 2 + 5) * 2 + wait)
            {
                u.DestX = col.X;
                u.DestY = col.Y;
                int d = services.NextStep(unit);
                if (d >= 0)
                {
                    int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
                    int so = TileOwners.SettlementOwner(ctx.Map, nx, ny);
                    int uo = TileOwners.UnitOwner(ctx.Map, nx, ny);
                    if ((so < 0 || so == owner) && (uo < 0 || uo == owner)) return Result(d, goTo: true);
                }
            }
        }
        if ((flags & (BraveMoveFlags.Occupied | BraveMoveFlags.Attack | BraveMoveFlags.Plunder)) == 0 &&
            (flags & BraveMoveFlags.ForeignLand) != 0 && u.Byte05 != 0)
            return Stay();
        if (dir == 8) SpendMoves(ctx, unit);
        return Result(dir);
    }

    /// <summary>FUN_000250e4: all moves used.</summary>
    internal static void SpendMoves(NativeContext ctx, int unit)
    {
        var u = ctx.State.Units[unit];
        u.Byte05 = (byte)ctx.MovesOf(u);
    }

    /// <summary>Unit +0x12 (cargo amounts 2–3): the turn a brave was created or last set out to visit.</summary>
    private static short CreationTurn(Unit u) => (short)(u.CargoAmounts[2] << 8 | u.CargoAmounts[3]);

    /// <summary>FUN_000257f4(a, b): a is one step clockwise or anticlockwise of b.</summary>
    private static bool Adjacent(int a, int b) => a == ((b + 1) & 7) || a == ((b - 1) & 7);

    /// <summary>
    /// FUN_00050cec(tribe, n) without bounds: the word at tribe record + 0x46 + 2n, which for n outside 0..3 reads
    /// the neighbouring words (n = −1: +0x44; n ≥ 4: the next tribe's record).
    /// </summary>
    internal static int RawTension(NativeContext ctx, int tribe, int n)
    {
        int off = tribe * TribeState.Size + 0x46 + 2 * n;
        int t = off / TribeState.Size;
        // DEVIATION: past the last tribe the original reads the reports block; zero here.
        if (off < 0 || t >= GameState.TribeCount) return 0;
        return (short)NativeContact.TribeWord(ctx.State.Tribes[t], off % TribeState.Size);
    }

    /// <summary>
    /// FUN_000245d0(x, y, nation): false on a settlement tile (0x810C0 untouched); otherwise FUN_0002450c: the first
    /// neighbour (in direction order) with a foreign unit or settlement on the same kind of tile (land/water), a
    /// settlement taking precedence over units on the same tile; stored in <see cref="NativeContext.ContactNation"/>.
    /// </summary>
    internal static bool ForeignNear(NativeContext ctx, int x, int y, int nation)
    {
        var map = ctx.Map;
        if (TileOwners.SettlementOwner(map, x, y) >= 0) return false;
        bool here = map.IsWater(x, y);
        ctx.ContactNation = -1;
        for (int d = 0; d < 8 && ctx.ContactNation < 0; d++)
        {
            int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
            bool same = map.IsWater(nx, ny) == here;
            int o = TileOwners.UnitOwner(map, nx, ny);
            if (o >= 0 && o != nation && same) ctx.ContactNation = o;
            o = TileOwners.SettlementOwner(map, nx, ny);
            if (o >= 0 && o != nation && same) ctx.ContactNation = o;
        }
        return ctx.ContactNation >= 0;
    }

    /// <summary>
    /// FUN_000243bc(x, y, nation): a foreign settlement or unit next to (x, y) reachable from it (same water/land kind;
    /// a settlement on either side always counts), stored in <see cref="NativeContext.ContactNation"/>.
    /// </summary>
    internal static bool ForeignNeighbour(NativeContext ctx, int x, int y, int nation)
    {
        var map = ctx.Map;
        bool here = map.IsWater(x, y);
        int settlement = TileOwners.SettlementOwner(map, x, y);
        ctx.ContactNation = -1;
        for (int d = 0; d < 8 && ctx.ContactNation < 0; d++)
        {
            int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
            bool kind = settlement < 0 ? map.IsWater(nx, ny) : here;
            int other = TileOwners.SettlementOwner(map, nx, ny);
            if (other < 0) other = TileOwners.UnitOwner(map, nx, ny);
            else here = kind;
            if (other >= 0 && other != nation && kind == here) ctx.ContactNation = other;
        }
        return ctx.ContactNation >= 0;
    }

    /// <summary>
    /// FUN_00055dda(defender, attacker): defence strength = FUN_00055cb4(defender, 0) × (bonus + 4) / 4. Bonus: native
    /// village 2 (4 from tribe level 2, doubled for a capital); colony 2 + 2 per stockade/fort/fortress; else terrain
    /// (+3 of @TERRAIN) for native defenders and, between Europeans, unless the human attacks in the open with option
    /// bit 0 of the game flags (the ambush bonus then goes to a display global only); a fortified (orders 6) land unit
    /// gets +2 while the bonus is below 5.
    /// </summary>
    public static int DefenseStrength(NativeContext ctx, int defender, int attacker)
    {
        var st = ctx.State;
        var map = ctx.Map;
        var d = st.Units[defender];
        // The attacker index may be a nation number (FUN_00056310 → hunk86_start quirk); missing records read as zero.
        Unit? a = attacker >= 0 && attacker < st.Units.Count ? st.Units[attacker] : null;
        int an = a == null ? 0 : a.NationByte & 0x0F;
        int x = d.X, y = d.Y;
        int bonus = 0;
        if (map.SettlementTribe(x, y) >= 0)
        {
            int s = SettlementIndex(ctx, x, y);
            bonus = 2;
            if (s >= 0)
            {
                var v = st.Settlements[s];
                if ((byte)v.Owner >= 4 && st.Tribes[(byte)v.Owner - 4].Level >= 2) bonus = 4;
                if (v.IsCapital) bonus *= 2;
            }
        }
        else if (TileOwners.ColonyOwner(map, x, y) >= 0)
        {
            int c = ctx.Stacks.ColonyAt(x, y);
            int forts = 0;
            if (c >= 0)
                for (int b = 0; b < 3; b++)
                    if (st.Colonies[c].HasBuilding((Building)b)) forts++;
            bonus = forts * 2 + 2;
        }
        else
        {
            int t = map.EffectiveType(x, y);
            int dn = d.NationByte & 0x0F;
            bool terrain;
            if (dn >= 4) terrain = true;
            else if (an >= 4) terrain = false;
            else if ((st.Header.GameFlags & 1) == 0 || !ctx.IsHuman(an)) terrain = true;
            else terrain = TileOwners.ColonyOwner(map, x, y) >= 0 ||
                (a != null && TileOwners.ColonyOwner(map, a.X, a.Y) >= 0);
            if (terrain) bonus = ctx.TerrainDefenseOf(t);
        }
        if ((byte)d.Orders == 6 && !NativeContext.IsShip(d.Type) && bonus < 5) bonus += 2;
        return (short)(ctx.DefenseStrength(d) * (bonus + 4)) >> 2;
    }

    /// <summary>
    /// hunk86_start(unit, attacker): the defender of the unit's stack, the highest of
    /// (FUN_00055dda &lt;&lt; 8) + 255 − FUN_00055cb4(·, 0) (unsigned 16-bit, compared with ≥ so ties go to the later unit in the stack). Artillery outside a
    /// colony and not fortified/sentried counts 1/8, inside a colony attacked by natives twice; in a colony units
    /// without attack are skipped, and on map tiles only units of the tile's kind (ship on water) qualify.
    /// </summary>
    public static int ChooseDefender(NativeContext ctx, int unit, int attacker)
    {
        if (unit < 0) return -1;
        var st = ctx.State;
        var map = ctx.Map;
        var u0 = st.Units[unit];
        bool inColony = TileOwners.ColonyOwner(map, u0.X, u0.Y) >= 0;
        bool check = false, water = false;
        if (map.InBounds(u0.X, u0.Y))
        {
            check = true;
            water = map.IsWater(u0.X, u0.Y);
        }
        int an = attacker >= 0 && attacker < st.Units.Count ? st.Units[attacker].NationByte & 0x0F : 0;
        int chosen = -1;
        int bestValue = 0;
        for (int v = ctx.Stacks.TopOf(unit); v >= 0; v = ctx.Stacks.Next(v))
        {
            var o = st.Units[v];
            ushort value = (ushort)((DefenseStrength(ctx, v, attacker) << 8) + 0xFF - ctx.DefenseStrength(o));
            if (o.Type == UnitType.Artillery)
            {
                if (!inColony)
                {
                    if ((byte)o.Orders is not (5 or 6)) value >>= 3;
                }
                else if (an >= 4) value = (ushort)(value * 2);
            }
            if (inColony && ctx.AttackOf(o.Type) == 0) continue;
            if (check && NativeContext.IsShip(o.Type) != water) continue;
            if (value >= bestValue)
            {
                bestValue = value;
                chosen = v;
            }
        }
        return chosen;
    }

    /// <summary>FUN_0005b6e0(x, y): index of the dwelling on the tile, else −1.</summary>
    private static int SettlementIndex(NativeContext ctx, int x, int y)
    {
        for (int i = 0; i < ctx.State.Settlements.Count; i++)
            if (ctx.State.Settlements[i].X == x && ctx.State.Settlements[i].Y == y) return i;
        return -1;
    }
}
