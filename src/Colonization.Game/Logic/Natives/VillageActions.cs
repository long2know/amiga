using Colonization.Game.State;

namespace Colonization.Game.Logic.Natives;

/// <summary>
/// A unit entering a native settlement (hunk89, FUN_0005abde and the actions it dispatches to). Every method takes the
/// acting unit index and the settlement index; human-only dialogs are passed in as booleans.
/// </summary>
public static class VillageActions
{
    // 0x78362: occupation code per unit type (FUN_0004da56); −1 for units that cannot live among the natives.
    private static readonly sbyte[] UnitOccupation = [19, 21, 20, 24, 23, 22, -1, 23, -1, 21, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1];

    internal static int Occupation(UnitType t) => (int)t < UnitOccupation.Length ? UnitOccupation[(int)t] : -1;

    /// <summary>"VILLAGE" + WAR/BAD/MEDIUM/SAVAGE/HAPPY greeting shown to a human (FUN_0005abde).</summary>
    public static string GreetingKey(NativeContext ctx, int unit, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        int n = (int)ctx.State.Units[unit].Owner;
        int tribe = ctx.TribeOf(s);
        int t = ctx.Tension(tribe, n);
        string suffix = t >= 75 ? "WAR" : t >= 50 ? "BAD"
            : t >= 25 || s.Alarm[n] >= 0x80 ? "MEDIUM"
            : tribe == (int)Tribe.Arawak ? "SAVAGE" : "HAPPY";
        return "VILLAGE" + suffix;
    }

    /// <summary>
    /// Ship preconditions of FUN_0005abde: null when the ship may continue to the menu, otherwise the message key
    /// ("" = no contact, the original's error beep; "MADATSHIPS").
    /// </summary>
    public static string? ShipRefusal(NativeContext ctx, int unit, int settlement)
    {
        var u = ctx.State.Units[unit];
        if (!NativeContext.IsShip(u.Type)) return null;
        var s = ctx.State.Settlements[settlement];
        int n = (int)u.Owner;
        if ((ctx.Relation(u.NationByte & 0x0F, (int)s.Owner) & 0x20) == 0) return "";
        if (ctx.Tension(ctx.TribeOf(s), n) >= 75 || s.Alarm[n] >= 0x40) return "MADATSHIPS";
        return null;
    }

    /// <summary>The entries of the human village popup, in display order (FUN_0005abde).</summary>
    public static IReadOnlyList<VillageAction> AvailableActions(NativeContext ctx, int unit, int settlement)
    {
        var u = ctx.State.Units[unit];
        var s = ctx.State.Settlements[settlement];
        int n = u.NationByte & 0x0F;
        int t = ctx.Tension(ctx.TribeOf(s), n);
        int attack = ctx.AttackOf(u.Type);
        bool ship = NativeContext.IsShip(u.Type);
        var list = new List<VillageAction>();
        if (u.Type == UnitType.WagonTrain || ship)
            list.Add(t < 75 ? VillageAction.Trade : VillageAction.Gift);
        if (u.Type == UnitType.Scout) list.Add(VillageAction.SpeakWithChief);
        bool attackAdded = false;
        if (!ship && attack > 1)
        {
            list.Add(VillageAction.Attack);
            attackAdded = true;
        }
        if ((ctx.Relation(n, (int)s.Owner) & 0x40) != 0)
        {
            if (u.Type == UnitType.Missionary)
            {
                if ((sbyte)s.Mission < 0) list.Add(VillageAction.EstablishMission);
                else if ((s.Mission & 0x0F) != n) list.Add(VillageAction.DenounceMission);
                list.Add(VillageAction.InciteNatives);
            }
            else
            {
                if (Occupation(u.Type) >= 0 && attack < 2 && u.Type != UnitType.Scout && Occupation(u.Type) != 0x1B)
                    list.Add(VillageAction.LiveAmongNatives);
                if (attack != 0 && !ship) list.Add(VillageAction.DemandTribute);
            }
        }
        if (!attackAdded && attack != 0 && !ship) list.Add(VillageAction.Attack);
        list.Add(VillageAction.Cancel);
        return list;
    }

