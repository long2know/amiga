using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using RuleUnitType = Colonization.Game.Rules.UnitTypeInfo;
using StateUnitType = Colonization.Game.State.UnitType;

namespace Colonization.Game.Logic.Units;

/// <summary>
/// Everything the unit logic reads: the saved game (unit table 0x7CEDE, players 0x7A4EA, nations 0x7EFCA), the map
/// layers, the @UNIT table (0x7A7A2, stride 14) and the @TERRAIN table (0x7A5D2, stride 16), and the game RNG.
/// </summary>
public sealed class UnitContext
{
    public UnitContext(GameState state, WorldMap map, GameRules rules, GameRandom random)
        : this(state, map, rules.Units, rules.Terrain, random) { }

    public UnitContext(GameState state, WorldMap map, IReadOnlyList<RuleUnitType> unitTypes,
        IReadOnlyList<TerrainType> terrain, GameRandom random)
    {
        State = state;
        Map = map;
        UnitTypes = unitTypes;
        Terrain = terrain;
        Random = random;
        Shared = new Europe.UnitStacks(state, map);
    }

    /// <summary>The shared unit-table routines of Logic/Europe (ColonyAt FUN_0004dbe0, Create FUN_00024036,
    /// Delete FUN_000241ba).</summary>
    public Europe.UnitStacks Shared { get; }

    public GameState State { get; }
    public WorldMap Map { get; }
    public IReadOnlyList<RuleUnitType> UnitTypes { get; }
    public IReadOnlyList<TerrainType> Terrain { get; }
    public GameRandom Random { get; }

    public List<Unit> Units => State.Units;

    /// <summary>DAT_0007a478.</summary>
    public int UnitCount => State.Units.Count;

    public Unit this[int unit] => State.Units[unit];

    public RuleUnitType TypeOf(Unit u) => UnitTypes[(int)u.Type];

    /// <summary>Unit types 13..18 (caravel..man-o-war), the range test used throughout hunks 27/46/61.</summary>
    public static bool IsShip(StateUnitType t) => (byte)t >= 13 && (byte)t <= 18;

    public static bool IsShip(int t) => t >= 13 && t <= 18;

    /// <summary>Players[n].Control (0x7A4EA + n*0x34 + 0x31) == 0; nations 4+ are never human.</summary>
    public bool IsHuman(int nation) =>
        nation >= 0 && nation < GameState.PlayerCount && State.Players[nation].Control == PlayerControl.Human;

    /// <summary>hunk75_start(nation, father): true for father &lt; 0, the father bit for nations 0..3, else false.</summary>
    public bool HasFather(int nation, int father)
    {
        if (father < 0) return true;
        if (nation < 0 || nation >= GameState.PlayerCount) return false;
        return State.Nations[nation].HasFather((FoundingFather)father);
    }
}

/// <summary>The hunk18 tile ownership queries used by the movement code.</summary>
public static class TileOwners
{
    /// <summary>FUN_00021106: owner nibble of an in-bounds tile carrying units (flag 1), else -1.</summary>
    public static int UnitOwner(WorldMap map, int x, int y) =>
        map.InBounds(x, y) && (map.FlagsAt(x, y) & TerrainCodes.FlagUnit) != 0 ? (sbyte)map.Owner(x, y) : -1;

    /// <summary>FUN_0002114c: owner of a European colony (flag 2, owner 0..3), else -1. No bounds check.</summary>
    public static int ColonyOwner(WorldMap map, int x, int y)
    {
        if ((map.FlagsAt(x, y) & TerrainCodes.FlagSettlement) == 0) return -1;
        int o = (sbyte)map.Owner(x, y);
        return o > 3 ? -1 : o;
    }

    /// <summary>FUN_000211d6: owner of any settlement on the tile, else -1.</summary>
    public static int SettlementOwner(WorldMap map, int x, int y) => TileQueries.SettlementOwner(map, x, y);

    /// <summary>FUN_0002121c: settlement owner, else unit owner.</summary>
    public static int Occupant(WorldMap map, int x, int y)
    {
        int o = SettlementOwner(map, x, y);
        return o < 0 ? UnitOwner(map, x, y) : o;
    }

    /// <summary>
    /// FUN_00021248: the owner of an occupied (flags 0x48: road or plowed... any of bits 3/6) tile belonging to a
    /// European power at war with <paramref name="nation"/> (relation bit 0x40), else -1.
    /// </summary>
    public static int EnemyImprovedOwner(GameState state, WorldMap map, int x, int y, int nation)
    {
        if (!map.InBounds(x, y)) return -1;
        if ((map.FlagsAt(x, y) & 0x48) == 0) return -1;
        int o = (sbyte)map.Owner(x, y);
        if (o < 0 || o >= 4 || o == nation) return -1;
        if (nation < 0 || nation >= GameState.PlayerCount) return -1;
        return (state.Nations[nation].Relations[o] & 0x40) != 0 ? o : -1;
    }
}
