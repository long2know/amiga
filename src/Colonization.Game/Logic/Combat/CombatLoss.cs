using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Units;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Combat;

public sealed partial class CombatEngine
{
    /// <summary>
    /// FUN_00051d34(stack, attacker, visible): every unit of the stack is lost (<see cref="LoseUnit"/>); the walk
    /// adjusts its indices for units deleted from the table.
    /// </summary>
    public void LoseStack(int unit, int attacker, bool visible)
    {
        for (int u = Stacks.Head(unit); u >= 0;)
        {
            int next = Stacks.Next(u);
            if (LoseUnit(u, attacker, visible))
            {
                if (u < next) next--;
                if (u < attacker) attacker--;
            }
            u = next;
        }
    }

    /// <summary>
    /// FUN_0005104a(unit, attacker, visible): the loser of a fight. A colonist, treasure or wagon train beaten on land
    /// by a European soldier is captured; soldiers and dragoons are demoted; artillery is damaged then destroyed; a
    /// ship beaten by a ship loses its cargo to the winner, then is damaged (sent for repair to the nearest drydock or
    /// Europe) or sunk. <paramref name="attacker"/> -1 is a native raid on a ship in port (treated as a privateer).
    /// Returns true when the unit was deleted.
    /// </summary>
    public bool LoseUnit(int unit, int attacker, bool visible)
    {
        if (unit >= 300) return false;
        var def = U(unit);
        int defN = OwnerOf(def);
        int attType, attN = 0;
        bool water = false, capture;
        int ax = 0, ay = 0;
        bool shipLost = false;
        OwnerOfAttacker = attacker >= 0 ? OwnerOf(attacker) : -1;
        if (attacker < 0)
        {
            attType = (int)UnitType.Privateer;
            capture = false;
        }
        else
        {
            var att = U(attacker);
            attN = OwnerOf(att);
            attType = (int)att.Type;
            capture = def.Type is UnitType.Treasure or UnitType.Colonist or UnitType.WagonTrain;
            ax = att.X;
            ay = att.Y;
            if (Map.InBounds(ax, ay)) water = Map.IsWater(ax, ay);
            if (Map.InBounds(def.X, def.Y)) water |= Map.IsWater(def.X, def.Y);
        }

        if (defN >= 4 && ((def.Byte04 & 0x10) != 0 || Rnd.Next(0, 1) != 0))
        {
            // The tribe recovers the lost brave's muskets and horses.
            var tribe = St.Tribes[defN - 4];
            if (def.Type is UnitType.ArmedBraves or UnitType.MountedWarriors) tribe.Bytes00[7]++;
            if (def.Type is UnitType.MountedBraves or UnitType.MountedWarriors) tribe.Words0A[0] += 25;
        }

        if (attacker >= 0)
        {
            if (AttackOf(attType) == 0) capture = false;
            if (IsShip(attType) || water) capture = false;
            // (The galleon treasure-hold check at 0x51218 is unreachable: capture already requires dry land.)
            if (capture && attN < 4)
            {
                Stacks.Remove(unit);
                def.Owner = (Nation)attN;                                       // FUN_00024766
                Stacks.Place(unit, ax, ay);
                def.Orders = 0;
                if (visible)
                {
                    var m = Info(null!, attN, unit).S(0, Adj(defN)).S(1, Adj(attN)).N(0, (int)def.Specialty * 100);
                    string key = def.Type switch
                    {
                        UnitType.Treasure => "LOOTCAPTURE",
                        UnitType.WagonTrain => "WAGONCAPTURE",
                        _ => "COLONISTCAPTURE",
                    };
                    if (def.Type == UnitType.Colonist && def.Specialty == Job.Soldier)
                    {
                        def.Specialty = Job.NotApplicable;
                        key = "COLONISTCAPTURE2";
                    }
                    ShowKey(m, key, attN, defN);
                }
                if (water) def.Orders = (UnitOrders)1;
                return false;
            }
        }

        if (!IsShip(def.Type) && !water)
        {
            int to = def.Type switch
            {
                UnitType.Dragoon => 1,
                UnitType.Soldier => 0,
                UnitType.ContinentalArmy => 0,
                UnitType.ContinentalCavalry => 9,
                UnitType.Cavalry => 6,
                _ => -1,
            };
            if (to >= 0)
            {
                if (to == 0 && def.Specialty == Job.Missionary) to = 3;
                if (visible)
                    ShowKey(Info(null!, defN, unit).S(0, Adj(defN)).S(1, NameOf((int)def.Type)).S(2, NameOf(to)),
                        "DEMOTE", attN, defN);
                def.Type = (UnitType)to;
                return false;
            }
            if (def.Type == UnitType.Artillery)
            {
                if ((def.Byte04 & 0x80) == 0)
                {
                    if (visible)
                        ShowKey(Info(null!, defN, unit).S(0, Adj(defN)).S(1, NameOf((int)def.Type)), "ARTILLERY", attN, defN);
                    def.Byte04 |= 0x80;
                    return false;
                }
                if (visible)
                    ShowKey(Info(null!, defN, unit).S(0, Adj(defN)).S(1, NameOf((int)def.Type)), "ARTILLERY2", attN, defN);
            }
        }

        if (attacker >= 0 && IsShip(def.Type) && IsShip(U(attacker).Type))
            CaptureCargo(unit, attacker, visible);

        bool damaged = false;
        if (IsShip(def.Type))
        {
            damaged = true;
            shipLost = true;
            int pursuit = PursuitOf(attType);
            if (pursuit != 0)
            {
                int evade = EvadeOf((int)def.Type);
                if (Rnd.Next(1, pursuit + evade) > evade) damaged = false;
            }
            damaged = ShipSurvives(def, defN, attType, damaged);
            if (attacker < 0) damaged = true;
            if (!damaged)
            {
                var r = St.Reports;
                r.PerNation806AC[4][defN] -= (byte)HoldsOf((int)def.Type);
                r.Data806D8[defN * 19 + (int)def.Type]--;
                if (AttackOf((int)def.Type) != 0) r.Data806CC[defN]--;
            }
        }

        if (damaged && SendForRepair(unit, attacker, attType, defN, visible)) return false;

        if (shipLost && visible)
        {
            Sfx(0x57, attN, defN);                                             // 0x51b88
            if (IsHuman(defN)) Cue(CombatCueKind.QuietMood, 1, defN);          // FUN_0003952e(1)
            if (IsHuman(attN)) Cue(CombatCueKind.QuietMood, 4, attN);          // FUN_0003952e(4)
            ShowKey(Info(null!, defN, unit).S(0, Adj(defN)).S(1, NameOf((int)def.Type)).S(2, Adj(attN))
                .S(3, NameOf(attType)), "SHIPSUNK", attN, defN);
        }

        if ((def.Byte04 & 0x40) != 0) RefundTax(def, defN);
        Shared.Delete(unit);                                                    // FUN_000241ba
        _result.UnitsLost++;
        return true;
    }

