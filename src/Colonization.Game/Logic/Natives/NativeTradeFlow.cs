using Colonization.Game.Logic.Europe;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Natives;

/// <summary>A TRADE0/TRADE1 (sale) or BUY0/BUY1 (purchase) offer shown to a human player.</summary>
/// <param name="Key">"TRADE0"/"TRADE1"/"BUY0"/"BUY1" (the digit is 1 once the player has haggled).</param>
/// <param name="Goods">Goods offered.</param>
/// <param name="Amount">Goods amount (BUY: NUMBER2).</param>
/// <param name="Price">NUMBER0: the price offered / asked.</param>
/// <param name="Second">NUMBER1: TRADE = the fairer price hinted at, BUY = the counter-offer the player would make.</param>
/// <param name="ValueIndex">TRADE: STRING0 = ValueNames[ValueIndex] (how much the village values the goods), else −1.</param>
public sealed record TradeOffer(string Key, int Goods, int Amount, int Price, int Second, int ValueIndex = -1);

/// <summary>A message raised by the trade screen with its %STRINGn goods and %NUMBERn values.</summary>
public sealed record TradeMessage(string Key, IReadOnlyList<int> Goods, IReadOnlyList<int> Numbers);

/// <summary>
/// Human choices for <see cref="NativeTrade.Trade"/>. Computer players never reach these; their choices are computed
/// as in the original.
/// </summary>
public interface ITradeDecisions
{
    /// <summary>TRADEWHICH: 1-based hold to sell, 0 (or 99) to leave.</summary>
    int ChooseCargo(Unit unit);
    /// <summary>TRADE0: 1 accept, 2 haggle, 3 gift, 4 never mind. TRADE1: 1 accept, 2 haggle, 3 never mind.</summary>
    int SellResponse(TradeOffer offer);
    /// <summary>BUYWHICH: 1..n picks one of <paramref name="goods"/>, anything else leaves.</summary>
    int ChooseBuy(IReadOnlyList<int> goods);
    /// <summary>BUY0/BUY1: 1 accept, 2 haggle (offer <see cref="TradeOffer.Second"/>), 3 never mind.</summary>
    int BuyResponse(TradeOffer offer);
}

/// <summary>Outcome of a trade visit (FUN_00058b96).</summary>
public sealed class TradeResult
{
    /// <summary>Messages shown, in order (BADCARGO, BADHAGGLE0..3, BRING, DEFICIT, NOTENOUGH).</summary>
    public List<TradeMessage> Messages { get; } = new();
    /// <summary>Offers presented to the player (TRADE0/1, BUY0/1), in order.</summary>
    public List<TradeOffer> Offers { get; } = new();
    /// <summary>Goods offered by the unit, −1 if none.</summary>
    public int GoodsOffered { get; set; } = -1;
    /// <summary>Goods handed over (sold or given), 0 if none.</summary>
    public int AmountSold { get; set; }
    /// <summary>The goods were given away (TRADE0 option 3).</summary>
    public bool Gift { get; set; }
    /// <summary>Gold received for the sale.</summary>
    public int GoldReceived { get; set; }
    /// <summary>Goods bought, −1 if none.</summary>
    public int GoodsBought { get; set; } = -1;
    /// <summary>Amount loaded aboard.</summary>
    public int AmountBought { get; set; }
    /// <summary>Gold paid for the purchase.</summary>
    public int GoldPaid { get; set; }
}

