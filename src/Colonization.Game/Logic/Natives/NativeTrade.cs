using Colonization.Game.State;

namespace Colonization.Game.Logic.Natives;

/// <summary>Trading with a native settlement by wagon train or ship (FUN_00058b96, hunk89).</summary>
public static partial class NativeTrade
{
    /// <summary>FUN_000136dc: stable ascending sort of goods indices by weight (ties keep index order).</summary>
    internal static int[] SortIndices(int[] values) => SortIndices(Enumerable.Range(0, values.Length).ToArray(), values);

    /// <summary>FUN_000136dc on an existing index array (the original sorts the caller's array in place).</summary>
    internal static int[] SortIndices(int[] idx, int[] values)
    {
        for (int i = 1; i < idx.Length; i++)
        for (int j = idx.Length - 1; j >= i; j--)
            if (values[idx[j - 1]] > values[idx[j]])
                (idx[j - 1], idx[j]) = (idx[j], idx[j - 1]);
        return idx;
    }

    /// <summary>
    /// FUN_00058b96 preparation (query mode, nation −1): re-seed the RNG from the timer, compute the weights, drop the
    /// demand for food when the village sells more food than coats, and drop the demand for its three most-supplied goods
    /// (food in that list is replaced by coats for the sale offer). Returns the economy and the supply ranking.
    /// </summary>
    internal static (SettlementEconomy Econ, int[] SupplyOrder) Prepare(NativeContext ctx, int settlement)
    {
        ctx.Randomize();
        var econ = ProductionWeights.Compute(ctx, settlement);
        int food = econ.Supply[0];
        econ.Supply[0] = 0;
        if (food > econ.Supply[13]) econ.Demand[0] = 0;
        var order = SortIndices(econ.Supply);
        for (int k = 1; k <= 3; k++)
        {
            econ.Demand[order[16 - k]] = 0;
            if (order[16 - k] == 0) order[16 - k] = (int)Goods.Coats;
        }
        return (econ, order);
    }

    /// <summary>
    /// The three goods the chief asks for in CHIEFHOWDY (FUN_00059ede after the FUN_00058b96 query): the most demanded
    /// goods, ignoring the ones the village last bought and sold.
    /// </summary>
    public static IReadOnlyList<int> WantedGoods(NativeContext ctx, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        var (econ, _) = Prepare(ctx, settlement);
        if ((sbyte)s.LastBought >= 0) econ.Demand[(sbyte)s.LastBought & 0x0F] = 0;
        if ((sbyte)s.LastSold >= 0) econ.Demand[(sbyte)s.LastSold & 0x0F] = 0;
        var order = SortIndices(econ.Demand);
        return [order[15], order[14], order[13]];
    }
}
