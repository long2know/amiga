using Colonization.Game.Engine;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.Reports;

/// <summary>
/// FUN_00043f4c, the LABOR ADVISER summary (Misc[49], subtitle Misc[56] centred at fh + 6, pen 0x91): how many
/// colonists of each job the nation has, counting the specialties (FUN_0004dfb2) of the people in its colonies and
/// of the free colonists (FUN_0004da28, unit +0x17); job 0x1c (none) is added to 0x13 (free colonist). Jobs 0..0x1c
/// except 0x12, 0x13 and 0x17 (0x1c shown as 0x13) fill columns 0x69 wide from (2, 0x19), 8 rows in the first and
/// 9 in the others, 0x12 apart: the job icon with its shadow at (x, y − 1), the expert name at (x + 12, y + 1) pen
/// 0x90 and the count at (x + 0x27, y + fh + 2) pen 0x63. Clicking a cell opens the detail FUN_00043ba6 (any other
/// click or key closes); the summary is redrawn when the detail is dismissed.
/// </summary>
public sealed class LaborReportScene : ReportScene
{
    public const int TitleMisc = 49, SubtitleMisc = 56, EuropeMisc = 53, OnMapMisc = 54, InColoniesMisc = 55;
    public const int CellWidth = 0x69, CellHeight = 0x12, Top = 0x19;

    public LaborReportScene(ReportContext context) : base(context, context.Misc(TitleMisc)) { }

    public override int PageCount => 1;

    /// <summary>Job whose detail page is shown, or −1 for the summary.</summary>
    public int DetailJob { get; private set; } = -1;

    /// <summary>The colonists per specialty (0..0x1c), as counted at 0x43f6e..0x44030.</summary>
    public int[] Counts()
    {
        var c = Context;
        var counts = new int[0x1d];
        foreach (var col in c.State.Colonies)
        {
            if ((int)col.Owner != c.Nation) continue;
            for (int w = 0; w < col.Population; w++)
            {
                int j = c.Colonies.Specialty(col, w);
                if (j >= 0 && j < counts.Length) counts[j]++;
            }
        }
        foreach (var u in c.State.Units)
        {
            if ((int)u.Owner != c.Nation || ColonyTables.JobOfUnitType((int)u.Type) < 0) continue;
            int j = (int)u.Specialty;
            if (j >= 0 && j < counts.Length) counts[j]++;
        }
        counts[0x13] += counts[0x1c];
        return counts;
    }

    /// <summary>The grid cells in drawing order: (job shown, x, y).</summary>
    public IEnumerable<(int Job, int X, int Y)> Cells()
    {
        int col = 0, row = 0;
        for (int k = 0; k <= 0x1c; k++)
        {
            if (k is 0x13 or 0x17 or 0x12) continue;
            int job = k == 0x1c ? 0x13 : k;
            yield return (job, 2 + col * CellWidth, Top + row * CellHeight);
            row++;
            if (row >= (col == 0 ? 8 : 9))
            {
                row = 0;
                if (++col >= 3) yield break;
            }
        }
    }

    protected override bool Click(int x, int y)
    {
        if (DetailJob >= 0)
        {
            DetailJob = -1;
            return true;
        }
        if (x >= 0x11e && y >= 0xb8) return false;
        foreach (var (job, cx, cy) in Cells())
            if (x >= cx && x < cx + CellWidth && y >= cy && y < cy + CellHeight)
            {
                DetailJob = job;
                return true;
            }
        return false;
    }

    /// <summary>Shows the detail of <paramref name="job"/> (as clicking its cell does).</summary>
    public void ShowDetail(int job) => DetailJob = job;

    protected override bool Key(int key)
    {
        if (DetailJob < 0) return false;
        DetailJob = -1;
        return true;
    }

    protected override void DrawPage(Surface s, int page)
    {
        if (DetailJob >= 0)
        {
            DrawDetail(s, DetailJob);
            return;
        }
        Draw.Centred(s, Misc(SubtitleMisc), 0, 0x140, Fh + 6, 0x91);
        var counts = Counts();
        foreach (var (job, x, y) in Cells())
        {
            Draw.ShadowIcon(s, ReportDraw.JobIcon(job), x, y - 1);
            Draw.Text(s, Context.Rules.Jobs[job].ExpertName, x + 12, y + 1, 0x90);
            Draw.Text(s, counts[job].ToString(), x + 0x27, y + Fh + 2, 0x63);
        }
    }

