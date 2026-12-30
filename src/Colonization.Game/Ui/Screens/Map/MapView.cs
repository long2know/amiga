using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.World;

namespace Colonization.Game.Ui.Screens.Map;

/// <summary>What the main screen shows in one frame (the view globals of the original).</summary>
public sealed class MapViewModel
{
    public required GameState State { get; init; }
    public required WorldMap Map { get; init; }
    /// <summary>0x7A472: the nation whose view is drawn.</summary>
    public int Player { get; set; }
    /// <summary>0x7A47E: reveal everything (debug "Reveal Map").</summary>
    public bool Reveal { get; set; }
    /// <summary>0x7A46C: View Pieces mode (cursor instead of the active unit).</summary>
    public bool ViewMode { get; set; }
    /// <summary>0x7A46E: active unit, -1 = none.</summary>
    public int ActiveUnit { get; set; } = -1;
    /// <summary>Blink phase of the active unit (FUN_0001e0ae toggles it every 0x14 ticks); false hides the unit.</summary>
    public bool ActiveVisible { get; set; } = true;
    /// <summary>View-mode cursor tile (0x77066/0x77068).</summary>
    public int CursorX { get; set; } = 1;
    public int CursorY { get; set; } = 1;
    /// <summary>DAT_7a4a2: all units have moved, the panel shows "End of Turn".</summary>
    public bool WaitingForEndOfTurn { get; set; }
    /// <summary>Phase of the blinking "End of Turn" text.</summary>
    public bool EndOfTurnVisible { get; set; } = true;
    /// <summary>"Show Hidden Terrain" (0x2a, FUN_0001f60c): the map window shows bare terrain (FUN_0003d6fa only).</summary>
    public bool HiddenTerrain { get; set; }
    /// <summary>The 0x77068 display filter the hidden-terrain picture was drawn with (0..3).</summary>
    public int TerrainFilter { get; set; }
    /// <summary>Tiles whose units are not drawn (a unit animation draws them itself).</summary>
    public HashSet<(int X, int Y)> HiddenUnitTiles { get; } = [];
    /// <summary>The unit a move animation slides (not drawn on its tile meanwhile); -1 for none.</summary>
    public int HiddenUnit { get; set; } = -1;
}

/// <summary>
/// Drawing of the main screen (hunk 25 / hunk 73): the map window (240×192 at y 8, FUN_0003d6fa), its overlay of
/// villages, colonies and units (FUN_00023704), the minimap (FUN_000234b8) and the information panel
/// (FUN_0002a604). Also answers the hit tests the input code needs.
/// </summary>
public sealed class MapView
{
    public const int MapX = 0, MapY = 8, MapWidth = 240, MapHeight = 192;
    public const int PanelX = 241, PanelY = 50, PanelWidth = 79, PanelHeight = 150;
    /// <summary>Text column of the panel (FUN_0002a604: x 0xF2).</summary>
    public const int PanelTextX = 242;
    /// <summary>Icons sheet frames (0-based; the original passes 1-based numbers).</summary>
    public const int FlagFrame = 118, VillageFrame = 10, CapitalFrame = 17, CursorFrame = 18,
        CargoFullFrame = 22, CargoPartFrame = 38;
    /// <summary>Order letters drawn on the unit flag when the debug flag is set (unit +7 'E').</summary>
    public const char PrivateerLetter = 'X';

    private readonly GameRules _rules;
    private readonly GameLabels _labels;
    private readonly UiTheme _theme;
    private readonly PopupRenderer _popup;
    private readonly IReadOnlyList<SpriteFrame> _icons;

    public MapView(GameAssets assets, GameRules rules, GameLabels labels, UiTheme theme)
        : this(new MapRenderer(assets), assets.Sheet("Icons").Frames, rules, labels, theme) { }

    public MapView(MapRenderer renderer, IReadOnlyList<SpriteFrame> icons, GameRules rules, GameLabels labels, UiTheme theme)
    {
        Renderer = renderer;
        _icons = icons;
        _rules = rules;
        _labels = labels;
        _theme = theme;
        _popup = new PopupRenderer(theme);
    }