    /// <summary>0x51706..0x518b8: whether a beaten ship is damaged (true) rather than sunk.</summary>
    private bool ShipSurvives(Unit def, int defN, int attType, bool damaged)
    {
        if (defN >= 4) return damaged;
        var r = St.Reports;
        int type = (int)def.Type;
        int colonies = r.ColoniesPerNation[defN];
        if (AttackOf(type) != 0)
        {
            if (!Declared)
            {
                int count = r.Data806D8[defN * 19 + type];
                if (count > colonies || r.Data806CC[defN] > 8) damaged = false;
                if (type == (int)UnitType.Frigate && attType == (int)UnitType.Frigate && OwnerOfAttacker >= 0
                    && OwnerOfAttacker < 4 && r.Data806D8[OwnerOfAttacker * 19 + 17] < (byte)count)
                    damaged = false;
                if (count < 2 && colonies != 0) damaged = true;
            }
        }
        else
        {
            int frigates = r.Data806D8[defN * 19 + 17] * HoldsOf((int)UnitType.Frigate);
            int privateers = r.Data806D8[defN * 19 + 16];
            int spare = r.PerNation806AC[4][defN] - frigates - privateers - HoldsOf(type);
            if (r.PerNation806AC[5][defN] - r.Data806CC[defN] > 8) damaged = false;
            if (type == (int)UnitType.Caravel && H.Turn >= 80) damaged = false;
            if (spare < Math.Clamp(r.PerNation806AC[2][defN] >> 2, 3, 6)) damaged = true;
        }
        if (Declared && RefNation == defN && type == (int)UnitType.ManOWar && r.Data806D8[defN * 19 + 18] < 2)
            damaged = true;
        return damaged;
    }

    /// <summary>Nation of the attacker of the current <see cref="LoseUnit"/> call (the frigate duel test).</summary>
    private int OwnerOfAttacker { get; set; } = -1;

