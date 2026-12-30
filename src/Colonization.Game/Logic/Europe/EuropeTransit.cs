using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using FoundingFather = Colonization.Game.State.FoundingFather;
using UnitType = Colonization.Game.State.UnitType;

namespace Colonization.Game.Logic.Europe;

/// <summary>
/// Ships sailing between the New World and Europe (hunk63) together with the boarding selection
/// (FUN_00024be0) and stack reorder (FUN_00023e10) of hunk27 used when a ship leaves with its passengers.
/// </summary>
public sealed class EuropeTransit
{
    /// <summary>hunk63_start: Random(1, 100) at or above this may double the voyage.</summary>
    public const int SlowVoyageRoll = 90;
    /// <summary>hunk63_start: the slow voyage needs report counter 0x806C0[nation] of at least 3.</summary>
    public const int SlowVoyageMinCounter = 3;
    /// <summary>FUN_000710fa..: treasure is cashed at the docks with the tax rate capped at 50%.</summary>
    public const int TreasureTaxCap = 50;
    /// <summary>FUN_00024be0/FUN_000387ea: Byte07 value written for a ship heading to the high seas.</summary>
    public const byte HighSeasOrderTag = 0x45;

    private readonly GameState _state;
    private readonly GameRules _rules;
    private readonly UnitStacks _stacks;
    private readonly GameRandom _random;
    private bool _boarding;

    public EuropeTransit(GameState state, GameRules rules, UnitStacks stacks, GameRandom random)
    {
        _state = state;
        _rules = rules;
        _stacks = stacks;
        _random = random;
    }

    private WorldMap Map => _stacks.Map;
    private List<Unit> Units => _state.Units;
    private static int NationOf(Unit u) => u.NationByte & 0x0F;

    /// <summary>
    /// hunk63_start: voyage length in turns for each half of the crossing: 1, or 2 when Random(1, 100) ≥ 90, the
    /// nation's counter 0x806C0 is at least 3 and it lacks Magellan. Ships leaving from columns 1-2 (the Pacific
    /// edge) draw one more number and test Magellan without effect, as the original.
    /// </summary>
    public int SailTime(int unit, int fromX)
    {
        var u = Units[unit];
        int n = NationOf(u);
        bool magellan = n < 4 && _state.Nations[n].HasFather(FoundingFather.FerdinandMagellan);
        int r = _random.Next(1, 100);
        int time = 1;
        if (r >= SlowVoyageRoll && n < 4 && _state.Reports.PerNation806AC[5][n] >= SlowVoyageMinCounter && !magellan) time = 2;
        if (fromX < 3) _random.Next(0, 1);
        return time;
    }

    /// <summary>
    /// FUN_00023e10: restacks the unit's tile so ships (holds &gt; 0) come first, then treasure, then the other units
    /// by decreasing @UNIT size (with <paramref name="weighted"/>: dragoons, scouts and continental cavalry
    /// count 2, artillery 3). Units in none of these groups stay at the bottom.
    /// </summary>
    public void Reorder(int unit, bool weighted = false)
    {
        var u = Units[unit];
        int x = u.X, y = u.Y;
        bool moved = false;
        foreach (int i in _stacks.UnitsAt(x, y))
        {
            if (_rules.Units[(int)Units[i].Type].Holds != 0)
            {
                _stacks.Move(i, EuropeTiles.Reorder, EuropeTiles.Reorder);
                moved = true;
            }
        }
        foreach (int i in _stacks.UnitsAt(x, y))
        {
            if (Units[i].Type == UnitType.Treasure)
            {
                _stacks.Move(i, EuropeTiles.Reorder, EuropeTiles.Reorder);
                moved = true;
            }
        }
        for (int size = 6; size >= 1; size--)
        {
            foreach (int i in _stacks.UnitsAt(x, y))
            {
                var t = Units[i].Type;
                int s = _rules.Units[(int)t].Size;
                if (weighted)
                {
                    if (t is UnitType.Dragoon or UnitType.Scout or UnitType.ContinentalCavalry) s = 2;
                    else if (t == UnitType.Artillery) s = 3;
                }
                if (s == size)
                {
                    _stacks.Move(i, EuropeTiles.Reorder, EuropeTiles.Reorder);
                    moved = true;
                }
            }
        }
        if (!moved) return;
        int top = _stacks.Top(EuropeTiles.Reorder, EuropeTiles.Reorder);
        if (top >= 0) _stacks.MoveStack(top, x, y);
    }

