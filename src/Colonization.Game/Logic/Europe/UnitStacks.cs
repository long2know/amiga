using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using UnitType = Colonization.Game.State.UnitType;

namespace Colonization.Game.Logic.Europe;

/// <summary>
/// The per-tile unit stacks of hunk27. Every unit is in a doubly linked list of the units on its tile:
/// <see cref="Unit.Link18"/> points up (towards the top, -1 at the top) and <see cref="Unit.Link1A"/> points
/// down (-1 at the bottom). Off-map tiles (Europe, voyages, staging tiles) use the same lists; only in-bounds
/// tiles maintain map flag bit 0 (<see cref="TerrainCodes.FlagUnit"/>) and the tile owner.
/// </summary>
public sealed class UnitStacks
{
    /// <summary>FUN_00024036: hard unit limit (0x7A478 &lt; 300).</summary>
    public const int MaxUnits = 300;
    /// <summary>FUN_00024036: computer players cannot create units once 0x124 (292) exist.</summary>
    public const int ComputerUnitLimit = 0x124;
    /// <summary>FUN_00024036: per-nation limit tested against 0x806A4[n] (&lt; 0xC9).</summary>
    public const int NationUnitLimit = 0xC9;

    private readonly GameState _state;
    private readonly WorldMap _map;

    public UnitStacks(GameState state, WorldMap? map = null)
    {
        _state = state;
        _map = map ?? WorldMap.FromGame(state);
    }

    public GameState State => _state;
    public WorldMap Map => _map;

    private List<Unit> Units => _state.Units;

    /// <summary>
    /// FUN_00023908: top unit of the stack at (x, y), or -1. On in-bounds tiles the map unit flag is tested first;
    /// then the lowest-index unit on the tile is found and the up links are followed to the top.
    /// </summary>
    public int Top(int x, int y)
    {
        if (_map.InBounds(x, y) && (_map.FlagsAt(x, y) & TerrainCodes.FlagUnit) == 0) return -1;
        int found = -1;
        for (int i = 0; i < Units.Count && found < 0; i++)
            if (Units[i].X == (byte)x && Units[i].Y == (byte)y) found = i;
        return found < 0 ? -1 : TopOf(found);
    }

    /// <summary>hunk27_start: follows the up links (+0x18) of a unit to the top of its stack.</summary>
    public int TopOf(int unit)
    {
        int guard = Units.Count;
        while (unit >= 0 && Units[unit].Link18 >= 0 && guard-- > 0) unit = Units[unit].Link18;
        return unit;
    }

    /// <summary>FUN_000238be: follows the down links (+0x1A) to the bottom of the stack.</summary>
    public int BottomOf(int unit)
    {
        int guard = Units.Count;
        while (unit >= 0 && Units[unit].Link1A >= 0 && guard-- > 0) unit = Units[unit].Link1A;
        return unit;
    }

    /// <summary>FUN_000238ec: the unit below in the stack, or -1.</summary>
    public int Next(int unit) => Units[unit].Link1A;

    /// <summary>Snapshot of the stack at (x, y) from top to bottom.</summary>
    public List<int> UnitsAt(int x, int y)
    {
        var list = new List<int>();
        int guard = Units.Count;
        for (int u = Top(x, y); u >= 0 && guard-- >= 0; u = Next(u)) list.Add(u);
        return list;
    }

    /// <summary>
    /// FUN_00023b9c: pushes the unit on top of the stack at (x, y). On an in-bounds tile that was empty the unit
    /// flag is set and the tile owner becomes the unit's nation (natives on their own settlement tile excepted).
    /// </summary>
    public void Push(int unit, int x, int y)
    {
        var u = Units[unit];
        int top = Top(x, y);
        u.X = (byte)x;
        u.Y = (byte)y;
        u.Link18 = -1;
        u.Link1A = (short)top;
        if (top >= 0)
        {
            Units[top].Link18 = (short)unit;
            return;
        }
        if (!_map.InBounds(x, y)) return;
        _map.SetFlags(x, y, (byte)(_map.FlagsAt(x, y) | TerrainCodes.FlagUnit));
        int nation = u.NationByte & 0x0F;
        if (nation > 3 && (_map.FlagsAt(x, y) & TerrainCodes.FlagSettlement) != 0) return;
        _map.SetOwner(x, y, nation);
    }

    /// <summary>
    /// FUN_00023b06: removes the unit from its stack, clears the tile's unit flag if it was alone on an
    /// in-bounds tile, and parks it at (0x65, 0x65).
    /// </summary>
    public void Unlink(int unit)
    {
        var u = Units[unit];
        short up = u.Link18, down = u.Link1A;
        if (up >= 0) Units[up].Link1A = down;
        if (down >= 0) Units[down].Link18 = up;
        if (down < 0 && up < 0 && _map.InBounds(u.X, u.Y))
            _map.SetFlags(u.X, u.Y, (byte)(_map.FlagsAt(u.X, u.Y) & ~TerrainCodes.FlagUnit));
        u.X = EuropeTiles.Unlinked;
        u.Y = EuropeTiles.Unlinked;
    }