    /// <summary>
    /// 0x51916..0x51b30: sends a damaged ship to the nearest own colony with a drydock, else to Europe. A rebel
    /// human player has no Europe to go to: the ship sinks (returns false).
    /// </summary>
    private bool SendForRepair(int unit, int attacker, int attType, int defN, bool visible)
    {
        var def = U(unit);
        int best = 9999, idx = 999, tx = 0, ty = 0;
        for (int i = 0; i < H.ColonyCount && i < St.Colonies.Count; i++)
        {
            var c = St.Colonies[i];
            if ((int)c.Owner != defN || !ColonyContext.Has(c, (int)Building.Drydock)) continue;
            int d = PathFinder.Distance(def.X, def.Y, c.X, c.Y);
            if (d > best || d == 0) continue;
            best = d;
            idx = i;
            tx = c.X;
            ty = c.Y;
        }
        string place;
        if (idx == 999)
        {
            tx = ty = defN + 0x78;
            if (Declared && H.HumanNation == defN) return false;
            int port = RefNation == defN ? H.HumanNation : defN;
            place = port >= 0 && port < Rules.Nations.Count ? Rules.Nations[port].HomePort : "";
        }
        else place = St.Colonies[idx].Name;

        def.Byte04 |= 0x80;
        def.Byte16 = 0;
        def.HoldCount = 0;
        def.Orders = 0;
        if (defN < 4)
        {
            def.DestX = St.Nations[defN].EntryX;
            def.DestY = St.Nations[defN].EntryY;
        }
        int strength = DefenseOf(attType);
        // DEVIATION: a raid (attacker -1) reads the record before the unit table in the original; it counts as a ship.
        if (attacker >= 0 && !IsShip(U(attacker).Type)) strength *= 2;
        int own = DefenseOf((int)def.Type);
        if (strength < own) def.Byte16 = (byte)(own - strength);
        if (def.Type == UnitType.Frigate) def.Byte16 = Math.Max(def.Byte16, (byte)4);
        if (def.Type == UnitType.ManOWar) def.Byte16 = Math.Max(def.Byte16, (byte)8);
        Stacks.Remove(unit);
        Stacks.Place(unit, tx, ty);
        if (visible)
            ShowKey(Info(null!, defN, unit).S(0, Adj(defN)).S(1, NameOf((int)def.Type)).S(2, place), "SHIPDAMAGE",
                attacker >= 0 ? OwnerOf(attacker) : -1, defN);
        _result.ShipDamaged = true;
        return true;
    }

    /// <summary>
    /// 0x51bfa: a unit paid for with a tax concession (+4 bit 0x40) gives the concession back: the tax rate drops by
    /// the Europe offer's +2 byte (artillery, offer 0, is excluded by the original's "&gt; 0" test).
    /// </summary>
    private void RefundTax(Unit def, int defN)
    {
        int offer = -1;
        for (int i = 0; offer < 0 && i < 6 && i < Rules.EuropeOffers.Count; i++)
            if (Rules.EuropeOffers[i].UnitType == (sbyte)def.Type) offer = i;
        if (offer <= 0 || defN >= 4) return;
        var n = St.Nations[defN];
        int d = Math.Min(Rules.EuropeOffers[offer].Byte2, (sbyte)n.TaxRate);
        if (d <= 0) return;
        n.TaxRate = (byte)(n.TaxRate - d);
        // The original fills STRING0..NUMBER1 for a human here but shows no message.
    }

    /// <summary>0x5153a..0x51656: the winning ship takes cargo slots while it has a free hold (CARGOCAPTURE).</summary>
    private void CaptureCargo(int unit, int attacker, bool visible)
    {
        var def = U(unit);
        var att = U(attacker);
        int defN = OwnerOf(def), attN = OwnerOf(att);
        if (visible) Sfx(0x4D, attN, defN);                                    // 0x51576
        while (Stacks.FreeHolds(attacker, 1, true) != 0)
        {
            int slot = PickCargo(unit, attacker);
            if (slot < 0) break;
            int amount = UnitCargo.Unload(def, slot, out var goods);           // FUN_000503b4
            CargoAmount = amount;
            UnitCargo.Load(Rules, att, goods, amount);                         // FUN_000502ec
            if (visible && CargoChoice)
                ShowKey(Info(null!, attN, attacker).N(0, amount).S(0, Adj(defN)).S(1, GoodsName((int)goods))
                    .S(2, Adj(attN)).S(3, NameOf((int)att.Type)), "CARGOCAPTURE", attN, defN);
            _result.CargoCaptured += amount;
        }
        def.HoldCount = 0;
    }

