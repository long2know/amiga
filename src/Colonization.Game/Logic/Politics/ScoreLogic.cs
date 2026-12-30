using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.NewGame;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Politics;

/// <summary>Parts of the score added up by FUN_0003deb2.</summary>
public sealed record ScoreBreakdown(
    int Colonists, int Gold, int Fathers, int Debt, int Rebels, int EarlyIndependence, int Liberty,
    int Total, int IndependentNations);

/// <summary>Result of FUN_0003e9ee.</summary>
/// <param name="Score">FUN_0003deb2 total.</param>
/// <param name="Rating">The COLONIZATION RATING percentage (EXPLOITS %NUMBER0).</param>
/// <param name="Title">Last @SCORE line reached (0..23), or -1 when the score is not positive.</param>
public sealed record RatingResult(int Score, int Rating, int Title);

/// <summary>Score, rating and Hall of Fame (hunk77).</summary>
public sealed class ScoreLogic
{
    /// <summary>0x6F4: independence won before this year earns two points per year.</summary>
    public const int EarlyIndependenceYear = 1780;

    private readonly PoliticsContext _c;

    public ScoreLogic(PoliticsContext context) => _c = context;

    /// <summary>
    /// FUN_0003deb2: the human player's score (the display half of the routine is UI only).
    /// <list type="bullet">
    /// <item>Colonists in the player's colonies (and the REF's colonies when the player is the REF after
    /// declaring) by specialty: free colonist (0x1C) +2, servant/criminal/convert (0x19..0x1B) +1, any
    /// expert +4 (0x3e0ee).</item>
    /// <item>The player's units of a colonist type (0x78362 ≥ 0, FUN_0004da56) scored the same way. Their
    /// specialty (+0x17) is only loaded when the unit shows the "plain" Soldier/Pioneer/Missionary/Dragoon/
    /// Scout icon (FUN_00025888 in 0x4A..0x4E, 0x3e168); otherwise the previous specialty value is used
    /// again — an original quirk kept here (before any colonist the stale register held a screen
    /// coordinate, which scores as an expert).</item>
    /// <item>Gold ≥ 1000: gold/1000 (0x3e420). Founding fathers: 5 each.</item>
    /// <item>Nation +0x18 non-zero: −Byte18 × (difficulty + 1).</item>
    /// <item>Rebel percentage 0x7A4AC.</item>
    /// <item>Won (flag 8) and year 0x7A483*100+0x7A484 &lt; 1780: (1780 − year) × 2.</item>
    /// <item>Intervention arrived (flag 2) and nation +0x0C ≥ 100: min(+0x0C/100, 100).</item>
    /// <item>When won, the sum is multiplied by (8 + (8 &gt;&gt; k)) / 8, k = other independent nations
    /// (flag 4) (0x3e8a8).</item>
    /// </list>
    /// </summary>
    public ScoreBreakdown Score()
    {
        var g = _c.Game;
        var h = _c.Header;
        var human = _c.HumanNation;
        var declared = _c.Declared;
        var year = h.Byte483 * 100 + h.Byte484;

        var k = 0;
        for (var n = 0; n < 4; n++)
            if (n != human && (g.Nations[n].Flags & 4) != 0) k++;

        var colonists = 0;
        var spec = -1;
        foreach (var col in g.Colonies)
        {
            if ((int)col.Owner != human && !(declared && (int)col.Owner == _c.RefNation)) continue;
            for (var i = 0; i < col.Population; i++)
            {
                spec = col.Specialties[i];
                colonists += SpecialtyPoints(spec);
            }
        }
        foreach (var u in g.Units)
        {
            var owner = PoliticsContext.Owner(u);
            if (owner != human && !(declared && human == _c.RefNation)) continue;
            if (ColonyTables.JobOfUnitType((int)u.Type) < 0) continue;
            var icon = IconFrame(u.Type, (int)u.Specialty);
            if (icon is >= 0x4A and <= 0x4E) spec = (sbyte)(byte)u.Specialty;
            colonists += SpecialtyPoints(spec);
        }

        var nation = _c.Nation(human);
        var gold = nation.Gold >= 1000 ? (short)(nation.Gold / 1000) : 0;
        var fathers = 0;
        for (var f = 0; f < 25; f++)
            if (_c.HasFather(human, (FoundingFather)f)) fathers += 5;
        var debt = nation.Byte18 != 0 ? (short)(-nation.Byte18 * (_c.Difficulty + 1)) : 0;
        var rebels = (int)h.Word4AC;
        var early = _c.HasFlag(GameFlagBits.Won) && year < EarlyIndependenceYear ? (short)((EarlyIndependenceYear - year) * 2) : 0;
        var liberty = 0;
        if (_c.HasFlag(GameFlagBits.InterventionArrived) && nation.Words0C[0] >= 100)
            liberty = Math.Min(nation.Words0C[0] / 100, 100);

        int total = (short)(colonists + gold + fathers + debt + rebels + early + liberty);
        if (_c.HasFlag(GameFlagBits.Won))
            total = (short)((total * (8 + (8 >> k))) >> 3);
        return new ScoreBreakdown(colonists, gold, fathers, debt, rebels, early, liberty, total, k);
    }

