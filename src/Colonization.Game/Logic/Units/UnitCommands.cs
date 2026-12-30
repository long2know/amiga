using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Units;

/// <summary>
/// Unit orders and turn bookkeeping: the human order commands of hunk15 (fortify FUN_0001e5ac, plow FUN_0001e704,
/// road FUN_0001e914, disband FUN_0001ef2e), the per-unit order dispatcher FUN_00020b9a, next-unit cycling
/// (FUN_00024f7e / FUN_00025034), the turn-start move reset (hunk64 0x38F1C) and the per-nation unit upkeep of
/// FUN_0003f6ea (native converts outside colonies, damaged ship repair).
/// Equipment changes (tools, muskets, horses) are colony/Europe operations: see Logic/Colonies ColonyJobs.SetJob
/// and Logic/Europe EuropeDocks.
/// </summary>
public sealed class UnitCommands
{
    private readonly UnitContext _c;
    private readonly UnitStacks _stacks;
    private readonly UnitMover _mover;
    private readonly GoTo _goTo;
    private readonly PioneerWork _pioneer;
    private readonly IUnitServices _services;

    public UnitCommands(UnitContext context, UnitStacks stacks, UnitMover mover, GoTo goTo, PioneerWork pioneer,
        IUnitServices services)
    {
        _c = context;
        _stacks = stacks;
        _mover = mover;
        _goTo = goTo;
        _pioneer = pioneer;
        _services = services;
    }

    private GameHeader H => _c.State.Header;

    /// <summary>Sentry: the unit waits (on board or on land) until woken by an arrival or an enemy.</summary>
    public void Sentry(int unit) => _c[unit].Orders = State.UnitOrders.Sentry;

    /// <summary>Clears the unit's orders (activate / wake up).</summary>
    public void Clear(int unit) => _c[unit].Orders = State.UnitOrders.None;

    /// <summary>
    /// FUN_0001e5ac: fortify. Land units next to a treaty partner first confirm (HAVETREATY). Orders become 5
    /// (fortifying; it turns into 6 = fortified on the unit's next turn, FUN_00037b80), the counter +0x16 is reset
    /// and the moves end. Returns false if cancelled.
    /// </summary>
    public bool Fortify(int unit)
    {
        var u = _c[unit];
        if (!UnitContext.IsShip(u.Type) && !_services.ConfirmFortifyNearTreaty(unit)) return false;
        u.Orders = State.UnitOrders.Fortify;
        u.Byte16 = 0;
        _stacks.EndMoves(unit);
        return true;
    }

    /// <summary>
    /// FUN_0001e704: plow / clear forest command. An already plowed tile gives NOPLOW; clearing tribal forest may
    /// be refused (<see cref="IUnitServices.NativeLandClaimRefused"/>: orders cleared, moves end). Otherwise
    /// orders become 8 and the first work turn is done at once.
    /// </summary>
    public bool Plow(int unit)
    {
        var u = _c[unit];
        var map = _c.Map;
        int x = u.X, y = u.Y;
        if ((map.FlagsAt(x, y) & TerrainCodes.FlagPlowed) != 0)
        {
            _services.Choose("NOPLOW", unit);
            return false;
        }
        int t = map.EffectiveType(x, y);
        if (t is >= 8 and <= 23 && _services.NativeLandClaimRefused(unit, x, y, false))
        {
            u.Orders = State.UnitOrders.None;
            _stacks.EndMoves(unit);
            return false;
        }
        u.Orders = State.UnitOrders.Plow;
        _pioneer.PlowOrClear(unit);
        return true;
    }

