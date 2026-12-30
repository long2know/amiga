using Colonization.Game.Logic.Europe;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Natives;

/// <summary>
/// A message raised when natives meet a European unit or colony, with its GameENG.txt parameters.
/// </summary>
/// <param name="Key">GameENG.txt section (INDIANWELCOME, INDIANPEACE, INDIANCOME, INDIANSHUN, INDIANBEGFOOD,
/// INDIANSCONVERT, INDIANGIVEFOOD, INDIANGIVESTUFF, INDIANCOMMENT, INDIANCITY, INDIANWAGONS).</param>
/// <param name="Nation">European nation (adjective / people name in the text).</param>
/// <param name="TribeNation">Native nation 4..11 (adjective / people name in the text).</param>
/// <param name="Colony">Colony named in the text, −1 if none.</param>
/// <param name="Goods">Goods named in the text, −1 if none.</param>
/// <param name="Numbers">The %NUMBERn values in order.</param>
public sealed record ContactMessage(string Key, int Nation, int TribeNation, int Colony = -1, int Goods = -1,
    IReadOnlyList<int>? Numbers = null);

/// <summary>Human answers to the contact popups (the original's 1-based answer numbers).</summary>
public interface IContactDecisions
{
    /// <summary>
    /// INDIANWELCOME: 2 = shun the natives (tension +100), anything else = peace. INDIANBEGFOOD: 2 = give the food.
    /// INDIANCITY: 2 = hand over the goods. INDIANWAGONS: 1 = hand over the wagon's first cargo.
    /// </summary>
    int Answer(ContactMessage message);
}

/// <summary>What happened during a contact (FUN_0006167e).</summary>
public enum ContactOutcome
{
    /// <summary>Nothing happened (hostile natives keeping away, or no colony/wagon involved).</summary>
    None,
    /// <summary>First meeting, peace made (FUN_000615b4).</summary>
    Peace,
    /// <summary>First meeting, the European shunned the natives (tension +100).</summary>
    Shunned,
    /// <summary>A convert joined the colony from the mission.</summary>
    Convert,
    /// <summary>The natives brought food to a starving colony.</summary>
    FoodGift,
    /// <summary>The natives brought goods the village has plenty of.</summary>
    GoodsGift,
    /// <summary>The natives only commented (and calmed down).</summary>
    Comment,
    /// <summary>The natives demanded goods from the colony.</summary>
    CityDemand,
    /// <summary>The natives demanded a wagon train's cargo.</summary>
    WagonDemand,
}

/// <summary>Outcome of <see cref="NativeContact.Meet"/>.</summary>
public sealed class ContactResult
{
    /// <summary>The original's return value (≠ 0: something happened; the caller then sets relation bit 0x20).</summary>
    public bool Returned { get; set; }
    public ContactOutcome Outcome { get; set; }
    public List<ContactMessage> Messages { get; } = new();
    /// <summary>Unit acting for the natives (−1 for a first contact).</summary>
    public int NativeUnit { get; set; } = -1;
    /// <summary>Colony visited, −1 if none.</summary>
    public int Colony { get; set; } = -1;
    /// <summary>Wagon train involved, −1 if none.</summary>
    public int Wagon { get; set; } = -1;
    /// <summary>The natives begged for food (INDIANBEGFOOD asked).</summary>
    public bool FoodBegged { get; set; }
    /// <summary>Food handed over when begging (0 when refused).</summary>
    public int FoodGiven { get; set; }
    /// <summary>Goods of a gift or demand (−1 if none).</summary>
    public int Goods { get; set; } = -1;
    /// <summary>Amount of a gift or demand.</summary>
    public int Amount { get; set; }
    /// <summary>A demand was met.</summary>
    public bool DemandPaid { get; set; }
    /// <summary>The convert created at the colony, −1 if none.</summary>
    public int NewUnit { get; set; } = -1;
}

