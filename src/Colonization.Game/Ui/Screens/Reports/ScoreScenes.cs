using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Politics;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.Reports;

/// <summary>
/// FUN_0003deb2 (hunk77), the COLONIZATION SCORE screen. The routine both adds up the score and, when its
/// display argument is set, draws it into the woodtile buffer and waits for a key (0x3e986..0x3e9d8). The
/// numbers come from the ported arithmetic (<see cref="ScoreLogic.Score"/>); this scene is the drawing half.
/// <list type="number">
/// <item>Title M114 centred in (0, 0x140) at y 5, pen @COLORS[1] (0x76cb5). If the game was already scored
/// (flag 0x10, 0x3df62) only "SCORING COMPLETE" (M126) is shown, centred at y 0x61 in @COLORS[0].</item>
/// <item>At y fh + 6, centred, @COLORS[1]: difficulty (0x805c8) leader "of the" adjective (FUN_0003daf0) ": "
/// season (0x80584) year.</item>
/// <item>One icon per citizen (FUN_0003de6c): x += 8 from 0x10, wrapping at 0x124 to the next row 8 lower at
/// 0x10 or 0x14 (staggered); icons are drawn only above y 0x90. Colonists in the player's colonies (and the
/// Tory nation's after the declaration) show their profession (FUN_00025828); units of a colonist type
/// show their unit icon (FUN_00025888), the plain soldier/pioneer/missionary/dragoon/scout as the
/// profession.</item>
/// <item>Lines at x 0x10 in @COLORS[0]: citizens (0x18); fathers at iconY + 0x14 with the owned fathers' names
/// below in columns 0x48 apart (wrap past 0x12c, names only down to y 0x90); then gold ≥ 1000 and burned
/// villages, rebel sentiment and early revolution, liberty bells (intervention) and independence. Items on
/// a line follow each other 0x14 after the previous text.</item>
/// <item>"Total Score: n" in @COLORS[1] and a bar at (0x23, 0xb2) 0xfa × 7 in @COLORS[5], filled to
/// clamp(total / 4, 0, 0xfa) in @COLORS[0].</item>
/// </list>
/// </summary>
public sealed class ScoreScene : ReportScene
{
    public const int TitleMisc = 114, CitizensMisc = 115, IndependenceMisc = 116, BurnedMisc = 117,
        AchievedMisc = 119, TotalMisc = 121, CompleteMisc = 126, CongressMisc = 134, EarlyMisc = 142,
        PriorNationsMisc = 143, GoldMisc = 59, RebelMisc = 69, SentimentMisc = 71, OfTheMisc = 19;

    public ScoreScene(ReportContext context) : base(context, null) { }

    public override int PageCount => 1;

    /// <summary>The score as FUN_0003deb2 adds it up.</summary>
    public ScoreBreakdown Breakdown => new ScoreLogic(Context.Politics).Score();

    private int C(int i)
    {
        var c = Context.Rules.Colors;
        return i switch { 0 => c.C0, 1 => c.C1, 2 => c.C2, 3 => c.C3, 4 => c.C4, 5 => c.C5, 7 => c.C7, 8 => c.C8, _ => c.C9 };
    }

    /// <summary>
    /// The citizen icons in drawing order: the player's (and Tory) colonies' colonists (0x3e09a), then the
    /// units of colonist types (0x3e134; the ownership test compares the player, not the unit, with 0x7a4ae).
    /// </summary>
    public IEnumerable<int> CitizenIcons()
    {
        var g = Context.State;
        int human = Context.Nation;
        foreach (var col in g.Colonies)
        {
            if (!Context.CountsFor(col.Owner, human)) continue;
            for (int i = 0; i < col.Population; i++) yield return ReportDraw.JobIcon(col.Specialties[i]);
        }
        bool tory = Context.Declared && human == Context.ToryNation;
        foreach (var u in g.Units)
        {
            if (PoliticsContext.Owner(u) != human && !tory) continue;
            if (ColonyTables.JobOfUnitType((int)u.Type) < 0) continue;
            int icon = Draw.UnitIcon((int)u.Type, (int)u.Specialty);
            if (icon is >= 0x4a and <= 0x4e) icon = ReportDraw.JobIcon((int)u.Specialty);
            yield return icon;
        }
    }

