using Colonization.Game.Rules;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Europe;

/// <summary>
/// Tax rate changes and the King's tax events (hunk96 FUN_00070a34, FUN_000710fa, FUN_00071208). Only the
/// market/treasury side is handled here: what triggers the events each turn belongs to the politics/turn logic.
/// </summary>
public sealed class EuropeTax
{
    /// <summary>FUN_00070a34: maximum tax rate (0x4B).</summary>
    public const int MaxTaxRate = 75;
    /// <summary>FUN_000710fa: the King only offers money for a tax raise while the rate is below 60.</summary>
    public const int OfferTaxLimit = 60;
    /// <summary>FUN_00070a34: goods dumped in the harbour on a refused raise (at most 100).</summary>
    public const int PartyAmount = 100;

    private readonly EuropeMarket _market;
    private readonly GameRandom _random;

    public EuropeTax(EuropeMarket market, GameRandom random)
    {
        _market = market;
        _random = random;
    }

    private GameState State => _market.State;
    private int Difficulty => (int)State.Header.Difficulty;

    /// <summary>
    /// The goods and colony the King names in a tax raise ("in honour of my marriage..."): the party goods if the
    /// raise is refused.
    /// </summary>
    public readonly record struct TaxRaiseOffer(int Nation, int OldRate, int NewRate, int Goods, int Colony);

    /// <summary>Outcome of <see cref="ChangeTax"/>.</summary>
    /// <param name="Delta">Applied change after clamping (0 = nothing happened).</param>
    /// <param name="Goods">Goods named by the King, -1 if none.</param>
    /// <param name="Colony">Colony that would hold the party, -1 if none.</param>
    /// <param name="Refused">True when the human refused: the rate was restored and goods g is boycotted.</param>
    /// <param name="PartyAmount">Goods destroyed in the party (they become liberty bells in that colony).</param>
    public readonly record struct TaxChangeResult(int Delta, int NewRate, int Goods, int Colony, bool Refused, int PartyAmount);

    /// <summary>
    /// FUN_00070a34: changes nation's tax rate by <paramref name="delta"/>, clamping to 0..75. For a human player a
    /// raise names goods chosen at random weighted by trade volume (|+0x7C[16+g]| / 100; muskets and horses /4,
    /// tools and food /2) among the non-boycotted goods that a colony with flag 0x40 (coastal) has in stock; the
    /// colony with the most of it is the party colony. <paramref name="acceptRaise"/> is asked (the "KINGTAX"
    /// dialogue); refusing restores the old rate, removes min(stock, 100) of the goods, adds that many liberty
    /// bells to the colony and boycotts the goods. A computer player always accepts.
    /// </summary>
    public TaxChangeResult ChangeTax(int nation, int delta, Func<TaxRaiseOffer, bool>? acceptRaise = null)
    {
        var n = State.Nations[nation];
        int tax = (sbyte)n.TaxRate;
        if (delta < 0 && tax < -delta) delta = -tax;
        tax += delta;
        if (tax > MaxTaxRate)
        {
            delta -= tax - MaxTaxRate;
            tax = MaxTaxRate;
        }
        n.TaxRate = (byte)tax;
        if (delta == 0 || !_market.IsHuman(nation)) return new TaxChangeResult(delta, tax, -1, -1, false, 0);

        var weight = new int[16];
        for (int g = 0; g < 16; g++) weight[g] = Math.Abs(n.TradeTotals[16 + g]) / 100;
        weight[(int)Goods.Muskets] >>= 2;
        weight[(int)Goods.Horses] >>= 2;
        weight[(int)Goods.Tools] >>= 1;
        weight[(int)Goods.Food] >>= 1;

        var candidate = new int[16];
        var colonyOf = new int[16];
        Array.Fill(colonyOf, -1);
        for (int c = 0; c < State.Colonies.Count; c++)
        {
            var col = State.Colonies[c];
            if ((int)col.Owner != nation || (col.Flags & 0x40) == 0) continue;
            for (int g = 0; g < 16; g++)
            {
                if (_market.IsBoycotted(nation, g)) continue;
                if (col.Stock[g] > candidate[g])
                {
                    candidate[g] = col.Stock[g];
                    colonyOf[g] = c;
                }
            }
        }
        int sum = 0;
        for (int g = 0; g < 16; g++)
            if (candidate[g] != 0) sum += weight[g];
        _random.Next(1, (short)sum);
        int pick = -1;
        int rem = sum;
        for (int g = 0; g < 16; g++)
        {
            if (candidate[g] == 0) continue;
            if (rem - weight[g] <= 0)
            {
                pick = g;
                break;
            }
            rem -= weight[g];
        }

        if (pick < 0 || delta < 0 || _market.IsBoycotted(nation, pick))
            return new TaxChangeResult(delta, tax, pick, pick < 0 ? -1 : colonyOf[pick], false, 0);

        int colony = colonyOf[pick];
        bool accepted = acceptRaise?.Invoke(new TaxRaiseOffer(nation, tax - delta, tax, pick, colony)) ?? true;
        if (accepted) return new TaxChangeResult(delta, tax, pick, colony, false, 0);

        tax -= delta;
        n.TaxRate = (byte)tax;
        var party = State.Colonies[colony];
        int amount = Math.Min((int)party.Stock[pick], PartyAmount);
        party.Stock[pick] = (short)(party.Stock[pick] - amount);
        party.Bells += amount;
        _market.SetBoycott(nation, pick, true);
        return new TaxChangeResult(0, tax, pick, colony, true, amount);
    }