/// <summary>
/// FUN_0006167e (hunk94): natives and Europeans meeting on adjacent tiles (called by FUN_00064962 for each of the 8
/// directions around a unit that moved). Covers the first meeting (INDIANWELCOME → peace FUN_000615b4 or shun), then
/// visits of braves to colonies and wagon trains: begging for food, converts from a mission, gifts of food or goods,
/// comments and demands for goods.
/// </summary>
public static class NativeContact
{
    /// <summary>
    /// FUN_0006167e(nation, tribeNation, unit, dir): <paramref name="unit"/> moved and (x + dx8[dir], y + dy8[dir])
    /// holds a unit/colony of the other side. Random calls follow the original order exactly.
    /// </summary>
    public static ContactResult Meet(NativeContext ctx, int nation, int tribeNation, int unit, int dir,
        IContactDecisions? decisions = null)
    {
        var st = ctx.State;
        var res = new ContactResult();
        int tribe = tribeNation - 4;
        var tr = st.Tribes[tribe];
        bool human = ctx.IsHuman(nation);
        int diff = ctx.Difficulty;
        int t0 = ctx.Tension(tribe, nation);                       // F_-30
        int mover = unit;                                          // F_-24
        int colonyIdx = -1;                                        // F_-4
        int wagon = -1;                                            // F_-8
        bool begFoodGiven = false;                                 // F_-12

        if ((ctx.Relation(nation, tribeNation) & 0x20) == 0)
        {
            SetBoth(ctx, nation, tribeNation, 0x20);               // FUN_0003d8a6
            if (tr.Tension[nation] >= 20) tr.Tension[nation] = 20;
            var welcome = new ContactMessage("INDIANWELCOME", nation, tribeNation,
                Numbers: [st.Reports.Data80922[tribe]]);
            int answer = 1;
            if (human)
            {
                res.Messages.Add(welcome);
                answer = decisions?.Answer(welcome) ?? 1;
            }
            if (answer != 2)
            {
                MakePeace(ctx, res, nation, tribeNation);
                res.Outcome = ContactOutcome.Peace;
            }
            else
            {
                NativeAlarm.AddTension(ctx, tribe, nation, 100);
                if (human) res.Messages.Add(new ContactMessage("INDIANSHUN", nation, tribeNation));
                res.Outcome = ContactOutcome.Shunned;
            }
            res.Returned = true;
            tr.Words0A[18 + nation] = 2;
            return Finish(ctx, res, mover);
        }

        var mu = st.Units[unit];
        int tx = mu.X + Directions.Dx8(dir), ty = mu.Y + Directions.Dy8(dir);
        if ((mu.Byte04 & 0x08) != 0) return res;
        if (ctx.Map.SettlementTribe(mu.X, mu.Y) >= 0) return res;
        int moverNation = mu.NationByte & 0x0F;
        int top = ctx.Stacks.Top(tx, ty);
        int native;
        if (moverNation < 4)
        {
            // A European mover only continues when the natives' top unit is a wagon train (which natives never have);
            // the original compares the wrong unit, kept as is.
            if (top < 0 || st.Units[top].Type != UnitType.WagonTrain) return res;
            wagon = mover;
            dir ^= 4;
            native = top;
        }
        else
        {
            if (top >= 0 && st.Units[top].Type == UnitType.WagonTrain) wagon = top;
            colonyIdx = ctx.Stacks.ColonyAt(tx, ty);
            native = mover;
        }
        res.NativeUnit = native;
        res.Colony = colonyIdx;
        res.Wagon = wagon;
        var nu = st.Units[native];
        int targetX = nu.X + Directions.Dx8(dir), targetY = nu.Y + Directions.Dy8(dir);   // F_-2a, F_-2c
        if ((sbyte)nu.Home < 0) return res;
        var s = st.Settlements[nu.Home];                            // FUN_00050c20
        int alarm = s.Alarm[nation];
        bool alarmed = alarm >= 128;                                // d4
        bool tense = t0 >= 75;                                      // d2
        if (tr.Words0A[18 + nation] == 1) alarmed = true;
        if (tense) return res;
        if (alarmed && ctx.Random.Next(1, 128) < alarm - 128) return res;

        int r = ctx.Random.Next(1, 328);
        bool friendlyRoll = r >= (short)(alarm + 4 * Math.Max(0, t0 - 25));   // F_-32
        bool friendly = friendlyRoll && !alarmed && !tense;               // F_-a
        if (friendly && t0 >= 50)
        {
            friendly = false;
            tr.Words0A[18 + nation] = 2;
        }
        if (human && colonyIdx >= 0)
            ctx.Random.Next(0, 8);                                  // 0 → tutorial hint (FUN_000394ea), UI only

        var econ = ProductionWeights.Compute(ctx, nu.Home);         // FUN_0005849e
        int need = econ.Demand[0] - econ.Supply[0];
        if (need > 0 && colonyIdx >= 0)
        {
            var c = st.Colonies[colonyIdx];
            int food = c.Stock[0];
            if (food >= 75)
            {
                int half = (short)food >> 1;
                if (ctx.Random.Next(1, 100) <= need)
                {
                    res.Returned = true;
                    res.FoodBegged = true;
                    var beg = new ContactMessage("INDIANBEGFOOD", nation, tribeNation, colonyIdx, Numbers: [half, food]);
                    int answer;
                    if (human)
                    {
                        res.Messages.Add(beg);
                        answer = decisions?.Answer(beg) ?? 1;
                    }
                    else answer = nation == (int)Nation.Spain ? 1 : 2;

                    if (answer == 2)
                    {
                        c.Stock[0] = (short)(c.Stock[0] - half);
                        res.FoodGiven = half;
                        s.Alarm[nation] = 0;
                        int d = s.IsCapital ? -10 : -5;
                        while (ctx.Tension(tribe, nation) + d > 70) d -= 5;
                        NativeAlarm.AddTension(ctx, tribe, nation, d);
                        begFoodGiven = true;
                        if (!friendly && ctx.Random.Next(0, diff) != 0) return Finish(ctx, res, mover);
                        tr.Words0A[18 + nation] = 2;
                        friendly = true;
                    }
                    else
                    {
                        s.Alarm[nation] = (short)(s.Alarm[nation] + (s.Alarm[nation] >> 1));
                        int d = ((diff + 1) >> 1) + 1;
                        if (s.IsCapital) d += d;
                        if (friendlyRoll) d >>= 1;
                        // Original bug: FUN_0005b4ae is called with the tribe's nation instead of the European one.
                        AddTensionToTribeNation(ctx, tribe, tribeNation, d);
                        if (tr.Words0A[18 + nation] == 2) tr.Words0A[18 + nation] = 0;
                        if (friendly) return Finish(ctx, res, mover);
                    }
                }
            }
        }

        if (friendly)
        {
            if (colonyIdx < 0) return Finish(ctx, res, mover);
            Visit(ctx, res, nation, tribeNation, colonyIdx, s, econ, begFoodGiven);
            return Finish(ctx, res, mover);
        }

        Hostile(ctx, res, nation, tribeNation, colonyIdx, wagon, native, targetX, targetY, s, decisions);
        return Finish(ctx, res, mover);
    }

