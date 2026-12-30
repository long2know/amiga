using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Logic.Units;
using Colonization.Game.State;
using Colonization.Game.World;
using MapStacks = Colonization.Game.Logic.Units.UnitStacks;

namespace Colonization.Game.Logic.Combat;

public sealed partial class CombatEngine
{
    /// <summary>The last result of <see cref="Resolve"/> (or of the raid/fort fire it was part of).</summary>
    public CombatResult Last => _result;

    /// <summary>
    /// FUN_00050d28(stack, attacker): the unit of the stack that defends: the highest
    /// (defence &lt;&lt; 8) + 255 − own attack value; artillery outside a colony counts 1/8 unless fortified,
    /// inside a colony double against natives; in a colony units without attack are skipped; only ships defend on
    /// water and only land units on land. Ties pick the later unit. -1 when none can defend.
    /// </summary>
    public int SelectDefender(int stack, int attacker)
    {
        if (stack < 0) return -1;
        var head = U(stack);
        int hx = head.X, hy = head.Y;
        bool inColony = TileOwners.ColonyOwner(Map, hx, hy) >= 0;
        bool check = false, water = false;
        if (Map.InBounds(hx, hy))
        {
            check = true;
            water = Map.IsWater(hx, hy);
        }
        int attN = OwnerOf(attacker);
        int best = 0, result = -1;
        for (int u = Stacks.Head(stack); u >= 0; u = Stacks.Next(u))
        {
            var unit = U(u);
            int v = (ushort)((Defence(u, attacker) << 8) + 0xFF - Strength(u, false));
            if (unit.Type == UnitType.Artillery)
            {
                if (!inColony && (int)unit.Orders is not (5 or 6)) v = (ushort)v >> 3;
                if (inColony && attN >= 4) v = (ushort)(v * 2);
            }
            if (inColony && AttackOf((int)unit.Type) == 0) continue;
            if (check && IsShip(unit.Type) != water) continue;
            if (v >= best)
            {
                best = v;
                result = u;
            }
        }
        return result;
    }

    /// <summary>FUN_00052b26 with F_d0 = 0: the attack evaluation (attack &lt;&lt; 3) / (defence + 1) the AI uses.</summary>
    public int Odds(int unit, int x, int y)
    {
        var last = _result;
        int odds = Resolve(unit, x, y, false, false).Odds;
        _result = last;
        return odds;
    }

