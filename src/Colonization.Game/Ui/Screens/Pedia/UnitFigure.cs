using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Screens.Pedia;

/// <summary>
/// The unit figure the Colonizopedia unit page draws for its temporary unit: FUN_00025a02 called with
/// flags 0 and mode 100 (icon plus nation box), with the icon chosen by FUN_00025888. The temporary unit
/// (FUN_00029e1e at 0x40ce4) belongs to the current player, has no orders and is not a foreign ship, so the
/// cargo-count, strength and debug-letter variants of the box never apply here.
/// </summary>
public sealed class UnitFigure
{
    private readonly PediaContent _c;

    public UnitFigure(PediaContent content) => _c = content;

    /// <summary>
    /// FUN_00025888: Icons.ss frame (1-based) of a unit. Colonists show their profession; the five
    /// specialist-capable units show the "plain" icon unless their profession is the expert one.
    /// </summary>
    public int IconFrame(int type, int profession, bool damaged)
    {
        if (type == 0)
        {
            return profession switch
            {
                19 or 28 => 0x65,
                20 => 0x3b,
                21 => 0x3c,
                22 => 0x3d,
                24 => 0x3e,
                25 => 0x6b,
                26 => 0x6c,
                27 => 0x43,
                _ => 0x52 + profession,
            };
        }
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

    /// <summary>FUN_00025a02 (flags 0, mode 100): draws the unit at (x, y).</summary>
    public void Draw(Surface s, int type, int profession, int nation, int x, int y, bool damaged = false)
    {
        var theme = _c.Theme;
        var small = theme.SmallFont;
        int icon = IconFrame(type, profession, damaged);
        var frame = _c.Icons.Frames[icon - 1];
        int iconW = frame.Width, iconH = frame.Height;

        // 0x25b00: the letter is the order key (0x8063e), orders 0 for a fresh unit; nations >= 4 use 0.
        string letter = _c.Rules.Orders[0].Key.ToString();
        // 0x25bae: the box colour is the nation colour (0x76cda).
        int boxPen = nation < 4 ? _c.Rules.Nations[nation].ColorIndex : 0;
        int boxW = small.Measure(letter) + 3;
        int boxH = small.Height + 3;

        // 0x25d58: icon at x, box to its right but within 16 pixels.
        int iconX = x;
        int boxX = x + iconW;
        if (iconW + boxW > 16) boxX = x + 16 - boxW;
        int boxY;
        bool silhouetteFirst;
        switch (Shape(type, damaged))
        {
            case 1: // 0x25dca
                boxY = y;
                silhouetteFirst = false;
                break;
            case 2:
            case 4: // 0x25d9a
                boxX = x - boxW / 2 + 9;
                boxY = Shape(type, damaged) == 4 ? y + 2 : y;
                silhouetteFirst = true;
                break;
            case 3: // 0x25dd6
                boxX = x;
                boxY = y;
                iconX = iconW + boxW + 2 > 16 ? x + 14 - iconW : x + boxW;
                silhouetteFirst = true;
                break;
            default: // 0x25e10
                boxY = y + iconH - boxH;
                silhouetteFirst = false;
                break;
        }

        // FUN_0002599c flag 1: silhouette in pen 0 at (x, y); flag 2: the icon at (x + 2, y).
        if (silhouetteFirst) s.BlitSolid(frame.Image, iconX + frame.X, y + frame.Y, theme.Color(0));
        s.FillRect(boxX, boxY, boxW, boxH, theme.Color(0));
        s.FillRect(boxX + 1, boxY + 1, boxW - 2, boxH - 2, theme.Color(boxPen));
        if (!silhouetteFirst) s.BlitSolid(frame.Image, iconX + frame.X, y + frame.Y, theme.Color(0));
        s.DrawFrame(frame, iconX + 2, y);

        // 0x25f58: the letter pen is 0 unless the orders are 1 or 6 (not the case for a fresh unit).
        _c.Dialogs.Renderer.DrawText(s, small, letter, boxX + 2, boxY + 2, 0);
    }
}
