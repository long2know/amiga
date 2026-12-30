using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Units;

/// <summary>Result codes of <see cref="UnitMover.CheckMove"/> (word 0x81E6C), dispatched by FUN_00036be0.</summary>
public enum MoveCheck
{
    /// <summary>No message (off the top/bottom edge, blocked landing...).</summary>
    None = 0,
    /// <summary>NODOCKS (never set by FUN_00036858; kept for the dispatcher).</summary>
    NoDocks = 1,
    /// <summary>A ship touches land: LANDFALL (unit to land is <see cref="UnitMover.LandingUnit"/>).</summary>
    LandFall = 2,
    /// <summary>As <see cref="LandFall"/>, target raw byte bit 6 set: LANDFALL2.</summary>
    LandFall2 = 3,
    /// <summary>A ship leaves the map west/east: SAILHOME.</summary>
    MapEdge = 4,
    /// <summary>A ship moves east on high seas: SAILHOME, moving on if declined.</summary>
    HighSeasEast = 5,
    /// <summary>Redraw only (never set by FUN_00036858).</summary>
    Redraw = 6,
    /// <summary>A non-warship bumps into a foreign ship: SHIPCOMBAT.</summary>
    ShipCombat = 7,
    /// <summary>A ship tries to enter a lake (water area != 1): SHIPLAKE.</summary>
    ShipLake = 8,
    /// <summary>A land unit leaves a ship onto a foreign-occupied tile: LANDFIRST.</summary>
    LandFirst = 9,
}

/// <summary>
/// Unit movement: the move checks of the human player (FUN_00036858 / FUN_00036be0, hunk 62), the move itself
/// (hunk47_start at 0x2DE58) and unit activation (FUN_000242a2).
/// </summary>
public sealed class UnitMover
{
    private const int Water = 0x19, HighSeas = 0x1A;

    private readonly UnitContext _c;
    private readonly UnitStacks _stacks;
    private readonly UnitSight _sight;
    private readonly IUnitServices _services;

    public UnitMover(UnitContext context, UnitStacks stacks, UnitSight sight, IUnitServices services)
    {
        _c = context;
        _stacks = stacks;
        _sight = sight;
        _services = services;
    }

    /// <summary>Word 0x81E6C: result of the last <see cref="CheckMove"/>.</summary>
    public MoveCheck LastCheck { get; private set; }

    /// <summary>Word 0x81E6E: the unit a ship would put ashore (codes 2/3).</summary>
    public int LandingUnit { get; private set; } = -1;

    private GameHeader H => _c.State.Header;
    private bool IndependenceWar => (H.GameFlags & 0x0001) != 0;

    /// <summary>
    /// The terrain type of a map word (low 5 bits of the raw terrain byte) as used by FUN_00036858; water is
    /// 0x19 (ocean) and 0x1A (high seas).
    /// </summary>
    private int RawType(int x, int y) => _c.Map.Raw(x, y) & 0x1F;

    /// <summary>
    /// FUN_00036858(unit, x, y): may the human move <paramref name="unit"/> to (x, y)? Sets <see cref="LastCheck"/>
    /// and <see cref="LandingUnit"/>. The unit (a ship with its cargo) is lifted off its tile during the test.
    /// </summary>
    public bool CheckMove(int unit, int x, int y)
    {
        LastCheck = MoveCheck.None;
        var map = _c.Map;
        var u = _c[unit];
        bool ship = UnitContext.IsShip(u.Type);
        if (y < 1 || y >= map.Height - 1) return false;
        if (x < 1 || x >= map.Width - 1)
        {
            if (ship) LastCheck = MoveCheck.MapEdge;
            return false;
        }
        int owner = (int)u.Owner;
        int ux = u.X, uy = u.Y;
        int settle = TileOwners.SettlementOwner(map, x, y);
        int occupant = TileOwners.Occupant(map, x, y);
        _stacks.Lift(unit);
        bool ok = CheckLifted(unit, owner, ship, ux, uy, x, y, settle, occupant);
        _stacks.MoveStack(unit, ux, uy);
        return ok;
    }

