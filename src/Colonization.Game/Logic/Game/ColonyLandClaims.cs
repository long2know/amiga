using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Natives;
using Colonization.Game.State;
using Colonization.Game.World;
using MapStacks = Colonization.Game.Logic.Units.UnitStacks;

namespace Colonization.Game.Logic.Game;

/// <summary>
/// The colony's 5×5 tile flags (FUN_0004f83c over FUN_0004f59e, array 0x825E6) and native land claims
/// (FUN_0004f87c, arrays 0x826DF / 0x826C6), index a*5 + b with (a, b) = (dx + 2, dy + 2).
/// </summary>
public sealed class ColonyLandClaims
{
    private readonly GameState _state;
    private readonly WorldMap _map;
    private readonly ColonyContext _colonies;
    private readonly NativeContext _natives;
    private readonly MapStacks _stacks;

    public ColonyLandClaims(GameState state, WorldMap map, ColonyContext colonies, NativeContext natives, MapStacks stacks)
    {
        _state = state;
        _map = map;
        _colonies = colonies;
        _natives = natives;
        _stacks = stacks;
    }

    /// <summary>0x826DF: the tribe nation (4..11) claiming each cell, or -1.</summary>
    public sbyte[] Claims { get; } = new sbyte[25];

    /// <summary>0x825E6: <see cref="TileFlags"/> of each cell.</summary>
    public byte[] Flags { get; } = new byte[25];

    /// <summary>
    /// FUN_0004f59e(a, b): 0x10 = off the map, outside the colony radius (FUN_00020e5e) or unexplored by the owner;
    /// 0x80 = a foreign European stack on land holding a fortified (orders 5/6) military unit (attack &gt; 1) or human
    /// pioneer, which is then marked as seen by the owner (FUN_00024364); 2 = Lost City Rumour; 4 = settlement;
    /// 0x20 = another colony; 0x40 = worked by another colony; 8 = the colony square.
    /// </summary>
    public int TileFlags(int colony, int a, int b)
    {
        var c = _state.Colonies[colony];
        int x = c.X + a - 2, y = c.Y + b - 2;
        int owner = (int)c.Owner;
        if (!_map.InBounds(x, y) || !MapRenderer.WithinRadius(Math.Abs(a - 2), Math.Abs(b - 2), _colonies.RadiusClass(c)))
            return 0x10;
        if (owner < 4 && (_map.VisibilityAt(x, y) & TerrainCodes.VisibleBit(owner)) == 0) return 0x10;
        int flags = 0;
        int unitOwner = UnitOwnerAt(x, y);
        if (unitOwner >= 0 && unitOwner != owner && !_map.IsWater(x, y) && unitOwner < 4)
        {
            foreach (int i in _stacks.UnitsAt(x, y).ToList())
            {
                var u = _state.Units[i];
                int t = (int)u.Type, n = u.NationByte & 0x0F;
                bool armed = (byte)_colonies.Rules.Units[t].Attack > 1 ||
                             (t == 2 && n < 4 && _state.Players[n].Control == PlayerControl.Human);
                if (armed && u.Orders is UnitOrders.Fortify or UnitOrders.Fortified)
                {
                    flags = 0x80;
                    _stacks.MarkSeen(i, owner);
                }
            }
        }
        if (_map.HasRumour(x, y)) flags |= 2;
        foreach (var s in _state.Settlements)
            if (s.X == x && s.Y == y) flags |= 4;
        for (int i = 0; i < _state.Colonies.Count; i++)
        {
            if (i == colony) continue;
            var o = _state.Colonies[i];
            if (o.X == x && o.Y == y) flags |= 0x20;
            if (Math.Abs(o.X - x) < 3 && Math.Abs(o.Y - y) < 3)
            {
                int slot = ColonyContext.TileSlot(x - o.X + 2, y - o.Y + 2);
                if (slot >= 0 && (sbyte)o.TileWorkers[slot] >= 0) flags |= 0x40;
            }
        }
        if (a == 2 && b == 2) flags |= 8;
        return flags;
    }

    /// <summary>FUN_0004f83c: recomputes <see cref="Flags"/> for all 25 cells.</summary>
    public void ComputeFlags(int colony)
    {
        for (int a = 0; a < 5; a++)
            for (int b = 0; b < 5; b++)
                Flags[a * 5 + b] = (byte)TileFlags(colony, a, b);
    }

    /// <summary>
    /// FUN_0004f87c: for each cell, the nation of the nearest settlement in the colony's land area (FUN_0005b730)
    /// whose claim radius (FUN_00050c72) reaches it; no claim on cells the colony works (FUN_0004d7fe), water
    /// (FUN_00025176), bought land inside the radius (FUN_0004d760, map flag 0x10), tribes not met (relation bit
    /// 0x20) or with Peter Minuit (father 2). A claimed cell with no flags and no units, colony or settlement on it is
    /// marked as the tribe's land (FUN_00021016).
    /// </summary>
    public void Compute(int colony)
    {
        var c = _state.Colonies[colony];
        int owner = (int)c.Owner;
        int area = _map.LandArea(c.X, c.Y);
        ComputeFlags(colony);
        for (int b = 0; b < 5; b++)
            for (int a = 0; a < 5; a++)
            {
                int x = c.X + a - 2, y = c.Y + b - 2;
                int claim = -1;
                if (_map.InBounds(x, y))
                {
                    int s = _natives.NearestSettlement(x, y, -1, area, out int dist);
                    if (s >= 0)
                    {
                        var st = _state.Settlements[s];
                        if (dist <= _natives.ClaimRadius(_natives.TribeOf(st))) claim = (int)st.Owner;
                    }
                }
                if (ColonyContext.TileWorker(c, a, b) >= 0) claim = -1;
                if (_map.IsWater(x, y)) claim = -1;
                if (ColonyContext.TileSlot(a, b) >= 0 && (_map.FlagsAt(x, y) & TerrainCodes.FlagWorked) != 0) claim = -1;
                if (claim >= 0 && (_natives.Relation(owner, claim) & 0x20) == 0) claim = -1;
                if (_natives.HasFather(owner, FoundingFather.PeterMinuit)) claim = -1;
                Claims[a * 5 + b] = (sbyte)claim;
                if (claim >= 0 && Flags[a * 5 + b] == 0 && UnitOwnerAt(x, y) < 0 && TownOwnerAt(x, y) < 0)
                    _map.SetOwner(x, y, claim);
            }
    }

    /// <summary>FUN_00021106: nation of the units on a tile (map flag 1), -1 if none.</summary>
    private int UnitOwnerAt(int x, int y) =>
        _map.InBounds(x, y) && (_map.FlagsAt(x, y) & TerrainCodes.FlagUnit) != 0 ? _map.Owner(x, y) : -1;

    /// <summary>FUN_000211d6: nation of the colony or settlement on a tile (map flag 2), -1 if none.</summary>
    private int TownOwnerAt(int x, int y) =>
        _map.InBounds(x, y) && (_map.FlagsAt(x, y) & TerrainCodes.FlagSettlement) != 0 ? _map.Owner(x, y) : -1;
}
