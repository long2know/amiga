using Colonization.Game.Logic;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Rules;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.Europe;

/// <summary>The twelve lines of @ARMOPTIONS, in file order (FUN_0007024e choice ids 1..12).</summary>
public enum ArmOption
{
    StayOnDock = 1,
    Board = 2,
    MoveToFront = 3,
    ArmMuskets = 4,
    SellMuskets = 5,
    EquipTools = 6,
    SellTools = 7,
    EquipHorses = 8,
    SellHorses = 9,
    Bless = 10,
    CancelMissionary = 11,
    NoChanges = 12,
}

/// <summary>One @ARMOPTIONS line as offered for a dock unit.</summary>
public readonly record struct ArmChoice(ArmOption Option, int Cost, bool Affordable);

/// <summary>
/// Europe-screen actions of hunk96 that the shared <see cref="Logic.Europe"/> classes do not cover: the dock-unit
/// options (FUN_0007024e), the ship options (FUN_0006f63e), cargo transfer between ships (FUN_0006f278) and the
/// views of the docks / harbour / sailing lists (FUN_0006ce20, FUN_0006cffa, FUN_0006cef0, FUN_0006ce8e).
/// Market, recruiting, training, purchasing and sailing go through <see cref="EuropeMarket"/>,
/// <see cref="EuropeDocks"/> and <see cref="EuropeTransit"/>.
/// </summary>
public sealed class EuropeActions
{
    /// <summary>hunk66 sound events used by the dock options.</summary>
    public const int SfxArm = 0x58, SfxHorses = 0x5C, SfxBless = 0x8024;

    public EuropeActions(GameState state, GameRules rules, GameRandom random, int nation)
    {
        State = state;
        Rules = rules;
        Nation = nation;
        Market = new EuropeMarket(state, rules, random);
        Stacks = new UnitStacks(state);
        Docks = new EuropeDocks(Market, Stacks, random);
        Transit = new EuropeTransit(state, rules, Stacks, random);
    }

    public GameState State { get; }
    public GameRules Rules { get; }
    /// <summary>0x8277C: the nation whose Europe is shown.</summary>
    public int Nation { get; }
    public EuropeMarket Market { get; }
    public UnitStacks Stacks { get; }
    public EuropeDocks Docks { get; }
    public EuropeTransit Transit { get; }

    /// <summary>0x82778: the nation record.</summary>
    public NationState NationState => State.Nations[Nation];

    public Unit Unit(int i) => State.Units[i];

    public static bool IsShip(Unit u) => EuropeTiles.IsShip(u.Type);

    private int Tile(int baseTile) => baseTile + Nation;

    /// <summary>FUN_0006ce20 / FUN_0006ce8e: ships at the docks (0x78 + nation), top of the stack first.</summary>
    public List<int> ShipsInPort() => Stacks.UnitsAt(Tile(EuropeTiles.Docks), Tile(EuropeTiles.Docks)).Where(i => IsShip(Unit(i))).ToList();

    /// <summary>FUN_0006cffa / FUN_0006cef0: units waiting on the docks (everything that is not a ship).</summary>
    public List<int> DockUnits() => Stacks.UnitsAt(Tile(EuropeTiles.Docks), Tile(EuropeTiles.Docks)).Where(i => !IsShip(Unit(i))).ToList();

    /// <summary>FUN_0006dada: "Bound For" list = units at 0x80 + n then 0x7C + n.</summary>
    public List<int> BoundFor() =>
        [.. Stacks.UnitsAt(Tile(EuropeTiles.ToAmericaHalf), Tile(EuropeTiles.ToAmericaHalf)),
         .. Stacks.UnitsAt(Tile(EuropeTiles.ToAmerica), Tile(EuropeTiles.ToAmerica))];