    /// <summary>
    /// The computer player's choice at a village (FUN_0005abde switch). <see cref="VillageAction.None"/> means the unit
    /// does nothing. The missionary's incite roll consumes Next(0, 4) exactly when the original does.
    /// </summary>
    public static VillageAction ChooseAiAction(NativeContext ctx, int unit, int settlement)
    {
        var u = ctx.State.Units[unit];
        var s = ctx.State.Settlements[settlement];
        int n = u.NationByte & 0x0F;
        int tribe = ctx.TribeOf(s);
        switch (u.Type)
        {
            case UnitType.Soldier:
            case UnitType.Dragoon:
            case UnitType.Artillery:
                return VillageAction.Attack;
            case UnitType.Missionary:
            {
                int human = ctx.Header.HumanNation;
                if (ctx.Tension(tribe, human) < 75 && (ctx.Relation(human, (int)s.Owner) & 0x20) != 0
                    && ctx.Ranking[n] < ctx.Ranking[human] && ctx.State.Nations[n].Gold > 1499)
                {
                    if (ctx.Random.Next(0, 4) != 0 || (sbyte)s.Mission >= 0) return VillageAction.InciteNatives;
                }
                if ((sbyte)s.Mission < 0) return VillageAction.EstablishMission;
                if ((s.Mission & 0x0F) == n) return VillageAction.None;
                return VillageAction.DenounceMission;
            }
            case UnitType.Scout:
                return VillageAction.SpeakWithChief;
            case UnitType.WagonTrain:
                return VillageAction.Trade;
        }
        if (Occupation(u.Type) < 0) return VillageAction.None;
        if ((byte)u.Specialty != 0x1C && (byte)u.Specialty != 0x19) return VillageAction.None;
        return ctx.Tension(tribe, n) < 75 ? VillageAction.LiveAmongNatives : VillageAction.None;
    }

    /// <summary>FUN_00059a32: a wagon train approaching an angry village.</summary>
    public static VillageResult ApproachWithWagon(NativeContext ctx, int unit, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        int n = (int)ctx.State.Units[unit].Owner;
        int t = ctx.Tension(ctx.TribeOf(s), n);
        int r = ctx.Random.Next(0, 500);
        if (t >= r)
        {
            ctx.DeleteUnit(unit);
            return new VillageResult("KILLWAGONS") { UnitLost = true };
        }
        // GRUDGEWAGONS is followed by the trade screen (FUN_00058b96).
        return new VillageResult(t * 2 < r ? "GRUDGEWAGONS" : "MADATWAGONS");
    }

    /// <summary>FUN_00057f58: a missionary establishes a mission ("MISSION0..3").</summary>
    public static VillageResult EstablishMission(NativeContext ctx, int unit, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        var u = ctx.State.Units[unit];
        int n = (int)u.Owner;
        int tribe = ctx.TribeOf(s);
        int count = ctx.State.Settlements.Count(o => o.Owner == s.Owner && (o.Mission & 0x0F) == n);
        if (ctx.HasFather(n, FoundingFather.JuanDeSepulveda)) count *= 2;
        if (ctx.HasFather(n, FoundingFather.BartolomeDeLasCasas)) count >>= 1;
        if (ctx.HasFather(n, FoundingFather.Pocahontas)) count >>= 1;
        if (n == (int)Nation.France) count >>= 1;
        int att = NativeContext.Attitude(ctx.Tension(tribe, n));
        int d = (short)(count * 8 - att switch { 0 => 25, 1 => 15, 2 => 10, _ => 5 });
        if (s.IsCapital) d += Math.Sign(d) * 8;
        int idx = att;
        if (d >= -5) idx = Math.Max(idx, 1);
        if (d > 0) idx = Math.Max(idx, 2);
        if (d >= 10) idx = 3;
        int colony = ctx.NearestColony(s.X, s.Y, n, -1, out _);

        byte mission = (byte)n;
        if ((byte)u.Specialty == 0x18 || ctx.HasFather(n, FoundingFather.JeanDeBrebeuf)) mission |= 0x10;
        s.Mission = mission;
        ctx.DeleteUnit(unit);
        NativeAlarm.AddTension(ctx, tribe, n, d);
        return new VillageResult(ctx.IsHuman(n) ? "MISSION" + idx : "") { UnitLost = true, Colony = colony };
    }

