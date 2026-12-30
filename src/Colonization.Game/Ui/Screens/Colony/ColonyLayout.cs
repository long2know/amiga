using Colonization.Game.Logic.Colonies;
using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Screens.ColonyView;

/// <summary>Areas of the colony screen (hit regions of the main loop FUN_0006b6a4 / FUN_00069792).</summary>
public enum ColonyArea
{
    None,
    /// <summary>The fifteen building lots (0, 8, 199, 120).</summary>
    Buildings,
    /// <summary>The 5×5 surroundings (200, 8, 120, 120).</summary>
    Map,
    /// <summary>The colonist strip with the SoL line and food summary (4, 130, 120, 48).</summary>
    Strip,
    /// <summary>Carriers in the colony and the holds of the selected one (121, 130, 84, 48).</summary>
    Ships,
    /// <summary>Production summary / units present / build panel, by mode (209, 130, 89, 48).</summary>
    Panel,
    /// <summary>The three mode tabs (299, 132, 17, 45).</summary>
    Modes,
    /// <summary>The sixteen goods of the warehouse (7, 179, 305, 21).</summary>
    Warehouse,
    /// <summary>The exit door (305, 179, 15, 21).</summary>
    Exit,
    /// <summary>Area 10: the band above the surroundings (200, 8, 320, 16); a click renames the colony (FUN_0006b83c).</summary>
    Title,
}

/// <summary>An item slot in a list of the lower panels.</summary>
public readonly record struct ColonySlot(int X, int Y, int Size, bool Large)
{
    public Rect Bounds => new(X, Y, Size, Size);
}

/// <summary>Fixed geometry of the colony screen (hunk95).</summary>
public static class ColonyLayout
{
    public static readonly Rect BuildingsArea = new(0, 8, 199, 120);
    public static readonly Rect MapArea = new(200, 8, 120, 120);
    public static readonly Rect StripArea = new(4, 130, 120, 48);
    public static readonly Rect ShipsArea = new(121, 130, 84, 48);
    public static readonly Rect PanelArea = new(209, 130, 89, 48);
    public static readonly Rect ModesArea = new(299, 132, 17, 45);
    public static readonly Rect WarehouseArea = new(7, 179, 305, 21);
    public static readonly Rect ExitArea = new(305, 179, 15, 21);

    /// <summary>Map cell size: the 16-pixel terrain magnified 1.5× (FUN_00039630).</summary>
    public const int CellSize = 24;
    public const int MapX = 200, MapY = 8;

    /// <summary>Warehouse: goods pitch 0x13 from x 7, icon at y 0xB5, amount at y 0xC2.</summary>
    public const int GoodsPitch = 0x13, GoodsX = 8, GoodsIconY = 0xB5, GoodsAmountY = 0xC2;

    /// <summary>Strip colonists at y 0x8E from x 6 (FUN_00066ac0).</summary>
    public const int StripY = 0x8E, StripX = 6, StripWidth = 0x5F;

    /// <summary>Mode tabs: first Icons.ss frame 0x44, x 0x12B from y 0x84 (FUN_00067f62).</summary>
    public const int TabFrame = 0x44, TabX = 0x12B, TabY = 0x84, TabCount = 3;

    /// <summary>Panel title (FUN_000254f4 at x 0xD1 width 0x59, y 0x84, pen 0x39).</summary>
    public const int PanelTitleX = 0xD1, PanelTitleW = 0x59, PanelTitleY = 0x84, TitlePen = 0x39;

    /// <summary>Ships panel title (x 0x79 width 0x54).</summary>
    public const int ShipsTitleX = 0x79, ShipsTitleW = 0x54;

    /// <summary>FUN_0006781c: hold i of the selected carrier at (0x7F + 12 i, 0xA5), 10×22.</summary>
    public static Rect HoldRect(int i) => new(0x7F + 12 * i, 0xA5, 10, 0x16);
    public const int MaxHolds = 6, ClosedHoldFrame = 0x7B;

    /// <summary>
    /// FUN_0006784a: carriers - four full icons from (0x82, 0x93) every 0x12, then sixteen small ones from (0x7C, 0x8B)
    /// every 5 pixels.
    /// </summary>
    public static ColonySlot ShipSlot(int i)
    {
        if (i < 4) return new ColonySlot(0x82 + 0x12 * i, 0x93, 0x10, true);
        i -= 4;
        return i < 16 ? new ColonySlot(0x7C + 5 * i, 0x8B, 4, false) : new ColonySlot(-100, -100, 0, false);
    }

    public const int MaxShips = 20;