public static partial class NativeTrade
{
    /// <summary>
    /// FUN_00058b96 (hunk89): trade between <paramref name="unit"/> (wagon train or ship) of <paramref name="nation"/>
    /// and <paramref name="settlement"/>: sell (accept / haggle / gift) one hold, then buy one of the goods the village
    /// has most of. The village's prices depend on its demand (FUN_0005849e), the tribe tension, the difficulty and,
    /// for purchases, the nation's Europe prices (0x827A8). Failed haggling makes the village refuse those goods
    /// (+7) or refuse to sell at all (+7 = 0xFE). <paramref name="decisions"/> is used for human nations only.
    /// </summary>
    public static TradeResult Trade(NativeContext ctx, int unit, int settlement, int nation, ITradeDecisions? decisions = null)
    {
        var st = ctx.State;
        var u = st.Units[unit];
        var s = st.Settlements[settlement];
        int tribe = ctx.TribeOf(s);
        var tr = st.Tribes[tribe];
        int tribeNation = (int)s.Owner;
        bool human = ctx.IsHuman(nation);
        if (human && decisions is null) throw new ArgumentNullException(nameof(decisions));
        var res = new TradeResult();
        int diff = ctx.Difficulty;

        // 0x58bd6: advisor hints (FUN_000394ea, UI only) on a 1-in-4 chance.
        if (human) ctx.Random.Next(0, 3);
        if (!NativeContext.IsShip(u.Type)) u.CargoAmounts[4] = 0;
        var (econ, supplyOrder) = Prepare(ctx, settlement);
        var demand = econ.Demand;
        var supply = econ.Supply;
        int[] demandOrder = Enumerable.Range(0, 16).ToArray();

        bool mayBuy = true; // F_-32
        int goods = -1, amount = 0, hold = 0, sold = 0; // d4/F_-ce, F_-2a, F_-34, [82704]
        if (u.HoldCount != 0)
        {
            if (u.HoldCount > 1)
            {
                if (!human) hold = ctx.Random.Next(0, u.HoldCount - 1);
                else
                {
                    int c = decisions!.ChooseCargo(u);
                    if (c == 0 || c == 99 || c < 0 || c > u.HoldCount) return Finish(ctx, s, nation, res);
                    hold = c - 1;
                }
            }
            goods = (int)u.GetCargoType(hold);
            amount = u.CargoAmounts[hold];
        }
        int tension = ctx.Tension(tribe, nation); // F_-cc
        res.GoodsOffered = goods;

        if (goods >= 0)
        {
            if (human)
            {
                if ((sbyte)s.LastBought == goods || (sbyte)s.LastSold == goods || demand[goods] == 0)
                {
                    // 0x58e48: BADCARGO with the three goods the village would rather have.
                    if ((sbyte)s.LastBought >= 0) demand[(sbyte)s.LastBought] = 0;
                    if ((sbyte)s.LastSold >= 0) demand[(sbyte)s.LastSold] = 0;
                    SortIndices(demandOrder, demand);
                    res.Messages.Add(new TradeMessage("BADCARGO", [goods, demandOrder[15], demandOrder[14], demandOrder[13]], []));
                    return Finish(ctx, s, nation, res);
                }
                if ((sbyte)s.Byte07 == goods)
                {
                    res.Messages.Add(new TradeMessage("BADHAGGLE1", [goods], []));
                    return Finish(ctx, s, nation, res);
                }
            }

            // 0x58f4e: the opening offer.
            int r = ctx.Random.Next(1, 5);
            int d5 = goods > 8 ? 7 : 6;
            if (goods == (int)Goods.TradeGoods) d5 -= ctx.Random.Next(0, 7);
            if (goods == (int)Goods.Muskets) d5 = d5 + 12 - (sbyte)tr.Bytes00[7];
            if (goods == (int)Goods.Horses) d5 = d5 + 10 - (sbyte)tr.Bytes00[8];
            if (goods == (int)Goods.Tools) d5++;
            int att2 = NativeContext.Attitude(tension) * 2; // F_-30
            if (goods is (int)Goods.Muskets or (int)Goods.Horses) att2 = 0;
            int dg = demand[goods];
            if (dg >= 20) att2 >>= 1;
            int prod = (short)((d5 + 4 - diff + r - att2) * 2) * dg; // muls.w: the sign test is on the long product
            int v = prod < 0 ? 0 : (short)prod;
            v = (short)(v + r * 5);
            int offer = (short)(amount * v / 100);
            offer = Math.Max(1, offer / 2);
            int patience = (short)(dg + 4 - att2); // d4
            int valueIdx = Math.Min(3, patience / 10);
            patience = (patience >> 2) + ctx.Random.Next(0, 1);
            int ceiling = (dg + 1) * 4 + offer; // F_-28

            bool haggled = false; // F_-26
            bool again; // F_-24
            do
            {
                again = false;
                int choice;
                var o = new TradeOffer(haggled ? "TRADE1" : "TRADE0", goods, amount, offer, ceiling, valueIdx);
                if (human)
                {
                    res.Offers.Add(o);
                    choice = decisions!.SellResponse(o);
                }
                else choice = tension < 50 ? 1 : 3;

                switch (choice)
                {
                    case 1:
                        sold = UnitCargo.Unload(u, hold, out _);
                        st.Nations[nation].Gold += offer;
                        tr.Words0A[2 + goods] += (short)sold;
                        s.Byte07 = 0xFF;
                        if (patience > 0)
                        {
                            NativeAlarm.AddTension(ctx, tribe, nation, -2 * patience);
                            ReduceAlarm(s, nation, sold, sold);
                        }
                        SetLastBought(s, unit, goods);
                        if (goods == (int)Goods.Muskets)
                        {
                            if (amount >= 25) tr.Bytes00[7]++;
                            if (amount >= 50) tr.Bytes00[7]++;
                        }
                        if (goods == (int)Goods.Horses)
                        {
                            tr.Words0A[0] += (short)(amount >> 2);
                            if (amount >= 25) tr.Bytes00[8]++;
                            if (amount >= 50) tr.Bytes00[8]++;
                        }
                        res.AmountSold = sold;
                        res.GoldReceived = offer;
                        break;
                    case 2:
                        if (patience > 0 && ctx.Random.Next(1, patience * 8) > diff)
                        {
                            patience--;
                            int raise = (short)(ctx.Random.Next(dg / 2 + 1, dg * 2 + 1) * amount) / 100;
                            offer += Math.Max(1, raise);
                            if (offer >= ceiling) ceiling = offer + 10;
                            again = true;
                            haggled = true;
                        }
                        else
                        {
                            // 0x592e8: the village takes offence and will not take these goods again.
                            s.Byte07 = (byte)goods;
                            NativeAlarm.AddTension(ctx, tribe, nation, (att2 >> 1) + 1);
                            if ((ctx.Relation(nation, tribeNation) & 0x40) != 0)
                                res.Messages.Add(new TradeMessage("BADHAGGLE0", [], []));
                            mayBuy = false;
                        }
                        break;
                    case 3 when !haggled:
                        sold = UnitCargo.Unload(u, hold, out _);
                        s.Byte07 = 0xFF;
                        SetLastBought(s, unit, goods);
                        if (patience >= 0)
                        {
                            patience++;
                            NativeAlarm.AddTension(ctx, tribe, nation, -4 * patience);
                            ReduceAlarm(s, nation, sold * 2, sold);
                        }
                        if (goods == (int)Goods.Muskets) tr.Bytes00[7]++;
                        if (goods == (int)Goods.Horses)
                        {
                            tr.Words0A[0] += (short)(sold >> 2);
                            tr.Bytes00[8]++;
                        }
                        res.AmountSold = sold;
                        res.Gift = true;
                        break;
                    default:
                        mayBuy = false;
                        break;
                }
            } while (again);
        }

        // 0x59426: buying.
        if (ctx.HoldsOf(u.Type) - u.HoldCount < 1) mayBuy = false;
        if (!mayBuy) return Finish(ctx, s, nation, res);
        if ((sbyte)s.LastBought >= 0) demand[(sbyte)s.LastBought] = 0;
        if ((sbyte)s.LastSold >= 0) demand[(sbyte)s.LastSold] = 0;
        SortIndices(demandOrder, demand);
        if (demandOrder[15] != goods && demandOrder[14] != goods && human)
            res.Messages.Add(new TradeMessage("BRING", [demandOrder[15], demandOrder[14], demandOrder[13]], []));
        if (human && s.Byte07 == 0xFE)
        {
            res.Messages.Add(new TradeMessage("BADHAGGLE3", [], []));
            return Finish(ctx, s, nation, res);
        }
        if (goods < 0)
        {
            if (human) res.Messages.Add(new TradeMessage("DEFICIT", [], []));
            return Finish(ctx, s, nation, res);
        }

        // 0x59574: up to three goods the village has most of (not muskets, food, tools or trade goods).
        var ranks = new List<int>();
        var offered = new List<int>();
        for (int i = 0; ranks.Count < 3 && i < 16; i++)
        {
            int g = supplyOrder[15 - i];
            if (g is (int)Goods.Muskets or (int)Goods.Food or (int)Goods.Tools or (int)Goods.TradeGoods) continue;
            ranks.Add(15 - i);
            offered.Add(g);
        }
        int pick;
        var prices = st.Nations[nation].MarketBytes;
        if (human) pick = decisions!.ChooseBuy(offered);
        else
        {
            // 0x595f4: picks the slot whose goods sell best in Europe, but reads supplyOrder[16 - k] (one past the
            // ranking for k = 0) instead of the listed goods.
            // DEVIATION: the out-of-range byte (an uninitialised stack byte, F_-3c) is taken as goods 0.
            pick = 1;
            int best = -9999;
            for (int k = 0; k < 3; k++)
            {
                int g = k == 0 ? 0 : supplyOrder[16 - k];
                int p = EuropePrice(prices, g);
                if (p > best) { best = p; pick = k + 1; }
            }
        }
        if (pick < 1 || pick > 3 || pick > ranks.Count) return Finish(ctx, s, nation, res);
        int rank = ranks[pick - 1];
        int bg = supplyOrder[rank];
        int buyAmount = sold;
        if (NativeContext.IsShip(u.Type)) buyAmount >>= 2;

        int basePrice = 200;
        if (bg >= 8) basePrice += (4 - tr.Level) * 50;
        if (bg >= 7) basePrice += EuropePrice(prices, bg) * (diff * 2 + 15);
        basePrice = (short)basePrice;
        // The village's supply is read by ranking position, not by goods index (original behaviour).
        int price = (short)(basePrice + ctx.Random.Next(0, basePrice) - supply[rank] * 4);
        price = (short)((short)(price + ctx.Tension(tribe, nation) * 4) * buyAmount / 100);
        price = (short)(price + (ctx.Random.Next(0, 2) + diff) * 10);
        if (price < 50) price = 50;

        bool bHaggled = false;
        bool loop;
        do
        {
            loop = false;
            int counter = Math.Max(10, price >> 1);
            int step = Math.Max(1, price >> 2); // F_-ce
            int choice = 1;
            if (human)
            {
                var o = new TradeOffer(bHaggled ? "BUY1" : "BUY0", bg, buyAmount, price, counter);
                res.Offers.Add(o);
                choice = decisions!.BuyResponse(o);
            }
            if (choice == 1)
            {
                var n = st.Nations[nation];
                if (price <= n.Gold)
                {
                    n.Gold -= price;
                    s.LastSold = bg == (int)Goods.Rum ? (byte)0xFF : (byte)bg;
                    tr.Words0A[2 + bg] -= (short)buyAmount;
                    Load(ctx, u, bg, buyAmount);
                    NativeAlarm.AddTension(ctx, tribe, nation, -ctx.Random.Next(0, price / 25 + 1));
                    res.GoodsBought = bg;
                    res.AmountBought = buyAmount;
                    res.GoldPaid = price;
                }
                else
                {
                    if (human) res.Messages.Add(new TradeMessage("NOTENOUGH", [], [n.Gold]));
                    NativeAlarm.AddTension(ctx, tribe, nation, 1);
                }
            }
            else if (choice == 2)
            {
                int r = ctx.Random.Next(0, supply[rank] / 25 + 8);
                if (price > 10 && r > diff + 1)
                {
                    price = Math.Max(10, price - step);
                    if (ctx.Random.Next(1, 8 - diff) == 1) NativeAlarm.AddTension(ctx, tribe, nation, 1);
                    if ((ctx.Relation(nation, tribeNation) & 0x40) != 0)
                    {
                        loop = true;
                        bHaggled = true;
                    }
                }
                else
                {
                    NativeAlarm.AddTension(ctx, tribe, nation, 2);
                    if ((ctx.Relation(nation, tribeNation) & 0x40) != 0)
                    {
                        s.Byte07 = 0xFE;
                        res.Messages.Add(new TradeMessage("BADHAGGLE2", [], []));
                    }
                }
            }
        } while (loop);
        return Finish(ctx, s, nation, res);
    }