    /// <summary>FUN_00058200: a missionary denounces a foreign mission ("HERESY0" success / "HERESY1" failure).</summary>
    public static VillageResult DenounceMission(NativeContext ctx, int unit, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        var u = ctx.State.Units[unit];
        int n = (int)u.Owner;
        int tribe = ctx.TribeOf(s);
        int m = s.Mission & 0x0F;
        int a = 0, b = 0;
        for (int i = 0; i < ctx.State.Settlements.Count; i++)
        {
            var o = ctx.State.Settlements[i];
            if (o.Owner != s.Owner) continue;
            var (pn, str) = NativeAlarm.MilitaryPressure(ctx, i);
            int v = 0;
            if (pn == m) b += str;
            else if (pn == n) a += str;
            else v = str;
            if ((sbyte)o.Mission >= 0)
            {
                v += o.Population;
                if ((o.Mission & 0x10) != 0) v *= 2;
                if (o.IsCapital) v *= 2;
                // Original quirk: compares the denouncing nation with the target village's mission owner.
                if (n == m) a += v;
                else b += v;
            }
        }
        byte specialty = (byte)u.Specialty;
        bool jesuit = (s.Mission & 0x10) != 0;
        int c = s.IsCapital ? 4 : 0;
        b = (short)(b + NativeContext.Asl16(ctx.Tension(tribe, m), c));
        int ap = (short)(NativeContext.Asr16(ctx.Tension(tribe, n), 1 - c) + a);
        int aw = NativeContext.Attitude(ap) + 1;
        int bw = NativeContext.Attitude(b) + 1;
        if (c != 0)
        {
            b += ctx.Random.Next(1, 20);
            ap += ctx.Random.Next(1, 20);
            bw *= 2;
            aw *= 2;
        }
        // Original quirk: tests the specialty byte against 3 (the missionary *unit type* number).
        if (specialty == 3)
        {
            b *= 2;
            bw *= 2;
        }
        int aw2 = aw;
        if (jesuit)
        {
            ap *= 2;
            aw2 *= 2;
        }
        int r = ctx.Random.Next(1, ap + b);
        bool success = !(b < r);
        if (success)
        {
            s.Mission = (byte)(specialty == 3 ? n | 0x10 : n);
            aw2 = -aw2;
        }
        else bw = -bw;
        ctx.DeleteUnit(unit);
        NativeAlarm.AddTension(ctx, tribe, m, bw);
        NativeAlarm.AddTension(ctx, tribe, n, aw2);
        return new VillageResult(success ? "HERESY0" : "HERESY1") { UnitLost = true };
    }

    /// <summary>
    /// FUN_00059ae6 query part: the skill the settlement teaches (Job value). Re-seeds the RNG from the settlement
    /// position (so the answer is stable for a given game) and then from the timer.
    /// </summary>
    public static int TaughtSkill(NativeContext ctx, int unit, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        int n = (int)ctx.State.Units[unit].Owner;
        if (ctx.IsHuman(n)) ctx.Random.Next(0, 3); // tutorial hint roll
        var econ = ProductionWeights.Compute(ctx, settlement);
        ctx.Randomize();
        ctx.Random.SeedFrom((short)(s.Y * 256 + s.X + (short)ctx.State.Tail.Long826C2));
        var w = econ.Supply;
        int level = ctx.State.Tribes[ctx.TribeOf(s)].Level;
        w[8] = 0;
        if (level == 0)
        {
            w[12] = 0;
            w[6] = 0;
            w[0] >>= 1;
        }
        if (level < 2)
        {
            w[11] = 0;
            w[10] = 0;
            w[7] = 0;
            w[0] -= w[0] >> 2;
        }
        if (level < 3) w[9] = 0;
        if (level == 3) w[7] += w[7] >> 1;
        int sum = 0;
        foreach (int v in w) sum = (short)(sum + v);
        int r = ctx.Random.Next(1, sum);
        int k = -1;
        do
        {
            k++;
            r = (short)(r - w[k]);
        } while (r > 0 && k < 15);
        if (k == 4 && (s.X + s.Y) % 3 == 0) k = (int)Job.Scout;
        if (k == 0)
        {
            int water = 0;
            for (int i = 0; i < 20; i++)
                if (ctx.Map.IsWater(s.X + World.Directions.Dx20(i), s.Y + World.Directions.Dy20(i))) water++;
            if (ctx.Random.Next(1, 20) < water) k = (int)Job.Fisherman;
        }
        ctx.Randomize();
        return k;
    }