    /// <summary>FUN_000710fa: gold the King offers for the next raise: max(1, 6 - ((count + 1) >> 1) - difficulty) × 100.</summary>
    public int KingOfferGold(int nation)
    {
        int count = State.Nations[nation].Bytes02[3];
        int k = 6 - ((count + 1) >> 1) - Difficulty;
        return (k < 1 ? 1 : k) * 100;
    }

    /// <summary>
    /// FUN_000710fa: if the rate is below 60 the King offers <see cref="KingOfferGold"/> for a raise of
    /// count + difficulty/2 + 5 points. Accepting pays the gold, raises the tax through <see cref="ChangeTax"/>
    /// (which, like the original, may still name party goods via <paramref name="acceptRaise"/>) and increments
    /// the offer counter (+0x05). Returns true if the gold was accepted.
    /// </summary>
    public bool KingTaxOffer(int nation, Func<int, int, bool> accept, Func<TaxRaiseOffer, bool>? acceptRaise = null)
    {
        var n = State.Nations[nation];
        if ((sbyte)n.TaxRate >= OfferTaxLimit) return false;
        int gold = KingOfferGold(nation);
        int raise = n.Bytes02[3] + (Difficulty >> 1) + 5;
        if (!accept(gold, raise)) return false;
        EuropeMarket.AddGold(n, gold);
        ChangeTax(nation, raise, acceptRaise);
        n.Bytes02[3]++;
        return true;
    }

    /// <summary>
    /// FUN_00071208: the King's periodic tax adjustment. cap = (difficulty/2 + 1) × 4 × (turn/400 + 1); a rate
    /// below 2 or within cap + 5 is raised by Random(1, difficulty) × 2; a rate above the cap is lowered by
    /// Random(1, 5 - difficulty) with probability 1/(difficulty + 1).
    /// </summary>
    public TaxChangeResult KingAdjustTax(int nation, Func<TaxRaiseOffer, bool>? acceptRaise = null)
    {
        int tax = (sbyte)State.Nations[nation].TaxRate;
        int cap = (sbyte)(((Difficulty >> 1) + 1) * 4 * (State.Header.Turn / 400 + 1));
        if (tax < 2 || tax <= (sbyte)(cap + 5))
            return ChangeTax(nation, _random.Next(1, Difficulty) * 2, acceptRaise);
        if (tax > cap && _random.Next(1, Difficulty + 1) == 1)
            return ChangeTax(nation, -_random.Next(1, 5 - Difficulty), acceptRaise);
        return new TaxChangeResult(0, tax, -1, -1, false, 0);
    }
}
