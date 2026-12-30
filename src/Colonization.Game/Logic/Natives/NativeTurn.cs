using Colonization.Game.State;

namespace Colonization.Game.Logic.Natives;

/// <summary>Outcome of one dwelling's turn (FUN_000577cc).</summary>
public sealed record SettlementTurnResult(bool Grew, int NewBrave);

/// <summary>Outcome of one tribe's turn (FUN_00057ae8).</summary>
public sealed record TribeTurnResult(bool Grudge, IReadOnlyList<SettlementTurnResult> Settlements,
    IReadOnlyList<BraveDecision>? Braves = null);

/// <summary>The native player's turn: tribe upkeep, dwelling growth, goodwill/alarm and brave equipment (hunk89).</summary>
public static class NativeTurn
{
    /// <summary>
    /// FUN_000577cc(settlement): growth (or a replacement brave), goodwill gained from contact, mission and military
    /// pressure on the alarm word, and conversion of the goodwill accumulators into tension changes.
    /// </summary>
    public static SettlementTurnResult SettlementTurn(NativeContext ctx, int index)
    {
        var st = ctx.State;
        var s = st.Settlements[index];
        int tribe = ctx.TribeOf(s);
        var tr = st.Tribes[tribe];
        bool grew = false;
        int brave = -1;

        int mode = 0;
        if (s.Population < (uint)ctx.PopulationMax(s)) mode = 2;
        if ((s.Flags & 1) != 0) mode = 1;
        if (mode != 0)
        {
            s.Byte06 = (byte)(s.Byte06 + s.Population);
            if ((sbyte)s.Byte06 >= 20)
            {
                s.Byte06 = 0;
                if (mode == 2)
                {
                    s.Population++;
                    grew = true;
                }
                else
                {
                    var type = UnitType.Braves;
                    if ((sbyte)tr.Bytes00[7] > 0)
                    {
                        if (ctx.Random.Next(0, ctx.Difficulty) == 0) tr.Bytes00[7]--;
                        type = UnitType.ArmedBraves;
                    }
                    if (tr.Words0A[0] >= 50)
                    {
                        tr.Words0A[0] -= 50;
                        type += 2;
                    }
                    brave = ctx.CreateUnit(type, (int)s.Owner, s.X, s.Y);
                    if (brave >= 0)
                    {
                        st.Units[brave].Home = (byte)index;
                        s.Flags &= unchecked((byte)~1);
                    }
                }
            }
        }

        if ((st.Header.GameFlags & 1) == 0)
        {
            for (int n = 0; n < 4; n++)
            {
                if ((ctx.Relation(n, (int)s.Owner) & 0x20) == 0) continue;
                int a = NativeContext.Attitude(tr.Tension[n]);
                int c = 0;
                for (int k = 0; k < a * a + 1; k++)
                    if (ctx.Random.Next(0, 12 - a * a) == 0) c++;
                tr.Bytes36[n] = (byte)(tr.Bytes36[n] + c);
            }
        }

        var (pn, strength) = NativeAlarm.MilitaryPressure(ctx, index);
        int m = s.Mission == 0xFF ? -1 : s.Mission & 0x0F;
        if (m >= 0 || pn >= 0)
        {
            int cap = s.IsCapital ? 1 : 0;
            if (m >= 0)
            {
                int v = ((s.Mission & 0x10) != 0 ? 4 : 1) << cap;
                if (ctx.HasFather(m, FoundingFather.BartolomeDeLasCasas)) v <<= 1;
                if (ctx.HasFather(m, FoundingFather.JuanDeSepulveda)) v >>= 1;
                tr.Bytes36[m] = (byte)(tr.Bytes36[m] + v);
                s.Alarm[m] = (short)Math.Max(0, s.Alarm[m] - v * 3);
            }
            if (pn >= 0)
            {
                int v = strength << cap;
                tr.Bytes36[pn] = (byte)(tr.Bytes36[pn] - v);
                if (m == pn) v >>= 1;
                s.Alarm[pn] = (short)(s.Alarm[pn] + tr.Tension[pn] / 5 + v);
            }
            if (m >= 0)
                while ((sbyte)tr.Bytes36[m] >= 8)
                {
                    tr.Bytes36[m] -= 8;
                    NativeAlarm.AddTension(ctx, tribe, m, -1);
                }
            if (pn >= 0)
                while ((sbyte)tr.Bytes36[pn] <= -8)
                {
                    tr.Bytes36[pn] += 8;
                    NativeAlarm.AddTension(ctx, tribe, pn, 1);
                }
        }
        for (int n = 0; n < 4; n++)
            while ((sbyte)tr.Bytes36[n] >= 8)
            {
                tr.Bytes36[n] -= 8;
                NativeAlarm.AddTension(ctx, tribe, n, -1);
            }
        return new SettlementTurnResult(grew, brave);
    }

