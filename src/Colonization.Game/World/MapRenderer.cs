using Colonization.Formats.Graphics;
using Colonization.Game.Engine;

namespace Colonization.Game.World;

/// <summary>Visible map window computed by hunk73_start (globals 0x80fbe..0x80fdc).</summary>
/// <param name="Left">0x80fbe: first visible tile column.</param>
/// <param name="Top">0x80fc0: first visible tile row.</param>
/// <param name="Width">0x80fca: visible columns.</param>
/// <param name="Height">0x80fcc: visible rows.</param>
/// <param name="TileSize">0x80fc6/0x80fc8: pixels per tile (16 &gt;&gt; zoom).</param>
/// <param name="OffsetX">0x80fda: columns of padding when the map is narrower than the window.</param>
/// <param name="OffsetY">0x80fdc: rows of padding.</param>
public readonly record struct MapViewport(int Left, int Top, int Width, int Height, int TileSize, int OffsetX, int OffsetY)
{
    /// <summary>0x80fc2.</summary>
    public int Right => Left + Width - 1;
    /// <summary>0x80fc4.</summary>
    public int Bottom => Top + Height - 1;

    /// <summary>Pixel centre column (0x81e8e) of tile column <paramref name="x"/>.</summary>
    public int CentreX(int x) => (OffsetX + x - Left) * TileSize + TileSize / 2;

    /// <summary>Pixel bottom row (0x81e90) of tile row <paramref name="y"/>.</summary>
    public int BottomY(int y) => (OffsetY + y - Top) * TileSize + TileSize - 1;

    public bool Contains(int x, int y) => x >= Left && x <= Right && y >= Top && y <= Bottom;
}

/// <summary>
/// The main map renderer (hunk73). Base terrain comes from Terrain.ss (frame = <see cref="TerrainCodes.BaseFrame"/>,
/// blend edges 12 + 8*BaseFrame + side); everything else from Phys0.ss. Frame numbers in comments are the
/// original 1-based numbers; the sheets are indexed 0-based (n - 1).
/// </summary>
public sealed class MapRenderer
{
    /// <summary>Phys0 0-based frame bases (original numbers - 1).</summary>
    public const int MajorRiverFrame = 0, MinorRiverFrame = 16, MountainFrame = 32, HillFrame = 48, ForestFrame = 64,
        RoadAloneFrame = 80, RoadFrame = 81, ResourceFrame = 89, RumourFrame = 103, CoastQuarterFrame = 108,
        MajorMouthFrame = 140, MinorMouthFrame = 144, HiddenFrame = 148, PlowedFrame = 149, CoastSpecialFrame = 150;
    public const int TerrainEdgeFrame = 12;

    private readonly SpriteSheet _terrain;
    private readonly SpriteSheet _phys;

    public MapRenderer(GameAssets assets) : this(assets.Sheet("Terrain"), assets.Sheet("Phys0")) { }

    public MapRenderer(SpriteSheet terrain, SpriteSheet phys0)
    {
        _terrain = terrain;
        _phys = phys0;
    }

    /// <summary>0x77056: tile the view is centred on.</summary>
    public int CentreX { get; set; } = 1;
    /// <summary>0x77058.</summary>
    public int CentreY { get; set; } = 1;
    /// <summary>0x7705e: 0 = 16 px tiles … 3 = 2 px tiles.</summary>
    public int Zoom { get; set; }
    /// <summary>0x74542/0x74544: window size in 16-pixel tiles (ceil(pixels/16) of the map window, 15×12 in the main
    /// screen).</summary>
    public int WindowTilesX { get; set; } = 15;
    public int WindowTilesY { get; set; } = 12;
    /// <summary>0x77064: non-zero while drawing the 5×5 "radius" view (colony/village surroundings); tiles beyond
    /// the radius (FUN_00020e5e) are drawn hidden and resources are not shown.</summary>
    public int Radius { get; private set; }