    /// <summary>Positions of FUN_0003de6c (0x81ea0 / 0x81ea2) for <paramref name="count"/> icons, and the final y.</summary>
    public static (List<(int X, int Y)> Positions, int EndY) IconLayout(int count)
    {
        var list = new List<(int, int)>(count);
        int x = 0x10, y = 0x20;
        for (int i = 0; i < count; i++)
        {
            x += 8;
            if (x >= 0x124)
            {
                y += 8;
                x = ((x >> 1) & 4) + 0x10;
            }
            list.Add((x, y));
        }
        return (list, y);
    }

    private string Adjective => Context.NationAdjective(Context.Nation);

    /// <summary>"adj label" or, in French (0x7333a = 2), "label adj".</summary>
    private string Owned(int misc) => Context.LanguageCode == 2 ? Misc(misc) + " " + Adjective : Adjective + " " + Misc(misc);

    /// <summary>The header line at fh + 6 (0x3df9a..0x3e07e).</summary>
    public string HeaderLine()
    {
        var h = Context.Header;
        var r = Context.Rules;
        string diff = Context.Difficulty < r.Difficulties.Count ? r.Difficulties[Context.Difficulty] : "";
        string season = (int)h.Season < r.Seasons.Count ? r.Seasons[(int)h.Season] : "";
        return diff + " " + Context.State.Players[Context.Nation].LeaderName + " " + Misc(OfTheMisc) + " " +
               Adjective + ": " + season + " " + h.Year;
    }

    protected override void DrawPage(Surface s, int page)
    {
        Draw.Centred(s, Misc(TitleMisc), 0, 0x140, 5, C(1));
        if (Context.Scored)
        {
            Draw.Centred(s, Misc(CompleteMisc), 0, 0x140, 0x61, C(0));
            return;
        }
        int fh = Fh;
        Draw.Centred(s, HeaderLine(), 0, 0x140, fh + 6, C(1));

        var b = Breakdown;
        var (icons, iconY) = (CitizenIcons().ToList(), 0);
        var (pos, endY) = IconLayout(icons.Count);
        iconY = icons.Count == 0 ? 0x20 : endY;
        for (int i = 0; i < icons.Count; i++)
            if (pos[i].Y < 0x90) Draw.Icon(s, icons[i], pos[i].X, pos[i].Y);
        Draw.Text(s, Owned(CitizensMisc) + ": " + " " + "+" + b.Colonists, 0x10, 0x18, C(0));

        // Founding fathers (0x3e294).
        int y0 = iconY + 0x14, x = 0x10, fy = y0 + fh + 1;
        for (int f = 0; f < 25; f++)
        {
            if (!Context.HasFather(Context.Nation, f)) continue;
            if (fy <= 0x90) Draw.Text(s, Context.Rules.Fathers[f].Name, x, fy, C(0));
            x += 0x48;
            if (x > 0x12c)
            {
                x = 0x10;
                fy += fh + 1;
            }
        }
        Draw.Text(s, Owned(CongressMisc) + ": " + "+" + b.Fathers, 0x10, y0, C(0));
        int y = fy <= 0x90 ? 0x96 : fy + fh + 1;

        // Gold and burned villages (0x3e40a).
        var n = Context.NationState(Context.Nation);
        x = 0x10;
        if (n.Gold >= 1000)
            x = Draw.Text(s, Misc(GoldMisc) + ": " + "(" + n.Gold + "$" + ")" + " " + "+" + b.Gold, 0x10, y, C(0)) + 0x14;
        if (n.Byte18 != 0)
            Draw.Text(s, n.Byte18 + " " + Misc(BurnedMisc) + ": " + " " + b.Debt, x, y, C(0));
        y += fh + 1;

        // Rebel sentiment and early revolution (0x3e56e).
        x = 0x10;
        bool early = b.EarlyIndependence != 0;
        if (Context.Header.Word4AC != 0)
            x = Draw.Text(s, Misc(RebelMisc) + " " + Misc(SentimentMisc) + ": " + " " + "+" + b.Rebels, 0x10, y, C(0)) + 0x14;
        if (early)
        {
            var h = Context.Header;
            string season = (int)h.Season < Context.Rules.Seasons.Count ? Context.Rules.Seasons[(int)h.Season] : "";
            Draw.Text(s, Misc(EarlyMisc) + " " + "(" + season + " " + h.Year + ")" + ": " + " " + "+" + b.EarlyIndependence,
                x, y, C(0));
        }
        if (Context.Header.Word4AC != 0 || early) y += fh + 1;

        // Liberty bells after the intervention, independence (0x3e702).
        x = 0x10;
        if (Context.InterventionArrived && n.Words0C[0] >= 100)
            x = Draw.Text(s, Context.Rules.Cargo[(int)Goods.LibertyBells].Name + ": " + "+" + b.Liberty, 0x10, y, C(0)) + 0x14;
        if (Context.Won)
        {
            int k = b.IndependentNations;
            string text = Misc(IndependenceMisc) + " " + Misc(AchievedMisc);
            if (k != 0) text += " " + "(" + k + " " + Misc(PriorNationsMisc) + ")";
            Draw.Text(s, text + ": " + "+" + (100 >> k) + "%", x, y, C(0));
        }
        if (Context.InterventionArrived || Context.Won) y += fh + 1;

        Draw.Text(s, Misc(TotalMisc) + ": " + b.Total, 0x10, y, C(1));
        s.FillRect(0x23, 0xb2, 0xfa, 7, Context.Pen(C(5)));
        int w = Math.Clamp(b.Total >> 2, 0, 0xfa);
        if (w > 0) s.FillRect(0x23, 0xb2, w, 7, Context.Pen(C(0)));
    }
}

