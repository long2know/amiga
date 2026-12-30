using Colonization.Game.State;

namespace Colonization.Game.Logic.Natives;

/// <summary>Lost City Rumour outcomes ("LOSTCITY1".."LOSTCITY9", "BURIAL1".."BURIAL3", hunk45_start @ 0x2BD40).</summary>
public static class LostCityRumours
{
    /// <summary>LOSTCITY1: Fountain of Youth.</summary>
    public const int FountainOfYouth = 1;
    /// <summary>LOSTCITY2: Seven Cities of Cibola (treasure train).</summary>
    public const int Cibola = 2;
    /// <summary>LOSTCITY3: small treasure (gold).</summary>
    public const int SmallTreasure = 3;
    /// <summary>LOSTCITY4: native burial mounds.</summary>
    public const int BurialMounds = 4;
    /// <summary>LOSTCITY5: the expedition vanishes.</summary>
    public const int Vanished = 5;
    /// <summary>LOSTCITY6: nothing but rumours.</summary>
    public const int Nothing = 6;
    /// <summary>LOSTCITY7: trinkets (a little gold).</summary>
    public const int Trinkets = 7;
    /// <summary>LOSTCITY8: native burial ground desecrated (tension).</summary>
    public const int BurialGround = 8;
    /// <summary>LOSTCITY9: a free colonist.</summary>
    public const int FreeColonist = 9;

    /// <summary>Immigrants delivered by the Fountain of Youth (8 × FUN_00071580).</summary>
    public const int FountainImmigrantCount = 8;