    /// <summary>hunk73_start: computes the visible window. In radius mode the zoom is forced to 0 (as the original).</summary>
    public MapViewport ComputeViewport(WorldMap map)
    {
        int w = WindowTilesX << Zoom, h = WindowTilesY << Zoom;
        if (Radius != 0)
        {
            w = h = 5;
            Zoom = 0;
        }
        int ts = 16 >> Zoom;
        int left = CentreX - w / 2, top = CentreY - h / 2;
        if (Radius == 0)
        {
            left = Math.Min(Math.Max(left, 1), map.Width - 1 - w);
            top = Math.Min(Math.Max(top, 1), map.Height - 1 - h);
        }
        int offX = 0, offY = 0;
        if (w > map.Width - 2)
        {
            left = 1;
            offX = (w - (map.Width - 2)) >> 1;
            w = map.Width - 2;
        }
        if (h > map.Height - 2)
        {
            top = 1;
            offY = (h - (map.Height - 2)) >> 1;
            h = map.Height - 2;
        }
        return new MapViewport(left, top, w, h, ts, offX, offY);
    }

    /// <summary>
    /// FUN_0003d6fa: draws the whole visible map for <paramref name="player"/> (-1 = everything visible) into
    /// <paramref name="target"/> with the window's top-left pixel at (<paramref name="originX"/>, <paramref name="originY"/>).
    /// </summary>
    public MapViewport Draw(Surface target, WorldMap map, int player, int originX = 0, int originY = 0)
    {
        var vp = ComputeViewport(map);
        if (vp.OffsetX != 0 || vp.OffsetY != 0)
            target.FillRect(originX, originY, (WindowTilesX << Zoom) * vp.TileSize, (WindowTilesY << Zoom) * vp.TileSize, 0);
        DrawTiles(target, map, vp.Left, vp.Top, vp.Width, vp.Height, player, originX, originY);
        return vp;
    }

    /// <summary>FUN_0003d796: draws the 5×5 view around (<see cref="CentreX"/>, <see cref="CentreY"/>) limited to
    /// <paramref name="radius"/> (1..4).</summary>
    public MapViewport DrawRadius(Surface target, WorldMap map, int player, int radius, int originX = 0, int originY = 0)
    {
        Radius = radius;
        try { return Draw(target, map, player, originX, originY); }
        finally { Radius = 0; }
    }

    /// <summary>FUN_0003d4a2: redraws the tiles of the rectangle (x0, y0, w, h) clipped to the visible window.</summary>
    public void DrawTiles(Surface target, WorldMap map, int x0, int y0, int w, int h, int player, int originX = 0, int originY = 0)
    {
        byte visMask = player >= 0 ? TerrainCodes.VisibleBit(player) : (byte)0;
        var vp = ComputeViewport(map);
        if (x0 > vp.Right || y0 > vp.Bottom) return;
        int x1 = Math.Min(x0 + w - 1, vp.Right), y1 = Math.Min(y0 + h - 1, vp.Bottom);
        x0 = Math.Max(x0, vp.Left);
        y0 = Math.Max(y0, vp.Top);
        var saved = target.Clip;
        int pw = (WindowTilesX << Zoom) * vp.TileSize, ph = (WindowTilesY << Zoom) * vp.TileSize;
        if (Radius != 0) pw = ph = 5 * vp.TileSize;
        target.Clip = saved.Intersect(new Rect(originX, originY, pw, ph));
        try
        {
            var ctx = new TileContext(this, target, map, vp, visMask);
            for (int y = y0; y <= y1; y++)
            {
                bool rowIn = y > 0 && y < map.Height - 1;
                for (int x = x0; x <= x1; x++)
                {
                    bool colIn = x > 0 && x < map.Width - 1;
                    bool hidden = !(colIn && rowIn);
                    if (Radius != 0 && !WithinRadius(Math.Abs(x - CentreX), Math.Abs(y - CentreY), Radius)) hidden = true;
                    ctx.DrawTile(x, y, originX + vp.CentreX(x), originY + vp.BottomY(y), hidden);
                }
            }
        }
        finally { target.Clip = saved; }
    }

