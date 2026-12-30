using Colonization.Game.Rules;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Europe;

/// <summary>
/// The European market of hunk96. Each nation has its own bid price per goods (nation +0x4C, signed byte) and a
/// trade-volume accumulator (nation +0x5C, word); the static parameters come from @CARGO
/// (<see cref="CargoMarket"/>). The original keeps the "current market nation" in 0x8277C (selected by
/// hunk96_start); here every call takes the nation explicitly.
/// Trade totals (nation +0x7C, three tables of 16 longs): [g] = net gold, [16 + g] and [32 + g] = goods volume.
/// </summary>
public sealed class EuropeMarket
{
    /// <summary>FUN_0004d69c: the treasury is clamped to 0..999999.</summary>
    public const int MaxGold = 999999;
    /// <summary>FUN_0006c8dc: year before which furs get +1 target price (0x6A4).</summary>
    public const int FurBonusYear1 = 1700;
    /// <summary>FUN_0006c8dc: year before which furs get another +1 (0x640).</summary>
    public const int FurBonusYear2 = 1600;
    /// <summary>FUN_0006f832: arrears = ask price × 500.</summary>
    public const int ArrearsFactor = 500;

    private readonly GameState _state;
    private readonly GameRules _rules;
    private readonly GameRandom _random;

    public EuropeMarket(GameState state, GameRules rules, GameRandom random)
    {
        _state = state;
        _rules = rules;
        _random = random;
    }

    public GameState State => _state;
    public GameRules Rules => _rules;

    public CargoMarket Params(int g) =>
        _rules.Cargo[g].Market ?? throw new ArgumentOutOfRangeException(nameof(g), "Goods has no market data.");

    private NationState N(int nation) => _state.Nations[nation];

    /// <summary>Human test used by every hunk96 routine: nation &lt; 4 and player +0x31 == 0.</summary>
    public bool IsHuman(int nation) => nation < 4 && _state.Players[nation].Control == PlayerControl.Human;

    private int Difficulty => (int)_state.Header.Difficulty;

    /// <summary>Current bid (nation +0x4C + g, signed byte).</summary>
    public int Bid(int nation, int g) => (sbyte)N(nation).MarketBytes[g];

    /// <summary>FUN_0006c87e: purchase price = max(0, bid + Spread).</summary>
    public int AskPrice(int nation, int g) => Math.Max(0, Bid(nation, g) + Params(g).Spread);

    /// <summary>FUN_0006c8bc: sale price = max(0, bid - 1) (also cached at 0x827A8 + nation*16 + g).</summary>
    public int SellPrice(int nation, int g) => Math.Max(0, Bid(nation, g) - 1);

    /// <summary>FUN_0006ce0c: boycott bit g of nation +0x20.</summary>
    public bool IsBoycotted(int nation, int g) => (N(nation).Words1E[1] & (1 << g)) != 0;

    public void SetBoycott(int nation, int g, bool on)
    {
        var n = N(nation);
        n.Words1E[1] = on ? (short)(n.Words1E[1] | (1 << g)) : (short)(n.Words1E[1] & ~(1 << g));
    }

    /// <summary>FUN_0004d69c: adds (or with a negative amount subtracts) gold, clamping to 0..999999.</summary>
    public static void AddGold(NationState n, int amount)
    {
        int v = n.Gold + amount;
        if (v <= 0) v = 0;
        if (v >= MaxGold) v = MaxGold;
        n.Gold = v;
    }

    /// <summary>
    /// FUN_0006e6ba: difficulty-dependent extra volume per trade: (short)(k*16*amount)/100 with k = difficulty - 2
    /// for a human nation, -2 for the computer.
    /// </summary>
    public int DifficultyVolume(int nation, int amount)
    {
        int k = IsHuman(nation) ? Difficulty - 2 : -2;
        return (short)((short)(k << 4) * (short)amount) / 100;
    }