    /// <summary>
    /// FUN_00024be0: moves the ship and the units that sail with it to the boarding tile (0x66). Passengers
    /// are sentried units, units waiting in a Europe area other than the docks, or units already at sea, as
    /// long as their size fits in the free holds. A trade-route ship away from a colony and from Europe takes
    /// no passengers. Returns the ship's index (unchanged).
    /// </summary>
    public int Board(int ship)
    {
        if (_boarding) return ship;
        _boarding = true;
        try
        {
            Reorder(ship);
            var s = Units[ship];
            int x = s.X, y = s.Y;
            int n = NationOf(s);
            int capacity;
            if (s.Orders == UnitOrders.TradeRoute && x != EuropeTiles.Docks + n && _stacks.ColonyAt(x, y) < 0)
                capacity = 0;
            else
                capacity = _rules.Units[(int)s.Type].Holds - s.HoldCount;
            _stacks.Move(ship, EuropeTiles.Boarding, EuropeTiles.Boarding);
            foreach (int i in _stacks.UnitsAt(x, y))
            {
                var u = Units[i];
                bool candidate = u.Orders == UnitOrders.Sentry
                    || (u.X >= 0x80 && u.X != EuropeTiles.Docks + NationOf(u))
                    || (Map.InBounds(u.X, u.Y) && TerrainCodes.IsWaterType(Map.Raw(u.X, u.Y) & TerrainCodes.TypeMask));
                int size = _rules.Units[(int)u.Type].Size;
                if (candidate && size <= capacity)
                {
                    capacity -= size;
                    u.Orders = UnitOrders.Sentry;
                    _stacks.Move(i, EuropeTiles.Boarding, EuropeTiles.Boarding);
                }
            }
            return ship;
        }
        finally
        {
            _boarding = false;
        }
    }

    /// <summary>
    /// FUN_00038470: a ship on the high seas sails for Europe with its passengers. The entry point (+0x32/+0x33)
    /// and every unit's destination remember where it left; the ship keeps a trade-route order, passengers are
    /// sentried; all get the voyage time and land on 0x70 + nation. Returns the voyage length.
    /// </summary>
    public int SailToEurope(int ship)
    {
        var s = Units[ship];
        int n = NationOf(s);
        byte fromX = s.X, fromY = s.Y;
        if (n < 4)
        {
            _state.Nations[n].EntryX = fromX;
            _state.Nations[n].EntryY = fromY;
        }
        if (_rules.Units[(int)s.Type].Holds != 0) Board(ship);
        else _stacks.Move(ship, EuropeTiles.Boarding, EuropeTiles.Boarding);
        int time = SailTime(ship, fromX);
        foreach (int i in _stacks.UnitsAt(EuropeTiles.Boarding, EuropeTiles.Boarding))
        {
            var u = Units[i];
            if (i == ship)
            {
                if (u.Orders != UnitOrders.TradeRoute) u.Orders = UnitOrders.None;
            }
            else u.Orders = UnitOrders.Sentry;
            u.DestX = fromX;
            u.DestY = fromY;
            u.Byte16 = (byte)time;
            u.NationByte &= 0x0F;
        }
        _stacks.MoveStack(ship, EuropeTiles.ToEurope + n, EuropeTiles.ToEurope + n);
        return time;
    }