    /// <summary>FUN_0001e914: road command (NOROAD if the tile has one); orders 9 and the first work turn.</summary>
    public bool Road(int unit)
    {
        var u = _c[unit];
        var map = _c.Map;
        int x = u.X, y = u.Y;
        if ((map.FlagsAt(x, y) & TerrainCodes.RoadMask) != 0)
        {
            _services.Choose("NOROAD", unit);
            return false;
        }
        if (_services.NativeLandClaimRefused(unit, x, y, true))
        {
            u.Orders = State.UnitOrders.None;
            _stacks.EndMoves(unit);
            return false;
        }
        u.Orders = State.UnitOrders.BuildRoad;
        _pioneer.BuildRoad(unit);
        return true;
    }

    /// <summary>Go-to order: sets the destination and orders 3 (stepped by <see cref="GoTo.Step"/>).</summary>
    public void GoTo(int unit, int x, int y)
    {
        var u = _c[unit];
        u.DestX = (byte)x;
        u.DestY = (byte)y;
        u.Byte0B = 0xFF;
        u.Orders = State.UnitOrders.GoTo;
    }

    /// <summary>Skip ('space'): the unit does nothing more this turn.</summary>
    public void Skip(int unit) => _stacks.EndMoves(unit);

    /// <summary>Wait: the unit stays active but the next unit is selected (<see cref="NextUnit"/>).</summary>
    public int Wait(int unit) => NextUnit(unit);

    /// <summary>
    /// FUN_0001ef2e (unit part): disband. A ship carrying units/goods cannot be disbanded (DISBANDSHIP); otherwise
    /// SUREDISBAND must be answered 1. The unit is deleted and the active unit renumbered (the original adjusts it a
    /// second time after FUN_000241ba already did); if it falls off the list unit 0 is activated.
    /// </summary>
    public bool Disband(int unit)
    {
        var u = _c[unit];
        if (UnitContext.IsShip(u.Type))
        {
            int x = u.X, y = u.Y;
            _stacks.GatherShip(unit);
            int count = _stacks.Count(unit);
            foreach (int s in _stacks.Stack(unit).ToList()) _stacks.Move(s, x, y);
            if (count > 1)
            {
                _services.Choose("DISBANDSHIP", unit);
                return false;
            }
        }
        if (_services.Choose("SUREDISBAND", unit) != 1) return false;
        _c.Shared.Delete(unit);
        if (H.ActiveUnit >= unit)
        {
            if (H.ActiveUnit > unit) H.ActiveUnit--;
            if (H.ActiveUnit >= _c.UnitCount) _mover.Activate(_c.UnitCount > 0 ? 0 : -1);
        }
        return true;
    }

    /// <summary>
    /// FUN_00024f7e(unit): a unit the cycling may select: on the map (or a trade-route unit parked in Europe at
    /// x = owner + 0x78), owned by the current player, not sentried/fortified, not damaged (+4 bit 7) unless
    /// artillery, with moves left.
    /// </summary>
    public bool Selectable(int unit)
    {
        if (unit < 0 || unit >= _c.UnitCount) return false;
        var u = _c[unit];
        if (!_c.Map.InBounds(u.X, u.Y) &&
            !(u.Orders == State.UnitOrders.TradeRoute && u.X == (byte)((u.NationByte & 0x0F) + 0x78)))
            return false;
        if ((u.NationByte & 0x0F) != (byte)H.CurrentPlayer) return false;
        if (u.Orders is State.UnitOrders.Sentry or State.UnitOrders.Fortified) return false;
        if ((u.Byte04 & 0x80) != 0 && u.Type != State.UnitType.Artillery) return false;
        return u.Byte05 < _stacks.MovesThirds(unit);
    }

    /// <summary>
    /// FUN_00025034(from): next selectable unit after <paramref name="from"/> in record order, wrapping around and
    /// ending with <paramref name="from"/> itself; -1 if none (from out of range scans every unit from 0).
    /// </summary>
    public int NextUnit(int from)
    {
        int count = _c.UnitCount;
        int i = from, last;
        if (from >= count || from < 0)
        {
            i = -1;
            last = count - 1;
            if (count == 0) return -1;
        }
        else last = from;
        bool found;
        do
        {
            i++;
            if (i >= _c.UnitCount) i = 0;
            found = Selectable(i);
        } while (!found && i != last);
        return found ? i : -1;
    }

