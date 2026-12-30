using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Units;

/// <summary>
/// The per-tile unit stacks of hunk27. Units on a tile form a doubly linked list through +0x18 (towards the head,
/// i.e. the top of the stack / the unit drawn) and +0x1A (towards the bottom). Map flag 1 marks tiles with units and
/// the owner nibble records the stack's nation.
/// </summary>
public sealed class UnitStacks
{
    /// <summary>Off-map parking positions used while regrouping stacks (FUN_00024e3e, FUN_00024be0, FUN_00023e10).</summary>
    public const byte ParkMove = 0x66, ParkSort = 0x67, ParkShip = 0x68, Removed = 0x65;

    private readonly UnitContext _c;

    public UnitStacks(UnitContext context) => _c = context;

    private Unit U(int i) => _c.Units[i];

    /// <summary>hunk27_start: head (top) of the stack containing <paramref name="unit"/> (follows +0x18).</summary>
    public int Head(int unit)
    {
        if (unit < 0) return unit;
        while (U(unit).Link18 >= 0) unit = U(unit).Link18;
        return unit;
    }

    /// <summary>FUN_000238be: bottom of the stack containing <paramref name="unit"/> (follows +0x1A).</summary>
    public int Bottom(int unit)
    {
        if (unit < 0) return unit;
        while (U(unit).Link1A >= 0) unit = U(unit).Link1A;
        return unit;
    }

    /// <summary>FUN_0002468e(unit, mask): ORs <paramref name="mask"/> into +3 of the unit and every unit below it.</summary>
    public void OrNationByte(int unit, int mask)
    {
        for (int u = unit; u >= 0; u = Next(u)) U(u).NationByte |= (byte)mask;
    }

    /// <summary>FUN_000238ec: next unit down the stack.</summary>
    public int Next(int unit) => unit < 0 ? unit : U(unit).Link1A;

    /// <summary>The stack containing <paramref name="unit"/> from the head down.</summary>
    public IEnumerable<int> Stack(int unit)
    {
        for (int u = Head(unit); u >= 0; u = Next(u)) yield return u;
    }

    /// <summary>
    /// FUN_00023908: head of the stack on (x, y), -1 if none. On-map tiles without unit flag are skipped quickly;
    /// otherwise the first unit (by index) at the position is found and walked to its head. (The original's
    /// "UNITFLAG" consistency report for a flagged tile without units is debug output only.)
    /// </summary>
    public int At(int x, int y)
    {
        if (_c.Map.InBounds(x, y) && TileOwners.UnitOwner(_c.Map, x, y) < 0) return -1;
        int found = -1;
        for (int i = 0; found < 0 && i < _c.UnitCount; i++)
            if (U(i).X == (byte)x && U(i).Y == (byte)y) found = i;
        return Head(found);
    }

    /// <summary>All units on (x, y), head first.</summary>
    public IEnumerable<int> UnitsAt(int x, int y)
    {
        for (int u = At(x, y); u >= 0; u = Next(u)) yield return u;
    }

    /// <summary>FUN_00023a9e: number of units in the stack.</summary>
    public int Count(int unit) => Stack(unit).Count();

    /// <summary>FUN_00023ac4: number of units of <paramref name="type"/> in the stack.</summary>
    public int CountOfType(int unit, State.UnitType type) => Stack(unit).Count(u => U(u).Type == type);

    /// <summary>
    /// FUN_00023b06: unlinks the unit from its stack. When it was alone on an in-bounds tile the unit flag is cleared
    /// (the owner nibble is left as is). The unit is parked at (0x65, 0x65).
    /// </summary>
    public void Remove(int unit)
    {
        var u = U(unit);
        short prev = u.Link18, next = u.Link1A;
        if (prev >= 0) U(prev).Link1A = next;
        if (next >= 0) U(next).Link18 = prev;
        if (next < 0 && prev < 0 && _c.Map.InBounds(u.X, u.Y))
            _c.Map.SetFlags(u.X, u.Y, (byte)(_c.Map.FlagsAt(u.X, u.Y) & ~TerrainCodes.FlagUnit));
        u.X = Removed;
        u.Y = Removed;
    }