    public MapRenderer Renderer { get; }

    /// <summary>
    /// Screen width (320, or wider in a widescreen layout). The map window widens by the extra width (more tiles);
    /// the minimap and the information panel keep their pixel layout, anchored to the right edge.
    /// </summary>
    public int ScreenWidth
    {
        get => _screenWidth;
        set
        {
            _screenWidth = Math.Max(value, Surface.ScreenWidth);
            Renderer.WindowTilesX = (MapWindow.W + 15) / 16;
        }
    }

    private int _screenWidth = Surface.ScreenWidth;

    /// <summary>Extra width of a widescreen layout (0 on the 320-wide screen).</summary>
    public int Shift => _screenWidth - Surface.ScreenWidth;

    /// <summary>The map window (240×192 at (0, 8) on the 320-wide screen).</summary>
    public Rect MapWindow => new(MapX, MapY, MapWidth + Shift, MapHeight);

    /// <summary>Left edge of the information panel (<see cref="PanelX"/> on the 320-wide screen).</summary>
    public int PanelLeft => PanelX + Shift;

    /// <summary>Left edge of the minimap (<see cref="Minimap.ScreenX"/> on the 320-wide screen).</summary>
    public int MinimapX => Minimap.ScreenX + Shift;

    /// <summary>The map shown; hit tests use its current viewport even before the first <see cref="Render"/>.</summary>
    public WorldMap? Map { get; set; }

    /// <summary>Viewport of the current centre and zoom (FUN_0003d6fa's window).</summary>
    public MapViewport Viewport => Map != null ? Renderer.ComputeViewport(Map) : _lastViewport;

    private MapViewport _lastViewport;

    /// <summary>Minimap origin of the last <see cref="Render"/> (0x8101c/0x8101e).</summary>
    public (int X, int Y) MinimapOrigin { get; private set; }

    /// <summary>"End of Turn" text bounds of the last <see cref="Render"/>, empty when not shown.</summary>
    public Rect EndOfTurnBounds { get; private set; }

    /// <summary>Size parameter of the overlay routines (DAT_77060 = 100 &gt;&gt; zoom).</summary>
    public int SizeParam => 100 >> Renderer.Zoom;

    public void Render(Surface s, MapViewModel m)
    {
        DrawMap(s, m);
        DrawMinimap(s, m);
        DrawPanel(s, m);
    }

    // ---- map window ------------------------------------------------------------------------------------------

    /// <summary>FUN_00023704: map, villages, colonies, units, then the country name at the smallest zoom.</summary>
    public void DrawMap(Surface s, MapViewModel m)
    {
        int viewer = m.Reveal ? -1 : m.Player;
        var clip = s.Clip;
        s.Clip = MapWindow.Intersect(clip);
        if (m.HiddenTerrain)
        {
            // FUN_0001f60c: only FUN_0003d6fa's terrain, under the step's display filter.
            int mode = m.Map.DisplayMode;
            m.Map.DisplayMode = m.TerrainFilter;
            _lastViewport = Renderer.Draw(s, m.Map, viewer, MapX, MapY);
            m.Map.DisplayMode = mode;
            s.Clip = clip;
            return;
        }
        var vp = _lastViewport = Renderer.Draw(s, m.Map, viewer, MapX, MapY);
        DrawVillages(s, m, vp);
        DrawColonies(s, m, vp);
        DrawUnits(s, m, vp);
        if (m.ViewMode && vp.Contains(m.CursorX, m.CursorY))
        {
            var (px, py) = TilePixel(m.CursorX, m.CursorY);
            int f = CursorFrame + Renderer.Zoom;
            if (f < _icons.Count) s.DrawFrame(_icons[f], px, py);
        }
        if (Renderer.Zoom == 3 && m.Player is >= 0 and < GameState.PlayerCount)
        {
            string name = m.State.Players[m.Player].CountryName;
            var font = _theme.SmallFont;
            int y = ((font.Height + vp.TileSize * vp.OffsetY) >> 1) + MapY;
            if (name.Length > 0) font.Draw(s, name, MapWindow.W / 2 - font.Measure(name) / 2, y, _theme.Color(0xF));
        }
        s.Clip = clip;
    }