    /// <summary>
    /// FUN_0006e706: records a purchase of <paramref name="amount"/> goods by <paramref name="nation"/>. Every
    /// European market's volume drops by (amount &lt;&lt; VolumeShift) + extra (pushing all prices up); the buyer's
    /// totals record the goods and the gold spent.
    /// </summary>
    public void RecordPurchase(int nation, int g, int amount)
    {
        var p = Params(g);
        int vol = (short)((short)amount << p.VolumeShift);
        for (int i = 0; i < 4; i++)
        {
            int extra = DifficultyVolume(nation, amount);
            var n = N(i);
            n.MarketWords[g] = (short)(n.MarketWords[g] - vol - extra);
        }
        var b = N(nation);
        b.TradeTotals[16 + g] -= (short)amount;
        b.TradeTotals[32 + g] -= (short)amount;
        b.TradeTotals[g] -= (short)((short)amount * AskPrice(nation, g));
    }

    /// <summary>
    /// FUN_0006e79e: records a sale. Markets 0..2 gain (amount &lt;&lt; VolumeShift) + extra volume, market 3 two
    /// thirds of it (the Dutch market reacts less); the seller's totals record the goods and the after-tax gold.
    /// </summary>
    public void RecordSale(int nation, int g, int amount)
    {
        var p = Params(g);
        short d = (short)((short)((short)amount << p.VolumeShift) + DifficultyVolume(nation, amount));
        for (int i = 0; i < 3; i++) N(i).MarketWords[g] += d;
        N(3).MarketWords[g] += (short)((short)(d + d) / 3);
        var s = N(nation);
        s.TradeTotals[16 + g] += (short)amount;
        s.TradeTotals[32 + g] += (short)amount;
        int gross = (short)((short)amount * SellPrice(nation, g));
        s.TradeTotals[g] += gross * (100 - (sbyte)s.TaxRate) / 100;
    }

    /// <summary>
    /// FUN_0006c8dc: market update for one nation. <paramref name="setPrices"/> = mode 1 (new game): the bids of
    /// rum, cigars, cloth and coats are set straight to their supply-balanced targets and nothing else happens.
    /// Mode 0 (every turn with <paramref name="onlyGoods"/> = -1, after each trade with the traded goods) nudges the
    /// volumes towards the targets, applies the drift and moves each bid one step when the volume crosses
    /// ±Rise/Fall × 100. Returns the goods whose price changed (+1 rise / -1 fall) for the UI messages.
    /// </summary>
    public List<(int Goods, int Change)> Update(int nation, bool setPrices, int onlyGoods = -1)
    {
        var changes = new List<(int, int)>();
        var n = N(nation);
        var h = _state.Header;
        var tot = new int[16];
        for (int g = 0; g < 16; g++)
        {
            tot[g] = h.GoodsSeeds[g];
            for (int i = 0; i < 4; i++)
            {
                int t = N(i).TradeTotals[32 + g];
                tot[g] += t < 0 ? 0 : t;
            }
            if (!setPrices && nation == 0) h.GoodsSeeds[g] -= (short)(tot[g] >> 7);
        }

        // Manufactured goods 9..12: target = 3 * Σ / own total.
        int sum = tot[9] + tot[10] + tot[11] + tot[12];
        if (sum < 1) sum = 1;
        for (int g = 9; g <= 12; g++)
        {
            if (onlyGoods >= 0 && onlyGoods != g) continue;
            if (tot[g] < 1) tot[g] = 1;
            int target = 3 * sum / tot[g];
            var p = Params(g);
            if (setPrices)
            {
                if (target <= p.MinBid) target = p.MinBid;
                if (target >= p.MaxBid) target = p.MaxBid;
                n.MarketBytes[g] = (byte)target;
            }
            else
            {
                int s = Math.Sign((short)(Bid(nation, g) - target));
                n.MarketWords[g] += (short)(s * ((p.RiseVolume + p.FallVolume) / 2) * 100);
            }
        }
        if (setPrices) return changes;

        // Raw goods 1..4 (furs count half): same balancing without the ×100.
        sum = tot[1] + tot[2] + tot[3] + (tot[4] >> 1);
        if (sum < 1) sum = 1;
        for (int g = 1; g <= 4; g++)
        {
            if (onlyGoods >= 0 && onlyGoods != g) continue;
            int t = tot[g];
            if (g == 4) t >>= 1;
            if (t < 1) t = 1;
            int target = 3 * sum / t;
            if (g == 4)
            {
                if (h.Year < FurBonusYear1) target++;
                if (h.Year < FurBonusYear2) target++;
            }
            var p = Params(g);
            int s = Math.Sign((short)(Bid(nation, g) - target));
            n.MarketWords[g] += (short)(s * ((p.RiseVolume + p.FallVolume) / 2));
        }

        bool aiMarket = !IsHuman(nation);
        for (int g = 0; g < 16; g++)
        {
            if (onlyGoods >= 0 && onlyGoods != g) continue;
            var p = Params(g);
            sbyte limit = p.MaxBid;
            if (g >= 14 && aiMarket)
            {
                limit = (sbyte)(limit - (sbyte)((4 - Difficulty) * 2) - (sbyte)((600 - h.Turn) / 100));
                if (onlyGoods < 0 && (sbyte)n.MarketBytes[g] > limit)
                    n.MarketWords[g] += (short)(p.FallVolume * 100);
            }
            int drift = p.Drift;
            if (nation == 3 && (h.Turn & 1) != 0) drift += drift;
            n.MarketWords[g] += (short)drift;

            int rise = p.RiseVolume * 100;
            if (n.MarketWords[g] <= -rise)
            {
                n.MarketWords[g] += (short)rise;
                if ((sbyte)n.MarketBytes[g] < limit)
                {
                    n.MarketBytes[g]++;
                    changes.Add((g, 1));
                }
            }
            int fall = p.FallVolume * 100;
            if (n.MarketWords[g] >= fall)
            {
                n.MarketWords[g] -= (short)fall;
                if ((sbyte)n.MarketBytes[g] > p.MinBid)
                {
                    n.MarketBytes[g]--;
                    changes.Add((g, -1));
                }
            }
            if (onlyGoods >= 0) n.MarketWords[g] -= (short)drift;
            if (aiMarket && (g == 15 || g == 14 || g == 8))
            {
                int cap = (short)((4 - Difficulty) * 3) >> 1;
                cap += 3;
                if ((sbyte)n.MarketBytes[g] > cap) n.MarketBytes[g] = (byte)cap;
            }
        }
        return changes;
    }