    /// <summary>0x61D8A: friendly natives at a colony: a convert, food for a starving colony, or a gift of goods.</summary>
    private static void Visit(NativeContext ctx, ContactResult res, int nation, int tribeNation, int colonyIdx,
        Settlement s, SettlementEconomy econ, bool begFoodGiven)
    {
        var st = ctx.State;
        int tribe = tribeNation - 4;
        var tr = st.Tribes[tribe];
        bool human = ctx.IsHuman(nation);
        tr.Words0A[18 + nation] = 2;
        var c = st.Colonies[colonyIdx];
        int cap = Colonies.ColonyContext.Capacity(c);               // FUN_0004dbb6
        s.Alarm[nation] = 0;

        if ((sbyte)(s.Mission & 0x0F) == nation)
        {
            int chance = tr.Bytes00[2] + 2;
            if ((s.Mission & 0x10) != 0) chance += chance;
            if (ctx.Random.Next(0, 15) < chance)
            {
                if (human) res.Messages.Add(new ContactMessage("INDIANSCONVERT", nation, tribeNation, colonyIdx));
                int u = ctx.CreateUnit(UnitType.Colonist, (int)c.Owner, c.X, c.Y);   // FUN_00024036
                res.Outcome = ContactOutcome.Convert;
                if (u < 0) return;
                st.Units[u].Specialty = (Job)0x1B;
                res.NewUnit = u;
                res.Returned = true;
                return;
            }
        }

        if (econ.Supply[0] > econ.Demand[0] && !begFoodGiven && c.Stock[0] <= 25)
        {
            int add = 75 - c.Stock[0];
            c.Stock[0] = (short)(c.Stock[0] + add);
            res.Outcome = ContactOutcome.FoodGift;
            res.Goods = 0;
            res.Amount = add;
            res.Returned = true;
            if (human) res.Messages.Add(new ContactMessage("INDIANGIVEFOOD", nation, tribeNation, colonyIdx, 0, [add]));
            return;
        }

        // Goods the colony is nearly full of get supply weight 1; the other weights are left as computed.
        var supply = econ.Supply;
        supply[0] = 0;
        var idx = new int[16];
        for (int g = 0; g < 16; g++)
        {
            idx[g] = g;
            if (c.Stock[g] > cap - 10) supply[g] = 1;
        }
        NativeTrade.SortIndices(idx, supply);                       // FUN_000136dc
        int k = ctx.Random.Next(1, 3);
        int goods;
        while (true)
        {
            goods = idx[16 - k];
            bool ok = true;
            if (goods == 7 && tr.Bytes00[2] < 2) ok = false;
            if (goods == 0) ok = false;
            if (ok) break;
            k++;
        }
        // The amount reads the supply weight by rank position (Supply[16 − k]), not by goods (as in the original).
        int amount = (short)(supply[16 - k] + 5);
        int perPrice = 100 / (NativeTrade.EuropePrice(st.Nations[(int)c.Owner & 3].MarketBytes, goods) + 1);
        if (amount >= perPrice) amount = perPrice;
        if (amount >= 100) amount = 100;
        if (amount <= 5) amount = 5;
        int room = (short)(cap - c.Stock[goods]);
        if (amount >= room) amount = room;
        if (amount < 2) amount = 2;
        c.Stock[goods] = (short)(c.Stock[goods] + amount);
        res.Outcome = ContactOutcome.GoodsGift;
        res.Goods = goods;
        res.Amount = amount;
        res.Returned = true;
        if (human) res.Messages.Add(new ContactMessage("INDIANGIVESTUFF", nation, tribeNation, colonyIdx, goods, [amount]));
    }

