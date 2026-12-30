using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Ai;

/// <summary>
/// hunk83 FUN_0004ba2e(n): the computer player's business in Europe, run once per turn by FUN_0004cc12 before the
/// units move. Gives the difficulty income cheat, buys warships / merchantmen / artillery, recruits colonists,
/// equips colonists on the docks as soldiers, dragoons, pioneers or missionaries (by rewriting the unit type, as
/// the original does), recruits and equips extra soldiers when there is room aboard, then unloads every ship on
/// the docks (muskets and horses go into the nation's stores +0x49 / +0x4A, everything else is sold), loads the
/// goods colonies want and sends it to the New World.
/// </summary>
public static class AiEurope
{
    private const int Muskets = (int)Goods.Muskets, Horses = (int)Goods.Horses, Tools = (int)Goods.Tools;
    private const int VeteranSoldier = 0x15;

    /// <summary>
    /// FUN_0004b96c(offer): buys @EUROPE offer <paramref name="offer"/> (0x80502 + offer*6: unit type +1, price +4)
    /// at its base price (artillery surcharge ignored) onto the docks, with the nation's entry point as destination
    /// and orders 1 (sentry) for land units, 0 for ships. FUN_0004b968 (always 1) guards it. Returns true when bought.
    /// The second pushed word of every call (0x64, 0x23, 0x32, 0x14, 0x1E) is not read.
    /// </summary>
    public static bool BuyOffer(AiContext c, int n, int offer)
    {
        var o = c.Rules.EuropeOffers[offer];
        var nat = c.Nation(n);
        if (nat.Gold < o.Price) return false;
        int dock = EuropeTiles.Docks + n;
        int u = c.Shared.Create(c.Rules, (UnitType)o.UnitType, n, dock, dock);
        if (u < 0) return false;
        var unit = c.Unit(u);
        unit.DestX = nat.EntryX;
        unit.DestY = nat.EntryY;
        unit.Orders = AiContext.IsShip(unit.Type) ? UnitOrders.None : (UnitOrders)1;
        nat.Gold -= o.Price;
        return true;
    }

    /// <summary>
    /// The difficulty income cheat at the top of FUN_0004ba2e: ((year − 1500) / 50 + colonies), 0 before turn 20,
    /// doubled after 1699, × difficulty (× 1.5 more at 3, × 2 more at 4), × 4.
    /// </summary>
    public static int CheatIncome(AiContext c, int n)
    {
        var h = c.Header;
        short s = (short)((short)(h.Year - 1500) / 50 + c.Reports.ColoniesPerNation[n]);
        if (h.Turn < 20) s = 0;
        if (h.Year > 1699) s = (short)(s * 2);
        int diff = c.Difficulty;
        s = (short)(s * diff);
        if (diff == 3) s = (short)((s >> 1) + s);
        if (diff == 4) s = (short)(s * 2);
        return (short)(s << 2);
    }

    /// <summary>
    /// Recruit price used by the computer (0x4C05C / 0x4C6AC): base = 20 × (recruit counter +0x06 + 7 − d)
    /// minus base × crosses (+0x2E) / (threshold +0x30 + 1) (FUN_000114c8 multiply, FUN_00011404 divide).
    /// d is the difficulty for the plain recruit and difficulty / 2 when recruiting soldiers.
    /// </summary>
    public static int RecruitPrice(AiContext c, int n, int d)
    {
        var nat = c.Nation(n);
        short b = (short)((nat.Bytes02[4] + 7 - d) * 20);
        int div = nat.Word30 + 1;
        int q = div == 0 ? 0 : b * nat.Word2E / div;
        return (short)(b - q);
    }

    private static int Ask(AiContext c, int n, int g) => c.Market.AskPrice(n, g);

    private static int Report806D8(AiContext c, int n, int k) => c.Reports.Data806D8[n * 0x13 + k];