    /// <summary>
    /// Market part of the new-game nation setup FUN_0007302a: one random initial bid per goods,
    /// InitialBidMin + Random(0, InitialBidMax - InitialBidMin), shared by all four nations, then the mode-1
    /// update for each nation.
    /// </summary>
    public void InitializePrices()
    {
        for (int g = 0; g < GameRules.MarketCargoCount; g++)
        {
            var p = Params(g);
            int bid = _random.Next(0, (short)(p.InitialBidMax - p.InitialBidMin)) + p.InitialBidMin;
            for (int i = 0; i < 4; i++) N(i).MarketBytes[g] = (byte)bid;
        }
        for (int i = 0; i < 4; i++) Update(i, setPrices: true);
    }

    /// <summary>Arrears that lift the boycott of goods g (FUN_0006f832): ask × 500, as a word.</summary>
    public int ArrearsCost(int nation, int g) => (short)(AskPrice(nation, g) * ArrearsFactor);

    /// <summary>
    /// FUN_0006f832. Human: if <paramref name="accept"/> and the treasury covers the arrears, the gold is paid (and
    /// counted as tax, +0x22) and the boycott of g is lifted - but the function still returns false, so the sale
    /// that triggered it is abandoned (original behaviour). Computer: every boycott is lifted for free and the
    /// result is true.
    /// </summary>
    public bool PayArrears(int nation, int g, bool accept, out bool paid)
    {
        paid = false;
        var n = N(nation);
        if (!IsHuman(nation))
        {
            n.Words1E[1] = 0;
            return true;
        }
        int cost = ArrearsCost(nation, g);
        if (accept && n.Gold >= cost)
        {
            n.Gold -= cost;
            n.Long22 += cost;
            SetBoycott(nation, g, false);
            paid = true;
        }
        return false;
    }

