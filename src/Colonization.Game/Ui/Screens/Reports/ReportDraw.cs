using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.Reports;

/// <summary>
/// Drawing primitives shared by the reports: the text helpers of hunk40 (FUN_00025468 / 000254f4 / 00025576 /
/// 00025602), icons (FUN_000169d0, FUN_0002599c), the icon rows of hunk22 (FUN_00022630 bar, FUN_00022874 list,
/// FUN_00022584 number box), the colony badge FUN_000265ac and the unit figure FUN_00025a02.
/// All coordinates are screen coordinates; pens are raw pens remapped through Remap.dat.
/// </summary>
public sealed class ReportDraw
{
    /// <summary>Overlay "crossed out" icon drawn over the last <c>overlay</c> icons of a row (0x22790).</summary>
    public const int CrossIcon = 0x38;
    /// <summary>Replacement icon of list entries flagged 0x4000 (0x22a3c).</summary>
    public const int AltIcon = 0x3A;
    public const int FlagAlt = 0x4000, FlagOverlayAll = 0x8000;

    private readonly ReportContext _c;

    public ReportDraw(ReportContext context) => _c = context;

    /// <summary>DAT_00077150: forces the count labels of IconList / IconBar (set around the force lists of the
    /// Congress report).</summary>
    public bool ForceLabels { get; set; }

    private BitmapFont Small => _c.Small;

    // ---- text ---------------------------------------------------------------------------------------------------

    /// <summary>FUN_00025468(str, x, y, pen): small-font text; returns the end x.</summary>
    public int Text(Surface s, string text, int x, int y, int pen) => _c.Renderer.DrawText(s, Small, text, x, y, pen);

    /// <summary>FUN_00025576: small-font text with a pen-0 drop shadow at (+1, +1).</summary>
    public int ShadowText(Surface s, string text, int x, int y, int pen)
    {
        _c.Renderer.DrawText(s, Small, text, x + 1, y + 1, 0);
        return _c.Renderer.DrawText(s, Small, text, x, y, pen);
    }

    /// <summary>FUN_000254f4(str, x, w, y, pen): centred in [x, x + w).</summary>
    public int Centred(Surface s, string text, int x, int w, int y, int pen) =>
        Text(s, text, x + (w - Small.Measure(text)) / 2, y, pen);

    /// <summary>FUN_00025602: centred with the drop shadow.</summary>
    public int ShadowCentred(Surface s, string text, int x, int w, int y, int pen) =>
        ShadowText(s, text, x + (w - Small.Measure(text)) / 2, y, pen);

    /// <summary>Right-aligned at <paramref name="right"/> (x − FUN_0001489a width, as the reports do).</summary>
    public int Right(Surface s, string text, int right, int y, int pen) => Text(s, text, right - Small.Measure(text), y, pen);

    public int Width(string text) => Small.Measure(text);

    /// <summary>FUN_00025602 with the intro font (0x76d4e) selected, as the rating screen does: centred in
    /// [x, x + w) over a drop shadow at (+1, +1) in <paramref name="shadowPen"/> (the routine's last argument;
    /// the rating screen passes @COLORS[3], 0x76cb7). Same baseline as the renderer's intro-font text.</summary>
    public int IntroCentred(Surface s, string text, int x, int w, int y, int pen, int shadowPen)
    {
        var font = _c.Intro;
        int tx = x + (w - font.Measure(text)) / 2;
        if (y < 0 || y + font.Height > s.Clip.Bottom) return tx;
        int top = y + 8 - font.Baseline;
        font.Draw(s, text, tx + 1, top + 1, _c.Pen(shadowPen));
        return font.Draw(s, text, tx, top, _c.Pen(pen));
    }

    /// <summary>
    /// Outlined name of the Indian report (0x42e9c..0x42f1c): pen 0 at (x, y+1), (x+1, y), (x+1, y+1), then the
    /// colour at (x, y).
    /// </summary>
    public int Outlined(Surface s, string text, int x, int y, int pen)
    {
        Text(s, text, x, y + 1, 0);
        Text(s, text, x + 1, y, 0);
        Text(s, text, x + 1, y + 1, 0);
        return Text(s, text, x, y, pen);
    }

    // ---- lines --------------------------------------------------------------------------------------------------

    /// <summary>FUN_00014a52(x0, x1, y, pen).</summary>
    public void HLine(Surface s, int x0, int x1, int y, int pen) => s.HLine(x0, y, x1 - x0 + 1, _c.Pen(pen));