    /// <summary>
    /// FUN_00057ae8(tribe): the grudge check against the human player ("INDIANGRUDGE"), every dwelling's turn, decay of
    /// the goods stock, statistics refresh, horse breeding and then the braves' move loop
    /// (<see cref="NativeUnitAi.MoveAll"/>, FUN_00057792 → FUN_00056310) when <paramref name="services"/> is given;
    /// without it only the move counters are reset.
    /// </summary>
    public static TribeTurnResult TribeTurn(NativeContext ctx, int tribe, INativeUnitServices? services = null)
    {
        var st = ctx.State;
        var tr = st.Tribes[tribe];
        ctx.Randomize();
        st.Header.CurrentPlayer = (short)(tribe + 4);
        int diff = ctx.Difficulty;
        bool grudge = false;

        if ((st.Header.GameFlags & 1) != 0 && (tr.Bytes00[3] & 0x20) == 0)
        {
            int human = st.Header.HumanNation;
            int t = tr.Tension[human];
            bool d6 = t >= 25 && ctx.Random.Next(1, 400) <= t;
            if ((tr.Bytes00[3] & 0x40) != 0) d6 = true;
            if (d6 && ctx.Random.Next(0, 10 - diff * 2) == 0)
            {
                grudge = true;
                ctx.Post("INDIANGRUDGE", human, tribe);
                NativeAlarm.AddTension(ctx, tribe, human, 100);
                NativeAlarm.AddTension(ctx, tribe, st.Header.Words4AE[0], -100);
                NativeAlarm.BurnMissions(ctx, tribe, human);
                int cnt = st.Reports.Data80922[tribe];
                tr.Bytes00[7] = (byte)(sbyte)(Math.Min((sbyte)tr.Bytes00[7], cnt) << 2);
                tr.Bytes00[8] = (byte)Math.Min((sbyte)tr.Bytes00[8], cnt);
                tr.Words0A[0] = (short)((sbyte)tr.Bytes00[8] * 25);
                tr.Bytes00[3] |= 0x20;
            }
        }
        if ((sbyte)tr.Bytes00[7] < 0) tr.Bytes00[7] = 0;

        var results = new List<SettlementTurnResult>();
        for (int i = 0; i < st.Settlements.Count; i++)
            if ((int)st.Settlements[i].Owner == tribe + 4) results.Add(SettlementTurn(ctx, i));

        int dec = tr.Level + 1;
        for (int g = 0; g < 16; g++)
        {
            int v = tr.Words0A[2 + g];
            if (v > 0) v = Math.Max(v - dec, 0);
            else if (v < 0) v = Math.Min(v + dec, 0);
            tr.Words0A[2 + g] = (short)v;
        }
        ctx.UpdateTribeStatistics(tribe);
        if (tr.Bytes00[8] != 0)
            tr.Words0A[0] = (short)Math.Min(tr.Words0A[0] + (sbyte)tr.Bytes00[8], st.Reports.Data8091A[tribe] * 2 + 50);
        if (services != null)
            return new TribeTurnResult(grudge, results, NativeUnitAi.MoveAll(ctx, tribe, services));
        foreach (var u in st.Units)
            if ((int)u.Owner == tribe + 4) u.Byte16 = 0;
        return new TribeTurnResult(grudge, results);
    }

    /// <summary>
    /// Tail of FUN_00056310 when a native unit stays put (direction 8): alternates its orders between 5 and 6 and, on
    /// its own dwelling's tile, arms a (mounted) brave with a musket from the tribe's stock (used up with probability
    /// 1/(difficulty+1)) and mounts a slow brave once 25 horses are available. All moves are then spent (FUN_000250e4).
    /// Returns true when the unit's type changed.
    /// </summary>
    public static bool Idle(NativeContext ctx, int unit)
    {
        var u = ctx.State.Units[unit];
        var before = u.Type;
        u.Byte0B = 8;
        StayPut(ctx, unit);
        u.Byte05 = (byte)ctx.MovesOf(u);
        return u.Type != before;
    }

    /// <summary>
    /// FUN_00056310 0x573F2..0x5748C (direction 8): orders become 6 (fortified) when already 5 or 6, else 5; on its own dwelling's tile a brave or mounted
    /// brave takes a musket (the stock decreases when Random(0, difficulty) == 0), and a unit with at most 3 moves
    /// takes 25 horses.
    /// </summary>
    internal static void StayPut(NativeContext ctx, int unit)
    {
        var u = ctx.State.Units[unit];
        int owner = u.NationByte & 0x0F;
        var tr = ctx.State.Tribes[owner - 4];
        u.Orders = (byte)u.Orders is 5 or 6 ? (UnitOrders)6 : (UnitOrders)5;
        if (!ctx.Map.InBounds(u.X, u.Y) || World.TileQueries.SettlementOwner(ctx.Map, u.X, u.Y) != owner) return;
        if ((sbyte)tr.Bytes00[7] > 0 && u.Type is UnitType.Braves or UnitType.MountedBraves)
        {
            u.Type++;
            if (ctx.Random.Next(0, ctx.Difficulty) == 0) tr.Bytes00[7]--;
        }
        if (tr.Words0A[0] > 0x18 && ctx.MovesOf(u) < 4)
        {
            u.Type += 2;
            tr.Words0A[0] -= 0x19;
        }
    }
}