    /// <summary>FUN_0006dc18: "Expected Soon" list = units at 0x74 + n then 0x70 + n.</summary>
    public List<int> ExpectedSoon() =>
        [.. Stacks.UnitsAt(Tile(EuropeTiles.ToEuropeHalf), Tile(EuropeTiles.ToEuropeHalf)),
         .. Stacks.UnitsAt(Tile(EuropeTiles.ToEurope), Tile(EuropeTiles.ToEurope))];

    // ------------------------------------------------------------------ dock units (FUN_0007024e)

    /// <summary>
    /// FUN_0007024e: the @ARMOPTIONS lines offered for dock unit <paramref name="unit"/> with their costs
    /// (muskets 50 × price of goods 15, tools 100 × price of 14, horses 50 × price of 8; the sell lines quote the
    /// bid, the buy lines the ask). Equipment lines are hidden while the goods are boycotted, the buy lines for
    /// converts (specialty 0x1B); a line costing more than the treasury is shown disabled (FUN_0001a984).
    /// </summary>
    public List<ArmChoice> ArmChoices(int unit)
    {
        var u = Unit(unit);
        var t = u.Type;
        bool convert = u.Specialty == Job.Convert;
        int gold = NationState.Gold;
        int ask(Goods g, int k) => (short)(Market.AskPrice(Nation, (int)g) * k);
        bool boy(Goods g) => Market.IsBoycotted(Nation, (int)g);
        var list = new List<ArmChoice>();
        void Add(ArmOption o, bool on, int cost = 0)
        {
            if (on) list.Add(new ArmChoice(o, cost, cost == 0 || gold >= cost));
        }
        Add(ArmOption.StayOnDock, u.Orders == UnitOrders.Sentry);
        Add(ArmOption.Board, u.Orders != UnitOrders.Sentry);
        Add(ArmOption.MoveToFront, DockUnits().IndexOf(unit) > 0);
        Add(ArmOption.ArmMuskets, t is UnitType.Colonist or UnitType.Scout && !convert && !boy(Goods.Muskets), ask(Goods.Muskets, 50));
        Add(ArmOption.SellMuskets, t is UnitType.Soldier or UnitType.Dragoon && !boy(Goods.Muskets));
        Add(ArmOption.EquipTools, t == UnitType.Colonist && !convert && !boy(Goods.Tools), ask(Goods.Tools, 100));
        Add(ArmOption.SellTools, t == UnitType.Pioneer && !boy(Goods.Tools));
        Add(ArmOption.EquipHorses, t is UnitType.Colonist or UnitType.Soldier && !convert && !boy(Goods.Horses), ask(Goods.Horses, 50));
        Add(ArmOption.SellHorses, t is UnitType.Scout or UnitType.Dragoon && !boy(Goods.Horses));
        Add(ArmOption.Bless, t == UnitType.Colonist && !convert);
        Add(ArmOption.CancelMissionary, t == UnitType.Missionary && u.Specialty != Job.Missionary);
        Add(ArmOption.NoChanges, true);
        return list;
    }

    /// <summary>
    /// FUN_0007024e: NUMBER0..2 of @ARMOPTIONS - muskets/tools/horses at the bid when the unit already carries
    /// them (soldier/dragoon, pioneer, scout/dragoon), otherwise at the ask.
    /// </summary>
    public (int Muskets, int Tools, int Horses) ArmPrices(int unit)
    {
        var t = Unit(unit).Type;
        int p(Goods g, int k, bool sell) => (short)((sell ? Market.SellPrice(Nation, (int)g) : Market.AskPrice(Nation, (int)g)) * k);
        return (p(Goods.Muskets, 50, t is UnitType.Soldier or UnitType.Dragoon),
                p(Goods.Tools, 100, t == UnitType.Pioneer),
                p(Goods.Horses, 50, t is UnitType.Scout or UnitType.Dragoon));
    }

