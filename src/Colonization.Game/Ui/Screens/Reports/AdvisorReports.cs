using Colonization.Game.Engine;
using Colonization.Game.Logic.Politics;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.Reports;

/// <summary>
/// FUN_00042d3e, INDIAN ADVISER REPORT (Misc[29]). One row per tribe the nation has met (relation bit 0x20,
/// FUN_0003d7e8) or that is extinct (tribe +3 bit 7), from y 0x19, 0x15 apart:
/// <list type="bullet">
/// <item>the face 0x72 + attitude (FUN_00050cc0 of the tension FUN_00050cec; 3 when extinct) at (10, y);</item>
/// <item>"Tribe: " (+ "Extinct", Misc[130]) outlined in the tribe colour 0x76cda (pen 0xc for tribe 6) at (0x1e, y + 3);</item>
/// <item>the level name (0x7f852) right-aligned at 0x136, pen 0x32;</item>
/// <item>at y + 3 + fh + 2, pen 0x32: "n settlement(s)" at 0x28, "n Mission(s)" (Misc[27]/[28], missions of this
/// nation, settlement +5 &amp; 0xf) at 0x60, "(stock +7 + armed braves 0x14/0x16)·50 Muskets" at 0x98 and
/// "n Horse Herds" (+8, Misc[45]) at 0xd0, each only when non-zero.</item>
/// </list>
/// </summary>
public sealed class IndianReportScene : ReportScene
{
    public const int TitleMisc = 29, ExtinctMisc = 130, MissionMisc = 27, MissionsMisc = 28, HorseHerdsMisc = 45;

    public IndianReportScene(ReportContext context) : base(context, context.Misc(TitleMisc)) { }

    public override int PageCount => 1;

    /// <summary>FUN_00050cc0: 0 content, 1 wary/displeased, 2 angry, 3 hostile (tension &lt; 25, 50, 75).</summary>
    public static int Attitude(int tension) => Logic.Natives.NativeContext.Attitude(tension);

    /// <summary>Tribes listed in the report, in order.</summary>
    public IEnumerable<int> ShownTribes()
    {
        var st = Context.State;
        for (int t = 0; t < GameState.TribeCount; t++)
        {
            bool met = (st.Nations[Context.Nation].Relations[4 + t] & RelationBits.Contact) != 0;
            bool extinct = (st.Tribes[t].Bytes00[3] & 0x80) != 0;
            if (met || extinct) yield return t;
        }
    }

    protected override void DrawPage(Surface s, int page)
    {
        var c = Context;
        var st = c.State;
        int nation = c.Nation;
        int row = 0x19;
        foreach (int t in ShownTribes())
        {
            var tribe = st.Tribes[t];
            int tn = 4 + t;
            bool extinct = (tribe.Bytes00[3] & 0x80) != 0;
            int attitude = extinct ? 3 : Attitude(tribe.Tension[nation]);
            Draw.Icon(s, 0x72 + attitude, 10, row);
            int y = row + 3;
            int colour = t == 6 ? 0xc : c.Rules.Tribes[t].ColorIndex;
            string name = c.Rules.Tribes[t].Name + ": " + (extinct ? Misc(ExtinctMisc) : "");
            Draw.Outlined(s, name, 0x1e, y, colour);
            if (!extinct)
            {
                int level = tribe.Level < c.Rules.Levels.Count ? tribe.Level : 0;
                var lv = c.Rules.Levels[level];
                Draw.Outlined(s, lv.Name, 0x136 - Draw.Width(lv.Name), y, 0x32);

                int y2 = y + Fh + 2;
                int settlements = 0, missions = 0;
                foreach (var set in st.Settlements)
                {
                    if ((int)set.Owner != tn) continue;
                    settlements++;
                    if ((set.Mission & 0xf) == nation) missions++;
                }
                int muskets = tribe.Bytes00[7];
                foreach (var u in st.Units)
                    if ((int)u.Owner == tn && (u.Type == UnitType.ArmedBraves || u.Type == UnitType.MountedWarriors)) muskets++;
                muskets *= 50;

                Draw.Outlined(s, settlements + " " + (settlements == 1 ? lv.Settlement : lv.Settlements), 0x28, y2, 0x32);
                if (missions != 0)
                    Draw.Outlined(s, missions + " " + Misc(missions == 1 ? MissionMisc : MissionsMisc), 0x60, y2, 0x32);
                if (muskets != 0)
                    Draw.Outlined(s, muskets + " " + c.Rules.Cargo[(int)Goods.Muskets].Name, 0x98, y2, 0x32);
                if (tribe.Bytes00[8] != 0)
                    Draw.Outlined(s, tribe.Bytes00[8] + " " + Misc(HorseHerdsMisc), 0xd0, y2, 0x32);
            }
            row += 0x15;
        }
    }
}