    /// <summary>FUN_00023c46: unlink then push onto (x, y).</summary>
    public void Move(int unit, int x, int y)
    {
        Unlink(unit);
        Push(unit, x, y);
    }

    /// <summary>FUN_00023d10: moves every unit of the unit's stack, from the top down, onto (x, y).</summary>
    public void MoveStack(int unit, int x, int y)
    {
        int u = TopOf(unit);
        while (u >= 0)
        {
            int next = Next(u);
            Move(u, x, y);
            u = next;
        }
    }

    /// <summary>FUN_00023c9c: moves the unit to the bottom of its stack (nothing to do if it is already there).</summary>
    public void MoveToBottom(int unit)
    {
        var u = Units[unit];
        if (u.Link1A < 0) return;
        byte x = u.X, y = u.Y;
        int other = TopOf(unit);
        if (other == unit) other = Next(unit);
        Unlink(unit);
        int bottom = BottomOf(other);
        Units[bottom].Link1A = (short)unit;
        u.Link18 = (short)bottom;
        u.Link1A = -1;
        u.X = x;
        u.Y = y;
    }

    /// <summary>
    /// FUN_00024036: creates a unit of <paramref name="type"/> for <paramref name="nation"/> at (x, y) and returns
    /// its index, or -1 when a unit limit is reached ("TOOMANYUNITS" is only shown to humans).
    /// </summary>
    public int Create(GameRules rules, UnitType type, int nation, int x, int y)
    {
        bool human = nation < 4 && _state.Players[nation].Control == PlayerControl.Human;
        int count = Units.Count;
        if (!human && count >= ComputerUnitLimit) return -1;
        if (count >= MaxUnits) return -1;
        if (nation <= 3 && _state.Reports.UnitsPerNation[nation] >= NationUnitLimit) return -1;

        var u = new Unit
        {
            Type = type,
            NationByte = (byte)nation,
            Byte05 = 0,
            Byte07 = 0x58,
            Byte04 = 0,
            Orders = UnitOrders.None,
            HoldCount = 0,
            Byte16 = 0,
        };
        u.CargoAmounts[0] = 0;
        u.CargoAmounts[1] = 0;
        u.CargoAmounts[2] = 0xFF;
        if (nation > 3)
        {
            u.CargoAmounts[2] = (byte)(_state.Header.Turn >> 8);
            u.CargoAmounts[3] = (byte)_state.Header.Turn;
        }
        int colony = ColonyAt(x, y);
        u.Home = colony >= 0 ? (byte)colony : (byte)0xFF;
        if (rules.Units[(int)type].Holds == 0)
        {
            u.Specialty = type is UnitType.ContinentalCavalry or UnitType.ContinentalArmy ? Job.Soldier : Job.NotApplicable;
        }
        else
        {
            u.Specialty = 0;
            if (type == UnitType.WagonTrain) u.CargoAmounts[4] = 0;
        }
        if (type == UnitType.Pioneer) u.Tools = 100;
        u.Link18 = -1;
        u.Link1A = -1;
        u.X = Unit.PositionUnplaced;
        u.Y = Unit.PositionUnplaced;
        Units.Add(u);
        _state.Header.UnitCount = (short)Units.Count;
        Push(count, x, y);
        return count;
    }

    /// <summary>FUN_0004dbe0: index of the colony on an in-bounds tile, else -1.</summary>
    public int ColonyAt(int x, int y)
    {
        if (!_map.InBounds(x, y)) return -1;
        for (int i = 0; i < _state.Colonies.Count; i++)
            if (_state.Colonies[i].X == x && _state.Colonies[i].Y == y) return i;
        return -1;
    }

    /// <summary>
    /// FUN_000241ba: deletes a unit: decrements the nation's unit count (0x806A4), flags a native unit's home
    /// settlement, unlinks it, removes the record and renumbers every link and the active unit.
    /// </summary>
    public void Delete(int unit)
    {
        if (unit < 0) return;
        var u = Units[unit];
        int nation = u.NationByte & 0x0F;
        if (nation < 4 && _state.Reports.UnitsPerNation[nation] != 0) _state.Reports.UnitsPerNation[nation]--;
        if (nation > 3 && (sbyte)u.Home >= 0 && (sbyte)u.Home < _state.Settlements.Count)
            _state.Settlements[(sbyte)u.Home].Flags |= 1;
        Unlink(unit);
        Units.RemoveAt(unit);
        _state.Header.UnitCount = (short)Units.Count;
        foreach (var o in Units)
        {
            if (unit < o.Link18) o.Link18--;
            if (unit < o.Link1A) o.Link1A--;
        }
        if (_state.Header.ActiveUnit != 0 && unit <= _state.Header.ActiveUnit) _state.Header.ActiveUnit--;
    }

    /// <summary>FUN_000249ec: deletes every unit of the unit's stack.</summary>
    public void DeleteStack(int unit)
    {
        int u = TopOf(unit);
        while (u >= 0)
        {
            int next = Next(u);
            Delete(u);
            if (u < next) next--;
            u = next;
        }
    }
}
