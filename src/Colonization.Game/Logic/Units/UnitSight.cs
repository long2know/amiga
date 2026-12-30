using Colonization.Game.World;
using StateUnitType = Colonization.Game.State.UnitType;

namespace Colonization.Game.Logic.Units;

/// <summary>
/// Fog of war and "seen by" bookkeeping for units (hunks 27 and 34): map exploration around a unit
/// (FUN_00027896 → FUN_0002783c → FUN_000276d6 → hunk34_start) and the +3 high-nibble "seen by nation" bits.
/// </summary>
public sealed class UnitSight
{
    private readonly UnitContext _c;
    private readonly UnitStacks _stacks;
    private readonly IUnitServices _services;

    public UnitSight(UnitContext context, UnitStacks stacks, IUnitServices services)
    {
        _c = context;
        _stacks = stacks;
        _services = services;
    }

    /// <summary>DAT_00077240: set once the human has sighted the Pacific (FUN_000276d6).</summary>
    public bool PacificFound { get; set; }

    /// <summary>DAT_000810c0: the foreign nation found by the last <see cref="ForeignNeighbour"/>, else -1.</summary>
    public int ContactNation { get; private set; } = -1;

    /// <summary>FUN_0004dbe0: index of the colony on an in-bounds tile, else -1.</summary>
    public int ColonyAt(int x, int y) => _c.Shared.ColonyAt(x, y);

    /// <summary>
    /// FUN_00027896: sight radius of a unit: 1; 2 for galleons, privateers and frigates (types 15..17); 2 for every
    /// non-ship of a nation with Hernando de Soto (father 7); +1 for scouts. Then explores around it.
    /// </summary>
    public int Radius(int unit)
    {
        var u = _c[unit];
        int t = (int)u.Type;
        int r = t is 15 or 16 or 17 ? 2 : 1;
        if (_c.HasFather((int)u.Owner, (int)State.FoundingFather.HernandoDeSoto) && !UnitContext.IsShip(t)) r = 2;
        if (u.Type == StateUnitType.Scout) r++;
        return r;
    }

    /// <summary>FUN_00027896: explores the map around a unit with its <see cref="Radius"/>.</summary>
    public void Reveal(int unit) => Reveal(unit, Radius(unit));

    /// <summary>FUN_0002783c(unit, radius): explores around the unit's tile for its owner.</summary>
    public void Reveal(int unit, int radius)
    {
        var u = _c[unit];
        Explore(u.X, u.Y, (int)u.Owner, radius, UnitContext.IsShip(u.Type));
    }

    /// <summary>
    /// FUN_000276d6(x, y, nation, radius, ship): for European nations only. Every in-bounds tile of the square is
    /// seen; tiles beyond the inner 3×3 only when they match the viewer (water for ships, the same land area for
    /// land units). Adjacent tiles trigger the one-time Pacific sighting for a human player.
    /// </summary>
    public void Explore(int x, int y, int nation, int radius, bool ship)
    {
        var map = _c.Map;
        if (!map.InBounds(x, y) || nation >= 4) return;
        int area = map.LandArea(x, y);
        for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if (!map.InBounds(nx, ny)) continue;
                bool far = Math.Abs(dy) > 1 || Math.Abs(dx) > 1;
                if (far)
                {
                    if (map.IsWater(nx, ny) != ship) continue;
                    if (!ship && map.LandArea(nx, ny) != area) continue;
                }
                else if (!PacificFound && nation < 4 && _c.IsHuman(nation) && map.IsWater(nx, ny) &&
                         (map.FlagsAt(nx, ny) & TerrainCodes.FlagPacific) != 0)
                {
                    PacificFound = true;
                    _services.PacificSighted();
                }
                See(nx, ny, nation, far);
            }
    }

    /// <summary>
    /// hunk34_start(x, y, nation, far): sets the nation's visibility bit; an unowned tile without a rumour takes the
    /// nation as owner nibble (FUN_00021016); the units there are marked seen (only European units when far); a
    /// colony there is reported seen (FUN_00060ecc).
    /// </summary>
    public void See(int x, int y, int nation, bool far)
    {
        var map = _c.Map;
        int i = map.Index(x, y);
        map.Visibility[i] |= TerrainCodes.VisibleBit(nation);
        if (map.Owner(x, y) < 0 && !map.HasRumour(x, y)) map.SetOwner(x, y, nation);
        int top = _stacks.At(x, y);
        if (top >= 0 && (!far || ((int)_c[top].Owner) < 4)) _stacks.MarkSeenStack(top, nation);
        int colony = ColonyAt(x, y);
        if (colony >= 0) _services.ColonySeen(colony, nation);
    }

    /// <summary>
    /// FUN_00024608(x, y, nation): true if (x, y) is on the map and one of its 8 neighbours holds a colony or units
    /// of <paramref name="nation"/>.
    /// </summary>
    public bool NextToNation(int x, int y, int nation)
    {
        if (!_c.Map.InBounds(x, y)) return false;
        for (int d = 0; d < 8; d++)
        {
            int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
            if (TileOwners.ColonyOwner(_c.Map, nx, ny) == nation || TileOwners.UnitOwner(_c.Map, nx, ny) == nation)
                return true;
        }
        return false;
    }

    /// <summary>
    /// FUN_000246c2(x, y, nation): the "seen by" mask a European unit gets on (x, y): the tile's owner nibble (when
    /// 0..3) and every European nation next to the tile.
    /// </summary>
    public int SeenMask(int x, int y, int nation)
    {
        int mask = 0;
        if (nation < 4)
        {
            int o = (sbyte)_c.Map.Owner(x, y);
            if (o >= 0 && o < 4) mask = 0x10 << o;
        }
        for (int n = 0; n < 4; n++)
            if (NextToNation(x, y, n)) mask |= 0x10 << n;
        return mask;
    }

    /// <summary>FUN_00024718(unit): marks the stack seen by every European nation next to it.</summary>
    public void MarkSeenByNeighbours(int unit)
    {
        var u = _c[unit];
        for (int n = 0; n < 4; n++)
            if (NextToNation(u.X, u.Y, n)) _stacks.MarkSeenStack(unit, n);
    }

    /// <summary>
    /// FUN_000243bc(x, y, nation): looks for a foreign settlement or unit next to (x, y) reachable from it (same
    /// water/land kind; settlements on either side always count). Stores it in <see cref="ContactNation"/>.
    /// </summary>
    public bool ForeignNeighbour(int x, int y, int nation)
    {
        var map = _c.Map;
        bool here = map.IsWater(x, y);
        int settlement = TileOwners.SettlementOwner(map, x, y);
        ContactNation = -1;
        for (int d = 0; d < 8 && ContactNation < 0; d++)
        {
            int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
            bool kind = settlement < 0 ? map.IsWater(nx, ny) : here;
            int other = TileOwners.SettlementOwner(map, nx, ny);
            if (other < 0) other = TileOwners.UnitOwner(map, nx, ny);
            else here = kind;
            if (other >= 0 && other != nation && kind == here) ContactNation = other;
        }
        return ContactNation >= 0;
    }
}