    /// <summary>
    /// FUN_0006e972 (doIt path) + FUN_0006e868: buys goods into a ship or wagon train in Europe. The amount is
    /// the free space for g capped at 100, further capped by <paramref name="requested"/> when given (the
    /// "HOWMUCH4" prompt). Fails when no hold has room or the treasury cannot cover ask × amount.
    /// Boycotts are not checked here (the Europe screen checks them; trade routes do not).
    /// Returns the amount bought (0 on failure). The price changes of the market update (the PRICEUP / PRICEDOWN
    /// messages of FUN_0006c8dc) are appended to <paramref name="priceChanges"/> when given.
    /// </summary>
    public int Buy(int unitIndex, Goods goods, int? requested = null, List<(int Goods, int Change)>? priceChanges = null)
    {
        var u = _state.Units[unitIndex];
        int nation = u.NationByte & 0x0F;
        int g = (int)goods;
        if (UnitCargo.FreeSpace(_rules, u, goods, out int amount) == 0) return 0;
        if (amount > 99) amount = 100;
        if (requested is int r)
        {
            if (r <= amount) amount = r;
            if (amount < 1) return 0;
        }
        int cost = (short)(AskPrice(nation, g) * amount);
        if (N(nation).Gold < cost) return 0;
        AddGold(N(nation), -cost);
        RecordPurchase(nation, g, amount);
        UnitCargo.Load(_rules, u, goods, amount);
        var changes = Update(nation, setPrices: false, g);
        priceChanges?.AddRange(changes);
        return amount;
    }

    /// <summary>Result of <see cref="Sell"/>.</summary>
    public readonly record struct SaleResult(bool Sold, int Amount, int Gross, int Tax, int Net);

    /// <summary>
    /// FUN_0006edb4 + FUN_0006e8c2: sells the first slot of g (FUN_000504da; at most <paramref name="maxAmount"/>,
    /// 100 without a prompt; the excess stays aboard). A boycotted sale first calls <see cref="PayArrears"/> with
    /// <paramref name="payArrears"/>; for a human it never proceeds. Tax = gross × rate / 100 goes to +0x22, the
    /// net to the treasury (clamped) and +0x26. Price changes go to <paramref name="priceChanges"/> when given.
    /// </summary>
    public SaleResult Sell(int unitIndex, Goods goods, int maxAmount = UnitCargo.HoldCapacity, bool payArrears = false,
        List<(int Goods, int Change)>? priceChanges = null) =>
        SellSlot(unitIndex, UnitCargo.FindSlot(_state.Units[unitIndex], goods), maxAmount, payArrears, priceChanges);

    /// <summary>
    /// <see cref="Sell"/> of a given hold <paramref name="slot"/> instead of the first slot holding its goods
    /// (used by the Europe screen when a particular hold is dragged to the market).
    /// </summary>
    public SaleResult SellSlot(int unitIndex, int slot, int maxAmount = UnitCargo.HoldCapacity, bool payArrears = false,
        List<(int Goods, int Change)>? priceChanges = null)
    {
        var u = _state.Units[unitIndex];
        int nation = u.NationByte & 0x0F;
        if (slot < 0 || slot >= u.HoldCount) return default;
        var goods = u.GetCargoType(slot);
        int g = (int)goods;
        if (IsBoycotted(nation, g) && !PayArrears(nation, g, payArrears, out _)) return default;
        if (maxAmount > 99) maxAmount = 100;
        if (maxAmount < 1) return default;

        int amount = UnitCargo.Unload(u, slot, out _);
        if (maxAmount < amount)
        {
            UnitCargo.Load(_rules, u, goods, amount - maxAmount);
            amount = maxAmount;
        }
        int gross = (short)(SellPrice(nation, g) * amount);
        RecordSale(nation, g, amount);

        var n = N(nation);
        int tax = (short)(gross * (sbyte)n.TaxRate / 100);
        int net = (short)(gross - tax);
        AddGold(n, net);
        n.Long22 += tax;
        n.Long26 += net;
        var changes = Update(nation, setPrices: false, g);
        priceChanges?.AddRange(changes);
        return new SaleResult(true, amount, gross, tax, net);
    }
}