    /// <summary>
    /// FUN_0003873c: a ship at the docks sails for the New World with its passengers (to 0x7C + nation). It
    /// will be placed near its destination (+0x09/+0x0A). Returns the voyage length.
    /// </summary>
    public int SailToAmerica(int ship)
    {
        var s = Units[ship];
        int n = NationOf(s);
        Board(ship);
        int time = SailTime(ship, s.DestX);
        foreach (int i in _stacks.UnitsAt(EuropeTiles.Boarding, EuropeTiles.Boarding)) Units[i].Byte16 = (byte)time;
        _stacks.MoveStack(ship, EuropeTiles.ToAmerica + n, EuropeTiles.ToAmerica + n);
        return time;
    }

    /// <summary>
    /// FUN_00038576: the nearest sea-lane tile (ring by ring, first match) not owned by another nation's units.
    /// On success the unit gets a go-to order (trade-route order kept) towards it: order 3 for a human nation,
    /// the AI go-to order 11 otherwise (0x386F4..0x38718: the "moveq #3" is skipped into the "moveq #$b" hidden in
    /// the following cmpi.w #$700B). Returns false if none.
    /// </summary>
    public bool FindNearestHighSeas(int unit, out int destX, out int destY)
    {
        var u = Units[unit];
        int cx = u.X, cy = u.Y, n = NationOf(u);
        bool found = false;
        destX = destY = -1;
        for (int r = 1; !found && r < Map.Width; r++)
        {
            for (int x = cx - r; !found && x < cx + r; x++)
                for (int y = cy - r; !found && y <= cy + r; y += 2 * r)
                    if (HighSeasAt(x, y, n)) { found = true; destX = x; destY = y; }
            for (int y = cy - r; !found && y <= cy + r; y++)
                if (HighSeasAt(cx + r, y, n)) { found = true; destX = cx + r; destY = y; }
            for (int y = cy - r; !found && y <= cy + r; y++)
                if (HighSeasAt(cx - r, y, n)) { found = true; destX = cx - r; destY = y; }
        }
        if (!found) return false;
        if (u.Orders != UnitOrders.TradeRoute)
            u.Orders = n < 4 && _state.Players[n].Control == PlayerControl.Human ? UnitOrders.GoTo : (UnitOrders)11;
        u.DestX = (byte)destX;
        u.DestY = (byte)destY;
        u.Byte07 = HighSeasOrderTag;
        return true;
    }

    private bool HighSeasAt(int x, int y, int nation)
    {
        if (Map.EffectiveType(x, y) != TerrainCodes.SeaLane) return false;
        int owner = UnitOwnerAt(x, y);
        return owner < 0 || owner == nation;
    }

    /// <summary>FUN_00021106: nation of the units on an in-bounds tile, -1 if none.</summary>
    public int UnitOwnerAt(int x, int y)
    {
        if (!Map.InBounds(x, y) || (Map.FlagsAt(x, y) & TerrainCodes.FlagUnit) == 0) return -1;
        return Map.Owner(x, y);
    }

    /// <summary>FUN_000387ea: counts down the voyage of the units on (dst - 4 + n); arrivals move on to dst + n (at the bottom).</summary>
    private void Countdown(int nation, int dst)
    {
        int from = dst - 4 + nation;
        foreach (int i in _stacks.UnitsAt(from, from))
        {
            var u = Units[i];
            if (u.Byte16 > 0) u.Byte16--;
            if (u.Byte16 == 0)
            {
                _stacks.Move(i, dst + nation, dst + nation);
                _stacks.MoveToBottom(i);
            }
        }
    }

    /// <summary>Result of <see cref="ProcessTurn"/>.</summary>
    public readonly record struct TransitTurnResult(int TreasureGold, int TreasureTax, int ShipsPlaced, int ShipsLost);