    /// <summary>FUN_00014b18(x, y0, y1, pen).</summary>
    public void VLine(Surface s, int x, int y0, int y1, int pen) => s.VLine(x, y0, y1 - y0 + 1, _c.Pen(pen));

    // ---- icons --------------------------------------------------------------------------------------------------

    public int IconWidth(int icon) => _c.Icon(icon).Width;
    public int IconHeight(int icon) => _c.Icon(icon).Height;

    /// <summary>FUN_000169d0(icon, x, y).</summary>
    public void Icon(Surface s, int icon, int x, int y) => s.DrawFrame(_c.Icon(icon), x, y);

    /// <summary>
    /// FUN_0002599c(icon, x, y, flags): flag 1 draws the silhouette at (x, y) in pen 0 (pen 0x5f with flag 4),
    /// flag 2 the icon at (x + 2, y).
    /// </summary>
    public void ShadowIcon(Surface s, int icon, int x, int y, int flags = 3)
    {
        var f = _c.Icon(icon);
        if ((flags & 1) != 0) s.BlitSolid(f.Image, x + f.X, y + f.Y, _c.Pen((flags & 4) != 0 ? 0x5f : 0));
        if ((flags & 2) != 0) s.DrawFrame(f, x + 2, y);
    }

    /// <summary>hunk31_start: icon of a colonist by job / specialty.</summary>
    public static int JobIcon(int job) => job switch
    {
        0x13 or 0x1c => 0x65,
        0x14 => 0x3b,
        0x15 => 0x3c,
        0x16 => 0x3d,
        0x18 => 0x3e,
        0x19 => 0x6b,
        0x1a => 0x6c,
        0x1b => 0x43,
        _ => job + 0x52,
    };

    /// <summary>
    /// FUN_00022584(value, x, y, pen, box): nothing when value ≤ 0; a pen-0 box at (x, y + 2) one pixel wider
    /// than the number and 7 high, then the number at (x + 1, y + 3).
    /// </summary>
    public void NumberBox(Surface s, int value, int x, int y, int pen)
    {
        if (value <= 0) return;
        string t = value.ToString();
        s.FillRect(x, y + 2, Small.Measure(t) + 1, 7, _c.Pen(0));
        Text(s, t, x + 1, y + 3, pen);
    }

    /// <summary>
    /// FUN_00022630: a row of <paramref name="filled"/> icons laid out as if there were <paramref name="cap"/>
    /// in <paramref name="width"/> pixels. The step is (width − iconW)/(cap − 1) clamped to 1..iconW+1; when even
    /// that does not fit, the count is halved (shift) until it does. The last <paramref name="overlay"/> icons
    /// get the cross icon 0x38. Flag 1 spreads the leftover pixels over the row, flag 2 widens the icon by its
    /// shadow; a non-zero <paramref name="centreWidth"/> centres the row. Returns the drawn width.
    /// </summary>
    public int IconBar(Surface s, int icon, int cap, int filled, int x, int y, int width, int centreWidth = 0,
        int overlay = 0, int flags = 1)
    {
        int iconW = IconWidth(icon) + ((flags & 2) != 0 ? 2 : 0);
        int avail = width - iconW;
        int step = cap > 1 ? Math.Clamp(avail / (cap - 1), 1, iconW + 1) : iconW + 1;
        int shift = 0;
        while (cap > 1 && (step * (cap - 1)) >> shift > avail && shift < 30) shift++;
        int used = ((cap > 1 ? step * (cap - 1) : 0) >> shift) + iconW;
        int rem = centreWidth - 1 > used ? centreWidth - used : width - used;
        if (centreWidth != 0) x += rem / 2;
        int count = filled >> shift;
        int marker = (filled - overlay) >> shift;
        int x0 = x, markerX = x;
        int acc = 0, capShift = Math.Max(1, cap >> shift);
        for (int i = 0; i < count; i++)
        {
            if (i == marker) markerX = x;
            if ((flags & 2) != 0) ShadowIcon(s, icon, x, y + 1);
            else Icon(s, icon, x, y + 1);
            if (i >= marker) Icon(s, CrossIcon, x, y + 1);
            x += step;
            if ((flags & 1) != 0 && centreWidth == 0)
            {
                acc += Math.Max(0, rem);
                while (acc >= capShift)
                {
                    acc -= capShift;
                    x++;
                }
            }
        }
        if (ForceLabels || step == 1 && filled > 1)
        {
            NumberBox(s, filled - overlay, x0 + 2, y, 0xf);
            if (overlay > 0) NumberBox(s, overlay, markerX + 2, y, 0xc);
        }
        return x - x0;
    }