    /// <summary>
    /// FUN_0006713c: units present - five full icons from (0xD3, 0x9E) every 0x12, then two rows of seventeen small
    /// ones at y 0x98 and 0x90 every 5 pixels.
    /// </summary>
    public static ColonySlot UnitSlot(int i)
    {
        if (i < 5) return new ColonySlot(0xD3 + 0x12 * i, 0x9E, 0x10, true);
        i -= 5;
        if (i < 17) return new ColonySlot(0xD3 + 5 * i, 0x98, 4, false);
        i -= 17;
        return i < 17 ? new ColonySlot(0xD3 + 5 * i, 0x90, 4, false) : new ColonySlot(-100, -100, 0, false);
    }

    public const int MaxUnitsShown = 5 + 17 + 17;

    /// <summary>Hit rectangle of the surroundings in FUN_0006951e (the top 16 rows belong to <see cref="TitleArea"/>).</summary>
    public static readonly Rect MapHitArea = new(200, 24, 120, 104);
    public static readonly Rect TitleArea = new(200, 8, 120, 16);

    /// <summary>FUN_0006951e: the area under the pointer, tested in the original order.</summary>
    public static ColonyArea AreaAt(int x, int y)
    {
        if (MapHitArea.Contains(x, y)) return ColonyArea.Map;
        if (ExitArea.Contains(x, y)) return ColonyArea.Exit;
        if (StripArea.Contains(x, y)) return ColonyArea.Strip;
        if (BuildingsArea.Contains(x, y)) return ColonyArea.Buildings;
        if (ModesArea.Contains(x, y)) return ColonyArea.Modes;
        if (WarehouseArea.Contains(x, y)) return ColonyArea.Warehouse;
        if (PanelArea.Contains(x, y)) return ColonyArea.Panel;
        if (ShipsArea.Contains(x, y)) return ColonyArea.Ships;
        if (TitleArea.Contains(x, y)) return ColonyArea.Title;
        return ColonyArea.None;
    }

    /// <summary>FUN_00069c76: map cell (a, b) under the pointer, (-1, -1) outside.</summary>
    public static (int A, int B) CellAt(int x, int y)
    {
        if (!MapArea.Contains(x, y)) return (-1, -1);
        return ((x - MapX) / CellSize, (y - MapY) / CellSize);
    }

    public static Rect CellRect(int a, int b) => new(MapX + a * CellSize, MapY + b * CellSize, CellSize, CellSize);

    /// <summary>Warehouse goods under the pointer: (x − 7) / 19.</summary>
    public static int GoodsAt(int x, int y)
    {
        if (!WarehouseArea.Contains(x, y) || ExitArea.Contains(x, y)) return -1;
        int g = (x - 7) / GoodsPitch;
        return g is >= 0 and < 16 ? g : -1;
    }

    public static Rect GoodsRect(int g) => new(7 + g * GoodsPitch, 0xB3, GoodsPitch, 0x15);

    /// <summary>Mode tab under the pointer; tabs are <paramref name="tabHeight"/> + 2 apart.</summary>
    public static int TabAt(int x, int y, int tabHeight)
    {
        if (!ModesArea.Contains(x, y) || tabHeight <= 0) return -1;
        int i = (y - TabY) / (tabHeight + 2);
        return i is >= 0 and < TabCount ? i : -1;
    }

    public static int HoldAt(int x, int y)
    {
        for (int i = 0; i < MaxHolds; i++)
            if (HoldRect(i).Contains(x, y)) return i;
        return -1;
    }

    /// <summary>Index of the slot under the pointer among <paramref name="count"/> items (last drawn wins).</summary>
    public static int IndexAt(int count, Func<int, ColonySlot> slot, int x, int y)
    {
        for (int i = count - 1; i >= 0; i--)
        {
            var s = slot(i);
            var r = s.Large ? s.Bounds : new Rect(s.X, s.Y, 5, 8);
            if (r.Contains(x, y)) return i;
        }
        return -1;
    }

    /// <summary>FUN_00069944: the first lot (ascending) containing (x, y) that holds a building (<paramref name="lots"/>
    /// = 0x82680); empty lots are skipped so overlapping larger lots never hide a built one.</summary>
    public static int LotAt(int x, int y, ReadOnlySpan<int> lots)
    {
        for (int lot = 0; lot < ColonyLots.LotCount && lot < lots.Length; lot++)
            if (lots[lot] >= 0 && ColonyScreenTables.LotRect(lot).Contains(x, y)) return lot;
        return -1;
    }

    /// <summary>The "BUY" (0xD6) and "CHANGE" (0x10C) buttons at y 0x8A of the build panel (FUN_00067562).</summary>
    public static Rect BuyButton(int textWidth, int textHeight) => new(0xD6, 0x8A, textWidth + 5, textHeight + 3);
    public static Rect ChangeButton(int textWidth, int textHeight) => new(0x10C, 0x8A, textWidth + 5, textHeight + 3);
}