    /// <summary>
    /// FUN_00023b9c: puts the unit on top of the stack at (x, y). The first unit on an in-bounds tile sets flag 1 and
    /// the tile owner, except that a native unit on a rumour tile leaves the owner alone.
    /// </summary>
    public void Place(int unit, int x, int y)
    {
        int head = At(x, y);
        var u = U(unit);
        u.X = (byte)x;
        u.Y = (byte)y;
        u.Link18 = -1;
        u.Link1A = (short)head;
        if (head >= 0)
        {
            U(head).Link18 = (short)unit;
            return;
        }
        if (!_c.Map.InBounds(x, y)) return;
        _c.Map.SetFlags(x, y, (byte)(_c.Map.FlagsAt(x, y) | TerrainCodes.FlagUnit));
        if ((int)u.Owner > 3 && _c.Map.HasRumour(x, y)) return;
        _c.Map.SetOwner(x, y, (int)u.Owner);
    }

    /// <summary>FUN_00023c46: <see cref="Remove"/> then <see cref="Place"/>.</summary>
    public void Move(int unit, int x, int y)
    {
        Remove(unit);
        Place(unit, x, y);
    }

    /// <summary>FUN_00023c68: re-places the unit at its own position (on top of its stack).</summary>
    public void BringToTop(int unit) => Move(unit, U(unit).X, U(unit).Y);

    /// <summary>FUN_00023c9c: moves the unit to the bottom of its stack.</summary>
    public void SendToBottom(int unit)
    {
        var u = U(unit);
        if (u.Link1A < 0) return;
        byte x = u.X, y = u.Y;
        int head = Head(unit);
        int start = head == unit ? Next(head) : head;
        Remove(unit);
        int bottom = Bottom(start);
        U(bottom).Link1A = (short)unit;
        u.Link18 = (short)bottom;
        u.Link1A = -1;
        u.X = x;
        u.Y = y;
    }

    /// <summary>FUN_00023d10: moves every unit of the stack containing <paramref name="unit"/> to (x, y), one by
    /// one from the head, so the order is reversed on arrival.</summary>
    public void MoveStack(int unit, int x, int y)
    {
        int u = Head(unit);
        while (u >= 0)
        {
            int next = Next(u);
            Move(u, x, y);
            u = next;
        }
    }

    /// <summary>
    /// FUN_00023e10: order of display. Moves carriers (Holds != 0), then treasures, then units by boarding size
    /// 6 down to 1 to a parking stack and back so that the final order from the top is carriers, treasure, sizes
    /// 6..1 and then everything else. With <paramref name="militaryFirst"/>, scouts, dragoons and continental cavalry
    /// count as size 2 and artillery as size 3.
    /// </summary>
    public void Sort(int unit, bool militaryFirst = false)
    {
        if (unit < 0) return;
        byte x = U(unit).X, y = U(unit).Y;
        int moved = -1;
        int u = Head(unit);
        while (u >= 0)
        {
            int next = Next(u);
            if (_c.TypeOf(U(u)).Holds != 0)
            {
                Move(u, ParkSort, ParkSort);
                moved = u;
            }
            u = next;
        }
        u = At(x, y);
        while (u >= 0)
        {
            int next = Next(u);
            if (U(u).Type == State.UnitType.Treasure)
            {
                moved = u;
                Move(u, ParkSort, ParkSort);
            }
            u = next;
        }
        for (int size = 6; size >= 1; size--)
        {
            u = At(x, y);
            while (u >= 0)
            {
                int next = Next(u);
                var t = U(u).Type;
                int s = (byte)_c.UnitTypes[(int)t].Size;
                if (militaryFirst)
                {
                    if (t is State.UnitType.Scout or State.UnitType.Dragoon or State.UnitType.ContinentalCavalry) s = 2;
                    if (t == State.UnitType.Artillery) s = 3;
                }
                if (s == size)
                {
                    Move(u, ParkSort, ParkSort);
                    moved = u;
                }
                u = next;
            }
        }
        if (moved < 0) return;
        u = Head(moved);
        while (u >= 0)
        {
            int next = Next(u);
            Move(u, x, y);
            u = next;
        }
    }

    /// <summary>FUN_00023fca: movement allowance in thirds; ships of a nation with Magellan (father 5) get +3.</summary>
    public int MovesThirds(int unit)
    {
        var u = U(unit);
        int m = (byte)_c.TypeOf(u).MovesThirds;
        if (_c.HasFather((int)u.Owner, (int)FoundingFather.FerdinandMagellan) && UnitContext.IsShip(u.Type)) m += 3;
        return (byte)m;
    }

