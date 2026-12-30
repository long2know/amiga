using Colonization.Game.Engine;
using Colonization.Game.Rules;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.Europe;

/// <summary>The click areas of FUN_0006e3e6 (values stored in 0x82788).</summary>
public enum EuropeArea
{
    Market = 0,
    Harbor = 1,
    BoundFor = 2,
    ExpectedSoon = 3,
    Docks = 4,
    Buttons = 5,
    None = 0xF,
}

/// <summary>Position of a unit icon in one of the Europe lists.</summary>
public readonly record struct EuropeSlot(int Level, int X, int Y, int Size)
{
    public bool Visible => Level < 3;
    public Rect Bounds => new(X, Y, Size, Size);
}

/// <summary>Fixed geometry of the Europe screen (hunk96).</summary>
public static class EuropeLayout
{
    // FUN_0006e3e6 rectangles.
    public static readonly Rect ButtonsArea = new(0x115, 0x59, 0x25, 0x20);
    public static readonly Rect MarketArea = new(7, 0xB3, 0x131, 0x15);
    public static readonly Rect HarborArea = new(0x93, 0x76, 0x51, 0x3C);
    public static readonly Rect BoundForArea = new(0x4C, 0x76, 0x46, 0x33);
    public static readonly Rect ExpectedSoonArea = new(5, 0x76, 0x46, 0x33);
    public static readonly Rect DocksArea = new(0xE4, 0x78, 0x60, 0x3B);
    /// <summary>FUN_0006e922: the transaction log area (0, 8)-(320, 0x50), first line at y 0x0C.</summary>
    public static readonly Rect LogArea = new(0, 8, 320, 0x50);
    public const int LogTop = 0x0C;

    public const int GoodsCount = 16;
    public const int GoodsPitch = 0x13, GoodsX = 8, GoodsIconY = 0xB5, GoodsPriceY = 0xC2;

    public const int HoldX = 0x97, HoldPitch = 12, HoldY = 0xA5, HoldW = 10, HoldH = 12, MaxHolds = 6;

    public const int DockX = 0xE9, DockPitch = 0x11, DockRow0Y = 0x8A, DockRow1Y = 0xA1;

    public const int ButtonX = 0x115, ButtonY = 0x59, ButtonW = 0x25;

    /// <summary>FUN_0006e3e6: which area contains (x, y).</summary>
    public static EuropeArea AreaAt(int x, int y)
    {
        if (ButtonsArea.Contains(x, y)) return EuropeArea.Buttons;
        if (MarketArea.Contains(x, y)) return EuropeArea.Market;
        if (HarborArea.Contains(x, y)) return EuropeArea.Harbor;
        if (BoundForArea.Contains(x, y)) return EuropeArea.BoundFor;
        if (ExpectedSoonArea.Contains(x, y)) return EuropeArea.ExpectedSoon;
        if (DocksArea.Contains(x, y)) return EuropeArea.Docks;
        return EuropeArea.None;
    }

    /// <summary>FUN_0006ff9a: market goods under x ((x - 7) / 0x13), or -1.</summary>
    public static int GoodsAt(int x, int y)
    {
        if (!MarketArea.Contains(x, y)) return -1;
        int g = (x - 7) / GoodsPitch;
        return g < GoodsCount ? g : -1;
    }

    /// <summary>FUN_0006d3d0: left edge of market slot <paramref name="g"/>.</summary>
    public static int GoodsSlotX(int g) => GoodsX + GoodsPitch * g;

    public static Rect GoodsRect(int g) => new(GoodsSlotX(g) - 1, 0xB3, 0x13, 0x15);

    /// <summary>FUN_0006fb22: hold under (x, y) ((x - 0x97) / 12), or -1.</summary>
    public static int HoldAt(int x, int y)
    {
        if (y < HoldY || y >= HoldY + HoldH || x < HoldX) return -1;
        int i = (x - HoldX) / HoldPitch;
        return i < MaxHolds ? i : -1;
    }

    public static Rect HoldRect(int i) => new(HoldX + HoldPitch * i, HoldY, HoldW, HoldH);

    /// <summary>FUN_0006e188: button index under y ((y - 0x59) / pitch), or -1.</summary>
    public static int ButtonAt(int x, int y, int fontHeight)
    {
        if (!ButtonsArea.Contains(x, y)) return -1;
        int i = (y - ButtonY) / ButtonPitch(fontHeight);
        return i < 3 ? i : -1;
    }

    public static int ButtonHeight(int fontHeight) => fontHeight + 3;
    public static int ButtonPitch(int fontHeight) => fontHeight + 5;
    public static Rect ButtonRect(int i, int fontHeight) => new(ButtonX, ButtonY + i * ButtonPitch(fontHeight), ButtonW, ButtonHeight(fontHeight));

