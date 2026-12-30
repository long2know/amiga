using Colonization.Game.Rules;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Europe;

/// <summary>
/// The custom-house step of colony production (hunk93, FUN_00060xxx loop around 0x5F9xx): goods flagged for
/// export are shipped to Europe once the warehouse holds 100, keeping 50 behind. The colony production loop
/// (owned by the colony logic) calls <see cref="SellExports"/> once per colony and turn.
/// </summary>
public sealed class CustomHouse
{
    /// <summary>Exports start when stock reaches this amount.</summary>
    public const int ExportThreshold = 100;
    /// <summary>Amount kept in the warehouse after an export.</summary>
    public const int Reserve = 50;

    private readonly EuropeMarket _market;

    public CustomHouse(EuropeMarket market) => _market = market;

    /// <summary>
    /// Export goods selection: a human uses the colony's export bits (+0x8A); a computer exports everything
    /// except food, lumber, horses, tools and muskets, and keeps ore when the colony has an armory.
    /// </summary>
    public bool IsExported(Colony c, int g)
    {
        if (_market.IsHuman((int)c.Owner)) return (c.CustomHouseExports[g >> 3] & (1 << (g & 7))) != 0;
        if (g is 0 or 5 or 8 or 14 or 15) return false;
        if (g == (int)Goods.Ore && c.HasBuilding(Building.Armory)) return false;
        return true;
    }

    /// <summary>Result of one export.</summary>
    public readonly record struct Export(int Goods, int Amount, int Gross, int Tax, int Net);

    /// <summary>
    /// Sells the colony's exports through its custom house (needs the building, and for a human +0x1B &amp; 3 == 0,
    /// i.e. not blocked by the war of independence). Every exported goods with stock ≥ 100 sells stock - 50 at the
    /// owner's sale price, taxed unless game flag bit 0 is set. Boycotts are not checked and the market is not
    /// updated here (only the trade volume is recorded).
    /// </summary>
    public List<Export> SellExports(int colonyIndex)
    {
        var result = new List<Export>();
        var state = _market.State;
        var c = state.Colonies[colonyIndex];
        int nation = (int)c.Owner;
        if (nation > 3 || !c.HasBuilding(Building.CustomHouse)) return result;
        if ((c.Byte1B & 3) != 0 && _market.IsHuman(nation)) return result;
        var n = state.Nations[nation];
        for (int g = 0; g < GameRules.MarketCargoCount; g++)
        {
            if (!IsExported(c, g) || c.Stock[g] < ExportThreshold) continue;
            int sold = c.Stock[g] - Reserve;
            c.Stock[g] = Reserve;
            int gross = (short)(_market.SellPrice(nation, g) * sold);
            int tax = (state.Header.GameFlags & 1) != 0 ? 0 : gross * (sbyte)n.TaxRate / 100;
            int net = gross - tax;
            EuropeMarket.AddGold(n, net);
            _market.RecordSale(nation, g, sold);
            n.Long22 += tax;
            n.Long26 += net;
            result.Add(new Export(g, sold, gross, tax, net));
        }
        return result;
    }
}