    /// <summary>
    /// FUN_0007024e (0x706d4..0x708d4): applies an @ARMOPTIONS choice. Gold moves without clamping, the market
    /// volume is recorded (FUN_0006e706 / FUN_0006e79e). Returns the hunk66 sound to play, or 0.
    /// </summary>
    public int ApplyArm(int unit, ArmOption option)
    {
        var u = Unit(unit);
        var n = NationState;
        int ask(Goods g, int k) => (short)(Market.AskPrice(Nation, (int)g) * k);
        int bid(Goods g, int k) => (short)(Market.SellPrice(Nation, (int)g) * k);
        switch (option)
        {
            case ArmOption.StayOnDock:
                u.Orders = UnitOrders.None;
                return 0;
            case ArmOption.Board:
                u.Orders = UnitOrders.Sentry;
                return 0;
            case ArmOption.MoveToFront:
                Stacks.Move(unit, u.X, u.Y); // FUN_00023c68
                return 0;
            case ArmOption.ArmMuskets:
                n.Gold -= ask(Goods.Muskets, 50);
                u.Type = u.Type == UnitType.Scout ? UnitType.Dragoon : UnitType.Soldier;
                Market.RecordPurchase(Nation, (int)Goods.Muskets, 50);
                return SfxArm;
            case ArmOption.SellMuskets:
                n.Gold += bid(Goods.Muskets, 50);
                u.Type = u.Type == UnitType.Dragoon ? UnitType.Scout : UnitType.Colonist;
                Market.RecordSale(Nation, (int)Goods.Muskets, 50);
                return 0;
            case ArmOption.EquipTools:
                n.Gold -= ask(Goods.Tools, 100);
                u.Type = UnitType.Pioneer;
                u.Tools = 100;
                Market.RecordPurchase(Nation, (int)Goods.Tools, 100);
                return 0;
            case ArmOption.SellTools:
                n.Gold += bid(Goods.Tools, 100);
                u.Type = UnitType.Colonist;
                Market.RecordSale(Nation, (int)Goods.Tools, 100);
                return 0;
            case ArmOption.EquipHorses:
                u.Type = u.Type == UnitType.Soldier ? UnitType.Dragoon : UnitType.Scout;
                Market.RecordPurchase(Nation, (int)Goods.Horses, 50);
                n.Gold -= ask(Goods.Horses, 50);
                return SfxHorses;
            case ArmOption.SellHorses:
                n.Gold += bid(Goods.Horses, 50);
                u.Type = u.Type == UnitType.Dragoon ? UnitType.Soldier : UnitType.Colonist;
                Market.RecordSale(Nation, (int)Goods.Horses, 50);
                return 0;
            case ArmOption.Bless:
                u.Type = UnitType.Missionary;
                return SfxBless;
            case ArmOption.CancelMissionary:
                u.Type = UnitType.Colonist;
                return 0;
            default:
                return 0;
        }
    }

    // ------------------------------------------------------------------ ships (FUN_0006f63e, FUN_0006f278, FUN_0006fcaa)

    /// <summary>FUN_0006f63e choice 1: the ship moves to the front of the harbour (FUN_00023c68).</summary>
    public void ShipToFront(int ship) => Stacks.Move(ship, Unit(ship).X, Unit(ship).Y);

    /// <summary>
    /// FUN_0006f63e choice 3 "Unload all cargo": sells every hold from the last one down, skipping boycotted goods.
    /// Returns the sales and whether a boycott blocked something (→ SOMEBOYCOTT).
    /// </summary>
    public (List<(Goods Goods, EuropeMarket.SaleResult Sale)> Sales, bool Boycotted) UnloadAll(int ship)
    {
        var u = Unit(ship);
        var sales = new List<(Goods, EuropeMarket.SaleResult)>();
        bool boycotted = false;
        for (int slot = u.HoldCount - 1; slot >= 0; slot--)
        {
            if (slot >= u.HoldCount) continue;
            var g = u.GetCargoType(slot);
            if (Market.IsBoycotted(Nation, (int)g))
            {
                boycotted = true;
                continue;
            }
            var r = Market.Sell(ship, g);
            if (r.Sold) sales.Add((g, r));
        }
        return (sales, boycotted);
    }