    /// <summary>FUN_00020e5e: radius 1 = orthogonal neighbours, 2 = 3×3, 3 = 3×3 plus the 2-step crosses,
    /// 4 = 5×5 without the corners.</summary>
    public static bool WithinRadius(int dx, int dy, int radius)
    {
        int sum = dx + dy;
        bool r = sum <= 1;
        if (radius == 1) return r;
        r |= dx < 2 && dy < 2;
        if (radius == 2) return r;
        r |= sum <= 2;
        if (radius == 3) return r;
        return r | dx < 2 || dy < 2;
    }

    private static bool IsWater(int t) => t is TerrainCodes.Ocean or TerrainCodes.SeaLane;

    /// <summary>The "reduced" code used by the renderer: forest rows collapse to their base terrain.</summary>
    private static int Reduce(int t) => t < 0x18 ? t & 7 : t;

    /// <summary>Per-tile drawing state (globals 0x81e88..0x81e9f).</summary>
    private sealed class TileContext(MapRenderer r, Surface s, WorldMap map, MapViewport vp, byte visMask)
    {
        private int _x, _y, _cx, _by;
        private byte _flags, _vis, _raw;
        private int _shown;                // 0x81e97
        private int _landMask;             // 0x81e9b
        private readonly int[] _corner = new int[4]; // 0x81e9c
        private readonly int _zoom = r.Zoom;

        private int RawAt(int x, int y) => map.Raw(x, y);

        /// <summary>FUN_0003cd3c: Phys0 sprite (1-based <paramref name="n"/>) at the tile anchor plus a quarter offset.</summary>
        private void Phys(int n, int qx = 0, int qy = 0) => Draw(r._phys, n - 1, qx, qy);

        /// <summary>FUN_0003cd82 / FUN_000152d8: base terrain sprite for code <paramref name="code"/>.</summary>
        private void Base(int code) => Draw(r._terrain, TerrainCodes.BaseFrame(code), 0, 0);

        private void Draw(SpriteSheet sheet, int frame, int qx, int qy)
        {
            if ((uint)frame >= (uint)sheet.Frames.Count) return;
            var f = sheet.Frames[frame];
            if (_zoom == 0)
            {
                s.DrawFrame(f, _cx - 8 + qx, _by - 15 + qy);
                return;
            }
            // Zoomed views: the Amiga build's zoomed blit (hunk51_start) is an empty stub, so sprites are scaled
            // down by nearest-neighbour sampling into the smaller tile instead.
            int ts = vp.TileSize;
            int ox = _cx - ts / 2 + ((f.X + qx) >> _zoom), oy = _by - ts + 1 + ((f.Y + qy) >> _zoom);
            s.BlitReduced(f.Image, ox, oy, 1 << _zoom, f.Width >> _zoom, f.Height >> _zoom);
        }