    /// <summary>
    /// The expert swap of FUN_0004ba2e: an expert equipped as a soldier hands his specialty to the first
    /// non-expert slot of the recruit pool and takes that slot's job (0x1C when every slot holds an expert).
    /// </summary>
    private static void SwapExpertIntoPool(NationState nat, Unit u)
    {
        if (!ColonyTables.IsExpert((int)u.Specialty)) return;
        byte job = 0x1C;
        for (int k = 0; k < 3; k++)
        {
            if (!ColonyTables.IsExpert(nat.Bytes02[k]))
            {
                job = nat.Bytes02[k];
                nat.Bytes02[k] = (byte)u.Specialty;
                break;
            }
        }
        u.Specialty = (Job)job;
    }

    /// <summary>FUN_0004ba2e(n).</summary>
    public static void Run(AiContext c, int n)
    {
        var s = c.Ai;
        var h = c.Header;
        var r = c.Reports;
        var nat = c.Nation(n);
        var rnd = c.Random;
        int dock = EuropeTiles.Docks + n;
        bool gameFlag = (h.GameFlags & 1) != 0;
        int diff = c.Difficulty;
        int colonies = r.ColoniesPerNation[n];
        int turn = h.Turn;

        bool bought = false, armed = false, hasBuilding13 = false, sentFull = false;
        int pioneerFlag = 0;

        nat.Gold += CheatIncome(c, n);

        for (int i = 0; i < h.ColonyCount && !hasBuilding13; i++)
        {
            var col = c.Colony(i);
            if ((int)col.Owner == n && ColonyContext.Has(col, 0xD)) hasBuilding13 = true;
        }

        // 0x4BAFC..0x4BB46: after the declaration one man-o-war (type 0x12) back in the nation's docks is taken
        // off the map and returned to the royal force (RF[2]), so the REF can ship its remaining troops.
        if (gameFlag)
        {
            for (int u = c.Shared.Top(dock, dock); u >= 0; u = c.Shared.Next(u))
            {
                var unit = c.Unit(u);
                if ((unit.NationByte & 0x0F) == n && unit.Type == UnitType.ManOWar)
                {
                    c.Natives.DeleteUnit(u);
                    h.RoyalForce[2]++;
                    break;
                }
            }
        }

        int fleets = 0;
        for (int k = 0; k < 4; k++)
            if (k != n) fleets += Report806D8(c, k, 0x11) * 4 + Report806D8(c, k, 0x10);
        fleets = (short)fleets >> 2;
        if (gameFlag) fleets = 0;

        int human = h.HumanNation;
        bool needFrigate = !(((s.ThreatenedColonies == 0 && s.PrivateerThreatened == 0) || fleets == 0
                              || (s.ThreatenedColonies < colonies >> 1 && s.ThreatenedPopulation < r.PerNation806AC[1][n] >> 1
                                  && (turn < 201 || nat.Gold < 2000)))
                             || Report806D8(c, n, 0x11) != 0 || Report806D8(c, human, 0x11) == 0);
        bool needPrivateer = !(((s.ThreatenedColonies == 0 && s.PrivateerThreatened == 0) || fleets == 0 || needFrigate
                                || (s.PrivateerThreatened < colonies >> 1 && s.PrivateerPopulation < r.PerNation806AC[1][n] >> 1
                                    && (turn < 101 || nat.Gold < 1000)))
                               || Report806D8(c, n, 0x10) > 1 || Report806D8(c, human, 0x10) == 0);

        int ships = r.PerNation806AC[5][n];
        if (ships == 0 && nat.Gold < c.Rules.EuropeOffers[1].Price) nat.Gold = c.Rules.EuropeOffers[1].Price;
        if (needPrivateer && nat.Gold < c.Rules.EuropeOffers[4].Price) nat.Gold = c.Rules.EuropeOffers[4].Price;
        if (needFrigate && nat.Gold < c.Rules.EuropeOffers[5].Price) nat.Gold = c.Rules.EuropeOffers[5].Price;

        int maxArmed = 0, countMax = 0;
        for (int k = 0; k < 4; k++) if (r.Data806CC[k] >= maxArmed) maxArmed = r.Data806CC[k];
        for (int k = 0; k < 4; k++) if (r.Data806CC[k] == maxArmed) countMax++;
        bool wantWarship = needFrigate || r.Data806CC[n] < maxArmed || countMax > 1;

        int holds = r.PerNation806AC[4][n];
        int half = r.PerNation806AC[2][n] >> 1;
        bool shortOfHolds = holds <= (byte)((short)(half + colonies * 2) >> 1) && !gameFlag;

        // sVar6 still holds half the colonists when no purchase is attempted, so the docks are then handled
        // whenever that is non-zero (quirk of the original register reuse).
        bool got = half != 0;
        if (!gameFlag && holds <= colonies + half)
        {
            got = false;
            if (needFrigate) got = BuyOffer(c, n, 5);
            if (!got && needFrigate) return;
            if (needPrivateer) got = BuyOffer(c, n, 4);
            if (!got && needPrivateer) return;
            if (!got && r.Data806CC[n] < 8 && rnd.Next(0, 1) != 0 && wantWarship) got = BuyOffer(c, n, 5);
            if (!got && rnd.Next(0, 3) != 0) got = BuyOffer(c, n, 3);
            if (!got && rnd.Next(0, 1) == 0 && holds < 12) got = BuyOffer(c, n, 2);
            if (!got && holds < 3) got = BuyOffer(c, n, 1);
            if (!got && r.Data806CC[n] < 4 && rnd.Next(0, 3) == 0 && wantWarship && !shortOfHolds) got = BuyOffer(c, n, 4);
        }
        if (!got && ships == 0) return;

        int head = c.Shared.Top(dock, dock);
        int artillery = c.StackCount(head, 12);
        if (artillery == 0 && !gameFlag && s.WantedGoods[Muskets] > 0 && rnd.Next(0, 3) == 0 && !shortOfHolds && holds > 4)
        {
            BuyOffer(c, n, 0);
            head = c.Shared.Top(dock, dock);
            artillery = c.StackCount(head, 12);
        }
        int demand = AiAssessment.ColonyDemand(c, n);
        bool landUnits = false;
        foreach (int u in c.Shared.UnitsAt(dock, dock))
            if (!AiContext.IsShip(c.Unit(u).Type)) landUnits = true;

        bool thirdTurn = turn % 3 == 0;
        // The original then reads +0x04 bit 5 of unit -1 (the loop index ends at -1): the byte before the unit
        // table, taken as 0 here.
        const bool unitBit = false;
        bool haveColonies = colonies != 0;
        bool busy = haveColonies && (unitBit || thirdTurn);

        int price8 = 0;   // sStack_8: uninitialised in the original unless the recruit below is considered.
        if (!gameFlag && !landUnits && !shortOfHolds
            && (!haveColonies || (!unitBit && !thirdTurn && colonies >> 1 <= (sbyte)s.GrowingColonies[n] - r.PerNation806AC[0][n])))
        {
            price8 = RecruitPrice(c, n, diff);
            int extra = r.PerNation806AC[2][n] * 60 - turn * 2;
            if (extra < 0) extra = 0;
            if ((short)(price8 + extra) <= nat.Gold)
            {
                nat.Gold -= price8;
                int k = rnd.Next(0, 2);
                if (c.Docks.CreateEuropeUnit(n, (Job)nat.Bytes02[k]) >= 0)
                    nat.Bytes02[k] = (byte)c.Docks.GenerateRecruit(n, false);
            }
        }

        // Two passes over the docks: non-experts first, then experts.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int u = c.Shared.Top(dock, dock); u >= 0; u = c.Shared.Next(u))
            {
                int startDemand = demand;
                var unit = c.Unit(u);
                if (gameFlag || ColonyTables.JobOfUnitType((int)unit.Type) < 0) continue;
                bool expert = ColonyTables.IsExpert((int)unit.Specialty);
                if (expert != (pass != 0)) continue;

                if (unit.Type == UnitType.Pioneer) pioneerFlag |= demand;
                if (unit.Type == UnitType.Colonist && (!haveColonies || (!unitBit && !thirdTurn)))
                {
                    int e = ColonyTables.IsExpert((int)unit.Specialty) ? 1 : 0;
                    if ((s.WantedGoods[Muskets] > 0 && rnd.Next(0, e + 1) == 0)
                        || (demand != 0 && rnd.Next(0, e + 2) == 0 && turn > 99))
                    {
                        int price = (short)(Ask(c, n, Muskets) * 50);
                        if (nat.Byte49 != 0) price = 0;
                        if (price <= nat.Gold && !shortOfHolds)
                        {
                            if (nat.Byte49 == 0) c.Market.RecordPurchase(n, Muskets, 50);
                            else nat.Byte49--;
                            nat.Gold -= price;
                            unit.Type = UnitType.Soldier;
                            SwapExpertIntoPool(nat, unit);
                            demand = 0;
                            armed = true;
                            s.WantedGoods[Muskets]--;
                            if (hasBuilding13
                                && rnd.Next(0, Report806D8(c, n, 4) + Report806D8(c, n, 1)) <= r.Data806D0[n])
                                unit.Specialty = (Job)VeteranSoldier;
                            price = (short)(Ask(c, n, Horses) * 50);
                            bool buyHorses = (ushort)nat.Word4A < 50;
                            if (!buyHorses) price = 0;
                            if (price <= nat.Gold)
                            {
                                nat.Gold -= price;
                                unit.Type = UnitType.Dragoon;
                                if (buyHorses) c.Market.RecordPurchase(n, Horses, 50);
                                else nat.Word4A -= 50;
                            }
                            continue;
                        }
                    }
                    int pioneers = Report806D8(c, n, 2);
                    if (unit.Type == UnitType.Colonist && (short)demand > pioneers && rnd.Next(0, 2) == 0 && pioneerFlag == 0)
                    {
                        if ((turn < 100 || pioneers < rnd.Next(0, 2))
                            && (!ColonyTables.IsExpert((int)unit.Specialty) || rnd.Next(0, 4) == 0))
                        {
                            int price = (short)(Ask(c, n, Tools) * 100);
                            if (nat.Gold >= price)
                            {
                                nat.Gold -= price;
                                c.Market.RecordPurchase(n, Tools, 100);
                                unit.Type = UnitType.Pioneer;
                                demand = 0;
                                armed = true;
                                s.WantedGoods[Tools]--;
                                pioneerFlag = startDemand;
                                continue;
                            }
                        }
                        else continue;
                    }
                }
                // LAB_0004c4a2: one missionary every seventh turn after turn 50 while the nation has none.
                if (unit.Type == UnitType.Colonist && Report806D8(c, n, 3) == 0 && turn > 50
                    && (turn < 200 || rnd.Next(0, 3) == 0) && turn % 7 == 0
                    && (!ColonyTables.IsExpert((int)unit.Specialty) || rnd.Next(0, 7) == 0))
                {
                    unit.Type = UnitType.Missionary;
                    r.Data806D8[n * 0x13 + 3]++;
                }
            }
        }