    /// <summary>
    /// FUN_00052b26(unit, x, y, visible, full): resolves an attack of <paramref name="unit"/> on (x, y), or, with
    /// <paramref name="full"/> false, only computes the odds. An undefended colony or dwelling is defended by a
    /// temporary unit (a colonist, armed with Revere's muskets; or braves of the tribe's arms).
    /// </summary>
    public CombatResult Resolve(int unit, int x, int y, bool visible, bool full)
    {
        _result = new CombatResult { Attacker = unit };
        var a = U(unit);
        int attType = (int)a.Type;
        int movesLeft = MovesThirds(unit) - a.Byte05;
        if (full) a.Byte05 += 3;
        int attN = OwnerOf(a);
        int home = (sbyte)a.Home;
        bool attShip = IsShip(attType);
        _result.AttackerNation = attN;
        int def = SelectDefender(Stacks.At(x, y), unit);
        AttackFlags = DefenceFlags = Flags8270C = Flags8270E = 0;

        int partial = 0;
        if (movesLeft < 3)
        {
            partial = movesLeft;
            if (full)
            {
                if (!IsHuman(attN)) return Abort();
                var q = new GameMessage(GameMessageKind.Question, "HALF", attN) { Unit = unit }.N(0, movesLeft);
                _result.Messages.Add("HALF");
                if (_s.Ask(q) != 1) return Abort();
            }
            if (movesLeft == 2) AttackFlags |= 0x0100;
            if (movesLeft == 1) Flags8270C |= 0x0008;
            if (full) Stacks.EndMoves(unit);
        }

        int owner = TileOwners.SettlementOwner(Map, x, y);
        int colony = owner >= 0 ? ColonyIndexAt(x, y) : -1;
        _result.Colony = colony;
        bool temp = false;
        int mission = -1, settlement = -1, worker = -1, job = 0;
        if (def < 0)
        {
            temp = true;
            if (owner < 0) return BadDefense(x, y, 1);
            if (colony >= 0)
            {
                var c = St.Colonies[colony];
                worker = Rnd.Next(0, c.Population - 1);
                job = _s.Colonies.Specialty(c, worker);                      // FUN_0004dfb2
                int strength = DefenseOf(0);
                DefenceFlags |= 0x0200;
                int icon = SpecialtyFrame(job);
                if (Natives.HasFather(owner, FoundingFather.PaulRevere) && c.Stock[(int)Goods.Muskets] >= 50)
                {
                    icon = 0x4B;
                    strength++;
                    DefenceFlags |= 0x0400;
                }
                def = CreateTemp(icon, x, y, owner, strength, NameOf(0));
                U(def).Specialty = (Job)job;
            }
            else
            {
                settlement = SettlementAt(x, y);
                if (settlement < 0) return BadDefense(x, y, 2);
                var tribe = St.Tribes[owner - 4];
                int type = (int)UnitType.Braves;
                if (tribe.Bytes00[7] != 0) type = (int)UnitType.ArmedBraves;
                if (tribe.Words0A[0] >= 25) type += 2;
                mission = (sbyte)St.Settlements[settlement].Mission;
                def = CreateTemp(Rules.Units[type].Icon, x, y, owner, DefenseOf(type), Rules.Units[type].Name);
            }
            if (def < 0) return BadDefense(x, y, 3);
        }
        _result.Settlement = settlement;
        _result.TemporaryDefender = temp;
        _result.Defender = def;

        var d = U(def);
        int defN = OwnerOf(d);
        int defType = (int)d.Type;
        _result.DefenderNation = defN;
        int defStr = Defence(def, unit);
        bool defShip = IsShip(defType);
        int attStr = (short)(Strength(unit, true) * (Ambush + 4) >> 2);
        attStr = (short)(attStr * 3 >> 1);
        if (IsHuman(attN)) attStr += 4 - Diff;
        if (IsHuman(defN)) defStr += 4 - Diff;
        if (partial != 0) attStr = attStr * partial / 3;
        if (!attShip && !defShip && AttackOf(attType) > 1 && DefenseOf(defType) < 2) defStr >>= 1;

        if (owner < 0)
        {
            // The attacker's penalty tests the defender's orders (original).
            if (attType == (int)UnitType.Artillery && !((int)d.Orders is 5 or 6 && defN < 4))
            {
                attStr >>= 2;
                AttackFlags |= 0x0800;
            }
            if (defType == (int)UnitType.Artillery && !((int)d.Orders is 5 or 6 && defN < 4))
            {
                DefenceFlags |= 0x0800;
                defStr >>= 2;
            }
        }
        else if (defType == (int)UnitType.Artillery && attN >= 4)
        {
            Flags8270E |= 1;
            defStr *= 2;
        }

        if (attN == (int)Nation.Spain && defN >= 4 && owner >= 0)
        {
            attStr += attStr >> 1;
            AttackFlags |= 0x1000;
        }

        if (Declared && attN < 4)
        {
            if (colony >= 0)
            {
                if (attN == RefNation || (H.GameFlags & 2) != 0)
                {
                    AttackFlags |= 0x8000;
                    attStr += attStr >> 1;
                }
                int sol = _s.Colonies.SonsOfLiberty(St.Colonies[colony]);
                int bonus, flag;
                if (attN == RefNation)
                {
                    bonus = 100 - sol;
                    flag = 2;
                }
                else
                {
                    bonus = sol;
                    flag = 4;
                }
                if (bonus != 0)
                {
                    Flags8270C |= (ushort)flag;
                    attStr += bonus * attStr / 100;
                }
            }
            else if (attN == RefNation && !Map.IsWater(x, y)) attStr += Diff * attStr / 20;
        }

        _result.AttackStrength = attStr;
        _result.DefenceStrength = defStr;
        CopyFlags();

        if (!full)
        {
            if (temp) DeleteTemp();
            _result.Odds = (short)(attStr * 8 / (defStr + 1));
            _result.Outcome = CombatOutcome.Odds;
            return _result;
        }

        if (Diff <= 1 && !(Declared && colony >= 0 && !attShip))
        {
            if (IsHuman(defN) && H.Turn < 80 && colony >= 0)
            {
                attStr = Diff != 0 ? attStr >> 1 : attStr - (attStr >> 2);
                if (temp && Diff == 0) attStr = 0;
            }
            if (IsHuman(defN) && (attN < 4 || H.Turn < 80)) attStr >>= 1;
        }
        if (Diff == 0 && IsHuman(attN)) attStr *= 2;
        if (colony >= 0)
        {
            if (attN >= 4 && defN < 4 && St.Reports.ColoniesPerNation[defN] == 1) attStr = 0;
            if (IsHuman(defN) && St.Colonies[colony].Population >= St.Reports.PerNation806AC[1][defN] >> 1)
                defStr += (4 - Diff) * 4;
        }
        _result.AttackStrength = attStr;
        _result.DefenceStrength = defStr;

        int ox = a.X, oy = a.Y;
        Stacks.Lift(unit);                                                     // FUN_00024e3e
        Stacks.BringToTop(unit);
        int roll = Rnd.Next(1, attStr + defStr);
        _result.Roll = roll;
        bool win = roll <= attStr;
        bool bounce = false;
        if (attN >= 4 && IsHuman(defN) && attType == (int)UnitType.Braves && defType == (int)UnitType.Artillery)
        {
            win = false;
            bounce = true;
        }
        if (visible) Present(unit, def, attN, defN, attType, defType, attShip, owner, win, ox, oy, x, y, temp);

        if (attShip && defShip && AttackOf(attType) > AttackOf(defType))
        {
            int e1 = EvadeValue(unit), e2 = EvadeValue(def);
            if (Rnd.Next(1, e1 + e2) <= e2)
            {
                Stacks.MoveStack(unit, ox, oy);
                if (visible)
                    Show(Info("EVASIVE", Viewer2(defN, attN), def).S(0, Adj(defN)).S(1, NameOf(defType))
                        .S(2, Adj(attN)).S(3, NameOf(attType)));
                _result.Outcome = CombatOutcome.Evaded;
                return _result;
            }
        }

        if (temp) DeleteTemp();                                                // FUN_00029e82
        _result.Outcome = win ? CombatOutcome.AttackerWon : CombatOutcome.DefenderWon;
        var f = new Fight
        {
            Unit = unit, Def = def, AttN = attN, DefN = defN, AttType = attType, DefType = defType,
            AttStr = attStr, DefStr = defStr, Win = win, Bounce = bounce, Temp = temp, Colony = colony,
            Settlement = settlement, Worker = worker, Job = job, Mission = mission, Home = home, Ox = ox, Oy = oy,
            X = x, Y = y, Visible = visible, AttShip = attShip, DefShip = defShip, Owner = owner,
        };
        PostRoll(f);
        return _result;
    }