    /// <summary>
    /// FUN_00059ae6: a colonist asks to live among the natives ("LEARN" + MAD/CRIMINAL/SLOW/DONE/LATER/ALREADY/MASTER).
    /// <paramref name="accept"/> answers the LEARNSTAY question; <paramref name="skill"/> is the
    /// <see cref="TaughtSkill"/> already picked for that question (picked here when -1).
    /// </summary>
    public static VillageResult LiveAmongNatives(NativeContext ctx, int unit, int settlement, bool accept = true, int skill = -1)
    {
        var s = ctx.State.Settlements[settlement];
        var u = ctx.State.Units[unit];
        int n = (int)u.Owner;
        int tribe = ctx.TribeOf(s);
        int k = skill >= 0 ? skill : TaughtSkill(ctx, unit, settlement);
        byte spec = (byte)u.Specialty;
        int att = NativeContext.Attitude(ctx.Tension(tribe, n));
        if (att >= 2)
        {
            NativeAlarm.AddTension(ctx, tribe, n, 3);
            if ((ctx.Relation(n, (int)s.Owner) & 0x60) == 0x20) return new VillageResult("") { Skill = k };
            return new VillageResult("LEARNMAD") { Skill = k };
        }
        if (spec == 0x1A) return new VillageResult("LEARNCRIMINAL") { Skill = k };
        if (spec == 0x1B) return new VillageResult("") { Skill = k };
        if (spec != 0x1C && spec != 0x19) return new VillageResult("LEARNMASTER") { Skill = k };
        if ((s.Flags & 2) != 0 && !s.IsCapital) return new VillageResult("LEARNALREADY") { Skill = k };

        ctx.Randomize();
        if (NativeContext.Attitude(ctx.Tension(tribe, n)) > 0
            && ctx.Random.Next(1, 1000) < ctx.Difficulty * 200 + 100)
            return new VillageResult("LEARNSLOW") { Skill = k };
        if (!accept) return new VillageResult("LEARNLATER") { Skill = k };
        u.Specialty = (Job)k;
        s.Flags |= 2;
        return new VillageResult("LEARNDONE") { Skill = k };
    }