/// <summary>
/// FUN_000433ac, RELIGIOUS ADVISER REPORT (Misc[30]): the crosses accumulated (nation +0x2e) as a row of cross
/// icons 0x39 out of the crosses needed for the next convert (+0x30), FUN_00022630(0x39, need, have, 10, 0x19,
/// 0x12c, 0, 0, 1). With the cheat flag 0x2000 "(%d of %d)" (0x781ac) is printed over it in pen 0xf.
/// </summary>
public sealed class ReligiousReportScene : ReportScene
{
    public const int TitleMisc = 30;

    public ReligiousReportScene(ReportContext context) : base(context, context.Misc(TitleMisc)) { }

    public override int PageCount => 1;

    protected override void DrawPage(Surface s, int page)
    {
        var n = Context.NationState(Context.Nation);
        Draw.IconBar(s, 0x39, n.Word30, n.Word2E, 10, 0x19, 0x12c, 0, 0, 1);
        if ((Context.Header.GameFlags & 0x2000) != 0)
            Draw.Text(s, $"({n.Word2E} of {n.Word30})", 10, 0x19, 0xf);
    }
}

/// <summary>
/// FUN_000434a0, CONTINENTAL CONGRESS ACTIVITIES (Misc[37]).
/// <list type="number">
/// <item>(4, 0x19) pen 0x90: before the declaration "Next Continental Congress Session: (father)" (Misc[112], the
/// father being debated +0x12); after it, until the intervention arrives, "&lt;nation&gt; Intervention: "
/// (Misc[113]; French puts the name last). The bells needed are FUN_0002f928 (at least the bells held once the
/// intervention arrived); the cheat flag 0x2000 adds " (n in N)".</item>
/// <item>The bells as a row of icons 0x3f: FUN_00022630(0x3f, need, min(need, bells), 4, fh + 0x1b, 0x12c, 0, 0, 1).</item>
/// <item>"Rebel Sentiment: r%   Tory Sentiment: t%" and the population (0x806b4, at least 1) split by the rebel
/// percentage as icons 0x7c / 0x7d (FUN_00022874, gap 4).</item>
/// <item>When any regulars/dragoons/men-of-war/artillery remain in 0x7a4b6..: "&lt;adj&gt; Expeditionary Force: "
/// and their icons with counts; the same for the intervention force 0x7a4be.. (Misc[111]).</item>
/// <item>"Founding Fathers: " and the names of the fathers held in 4 columns 0x4e apart, pen 0x63.</item>
/// </list>
/// Closing it opens the portrait gallery FUN_0002f11e(nation, -1) (when 0x78398 and 0x82786 are clear).
/// </summary>
public sealed class CongressReportScene : ReportScene
{
    public const int TitleMisc = 37, NextSessionMisc = 112, InterventionMisc = 113, InMisc = 26, RebelMisc = 69,
        ToryMisc = 70, SentimentMisc = 71, ExpeditionaryMisc = 85, InterventionForceMisc = 111, FathersMisc = 89;

    public CongressReportScene(ReportContext context) : base(context, context.Misc(TitleMisc)) { }

    public override int PageCount => 1;

    /// <summary>Bells needed and held as shown by the bar (d6 / d5 at 0x435de..0x4360e).</summary>
    public (int Need, int Have) Bells()
    {
        var n = Context.NationState(Context.Nation);
        int need = Context.BellsNeeded(Context.Nation);
        int bells = n.Words0C[0];
        if (Context.InterventionArrived) need = Math.Max(need, bells);
        return (need, Math.Min(need, bells));
    }

    /// <summary>Rebels and Tories among the population 0x806b4 (at least 1) at the rebel percentage 0x7a4ac.</summary>
    public (int Rebels, int Tories) Sentiment()
    {
        int pop = Math.Max(1, (int)Context.State.Reports.PerNation806AC[2][Context.Nation]);
        int rebels = Context.Header.Word4AC * pop / 100;
        return (rebels, pop - rebels);
    }