    private void CopyFlags()
    {
        _result.AttackFlags = AttackFlags;
        _result.DefenceFlags = DefenceFlags;
        _result.Flags8270C = Flags8270C;
        _result.Flags8270E = Flags8270E;
        _result.Ambush = Ambush;
    }

    /// <summary>hunk31_start: Icons.ss frame of a working colonist with specialty <paramref name="spec"/>.</summary>
    private static int SpecialtyFrame(int spec) => spec switch
    {
        0x13 or 0x1C => 0x65,
        0x14 => 0x3B,
        0x15 => 0x3C,
        0x16 => 0x3D,
        0x18 => 0x3E,
        0x19 => 0x6B,
        0x1A => 0x6C,
        0x1B => 0x43,
        _ => 0x52 + spec,
    };

    private CombatResult Abort()
    {
        _result.Outcome = CombatOutcome.Aborted;
        return _result;
    }

    /// <summary>The nation a two-sided message is shown to: the first human of the pair, else the viewer.</summary>
    private int Viewer2(int a, int b) => IsHuman(a) ? a : IsHuman(b) ? b : H.ViewNation;

    /// <summary>
    /// 0x532ce..0x534a6, the visible branch of FUN_00052b26 after the roll: the war cry and "Indian Raid" woodcut
    /// of natives attacking the human, the combat analysis window, the combat sound, the attacker sliding onto the
    /// defender (FUN_000268b8) and the smoke cloud (FUN_00026c9e).
    /// </summary>
    private void Present(int unit, int def, int attN, int defN, int attType, int defType, bool attShip, int owner,
        bool win, int ox, int oy, int x, int y, bool temp)
    {
        int viewer = Viewer2(attN, defN);
        var p = new CombatPresentation { FromX = ox, FromY = oy, X = x, Y = y };
        bool silent = false;                                                   // d5
        if (attN >= 4 && defN < 4 && IsHuman(defN))
        {
            p.WarCry = CombatPresentation.SfxWarCryBase + attType;
            Cue(CombatCueKind.Effect, p.WarCry, viewer);                       // hunk66_start(0x3B + type)
            silent = H.GetEventFlag(CombatPresentation.RaidWoodcut);           // FUN_0003f4d8(13)
            p.ShowRaidWoodcut = !silent;
            Woodcut(CombatPresentation.RaidWoodcut, viewer);                   // FUN_0003f4fe(13)
        }
        if ((H.GameFlags & 0x200) != 0 && (IsHuman(attN) || IsHuman(defN) || H.Word47E != 0))
        {
            // DEVIATION: FUN_0003629e centres the map on the fight and hunk87_start draws the combat analysis
            // window; only the request is reported (its numbers are those of the CombatResult).
            p.ShowAnalysis = true;
            silent = false;
        }
        if (!silent)
        {
            bool artillery = attType == (int)UnitType.Artillery || defType == (int)UnitType.Artillery;
            p.Sound = attShip || artillery ? CombatPresentation.SfxCannon
                : attType is (int)UnitType.Dragoon or (int)UnitType.Scout or (int)UnitType.ContinentalCavalry
                    or (int)UnitType.Cavalry ? CombatPresentation.SfxCavalry
                : AttackOf(attType) > 1 || AttackOf(defType) > 1 ? CombatPresentation.SfxVolley
                : CombatPresentation.SfxMusket;
            Cue(CombatCueKind.Effect, p.Sound, viewer);
        }
        int flags = 0xC0;
        if (owner < 0 || win) flags |= CombatPresentation.FlagDefenderOver;
        if (attN != H.ViewNation) flags |= CombatPresentation.FlagForeign;
        p.Flags = flags;
        p.FastSlide = (H.GameFlags & 0x1000) != 0;
        p.Attacker = CombatPresentation.Copy(U(unit));
        p.Attacker.X = (byte)ox;
        p.Attacker.Y = (byte)oy;
        p.Defender = CombatPresentation.Copy(U(def));
        p.AttackerIcon = IconOf(attType);
        p.DefenderIcon = temp ? Temp.Icon : IconOf(defType);
        p.Cloud = true;
        _result.Presentation = p;
        Cue(CombatCueKind.Animation, 0, viewer, p);                            // FUN_000268b8, FUN_00026c9e
    }

