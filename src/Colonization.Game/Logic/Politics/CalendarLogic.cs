using Colonization.Game.State;

namespace Colonization.Game.Logic.Politics;

/// <summary>
/// The calendar step of the main loop FUN_00038e1e (hunk64, 0x390ae..0x390fa): one turn per year until 1600,
/// then a Spring and an Autumn turn per year.
/// </summary>
public sealed class CalendarLogic
{
    /// <summary>0x640: the year in which the time scale changes to two turns per year.</summary>
    public const int TwoSeasonYear = 1600;

    private readonly PoliticsContext _c;

    public CalendarLogic(PoliticsContext context) => _c = context;

    /// <summary>Text shown when <see cref="TwoSeasonYear"/> Spring is left (0x390e6, FUN_0001d098).</summary>
    public const string TimeChangeKey = "TIMECHANGE";

    /// <summary>
    /// FUN_00038e1e at 0x390b0 (only while Words49E[0], the "game running" flag, is set): Turn (0x7A46A)
    /// goes up by one. From 1600 on (0x7A466 &gt; 0x63F) the season 0x7A468 advances and the year only
    /// changes after the second season; when leaving Spring 1600 the TIMECHANGE help is shown first.
    /// Before 1600 the year simply goes up by one.
    /// </summary>
    /// <returns>True when the year changed.</returns>
    public bool AdvanceTurn()
    {
        var h = _c.Header;
        if (h.Words49E[0] == 0) return false;
        h.Turn++;
        if (h.Year >= TwoSeasonYear)
        {
            if (h.Year == TwoSeasonYear && h.Season == Season.Spring)
                _c.Show(new PoliticsEvent(TimeChangeKey, _c.HumanNation));
            var s = (int)h.Season + 1;
            if (s < 2)
            {
                h.Season = (Season)s;
                return false;
            }
            h.Season = Season.Spring;
        }
        h.Year++;
        return true;
    }
}