    /// <summary>Top-left pixel of tile (x, y) in the map window.</summary>
    public (int X, int Y) TilePixel(int x, int y)
    {
        var vp = Viewport;
        return (MapX + (vp.OffsetX + x - vp.Left) * vp.TileSize, MapY + (vp.OffsetY + y - vp.Top) * vp.TileSize);
    }

    /// <summary>Tile under screen pixel (px, py), or null outside the map window.</summary>
    public (int X, int Y)? TileAt(int px, int py)
    {
        var vp = Viewport;
        if (!MapWindow.Contains(px, py) || vp.TileSize == 0) return null;
        int x = (px - MapX) / vp.TileSize - vp.OffsetX + vp.Left;
        int y = (py - MapY) / vp.TileSize - vp.OffsetY + vp.Top;
        return vp.Contains(x, y) ? (x, y) : null;
    }

    /// <summary>Tile under a minimap pixel, or null.</summary>
    public (int X, int Y)? MinimapTileAt(int px, int py)
    {
        int x = (px - MinimapX) / 2, y = (py - Minimap.ScreenY) / 2;
        if (px < MinimapX || py < Minimap.ScreenY || x >= Minimap.TilesX || y >= Minimap.TilesY) return null;
        return (MinimapOrigin.X + x, MinimapOrigin.Y + y);
    }

    public bool InPanel(int px, int py) => px >= PanelLeft && py >= PanelY;

    private bool Seen(MapViewModel m, int x, int y) =>
        m.Reveal || (m.Map.VisibilityAt(x, y) & TerrainCodes.VisibleBit(m.Player)) != 0;

    /// <summary>Screen colour of the nation colour table 0x76cda/0x76cde (<see cref="GameRules.NationColour"/>).</summary>
    private byte NationColour(int owner, MapViewModel? m = null) => _theme.Color(_rules.NationColour(owner, m?.State.Header));

    /// <summary>hunk25_start: native villages on explored tiles (FUN_0002601c each).</summary>
    private void DrawVillages(Surface s, MapViewModel m, MapViewport vp)
    {
        foreach (var v in m.State.Settlements)
        {
            if (!vp.Contains(v.X, v.Y) || !Seen(m, v.X, v.Y)) continue;
            var (px, py) = TilePixel(v.X, v.Y);
            DrawVillage(s, v, px, py, SizeParam);
        }
    }

    /// <summary>FUN_0002601c: village sprite by tribe level, tribe-colour marks and the capital's star.</summary>
    public void DrawVillage(Surface s, Settlement v, int x, int y, int size)
    {
        int tribe = ((int)v.Owner - 4) & 7;
        byte colour = NationColour((int)v.Owner);
        int level = Math.Min((int)_rules.Tribes[tribe].Level, 3);
        if (size <= 25)
        {
            int ts = 16 >> Renderer.Zoom;
            s.FillRect(x, y, ts, ts, colour);
            return;
        }
        var frame = _icons[VillageFrame + level];
        if (size == 100) s.DrawFrame(frame, x, y);
        else DrawHalf(s, VillageFrame + level, x, y);
        if (size == 100)
        {
            if (level == 0)
            {
                s.SetPixel(x + 3, y + 4, colour);
                s.SetPixel(x + 12, y + 4, colour);
                s.SetPixel(x + 9, y + 6, colour);
            }
            else if (level == 1)
            {
                s.FillRect(x + 4, y + 9, 2, 1, colour);
                s.FillRect(x + 9, y + 11, 3, 1, colour);
            }
            if ((v.Flags & 4) != 0 && CapitalFrame < _icons.Count) s.DrawFrame(_icons[CapitalFrame], x, y);
        }
        else if (level == 0)
        {
            s.SetPixel(x + 2, y + 2, colour);
            s.SetPixel(x + 6, y + 2, colour);
            s.SetPixel(x + 5, y + 3, colour);
        }
        else if (level == 1)
        {
            s.SetPixel(x + 2, y + 4, colour);
            s.SetPixel(x + 5, y + 5, colour);
        }
    }