    /// <summary>
    /// FUN_00020b9a: carries out the active unit's standing orders for this step. Trade route (2), go-to (3),
    /// fortifying (5 → 6 and moves end), build colony (7), plow (8), road (9). Returns false when the unit has no
    /// automatic orders (0, 1, 4, 6, 10..12) and waits for the player (FUN_0002090e).
    /// </summary>
    public bool Execute(int unit)
    {
        var u = _c[unit];
        switch (u.Orders)
        {
            case State.UnitOrders.TradeRoute:
                if (_services.RunTradeRoute(unit)) _goTo.Step(unit);
                return true;
            case State.UnitOrders.GoTo:
                _goTo.Step(unit);
                return true;
            case State.UnitOrders.Fortify:
                u.Orders = State.UnitOrders.Fortified;
                _stacks.EndMoves(unit);
                return true;
            case State.UnitOrders.BuildColony:
                if (!_services.FoundColony(unit)) u.Orders = State.UnitOrders.None;
                return true;
            case State.UnitOrders.Plow:
                _pioneer.PlowOrClear(unit);
                return true;
            case State.UnitOrders.BuildRoad:
                _pioneer.BuildRoad(unit);
                return true;
            default:
                return false;
        }
    }

    /// <summary>hunk64 0x38F1C: at the start of every game turn all units get their full moves back.</summary>
    public void ResetMoves()
    {
        foreach (var u in _c.State.Units) u.Byte05 = 0;
    }

    /// <summary>
    /// FUN_0003f6ea unit loop (last unit first) for <paramref name="nation"/>: each unit explores around itself;
    /// a lone native convert (colonist, specialty 27) outside a colony for more than 8 turns dies (DEADCONVERTS);
    /// a damaged ship (+4 bit 7) adds 1 repair turn (+0x16), 2 when it is in a colony on the map, and is repaired
    /// (REFIT for humans) when the count reaches its type's defence value (+5). Returns true if a ship was repaired
    /// in Europe (0x77D52: the Europe screen is opened).
    /// </summary>
    public bool NationTurnUpkeep(int nation, UnitSight sight)
    {
        bool europeRefit = false;
        bool human = nation < 4 && _c.IsHuman(nation);
        for (int i = _c.UnitCount - 1; i >= 0; i--)
        {
            var u = _c[i];
            if ((u.NationByte & 0x0F) != nation) continue;
            sight.Reveal(i);
            if (!ConvertSurvives(i)) continue;
            if (!UnitContext.IsShip(u.Type) || (u.Byte04 & 0x80) == 0) continue;
            u.Byte16++;
            bool onMap = _c.Map.InBounds(u.X, u.Y);
            if (onMap) u.Byte16++;
            if (_c.TypeOf(u).Defense > u.Byte16) continue;
            u.Byte04 &= 0x7F;
            if (!human) continue;
            _services.Message("REFIT", i);
            if (!onMap) europeRefit = true;
        }
        return europeRefit;
    }

    /// <summary>hunk79_start(unit): false when a lone convert outside a colony abandoned its new life (deleted).</summary>
    private bool ConvertSurvives(int unit)
    {
        var u = _c[unit];
        int x = u.X, y = u.Y;
        if (!_c.Map.InBounds(x, y) || u.Type != State.UnitType.Colonist || u.Specialty != Job.Convert) return true;
        if (_c.Shared.ColonyAt(x, y) >= 0) return true;
        if (_stacks.Count(unit) >= 2) return true;
        u.Byte16++;
        if (u.Byte16 <= 8) return true;
        int owner = u.NationByte & 0x0F;
        bool human = owner < 4 && _c.IsHuman(owner);
        _c.Shared.Delete(unit);
        if (human)
        {
            _services.Redraw(x, y, 1, 1);
            _services.Message("DEADCONVERTS", unit);
        }
        return false;
    }
}
