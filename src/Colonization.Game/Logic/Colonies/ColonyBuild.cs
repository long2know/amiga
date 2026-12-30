using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Colonies;

/// <summary>What a colony's production code (+0x94) refers to.</summary>
public enum BuildKind
{
    Nothing = 0,
    Building = 1,
    Unit = 2,
}

/// <summary>
/// The colony build queue (hunk84/93): production code 0..41 = building, 42..48 = unit type 11..17
/// (artillery, wagon train, ships), anything else nothing.
/// </summary>
public sealed class ColonyBuild
{
    /// <summary>First production code that denotes a unit.</summary>
    public const int FirstUnitCode = 42;

    private readonly ColonyContext _c;

    public ColonyBuild(ColonyContext context) => _c = context;

    /// <summary>FUN_00050536: splits a (signed) production code into kind and building/unit type.</summary>
    public static BuildKind Decode(int code, out int item)
    {
        item = -1;
        if (code < 0) return BuildKind.Nothing;
        if (code < FirstUnitCode)
        {
            item = code;
            return BuildKind.Building;
        }
        if (code - FirstUnitCode < 7)
        {
            item = code - FirstUnitCode + 11;
            return BuildKind.Unit;
        }
        return BuildKind.Nothing;
    }

    public static int CodeOf(Building b) => (int)b;
    public static int CodeOf(UnitType u) => (int)u - 11 + FirstUnitCode;

    /// <summary>FUN_000505de: hammers and tools needed for a production code.</summary>
    public (int Hammers, int Tools) Cost(int code)
    {
        switch (Decode(code, out int item))
        {
            case BuildKind.Building:
                var b = _c.Rules.Buildings[item];
                return (b.Hammers, b.ToolsTens * 10);
            case BuildKind.Unit:
                var u = _c.Rules.Units[item];
                return (u.HammerCost, u.ToolsCost);
            default:
                return (0, 0);
        }
    }

    /// <summary>
    /// FUN_00050892: whether the colony may select production code <paramref name="code"/>. The current selection
    /// always stays selectable while it names a building not yet owned.
    /// </summary>
    public bool CanBuild(Colony c, int code)
    {
        bool ok = true;
        var kind = Decode(code, out int item);
        int owner = (int)c.Owner;
        if (kind == BuildKind.Building)
        {
            var b = _c.Rules.Buildings[item];
            if (c.Population < b.MinPopulation) ok = false;
            if (b.Previous >= 0 && !ColonyContext.Has(c, b.Previous)) ok = false;
            if (ColonyContext.Has(c, item)) ok = false;
            switch ((Building)item)
            {
                case Building.Docks:
                {
                    bool water = false;
                    int n = ColonyTables.RadiusTiles[_c.RadiusClass(c)];
                    for (int i = 0; i < n && !water; i++)
                    {
                        int x = c.X + Directions.Dx20(i), y = c.Y + Directions.Dy20(i);
                        if (!_c.Map.InBounds(x, y)) continue;
                        int t = _c.Map.Raw(x, y) & TerrainCodes.TypeMask;
                        if (t is 0x19 or 0x1A) water = true;
                    }
                    if (!water) ok = false;
                    break;
                }
                case Building.Drydock:
                    if ((c.Flags & 0x40) == 0) ok = false;
                    break;
                case Building.CustomHouse:
                    if (!_c.HasFather(c, FoundingFather.PeterStuyvesant)) ok = false;
                    break;
                case Building.TownHall2:
                case Building.TownHall3:
                case Building.Capitol:
                    ok = false;
                    break;
                case Building.WarehouseExpansion:
                    if (ColonyContext.Capacity(c) >= 300) ok = false;
                    break;
                case Building.TextileMill:
                case Building.CigarFactory:
                case Building.RumFactory:
                case Building.FurFactory:
                case Building.Arsenal:
                case Building.IronWorks:
                    if (!_c.HasFather(c, FoundingFather.AdamSmith)) ok = false;
                    break;
            }
        }
        else if (kind == BuildKind.Unit)
        {
            if (item >= 13 && item <= 18) ok = ColonyContext.Has(c, (int)Building.Shipyard);
            else if (item == 12) ok = true;
            else if (item == 11) ok = ColonyContext.Has(c, (int)Building.Armory);
            else ok = ColonyContext.Has(c, (int)Building.LumberMill);
            if (item == 12 && WagonLimitReached(owner)) ok = false;
        }
        if (code == c.Production && kind == BuildKind.Building && !ColonyContext.Has(c, item)) ok = true;
        return ok;
    }

    /// <summary>A nation may own one wagon train per colony (0x806D8[owner*0x13 + 12] vs 0x806A8[owner]).</summary>
    public bool WagonLimitReached(int owner)
    {
        if (owner < 0 || owner >= GameState.PlayerCount) return false;
        var r = _c.State.Reports;
        return r.Data806D8[owner * 0x13 + 12] >= r.ColoniesPerNation[owner];
    }

    /// <summary>All production codes the colony may select (buildings 0..41, then units).</summary>
    public IEnumerable<int> Options(Colony c)
    {
        for (int code = 0; code < FirstUnitCode + 7; code++)
            if (CanBuild(c, code)) yield return code;
    }

    /// <summary>
    /// FUN_0005f1b8: finishes the current production. Warehouses and capitols raise their level byte (+0x95/+0x96);
    /// units are created on the colony tile and counted in 0x806D8. Hammers are reset unless nothing happened.
    /// </summary>
    public void Complete(int colonyIndex)
    {
        var c = _c.Colony(colonyIndex);
        int code = (sbyte)c.Production;
        var kind = Decode(code, out int item);
        if (kind == BuildKind.Nothing) return;
        int owner = (int)c.Owner;
        if (kind == BuildKind.Building)
        {
            if (ColonyContext.Has(c, item)) return;
            switch ((Building)item)
            {
                case Building.WarehouseExpansion when c.Bytes95[0] >= 2:
                    _c.Raise(ColonyEventKind.WarehouseAtMaximum, colonyIndex, value: code);
                    return;
                case Building.Warehouse:
                    c.Bytes95[0]++;
                    c.SetBuilding(Building.Warehouse, true);
                    c.Flags |= 0x80;
                    break;
                case Building.WarehouseExpansion:
                    c.Bytes95[0]++;
                    c.Flags |= 0x80;
                    break;
                case Building.Capitol:
                    c.Bytes95[1]++;
                    c.SetBuilding(Building.Capitol, true);
                    c.Flags |= 0x80;
                    break;
                case Building.CapitolExpansion:
                    c.Bytes95[1]++;
                    break;
                default:
                    c.SetBuilding((Building)item, true);
                    c.Flags |= 0x80;
                    break;
            }
        }
        else
        {
            if (item == 12 && WagonLimitReached(owner))
            {
                _c.Raise(ColonyEventKind.WagonTrainLimit, colonyIndex, value: code);
                c.Flags |= 0x80;
                return;
            }
            int u = _c.Stacks.Create(_c.Rules, (UnitType)item, owner, c.X, c.Y);
            if (u >= 0) _c.Hooks.UnitCreated(_c, u);
            if (owner >= 0 && owner < GameState.PlayerCount) _c.State.Reports.Data806D8[owner * 0x13 + item]++;
            if (item == 11 && (owner >= GameState.PlayerCount || !_c.IsHuman(owner)) && owner < GameState.PlayerCount)
                _c.State.Nations[owner].Byte48++;
        }
        c.Hammers = 0;
        _c.Raise(ColonyEventKind.BuildCompleted, colonyIndex, value: code);
    }
}