    /// <summary>
    /// FUN_00059ede: a scout speaks with the chief ("CHIEFHOWDY" then CHIEFGUIDES/CHIEFAREA/CHIEFGIFT/CHIEFBORED or
    /// CHIEFKILL). For a human the CHIEFHOWDY skill and wanted goods are filled in.
    /// </summary>
    public static VillageResult SpeakWithChief(NativeContext ctx, int unit, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        var u = ctx.State.Units[unit];
        int n = (int)u.Owner;
        int tribe = ctx.TribeOf(s);
        int seasoned = u.Specialty == Job.Scout ? 1 : 0;
        int t = ctx.Tension(tribe, n);
        bool death = true;
        int r = 0;
        VillageResult? res = null;
        if (t < 75)
        {
            r = ctx.Random.Next(0, 100 + seasoned * 40);
            if (t < 25 || (t >> 2) < r)
            {
                death = tribe == (int)Tribe.Arawak && ctx.Random.Next(0, (8 - ctx.Difficulty) << seasoned) == 0;
            }
        }
        if (death)
        {
            if (ctx.HasFather(n, FoundingFather.FranciscoCoronado)) return new VillageResult("CHIEFBORED");
            ctx.DeleteUnit(unit);
            return new VillageResult("CHIEFKILL") { UnitLost = true };
        }

        res = new VillageResult("CHIEFBORED");
        if (ctx.IsHuman(n))
        {
            res.Skill = TaughtSkill(ctx, unit, settlement);
            res.WantedGoods.AddRange(NativeTrade.WantedGoods(ctx, settlement));
            res.FollowUps.Add("CHIEFHOWDY");
        }
        if (t < r && (s.Flags & 8) == 0)
        {
            s.Flags |= 8;
            int o = ctx.Random.Next(1, 3);
            if (o == 1 && seasoned == 0)
            {
                u.Specialty = Job.Scout;
                res.MessageKey = "CHIEFGUIDES";
                res.BecameSeasoned = true;
                res.FollowUps.Add("WELLSEASONED");
                return res;
            }
            if (o == 3)
            {
                int hi = 10 - ctx.Difficulty;
                int a = ctx.Random.Next(1, hi);
                int b = ctx.Random.Next(1, hi);
                int c = ctx.Random.Next(1, hi);
                int m = ctx.Random.Next(1, 6);
                int gift = (short)((c + b + a) * 4 * m * (ctx.State.Tribes[tribe].Level + 1));
                ctx.State.Nations[n].Gold += gift;
                res.MessageKey = "CHIEFGIFT";
                res.Gold = gift;
                return res;
            }
            res.MessageKey = "CHIEFAREA";
            res.RevealArea = true;
            return res;
        }
        return res;
    }

    /// <summary>FUN_0005a3f0: an armed unit demands tribute ("EXTORTLAUGH" / "EXTORTNO" / "EXTORTPOOR" / "EXTORTSTUFF").</summary>
    public static VillageResult DemandTribute(NativeContext ctx, int unit, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        var u = ctx.State.Units[unit];
        int n = (int)u.Owner;
        int tribe = ctx.TribeOf(s);
        var rep = ctx.State.Reports;
        int area = ctx.Map.LandArea(u.X, u.Y);
        int ai = area & 0x0F; // DEVIATION: the original indexes the per-area tables with −1 when off land.
        int t = ctx.Tension(tribe, n);
        int d5 = (ushort)((ushort)rep.Words806C4[n] >> 1) + rep.Data808C2[n * 16 + ai];
        if (n == (int)Nation.Spain) d5 = (short)((d5 >> 1) + d5);
        if (ctx.HasFather(n, FoundingFather.HernanCortes)) d5 = (short)((d5 >> 1) + d5);
        int d2 = (short)((t >> 1) + ((rep.Data80912[tribe] >> 1) + rep.Data8092A[tribe * 16 + ai]) * 2);
        int mult = ctx.IsHuman(n) ? ctx.Difficulty + 1 : 1;
        int a = ctx.Random.Next(0, d5);
        int b = ctx.Random.Next(0, d2);
        bool win = b < a;
        int col = ctx.NearestColony(u.X, u.Y, n, area, out _);
        bool canWin = col >= 0 && win;
        VillageResult res;
        if ((canWin || d2 < d5) && t < 75)
        {
            if (canWin || t < 50)
            {
                if ((s.Flags & 0x10) == 0 && canWin)
                {
                    mult *= 2;
                    s.Flags |= 0x10;
                    var econ = ProductionWeights.Compute(ctx, settlement);
                    int g = econ.MostSupplied();
                    var colony = ctx.State.Colonies[col];
                    int amt = Math.Min(econ.Supply[g] * 3 + 10, 100);
                    int cap = colony.Bytes95[0] * 100 + 100;
                    amt = Math.Min(amt, cap - colony.Stock[g]);
                    if (amt < 11) amt = 10;
                    colony.Stock[g] = (short)(colony.Stock[g] + amt);
                    res = new VillageResult("EXTORTSTUFF") { Goods = g, Amount = amt, Colony = col };
                }
                else
                {
                    res = new VillageResult("EXTORTPOOR");
                    mult = 0;
                }
            }
            else res = new VillageResult("EXTORTNO");
        }
        else res = new VillageResult("EXTORTLAUGH");
        NativeAlarm.AddTension(ctx, tribe, n, mult);
        if (!ctx.IsHuman(n)) res.MessageKey = "";
        return res;
    }