    /// <summary>
    /// FUN_00038b1c: one turn of the high seas for a nation: inbound voyages advance, then outbound ones; treasure
    /// that reached the docks is cashed (amount = specialty × 100, tax at the rate capped at 50%); finally each
    /// ship that reached the New World is placed with its passengers on a free sea-lane tile nearest its
    /// destination (the stack is lost when there is none).
    /// </summary>
    public TransitTurnResult ProcessTurn(int nation)
    {
        Countdown(nation, EuropeTiles.Arrived);
        Countdown(nation, EuropeTiles.ToAmericaHalf);
        Countdown(nation, EuropeTiles.Docks);
        Countdown(nation, EuropeTiles.ToEuropeHalf);

        int gold = 0, taxTotal = 0, placed = 0, lost = 0;
        var n = _state.Nations[nation];
        int dock = EuropeTiles.Docks + nation;
        for (int i = Units.Count - 1; i >= 0; i--)
        {
            var u = Units[i];
            if (u.X != dock || u.Y != dock || u.Type != UnitType.Treasure) continue;
            int gross = (byte)u.Specialty * 100;
            int rate = Math.Min((int)(sbyte)n.TaxRate, TreasureTaxCap);
            int tax = gross * rate / 100;
            int net = (ushort)(gross - tax);
            n.Gold += net;
            n.Long26 += net;
            n.Long22 += tax;
            gold += net;
            taxTotal += tax;
            _stacks.Delete(i);
        }

        int arrived = EuropeTiles.Arrived + nation;
        while (true)
        {
            int ship = -1;
            foreach (int i in _stacks.UnitsAt(arrived, arrived))
                if (EuropeTiles.IsShip(Units[i].Type)) { ship = i; break; }
            if (ship < 0) break;
            Board(ship);
            if (Place(ship)) placed++;
            else lost++;
        }
        return new TransitTurnResult(gold, taxTotal, placed, lost);
    }

    /// <summary>
    /// FUN_000388ca: places the boarding stack of a ship arriving from Europe on the sea-lane tile closest to its
    /// destination (ring search; within a ring the last match of the scan wins). Returns false (and deletes the
    /// stack) when no tile is free.
    /// </summary>
    public bool Place(int ship)
    {
        var s = Units[ship];
        int cx = s.DestX, cy = s.DestY, n = NationOf(s);
        bool found = false;
        int fx = cx, fy = cy;
        int limit = Math.Max(Map.Width, Map.Height);
        for (int r = 0; r < limit; r++)
        {
            for (int x = cx - r; !found && x <= cx + r; x++)
                for (int d = -1; d < 2; d += 2)
                    if (PlaceableAt(x, cy + d * r, n)) { found = true; fx = x; fy = cy + d * r; }
            for (int y = cy - r; !found && y <= cy + r; y++)
                for (int d = -1; d < 2; d += 2)
                    if (PlaceableAt(cx + d * r, y, n)) { found = true; fx = cx + d * r; fy = y; }
            if (found) break;
        }
        int top = _stacks.Top(EuropeTiles.Boarding, EuropeTiles.Boarding);
        if (!found)
        {
            if (top >= 0) _stacks.DeleteStack(top);
            return false;
        }
        foreach (int i in _stacks.UnitsAt(EuropeTiles.Boarding, EuropeTiles.Boarding)) Units[i].NationByte &= 0x0F;
        if (top >= 0) _stacks.MoveStack(top, fx, fy);
        return true;
    }

    /// <summary>FUN_00038860: in-bounds sea lane without foreign units.</summary>
    private bool PlaceableAt(int x, int y, int nation) => Map.InBounds(x, y) && HighSeasAt(x, y, nation);

    /// <summary>FUN_000250e4: ends the unit's turn (moves left = full allowance; Magellan adds 3 thirds to ships).</summary>
    public void EndMoves(int unit)
    {
        var u = Units[unit];
        int moves = _rules.Units[(int)u.Type].MovesThirds;
        int n = NationOf(u);
        if (EuropeTiles.IsShip(u.Type) && n < 4 && _state.Nations[n].HasFather(FoundingFather.FerdinandMagellan)) moves += 3;
        u.Byte05 = (byte)moves;
    }
}