        int maxHold = 0;
        int soldiers = c.StackCount(head, 4);
        if (gameFlag) soldiers += c.StackCount(head, 12);
        if (soldiers != 0 && !shortOfHolds && (!haveColonies || (!unitBit && !thirdTurn && !gameFlag)))
        {
            maxHold = c.StackCount(head, 14);
            int room = (short)(maxHold - soldiers);
            if (turn > 80)
            {
                while (nat.Byte49 + 1 < (ushort)nat.Word4A / 50) { nat.Word4A -= 50; nat.Byte49++; }
                while ((ushort)nat.Word4A / 50 + 1 < nat.Byte49) { nat.Byte49--; nat.Word4A += 50; }
            }
            if (artillery == 0 && maxHold > 5)
            {
                if (turn > 39) price8 = 1000 - 100 * diff;
                if (nat.Byte48 != 0) { nat.Byte48--; price8 = 0; }
                if (price8 <= nat.Gold && c.Shared.Create(c.Rules, UnitType.Artillery, n, dock, dock) >= 0)
                {
                    room--;
                    nat.Gold -= price8;
                }
            }
            bool recruited;
            do
            {
                recruited = false;
                int price = RecruitPrice(c, n, diff >> 1);
                if (nat.Byte49 == 0) price = (short)(Ask(c, n, Muskets) * 50 + price);
                if (turn > 99) price = (short)(price - (short)(price * 10 * diff) / 100);
                if (price > nat.Gold) break;
                int k = rnd.Next(0, 2);
                int u = c.Docks.CreateEuropeUnit(n, (Job)nat.Bytes02[k]);
                if (u < 0) break;
                var unit = c.Unit(u);
                if (unit.Type is UnitType.Soldier or UnitType.Dragoon)
                {
                    if (nat.Byte49 == 0)
                    {
                        price = (short)(price - Ask(c, n, Muskets) * 50);
                        c.Market.RecordSale(n, Muskets, 50);
                    }
                    else nat.Byte49++;
                }
                else if (unit.Type == UnitType.Pioneer)
                {
                    price = (short)(price - c.Market.SellPrice(n, Tools) * 100);
                    c.Market.RecordSale(n, Tools, 100);
                }
                else if (unit.Type == UnitType.Scout) unit.Type = UnitType.Dragoon;
                if (unit.Type != UnitType.Dragoon)
                {
                    unit.Type = UnitType.Soldier;
                    SwapExpertIntoPool(nat, unit);
                }
                nat.Gold -= price;
                if (nat.Byte49 == 0) c.Market.RecordPurchase(n, Muskets, 50);
                else nat.Byte49--;
                if (hasBuilding13 && (byte)unit.Specialty != VeteranSoldier
                    && rnd.Next(0, Report806D8(c, n, 4) + Report806D8(c, n, 1)) <= r.Data806D0[n])
                    unit.Specialty = (Job)VeteranSoldier;
                int ask = Ask(c, n, Horses);
                int horses = (short)(ask * 50);
                if (turn > 99) horses = (short)(horses - (short)(ask * 500 * diff) / 100);
                if ((ushort)nat.Word4A > 49) horses = 0;
                if (horses <= nat.Gold) nat.Gold -= horses;
                unit.Type = UnitType.Dragoon;
                if ((ushort)nat.Word4A < 50) c.Market.RecordPurchase(n, Horses, 50);
                else nat.Word4A -= 50;
                nat.Bytes02[k] = (byte)c.Docks.GenerateRecruit(n, false);
                recruited = true;
                room -= (byte)c.TypeInfo(UnitType.Dragoon).Size;
                sentFull = true;
            } while (recruited && room >= 1);
        }