        /// <summary>FUN_0003d08c.</summary>
        public void DrawTile(int x, int y, int cx, int by, bool forceHidden)
        {
            _x = x; _y = y; _cx = cx; _by = by;
            _flags = map.FlagsAt(x, y);
            _raw = (byte)RawAt(x, y);
            _vis = map.VisibilityAt(x, y);
            int shownSource = _raw;                       // 0x81e96
            _shown = map.DisplayType(_raw);
            bool hidden = forceHidden || (visMask != 0 && (_vis & visMask) == 0);
            int rivers = _raw & 0xC0;
            if (hidden)
            {
                Phys(0x95);
                if (_zoom != 0) return;
                Edges(true, IsWater(_shown), false);
                return;
            }
            bool coastal = false;
            int code = TerrainCodes.Ocean;
            int count = 0;
            if (IsWater(_shown))
            {
                code = _shown;
                count = NeighbourScan(ref shownSource);
                coastal = true;
            }
            if (coastal && count == 0)
            {
                Base(code);
                if (_zoom != 0) return;
                var res = map.ResourceAt(x, y);
                if (res != MapResource.None && r.Radius == 0) Phys(0x5a + (int)res);
                Edges(false, true, true);
                return;
            }
            int reduced = Reduce(_shown);
            bool forested = _shown >= 8 && _shown < 0x18;
            Base(reduced == TerrainCodes.Desert && forested ? 0x11 : reduced);
            if (_zoom == 0) Edges(false, coastal, false);
            if (reduced != TerrainCodes.Desert && forested) Phys(0x41 + ForestMask(3));
            if ((_flags & TerrainCodes.FlagPlowed) != 0) Phys(0x96);
            if ((shownSource & TerrainCodes.Hills) != 0 && !coastal)
            {
                int m = ReliefMask(shownSource & TerrainCodes.Relief, 2);
                Phys(((shownSource & TerrainCodes.Major) != 0 ? 0x21 : 0x31) + m);
            }
            if ((shownSource & TerrainCodes.River) != 0 && !coastal)
            {
                int b = (shownSource & TerrainCodes.Major) != 0 ? 1 : 0x11;
                int m = RawMask(TerrainCodes.River, 3);
                Phys(b + (m == 0 ? 15 : m));
            }
            if (_zoom == 0 && map.DisplayMode == 0)
            {
                var res = map.ResourceAt(x, y);
                if (res != MapResource.None && r.Radius == 0) Phys(0x5a + (int)res);
                if (map.HasRumour(x, y)) Phys(0x68);
            }
            if ((_flags & TerrainCodes.RoadMask) != 0 && !coastal && map.DisplayMode == 0)
            {
                int m = RoadMask(TerrainCodes.RoadMask, 1);
                if (m == 0) Phys(0x51);
                else
                    for (int d = 0; d < 8; d++)
                        if ((m & (1 << d)) != 0) Phys(0x52 + d);
            }
            if (!coastal) return;
            DrawCoast(rivers);
        }

        private void DrawCoast(int rivers)
        {
            int k = -1;
            int d5 = _landMask & 0xDD, d4 = _landMask & 0x77;
            if (d5 == 0xC1) k = 0;
            if (d4 == 0x07) k = 1;
            if (d4 == 0x70) k = 2;
            if (d5 == 0x1C) k = 3;
            if (k < 0)
            {
                for (int q = 0; q < 4; q++)
                    Phys(0x6d + q + 4 * _corner[q], (((q + 1) & 3) >> 1) * 8, (q >> 1) * 8);
            }
            else Phys(0x97 + k);
            if (rivers != 0)
            {
                int b = (rivers & 0x80) != 0 ? 0x8d : 0x91;
                for (int i = 0; i < 4; i++)
                {
                    int n = RawAt(_x + Directions.Dx4(i), _y + Directions.Dy4(i));
                    if ((n & TerrainCodes.River) == 0) continue;
                    if (IsWater(map.DisplayType(n))) continue;
                    Phys(b + i);
                }
            }
            if (_zoom != 0 || r.Radius != 0) return;
            var res = map.ResourceAt(_x, _y);
            if (res != MapResource.None) Phys(0x5a + (int)res);
        }

        /// <summary>FUN_0003ca6c (zoom 0 only): land neighbours of a water tile; the last orthogonal land neighbour
        /// becomes the tile's base terrain.</summary>
        private int NeighbourScan(ref int shownSource)
        {
            int count = 0;
            _landMask = 0;
            Array.Clear(_corner);
            if (_zoom == 0)
            {
                for (int d = 0; d < 8; d++)
                {
                    int t = Reduce(RawAt(_x + Directions.Dx8(d), _y + Directions.Dy8(d)) & 0x1F);
                    if (IsWater(map.DisplayType(t))) continue;
                    _landMask |= 1 << d;
                    count++;
                    if ((d & 1) != 0)
                        _corner[((d + 1) & 7) >> 1] |= 2;
                    else
                    {
                        shownSource = t;
                        _corner[d >> 1] |= 4;
                        _corner[((d >> 1) + 1) & 3] |= 1;
                    }
                }
            }
            _shown = map.DisplayType(shownSource);
            return count;
        }