    /// <summary>
    /// FUN_0005a7f6 price: (T + 75) × (dwellings×8 + horses×2 + muskets×2 + (strength/8 − dwellings)×2), ×2/3 for
    /// France, less 250 (Jesuit 1000, doubled at a capital) per mission of the nation in the tribe, 1500 for a Jesuit
    /// missionary, 500 at a capital; at least 500.
    /// </summary>
    public static int InciteCost(NativeContext ctx, int unit, int settlement)
    {
        var s = ctx.State.Settlements[settlement];
        int n = ctx.State.Units[unit].NationByte & 0x0F;
        int tribe = ctx.TribeOf(s);
        var tr = ctx.State.Tribes[tribe];
        var rep = ctx.State.Reports;
        int cnt = rep.Data80922[tribe];
        int d3 = ((rep.Data80912[tribe] >> 3) - cnt) * 2 + (sbyte)tr.Bytes00[7] * 2 + (sbyte)tr.Bytes00[8] * 2 + (short)(cnt << 3);
        int price = (ctx.Tension(tribe, n) + 75) * d3;
        if (n == (int)Nation.France) price = price * 2 / 3;
        foreach (var o in ctx.State.Settlements)
        {
            if (o.Owner != s.Owner || (o.Mission & 0x0F) != n) continue;
            int v = (o.Mission & 0x10) != 0 ? 1000 : 250;
            if (o.IsCapital) v *= 2;
            price -= v;
        }
        if ((byte)ctx.State.Units[unit].Specialty == 0x18) price -= 1500;
        if (s.IsCapital) price -= 500;
        return Math.Max(price, 500);
    }

    /// <summary>
    /// FUN_0005a7f6: a missionary incites the tribe against <paramref name="target"/> ("NOCONTACT", "UNFORTUNATE",
    /// "ALREADYSMITE", "INDIANWARFARE"). A human confirms with <paramref name="confirm"/> (INDIANWARPATH2); the
    /// computer always targets the human nation. The missionary is kept.
    /// </summary>
    public static VillageResult InciteNatives(NativeContext ctx, int unit, int settlement, int target, bool confirm = true)
    {
        var s = ctx.State.Settlements[settlement];
        int n = ctx.State.Units[unit].NationByte & 0x0F;
        int tribe = ctx.TribeOf(s);
        int price = InciteCost(ctx, unit, settlement);
        var nation = ctx.State.Nations[n];
        if (ctx.IsHuman(n))
        {
            if ((ctx.Header.GameFlags & 1) != 0) target = ctx.Header.Words4AE[0];
            if ((ctx.Relation((int)s.Owner, target) & 0x20) == 0) return new VillageResult("NOCONTACT") { Target = target };
            if (!confirm) return new VillageResult("") { Amount = price, Target = target };   // 0x5AA7C: declined, silent
            if (nation.Gold < price) return new VillageResult("UNFORTUNATE") { Amount = price };
            if (ctx.Tension(tribe, target) >= 75) return new VillageResult("ALREADYSMITE") { Target = target };
        }
        else
        {
            target = ctx.Header.HumanNation;
            if ((ctx.Relation((int)s.Owner, target) & 0x20) == 0 || ctx.Tension(tribe, target) >= 75 || nation.Gold < price)
                return new VillageResult("");
        }
        NativeAlarm.AddTension(ctx, tribe, target, 100);
        nation.Gold -= price;
        return new VillageResult("INDIANWARFARE") { Gold = -price, Amount = price, Target = target };
    }
}
