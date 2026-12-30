using Colonization.Game.Rules;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Europe;

/// <summary>
/// Executes a ship's or wagon train's trade route (hunk62 FUN_00037c18). A unit on a route has orders
/// <see cref="UnitOrders.TradeRoute"/> and its specialty byte holds the route (low nibble) and current stop
/// (high nibble). A stop's colony 999 means Europe. Stop data (+2..+9): +2 low nibble = unload count, high
/// nibble = load count; unload goods i is nibble i of +6..+8, load goods j nibble j of +3..+5 (odd = high).
/// </summary>
public sealed class TradeRouteRunner
{
    /// <summary>Stop colony value for Europe.</summary>
    public const short EuropeStop = 999;

    private readonly EuropeMarket _market;
    private readonly EuropeTransit _transit;
    private readonly UnitStacks _stacks;

    public TradeRouteRunner(EuropeMarket market, EuropeTransit transit, UnitStacks stacks)
    {
        _market = market;
        _transit = transit;
        _stacks = stacks;
    }

    private GameState State => _market.State;
    private GameRules Rules => _market.Rules;

    /// <summary>What <see cref="Execute"/> did.</summary>
    public enum Outcome
    {
        /// <summary>The unit had no trade-route order (its orders were cleared).</summary>
        NotOnRoute,
        /// <summary>Destination set; the unit must now move there (path-finding belongs to the movement code).</summary>
        MoveRequired,
        /// <summary>The ship left Europe for the New World.</summary>
        SailedToAmerica,
        /// <summary>Goods were exchanged and the next stop selected.</summary>
        Serviced,
        /// <summary>Serviced, but every stop is the same place ("ROUTELOOP"); the unit's moves were ended.</summary>
        RouteLoop,
    }

    public static int RouteOf(Unit u) => (byte)u.Specialty & 0x0F;
    public static int StopOf(Unit u) => (byte)u.Specialty >> 4;

    /// <summary>FUN_00024a88: sets the current stop.</summary>
    public static void SetStop(Unit u, int stop) => u.Specialty = (Job)(((stop & 0x0F) << 4) | RouteOf(u));

    public static int UnloadCount(TradeRouteStop s) => s.Data[0] & 0x0F;
    public static int LoadCount(TradeRouteStop s) => (sbyte)s.Data[0] >> 4;

    /// <summary>FUN_00028d00 / FUN_00028c64 with index i (&lt; 6).</summary>
    public static int UnloadGoods(TradeRouteStop s, int i) => Nibble(s.Data[4 + (i >> 1)], i);

    /// <summary>FUN_00028d00 / FUN_00028c64 with index j + 6.</summary>
    public static int LoadGoods(TradeRouteStop s, int j) => Nibble(s.Data[1 + (j >> 1)], j);

    private static int Nibble(byte b, int i) => (i & 1) != 0 ? b >> 4 : b & 0x0F;

    /// <summary>FUN_00037ba6: is the unit at the stop (Europe = its docks; colony = the colony's tile)?</summary>
    public bool AtStop(Unit u, short colony)
    {
        if (colony == EuropeStop) return u.X == EuropeTiles.Docks + (u.NationByte & 0x0F);
        var c = State.Colonies[colony];
        return u.X == c.X && u.Y == c.Y;
    }