        /// <summary>N=8, S=4, W=2, E=1 mask of orthogonal neighbours satisfying <paramref name="test"/> (zoom &lt;= minZoom).</summary>
        private int Mask4(int maxZoom, Func<int, bool> test)
        {
            if (_zoom > maxZoom) return 0;
            int m = 0;
            if (test(RawAt(_x, _y - 1))) m |= 8;
            if (test(RawAt(_x, _y + 1))) m |= 4;
            if (test(RawAt(_x - 1, _y))) m |= 2;
            if (test(RawAt(_x + 1, _y))) m |= 1;
            return m;
        }

        /// <summary>FUN_0003cb72.</summary>
        private int RawMask(int bits, int maxZoom) => Mask4(maxZoom, n => (n & bits) != 0);

        /// <summary>FUN_0003cbce.</summary>
        private int ReliefMask(int value, int maxZoom) => Mask4(maxZoom, n => (n & TerrainCodes.Relief) == value);

        /// <summary>FUN_0003cc6c / FUN_0003cc3a: forested (non-scrub) neighbours.</summary>
        private int ForestMask(int maxZoom) => Mask4(maxZoom, n =>
        {
            int t = n & 0x1F;
            return t < 0x18 && (t & 7) != TerrainCodes.Desert && t > 7;
        });

        /// <summary>FUN_0003ccd2: 8-direction mask (bit d = dx8/dy8 direction d) of the flags layer.</summary>
        private int RoadMask(int bits, int maxZoom)
        {
            if (_zoom > maxZoom) return 0;
            int m = 0;
            for (int d = 0; d < 8; d++)
                if ((map.FlagsAt(_x + Directions.Dx8(d), _y + Directions.Dy8(d)) & bits) != 0) m |= 1 << d;
            return m;
        }

        /// <summary>
        /// FUN_0003cdea: blends the four orthogonal neighbours' terrain over this tile with Terrain.ss frames
        /// 12 + 8*BaseFrame(neighbour) + side (side 0..3 = N, E, S, W).
        /// </summary>
        private void Edges(bool selfHidden, bool keepWater, bool waterEdges)
        {
            for (int i = 0; i < 4; i++)
            {
                int nx = _x + Directions.Dx4(i), ny = _y + Directions.Dy4(i);
                bool outside = !map.InBounds(nx, ny);
                if (r.Radius != 0)
                    outside |= !WithinRadius(Math.Abs(nx - r.CentreX), Math.Abs(ny - r.CentreY), r.Radius);
                int t = map.DisplayType(Reduce(RawAt(nx, ny) & 0x1F));
                bool hidden = (visMask != 0 && (map.VisibilityAt(nx, ny) & visMask) == 0) || outside;
                if (selfHidden && hidden) continue;
                if (IsWater(t) && !keepWater)
                {
                    for (int d = 7; IsWater(t) && d >= 0; d--)
                    {
                        int mx = nx + Directions.Dx8(d), my = ny + Directions.Dy8(d);
                        if ((d & 1) != 0 || mx < 0 || my < 0 || mx >= map.Width || my >= map.Height) continue;
                        t = map.DisplayType(Reduce(RawAt(mx, my) & 0x1F));
                    }
                    if (IsWater(t)) continue;
                }
                if (IsWater(t) && !waterEdges && !selfHidden && !hidden) continue;
                int own = map.DisplayType(Reduce(_shown & 0x1F));
                if (own == t && !selfHidden && !hidden) continue;
                Draw(r._terrain, TerrainEdgeFrame + 8 * TerrainCodes.BaseFrame(t) + i, 0, 0);
            }
        }
    }
}