    /// <summary>FUN_000230f8: colonies on explored tiles.</summary>
    private void DrawColonies(Surface s, MapViewModel m, MapViewport vp)
    {
        foreach (var c in m.State.Colonies)
        {
            if (!vp.Contains(c.X, c.Y) || !Seen(m, c.X, c.Y)) continue;
            var (px, py) = TilePixel(c.X, c.Y);
            DrawColony(s, m, c, px, py, SizeParam);
        }
    }

    /// <summary>
    /// FUN_000265ac: colony sprite by fortification ((forts + 3) &amp; 3), nation flag, population (the last known
    /// value for foreign colonies) with a black outline; at the two smallest zooms a tile of the nation colour.
    /// </summary>
    public void DrawColony(Surface s, MapViewModel m, State.Colony c, int x, int y, int size)
    {
        int owner = (int)c.Owner;
        if (size <= 25)
        {
            int ts = 16 >> Renderer.Zoom;
            s.FillRect(x, y, ts, ts, NationColour(owner, m));
            return;
        }
        int forts = (c.HasBuilding(Building.Stockade) ? 1 : 0) + (c.HasBuilding(Building.Fort) ? 1 : 0) +
                    (c.HasBuilding(Building.Fortress) ? 1 : 0);
        int frame = (forts + 3) & 3;
        if (size == 100) s.DrawFrame(_icons[frame], x, y);
        else DrawHalf(s, frame, x, y);
        if (owner < 4)
        {
            if (size == 100) s.DrawFrame(_icons[FlagFrame + owner], x + 6, y + 4);
            else DrawHalf(s, FlagFrame + owner, x + 3, y + 2);
        }
        if (size != 100) return;
        int pop = c.Population;
        if (!m.Reveal && owner != m.Player && m.Player is >= 0 and < 4)
        {
            if (c.NationFlags[m.Player] == 0) c.NationFlags[m.Player] = 1;
            pop = c.NationValues[m.Player];
        }
        int pen = 15;
        if ((c.Flags & 4) != 0) pen = (c.Flags & 2) != 0 ? 11 : 10;
        string text = pop.ToString();
        var font = _theme.SmallFont;
        int tx = x + 7 - (font.Measure(text) - font.Measure("0")) / 2, ty = y + 7;
        byte black = _theme.Color(0);
        foreach (var (dx, dy) in (ReadOnlySpan<(int, int)>)[(-1, 0), (1, 0), (0, -1), (0, 1)])
            font.Draw(s, text, tx + dx, ty + dy, black);
        font.Draw(s, text, tx, ty, _theme.Color(pen));
    }