    private bool CheckLifted(int unit, int owner, bool ship, int ux, int uy, int x, int y, int settle, int occupant)
    {
        var map = _c.Map;
        int to = RawType(x, y), from = RawType(ux, uy);
        bool toWater = to is Water or HighSeas, fromWater = from is Water or HighSeas;
        if (!ship && toWater)
        {
            int head = _stacks.At(x, y);
            if (head < 0 || (int)_c[head].Owner != owner) return false;
            if (_stacks.FreeHolds(head, (byte)_c.TypeOf(_c[unit]).Size, false) == 0) return false;
        }
        if (!toWater)
        {
            if (ship && settle < 0)
            {
                if (occupant >= 0 && occupant != owner) return false;
                if (!fromWater && TileOwners.ColonyOwner(map, ux, uy) < 0) return false;
                foreach (int c in _stacks.Stack(unit))
                {
                    var cu = _c[c];
                    if ((byte)_c.TypeOf(cu).Size < 0x63 && cu.Byte05 < _stacks.MovesThirds(c))
                    {
                        LandingUnit = c;
                        LastCheck = (map.Raw(x, y) & 0x40) != 0 ? MoveCheck.LandFall2 : MoveCheck.LandFall;
                        return false;
                    }
                }
                return false;
            }
            if (!ship && fromWater && occupant >= 0 && occupant != owner)
            {
                LastCheck = MoveCheck.LandFirst;
                return false;
            }
        }
        if (ship)
        {
            if (toWater && map.Area(x, y) != 1)
            {
                LastCheck = MoveCheck.ShipLake;
                return false;
            }
            int other = TileOwners.UnitOwner(map, x, y);
            int type = (int)_c[unit].Type;
            if (toWater && other >= 0 && other != owner && type is < 16 or > 18)
            {
                LastCheck = MoveCheck.ShipCombat;
                return false;
            }
            var orders = _c[unit].Orders;
            if (to == HighSeas && from == HighSeas && ux < x &&
                orders is not (UnitOrders.GoTo or UnitOrders.TradeRoute))
            {
                LastCheck = MoveCheck.HighSeasEast;
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// FUN_00036be0(dx, dy): the human moves the active unit (0x7A46E) one step. Returns true if the unit moved
    /// (the original returns 0 then, 1 otherwise). After a move the first land tile seen near the unit triggers
    /// the one-time "land ho" (player +0x30 bit 7, FUN_0001d360).
    /// </summary>
    public bool HumanMove(int dx, int dy)
    {
        int unit = H.ActiveUnit;
        var u = _c[unit];
        int x = u.X + dx, y = u.Y + dy;
        if (!CheckMove(unit, x, y))
        {
            switch (LastCheck)
            {
                case MoveCheck.NoDocks:
                    _services.Message("NODOCKS", unit);
                    return false;
                case MoveCheck.LandFall:
                case MoveCheck.LandFall2:
                    if (_services.Choose(LastCheck == MoveCheck.LandFall ? "LANDFALL" : "LANDFALL2", unit) != 2)
                        return false;
                    Activate(LandingUnit);
                    foreach (int c in _stacks.Stack(H.ActiveUnit).ToList())
                        if ((byte)_c.TypeOf(_c[c]).Size < 0x63) _c[c].Orders = UnitOrders.None;
                    break;
                case MoveCheck.MapEdge:
                case MoveCheck.HighSeasEast:
                    int answer;
                    if (IndependenceWar)
                    {
                        _services.Message("EUROPENOTLEAVE", unit);
                        answer = 2;
                    }
                    else answer = _services.Choose("SAILHOME", unit);
                    if (answer == 1)
                    {
                        _services.SailToEurope(H.ActiveUnit, true);
                        return false;
                    }
                    if (LastCheck == MoveCheck.MapEdge) return false;
                    break;
                case MoveCheck.Redraw:
                    _services.Redraw(x - 2, y - 2, 5, 5);
                    return false;
                case MoveCheck.ShipCombat:
                    _services.Choose("SHIPCOMBAT", unit);
                    return false;
                case MoveCheck.ShipLake:
                    _services.Choose("SHIPLAKE", unit);
                    return false;
                case MoveCheck.LandFirst:
                    _services.Choose("LANDFIRST", unit);
                    return false;
                default:
                    return false;
            }
        }
        MoveUnit(H.ActiveUnit, x, y);
        _services.Redraw(x, y, 0, 0);
        var player = _c.State.Players[H.CurrentPlayer];
        if ((player.Byte30 & 0x80) != 0) return true;
        for (int ty = y - 1; ty <= y + 1; ty++)
            for (int tx = x - 1; tx <= x + 1; tx++)
                if (!_c.Map.IsWater(tx, ty))
                {
                    player.Byte30 |= 0x80;
                    _services.LandHo();
                    return true;
                }
        return true;
    }

    /// <summary>Move cost into (x, y) in thirds, before the partial-move rule (hunk47_start 0x2DEA4..0x2DF52).</summary>
    public int MoveCost(int fromX, int fromY, int x, int y)
    {
        var map = _c.Map;
        int cost = _c.Terrain[map.EffectiveType(x, y)].MoveCost * 3;
        if ((map.FlagsAt(fromX, fromY) & TerrainCodes.RoadMask) != 0 && (map.FlagsAt(x, y) & TerrainCodes.RoadMask) != 0)
            cost = 1;
        if ((map.Raw(fromX, fromY) & 0x40) != 0 && (map.Raw(x, y) & 0x40) != 0 && (fromX == x || fromY == y))
            cost = 1;
        if (TileOwners.SettlementOwner(map, x, y) >= 0 && cost > 3) cost = 3;
        return cost;
    }

    /// <summary>
    /// hunk47_start(unit, x, y): moves a unit (with whatever it carries) one tile, or attacks/enters what is there.
    /// Handles native villages and foreign colonies, attacks, move points (with the random partial-move rule),
    /// tribe contact, visibility and "seen by" bits, boarding at sea, arrival in colonies, rumours, foreign
    /// contact, treasure arrival and the AI stall counter (+0x16).
    /// </summary>
    public void MoveUnit(int unit, int x, int y)
    {
        var map = _c.Map;
        var u = _c[unit];
        int fromX = u.X, fromY = u.Y;
        int count = _c.UnitCount;
        int openColony = -1;
        bool moved = false;
        int toType = map.EffectiveType(x, y);
        int cost = MoveCost(fromX, fromY, x, y);
        int owner = (int)u.Owner;

        int other = TileOwners.SettlementOwner(map, x, y);
        int top = _stacks.At(x, y);
        if (top >= 0) other = (int)_c[top].Owner;
        bool enemy = other >= 0 && other != owner;

        if (owner < 4 && map.SettlementTribe(x, y) >= 0 && _services.EnterVillage(unit, x, y))
        {
            End(unit, count, false);
            return;
        }
        if (enemy && owner < 4 && other < 4)
        {
            int colony = _sight.ColonyAt(x, y);
            if (colony >= 0 && (_services.EnterForeignColony(unit, colony) || _c.UnitCount != count))
            {
                End(unit, count, false);
                return;
            }
        }
        int left = _stacks.MovesThirds(unit) - u.Byte05;

        if (enemy)
        {
            if (left < 3 && (owner >= 4 || !_c.IsHuman(owner)))
            {
                _stacks.EndMoves(unit);
                End(unit, count, false);
                return;
            }
            if (_c.TypeOf(u).Attack == 0)
            {
                if (!UnitContext.IsShip(u.Type) && owner < 4 && _c.IsHuman(owner)) _services.Message("CANNOTATTACK", unit);
                End(unit, count, false);
                return;
            }
            bool waterTarget = toType is Water or HighSeas;
            if (UnitContext.IsShip(u.Type) != waterTarget)
            {
                _stacks.EndMoves(unit);
                End(unit, count, false);
                return;
            }
            if ((IndependenceWar && owner == H.Words4AE[0] && other < 4 && !_c.IsHuman(other)) ||
                !_services.ConfirmAttack(unit, x, y, other))
            {
                End(unit, count, false);
                return;
            }
        }

        bool first = u.Byte05 == 0;
        if (!enemy)
        {
            u.Byte05 = (byte)(u.Byte05 + cost);
            if (map.IsWater(fromX, fromY) != map.IsWater(x, y) &&
                TileOwners.ColonyOwner(map, fromX, fromY) < 0 && TileOwners.ColonyOwner(map, x, y) < 0)
                u.Byte05 = (byte)_stacks.MovesThirds(unit);
        }
        if (left < cost && !first)
        {
            // 0x2E5C4: reseed from the tick counter, then a move with too few points left may fail.
            _c.Random.Randomize(_services.Ticks);
            if (!enemy && _c.Random.Next(1, cost) > left)
            {
                End(unit, count, true);
                return;
            }
        }

        int seenOwner = other;
        if (owner < 4)
        {
            seenOwner = (sbyte)map.Owner(x, y);
            if (seenOwner >= 4 && _services.TribeAttitude(seenOwner - 4, owner) < 0x4B)
                _services.MeetTribe(seenOwner - 4);
        }

        int view = H.ViewNation;
        bool visible = H.Word47E != 0;
        if (owner != view)
        {
            _stacks.OrNationByte(unit, _sight.SeenMask(x, y, owner));
            if ((u.NationByte & TerrainCodes.VisibleBit(view)) != 0 || _sight.NextToNation(x, y, view)) visible = true;
        }
        if (!enemy && (H.GameFlags & (owner < 4 ? 0x4000 : 0x8000)) == 0) visible = false;
        if (owner == view) visible = true;

        if (enemy)
        {
            if ((owner < 4 && _c.IsHuman(owner)) || (seenOwner < 4 && _c.IsHuman(seenOwner))) visible = true;
            _services.Attack(unit, x, y, visible);
            End(unit, count, false);
            return;
        }

        if (visible) _stacks.MarkSeenStack(unit, view);
        _stacks.Lift(unit);
        if (visible) _services.AnimateMove(unit, fromX, fromY, x, y);
        int head = _stacks.SortedHead(unit);
        for (int below = _stacks.Next(head); below >= 0; below = _stacks.Next(below))
            _c[below].Orders = UnitOrders.Sentry;
        int there = _stacks.SortedHead(_stacks.At(x, y));
        if (there >= 0 && map.IsWater(x, y) && !_stacks.StackHasShip(head))
        {
            if (_c[there].Orders == UnitOrders.Sentry) _c[there].Orders = UnitOrders.None;
            _stacks.SetStackOrders(head, UnitOrders.Sentry);
            if (_stacks.CanActivate(there)) Activate(there);
        }

        if (_stacks.StackHasShip(unit) || u.Type == State.UnitType.WagonTrain)
        {
            int colony = _sight.ColonyAt(x, y);
            if (colony >= 0)
            {
                int unitOwner = (int)_c[unit].Owner;
                if (u.Type == State.UnitType.WagonTrain && unitOwner < 4 && _c.IsHuman(unitOwner))
                    _services.Hint(0x52);
                _stacks.EndMoves(unit);
                u.Byte16 = 0;
                foreach (int s in _stacks.Stack(unit))
                    if (_c[s].Orders == UnitOrders.Sentry) _c[s].Orders = UnitOrders.None;
                if ((int)u.Owner == view) _services.ArrivedInColony(unit, colony);
                if (UnitContext.IsShip(u.Type) && (H.GameFlags & 0x0080) != 0 && (int)u.Owner == H.HumanNation &&
                    (H.OptionFlags & 0x8000) == 0)
                    openColony = colony;
            }
        }

        bool rumour = map.HasRumour(x, y);
        int mask = _sight.SeenMask(x, y, (int)u.Owner);
        int tileOwner = (sbyte)map.Owner(x, y);
        _stacks.ClearSeenStack(unit);
        _stacks.MoveStack(unit, x, y);
        if (tileOwner >= 0) _stacks.MarkSeenStack(unit, tileOwner);
        _sight.MarkSeenByNeighbours(unit);
        _stacks.OrNationByte(unit, mask);
        if (map.IsWater(fromX, fromY) && !map.IsWater(x, y) && TileOwners.ColonyOwner(map, x, y) < 0)
        {
            int left0 = _stacks.At(fromX, fromY);
            if (left0 >= 0) _stacks.OrNationByte(left0, u.NationByte & 0xF0);
        }
        _sight.Reveal(unit);
        if (visible) _services.Redraw(x - 3, y - 3, 7, 7);
        owner = (int)u.Owner;
        if (rumour && owner < 4) _services.ExploreRumour(unit, x, y);
        if (_c.UnitCount == count)
        {
            if (_sight.ForeignNeighbour(x, y, owner)) _services.MeetForeign(unit, x, y, _sight.ContactNation);
            if (u.Type == State.UnitType.Treasure && owner < 4 && _c.IsHuman(owner) &&
                TileOwners.ColonyOwner(map, x, y) >= 0 &&
                (_c.State.Reports.Data806D8[19 * owner + 0x0F] == 0 || IndependenceWar ||
                 _c.HasFather(owner, (int)FoundingFather.HernanCortes)))
            {
                int colony = _sight.ColonyAt(x, y);
                if ((_c.State.Colonies[colony].Flags & 0x40) != 0) _services.TreasureArrived(owner, unit);
            }
            // 0x2EBFC: "ble", so colony 0 is never opened here.
            if (openColony > 0) _services.OpenColony(openColony);
            moved = true;
        }
        End(unit, count, moved);
    }

    /// <summary>0x2EC14: a unit that did not move loses its orders; an AI unit stalls (+0x16) and gives up at 20.</summary>
    private void End(int unit, int count, bool moved)
    {
        if (_c.UnitCount != count || moved) return;
        var u = _c[unit];
        u.Orders = UnitOrders.None;
        int owner = (int)u.Owner;
        if (owner < 4 && _c.IsHuman(owner)) return;
        u.Byte16++;
        if (u.Byte16 >= 20)
        {
            u.Byte16 = 0;
            _stacks.EndMoves(unit);
        }
    }

    /// <summary>
    /// FUN_000242a2(unit): makes a unit the active unit (0x7A46E); a valid unit is brought to the top of its tile,
    /// explores around itself and is shown.
    /// </summary>
    public void Activate(int unit)
    {
        if (unit >= 0)
        {
            _stacks.BringToTop(unit);
            _sight.Reveal(unit);
            _services.ShowUnit(unit);
        }
        H.ActiveUnit = (short)unit;
    }
}