    /// <summary>
    /// FUN_00043ba6(nation, job, count): "(Expert)" under the title; the icon at (2, 0x18) and "Name: count" at
    /// (0xe, 0x1e) pen 0x90; "In Europe", "On map", "In colonies" (Misc[53..55]) at x 0xa0 from 0x19, fh + 1 apart,
    /// with their values at 0x11d (0xff in English); then "colony: n" for each colony that has some, 3 per row
    /// 0x69 apart from (2, 0x41), 9 apart, at most 10 rows, pen 0x63. Free units count in a colony when they stand
    /// on its tile (FUN_0004dbe0), in Europe when off the map (FUN_00020e28).
    /// </summary>
    private void DrawDetail(Surface s, int job)
    {
        var c = Context;
        int shownJob = job == 0x13 ? 0x1c : job;
        var colonies = c.State.Colonies;
        var perColony = new int[colonies.Count];
        int europe = 0, onMap = 0;
        for (int i = 0; i < colonies.Count; i++)
        {
            var col = colonies[i];
            if ((int)col.Owner != c.Nation) continue;
            for (int w = 0; w < col.Population; w++)
            {
                int j = c.Colonies.Specialty(col, w);
                if (j == job || j == shownJob) perColony[i]++;
            }
        }
        foreach (var u in c.State.Units)
        {
            if ((int)u.Owner != c.Nation || ColonyTables.JobOfUnitType((int)u.Type) < 0) continue;
            int j = (int)u.Specialty;
            if (j != job && j != shownJob) continue;
            if (!c.OnMap(u)) europe++;
            else
            {
                int at = c.Colonies.ColonyAt(u.X, u.Y);
                if (at >= 0) perColony[at]++;
                else onMap++;
            }
        }
        int inColonies = perColony.Sum();
        int total = europe + onMap + inColonies;

        var info = c.Rules.Jobs[job];
        Draw.Centred(s, "(" + info.ExpertName + ")", 0, 0x140, Fh + 6, 0x91);
        Draw.ShadowIcon(s, ReportDraw.JobIcon(job), 2, 0x18);
        Draw.Text(s, info.Name + ": " + total, 0xe, 0x1e, 0x90);
        int vx = c.LanguageCode == 1 ? 0xff : 0x11d;
        int[] values = [europe, onMap, inColonies];
        for (int k = 0; k < 3; k++)
        {
            int y = 0x19 + k * (Fh + 1);
            Draw.Text(s, Misc(EuropeMisc + k) + ": ", 0xa0, y, 0x90);
            Draw.Text(s, values[k].ToString(), vx, y, 0x90);
        }
        int n = 0;
        for (int i = 0; i < colonies.Count && n < 30; i++)
        {
            if (perColony[i] == 0) continue;
            Draw.Text(s, colonies[i].Name + ": " + perColony[i], 2 + CellWidth * (n % 3), 0x41 + 9 * (n / 3), 0x63);
            n++;
        }
    }
}

/// <summary>
/// The ECONOMIC ADVISER (Misc[50]): FUN_000445e4 "European Trade" (Misc[206]) then FUN_000443b0 "Cargo in Port"
/// (Misc[207], header FUN_000442a4) for the nation's colonies, 17 per page.
/// <para>European Trade: column lines at x 0x43 (y 0x19..0xa1) and rows every 8 from 0x21, pen 0x70; headers at
/// y 0x19 pen 0x90: Tons (Misc[58]) at 0x4c, Gold (Misc[59]) right at 0x91, Bid/Ask (Misc[203]/[204]) at 0xaa and
/// 0xdc (0xeb outside English). Per goods: name at 2; tons (TradeTotals[16 + g]) right at 0x5c and gold
/// (TradeTotals[g]) + "$" right at 0x91, pen 0xa (0xc and negated when negative), values ≥ 10000 as thousands
/// with "K"; the bid FUN_0006c8bc and ask FUN_0006c87e + "$" right at 0xc8 / 0xfb in pen 0x63.</para>
/// <para>Cargo in Port: line at x 0x57 (0x19..0xb2), the goods icons 0x17 + i at (0x5a + 14i, 0x1b) with lines
/// at 0x65 + 14i, rows every 8 from 0x2a; per colony its name at (2, y + 2) pen 0x90 and each stock at
/// 0x55 + 14i, indented 4 px per missing digit below 1000 (pen 0 for none, 0x63, 0x90 from 100; "n K" pen 0xe
/// from 1000).</para>
/// </summary>
public sealed class EconomicReportScene : ReportScene
{
    public const int TitleMisc = 50, TradeMisc = 206, CargoMisc = 207, TonsMisc = 58, GoldMisc = 59, BidMisc = 203,
        AskMisc = 204, ColoniesPerPage = 17;