    /// <summary>One entry of FUN_00022b66(icon | flags, count, overlay).</summary>
    public readonly record struct ListEntry(int Icon, int Count, int Overlay = 0);

    /// <summary>
    /// FUN_00022874(x, y, width, gap) over the entries added by FUN_00022b66 (entries with no count and no
    /// overlay are dropped): every entry gets its count of icons; the gap, then the icon widths, shrink until each
    /// multi-icon entry has at least one pixel per extra icon, and the per-icon step is the remaining width shared
    /// by all extra icons (capped at iconW + 1). When there is not even one pixel per icon the counts are halved.
    /// </summary>
    public void IconList(Surface s, IReadOnlyList<ListEntry> list, int x, int y, int width, int gap)
    {
        var entries = list.Where(e => e.Count != 0 || e.Overlay != 0).ToList();
        if (entries.Count == 0) return;
        int n = entries.Count;
        int multi = entries.Count(e => e.Count > 1);
        int extra = entries.Sum(e => Math.Max(0, e.Count - 1));
        int sumW = entries.Sum(e => IconWidth(e.Icon & 0xFF));
        int shrink = 0, shrinkTot = 0, avail;
        while (true)
        {
            avail = width - Math.Max(0, sumW - shrinkTot) - (n - 1) * gap;
            if (avail >= multi) break;
            if (gap > 0) gap--;
            else if (sumW - shrinkTot > 0)
            {
                shrink++;
                shrinkTot += n;
            }
            else break;
        }
        int per = extra != 0 ? avail / extra : 0;
        int shift = 0;
        if (per == 0 && extra != 0)
        {
            shift = 1;
            while ((extra >> shift) > Math.Max(0, avail) && shift < 30) shift++;
        }
        foreach (var e in entries)
        {
            int icon = e.Icon & 0xFF;
            bool alt = (e.Icon & FlagAlt) != 0, overAll = (e.Icon & FlagOverlayAll) != 0;
            int iconW = IconWidth(icon);
            int step = per != 0 ? Math.Min(iconW + 1, per) : 1;
            int count = e.Count >> shift;
            int marker = (e.Count - e.Overlay) >> shift;
            int x0 = x, markerX = x;
            for (int i = 0; i < count; i++)
            {
                if (i == marker) markerX = x;
                Icon(s, alt && i < marker ? AltIcon : icon, x, y + 1);
                if (overAll || i >= marker && !alt) Icon(s, CrossIcon, x, y + 1);
                if (i < count - 1) x += step;
            }
            if (ForceLabels || step == 1 && e.Count > 1)
            {
                int first = alt ? e.Count : e.Count - e.Overlay, second = alt ? 0 : e.Overlay;
                NumberBox(s, first, x0 + 2, y, overAll ? 0xc : 0xf);
                NumberBox(s, second, markerX + 2, y, 0xc);
            }
            x += iconW - shrink + gap;
        }
    }

    // ---- colony badge and unit figure ---------------------------------------------------------------------------

    /// <summary>
    /// FUN_000265ac(colony, x, y, 100, showPopulation, 0): the flag 0x77 + owner at (x, y) (after the declaration
    /// the Tory nation 0x7a4ae shows the human's flag and the human the rebel flag 0x83), the settlement picture
    /// ((stockade/fort/fortress count + 3) &amp; 3) + 1 at (x + 6, y + 4) and the population at (x + 7, y + 7),
    /// outlined in pen 0, pen 0xf (0xa at 50% Sons of Liberty, 0xb at 100%).
    /// </summary>
    public void ColonyBadge(Surface s, Colony c, int x, int y, bool showPopulation = true)
    {
        int owner = (int)c.Owner;
        int flag = 0x77 + owner;
        if (_c.Declared && owner == _c.ToryNation) flag = 0x77 + _c.Header.HumanNation;
        else if (_c.Declared && owner == _c.Header.HumanNation) flag = 0x83;
        int forts = 0;
        for (int b = 0; b < 3; b++)
            if (ColonyContext.Has(c, b)) forts++;
        Icon(s, flag, x, y);
        Icon(s, ((forts + 3) & 3) + 1, x + 6, y + 4);
        if (!showPopulation) return;
        string pop = c.Population.ToString();
        int pen = (c.Flags & 4) == 0 ? 0xf : (c.Flags & 2) != 0 ? 0xb : 0xa;
        int tx = x + 7, ty = y + 7;
        Text(s, pop, tx - 1, ty, 0);
        Text(s, pop, tx + 1, ty, 0);
        Text(s, pop, tx, ty - 1, 0);
        Text(s, pop, tx, ty + 1, 0);
        Text(s, pop, tx, ty, pen);
    }

