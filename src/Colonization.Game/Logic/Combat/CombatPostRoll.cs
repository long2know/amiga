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
    /// <summary>The frame of FUN_00052b26 after the roll.</summary>
    private sealed class Fight
    {
        public int Unit, Def, AttN, DefN, AttType, DefType, AttStr, DefStr;
        public bool Win, Bounce, Temp, Visible, AttShip, DefShip;
        public int Owner;            // F_2a: owner of the colony / dwelling on the tile, else -1
        public int Colony, Settlement, Worker, Job, Mission, Home, Ox, Oy, X, Y;
        public bool Burned;          // F_b4
        public bool Captured;        // F_b6
        public bool Dies;            // F_9e: a native winner dies in the colony
        public bool Armed, Mounted;  // F_a2, F_a0
        public bool Capital;         // F_a8 (dwelling path)
        public bool Converted;       // F_9c
        public string? Slot3;        // string slot 3 (persists between popups)
    }

    /// <summary>0x535b8..0x549e6: the effects and messages of FUN_00052b26 after the roll.</summary>
    private void PostRoll(Fight f)
    {
        int unit = f.Unit;
        if (f.Win)
        {
            Stacks.SendToBottom(unit);                                         // FUN_00023c9c
            if (f.AttN >= 4 && f.Colony >= 0 && (St.Colonies[f.Colony].Population > 1 || !f.Temp))
            {
                f.Dies = true;
                U(unit).Byte04 |= 0x10;
            }
            f.Captured = f.Temp && f.Colony >= 0 && f.AttN < 4;
            if (!f.Temp)
            {
                if (f.Visible)                                                 // 0x53622
                    Sfx(f.AttShip || f.AttType == (int)UnitType.Artillery ? 0x43 : f.Owner >= 0 ? 0x49 : 0x40, f.AttN, f.DefN);
                if (AttackOf(f.AttType) != 0 && !f.AttShip && !f.DefShip) LoseUnit(f.Def, unit, f.Visible);
                else LoseStack(f.Def, unit, f.Visible);
            }
            else if (f.Colony >= 0) WinAgainstColony(f);
            else WinAgainstDwelling(f);

            unit = f.Unit = Parked();                                     // 0x53870: stored back into the frame ($c8)
            _result.AttackerPromoted = Promote(unit, f.AttStr, f.DefStr);
            if (f.AttN >= 4 && f.DefN < 4 && !f.Temp && !f.Dies)
            {
                var u = U(unit);
                if (f.DefType is (int)UnitType.Dragoon or (int)UnitType.Scout
                    && f.AttType is (int)UnitType.Braves or (int)UnitType.ArmedBraves)
                {
                    f.Mounted = true;
                    u.Type += 2;
                    Stacks.EndMoves(unit);                                     // FUN_000250e4
                    St.Tribes[f.AttN - 4].Bytes00[8]++;
                }
                else if (f.DefType == (int)UnitType.Soldier
                         && f.AttType is (int)UnitType.MountedBraves or (int)UnitType.Braves)
                {
                    u.Type += 1;
                    f.Armed = true;
                }
            }
            Stacks.SendToBottom(unit);
        }
        if (!f.Win || f.Dies)
        {
            if (!f.Win)
            {
                _result.DefenderPromoted = Promote(f.Def, f.DefStr, f.AttStr);
                LoseStack(unit, f.Def, f.Visible);
            }
            else
            {
                Shared.DeleteStack(unit);                                      // FUN_000249ec
                _result.UnitsLost++;
            }
            if (Stacks.At(MapStacks.ParkMove, MapStacks.ParkMove) >= 0) Stacks.MoveStack(unit, f.Ox, f.Oy);
            if (f.Win && f.Visible) Sfx(f.AttShip ? 0x44 : 0x45, f.AttN, f.DefN);   // 0x539a4
        }
        else Stacks.MoveStack(unit, f.Ox, f.Oy);                               // FUN_00023d10

        _result.AttackerMounted = f.Mounted;
        _result.AttackerArmed = f.Armed;
        Messages(f);
    }

    /// <summary>0x536a4..0x53790: the temporary colonist of a colony lost.</summary>
    private void WinAgainstColony(Fight f)
    {
        var c = St.Colonies[f.Colony];
        if (c.Population > 1 || f.AttN < 4)
        {
            if (f.AttN >= 4) ColonyJobs.RemoveColonist(c, f.Worker);           // FUN_0004de8c
            if (f.AttN >= 4) _result.ColonistKilled = true;
            if (f.Visible) Sfx(f.Captured ? 0x4B : 0x4A, f.AttN, f.DefN);      // 0x536d8
            return;
        }
        int top = Stacks.At(f.X, f.Y);
        if (top >= 0) LoseStack(top, f.Unit, f.Visible);
        if (f.Visible) Sfx(0x4A, f.AttN, f.DefN);                              // 0x53724
        var tribe = St.Tribes[f.AttN - 4];                                     // hunk85_start
        if (c.Stock[(int)Goods.Horses] != 0) tribe.Bytes00[8]++;
        if (c.Stock[(int)Goods.Muskets] != 0) tribe.Bytes00[7]++;
        f.Slot3 = c.Name;
        _s.Founding.Remove(f.Colony);                                          // FUN_000612ae
        f.Burned = true;
        _result.ColonyBurned = true;
    }

    /// <summary>0x53794..0x5384e: the temporary braves of a dwelling lost.</summary>
    private void WinAgainstDwelling(Fight f)
    {
        var s = St.Settlements[f.Settlement];
        f.Capital = (s.Flags & 4) != 0;
        if (s.Population > 1)
        {
            s.Population--;
            if (f.Visible) Sfx(0x48, f.AttN, f.DefN);                          // 0x537b8
            return;
        }
        if (f.AttN < 4 && IsHuman(f.AttN)) St.Tribes[(int)s.Owner - 4].Bytes00[3] |= 0x40;
        int tribe = (int)s.Owner - 4;
        _result.TribeExtinct = Natives.DestroySettlement(f.Settlement);       // FUN_00056156
        _result.SettlementBurned = true;
        _result.Tribe = tribe;
        f.Burned = true;
        if (f.Visible) Sfx(0x4A, f.AttN, f.DefN);                              // 0x53806
        if ((f.Mission & 0x0F) == f.AttN)
        {
            int m = Shared.Create(Rules, UnitType.Missionary, f.AttN, f.X, f.Y); // FUN_00024036
            if (m >= 0 && (f.Mission & 0x10) != 0) U(m).Specialty = Job.Missionary;
        }
    }

    /// <summary>0x53a9a..0x549e6: messages and the side effects decided by the nations involved.</summary>
    private void Messages(Fight f)
    {
        int attN = f.AttN, defN = f.DefN;
        string s0 = Plural(attN), s1 = Adj(defN);
        int nc = Natives.NearestColony(f.X, f.Y, -1, -1, out int dist);       // FUN_0004d25c, 0x826F8
        if (nc >= 0)
        {
            if (!f.Burned) f.Slot3 = St.Colonies[nc].Name;
        }
        else f.Slot3 = Misc(17);
        string defName = f.Temp ? JobName(f.Job) : NameOf(f.DefType);      // FUN_0004d340

        if (attN < 4 && defN < 4 && IsHuman(defN) && !f.Burned && !f.Captured)
        {
            if (!f.Win) Cue(CombatCueKind.Mood, 4, defN);                      // 0x53bd6: FUN_000394fa(4)
            var m = Info(f.Win ? "EUROPEWIN" : "EUROPELOSE", defN).S(0, s0).S(1, s1).S(2, defName).S(3, f.Slot3)
                .S(4, f.Win || f.DefType < 7 ? Misc(73) : Misc(74));
            Show(m);
        }

        if (attN < 4 && defN < 4) EuropeanFight(f);
        if (attN >= 4 && defN < 4) NativeAttack(f, nc, dist, defName, s0, s1);
        if (attN < 4 && defN >= 4 && f.Win) EuropeanVictory(f);
    }

    /// <summary>0x53bf0..0x541ca: both sides European: BURNED*, a captured colony, a won sea fight.</summary>
    private void EuropeanFight(Fight f)
    {
        int attN = f.AttN, defN = f.DefN;
        bool capture = f.Captured && !f.Burned;
        bool shipWin = f.AttShip && f.DefShip && f.Win;
        if (f.Burned)
        {
            string key = IsHuman(defN) ? "BURNED" : IsHuman(attN) ? "BURNED2" : "BURNED3";
            if (IsHuman(defN))
            {
                Cue(CombatCueKind.Mood, 1, defN);                              // 0x53c92: FUN_000394fa(1)
                Woodcut(11, defN);                                             // FUN_0003f4fe(11) "Colony Burning"
            }
            else if (IsHuman(attN)) Cue(CombatCueKind.Mood, 4, attN);          // 0x53cda
            Show(Info(key, Viewer2(defN, attN)).S(0, Plural(attN)).S(1, Plural(defN)).S(3, f.Slot3));
        }
        if (!capture && !shipWin) return;

        Stacks.Lift(f.Unit);                                                   // FUN_00024e3e
        Stacks.SendToBottom(f.Unit);
        int top = Stacks.At(f.X, f.Y);
        if (top >= 0) LoseStack(top, f.Unit, f.Visible);
        int winner = Parked();
        if (f.Visible)
        {
            if (Declared) Cue(CombatCueKind.Mood, 3, Viewer2(attN, defN));    // 0x53d6e: FUN_000394fa(3)
            PresentMove(winner, f.Ox, f.Oy, f.X, f.Y, Viewer2(attN, defN));    // FUN_000268b8(winner, 0xC0/0xE0, -1, ...)
        }
        Stacks.MoveStack(winner, f.X, f.Y);
        Map.SetOwner(f.X, f.Y, attN);                                          // FUN_00021016
        if (capture)
        {
            if (IsHuman(attN)) Cue(CombatCueKind.Mood, 4, attN);              // 0x53e34
            else if (IsHuman(defN)) Cue(CombatCueKind.Mood, 1, defN);
            CaptureColony(f);
        }
    }

    /// <summary>0x53e3c..0x541ca: a European takes an undefended colony (CAPTURED / CAPTURED2 / CAPTURED3).</summary>
    private void CaptureColony(Fight f)
    {
        int attN = f.AttN, defN = f.DefN, x = f.X, y = f.Y;
        var c = St.Colonies[f.Colony];
        _result.ColonyCaptured = true;
        if (Declared)
        {
            if (RefNation == attN) H.GameFlags |= 0x40;
            if (attN == H.HumanNation && (H.OptionFlags & 1) == 0)
            {
                H.OptionFlags |= 1;
                Show(Info("HOWTOWIN", attN));
            }
        }
        var r = St.Reports;
        int old = (int)c.Owner;
        r.ColoniesPerNation[old]--;
        r.PerNation806AC[1][old] -= c.Population;
        c.Owner = (Nation)attN;
        r.ColoniesPerNation[attN]++;
        r.PerNation806AC[1][attN] += c.Population;
        c.Bells /= 3;                                                          // FUN_00011404
        for (int dir = 0; dir < 8; dir++)
        {
            int nx = x + Directions.Dx8(dir), ny = y + Directions.Dy8(dir);
            if (!Map.InBounds(nx, ny)) continue;
            if (TileOwners.Occupant(Map, nx, ny) < 0) Map.SetOwner(nx, ny, attN); // FUN_0002121c
        }
        if (Declared && attN == RefNation)
            for (int dir = 0; dir < 8; dir++)
            {
                int nx = x + Directions.Dx8(dir), ny = y + Directions.Dy8(dir);
                int head = Map.InBounds(nx, ny) ? Stacks.At(nx, ny) : -1;
                if (head < 0 || OwnerOf(head) != attN) continue;
                // Only the top unit's owner is tested and the walk stops before unit 0 (original).
                for (int u = head; u > 0; u = Stacks.Next(u)) U(u).Home = (byte)f.Colony;
            }
        if (!f.Visible) return;

        int pops = c.Population;
        foreach (var o in St.Colonies)
            if ((int)o.Owner == defN) pops += o.Population;
        pops = Math.Max(pops, 1);
        var m = new GameMessage(GameMessageKind.Info, null, Viewer2(attN, defN)) { Colony = f.Colony }
            .S(0, Plural(attN)).S(1, Adj(defN)).S(2, c.Name).S(3, f.Slot3);
        if (!Declared)
        {
            int plunder = (int)((long)c.Population * St.Nations[defN].Gold / pops);   // FUN_000114c8 / FUN_00011404
            St.Nations[defN].Gold -= plunder;
            St.Nations[attN].Gold += plunder;
            _result.Plunder = plunder;
            m.N(0, plunder);
        }
        H.Words4A4[attN] = 0;
        H.Words4A4[defN] = 0;
        if ((St.Nations[attN].Relations[defN] & 2) != 0) St.Nations[attN].Relations[defN] &= unchecked((byte)~2);
        else St.Nations[defN].Relations[attN] |= 2;
        string key = IsHuman(defN) || IsHuman(attN) ? (Declared ? "CAPTURED3" : "CAPTURED") : "CAPTURED2";
        ShowKey(m, key, attN, defN);
        if (IsHuman(attN))                                                     // FUN_0006c44a
            _s.Post(new GameMessage(GameMessageKind.Screen, null, attN) { Colony = f.Colony, Screen = GameScreen.Colony });
    }

    /// <summary>0x541ce..0x54502: natives attacked a European unit or colony.</summary>
    private void NativeAttack(Fight f, int nc, int dist, string defName, string s0, string s1)
    {
        int attN = f.AttN, defN = f.DefN;
        if (nc >= 0 && dist == 0 && !f.Win)
        {
            Raid(attN, nc, f.Home, f.Bounce, f.AttType);                       // FUN_00051d84
            return;
        }
        if (f.Home >= 0 && f.Home < St.Settlements.Count) St.Settlements[f.Home].Alarm[defN] = 0;
        bool human = IsHuman(defN);
        int delta = 0;
        GameMessage? m = null;
        if (f.Temp)
        {
            if (f.Burned)
            {
                if (human)
                {
                    Cue(CombatCueKind.Effect, 0x53, defN);                     // 0x54296
                    Cue(CombatCueKind.Track, 0x32, defN);                      // FUN_000394b6(0x32)
                    Woodcut(11, defN);                                         // FUN_0003f4fe(11)
                }
                m = Info(human ? "INDIANBURNCOLONY" : "INDIANBURNCOLONY2", defN);
                delta = -50;
            }
            else
            {
                if (human) Cue(CombatCueKind.Track, 0x32, defN);              // 0x5431a
                m = Info(human ? "INDIANWINCOLONY" : "INDIANWINCOLONY2", defN);
                delta = (human ? Diff : 0) - 10;
            }
        }
        else if (f.Win)
        {
            // "INDIANWIN0" with its last digit patched: '1' armed, '2' mounted.
            string key = f.Mounted ? "INDIANWIN2" : f.Armed ? "INDIANWIN1" : "INDIANWIN0";
            if (human)
            {
                Cue(CombatCueKind.Track, 0x32, defN);                          // 0x54436
                m = Info(key, defN);
                if (f.Armed || f.Mounted) m.S(4, Adj(attN));
            }
            delta = (human ? Diff >> 1 : 0) - 5;
        }
        else if (human)
        {
            Cue(CombatCueKind.Mood, 4, defN);                                  // 0x544c2: FUN_000394fa(4)
            m = Info("INDIANLOSE", defN).S(4, f.DefType < 7 ? Misc(73) : Misc(74));
        }
        if (m != null) Show(m.S(0, s0).S(1, s1).S(2, defName).S(3, f.Slot3));
        if (delta != 0 && (Natives.Relation(attN, defN) & 2) == 0)          // hunk74_start
            NativeAlarm.AddTension(Natives, attN - 4, defN, delta);            // FUN_0005b4ae
    }

    /// <summary>0x5450c..0x549e6: a European beat natives: converts, the treasure of a burnt dwelling, a capital's
    /// anger.</summary>
    private void EuropeanVictory(Fight f)
    {
        int attN = f.AttN, defN = f.DefN;
        bool spain = attN == (int)Nation.Spain;
        if (f.Temp && f.Mission >= 0 && (f.Mission & 0x0F) == attN)
        {
            int chance = (f.Mission & 0x10) != 0 ? 8 : 4;
            if (spain) chance += 4;
            if (Natives.HasFather(attN, FoundingFather.JuanDeSepulveda)) chance += 4;
            if (Natives.HasFather(attN, FoundingFather.BartolomeDeLasCasas)) chance -= 4;
            if (Rnd.Next(0, 12) < chance)
            {
                f.Converted = true;
                _result.Converted = true;
                if (IsHuman(attN)) Show(Info("INDIANSLAVES", attN).S(0, Plural(defN)).S(1, Adj(attN)));
                int convert = Shared.Create(Rules, UnitType.Colonist, attN, f.Ox, f.Oy);   // FUN_00024036
                if (convert >= 0) U(convert).Specialty = Job.Convert;
            }
        }
        if (!f.Burned) return;

        if (IsHuman(attN)) Cue(CombatCueKind.Mood, 4, attN);                  // 0x5467a: FUN_000394fa(4)
        St.Nations[attN].Byte18++;
        int tribe = defN - 4;                                                  // hunk85_start
        int level = St.Tribes[tribe].Level;
        bool cortes = Natives.HasFather(attN, FoundingFather.HernanCortes);
        bool capital = f.Capital;
        int t = 0;
        switch (level)
        {
            case 0:
                if (Rnd.Next(0, spain ? 3 : 6) == 0 || capital || cortes) t = Rnd.Next(2, 4);
                if (capital) t *= 2;
                if (cortes) t += t >> 1;
                break;
            case 1:
                if (Rnd.Next(0, 2) == 0 || capital || cortes) t = Rnd.Next(3, 8);
                if (capital) t *= 2;
                if (cortes) t += t >> 1;
                break;
            case 2:
                t = ((capital ? Rnd.Next(4, 10) : Rnd.Next(2, 6)) + (cortes ? 6 : 0) + (spain ? 3 : 0)) * 10;
                break;
            case 3:
                t = (Rnd.Next(0, 4) + 2) * ((capital ? 25 : 16) + (cortes ? 10 : 0) + (spain ? 5 : 0));
                break;
        }
        int place = capital ? 4 : level;
        var m = Info(null!, attN).S(0, Adj(attN)).S(1, Adj(defN))
            .S(2, place < Rules.Levels.Count ? Rules.Levels[place].Settlement : "");   // 0x7F852
        if (t != 0)
        {
            int u = Shared.Create(Rules, UnitType.Treasure, attN, f.X, f.Y);   // FUN_00024036
            if (u >= 0)
            {
                U(u).Specialty = (Job)t;
                _result.Treasure = t * 100;
                Cue(CombatCueKind.Mood, 2, Viewer(attN));                      // 0x548ac: FUN_000394fa(2)
                ShowKey(m.N(0, t * 100), "LOOT", attN, -1);
            }
        }
        else ShowKey(m, "LOOT2", attN, -1);

        if (!capital) return;
        int tension = Natives.Tension(tribe, attN);                            // FUN_00050cec
        if (15 - tension < 0) NativeAlarm.AddTension(Natives, tribe, attN, 15 - tension);
        // The settlement's owner nation is compared with the tribe index (original).
        foreach (var s in St.Settlements)
            if ((int)s.Owner == tribe) s.Alarm[attN] = 0;
        if (IsHuman(attN)) Show(Info("INDIANBOW", attN).S(0, Adj(defN)).S(1, Adj(attN)));
    }
}