    /// <summary>
    /// FUN_0006d58c: slot <paramref name="counter"/> of a unit row: four full-size icons, then eight at half size
    /// above them, then <paramref name="limit"/> mini icons above those; later units are not shown.
    /// </summary>
    public static EuropeSlot RowSlot(int counter, int xbase, int spacing, int limit)
    {
        int level, idx;
        if (counter < 4) (level, idx) = (0, counter);
        else if (counter - 4 < 8) (level, idx) = (1, counter - 4);
        else if (counter - 12 < limit) (level, idx) = (2, counter - 12);
        else return new EuropeSlot(3, 0, 0, 0);
        int size = 16 >> level;
        int step = level switch { 0 => 16 + spacing, 1 => 8, _ => 5 };
        int x = xbase + idx * step;
        int y;
        switch (level)
        {
            case 0:
                y = 0x92;
                break;
            case 1:
                y = 0x89;
                x += 2;
                size -= 2;
                break;
            default:
                y = 0x84;
                x += 1;
                size -= 1;
                break;
        }
        return new EuropeSlot(level, x, y, size);
    }

    /// <summary>FUN_0006d7c8: ships in port, x base 0x96, spacing 2, five mini icons.</summary>
    public static EuropeSlot HarborSlot(int i) => RowSlot(i, 0x96, 2, 5);
    /// <summary>FUN_0006dada: Bound For list, x base 0x4D, spacing 1, thirteen mini icons.</summary>
    public static EuropeSlot BoundForSlot(int i) => RowSlot(i, 0x4D, 1, 0xD);
    /// <summary>FUN_0006dc18: Expected Soon list, x base 6, spacing 1, thirteen mini icons.</summary>
    public static EuropeSlot ExpectedSoonSlot(int i) => RowSlot(i, 6, 1, 0xD);

    /// <summary>FUN_0006dd26: dock unit <paramref name="i"/>: three at y 0x8A, five at y 0xA1, the rest hidden.</summary>
    public static EuropeSlot DockSlot(int i)
    {
        if (i < 3) return new EuropeSlot(0, DockX + DockPitch * i, DockRow0Y, 16);
        if (i - 3 < 5) return new EuropeSlot(1, DockX + DockPitch * (i - 3), DockRow1Y, 16);
        return new EuropeSlot(3, 0, 0, 0);
    }

    /// <summary>First visible slot containing (x, y) in a list laid out by <paramref name="slot"/>.</summary>
    public static int IndexAt(int count, Func<int, EuropeSlot> slot, int x, int y)
    {
        for (int i = 0; i < count; i++)
        {
            var s = slot(i);
            if (s.Visible && s.Bounds.Contains(x, y)) return i;
        }
        return -1;
    }

    /// <summary>
    /// FUN_00025888: Icons.ss frame (1-based) for a unit: colonists show their profession, the five
    /// specialist-capable units their "plain" icon unless the profession is the expert one, damaged artillery 0x42.
    /// </summary>
    public static int IconFrame(GameRules rules, Unit u)
    {
        int spec = (int)u.Specialty;
        if (u.Type == UnitType.Colonist)
        {
            return spec switch
            {
                0x13 or 0x1C => 0x65,
                0x14 => 0x3B,
                0x15 => 0x3C,
                0x16 => 0x3D,
                0x18 => 0x3E,
                0x19 => 0x6B,
                0x1A => 0x6C,
                0x1B => 0x43,
                _ => 0x52 + spec,
            };
        }
        if (u.Type == UnitType.Artillery && (u.Byte04 & 0x80) != 0) return 0x42;
        return u.Type switch
        {
            UnitType.Pioneer when spec != 0x14 => 0x4A,
            UnitType.Soldier when spec != 0x15 => 0x4B,
            UnitType.Dragoon when spec != 0x15 => 0x4D,
            UnitType.Scout when spec != 0x16 => 0x4C,
            UnitType.Missionary when spec != 0x18 => 0x4E,
            _ => rules.Units[(int)u.Type].Icon,
        };
    }

    /// <summary>Icons.ss frame (1-based) of goods g: full-hold icon 0x17 + g, partial-hold 0x27 + g (FUN_0006d7c8).</summary>
    public static int GoodsFrame(int g, bool full = true) => (full ? 0x17 : 0x27) + g;

    /// <summary>Icons.ss frame (1-based) of the boycott mark (FUN_0006d3d0).</summary>
    public const int BoycottFrame = 0x38;
    /// <summary>Icons.ss frame (1-based) of a hold the ship does not have.</summary>
    public const int NoHoldFrame = 0x7B;
}
