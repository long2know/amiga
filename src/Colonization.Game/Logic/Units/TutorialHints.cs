using Colonization.Game.Logic.Game;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Units;

/// <summary>Payload of a tutorial hint: the FUN_0001d106 picture MSS<see cref="Number"/> (−1 = no picture).</summary>
public sealed record TutorialPicture(int Number);

/// <summary>
/// FUN_0001d3d6: the map tutorial hints. In tutorial games (game flag 0x80) the unit selection FUN_0001e278 and
/// the human loop FUN_00020c3e, when it waits for a key, look at the active unit: a human unit on the map without
/// orders may trigger one hint (each shown once, remembered in the option bits 0x7A462/0x7A463 or the hint bits
/// 0x7A45C/0x7A45D). The hints are tested in this order and at most one is shown per call.
/// </summary>
public static class TutorialHints
{
    /// <summary>Runs FUN_0001d3d6 when the tutorial is on and a unit is active. Returns the key shown, or null.</summary>
    public static string? Check(GameSession s)
    {
        var h = s.Header;
        if ((h.GameFlags & 0x80) == 0 || h.ActiveUnit < 0) return null;
        return Run(s);
    }

    /// <summary>FUN_0001d3d6 itself.</summary>
    public static string? Run(GameSession s)
    {
        var h = s.Header;
        var st = s.State;
        var map = s.Map;
        var rules = s.Rules;
        int unit = h.ActiveUnit;
        if (unit < 0 || unit >= h.UnitCount || unit >= st.Units.Count) return null;
        var u = st.Units[unit];
        if (u.Orders != UnitOrders.None) return null;
        int n = u.NationByte & 0x0F;
        if (n != h.HumanNation || !map.InBounds(u.X, u.Y)) return null;
        int x = u.X, y = u.Y, type = (int)u.Type;
        string typeName = type < rules.Units.Count ? rules.Units[type].Name : "";
        int colonies = n < st.Reports.ColoniesPerNation.Length ? st.Reports.ColoniesPerNation[n] : 0;

        string? Show(string key, int picture, Action set, params string?[] strings)
        {
            var m = new GameMessage(GameMessageKind.Info, key, n) { Unit = unit, Payload = new TutorialPicture(picture) };
            for (int i = 0; i < strings.Length; i++) m.S(i, strings[i]);
            s.Post(m);
            set();
            return key;
        }

        if (h.Turn == 0 && h.Difficulty == 0 && (h.OptionFlags & 0x10) == 0)
            return Show("TUTORIAL1", 0, () => h.OptionFlags |= 0x10, typeName);
        if ((h.OptionFlags & 0x4000) == 0 && h.Turn < 20 && type > 12 && type < 19 && u.HoldCount == 0 &&
            u.Link18 < 0 && u.Link1A < 0)
            return Show("TUTORIAL11", 0, () => h.OptionFlags |= 0x4000, typeName, rules.Nations[n].HomePort);
        if ((h.HintFlags & 1) == 0 && h.Turn < 20 && u.Type == UnitType.Pioneer && colonies == 0 && !map.IsWater(x, y))
            return Show("TUTORIAL13", -1, () => h.HintFlags |= 1);
        if ((h.HintFlags & 2) == 0 && h.Turn < 20 && !map.IsWater(x, y) && u.Type == UnitType.Soldier)
            return Show("TUTORIAL14", 1, () => h.HintFlags |= 2);

        if (h.Turn < 40 && (h.HintFlags & 8) == 0 && u.Type == UnitType.Colonist)
        {
            int c = s.Colonies.ColonyAt(x, y);                                               // FUN_0004dbe0
            if (c >= 0) return Show("TUTORIAL15", 5, () => h.HintFlags |= 8, st.Colonies[c].Name);
        }

        if ((h.OptionFlags & 0x40) == 0 && colonies == 0 && u.Type == UnitType.Pioneer)
        {
            int goods = FirstColonySite(s, x, y);
            if (goods >= 0)
                return Show("TUTORIAL3", 3, () => h.OptionFlags |= 0x40, rules.Cargo[goods].Name);
        }

        if ((h.OptionFlags & 0x800) == 0 && u.Type == UnitType.Colonist && (int)u.Specialty is 0x1C or 0x19)
        {
            bool met = false;
            for (int t = 0; t < 8; t++)
                if ((s.Natives.Relation(n, t + 4) & 0x20) != 0) met = true;                   // hunk74_start
            if (met)
            {
                int job = (int)u.Specialty == 0x1C ? 0x13 : (int)u.Specialty;
                return Show("TUTORIAL8", 5, () => h.OptionFlags |= 0x800, job < rules.Jobs.Count ? rules.Jobs[job].Name : "");
            }
        }

        if ((h.OptionFlags & 0x1000) == 0 && u.Type == UnitType.Pioneer && NextToOwnColony(s, x, y, n) >= 0 &&
            (map.FlagsAt(x, y) & 0xA) == 0)
        {
            int t = map.EffectiveType(x, y);
            if ((t >= 8 && t < 16) || (t >= 16 && t < 24) || t == 0x1B || t == 0x1C)
                return Show("TUTORIAL9", 3, () => h.OptionFlags |= 0x1000);
        }

        if ((h.OptionFlags & 0x2000) == 0 && u.Type == UnitType.Pioneer && NextToOwnColony(s, x, y, n) is int col and >= 0 &&
            (map.FlagsAt(x, y) & 0x40) == 0 && GoodToPlow(s, x, y, st.Colonies[col]))
            return Show("TUTORIAL10", 3, () => h.OptionFlags |= 0x2000);

        if ((h.HintFlags & 0x80) == 0 && u.Type == UnitType.Colonist && (int)u.Specialty == 0x1B)
            return Show("TUTORIAL19", 4, () => h.HintFlags |= 0x80);
        return null;
    }