    /// <summary>
    /// FUN_00050e78(ship, winner): the cargo slot taken from a beaten ship. Slot 0 when everything fits; otherwise a
    /// human winner picks (PICKACARGO; the title line cancels) and a computer winner takes the most valuable slot
    /// (amount × Europe sale price 0x827A8). -1 when there is nothing to take.
    /// </summary>
    public int PickCargo(int unit, int winner)
    {
        var ship = U(unit);
        int n = OwnerOf(winner);
        CargoChoice = false;
        int count = ship.HoldCount;
        if (count == 0) return -1;
        CargoChoice = true;
        if (Stacks.FreeHolds(winner, 1, true) >= count) return 0;
        if (IsHuman(n))
        {
            var m = new GameMessage(GameMessageKind.Question, "PICKACARGO", n) { Unit = unit };
            for (int i = 0; i < count; i++)
                m.Options.Add($"{ship.CargoAmounts[i]} {GoodsName((int)ship.GetCargoType(i))}");
            int answer = _s.Ask(m);
            if (answer < 1) return 0;
            if (answer > count) return -1;
            CargoChoice = false;
            return answer - 1;
        }
        // FUN_000136dc sorts the values ascending; the last entry wins.
        // DEVIATION: equal values keep their slot order (the original sort's tie order is unverified).
        int best = 0, bestValue = int.MinValue;
        for (int i = 0; i < count; i++)
        {
            int v = (short)(ship.CargoAmounts[i] * (byte)_s.Market.SellPrice(n, (int)ship.GetCargoType(i)));
            if (v >= bestValue)
            {
                bestValue = v;
                best = i;
            }
        }
        return best;
    }

    // ---- promotion --------------------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_00052674: the specialty after a promotion: veteran soldier (21) by default, continental (-1) for a veteran
    /// after the declaration, criminal (26) → servant (25) → n/a (28), a convert (27) stays.
    /// </summary>
    public int NextSpecialty(int spec)
    {
        int r = (int)Job.Soldier;
        if (Declared && spec == (int)Job.Soldier) r = -1;
        if (spec == (int)Job.Criminal) r = (int)Job.IndenturedServant;
        if (spec == (int)Job.IndenturedServant) r = (int)Job.NotApplicable;
        if (spec == (int)Job.Convert) r = (int)Job.Convert;
        return r;
    }

    /// <summary>
    /// FUN_000526ae(unit, own strength, opponent strength): a winning soldier or dragoon may be promoted. Experts other
    /// than veterans never are; veterans only become continentals after the declaration once the human nation has
    /// the +0 flag 8. With George Washington (father 11) promotion is certain, else the chance is
    /// opp / (own + opp ± difficulty). Returns true when the unit changed.
    /// </summary>
    public bool Promote(int unit, int own, int opp)
    {
        var u = U(unit);
        if (u.Type is not (UnitType.Soldier or UnitType.Dragoon)) return false;
        int spec = (int)u.Specialty;
        if (spec == (int)Job.Soldier)
        {
            if (!Declared) return false;
            if (H.HumanNation is < 0 or >= 4 || (St.Nations[H.HumanNation].Flags & 8) == 0) return false;
        }
        else if (ColonyTables.IsExpert(spec)) return false;
        int n = OwnerOf(u);
        int d = (IsHuman(n) ? Diff : -Diff) + opp + own;
        if (spec == (int)Job.Criminal) d -= 10;
        if (spec == (int)Job.IndenturedServant) d -= 5;
        if (!Natives.HasFather(n, FoundingFather.GeorgeWashington))
        {
            int r = Rnd.Next(1, d);
            if (opp < r) return false;
        }
        int next = NextSpecialty(spec);
        if (next == spec) return false;
        if (next < 0)
        {
            if (n > 3 || !IsHuman(n)) return false;
            u.Type = u.Type == UnitType.Soldier ? UnitType.ContinentalArmy : UnitType.ContinentalCavalry;
        }
        else u.Specialty = (Job)next;
        if (IsHuman(n))
        {
            var m = Info(null!, n, unit).S(0, NameOf((int)u.Type));
            if (next < 0) ShowKey(m, "CONTINENTAL", n, -1);
            else if (next == (int)Job.Soldier) ShowKey(m, "VETERAN", n, -1);
            else ShowKey(m.S(1, JobName(spec)).S(2, JobName(next)), "VALOR", n, -1);
        }
        return true;
    }
}