    /// <summary>
    /// FUN_00037c18: runs one step of the unit's trade route. Away from the stop, a unit that is at a colony or
    /// in Europe (or when <paramref name="force"/>) is given its destination (the nearest high seas for Europe);
    /// a ship in Europe then sails for the New World, otherwise <see cref="Outcome.MoveRequired"/>. At the stop
    /// the unload goods are sold in Europe (boycotted goods stay aboard) or put in the colony warehouse; then
    /// the load goods are bought in Europe (boycotts are not checked, as in the original) or loaded from the
    /// colony, most valuable stock (sale price × amount) first, until the holds are full. Finally the next stop
    /// is selected.
    /// </summary>
    public Outcome Execute(int unitIndex, bool force = false)
    {
        var u = State.Units[unitIndex];
        if (u.Orders != UnitOrders.TradeRoute)
        {
            u.Orders = UnitOrders.None;
            return Outcome.NotOnRoute;
        }
        var route = State.TradeRoutes[RouteOf(u)];
        int stopIndex = StopOf(u);
        var stop = route.Stops[stopIndex];
        short target = stop.Colony;
        int nation = u.NationByte & 0x0F;

        if (!AtStop(u, target))
        {
            bool here = _stacks.Map.InBounds(u.X, u.Y) ? _stacks.ColonyAt(u.X, u.Y) >= 0 : AtStop(u, EuropeStop);
            if (here || force)
            {
                if (target == EuropeStop)
                {
                    _transit.FindNearestHighSeas(unitIndex, out _, out _);
                }
                else
                {
                    var c = State.Colonies[target];
                    u.DestX = c.X;
                    u.DestY = c.Y;
                }
            }
            if (AtStop(u, EuropeStop))
            {
                _transit.SailToAmerica(unitIndex);
                return Outcome.SailedToAmerica;
            }
            return Outcome.MoveRequired;
        }

        bool europe = target == EuropeStop;
        if (europe) _transit.EndMoves(unitIndex);

        int unloads = UnloadCount(stop);
        for (int i = 0; i < unloads; i++)
        {
            int g = UnloadGoods(stop, i);
            if (_market.IsBoycotted(nation, g)) continue;
            while (true)
            {
                int slot = UnitCargo.FindSlot(u, (Goods)g);
                if (slot < 0) break;
                if (europe)
                {
                    if (!_market.Sell(unitIndex, (Goods)g).Sold) break;
                }
                else
                {
                    int amount = UnitCargo.Unload(u, slot, out _);
                    var col = State.Colonies[target];
                    col.Stock[g] = (short)(col.Stock[g] + amount);
                }
            }
        }

        int loads = LoadCount(stop);
        if (europe)
        {
            for (int j = 0; j < loads; j++) _market.Buy(unitIndex, (Goods)LoadGoods(stop, j));
        }
        else
        {
            var col = State.Colonies[target];
            int holds = UnitCargo.Holds(Rules, u);
            bool more = true;
            while (u.HoldCount != holds && more)
            {
                var weight = new ushort[16];
                var index = new byte[16];
                for (int k = 0; k < 16; k++) index[k] = (byte)k;
                for (int j = 0; j < loads; j++)
                {
                    int g = LoadGoods(stop, j);
                    weight[g] = (ushort)(_market.SellPrice(nation, g) * col.Stock[g]);
                }
                SortAscending(16, weight, index);
                more = false;
                if (weight[15] != 0) more = LoadFromColony(u, col, index[15]);
            }
        }

        SetStop(u, (stopIndex + 1) % route.StopsUsed);
        for (int s = 1; s < route.StopsUsed; s++)
            if (route.Stops[s].Colony != route.Stops[0].Colony) return Outcome.Serviced;
        _transit.EndMoves(unitIndex);
        return Outcome.RouteLoop;
    }

    /// <summary>FUN_0006a00c without prompt: loads min(free space, 100, stock); false when nothing could be loaded.</summary>
    private bool LoadFromColony(Unit u, Colony c, int g)
    {
        if (c.Stock[g] < 1) return false;
        if (UnitCargo.FreeSpace(Rules, u, (Goods)g, out int amount) == 0) return false;
        if (amount > 99) amount = 100;
        if (c.Stock[g] <= amount) amount = c.Stock[g];
        UnitCargo.LoadFromColony(Rules, u, c, (Goods)g, amount);
        return true;
    }

    /// <summary>
    /// FUN_000136dc: the original's insertion-style ascending sort of <paramref name="a"/> (unsigned words)
    /// carrying the bytes of <paramref name="b"/> along. Ported literally (its tie handling decides which of two
    /// equally valuable goods is loaded first).
    /// </summary>
    public static void SortAscending(int n, ushort[] a, byte[] b)
    {
        bool changed;
        do
        {
            changed = false;
            for (int i = 0; i < n - 1 && !changed; i++)
            {
                if (a[i] <= a[i + 1]) continue;
                ushort v = a[i];
                byte bv = b[i];
                for (int k2 = i; k2 < n - 1; k2++)
                {
                    a[k2] = a[k2 + 1];
                    b[k2] = b[k2 + 1];
                }
                // The value is re-inserted one place after the first larger element; repeated passes fix that up.
                int k = 0;
                bool found = false;
                while (k < n - 1 && !found)
                {
                    k++;
                    found = v < a[k - 1];
                }
                int count = n - k - 1;
                if (count != 0 && n - k > 0)
                {
                    for (int m = k + count; m > k; m--)
                    {
                        a[m] = a[m - 1];
                        b[m] = b[m - 1];
                    }
                }
                a[k] = v;
                b[k] = bv;
                changed = true;
            }
        } while (changed);
    }
}