    /// <summary>FUN_0004d25c(x, y, −1, −1) with distance 1 (0x826F8) to a colony of <paramref name="nation"/> (0x825B8 +0x1A).</summary>
    private static int NextToOwnColony(GameSession s, int x, int y, int nation)
    {
        int c = s.Natives.NearestColony(x, y, -1, -1, out int d);
        return c >= 0 && d == 1 && (int)s.State.Colonies[c].Owner == nation ? c : -1;
    }

    /// <summary>
    /// 0x1D99C..0x1DA72 (TUTORIAL10): open land of types 2..5 is worth plowing; forest over such land is worth
    /// clearing from turn 16 when the colony has no open land of types 2..5 around it but at least two forests.
    /// </summary>
    private static bool GoodToPlow(GameSession s, int x, int y, Colony colony)
    {
        var map = s.Map;
        int t = map.EffectiveType(x, y);
        bool clear = t >= 8 && t < 24;
        if ((t & 7) < 2 || (t & 7) > 5) clear = false;
        if (s.Header.Turn < 16) clear = false;
        int forests = 0;
        for (int d = 0; d < 8; d++)
        {
            int nt = map.EffectiveType(colony.X + Directions.Dx8(d), colony.Y + Directions.Dy8(d));
            if (nt >= 2 && nt <= 5) clear = false;
            if (nt >= 8 && nt < 24) forests++;
        }
        if (forests < 2) clear = false;
        return clear || (t >= 2 && t <= 5);
    }

    /// <summary>
    /// 0x1D674..0x1D7C6 (TUTORIAL3): a good first colony site is a land tile (not hills, mountains or arctic,
    /// types 0x19..0x1C) that is not next to a colony and touches the main ocean (FUN_0004d1c2 + FUN_00020fba area 1).
    /// Over the tile and its 8 neighbours, tiles with food (terrain +7) are counted and the resources (FUN_000212c2)
    /// pick the goods to praise; a land area with room (0x80D82[area] &lt; 7) counts once more. Returns the cargo
    /// index for %STRING0 when a resource was found and the count reached 5, else −1.
    /// </summary>
    private static int FirstColonySite(GameSession s, int x, int y)
    {
        var map = s.Map;
        int t = map.EffectiveType(x, y);
        bool ok = t is not (0x19 or 0x1A or 0x1B or 0x1C);
        if (s.Natives.NearestColony(x, y, -1, -1, out int dist) >= 0 && dist == 1) ok = false;
        if (!(TileQueries.TouchesWater(map, x, y, out int wx, out int wy) && map.Area(wx, wy) == 1)) ok = false;
        if (!ok) return -1;

        int count = 0, goods = -1;
        for (int d = 0; d < 9; d++)
        {
            int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
            int nt = map.EffectiveType(nx, ny);
            if (nt < s.Rules.Terrain.Count && s.Rules.Terrain[nt].Yields[0] != 0) count++;
            int r = (int)map.ResourceAt(nx, ny);
            switch (r)
            {
                case 2: if (goods < 0) goods = 0; break;   // wheat: food
                case 3: goods = 3; break;                  // cotton
                case 4: goods = 2; break;                  // tobacco
                case 5: goods = 1; break;                  // sugar
                case 6: goods = 6; break;                  // minerals: ore
                case 8 or 9: goods = 4; break;             // beaver, game: furs
                case 10: if (goods < 0) goods = 5; break;  // timber: lumber
                case 12: goods = 7; break;                 // silver
                case 13: goods = 6; break;                 // ore
            }
        }
        int area = map.LandArea(x, y);                                                       // FUN_00021098
        if (area > 0 && s.State.Tail.Words80D82[area] < 7) count++;
        return goods >= 0 && count >= 5 ? goods : -1;
    }
}