        // Ships on the docks: unload, reload with wanted goods and sail.
        int threshold = s.UnitsInEurope[n] + ((turn & 1) != 0 ? 1 : 0);
        bool any;
        do
        {
            any = false;
            for (int u = c.Shared.Top(dock, dock); !any && u >= 0; u = c.Shared.Next(u))
            {
                var ship = c.Unit(u);
                int t = (int)ship.Type;
                if (((ship.Byte04 & 0x80) != 0 && t != 11) || t <= 0xC || t >= 0x13) continue;
                ship.Home = 0xFF;
                while (ship.HoldCount != 0)
                {
                    var g = ship.GetCargoType(0);
                    if (g == Goods.Muskets)
                    {
                        int amount = ship.CargoAmounts[0];
                        s.Amount82704 = (short)((short)(amount + 0x31) / 0x32);
                        nat.Byte49 = (byte)(nat.Byte49 + s.Amount82704);
                        UnitCargo.Unload(ship, 0, out _);
                    }
                    else if (g == Goods.Horses)
                    {
                        UnitCargo.Unload(ship, 0, out _);
                        nat.Word4A = (short)(nat.Word4A + s.Amount82704);
                    }
                    else if (!c.Market.SellSlot(u, 0, 100).Sold)
                        UnitCargo.Unload(ship, 0, out _);
                }
                byte shipHolds = (byte)c.TypeInfo(ship.Type).Holds;
                if (!sentFull || shipHolds != (byte)maxHold)
                {
                    for (int g = 15; g >= 0 && shipHolds != ship.HoldCount && !shortOfHolds && colonies != 0; g--)
                    {
                        if (((sbyte)threshold <= s.WantedGoods[g] || busy)
                            && ((!armed && pioneerFlag == 0) || shipHolds - ship.HoldCount > 2 || busy))
                        {
                            if ((short)(s.Amount82704 * Ask(c, n, g)) <= nat.Gold)
                            {
                                c.Market.Buy(u, (Goods)g, 100);
                                s.WantedGoods[g]--;
                            }
                        }
                    }
                }
                else sentFull = false;
                c.Transit.SailToAmerica(u);
                any = true;
            }
        } while (any);
    }
}
