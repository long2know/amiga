using Colonization.Game.Engine;

namespace Colonization.Game.World;

/// <summary>
/// FUN_000215f6 (hunk20): the 2×2-pixel-per-tile overview map in the top-right panel of the main screen
/// (x 240..319, y 7..48, 40×21 tiles).
/// </summary>
public static class Minimap
{
    public const int ScreenX = 240, ScreenY = 7, TilesX = 40, TilesY = 21;

    /// <summary>0x770cc: palette index per terrain code (raw &amp; 0x1F; hills bit → 0x1C, mountains → 0x1B).</summary>
    public static ReadOnlySpan<byte> Colours =>
    [
        20, 21, 23, 22, 6, 6, 10, 10,
        7, 21, 23, 22, 7, 7, 7, 7,
        7, 21, 23, 22, 7, 7, 7, 7,
        8, 11, 12, 20, 21,
    ];

    /// <summary>0x8101c/0x8101e: top-left tile shown for a view centred on (cx, cy).</summary>
    public static (int X, int Y) Origin(WorldMap map, int cx, int cy) =>
        (Math.Min(Math.Max(cx - TilesX / 2, 1), map.Width - 1 - TilesX),
         Math.Min(Math.Max(cy - TilesY / 2, 1), map.Height - 1 - TilesY));

    /// <summary>Colour of one tile: 0 if unexplored by <paramref name="player"/> (-1 = all visible).</summary>
    public static byte TileColour(WorldMap map, int x, int y, int player)
    {
        if (player >= 0 && (map.VisibilityAt(x, y) & TerrainCodes.VisibleBit(player)) == 0) return 0;
        int raw = map.Raw(x, y);
        int t = (raw & TerrainCodes.Hills) != 0
            ? (raw & TerrainCodes.Major) != 0 ? TerrainCodes.Mountains : TerrainCodes.HillsType
            : raw & TerrainCodes.TypeMask;
        return t < Colours.Length ? Colours[t] : (byte)0;
    }

    /// <summary>
    /// Draws tiles (x..x+w-1, y..y+h-1) relative to the minimap origin (<paramref name="ox"/>, <paramref name="oy"/>).
    /// <paramref name="solid"/> draws them in a single colour (the original's flag argument, colour byte 0x799f7).
    /// </summary>
    public static void Draw(Surface target, WorldMap map, int ox, int oy, int x, int y, int w, int h, int player,
        byte? solid = null, int screenX = ScreenX)
    {
        for (int row = 0; row < h; row++)
            for (int col = 0; col < w; col++)
            {
                byte c = solid ?? TileColour(map, x + col, y + row, player);
                target.FillRect(screenX + (x - ox + col) * 2, ScreenY + (y - oy + row) * 2, 2, 2, c);
            }
    }

    /// <summary>Draws the whole 40×21 minimap for a view centred on (cx, cy), its left edge at <paramref name="screenX"/>
    /// (moved right in a widescreen layout).</summary>
    public static (int X, int Y) DrawAll(Surface target, WorldMap map, int cx, int cy, int player, int screenX = ScreenX)
    {
        var (ox, oy) = Origin(map, cx, cy);
        Draw(target, map, ox, oy, ox, oy, TilesX, TilesY, player, screenX: screenX);
        return (ox, oy);
    }
}