/// <summary>
/// FUN_0003e9ee (hunk77) display half: the COLONIZATION RATING ("EXPLOITS") screen, after the score screen
/// and only for a positive score with a title when the game was not yet scored (0x3eaea..0x3eafa).
/// <list type="bullet">
/// <item>The three @EXPLOITS lines (STRING0 = country 0x7a502, NUMBER0 = rating) centred in (0, 0x140) from
/// y 0x19, fh2 + 1 apart, intro font, pen 0x30 over a @COLORS[3] shadow (0x3eb82).</item>
/// <item>@SCORE lines 0..title: the part before the comma (FUN_0001051a) centred in (0x8c, 0xa0) at
/// y 0xb9 − (i + 1)(fh2 + 1), pen 0x33, the reached title in 0x30 (0x3ebe2).</item>
/// <item>The reached title's name with STRING0 = the leader's surname (FUN_00011714 strrchr ' ') centred in
/// (0xe, 0x78) at y 0x7a (0x3ec6c).</item>
/// <item>Music (hunk66_start): title ≥ 23 → 0x24, &gt; 6 → 0x25, else 0x21 (0x3ed60).</item>
/// </list>
/// </summary>
public sealed class ExploitsScene : ReportScene
{
    public ExploitsScene(ReportContext context, RatingResult? rating = null) : base(context, null)
    {
        Rating = rating ?? new ScoreLogic(context.Politics).Rating();
    }

    public RatingResult Rating { get; }

    public override int PageCount => 1;

    /// <summary>Whether FUN_0003e9ee shows the screen at all (score &gt; 0, a title, not yet scored).</summary>
    public static bool Shown(ReportContext c, RatingResult r) => r.Score > 0 && r.Title >= 0 && !c.Scored;

    /// <summary>Music event of the screen (0x3ed60).</summary>
    public static int Music(int title) => title >= 0x17 ? 0x24 : title > 6 ? 0x25 : 0x21;

    protected override void Opened() => Stack?.Audio.PlayMusic(Music(Rating.Title));

    private string Surname
    {
        get
        {
            string leader = Context.State.Players[Context.Nation].LeaderName;
            int i = leader.LastIndexOf(' ');
            return i >= 0 ? leader[(i + 1)..] : leader;
        }
    }

    /// <summary>The three @EXPLOITS lines after substitution.</summary>
    public IReadOnlyList<string> Lines()
    {
        var v = Context.Dialogs.Variables;
        v.SetString(0, Context.State.Players[Context.Nation].CountryName);
        v.SetNumber(0, Rating.Rating);
        var section = Context.Dialogs.Text.Section("EXPLOITS") ?? [];
        return section.Take(3).Select(v.Substitute).ToList();
    }

    /// <summary>@SCORE line i split at its first comma (category, name with STRING0 = surname).</summary>
    public (string Category, string Name) TitleLine(int i)
    {
        var line = (Context.Dialogs.Text.Section("SCORE") ?? []).Skip(i).FirstOrDefault() ?? "";
        int comma = line.IndexOf(',');
        string cat = comma >= 0 ? line[..comma] : line, rest = comma >= 0 ? line[(comma + 1)..] : "";
        var v = Context.Dialogs.Variables;
        v.SetString(0, Surname);
        return (cat.Trim(), v.Substitute(rest.Trim()));
    }

