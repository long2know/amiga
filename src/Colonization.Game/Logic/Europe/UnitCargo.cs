using Colonization.Game.Rules;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Europe;

/// <summary>
/// Cargo holds of ships and wagon trains (hunk84). A unit has <see cref="Unit.HoldCount"/> used slots, each with a
/// goods nibble (<see cref="Unit.GetCargoType"/>) and an amount byte; one slot holds at most 100.
/// The number of holds is the @UNIT Holds column.
/// </summary>
public static class UnitCargo
{
    /// <summary>Maximum amount of goods in one hold.</summary>
    public const int HoldCapacity = 100;

    public static int Holds(GameRules rules, Unit u) => (byte)rules.Units[(int)u.Type].Holds;

    /// <summary>
    /// FUN_0005043c: free holds for goods <paramref name="g"/> and the amount that fits. When any hold is empty
    /// the result is the number of empty holds and amount = empty × 100 (partial slots are not counted). Only
    /// when every hold is used are the partial slots of <paramref name="g"/> counted (amount = Σ(100 - amount)).
    /// </summary>
    public static int FreeSpace(GameRules rules, Unit u, Goods g, out int amount)
    {
        int free = (short)(Holds(rules, u) - u.HoldCount);
        amount = (short)(free * 100);
        if (free == 0)
        {
            for (int s = 0; s < u.HoldCount; s++)
            {
                if (u.GetCargoType(s) != g) continue;
                int a = u.CargoAmounts[s];
                if (a < HoldCapacity)
                {
                    free++;
                    amount = amount + 100 - a;
                }
            }
        }
        return free;
    }

    /// <summary>FUN_000504da: first slot holding goods <paramref name="g"/>, or -1.</summary>
    public static int FindSlot(Unit u, Goods g)
    {
        for (int s = 0; s < u.HoldCount; s++)
            if (u.GetCargoType(s) == g) return s;
        return -1;
    }

    /// <summary>Total amount of goods <paramref name="g"/> aboard.</summary>
    public static int Amount(Unit u, Goods g)
    {
        int total = 0;
        for (int s = 0; s < u.HoldCount; s++)
            if (u.GetCargoType(s) == g) total += u.CargoAmounts[s];
        return total;
    }

    /// <summary>
    /// FUN_000502ec: tops up every partial slot of <paramref name="g"/> (each to at most 100), then puts any
    /// remainder in a new slot if a hold is free. Returns the amount that did not fit (dropped by the original).
    /// </summary>
    public static int Load(GameRules rules, Unit u, Goods g, int amount)
    {
        int remaining = (short)amount;
        for (int s = 0; s < u.HoldCount; s++)
        {
            if (u.GetCargoType(s) != g) continue;
            int have = u.CargoAmounts[s];
            int room = 100 - have;
            if (room == 0) continue;
            int add = room < remaining ? room : remaining;
            u.CargoAmounts[s] = (byte)(have + add);
            remaining -= add;
        }
        if (remaining != 0)
        {
            int slot = u.HoldCount;
            if (slot < Holds(rules, u))
            {
                u.SetCargoType(slot, g);
                u.CargoAmounts[slot] = (byte)remaining;
                u.HoldCount++;
                remaining = 0;
            }
        }
        return remaining;
    }

    /// <summary>
    /// FUN_000503b4: empties slot <paramref name="slot"/>, shifting the later slots down. Returns the amount and
    /// the goods it held (amount 0 and goods 0 if the slot is not in use).
    /// </summary>
    public static int Unload(Unit u, int slot, out Goods goods)
    {
        goods = 0;
        if (slot < 0 || slot >= u.HoldCount) return 0;
        goods = u.GetCargoType(slot);
        int amount = u.CargoAmounts[slot];
        for (int s = slot; s < u.HoldCount - 1; s++)
        {
            u.SetCargoType(s, u.GetCargoType(s + 1));
            u.CargoAmounts[s] = u.CargoAmounts[s + 1];
        }
        u.HoldCount--;
        return amount;
    }

    /// <summary>
    /// FUN_000507f4: moves up to <paramref name="amount"/> goods (and at most 100) from the colony warehouse into
    /// the unit; the unit loses its orders unless it is on a trade route. Returns the amount moved.
    /// </summary>
    public static int LoadFromColony(GameRules rules, Unit u, Colony c, Goods g, int amount)
    {
        int stock = c.Stock[(int)g];
        int take = stock > 99 ? 100 : stock;
        if ((short)amount <= take) take = (short)amount;
        c.Stock[(int)g] = (short)(stock - take);
        Load(rules, u, g, take);
        if (u.Orders != UnitOrders.TradeRoute) u.Orders = UnitOrders.None;
        return take;
    }
}