    /// <summary>0x620E2: unfriendly natives comment, demand goods from the colony (INDIANCITY) or a wagon's cargo.</summary>
    private static void Hostile(NativeContext ctx, ContactResult res, int nation, int tribeNation, int colonyIdx,
        int wagon, int native, int targetX, int targetY, Settlement s, IContactDecisions? decisions)
    {
        var st = ctx.State;
        int tribe = tribeNation - 4;
        var tr = st.Tribes[tribe];
        bool human = ctx.IsHuman(nation);
        int diff = ctx.Difficulty;

        if (tr.Words0A[18 + nation] != 2 && colonyIdx >= 0)
        {
            var c = st.Colonies[colonyIdx];
            var prices = st.Nations[nation].MarketBytes;
            int best = -1, bestAmt = 0, bestScore = 0;
            for (int g = 0; g < 16; g++)
            {
                int amt = Math.Min(100, (int)c.Stock[g]);
                int v = NativeTrade.EuropePrice(prices, g);
                if (g == 8) v = v + 10 - (sbyte)tr.Bytes00[8];
                if (g == 15) v = v + (diff + 4 - tr.Bytes00[2]) + ctx.Random.Next(1, 4);
                int score = (short)(v * amt);
                if (score > bestScore)
                {
                    best = g;
                    bestAmt = amt;
                    bestScore = score;
                }
            }
            if (best >= 0)
            {
                CityDemand(ctx, res, nation, tribeNation, colonyIdx, native, targetX, targetY, best, bestAmt, bestScore,
                    decisions);
                return;
            }
            colonyIdx = -1;                                         // 0x6245C: nothing worth demanding
        }

        if (tr.Words0A[18 + nation] == 2 || (colonyIdx < 0 && wagon < 0))
        {
            Comment(ctx, res, nation, tribeNation, s);
            return;
        }
        // INDIANWAGONS (0x6246C).
        tr.Words0A[18 + nation] = 1;
        var w = st.Units[wagon];
        int goods = w.HoldCount > 0 ? (int)w.GetCargoType(0) : -1;   // FUN_00050214
        int amount = w.CargoAmounts[0];                              // FUN_00050262
        var msg = new ContactMessage("INDIANWAGONS", nation, tribeNation, -1, goods, [amount]);
        int answer = 1;
        if (human)
        {
            res.Messages.Add(msg);
            answer = decisions?.Answer(msg) ?? 1;
        }
        res.Outcome = ContactOutcome.WagonDemand;
        res.Goods = goods;
        res.Amount = amount;
        if (answer == 1)
        {
            s.Alarm[nation] = 0;
            // DEVIATION: an empty wagon reads the price byte before the nation's row; the product is 0 either way.
            int price = goods >= 0 ? NativeTrade.EuropePrice(st.Nations[nation].MarketBytes, goods) : 0;
            int d = -(((short)((short)(amount * price) << 2)) / 100);
            NativeAlarm.AddTension(ctx, tribe, nation, d);
            UnitCargo.Unload(w, 0, out _);                          // FUN_000503b4
            res.DemandPaid = true;
        }
        else s.Alarm[nation] = (short)(s.Alarm[nation] + 0x80);
        res.Returned = true;
    }