    /// <summary>FUN_00022f4e / FUN_00023372: the top unit of every visible stack (colony tiles only for the active unit).</summary>
    private void DrawUnits(Surface s, MapViewModel m, MapViewport vp)
    {
        var units = m.State.Units;
        var drawn = new HashSet<(int, int)>();
        int active = m.ActiveUnit >= 0 && m.ActiveUnit < units.Count && !m.ViewMode && m.ActiveUnit != m.HiddenUnit
            ? m.ActiveUnit : -1;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (i == m.HiddenUnit || u.Link18 >= 0 || !vp.Contains(u.X, u.Y) || !m.Map.InBounds(u.X, u.Y)) continue;
            if (active >= 0 && units[active].X == u.X && units[active].Y == u.Y) continue;
            if (m.HiddenUnitTiles.Contains((u.X, u.Y))) continue;
            if (!UnitVisible(m, u) || !drawn.Add((u.X, u.Y))) continue;
            if ((m.Map.FlagsAt(u.X, u.Y) & TerrainCodes.FlagSettlement) != 0 && ColonyAt(m.State, u.X, u.Y)) continue;
            var (px, py) = TilePixel(u.X, u.Y);
            DrawUnit(s, m, i, px, py, SizeParam);
        }
        if (active >= 0 && m.ActiveVisible)
        {
            var u = units[active];
            if (vp.Contains(u.X, u.Y) && !m.HiddenUnitTiles.Contains((u.X, u.Y)))
            {
                var (px, py) = TilePixel(u.X, u.Y);
                DrawUnit(s, m, active, px, py, SizeParam);
            }
        }
    }

    private static bool ColonyAt(GameState g, int x, int y) => g.Colonies.Any(c => c.X == x && c.Y == y);

    private static bool UnitVisible(MapViewModel m, Unit u)
    {
        if (m.Reveal) return true;
        int owner = u.NationByte & 0x0F;
        if (owner == m.Player) return true;
        return (m.Map.VisibilityAt(u.X, u.Y) & TerrainCodes.VisibleBit(m.Player)) != 0 &&
               (u.NationByte & (0x10 << m.Player)) != 0;
    }

    /// <summary>
    /// FUN_00025a02: one unit. At full size the nation flag box carries the order letter (FUN_00025934 picks the
    /// flag corner from the unit class; foreign ships show their cargo count, foreign privateers a black 'X' flag)
    /// and the sprite has a black outline; at half size a half-size sprite with a 2×2 nation mark at (+5, +5);
    /// smaller zooms only the 2×2 mark.
    /// </summary>
    public void DrawUnit(Surface s, MapViewModel m, int index, int x, int y, int size) =>
        DrawUnit(s, m, m.State.Units[index], x, y, size);

    /// <summary>FUN_00025a02 for a unit record (also one no longer in the unit table); <paramref name="icon"/> is a
    /// 1-based Icons.ss frame overriding the type's (the temporary combat unit, type 23), 0 = the type's.</summary>
    public void DrawUnit(Surface s, MapViewModel m, Unit u, int x, int y, int size, int icon1 = 0)
    {
        int owner = u.NationByte & 0x0F;
        int type = (int)u.Type;
        byte colour = NationColour(owner, m);
        int icon = (icon1 > 0 ? icon1 : type < _rules.Units.Count ? _rules.Units[type].Icon : 0) - 1;
        if (size == 25 || size == 12)
        {
            int o = size == 25 ? 1 : 0;
            s.FillRect(x + o, y + o, 2, 2, colour);
            return;
        }
        if (size == 50)
        {
            if (icon >= 0 && icon < _icons.Count) DrawHalf(s, icon, x, y);
            s.FillRect(x + 5, y + 5, 2, 2, colour);
            return;
        }

        bool privateer = false;
        char letter = OrderLetter(u.Orders);
        bool ship = type is >= 13 and <= 18;
        if (ship && owner != m.Player)
        {
            letter = (char)('0' + Math.Min((int)u.HoldCount, 9));
            if (u.Type == UnitType.Privateer && !m.Reveal)
            {
                privateer = true;
                letter = PrivateerLetter;
            }
        }
        bool damaged = (u.Byte04 & 0x80) != 0 && u.Type != UnitType.Artillery;
        int textPen;
        if (damaged)
        {
            int left = (type < _rules.Units.Count ? _rules.Units[type].MovesThirds : 0) - u.Byte16;
            letter = left < 10 ? (char)('0' + Math.Max(left, 0)) : '+';
            textPen = 12;
        }
        else if (u.Orders is UnitOrders.Sentry or UnitOrders.Fortified)
            textPen = owner < 4 ? _rules.NationColour(owner, m.State.Header) - 8 : 8;
        else textPen = 0;
        if (privateer) textPen = 0xF;

        var font = _theme.SmallFont;
        string text = letter.ToString();
        int bw = font.Measure(text) + 3, bh = font.Height + 3;
        var (bx, by) = FlagCorner(type, u, x, y, bw, bh);

        if (icon >= 0 && icon < _icons.Count)
        {
            var f = _icons[icon];
            byte black = _theme.Color(0);
            foreach (var (dx, dy) in (ReadOnlySpan<(int, int)>)[(-1, 0), (1, 0), (0, -1), (0, 1)])
                s.BlitSolid(f.Image, x + f.X + dx, y + f.Y + dy, black);
            s.DrawFrame(f, x, y);
        }
        s.FillRect(bx, by, bw, bh, _theme.Color(0));
        s.FillRect(bx + 1, by + 1, bw - 2, bh - 2, privateer ? _theme.Color(0) : colour);
        font.Draw(s, text, bx + 2, by + 2, _theme.Color(textPen));
    }

    /// <summary>The order letters of @ORDERS (0x8063e).</summary>
    private char OrderLetter(UnitOrders o)
    {
        int i = (int)o;
        return i < _rules.Orders.Count && _rules.Orders[i].Key != '\0' ? _rules.Orders[i].Key : '-';
    }

    /// <summary>
    /// FUN_00025934 / 0x25a50..0x25b00: unit class → flag corner. Warships and galleons (0x0F..0x12) top right;
    /// other ships and mounted units (4, 5, 7, 8, 0x15, 0x16) bottom left; wagon train, treasure and artillery
    /// (0x0A..0x0C, damaged artillery excepted) top right of the sprite; everybody else top left.
    /// </summary>
    private static (int X, int Y) FlagCorner(int type, Unit u, int x, int y, int bw, int bh)
    {
        int cat = type switch
        {
            >= 0x0F and <= 0x12 => 1,
            0x0D or 0x0E => 3,
            0x15 or 0x16 or 5 or 4 or 7 or 8 => 3,
            0x0B when (u.Byte04 & 0x80) != 0 => 0,
            0x0C or 0x0A or 0x0B => 2,
            _ => 0,
        };
        return cat switch
        {
            1 => (x + 16 - bw, y),
            2 => (x + 16 - bw, y + 2),
            3 => (x, y + 16 - bh),
            _ => (x, y),
        };
    }

    /// <summary>thunk_FUN_000169d0: a sprite drawn at half size (every other pixel).</summary>
    private void DrawHalf(Surface s, int frame, int x, int y)
    {
        if (frame < 0 || frame >= _icons.Count) return;
        var f = _icons[frame];
        s.BlitReduced(f.Image, x + f.X / 2, y + f.Y / 2, 2, Math.Max(1, f.Image.Width / 2), Math.Max(1, f.Image.Height / 2));
    }

    // ---- minimap and panel -----------------------------------------------------------------------------------

    /// <summary>FUN_000234b8: the 40×21 minimap with the view rectangle in pen 0xF.</summary>
    public void DrawMinimap(Surface s, MapViewModel m)
    {
        s.FillRect(MapWidth + Shift, 0, Surface.ScreenWidth - MapWidth, PanelY, _theme.Color(0));
        var (ox, oy) = Minimap.DrawAll(s, m.Map, Renderer.CentreX, Renderer.CentreY, m.Reveal ? -1 : m.Player, MinimapX);
        MinimapOrigin = (ox, oy);
        var vp = Viewport;
        var clip = s.Clip;
        s.Clip = new Rect(MinimapX, Minimap.ScreenY + 1, Minimap.TilesX * 2, Minimap.TilesY * 2).Intersect(clip);
        s.DrawRect(0xF1 + Shift + 2 * (vp.Left - ox) - 1, 8 + 2 * (vp.Top - oy), 2 * vp.Width + 1, 2 * vp.Height, _theme.Color(0xF));
        s.Clip = clip;
    }

    /// <summary>
    /// FUN_0002a604: the information panel. Season and year; gold and tax; for the active unit (Move Pieces mode)
    /// its picture, moves left, location, nationality and name, expert skill, tools, treasure and orders, else the
    /// cursor location; the terrain under the unit/cursor; the cargo of a carrier; "End of Turn" when waiting.
    /// </summary>
    public void DrawPanel(Surface s, MapViewModel m)
    {
        _popup.FillBackground(s, PanelLeft, PanelY, PanelWidth, PanelHeight, UiPens.WoodBackground, Shift);
        var font = _theme.SmallFont;
        int h = font.Height + 1;
        int x = PanelTextX + Shift, y = PanelY + 1;
        var g = m.State;
        var hd = g.Header;
        int text = _theme.Pens.Text;

        Line(s, $"{SeasonName(hd.Season)} {hd.Year}", x, y, text);
        y += h;
        int nation = m.Reveal ? hd.HumanNation : m.Player;
        if (nation is >= 0 and < GameState.PlayerCount)
        {
            var n = g.Nations[nation];
            Line(s, $"{_labels.ColonyTitle[1]} {n.Gold:N0}  {_labels.ColonyTitle[9]} {n.TaxRate}%", x, y, text);
        }
        y += h + h / 2;

        int cx = m.CursorX, cy = m.CursorY;
        int unit = m.ActiveUnit;
        bool showUnit = !m.ViewMode && unit >= 0 && unit < g.Units.Count &&
                        ((g.Units[unit].NationByte & 0x0F) == m.Player || m.Reveal);
        if (showUnit)
        {
            var u = g.Units[unit];
            cx = u.X;
            cy = u.Y;
            int top = y;
            DrawUnit(s, m, unit, x, y, 100);
            y += 2;
            int left = MovesLeft(g, _rules, unit);
            string moves = left % 3 == 0 ? $"{left / 3}" : left < 3 ? $"{left % 3}/3" : $"{left / 3} {left % 3}/3";
            Line(s, $"{_labels.Info[0]} {moves}", x + 18, y, text);
            y += h;
            Line(s, $"{_labels.Info[1]} ({cx},{cy})", x + 18, y, text);
            y = top + 18;
            int owner = u.NationByte & 0x0F;
            string abbrev = owner < 4 ? _rules.Nations[owner].Abbreviation : _rules.Tribes[(owner - 4) & 7].Adjective;
            Line(s, $"{abbrev} {_rules.Units[(int)u.Type].Name}", x, y, text);
            y += h;
            if (ExpertLine(u) is { } expert)
            {
                Line(s, expert, x, y, ExpertPen);
                y += h;
            }
            if (u.Type == UnitType.Pioneer && u.Tools > 0)
            {
                Line(s, $"({u.Tools} {_rules.Cargo[(int)Goods.Tools].Name})", x, y, text);
                y += h;
            }
            if (u.Type == UnitType.Treasure)
            {
                Line(s, $"({_labels.ColonyTitle[1]} {(int)u.Specialty * 100:N0})", x, y, text);
                y += h;
            }
            if (OrdersLine(g, u) is { } orders)
            {
                Line(s, orders, x, y, text);
                y += h;
            }
        }
        else
        {
            Line(s, $"{_labels.Info[1]} ({cx},{cy})", x, y, text);
            y += h;
        }

        if (m.Map.InBounds(cx, cy) && (m.Reveal || m.Map.IsExplored(cx, cy, m.Player)))
            foreach (string t in TerrainLines(m, cx, cy))
            {
                Line(s, $"({t})", x, y, text);
                y += h;
            }

        if (showUnit)
        {
            var u = g.Units[unit];
            int holds = _rules.Units[(int)u.Type].Holds;
            if (holds > 0 && u.HoldCount > 0)
            {
                y += h / 2;
                Line(s, _labels.Info[2], x, y, text);
                y += h;
                int cxp = x;
                for (int slot = 0; slot < u.HoldCount && slot < 6; slot++)
                {
                    int goods = (int)u.GetCargoType(slot);
                    int frame = (u.CargoAmounts[slot] >= 100 ? CargoFullFrame : CargoPartFrame) + goods;
                    if (frame >= _icons.Count) continue;
                    var f = _icons[frame];
                    if (cxp + f.Width > ScreenWidth) break;
                    s.DrawFrame(f, cxp, y);
                    cxp += f.Width + 1;
                }
                y += 17;
            }
        }

        EndOfTurnBounds = default;
        if (m.WaitingForEndOfTurn)
        {
            string eot = _labels.Misc[2];
            int ey = Math.Min(y + h / 2, 0xC6 - font.Height);
            int w = font.Measure(eot);
            int ex = PanelLeft + (PanelWidth - w) / 2;
            EndOfTurnBounds = new Rect(ex - 2, ey - 1, w + 4, font.Height + 2);
            if (m.EndOfTurnVisible) font.Draw(s, eot, ex, ey, _theme.Color(_theme.Pens.Highlight));
        }
    }

    /// <summary>Movement thirds left (type moves, +1 for ships with Magellan, minus unit +5 used).</summary>
    public static int MovesLeft(GameState g, GameRules rules, int unit)
    {
        var u = g.Units[unit];
        int movesThirds = (byte)rules.Units[(int)u.Type].MovesThirds;
        if (u.Owner < Nation.Inca && g.Nations[(int)u.Owner].HasFather(FoundingFather.FerdinandMagellan) &&
            u.Type is >= UnitType.Caravel and <= UnitType.ManOWar)
            movesThirds += 3;
        return Math.Max(movesThirds - u.Byte05, 0);
    }

    /// <summary>DAT_76cba: pen of the expert line (FUN_00025468).</summary>
    private int ExpertPen => _theme.Pens.Highlight;

    private string SeasonName(Season season)
    {
        int i = (int)season;
        return i < _rules.Seasons.Count ? _rules.Seasons[i] : "";
    }

    private void Line(Surface s, string text, int x, int y, int pen)
    {
        if (y + _theme.SmallFont.Height > Surface.ScreenHeight) return;
        _theme.SmallFont.Draw(s, text, x, y, _theme.Color(pen));
    }

    /// <summary>FUN_0004da56(type) ≥ 0 (a person) with an expert specialty: "(Expert Farmer)".</summary>
    private string? ExpertLine(Unit u)
    {
        if (Logic.Colonies.ColonyTables.JobOfUnitType((int)u.Type) < 0) return null;
        int job = (int)u.Specialty;
        if (job < 0 || job >= _rules.Jobs.Count || job == (int)Job.NotApplicable) return null;
        string name = _rules.Jobs[job].ExpertName;
        return string.IsNullOrEmpty(name) ? null : $"({name})";
    }

    /// <summary>The orders line; go-to shows the destination colony name or its coordinates.</summary>
    private string? OrdersLine(GameState g, Unit u)
    {
        int o = (int)u.Orders;
        if (u.Orders == UnitOrders.None || o >= _rules.Orders.Count) return null;
        string name = _rules.Orders[o].Name;
        if (u.Orders is UnitOrders.GoTo)
        {
            var c = g.Colonies.FirstOrDefault(c => c.X == u.DestX && c.Y == u.DestY);
            return $"{name}: {(c != null ? c.Name : $"({u.DestX},{u.DestY})")}";
        }
        return $"({name})";
    }

    /// <summary>The terrain lines: type, road, plowed, resource or rumour, and owner.</summary>
    private IEnumerable<string> TerrainLines(MapViewModel m, int x, int y)
    {
        var map = m.Map;
        int t = map.EffectiveType(x, y);
        if (t < _rules.Terrain.Count) yield return _rules.Terrain[t].Name;
        byte flags = map.FlagsAt(x, y);
        if ((flags & TerrainCodes.FlagRoad) != 0) yield return _labels.Misc[31];
        if ((flags & TerrainCodes.FlagPlowed) != 0) yield return _labels.Misc[83];
        if (map.HasRumour(x, y)) yield return _labels.Misc[15];
        else
        {
            var r = map.ResourceAt(x, y);
            if (r != MapResource.None && (int)r < _rules.Resources.Count) yield return _rules.Resources[(int)r].Name;
        }
        if (map.IsWater(x, y)) yield break;
        int owner = map.Owner(x, y);
        if (owner < 0) yield return _labels.Misc[17];
        else if (owner < 4) yield return $"{_rules.Nations[owner].Nationality} {_labels.Misc[18]}";
        else if (owner < 12) yield return $"{_rules.Tribes[owner - 4].Adjective} {_labels.Misc[18]}";
    }
}