    protected override void DrawPage(Surface s, int page)
    {
        int c3 = Context.Rules.Colors.C3;
        int step = Fh2 + 1, y = 0x19;
        foreach (var line in Lines())
        {
            Draw.IntroCentred(s, line, 0, 0x140, y, 0x30, c3);
            y += step;
        }
        for (int i = 0; i <= Rating.Title; i++)
            Draw.IntroCentred(s, TitleLine(i).Category, 0x8c, 0xa0, 0xb9 - (i + 1) * step, i == Rating.Title ? 0x30 : 0x33, c3);
        if (Rating.Title >= 0)
            Draw.IntroCentred(s, TitleLine(Rating.Title).Name, 0xe, 0x78, 0x7a, 0x30, c3);
    }
}

/// <summary>
/// FUN_0002f11e (hunk49): the Continental Congress gallery. The CCBKGD picture (FUN_0003dd0e) fills the screen
/// in its own palette and FUN_0002f07a draws frame 0 of "CC-nn" at (0, 0) (the frames carry their position)
/// for every father the nation holds, in the order of 0x778d4. When a new father is given, the gallery is
/// first shown without him; he is then added (hunk49_start sets his bit) and revealed (hunk71_start). Any
/// key or click closes it (0x2f1f6).
/// </summary>
public sealed class FatherGalleryScene : ReportScene
{
    /// <summary>0x778d4: drawing order of the portraits.</summary>
    public static readonly int[] Order = [6, 20, 1, 23, 24, 22, 7, 3, 8, 18, 4, 21, 10, 13, 0, 17, 5, 12, 15, 11, 2, 9, 14, 19, 16];

    /// <summary>Seconds the gallery is shown without the new father before he appears.</summary>
    public const double RevealDelay = 0.75;

    private readonly Palette _palette;
    private double _elapsed;

    public FatherGalleryScene(ReportContext context, int newFather = -1) : base(context, null)
    {
        NewFather = newFather;
        _palette = context.Assets.Palette("Ccbkgd.pik");
    }

    /// <summary>The father just elected (-1: none).</summary>
    public int NewFather { get; }

    /// <summary>True once the new father's portrait is shown.</summary>
    public bool Revealed => NewFather < 0 || _elapsed >= RevealDelay;

    public override Palette? Palette => _palette;

    public override int PageCount => 1;

    /// <summary>The portraits drawn, in order.</summary>
    public IEnumerable<int> Portraits(bool withNew) => Order.Where(f =>
        f == NewFather ? withNew : Context.HasFather(Context.Nation, f));

    public override void Update(InputState input, TimeSpan dt)
    {
        _elapsed += dt.TotalSeconds;
        base.Update(input, dt);
    }

    protected override void DrawPage(Surface s, int page)
    {
        s.Blit(Context.Assets.Picture("Ccbkgd").Image, 0, 0);
        foreach (int f in Portraits(Revealed))
        {
            var sheet = Context.Assets.Sheet($"CC-{f:00}");
            if (sheet.Frames.Count > 0) s.DrawFrame(sheet.Frames[0], 0, 0);
        }
    }
}

/// <summary>
/// 0x3fcc2..0x3fd88 (hunk79): independence won. The WIN picture is loaded into the screen buffer (FUN_0003dd0e)
/// and its top-left 0xd1 × 0x93 region copied to the screen (FUN_000144fc) over the map, effect 0x5D is
/// played and the WINNING popup (STRING0 leader, STRING1 country) shown; closing it ends the scene and the
/// final scoring follows (<see cref="ReportScenes.ShowFinalScore"/>).
/// </summary>
public sealed class VictoryScene : Scene
{
    public const int Width = 0xd1, Height = 0x93, Sfx = 0x5D;

    private readonly ReportContext _c;
    private readonly IndexedImage _win;
    private bool _popup;

    public VictoryScene(ReportContext context)
    {
        _c = context;
        _win = context.Assets.Picture("Win").Image;
    }

    public override bool IsOpaque => false;
    public override Palette? Palette => _c.Assets.Palettes.Viceroy;

    public override void Attach(SceneStack stack)
    {
        base.Attach(stack);
        if (_popup) return;
        _popup = true;
        stack.Audio.PlaySfx(Sfx);
        int n = _c.Nation;
        _c.Dialogs.Variables.SetString(0, _c.State.Players[n].LeaderName);
        _c.Dialogs.Variables.SetString(1, _c.State.Players[n].CountryName);
        _c.Dialogs.Show(stack, "WINNING", _ => Finish());
    }

    public override void Update(InputState input, TimeSpan dt) { }

    public override void Render(Surface s)
    {
        s.CopyImage(_win, new Rect(0, 0, Math.Min(Width, _win.Width), Math.Min(Height, _win.Height)), 0, 0);
    }
}