    public EconomicReportScene(ReportContext context) : base(context, context.Misc(TitleMisc)) { }

    private List<Colony> Owned => Context.State.Colonies.Where(c => (int)c.Owner == Context.Nation).ToList();

    public override int PageCount => 1 + Math.Max(1, (Owned.Count + ColoniesPerPage - 1) / ColoniesPerPage);

    /// <summary>Thousands with "K" from 10000 (0x44768..).</summary>
    public static string Amount(int v) => v >= 10000 ? v / 1000 + "K" : v.ToString();

    protected override void DrawPage(Surface s, int page)
    {
        if (page == 0) DrawTrade(s);
        else DrawCargo(s, page - 1);
    }

    private void DrawTrade(Surface s)
    {
        var c = Context;
        var n = c.NationState(c.Nation);
        Draw.Centred(s, Misc(TradeMisc), 0, 0x140, Fh + 6, 0x91);
        Draw.VLine(s, 0x43, 0x19, 0xa1, 0x70);
        for (int i = 0; i < 17; i++) Draw.HLine(s, 2, 0x138, 0x21 + 8 * i, 0x70);
        Draw.Text(s, Misc(TonsMisc), 0x4c, 0x19, 0x90);
        Draw.Right(s, Misc(GoldMisc), 0x91, 0x19, 0x90);
        Draw.Text(s, Misc(BidMisc), 0xaa, 0x19, 0x90);
        Draw.Text(s, Misc(AskMisc), c.LanguageCode == 1 ? 0xdc : 0xeb, 0x19, 0x90);
        for (int g = 0; g < 16; g++)
        {
            int y = 0x21 + 8 * g + 2;
            Draw.Text(s, c.Rules.Cargo[g].Name, 2, y, 0x90);
            int tons = n.TradeTotals[16 + g], gold = n.TradeTotals[g];
            Draw.Right(s, Amount(Math.Abs(tons)), 0x5c, y, tons >= 0 ? 0xa : 0xc);
            Draw.Right(s, Amount(Math.Abs(gold)) + "$", 0x91, y, gold >= 0 ? 0xa : 0xc);
            Draw.Right(s, c.Market.SellPrice(c.Nation, g) + "$", 0xc8, y, 0x63);
            Draw.Right(s, c.Market.AskPrice(c.Nation, g) + "$", 0xfb, y, 0x63);
        }
    }

    private void DrawCargo(Surface s, int page)
    {
        Draw.Centred(s, Misc(CargoMisc), 0, 0x140, Fh + 6, 0x91);
        Draw.VLine(s, 0x57, 0x19, 0xb2, 0x70);
        for (int i = 0; i < 16; i++)
        {
            Draw.Icon(s, 0x17 + i, 0x5a + 14 * i, 0x1b);
            Draw.VLine(s, 0x65 + 14 * i, 0x19, 0xb2, 0x70);
        }
        for (int i = 0; i < 18; i++) Draw.HLine(s, 2, 0x137, 0x2a + 8 * i, 0x70);
        int y = 0x2a;
        foreach (var col in Owned.Skip(page * ColoniesPerPage).Take(ColoniesPerPage))
        {
            Draw.Text(s, col.Name, 2, y + 2, 0x90);
            for (int i = 0; i < 16; i++)
            {
                int v = col.Stock[i];
                int x = 0x55 + 14 * i;
                int pen = v == 0 ? 0 : v >= 100 ? 0x90 : 0x63;
                string text = v.ToString();
                x += (v < 1000 ? 4 : 0) + (v < 100 ? 4 : 0) + (v < 10 ? 4 : 0);
                if (v >= 1000)
                {
                    text = v / 1000 + " K";
                    pen = 0xe;
                    x += 4;
                }
                Draw.Text(s, text, x, y + 2, pen);
            }
            y += 8;
        }
    }
}