    protected override void DrawPage(Surface s, int page)
    {
        var c = Context;
        var h = c.Header;
        var n = c.NationState(c.Nation);
        bool french = c.LanguageCode == 2;
        string line = "";
        if (!c.Declared)
        {
            line = Misc(NextSessionMisc) + ": ";
            int f = n.Words0C[3];
            if (f >= 0 && f < c.Rules.Fathers.Count) line += "(" + c.Rules.Fathers[f].Name + ")";
        }
        else if (!c.InterventionArrived)
        {
            string name = c.NationName(h.Words4AE[1] is >= 0 and < 12 ? h.Words4AE[1] : 0);
            line = (french ? Misc(InterventionMisc) + " " + name : name + " " + Misc(InterventionMisc)) + ": ";
        }
        var (need, have) = Bells();
        if ((h.GameFlags & 0x2000) != 0) line += " (" + (need - have) + " " + Misc(InMisc) + " " + need + ")";
        Draw.Text(s, line, 4, 0x19, 0x90);

        int y = Fh + 0x1b;
        Draw.IconBar(s, 0x3f, need, have, 4, y, 0x12c, 0, 0, 1);
        y += Draw.IconHeight(0x3f) + 0xe;

        var (rebels, tories) = Sentiment();
        string sentiment = Misc(RebelMisc) + " " + Misc(SentimentMisc) + ": " + h.Word4AC + "%" + "   " +
            Misc(ToryMisc) + " " + Misc(SentimentMisc) + ": " + (100 - h.Word4AC) + "%";
        Draw.Text(s, sentiment, 4, y, 0x90);
        y += Fh + 2;
        Draw.IconList(s, [new(0x7c, rebels), new(0x7d, tories)], 4, y, 0x12c, 4);
        int y5 = y + Draw.IconHeight(0x7c) + 0xe;

        var rf = h.RoyalForce;
        var units = c.Rules.Units;
        if (rf[0] + rf[1] + rf[2] + rf[3] != 0)
        {
            string adj = c.NationAdjective(c.Nation);
            string t = (french ? Misc(ExpeditionaryMisc) + " " + adj : adj + " " + Misc(ExpeditionaryMisc)) + ": ";
            Draw.Text(s, t, 4, y5, 0x90);
            int y6 = y5 + Fh + 2;
            Draw.ForceLabels = true;
            Draw.IconList(s,
            [
                new(units[(int)UnitType.Regular].Icon, rf[0]), new(units[(int)UnitType.Cavalry].Icon, rf[1]),
                new(units[(int)UnitType.Artillery].Icon, rf[3]), new(units[(int)UnitType.ManOWar].Icon, rf[2]),
            ], 4, y6, 0x12c, 4);
            Draw.ForceLabels = false;
            y5 = y6 + Draw.IconHeight(0x7c) + 0xe;
        }
        if (rf[4] + rf[5] + rf[6] + rf[7] != 0)
        {
            string name = c.NationName(h.Words4AE[1] is >= 0 and < 12 ? h.Words4AE[1] : 0);
            string t = (french ? Misc(InterventionForceMisc) + " " + name : name + " " + Misc(InterventionForceMisc)) + ": ";
            Draw.Text(s, t, 4, y5, 0x90);
            int y6 = y5 + Fh + 2;
            Draw.ForceLabels = true;
            Draw.IconList(s,
            [
                new(units[(int)UnitType.ContinentalArmy].Icon, rf[4]), new(units[(int)UnitType.ContinentalCavalry].Icon, rf[5]),
                new(units[(int)UnitType.Artillery].Icon, rf[7]), new(units[(int)UnitType.ManOWar].Icon, rf[6]),
            ], 4, y6, 0x12c, 4);
            Draw.ForceLabels = false;
            y5 = y6 + Draw.IconHeight(0x7c) + 0xe;
        }

        Draw.Text(s, Misc(FathersMisc) + ": ", 4, y5, 0x90);
        int col = 0, x = 4, fy = y5 + Fh + 2;
        for (int f = 0; f < 25; f++)
        {
            if (!c.HasFather(c.Nation, f)) continue;
            Draw.Text(s, c.Rules.Fathers[f].Name, x, fy, 0x63);
            col++;
            x += 0x4e;
            if (col >= 4)
            {
                col = 0;
                fy += Fh + 2;
                x = 4;
            }
        }
    }
}