    /// <summary>
    /// hunk45_start(unit, x, y): resolves the rumour at (x, y) entered by <paramref name="unit"/> for the current player.
    /// <paramref name="enterMounds"/> is the human's answer to the burial mounds dialog (computer players always enter).
    /// The caller removes the rumour from the map, delivers the fountain immigrants and reveals the area.
    /// When <paramref name="askEnterMounds"/> is given, the burial mounds outcome shows no LOSTCITY4 message;
    /// instead the callback asks the LOSTCITY4 question at the original moment (FUN_0001d01a, answer 1 = search,
    /// before the rumour's tension is applied) and its answer replaces <paramref name="enterMounds"/>.
    /// </summary>
    public static RumourResult Explore(NativeContext ctx, int unit, int x, int y, bool enterMounds = true,
        Func<bool>? askEnterMounds = null)
    {
        var st = ctx.State;
        var u = st.Units[unit];
        int p = st.Header.CurrentPlayer;
        int owner = u.NationByte & 0x0F;
        int diff = ctx.Difficulty;
        var result = new RumourResult();

        int s = u.Type == UnitType.Scout ? 1 : 0;
        if (s != 0 && (byte)u.Specialty == (byte)Job.Scout) s++;
        bool desoto = false;
        if (ctx.HasFather(p, FoundingFather.HernandoDeSoto) && s != 0)
        {
            desoto = true;
            s++;
        }
        result.DeSoto = desoto;
        ctx.RumourCounter++;
        ctx.Randomize();

        int iter = 0, o, q, gold = 0, treasure = 0, tensionTribe = -1, tension = 0;
        bool reveal = false;
        while (true)
        {
            iter = Math.Min(iter + 1, 3);
            o = Math.Max(ctx.Random.Next(1, 9), iter);
            q = s * 10 + ctx.Random.Next(1, 100);
            int t = ctx.Map.EffectiveType(x, y);
            if (o == Vanished && ctx.Random.Next(1, s + 1) != 1)
            {
                if (desoto) continue;
                o = Nothing;
            }
            if (o == BurialGround && ctx.Random.Next(1, s + 1) != 1)
            {
                if (desoto) continue;
                o = Nothing;
            }
            if (o == FountainOfYouth)
            {
                if ((t > 0x17 || (t & 7) < 4 || ctx.RumourCounter < 4) && !desoto)
                    o = q < 11 ? Vanished : Nothing;
                if ((st.Header.GameFlags & 1) != 0) o = Cibola;
            }
            if (o == Cibola)
            {
                // 0x2BEE0: Cibola needs hills/mountains or a ‘1’ sub-type of a land terrain (De Soto: 50%).
                bool ok = t == 0x1B || t == 0x1C || (t < 0x18 && (t & 7) == 1);
                if (desoto && ctx.Random.Next(0, 2) == 0) ok = true;
                if (ok && ctx.RumourCounter != 0 && ctx.CibolaCounter < 7)
                {
                    int amount = s * 10 + ctx.Random.Next(1, 20) + 20;
                    int tu = ctx.CreateUnit(UnitType.Treasure, owner, u.X, u.Y);
                    if (tu < 0) return Finish(ctx, result, o, 0);
                    st.Units[tu].Specialty = (Job)(byte)amount;
                    ctx.CibolaCounter++;
                    treasure = amount;
                    result.TreasureUnit = tu;
                    reveal = true;
                }
                else o = q < 11 ? Vanished : q < 25 ? BurialGround : Nothing;
            }
            if (o == BurialGround)
            {
                if (desoto) continue;
                // DEVIATION: the original tests the returned settlement INDEX (< 3) rather than the distance; with no
                // settlement at all it would read stale globals, which is treated as "nothing" here.
                int idx = ctx.NearestSettlement(u.X, u.Y, -1, -1, out _);
                if (idx >= 0 && idx < 3)
                {
                    int tribeNation = (int)st.Settlements[idx].Owner;
                    tensionTribe = tribeNation - 4;
                    tension = (diff - s) * 5 + ctx.Random.Next(1, 6) + 5;
                    if ((ctx.Relation(p, tribeNation) & 0x20) == 0)
                    {
                        tensionTribe = -1;
                        o = Nothing;
                    }
                }
                else o = Nothing;
            }
            if (o == SmallTreasure)
            {
                int a = ctx.Random.Next(1, 8), b = ctx.Random.Next(1, 8), c = ctx.Random.Next(1, 8);
                gold = (c + b + a) * 10;
                if (s != 0) gold = (short)(gold * (s + 2)) >> 1;
            }
            if (o == Trinkets)
            {
                int a = ctx.Random.Next(1, 10), b = ctx.Random.Next(1, 10), c = ctx.Random.Next(1, 10), d = ctx.Random.Next(1, 10);
                gold = (d + c + b + a) * 2;
            }
            if (o == Vanished)
            {
                if (st.Reports.PerNation806AC[2][p] < 5 && st.Reports.ColoniesPerNation[p] < 3) o = Nothing;
                if (u.Type == UnitType.Pioneer && st.Reports.PerNation806AC[2][p] < 9 && ctx.Random.Next(1, 2) == 1)
                    o = Nothing;
                // 0x7A51A bit 6: the first "vanish" of every player becomes burial mounds instead.
                if ((st.Players[p].Byte30 & 0x40) == 0)
                {
                    st.Players[p].Byte30 |= 0x40;
                    o = BurialMounds;
                }
            }
            if (o == Vanished && desoto) o = Nothing;
            if (o != Nothing || !desoto) break;
        }

        result.Outcome = o;
        if (o == BurialMounds && askEnterMounds != null) enterMounds = askEnterMounds();
        else ctx.Post(result.MessageKey, p, -1, gold != 0 ? gold : treasure * 100);
        if (tension != 0 && tensionTribe >= 0)
        {
            NativeAlarm.AddTension(ctx, tensionTribe, owner, tension);
            result.AngeredTribe = tensionTribe;
        }

        if (o == BurialMounds && enterMounds)
        {
            int d5 = -1;
            int idx = ctx.NearestSettlement(x, y, -1, -1, out int dist);
            if (idx >= 0 && ctx.Random.Next(1, NativeContext.Asl16(dist + 5, s)) < 4)
                d5 = (int)st.Settlements[idx].Owner - 4;
            if (idx >= 0 && (ctx.Relation(p, (int)st.Settlements[idx].Owner) & 0x20) == 0) d5 = -1;
            int burial;
            if (q < 25)
            {
                burial = 1;
                gold = 0;
            }
            else if (q < 50 || (d5 < 0 && q < 65))
            {
                burial = 2;
                int a = ctx.Random.Next(1, 8), b = ctx.Random.Next(1, 8), c = ctx.Random.Next(1, 8);
                gold = (c + b + a) * 10;
            }
            else
            {
                burial = 3;
                treasure = (s * 2 + ctx.Random.Next(1, 8)) * 2 + 20;
                int tu = ctx.CreateUnit(UnitType.Treasure, owner, u.X, u.Y);
                if (tu < 0) return Finish(ctx, result, o, 0);
                st.Units[tu].Specialty = (Job)(byte)treasure;
                result.TreasureUnit = tu;
                reveal = true;
            }
            result.BurialKey = "BURIAL" + burial;
            ctx.Post(result.BurialKey, p, -1, gold != 0 ? gold : treasure * 100);
            if (d5 >= 0)
            {
                result.Desecrated = true;
                result.AngeredTribe = d5;
                ctx.Post("SCREWED", p, d5);
                NativeAlarm.AddTension(ctx, d5, p, 100);
            }
        }

        if (o == FountainOfYouth) result.FountainImmigrants = FountainImmigrantCount;
        else if (o == Vanished)
        {
            ctx.DeleteUnit(unit);
            result.UnitLost = true;
            reveal = true;
        }
        else if (o == FreeColonist)
        {
            int newUnit = ctx.CreateUnit(UnitType.Colonist, owner, x, y);
            if (newUnit < 0) return Finish(ctx, result, o, 0);
            result.NewUnit = newUnit;
        }
        return Finish(ctx, result, o, gold, treasure, reveal);
    }

    private static RumourResult Finish(NativeContext ctx, RumourResult r, int o, int gold, int treasure = 0, bool reveal = false)
    {
        r.Outcome = o;
        r.TreasureAmount = treasure * 100;
        r.Gold = gold;
        r.RevealArea = reveal;
        if (gold != 0) ctx.State.Nations[ctx.State.Header.CurrentPlayer].Gold += gold;
        return r;
    }
}