    private static void Comment(NativeContext ctx, ContactResult res, int nation, int tribeNation, Settlement s)
    {
        if (ctx.IsHuman(nation)) res.Messages.Add(new ContactMessage("INDIANCOMMENT", nation, tribeNation));
        res.Outcome = ContactOutcome.Comment;
        s.Alarm[nation] = 0;
    }

    /// <summary>INDIANCITY (0x6223C..0x62462): the natives demand the most valuable goods of the colony.</summary>
    private static void CityDemand(NativeContext ctx, ContactResult res, int nation, int tribeNation, int colonyIdx,
        int native, int targetX, int targetY, int best, int bestAmt, int bestScore, IContactDecisions? decisions)
    {
        var st = ctx.State;
        int tribe = tribeNation - 4;
        var tr = st.Tribes[tribe];
        var s = st.Settlements[st.Units[native].Home];
        tr.Words0A[18 + nation] = 1;
        if (ctx.Random.Next(0, ctx.Difficulty + 1) == 0) bestAmt = (short)bestAmt >> 1;
        var msg = new ContactMessage("INDIANCITY", nation, tribeNation, colonyIdx, best, [bestAmt]);
        int answer;
        if (ctx.IsHuman(nation))
        {
            res.Messages.Add(msg);
            answer = decisions?.Answer(msg) ?? 1;
        }
        else
        {
            answer = 2;
            if (best == 15) answer = 1;
            if (ArmedUnits(ctx, ctx.Stacks.Top(targetX, targetY)) != 0) answer = 1;   // FUN_00024790(top, 10)
        }
        res.Outcome = ContactOutcome.CityDemand;
        res.Goods = best;
        res.Amount = bestAmt;
        if (answer == 2)
        {
            s.Alarm[nation] = 0;
            int d = -((short)(bestScore << 2) / 100);
            while (ctx.Tension(tribe, nation) + d > 70) d -= 5;
            NativeAlarm.AddTension(ctx, tribe, nation, d);
            var c = st.Colonies[colonyIdx];
            c.Stock[best] = (short)(c.Stock[best] - bestAmt);
            var u = st.Units[native];
            if (best == 15)
            {
                if (!IsArmed(u.Type)) u.Type++;
                else tr.Bytes00[7]++;
            }
            if (best == 8)
            {
                if (!IsMounted(u.Type)) u.Type += 2;
                else tr.Words0A[0] += 50;
                tr.Bytes00[8]++;
            }
            res.DemandPaid = true;
        }
        else s.Alarm[nation] = (short)(s.Alarm[nation] + 0x80);
        res.Returned = true;
    }

    /// <summary>FUN_000615b4(nation, tribeNation): peace bit 0x40 both ways, INDIANPEACE and possibly INDIANCOME.</summary>
    private static void MakePeace(NativeContext ctx, ContactResult res, int nation, int tribeNation)
    {
        SetBoth(ctx, nation, tribeNation, 0x40);
        if (nation >= 4 || !ctx.IsHuman(nation)) return;
        res.Messages.Add(new ContactMessage("INDIANPEACE", nation, tribeNation));
        // Original bug: FUN_00050cec is called as (nation − 4, tribeNation), reading a word below the tribe table.
        if (StaleTensionWord(ctx, nation, tribeNation) < 25)
            res.Messages.Add(new ContactMessage("INDIANCOME", nation, tribeNation));
    }

    /// <summary>FUN_000250e4 on the moving unit when it is native and something happened.</summary>
    private static ContactResult Finish(NativeContext ctx, ContactResult res, int mover)
    {
        if (!res.Returned) return res;
        var u = ctx.State.Units[mover];
        if ((u.NationByte & 0x0F) >= 4) u.Byte05 = (byte)ctx.MovesOf(u);
        return res;
    }

    /// <summary>FUN_0003d8a6: sets relation bits in both directions.</summary>
    private static void SetBoth(NativeContext ctx, int n1, int n2, int bits)
    {
        ctx.SetRelation(n1, n2, ctx.Relation(n1, n2) | bits);
        ctx.SetRelation(n2, n1, ctx.Relation(n2, n1) | bits);
    }

    /// <summary>FUN_00024aee: soldier, dragoon, continental army/cavalry, armed brave, mounted warrior.</summary>
    internal static bool IsArmed(UnitType t) => (byte)t is 1 or 4 or 11 or 20 or 22;