    /// <summary>
    /// 0x53d5a..0x53dba: the winner of a captured colony or a won sea fight slides onto the tile (FUN_000268b8
    /// with no defender, flags 0xC0, 0xE0 for a foreign unit); no smoke cloud.
    /// </summary>
    private void PresentMove(int unit, int ox, int oy, int x, int y, int viewer)
    {
        var u = U(unit);
        var p = new CombatPresentation
        {
            FromX = ox, FromY = oy, X = x, Y = y,
            Flags = 0xC0 | (OwnerOf(u) != H.ViewNation ? CombatPresentation.FlagForeign : 0),
            FastSlide = (H.GameFlags & 0x1000) != 0,
            Attacker = CombatPresentation.Copy(u),
            AttackerIcon = IconOf((int)u.Type),
            DefenderIcon = 0,
        };
        p.Attacker.X = (byte)ox;
        p.Attacker.Y = (byte)oy;
        Cue(CombatCueKind.Animation, 0, viewer, p);
    }

    private int IconOf(int type) => type == (int)TempType ? Temp.Icon : type < Rules.Units.Count ? Rules.Units[type].Icon : 0;

    /// <summary>
    /// 0x549ea: "Bad defense": an occupied tile with nothing to defend it. The original logs a debug line and wipes
    /// the tile: its units, colony or dwelling and the unit/settlement flags.
    /// </summary>
    private CombatResult BadDefense(int x, int y, int code)
    {
        _result.Outcome = CombatOutcome.NoDefender;
        _result.Odds = 0;
        _result.Messages.Add("Bad defense " + code);
        if (!Map.InBounds(x, y)) return _result;
        int top = Stacks.At(x, y);
        if (top >= 0) Shared.DeleteStack(top);
        int colony = ColonyIndexAt(x, y);
        if (colony >= 0) _s.Founding.Remove(colony);                          // FUN_000612ae
        int s = SettlementAt(x, y);
        if (s >= 0) Natives.DestroySettlement(s);                              // FUN_00056156
        Map.SetFlags(x, y, (byte)(Map.FlagsAt(x, y) & ~3));
        return _result;
    }

    private int Parked() => Stacks.Bottom(Stacks.At(MapStacks.ParkMove, MapStacks.ParkMove));

}
