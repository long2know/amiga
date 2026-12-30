using Colonization.Game.Rules;
using Colonization.Game.World;

namespace Colonization.Game.Logic.NewGame;

/// <summary>
/// hunk48_start (0x2ecc8): rates every tile as a colony site and stores the score (0..15) in map layer 3
/// (0x77042, the low nibble later read by the AI). Run once by the new-game setup, before any nation can see
/// a tile, so the whole byte is written.
/// </summary>
public static class SiteScores
{
    public static void Compute(WorldMap map, GameRules rules)
    {
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                map.Visibility[map.Index(x, y)] = (byte)Score(map, rules, x, y);
    }

    /// <summary>The score of one tile (0x2ecd8..0x2eed8).</summary>
    public static int Score(WorldMap map, GameRules rules, int x, int y)
    {
        int sum = 0;
        if (map.InBounds(x, y) && !map.IsWater(x, y))
        {
            // The 21 tiles of the colony radius: 0x77260/0x77275 (index 20 is the centre).
            for (int i = 0; i <= 20; i++)
            {
                int nx = x + Directions.Dx20(i), ny = y + Directions.Dy20(i);
                if (!map.InBounds(nx, ny)) continue;
                int t = map.EffectiveType(nx, ny);
                var r = map.ResourceAt(nx, ny);
                int v;
                if (r == MapResource.None)
                {
                    if (t == TerrainCodes.Ocean)
                    {
                        // Ocean is worth more next to land (0x7724e/0x77257 ring, centre excluded).
                        int c = 2;
                        for (int k = 0; k < 8; k++)
                            if (!map.IsWater(nx + Directions.Dx8(k), ny + Directions.Dy8(k))) c += 2;
                        v = c >> 2;
                    }
                    else v = (byte)rules.Terrain[t].SiteValue;   // 0x7a5d7 + t*16
                }
                else v = (byte)rules.Resources[(int)r].SiteValue; // 0x80526
                if ((map.Raw(nx, ny) & 0x40) != 0) v++;             // river

                int w = 2;
                if (i < 4)
                {
                    w = 5;
                    if (t == TerrainCodes.Ocean) v = (short)(v + 1) >> 1;
                }
                if (i < 8) w += 2;
                if (i < 12) w++;
                if (i < 20) w++;
                if (i == 20) w = 4;
                sum += (short)(v * w) >> 1;
            }
        }
        // FUN_0004d1c2 + FUN_00020fba: only sites on the main ocean (area 1) keep the full score.
        bool coastal = TileQueries.TouchesWater(map, x, y, out int wx, out int wy) && map.Area(wx, wy) == 1;
        if (!coastal) sum >>= 1;
        int type = map.EffectiveType(x, y);
        if (type == TerrainCodes.Mountains) sum = 0;
        if (type == TerrainCodes.HillsType) sum >>= 1;
        return Math.Min(sum / 10, 15);                               // hunk30_start: min(sum / 10, 15)
    }
}