    /// <summary>FUN_000250e4: uses up all of the unit's moves (+5 = allowance).</summary>
    public void EndMoves(int unit) => U(unit).Byte05 = (byte)MovesThirds(unit);

    /// <summary>Moves left in thirds (allowance - +5).</summary>
    public int MovesLeft(int unit) => MovesThirds(unit) - U(unit).Byte05;

    /// <summary>FUN_0002431e: clears the "seen by" bits (high nibble of +3).</summary>
    public void ClearSeen(int unit) => U(unit).NationByte &= 0x0F;

    /// <summary>FUN_0002433e: <see cref="ClearSeen"/> for the whole stack.</summary>
    public void ClearSeenStack(int unit)
    {
        foreach (int u in Stack(unit).ToList()) ClearSeen(u);
    }

    /// <summary>FUN_00024364: marks the unit as seen by European nation <paramref name="nation"/> (bit 0x10 &lt;&lt; n of +3).</summary>
    public void MarkSeen(int unit, int nation) => U(unit).NationByte |= (byte)(0x10 << (nation & 0x3F));

    /// <summary>FUN_0002438e: <see cref="MarkSeen"/> for the whole stack.</summary>
    public void MarkSeenStack(int unit, int nation)
    {
        foreach (int u in Stack(unit).ToList()) MarkSeen(u, nation);
    }

    /// <summary>FUN_00024e06: sets +8 (orders) of every unit in the stack.</summary>
    public void SetStackOrders(int unit, UnitOrders orders)
    {
        foreach (int u in Stack(unit).ToList()) U(u).Orders = orders;
    }

    /// <summary>
    /// hunk61_start(ship, size, last): free space check for boarding <paramref name="ship"/>'s tile. Each ship in the
    /// stack offers Holds - HoldCount; every other boardable land unit (size &lt; 99) is fitted into the first ship
    /// with room (first fit). Returns 0 if the units already present do not fit; otherwise the free holds of the first
    /// ship (or, with <paramref name="lastOnly"/>, the last ship) that can take <paramref name="size"/> more, else 0.
    /// With <paramref name="lastOnly"/> the ship stack is first moved to the bottom (FUN_00023c9c).
    /// </summary>
    public int FreeHolds(int ship, int size, bool lastOnly)
    {
        if (lastOnly) SendToBottom(ship);
        var room = new List<int>();
        for (int u = Head(ship); u >= 0; u = Next(u))
        {
            var t = U(u).Type;
            if (UnitContext.IsShip(t)) room.Add((byte)_c.UnitTypes[(int)t].Holds - U(u).HoldCount);
        }
        for (int u = Head(ship); u >= 0; u = Next(u))
        {
            var t = U(u).Type;
            if (UnitContext.IsShip(t)) continue;
            int s = (byte)_c.UnitTypes[(int)t].Size;
            if (s >= 99) continue;
            bool unplaced = true;
            for (int i = 0; unplaced && i < room.Count; i++)
                if (s <= (byte)room[i])
                {
                    room[i] = (byte)(room[i] - s);
                    unplaced = false;
                }
            if (unplaced) return 0;
        }
        if (room.Count == 0) return 0;
        if (lastOnly) return (byte)size <= (byte)room[^1] ? (byte)room[^1] : 0;
        foreach (int r in room)
            if ((byte)size <= (byte)r) return (byte)r;
        return 0;
    }

    /// <summary>
    /// FUN_00024be0: gathers a ship and what it carries into a parking stack (0x66, 0x66) so the caller can move the
    /// lot with <see cref="MoveStack"/>. Cargo = units on the ship's tile that are sentried (+8 == 1), or standing on
    /// water, that fit into the ship's free holds (Holds - HoldCount); loaded units get orders sentry. A ship with
    /// trade-route orders (2) outside Europe and outside a settlement loads nothing unless the stack, once sorted
    /// (FUN_00024b30), still has a ship to carry them.
    /// </summary>
    public void GatherShip(int ship)
    {
        if (_gathering)
        {
            GatherLoad(ship, true);
            return;
        }
        _gathering = true;
        try
        {
            bool load = true;
            Sort(ship);
            var s = U(ship);
            if (s.Orders == UnitOrders.TradeRoute)
            {
                load = false;
                if ((byte)((int)s.Owner + 0x78) != s.X && TileOwners.SettlementOwner(_c.Map, s.X, s.Y) < 0)
                {
                    byte x = s.X, y = s.Y;
                    Move(ship, ParkShip, ParkShip);
                    int other = SortAndLoadShips(At(x, y));
                    Move(ship, x, y);
                    if (other >= 0) load = true;
                }
            }
            GatherLoad(ship, load);
        }
        finally
        {
            _gathering = false;
        }
    }

