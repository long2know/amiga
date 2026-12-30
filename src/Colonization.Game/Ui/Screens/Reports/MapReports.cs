using Colonization.Game.Engine;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.Reports;

/// <summary>
/// FUN_00045196, NAVAL ADVISER REPORT (Misc[52], header FUN_00044ff8): columns Ship / Cargo / Location /
/// Destination (Misc[61..64]) centred in (2, 0x50), (0x52, 0x50), (0xa2, 0x50), (0xf2, 0x4c) at y 0x1b pen 0x90,
/// separated by lines at 0x52, 0xa2, 0xf2 (y 0x19..0xb4) and rows every 0x14 from 0x28, pen 0x70. Seven rows per
/// page from y 0x2a: the nation's ships, and its land units standing at sea (FUN_00025176, i.e. aboard ships).
/// Ships draw their figure at (2, y), their name at (0x1a, y + 6) and the goods in their holds as icons
/// (0x27 below 100, else 0x17) + goods at (0x58 + 12i, y + 3); land units draw at (0x58, y) and their name at
/// (0x70, y + 6), pen 0x63. The location (FUN_0002a460) and, for units going somewhere (orders 2, 3, 0xb) or
/// sailing between Europe and the New World, the destination are centred in their columns at y + 6.
/// </summary>
public sealed class NavalReportScene : ReportScene
{
    public const int TitleMisc = 52, ShipMisc = 61, CargoMisc = 62, LocationMisc = 63, DestinationMisc = 64,
        HighSeasMisc = 60, RowsPerPage = 7;

    public NavalReportScene(ReportContext context) : base(context, context.Misc(TitleMisc)) { }

    public static bool IsShip(UnitType t) => t >= UnitType.Caravel && t <= UnitType.ManOWar;

    /// <summary>The units listed, in unit order (0x451ca..0x4524c).</summary>
    public List<Unit> Rows()
    {
        var c = Context;
        var rows = new List<Unit>();
        foreach (var u in c.State.Units)
        {
            if ((int)u.Owner != c.Nation) continue;
            if (IsShip(u.Type) || c.OnMap(u) && (c.Map.Raw(u.X, u.Y) & 0x1f) is 0x19 or 0x1a) rows.Add(u);
        }
        return rows;
    }

    public override int PageCount => Math.Max(1, (Rows().Count + RowsPerPage - 1) / RowsPerPage);

    /// <summary>
    /// FUN_0002a460(x, y, nation, sea): off the map "x == nation + 0x78" is the home port (in Europe) and anything
    /// else the high seas (Misc[60]); on the map with <paramref name="sea"/> a high-seas tile is reported as the
    /// home port the unit sails for, then the colony there, else "(x, y)".
    /// </summary>
    public string Location(int x, int y, int nation, bool sea)
    {
        var c = Context;
        if (!c.Map.InBounds(x, y))
            return x == nation + 0x78 && nation < 4 ? c.Rules.Nations[nation].HomePort : Misc(HighSeasMisc);
        if (sea && c.Map.EffectiveType(x, y) == 0x1a && nation < 4) return c.Rules.Nations[nation].HomePort;
        int col = c.Colonies.ColonyAt(x, y);
        return col >= 0 ? c.State.Colonies[col].Name : $"({x}, {y})";
    }

    /// <summary>The destination column text (0x45350..0x45440), or null.</summary>
    public string? Destination(Unit u)
    {
        var c = Context;
        int nation = c.Nation;
        if (u.Orders is UnitOrders.GoTo or UnitOrders.Unused11 or UnitOrders.TradeRoute)
            return Location(u.DestX, u.DestY, nation, true);
        if (c.OnMap(u) || nation >= 4) return null;
        if (u.X == nation + 0x7c || u.X == nation + 0x80) return c.State.Players[nation].CountryName;
        if (u.X == nation + 0x70 || u.X == nation + 0x74) return c.Rules.Nations[nation].HomePort;
        return null;
    }

    protected override void DrawPage(Surface s, int page)
    {
        var c = Context;
        Draw.Centred(s, Misc(ShipMisc), 2, 0x50, 0x1b, 0x90);
        Draw.Centred(s, Misc(CargoMisc), 0x52, 0x50, 0x1b, 0x90);
        Draw.Centred(s, Misc(LocationMisc), 0xa2, 0x50, 0x1b, 0x90);
        Draw.Centred(s, Misc(DestinationMisc), 0xf2, 0x4c, 0x1b, 0x90);
        foreach (int x in new[] { 0x52, 0xa2, 0xf2 }) Draw.VLine(s, x, 0x19, 0xb4, 0x70);
        for (int i = 0; i < 8; i++) Draw.HLine(s, 2, 0x13a, 0x28 + 0x14 * i, 0x70);

        int y = 0x2a;
        foreach (var u in Rows().Skip(page * RowsPerPage).Take(RowsPerPage))
        {
            bool ship = IsShip(u.Type);
            Draw.UnitFigure(s, u, ship ? 2 : 0x58, y);
            if (ship)
                for (int i = 0; i < u.HoldCount && i < 6; i++)
                {
                    int amount = u.CargoAmounts[i];
                    Draw.Icon(s, (amount < 100 ? 0x27 : 0x17) + (int)u.GetCargoType(i), 0x58 + 12 * i, y + 3);
                }
            Draw.Text(s, c.Rules.Units[(int)u.Type].Name, ship ? 0x1a : 0x70, y + 6, 0x63);
            Draw.Centred(s, Location(u.X, u.Y, (int)u.Owner, false), 0xa2, 0x50, y + 6, 0x63);
            string? dest = Destination(u);
            if (dest != null) Draw.Centred(s, dest, 0xf2, 0x4c, y + 6, 0x63);
            y += 0x14;
        }
    }
}