    /// <summary>
    /// FUN_00037f94 (the 'U' key, mode 1): picks the hold to unload - the one of least value, where a hold is
    /// worth (bid &lt;&lt; 4) × amount, tools and muskets nothing and horses 1 × amount; ties keep the hold order
    /// (FUN_000136dc). Returns -1 when the ship carries nothing ("No cargo on board!").
    /// </summary>
    public int UnloadOneSlot(int ship)
    {
        var u = Unit(ship);
        int best = -1, bestValue = 0;
        for (int slot = 0; slot < u.HoldCount; slot++)
        {
            int g = (int)u.GetCargoType(slot);
            int value = g switch
            {
                (int)Goods.Muskets or (int)Goods.Tools => 0,
                (int)Goods.Horses => 1,
                _ => (short)((byte)Market.Bid(Nation, g) << 4),
            };
            value = (short)(value * u.CargoAmounts[slot]);
            if (best < 0 || value < bestValue) (best, bestValue) = (slot, value);
        }
        return best;
    }

    /// <summary>
    /// FUN_0006f278: moves goods from hold <paramref name="slot"/> of <paramref name="from"/> into
    /// <paramref name="to"/> (at most <paramref name="max"/>, the HOWMUCH3 answer). Returns the amount moved;
    /// 0 when the target has no room.
    /// </summary>
    public int Transfer(int from, int slot, int to, int max = UnitCargo.HoldCapacity)
    {
        var a = Unit(from);
        var b = Unit(to);
        if (from == to || slot < 0 || slot >= a.HoldCount) return 0;
        var g = a.GetCargoType(slot);
        if (UnitCargo.FreeSpace(Rules, b, g, out int room) == 0) return 0;
        int have = a.CargoAmounts[slot];
        int amount = Math.Min(Math.Min(have, room > 99 ? 100 : room), max);
        if (amount < 1) return 0;
        UnitCargo.Unload(a, slot, out _);
        if (have > amount) UnitCargo.Load(Rules, a, g, have - amount);
        UnitCargo.Load(Rules, b, g, amount);
        return amount;
    }

    /// <summary>
    /// FUN_0006fcaa (a ship dragged from one sailing list onto the other): the ship's orders are cleared and it
    /// turns (back) for the New World. As in the original, the units linked above it (+0x18) up to the next ship
    /// sail with it while they fit in its free holds; all go via the boarding tile to 0x7C + nation.
    /// </summary>
    public void TurnBack(int ship)
    {
        var s = Unit(ship);
        s.Orders = UnitOrders.None;
        int free = Rules.Units[(int)s.Type].Holds - s.HoldCount;
        for (int i = ship; i >= 0;)
        {
            var u = Unit(i);
            int up = u.Link18;
            if (i == ship)
                Stacks.Move(i, EuropeTiles.Boarding, EuropeTiles.Boarding);
            else
            {
                if (IsShip(u)) break;
                int size = (byte)Rules.Units[(int)u.Type].Size;
                if (size <= free)
                {
                    Stacks.Move(i, EuropeTiles.Boarding, EuropeTiles.Boarding);
                    free -= size;
                }
            }
            i = up;
        }
        Stacks.MoveStack(ship, Tile(EuropeTiles.ToAmerica), Tile(EuropeTiles.ToAmerica));
    }

    /// <summary>FUN_0006fcaa: a ship can be picked up in a sailing list unless it is flagged 0x80 in +0x04.</summary>
    public bool CanTurnBack(int ship)
    {
        var u = Unit(ship);
        return IsShip(u) && ((u.Byte04 & 0x80) == 0 || u.Type == UnitType.Artillery);
    }
}
