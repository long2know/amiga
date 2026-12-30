using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Units;

/// <summary>
/// Pioneer work (hunk 62): plowing / clearing forest (FUN_00037058, orders 8), building roads (FUN_0003743e,
/// orders 9) and tool consumption (FUN_00036fe0). Each call is one turn of work: it uses up the unit's moves and
/// advances the work counter (+0x16); the job completes when the counter reaches the terrain's work turns
/// (@TERRAIN +4; +2 for plowing/clearing), halved for an expert (hardy) pioneer (specialty 0x14).
/// </summary>
public sealed class PioneerWork
{
    /// <summary>Tools used by one finished job (FUN_00036fe0).</summary>
    public const int ToolsPerJob = 20;

    private readonly UnitContext _c;
    private readonly UnitStacks _stacks;
    private readonly IUnitServices _services;

    public PioneerWork(UnitContext context, UnitStacks stacks, IUnitServices services)
    {
        _c = context;
        _stacks = stacks;
        _services = services;
    }

    private static bool IsForest(int t) => t is >= 8 and <= 23;

    /// <summary>Turns a job takes on terrain <paramref name="type"/> (the counter limit).</summary>
    public int TurnsNeeded(int unit, int type, bool road)
    {
        int need = _c.Terrain[type].WorkTurns + (road ? 0 : 2);
        if (_c[unit].Specialty == Job.Pioneer) need >>= 1;
        return need;
    }

    /// <summary>
    /// FUN_00037058(unit): one turn of plowing (non-forest land not yet plowed) or clearing (forest types 8..23,
    /// raw terrain −8). Water or an already plowed tile cancels the orders. Returns true when the job finished.
    /// </summary>
    public bool PlowOrClear(int unit)
    {
        var map = _c.Map;
        var u = _c[unit];
        int x = u.X, y = u.Y;
        int t = map.EffectiveType(x, y);
        bool plow = !IsForest(t);
        if (plow && ((map.FlagsAt(x, y) & TerrainCodes.FlagPlowed) != 0 || t is 0x19 or 0x1A))
        {
            u.Orders = UnitOrders.None;
            return false;
        }
        if (!Advance(unit, TurnsNeeded(unit, t, false))) return false;
        if (_c.State.Colonies.Count != 0 && !plow) _services.PioneerColonyBonus(unit, x, y, false);
        bool visible = Visible();
        if (visible) _services.Redraw(x, y, 1, 1);
        if (plow) map.SetFlags(x, y, (byte)(map.FlagsAt(x, y) | TerrainCodes.FlagPlowed));
        else map.SetRaw(x, y, (byte)(map.Raw(x, y) - 8));
        UseTools(unit);
        if (visible) _services.Redraw(x - 1, y - 1, 3, 3);
        if (!plow) _services.WorkOnNativeLand(unit, x, y, false);
        return true;
    }

    /// <summary>
    /// FUN_0003743e(unit): one turn of road building; a tile that already has a road (or a settlement) cancels the
    /// orders. Returns true when the road was finished.
    /// </summary>
    public bool BuildRoad(int unit)
    {
        var map = _c.Map;
        var u = _c[unit];
        int x = u.X, y = u.Y;
        if ((map.FlagsAt(x, y) & TerrainCodes.RoadMask) != 0)
        {
            u.Orders = UnitOrders.None;
            return false;
        }
        int t = map.EffectiveType(x, y);
        if (!Advance(unit, TurnsNeeded(unit, t, true))) return false;
        if (_c.State.Colonies.Count != 0) _services.PioneerColonyBonus(unit, x, y, true);
        bool visible = Visible();
        if (visible) _services.Redraw(x, y, 1, 1);
        map.SetFlags(x, y, (byte)(map.FlagsAt(x, y) | TerrainCodes.FlagRoad));
        UseTools(unit);
        if (visible) _services.Redraw(x - 1, y - 1, 3, 3);
        _services.WorkOnNativeLand(unit, x, y, true);
        return true;
    }

    private bool Advance(int unit, int need)
    {
        var u = _c[unit];
        _stacks.EndMoves(unit);
        u.Byte16++;
        if (u.Byte16 < (byte)need) return false;
        u.Byte16 = 0;
        u.Orders = UnitOrders.None;
        return true;
    }

    /// <summary>The view nation is the player, or the computer's moves are shown (0x7A47E and reveal flag).</summary>
    private bool Visible()
    {
        var h = _c.State.Header;
        if (h.ViewNation == h.CurrentPlayer) return true;
        if (h.Word47E == 0) return false;
        return (h.GameFlags & (h.CurrentPlayer < 4 ? 0x4000 : 0x8000)) != 0;
    }

    /// <summary>
    /// FUN_00036fe0(unit): a finished job costs 20 tools (+0x15); below 20 the unit drops its tools and becomes a
    /// free colonist (a missionary if its specialty is 0x18); humans get USEDUPTOOLS.
    /// </summary>
    public void UseTools(int unit)
    {
        var u = _c[unit];
        u.Tools = (byte)(u.Tools - ToolsPerJob);
        if (u.Tools >= ToolsPerJob) return;
        u.Tools = 0;
        u.Type = State.UnitType.Colonist;
        if (u.Specialty == Job.Missionary) u.Type = State.UnitType.Missionary;
        int owner = (int)u.Owner;
        if (owner < 4 && _c.IsHuman(owner)) _services.Message("USEDUPTOOLS", unit);
    }
}