/// <summary>
/// The COLONY ADVISER (Misc[51]): FUN_00044d90 "Military Garrisons" (Misc[208]) pages then FUN_00044a48 "Sons of
/// Liberty" (Misc[209]) pages, 9 colonies per page from y 0x14, 0x11 apart. Each row: the colony badge
/// (FUN_000265ac) at (4, y) and its name at (0x19, y + 7) pen 0x90.
/// <para>Garrisons: the land units with attack ≥ 1 on the colony tile from the bottom of the stack, unit figures
/// (FUN_00025a02) from x 0x6e while x ≤ 0x12c, clamp(0xd2 / n, 1, 0x12) apart, n = FUN_00024790(stack, 10).</para>
/// <para>Sons of Liberty: icon 0x7c at (0x6e, y + 2) and "n%" (FUN_0004d3ae) after it; "Newspaper" (building 20)
/// or "Press" (Misc[202], building 19) at (0x99, y + 7); the bell 0x3f at (0xd2, y + 2) and the bell production
/// after it; the statesmen (occupation 0x11) as shadowed job icons from (0xfa, y + 1), 12 apart.</para>
/// </summary>
public sealed class ColonyReportScene : ReportScene
{
    public const int TitleMisc = 51, GarrisonMisc = 208, SonsMisc = 209, PressMisc = 202, RowsPerPage = 9;

    public ColonyReportScene(ReportContext context) : base(context, context.Misc(TitleMisc)) { }

    private List<Colony> Owned => Context.State.Colonies.Where(c => (int)c.Owner == Context.Nation).ToList();

    /// <summary>Pages per half (garrisons, then Sons of Liberty).</summary>
    public int HalfPages => Math.Max(1, (Owned.Count + RowsPerPage - 1) / RowsPerPage);

    public override int PageCount => HalfPages * 2;

    /// <summary>The garrison of a colony drawn by the report, bottom of the stack first.</summary>
    public List<Unit> Garrison(Colony col)
    {
        var list = new List<Unit>();
        var units = Context.State.Units;
        var stack = Context.Stacks.UnitsAt(col.X, col.Y);
        for (int i = stack.Count - 1; i >= 0; i--)
        {
            var u = units[stack[i]];
            if (Context.Rules.Units[(int)u.Type].Attack >= 1 && !IsShip(u.Type)) list.Add(u);
        }
        return list;
    }

    private static bool IsShip(UnitType t) => t >= UnitType.Caravel && t <= UnitType.ManOWar;

    protected override void DrawPage(Surface s, int page)
    {
        bool sons = page >= HalfPages;
        int part = sons ? page - HalfPages : page;
        Draw.Centred(s, Misc(sons ? SonsMisc : GarrisonMisc), 0, 0x140, Fh + 6, 0x91);
        int y = 0x14;
        foreach (var col in Owned.Skip(part * RowsPerPage).Take(RowsPerPage))
        {
            Draw.ColonyBadge(s, col, 4, y);
            Draw.Text(s, col.Name, 0x19, y + 7, 0x90);
            if (sons) DrawSons(s, col, y);
            else DrawGarrison(s, col, y);
            y += 0x11;
        }
    }

    private void DrawGarrison(Surface s, Colony col, int y)
    {
        var garrison = Garrison(col);
        int n = garrison.Count(u => Context.Rules.Units[(int)u.Type].Attack > 1);
        int step = Math.Clamp(0xd2 / Math.Max(1, n), 1, 0x12);
        int x = 0x6e;
        foreach (var u in garrison)
        {
            if (x > 0x12c) break;
            Draw.UnitFigure(s, u, x, y);
            x += step;
        }
    }

    private void DrawSons(Surface s, Colony col, int y)
    {
        var c = Context;
        Draw.Icon(s, 0x7c, 0x6e, y + 2);
        Draw.Text(s, c.Colonies.SonsOfLiberty(col) + "%", 0x70 + Draw.IconWidth(0x7c) + 3, y + 7, 0x90);
        if (ColonyContext.Has(col, 20)) Draw.Text(s, c.Rules.Buildings[20].Name, 0x99, y + 7, 0x90);
        else if (ColonyContext.Has(col, 19)) Draw.Text(s, Misc(PressMisc), 0x99, y + 7, 0x90);
        Draw.Icon(s, 0x3f, 0xd2, y + 2);
        Draw.Text(s, c.BellProduction(col).ToString(), 0xd4 + Draw.IconWidth(0x3f) + 3, y + 7, 0x90);
        int x = 0xfa;
        for (int w = 0; w < col.Population; w++)
        {
            if (c.Colonies.Occupation(col, w) != 0x11) continue;
            Draw.ShadowIcon(s, ReportDraw.JobIcon(c.Colonies.Specialty(col, w)), x, y + 1, 7);
            x += 12;
        }
    }
}