    /// <summary>FUN_00024ab2: dragoon, scout, mounted brave, mounted warrior.</summary>
    internal static bool IsMounted(UnitType t) => (byte)t is 4 or 5 or 21 or 22;

    /// <summary>FUN_00024790(top, 10): non-ship units of the stack whose attack exceeds 1.</summary>
    internal static int ArmedUnits(NativeContext ctx, int top)
    {
        if (top < 0) return 0;
        int n = 0;
        foreach (int u in ctx.Stacks.UnitsAt(ctx.State.Units[top].X, ctx.State.Units[top].Y))
        {
            var t = ctx.State.Units[u].Type;
            if (!NativeContext.IsShip(t) && ctx.AttackOf(t) > 1) n++;
        }
        return n;
    }

    /// <summary>
    /// FUN_00050cec(nation − 4, tribeNation): the word at 0x7FE58 + (nation − 4)·0x4E + 0x46 + 2·tribeNation, inside
    /// the dwelling table (0x7F870, 0x12 bytes each) or the first tribe record.
    /// </summary>
    private static int StaleTensionWord(NativeContext ctx, int nation, int tribeNation)
    {
        int off = 0x5E8 + (nation - 4) * TribeState.Size + 0x46 + 2 * tribeNation;
        if (off >= 0x5E8) return (short)TribeWord(ctx.State.Tribes[0], off - 0x5E8);
        return DwellingWord(ctx, off);
    }

    /// <summary>Signed big-endian word at an even byte offset of the dwelling table (0x7F870, 0x12 bytes per record).</summary>
    internal static int DwellingWord(NativeContext ctx, int off)
    {
        int index = off / Settlement.Size, field = off % Settlement.Size;
        // DEVIATION: records past the dwelling count are stale memory in the original; read as zero here.
        if (off < 0 || index >= ctx.State.Settlements.Count) return 0;
        var s = ctx.State.Settlements[index];
        return field switch
        {
            0 => (short)(s.X << 8 | s.Y),
            2 => (short)((byte)s.Owner << 8 | s.Flags),
            4 => (short)(s.Population << 8 | s.Mission),
            6 => (short)(s.Byte06 << 8 | s.Byte07),
            8 => (short)(s.LastBought << 8 | s.LastSold),
            _ => s.Alarm[(field - 10) >> 1],
        };
    }

    /// <summary>Big-endian word at an even offset of a tribe record (0x00..0x4C).</summary>
    internal static int TribeWord(TribeState t, int off) => off switch
    {
        < 0x0A => (ushort)(t.Bytes00[off] << 8 | t.Bytes00[off + 1]),
        < 0x36 => (ushort)t.Words0A[(off - 0x0A) >> 1],
        < 0x46 => (ushort)(t.Bytes36[off - 0x36] << 8 | t.Bytes36[off - 0x35]),
        _ => (ushort)t.Tension[(off - 0x46) >> 1],
    };

    internal static void SetTribeWord(TribeState t, int off, int value)
    {
        switch (off)
        {
            case < 0x0A: t.Bytes00[off] = (byte)(value >> 8); t.Bytes00[off + 1] = (byte)value; break;
            case < 0x36: t.Words0A[(off - 0x0A) >> 1] = (short)value; break;
            case < 0x46: t.Bytes36[off - 0x36] = (byte)(value >> 8); t.Bytes36[off - 0x35] = (byte)value; break;
            default: t.Tension[(off - 0x46) >> 1] = (short)value; break;
        }
    }

    /// <summary>
    /// FUN_0005b4ae(tribe, tribeNation, +d) as called by the begging refusal: the "tension" word lies at
    /// 0x46 + 2·tribeNation of the tribe record, i.e. in the first 16 bytes of the next tribe's record.
    /// </summary>
    private static void AddTensionToTribeNation(NativeContext ctx, int tribe, int tribeNation, int delta)
    {
        // DEVIATION: for the last tribe the word lies in the reports block after the tribe table; not emulated.
        if (tribe + 1 >= GameState.TribeCount) return;
        var next = ctx.State.Tribes[tribe + 1];
        int off = 0x46 + 2 * tribeNation - TribeState.Size;
        int now = Math.Clamp((short)TribeWord(next, off) + delta, 0, 100);
        SetTribeWord(next, off, now);
        if (now >= 100 && (ctx.Relation(tribeNation, tribeNation) & 0x40) != 0)
            ctx.Random.Next(0, 10);                                 // mission burning of a native "nation": none exist
    }
}