    /// <summary>
    /// FUN_00025888: Icons frame of a unit. Colonists show their profession; the five specialist-capable units show
    /// the "plain" icon unless their profession is the expert one; a damaged artillery shows 0x42.
    /// </summary>
    public int UnitIcon(int type, int profession, bool damaged = false)
    {
        if (type == 0) return JobIcon(profession);
        if (type == 11 && damaged) return 0x42;
        return type switch
        {
            2 when profession != 20 => 0x4a,
            1 when profession != 21 => 0x4b,
            4 when profession != 21 => 0x4d,
            5 when profession != 22 => 0x4c,
            3 when profession != 24 => 0x4e,
            _ => _c.Rules.Units[type].Icon,
        };
    }

    /// <summary>0x25a50..0x25afc: where the nation box goes relative to the icon.</summary>
    public static int Shape(int type, bool damaged) => type switch
    {
        >= 15 and <= 18 => 1,
        13 or 14 => 3,
        21 or 22 or 5 or 4 or 7 or 8 => 3,
        11 when damaged => 4,
        10 or 11 or 12 => 2,
        _ => 0,
    };

    /// <summary>
    /// FUN_00025a02(unit, x, y, 0, 100): the unit icon with its nation box holding the orders letter (0x8063e;
    /// nations ≥ 4 use orders 0). The letter is pen 0 except for orders 1 and 6 (fortified / sentry), drawn in the
    /// nation colour − 8 (pen 8 for natives).
    /// </summary>
    public void UnitFigure(Surface s, Unit u, int x, int y)
    {
        int type = (int)u.Type;
        int nation = (int)u.Owner;
        int orders = nation >= 4 ? 0 : (int)u.Orders;
        if (orders >= _c.Rules.Orders.Count) orders = 0;
        bool damaged = false;
        int icon = UnitIcon(type, (int)u.Specialty, damaged);
        var frame = _c.Icon(icon);
        int iconW = frame.Width, iconH = frame.Height;
        string letter = _c.Rules.Orders[orders].Key.ToString();
        int boxPen = nation < 4 || nation - 4 < _c.Rules.Tribes.Count ? _c.Rules.NationColour(nation, _c.State.Header) : 0;
        int letterPen = orders is 1 or 6 ? nation < 4 ? boxPen - 8 : 8 : 0;
        int boxW = Small.Measure(letter) + 3, boxH = Small.Height + 3;
        int iconX = x, boxX = x + iconW, boxY;
        if (iconW + boxW > 16) boxX = x + 16 - boxW;
        bool silhouetteFirst;
        int shape = Shape(type, damaged);
        switch (shape)
        {
            case 1:
                boxY = y;
                silhouetteFirst = false;
                break;
            case 2:
            case 4:
                boxX = x - boxW / 2 + 9;
                boxY = shape == 4 ? y + 2 : y;
                silhouetteFirst = true;
                break;
            case 3:
                boxX = x;
                boxY = y;
                iconX = iconW + boxW + 2 > 16 ? x + 14 - iconW : x + boxW;
                silhouetteFirst = true;
                break;
            default:
                boxY = y + iconH - boxH;
                silhouetteFirst = false;
                break;
        }
        if (silhouetteFirst) s.BlitSolid(frame.Image, iconX + frame.X, y + frame.Y, _c.Pen(0));
        s.FillRect(boxX, boxY, boxW, boxH, _c.Pen(0));
        s.FillRect(boxX + 1, boxY + 1, boxW - 2, boxH - 2, _c.Pen(boxPen));
        if (!silhouetteFirst) s.BlitSolid(frame.Image, iconX + frame.X, y + frame.Y, _c.Pen(0));
        s.DrawFrame(frame, iconX + 2, y);
        Text(s, letter, boxX + 2, boxY + 2, letterPen);
    }
}