    /// <summary>
    /// FUN_0003e9ee: m = difficulty + 4 (+1 from difficulty 3, +1 more from 4); r = (short)(score × m) / 100;
    /// the title is the last i in 1..24 with r &gt; i²/3, minus one (at most 23); the rating is r / 2.
    /// A score ≤ 0 rates 0 with no title.
    /// </summary>
    public static RatingResult Rate(int score, int difficulty)
    {
        if (score <= 0) return new RatingResult(score, 0, -1);
        var m = difficulty + 4 + (difficulty >= 3 ? 1 : 0) + (difficulty >= 4 ? 1 : 0);
        var r = (short)(score * m) / 100;
        var title = -1;
        for (var i = 1; i <= 24; i++)
            if (r > (short)(i * i) / 3) title = i - 1;
        return new RatingResult(score, r >> 1, Math.Min(title, 0x17));
    }

    /// <summary>FUN_0003e9ee for the current game, without the EXPLOITS screen.</summary>
    public RatingResult Rating() => Rate(Score().Total, _c.Difficulty);

    /// <summary>
    /// FUN_0003f41a: final scoring (+0x1A = flags &amp; 1, +0x1C = flags &amp; 8, +0x20 season, +0x28 title).
    /// Rates the game, shows EXPLOITS unless the score was already recorded
    /// (flag 0x10) or there is no title (0x3eaea), and enters the result in the Hall of Fame.
    /// EXPLOITS: STRING0 = country name, STRING1 = the leader's last name for the @SCORE lines
    /// (FUN_00011714 strrchr ' '), NUMBER0 = rating; Data["title"] = last @SCORE line to show.
    /// </summary>
    /// <returns>The entry and its Hall of Fame row (5 = not listed).</returns>
    public (HallOfFameEntry Entry, int Row) FinalScore()
    {
        var h = _c.Header;
        var human = _c.HumanNation;
        var rating = Rating();
        if (rating.Title >= 0 && !_c.HasFlag(GameFlagBits.Scored))
        {
            var leader = _c.LeaderName(human);
            var space = leader.LastIndexOf(' ');
            _c.Show(new PoliticsEvent("EXPLOITS", human)
                .S(0, _c.CountryName(human))
                .S(1, space >= 0 ? leader[(space + 1)..] : leader)
                .N(0, rating.Rating)
                .D("title", rating.Title)
                .D("score", rating.Score));
        }
        var entry = new HallOfFameEntry
        {
            Name = _c.LeaderName(human),
            Nation = (short)human,
            Free = (short)(h.GameFlags & GameFlagBits.Declared),
            President = (short)(h.GameFlags & GameFlagBits.Won),
            Year = h.Year,
            Word20 = (short)h.Season,
            Difficulty = (short)_c.Difficulty,
            Score = (short)rating.Score,
            Rating = (short)rating.Rating,
            Word28 = (short)rating.Title,
        };
        var dir = _c.HallOfFameDirectory;
        if (dir != null) _c.HallOfFame = Logic.NewGame.HallOfFame.Load(dir);
        _c.HallOfFame.Insert(entry);
        if (dir != null) _c.HallOfFame.Save(dir);
        return (entry, _c.HallOfFame.Inserted);
    }

    /// <summary>0x3e0ee: points for one colonist specialty.</summary>
    public static int SpecialtyPoints(int specialty) => specialty switch
    {
        0x1C => 2,
        0x19 or 0x1A or 0x1B => 1,
        _ => 4,
    };

    /// <summary>FUN_00025888 restricted to what the score needs: the icon of a non-colonist unit type.</summary>
    private int IconFrame(UnitType type, int profession) => (int)type switch
    {
        0 => -1,
        2 when profession != 20 => 0x4A,
        1 when profession != 21 => 0x4B,
        4 when profession != 21 => 0x4D,
        5 when profession != 22 => 0x4C,
        3 when profession != 24 => 0x4E,
        _ => _c.Rules.Units[(int)type].Icon,
    };
}