/// <summary>
/// FUN_00045566, FOREIGN AFFAIRS REPORT (Misc[93]); after the declaration only the FOREIGNNOTAVAIL popup
/// (0x781ba) is shown. Rows 0x2d apart from y 0x15 with lines at 0x12 + 0x2d·i (pen 0x70), one per European nation:
/// <list type="bullet">
/// <item>the leader (+ "'s", Misc[94], in English) pen 0x90, then ("Free " (Misc[191]) when independent, flag 4)
/// + the nation name FUN_0003da50 + ": " pen 0x63;</item>
/// <item>for the withdrawn nation 0x7a4ae Misc[190] centred, pen 0x91; otherwise with de Witt (father 4) or the
/// cheat flag the statistics: colonies (0x806a8), average colony (0x80742), population (0x806b4), military power
/// (0x806c4 &gt;&gt; 3), naval power ((0x806d8 + n·0x13 + 0x10 / 0x11)·8) and merchant marine (0x806bc), pen 0x91;</item>
/// <item>its relations with the other nations it has met: "Country: " pen 0x91 + Peace (Misc[102], pen 0xf) or
/// War (Misc[101], pen 0xc), 0x50 apart;</item>
/// <item>unless independent, the rebels and tories from its rebel percentage (+0x19) at 2 and 0x50, pen 0x91.</item>
/// </list>
/// </summary>
public sealed class ForeignAffairsReportScene : ReportScene
{
    public const int TitleMisc = 93, PossessiveMisc = 94, ColoniesMisc = 95, PopulationMisc = 96, AverageMisc = 97,
        MilitaryMisc = 98, NavalMisc = 99, MerchantMisc = 100, WarMisc = 101, PeaceMisc = 102, RebelsMisc = 86,
        ToriesMisc = 87, WithdrawnMisc = 190, FreeMisc = 191;

    public ForeignAffairsReportScene(ReportContext context) : base(context, context.Misc(TitleMisc)) { }

    public override int PageCount => 1;

    /// <summary>The report is replaced by the FOREIGNNOTAVAIL popup after the declaration (0x45574).</summary>
    public bool Unavailable => Context.Declared;

    protected override void Opened()
    {
        if (!Unavailable || Stack == null) return;
        Context.Dialogs.Show(Stack, "FOREIGNNOTAVAIL", _ => Finish());
    }

    protected override void DrawPage(Surface s, int page)
    {
        if (Unavailable) return;
        var c = Context;
        var reports = c.State.Reports;
        bool english = c.LanguageCode == 1;
        bool stats = c.HasFather(c.Nation, (int)FoundingFather.JanDeWitt) || (c.Header.GameFlags & 0x2000) != 0;
        for (int i = 0; i < 4; i++) Draw.HLine(s, 0, 0x13f, 0x12 + 0x2d * i, 0x70);
        for (int n = 0; n < 4; n++)
        {
            int y = 0x15 + 0x2d * n;
            var ns = c.NationState(n);
            bool free = (ns.Flags & 4) != 0;
            string leader = c.State.Players[n].LeaderName + (english ? Misc(PossessiveMisc) : "") + " ";
            int x = Draw.Text(s, leader, 2, y, 0x90);
            Draw.Text(s, (free ? Misc(FreeMisc) + " " : "") + c.NationName(n) + ": ", x, y, 0x63);
            y += Fh + 1;
            if (n == c.ToryNation && c.Declared)
            {
                Draw.Centred(s, Misc(WithdrawnMisc), 0, 0x140, y + Fh + 1, 0x91);
                continue;
            }
            int pop = reports.PerNation806AC[2][n];
            if (stats)
            {
                int col2 = english ? 0x50 : 0x64;
                Draw.Text(s, Misc(ColoniesMisc) + ": " + reports.ColoniesPerNation[n], 2, y, 0x91);
                Draw.Text(s, Misc(AverageMisc) + ": " + reports.Words80742[n], col2, y, 0x91);
                Draw.Text(s, Misc(PopulationMisc) + ": " + pop, english ? 0xa0 : 0xbe, y, 0x91);
                y += Fh + 1;
                int naval = (reports.Data806D8[n * 0x13 + 0x11] + reports.Data806D8[n * 0x13 + 0x10]) * 8;
                Draw.Text(s, Misc(MilitaryMisc) + ": " + (reports.Words806C4[n] >> 3), 2, y, 0x91);
                Draw.Text(s, Misc(NavalMisc) + ": " + naval, col2, y, 0x91);
                Draw.Text(s, Misc(MerchantMisc) + ": " + reports.PerNation806AC[4][n], c.LanguageCode == 2 ? 0xbe : 0xa0, y, 0x91);
                y += Fh + 1;
            }
            int rx = 2;
            bool any = false;
            for (int j = 0; j < 4; j++)
            {
                if (j == n || (c.Declared && j == c.ToryNation)) continue;
                int rel = ns.Relations[j];
                if ((rel & 0x20) == 0) continue;
                any = true;
                int ex = Draw.Text(s, c.Rules.Nations[j].Country + ": ", rx, y, 0x91);
                bool peace = (rel & 0x40) != 0;
                Draw.Text(s, Misc(peace ? PeaceMisc : WarMisc), ex, y, peace ? 0xf : 0xc);
                rx = rx < 0x50 ? 0x50 : rx + 0x50;
            }
            if (any) y += Fh + 1;
            if (!free)
            {
                int rebels = ns.RebelPercent * pop / 100;
                Draw.Text(s, Misc(RebelsMisc) + ": " + rebels, 2, y, 0x91);
                Draw.Text(s, Misc(ToriesMisc) + ": " + (pop - rebels), 0x50, y, 0x91);
            }
        }
    }
}