    /// <summary>0x59a08: the nation's alarm in the settlement never stays negative.</summary>
    private static TradeResult Finish(NativeContext ctx, Settlement s, int nation, TradeResult res)
    {
        if (s.Alarm[nation] < 0) s.Alarm[nation] = 0;
        return res;
    }

    /// <summary>Alarm[n] −= <paramref name="by"/> (clamped at 0), cleared outright for a full hold of 100.</summary>
    private static void ReduceAlarm(Settlement s, int nation, int by, int amount)
    {
        s.Alarm[nation] = (short)Math.Max(0, s.Alarm[nation] - by);
        if (amount == 100) s.Alarm[nation] = 0;
    }

    /// <summary>
    /// +8 = goods just bought by the village, 0xFF for muskets and horses. The original compares the UNIT INDEX
    /// (F_4) with 15 and 8 instead of the goods (0x591f6, 0x59364); kept as is.
    /// </summary>
    private static void SetLastBought(Settlement s, int unit, int goods) =>
        s.LastBought = unit is 15 or 8 ? (byte)0xFF : (byte)goods;

    /// <summary>0x827A8 + nation*16 + g: the Europe sale price cache (max(0, bid − 1), FUN_0006c8bc).</summary>
    internal static int EuropePrice(byte[] market, int g) => Math.Max(0, (sbyte)market[g & 0x0F] - 1);

    /// <summary>FUN_000502ec with the @UNIT holds of the native context (same algorithm as <see cref="UnitCargo.Load"/>).</summary>
    private static void Load(NativeContext ctx, Unit u, int g, int amount)
    {
        int remaining = (short)amount;
        for (int slot = 0; slot < u.HoldCount; slot++)
        {
            if ((int)u.GetCargoType(slot) != g) continue;
            int have = u.CargoAmounts[slot];
            int add = Math.Min(100 - have, remaining);
            if (add <= 0) continue;
            u.CargoAmounts[slot] = (byte)(have + add);
            remaining -= add;
        }
        if (remaining != 0 && u.HoldCount < ctx.HoldsOf(u.Type))
        {
            u.SetCargoType(u.HoldCount, (Goods)g);
            u.CargoAmounts[u.HoldCount] = (byte)remaining;
            u.HoldCount++;
        }
    }
}