    // DAT_00077178: re-entrancy guard of FUN_00024be0.
    private bool _gathering;

    private void GatherLoad(int ship, bool load)
    {
        int free = load ? (byte)_c.TypeOf(U(ship)).Holds - U(ship).HoldCount : 0;
        int u = Head(ship);
        if (u == ship) u = Next(u);
        Move(ship, ParkMove, ParkMove);
        while (u >= 0)
        {
            int next = Next(u);
            var c = U(u);
            bool take = c.Orders == UnitOrders.Sentry;
            if (!take && (sbyte)c.X < 0)
                take = c.X != (byte)((int)c.Owner + 0x78);
            else if (!take && _c.Map.IsWater(c.X, c.Y))
                take = true;
            int size = (byte)_c.TypeOf(c).Size;
            if (size <= free && take)
            {
                free -= size;
                c.Orders = UnitOrders.Sentry;
                Move(u, ParkMove, ParkMove);
            }
            u = next;
        }
    }

    /// <summary>
    /// FUN_00024b30: sorts the stack, then repeatedly gathers the ships found on the stack's tile (each gather takes
    /// the ship off the tile) and finally returns the head left on the tile; the gathered parking stack is moved back.
    /// </summary>
    private int SortAndLoadShips(int unit)
    {
        if (unit < 0) return -1;
        Sort(unit);
        int head = Head(unit);
        byte x = U(head).X, y = U(head).Y;
        bool found;
        do
        {
            found = false;
            for (int u = At(x, y); !found && u >= 0; u = Next(u))
                if (UnitContext.IsShip(U(u).Type))
                {
                    GatherShip(u);
                    found = true;
                }
        } while (found);
        int left = At(x, y);
        MoveStack(At(ParkMove, ParkMove), x, y);
        return left;
    }

    /// <summary>FUN_00023fb4: <see cref="Sort"/> the stack, then return its head.</summary>
    public int SortedHead(int unit)
    {
        if (unit < 0) return unit;
        Sort(unit);
        return Head(unit);
    }

    /// <summary>FUN_00024db8: true if the stack holding <paramref name="unit"/> contains a ship (types 13..18).</summary>
    public bool StackHasShip(int unit)
    {
        if (unit < 0) return false;
        return Stack(unit).Any(u => UnitContext.IsShip(U(u).Type));
    }

    /// <summary>
    /// FUN_00024e84: a unit the current player (0x7A470) can still move: valid index, on the map, owned by the
    /// current player, not sentried or fortified, flag +4 bit 7 clear (or artillery, type 11) and moves left.
    /// </summary>
    public bool CanActivate(int unit)
    {
        if (unit < 0 || unit >= _c.UnitCount) return false;
        var u = U(unit);
        if (!_c.Map.InBounds(u.X, u.Y)) return false;
        if ((int)u.Owner != _c.State.Header.CurrentPlayer) return false;
        if (u.Orders is UnitOrders.Sentry or UnitOrders.Fortified) return false;
        if ((u.Byte04 & 0x80) != 0 && u.Type != State.UnitType.Artillery) return false;
        return u.Byte05 < MovesThirds(unit);
    }

    /// <summary>
    /// FUN_00024e3e: lifts a unit off the map for a tentative move: land units alone to (0x66, 0x66), ships together
    /// with their cargo (<see cref="GatherShip"/>). Put back with <see cref="MoveStack"/>.
    /// </summary>
    public void Lift(int unit)
    {
        if (unit < 0) return;
        if (!UnitContext.IsShip(U(unit).Type)) Move(unit, ParkMove, ParkMove);
        else GatherShip(unit);
    }
}
