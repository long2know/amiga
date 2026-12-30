using Colonization.Game.Logic;
using Colonization.Game.State;

namespace Colonization.Game.World;

/// <summary>"Customize New World" settings (words 0x77944..0x7794C). Each is 0..2; 1 is the default ("average").</summary>
public sealed record WorldOptions
{
    /// <summary>0x77944: land mass (small/average/large).</summary>
    public int LandMass { get; init; } = 1;
    /// <summary>0x77946: land form (0..1 = continents drawn with single-step walks, 2 = archipelago-like broad walks).</summary>
    public int LandForm { get; init; } = 1;
    /// <summary>0x77948: temperature (cool/temperate/warm). Shifts the latitude bands.</summary>
    public int Temperature { get; init; } = 1;
    /// <summary>0x7794A: climate (arid/normal/wet). Moisture and river count.</summary>
    public int Climate { get; init; } = 1;
    /// <summary>0x7794C: erosion/age (number of 800-step erosion rounds - 1).</summary>
    public int Erosion { get; init; } = 1;

    public static WorldOptions Default { get; } = new();
}

/// <summary>Result of <see cref="WorldGenerator.Generate"/>.</summary>
public sealed class GeneratedWorld
{
    public required WorldMap Map { get; init; }
    /// <summary>Entry tile per European nation 0..3 (NationState +0x32/+0x33).</summary>
    public required (int X, int Y)[] Starts { get; init; }
    /// <summary>0x80D82: land tiles per land area (from the final labelling).</summary>
    public required short[] AreaCounts { get; init; }
    /// <summary>Return value of the last labelling (bit 1 = more than 15 water areas, bit 0 = more than 15 land areas).</summary>
    public int LabelOverflow { get; init; }

    /// <summary>Writes the map, seed, area counts and entry positions into a game state.</summary>
    public void Apply(GameState g)
    {
        g.Map = Map.State;
        g.Tail.Word7706A = unchecked((short)Map.Seed);
        Array.Copy(AreaCounts, g.Tail.Words80D82, 16);
        for (int n = 0; n < Starts.Length && n < g.Nations.Length; n++)
        {
            g.Nations[n].EntryX = (byte)Starts[n].X;
            g.Nations[n].EntryY = (byte)Starts[n].Y;
        }
    }
}

/// <summary>
/// FUN_00030668 (hunk52): builds a random New World, or finishes the pre-made America map (Amer2.mp) when
/// <c>america</c> is set. Faithful to the original including its RNG call order, so the same
/// <see cref="GameRandom.Seed"/> reproduces the same world.
/// </summary>
public sealed class WorldGenerator
{
    private readonly WorldOptions _o;
    private readonly GameRandom _rng;
    private readonly WorldMap _map;
    private readonly int _w, _h;
    private readonly byte[] _t, _f, _v;
    private int _counter;
    // 0x81816..0x81819: bounding box for the land-drawing walks.
    private int _minX, _minY, _maxX, _maxY;

    private WorldGenerator(WorldMap map, WorldOptions o, GameRandom rng)
    {
        _map = map;
        _o = o;
        _rng = rng;
        _w = map.Width;
        _h = map.Height;
        _t = map.Terrain;
        _f = map.Flags;
        _v = map.Visibility;
    }

    /// <summary>Generates a random map (58×72 by default).</summary>
    public static GeneratedWorld Generate(WorldOptions options, GameRandom rng, int humanNation,
        int width = MapState.StandardWidth, int height = MapState.StandardHeight) =>
        new WorldGenerator(new WorldMap(width, height), options, rng).Run(false, humanNation);

    /// <summary>
    /// The America scenario: <paramref name="amer2"/> holds layers 0..2 as loaded by FUN_0003c4b6; the
    /// generator's shared tail then adds the border, labels areas, flags the Pacific and picks entry rows.
    /// </summary>
    public static GeneratedWorld FinishAmerica(WorldMap amer2, GameRandom rng, int humanNation) =>
        new WorldGenerator(amer2, WorldOptions.Default, rng).Run(true, humanNation);

    private int R(int lo, int hi) => _rng.Next(lo, hi);
    private int Idx(int x, int y) => y * _w + x;
    private byte T(int x, int y) { int i = Idx(x, y); return (uint)i < (uint)_t.Length ? _t[i] : (byte)0; }
    private void SetT(int x, int y, int v) { int i = Idx(x, y); if ((uint)i < (uint)_t.Length) _t[i] = (byte)v; }
    private byte F(int x, int y) { int i = Idx(x, y); return (uint)i < (uint)_f.Length ? _f[i] : (byte)0; }
    private void SetF(int x, int y, int v) { int i = Idx(x, y); if ((uint)i < (uint)_f.Length) _f[i] = (byte)v; }
    private byte V(int x, int y) { int i = Idx(x, y); return (uint)i < (uint)_v.Length ? _v[i] : (byte)0; }
    private void SetV(int x, int y, int v) { int i = Idx(x, y); if ((uint)i < (uint)_v.Length) _v[i] = (byte)v; }
    private bool Water(int x, int y) => TerrainCodes.IsWaterType(T(x, y) & 0x1F);

    private GeneratedWorld Run(bool america, int human)
    {
        _map.Seed = (ushort)R(1, 0x7FFF);
        int coin = 0;
        if (!america)
        {
            coin = BuildLandmass();
            Climate();
            Erode();
            Forest();
            Rivers();                                       // FUN_000301f6
            if (coin != 0) FillRect(0, 0, _w, 4, 0x19);
            else FillRect(0, _h - 4, _w, 4, 0x19);
            Outline(2, 0, _w - 3, _h - 1, 0x19);
            Shores();
        }
        return Finish(america, human);
    }

    // ---- Land mass (FUN_0002ffea and walks) ----

    private int BuildLandmass()
    {
        _counter = 0;
        Array.Fill(_t, (byte)0x19);
        Array.Clear(_f);
        _minX = 3; _minY = 0; _maxX = _w - 6; _maxY = _h;
        int coin = R(0, 1);
        if (coin != 0) _minY = 5; else _maxY = _h - 6;
        int target = 320 * (_o.LandMass + _o.LandForm + 1);
        do DropLand(false); while (_counter < target);

        var counts = new short[16];
        AreaLabeler.Label(_map, counts);
        int used = 0;
        for (int i = 0; i < 16; i++) if (counts[i] != 0) used++;
        int extra = 15 - used;
        if (extra > 0)
        {
            if (_o.LandForm > 0) extra -= R(0, extra);
            for (int i = 0; i < extra; i++) DropLand(true);
        }

        // Break up diagonal-only contacts (2×2 patterns 0110/1001 of non-zero heights).
        for (int y = 1; y < _h - 1; y++)
            for (int x = 1; x < _w - 1; x++)
            {
                int p = (F(x, y) != 0 ? 1 : 0) | (F(x + 1, y) != 0 ? 2 : 0) |
                        (F(x, y + 1) != 0 ? 4 : 0) | (F(x + 1, y + 1) != 0 ? 8 : 0);
                if (p != 6 && p != 9) continue;
                SetF(x + 1, y, 1);
                SetF(x, y + 1, 1);
                SetF(x + 1, y + 1, 1);
                if (x != 0) x--;
                if (y != 0) y--;
            }

        // Latitude bands → base terrain; heights 2/3+ → hills/mountains.
        for (int y = 0; y < _h; y++)
            for (int x = 0; x < _w; x++)
            {
                int hgt = F(x, y);
                int half = _h >> 1;
                bool neg = (short)(half - R(1, 16) - y + 8) < 0;
                int v = (short)(half - R(1, 16) - y + 8);
                if (neg) v = -v;
                v += 2 * (1 - _o.Temperature);
                if (v < 0) v = 0;
                int t = (v >> 2) switch { 0 => 5, 1 => 4, 2 => 1, 3 => 3, 4 or 5 => 2, _ => 0 };
                if (hgt == 0) t = 0x19;
                if (hgt >= 2) t |= 0x20;
                if (hgt >= 3) t |= 0x80;
                SetT(x, y, t);
            }
        return coin;
    }

    /// <summary>FUN_0002ffea(flag).</summary>
    private void DropLand(bool island)
    {
        Array.Clear(_v);
        int x, y;
        do
        {
            x = R(1, _w - 16) + 7;
            y = R(1, _h - 8) + 3;
        } while (island && F(x, y) != 0);

        if (island)
        {
            int r = R(1, 10);
            Blob(x, y);
            if (r >= 7) Blob(x, y);
            if (r >= 8) Blob(x, y);
        }
        else if (_o.LandForm >= 2) BroadWalk(x, y);
        else Walk(x, y);

        for (int i = 0; i < _v.Length; i++)
            if (_v[i] != 0) { _f[i]++; _counter++; }
    }

    private bool InBox(int x, int y) => x > _minX && x < _maxX && y > _minY && y < _maxY;

    /// <summary>hunk52_start: mark (x,y), its east and south neighbour in the scratch layer.</summary>
    private void Paint(int x, int y)
    {
        if (x == 0 || y == 0 || x >= _w || y >= _h) return;
        SetV(x, y, 1);
        if (x < _w - 1) SetV(x + 1, y, 1);
        if (y < _h - 1) SetV(x, y + 1, 1);
    }

    /// <summary>FUN_0002fd8a: diagonal random walk.</summary>
    private void Walk(int x, int y)
    {
        int n = R(1, 64) + 2;
        while (n-- != 0 && InBox(x, y))
        {
            Paint(x, y);
            int d = R(1, 4) * 2 - 1;
            x += Directions.Dx8(d);
            y += Directions.Dy8(d);
        }
    }

    /// <summary>FUN_0002fe18: diagonal walk that also paints random diagonal neighbours.</summary>
    private void BroadWalk(int x, int y)
    {
        int n = R(1, 48) + 2;
        while (n-- != 0 && InBox(x, y))
        {
            Paint(x, y);
            if (R(1, 4) == 1) Paint(x + 1, y + 1);
            if (R(1, 4) == 1) Paint(x - 1, y + 1);
            if (R(1, 4) == 1) Paint(x + 1, y - 1);
            if (R(1, 4) == 1) Paint(x - 1, y - 1);
            int d = R(1, 4) * 2 - 1;
            x += Directions.Dx8(d);
            y += Directions.Dy8(d);
        }
    }

    /// <summary>FUN_0002ff42: short orthogonal walk marking single tiles (islands).</summary>
    private void Blob(int x, int y)
    {
        int n = R(1, 16) + 2;
        while (n-- != 0 && InBox(x, y))
        {
            SetV(x, y, 1);
            int d = R(1, 4) * 2 - 2;
            x += Directions.Dx8(d);
            y += Directions.Dy8(d);
        }
    }

    // ---- Moisture (two sweeps per row) ----

    private void Climate()
    {
        int cl = _o.Climate;
        for (int y = 0; y < _h; y++)
        {
            int a = Math.Abs((_h >> 1) - y);
            int lim = Math.Abs((_h >> 2) - a) + 4 * cl;
            int m = R(0, lim);
            for (int x = 0; x < _w; x++)
            {
                int b = T(x, y);
                int t = b & 0x1F;
                if (b == 0x19)
                {
                    if (m < lim) m++;
                    SetT(x, y, (b & 0xE0) | t);
                    continue;
                }
                if ((b & 0x80) != 0) m -= 3;
                else if ((b & 0x20) != 0) b &= 0xFF5F;
                else if (m < 0)
                {
                    switch (t)
                    {
                        case 0: SetF(x, y, 2); break;
                        case 2: t = 0; break;
                        case 3:
                            if (R(0, Math.Abs(m)) != 0) t = 1;
                            else { t = 2; m--; }
                            break;
                        case 4: t = 3; break;
                    }
                }
                else if (m > 0 && t < 6)
                {
                    switch (t)
                    {
                        case 0: t = 2; break;
                        case 2: t = 3; break;
                        case 3: t = 4; break;
                        case 4: m -= 2; if (R(0, 3) == 0) t = 6; break;
                        case 5: m -= 2; if (R(0, 3) == 0) t = 7; break;
                    }
                }
                if (m > 0) m -= R(1, 7 - 2 * cl);
                else if (m < 0) m++;
                SetT(x, y, (b & 0xE0) | t);
            }

            m = 0;
            for (int x = _w - 1; x >= 0; x--)
            {
                int b = T(x, y);
                int t = b & 0x1F;
                if (t == 0x19)
                {
                    if (m < (a >> 1) + cl) m++;
                    SetT(x, y, (b & 0xE0) | t);
                    continue;
                }
                if ((b & 0x80) != 0) m -= 3;
                else if ((b & 0x20) != 0) b &= ~0xA0;
                else if (m > 0 && t < 6)
                {
                    switch (t)
                    {
                        case 0: t = 2; break;
                        case 1: t = 3; break;
                        case 2: t = 3; break;
                        case 3: t = 4; break;
                        case 4: m -= 2; if (R(0, 1) == 0) t = 6; break;
                        case 5: m -= 2; t = 7; break;
                    }
                }
                if (m > 0) m -= R(1, 7 - 2 * cl);
                else if (m < 0) m++;
                SetT(x, y, (b & 0xE0) | t);
            }
        }
    }

    // ---- Erosion ----

    private void Erode()
    {
        int x = 0, y = 0;
        // The original keeps these in registers that are not initialised before the first non-forest,
        // non-relief tile; a hills/mountain tile visited first therefore uses 0 here.
        int hill = 0, mtn = 0;
        int steps = 800 * (_o.Erosion + 1);
        for (int i = 0; i < steps; i++)
        {
            if ((i & 1) != 0)
            {
                int d = R(0, 8);
                x += Directions.Dx8(d);
                y += Directions.Dy8(d);
            }
            else
            {
                x = R(1, _w - 2);
                y = R(1, _h - 2);
            }
            int b = T(x, y);
            int t = b & 0x1F;
            if ((b & 0x80) != 0 && Exposed(x, y))
            {
                b &= ~0xA0;
            }
            else if ((b & 0x20) != 0)
            {
                b |= 0x80;
                SetF(x, y, 1);
            }
            else
            {
                hill = mtn = 0;
                switch (t)
                {
                    case 0:
                        hill = 1;
                        if (R(0, 1) == 0) t = 2;
                        break;
                    case 1:
                        hill = 1; mtn = 1;
                        if (R(0, 1) == 0) t = 3;
                        break;
                    case 2:
                    case 3:
                        hill = 2; mtn = 2;
                        if (t == 3 && R(0, 2) == 0) t = 2;
                        if (R(0, 1) == 0) SetF(x, y, 2);
                        break;
                    case 4:
                        hill = 3; mtn = 1;
                        if (R(0, 1) == 0) t = 6;
                        if (R(0, 1) == 0) SetF(x, y, 1);
                        break;
                    case 5:
                        hill = 3; mtn = 2;
                        if (R(0, 1) == 0) t = 7;
                        if (R(0, 1) == 0) SetF(x, y, 1);
                        break;
                    case 6:
                        hill = 5; mtn = 3;
                        if (R(0, 1) == 0) t = 4;
                        if (R(0, 1) == 0) SetF(x, y, 2);
                        break;
                    case 7:
                        hill = 5; mtn = 3;
                        if (R(0, 1) != 0) t = 5;
                        if (R(0, 1) != 0) SetF(x, y, 2);
                        break;
                }
            }
            if (hill != 0 && R(0, hill) == 0)
            {
                b |= 0x20;
                if (mtn != 0 && R(0, mtn) == 0) b |= 0x80;
            }
            SetT(x, y, (b & 0xE0) | t);
        }
    }

    /// <summary>FUN_000300f6: in bounds and no diagonal neighbour is plain ocean.</summary>
    private bool Exposed(int x, int y)
    {
        if (!_map.InBounds(x, y)) return false;
        for (int d = 1; d < 8; d += 2)
            if (T(x + Directions.Dx8(d), y + Directions.Dy8(d)) == 0x19) return false;
        return true;
    }

    // ---- Forest ----

    private void Forest()
    {
        for (int y = 0; y < _h; y++)
            for (int x = 0; x < _w; x++)
            {
                int b = T(x, y);
                if (b == 0x19) continue;
                if (F(x, y) == 1)
                    b += R(0, 8) == 0 ? 8 : 16;
                else if (TileQueries.TouchesWater(_map, x, y, out _, out _))
                {
                    if (R(0, 1) == 0) b += 8;
                    else if (R(0, 4) != 0) b += 16;
                }
                SetT(x, y, b);
            }
    }

    // ---- Rivers (FUN_000301f6) ----

    private void Rivers()
    {
        int made = 0, attempts = 0;
        do
        {
            attempts++;
            Array.Copy(_t, _v, _t.Length);
            int x, y, bk;
            do
            {
                x = R(1, _w - 2);
                y = R(1, _h - 2);
                bk = V(x, y);
            } while ((bk & 0x20) != 0 || Water(x, y));
            int sx = x, sy = y;
            int dir = R(0, 3) * 2;
            int turn = R(0, 1);
            int len = 0, hx = 0, hy = 0;
            bool hit = false;
            while (true)
            {
                SetT(x, y, bk | 0x40);
                len++;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + Directions.Dx4(d), ny = y + Directions.Dy4(d);
                    if (Water(nx, ny) || (V(nx, ny) & 0x40) != 0)
                    {
                        hit = true;
                        SetT(nx, ny, T(nx, ny) | 0x40);
                        hx = x; hy = y;
                        break;
                    }
                }
                int r = R(0, 99);
                if (r >= 60)
                {
                    int tn = turn;
                    if (r > 95) tn = tn == 0 ? 1 : 0;
                    dir = tn != 0 ? (dir + 2) % 8 : (dir + 6) % 8;
                    turn = tn == 0 ? 1 : 0;
                }
                x += Directions.Dx8(dir);
                y += Directions.Dy8(dir);
                bk = V(x, y);
                if (hit || !_map.InBounds(x, y) || (bk & 0x40) != 0 || (bk & 0x20) != 0) break;
            }
            if ((!hit && (bk & 0x40) == 0) || len < 3)
            {
                Array.Copy(_v, _t, _t.Length);
                continue;
            }
            made++;
            if (hit && R(1, 2 * _o.Climate + 12) > 6)
            {
                int k = R(1, 2 * _o.Climate + 3);
                int b = T(hx, hy);
                while (true)
                {
                    SetT(hx, hy, b | 0x80);
                    int found = -1;
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = hx + Directions.Dx4(d), ny = hy + Directions.Dy4(d);
                        b = T(nx, ny);
                        if ((b & 0x40) != 0 && (b & 0x80) == 0)
                        {
                            found = d; hx = nx; hy = ny;
                            break;
                        }
                    }
                    if (--k <= 0 || found < 0) break;
                }
            }
            for (int i = 0; i < 20; i++)
            {
                int nx = sx + Directions.Dx20(i), ny = sy + Directions.Dy20(i);
                int b = T(nx, ny);
                if ((b & 0x1F) < 0x10 && R(0, 1) != 0) SetT(nx, ny, b + 8);
            }
        } while (attempts < 0x200 && made < 2 * (4 * _o.Climate + 4 * _o.LandMass + 8));
    }

    // ---- Coasts, sea lanes and poles ----

    private void Shores()
    {
        for (int i = 0; i < 40; i++)
        {
            SetT(R(1, _w) - 1, 1, 0x18);
            SetT(R(1, _w) - 1, _h - 2, 0x18);
        }

        // Sea lane along the east coast: water reachable from the east edge (up to the map's middle).
        for (int y = 1; y < _h - 1; y++)
            for (int x = _w - 1; x >= _w >> 1; x--)
            {
                if (!Water(x, y)) break;
                SetT(x, y, (T(x, y) & 0xE0) + 0x1A);
            }

        // Break the lane 3 tiles east of each row's easternmost land (±3 rows, stepping east past land); the next
        // pass turns everything west of the break back into ocean.
        for (int y = 1; y < _h - 1; y++)
        {
            int e = -1;
            for (int x = _w - 1; e < 0 && x >= 1; x--)
                if (!Water(x, y)) e = x;
            if (e < 0) continue;
            int c = Math.Min(e + 3, _w - 2);
            for (int yy = y - 3; yy <= y + 3; yy++)
            {
                if (!_map.InBounds(c, yy)) continue;
                while (!Water(c, yy) && c < _w - 2) c++;
                if (Water(c, yy)) SetT(c, yy, (T(c, yy) & 0xE0) | 0x19);
            }
        }

        // Any water west of the first non-lane tile is high seas again.
        for (int y = 1; y < _h - 1; y++)
        {
            bool lane = true;
            for (int x = _w - 1; x >= 1; x--)
            {
                if (lane)
                {
                    if ((T(x, y) & 0x1F) != 0x1A) lane = false;
                }
                else if (Water(x, y)) SetT(x, y, (T(x, y) & 0xE0) | 0x19);
            }
        }

        for (int pole = 0; pole < 2; pole++)
            for (int x = 0; x < _w; x++)
            {
                int y1 = pole != 0 ? 1 : _h - 2;
                if (!Water(x, y1)) SetT(x, y1, 0x18);
                int y2 = pole != 0 ? 2 : _h - 3;
                if (!Water(x, y2))
                {
                    int hi = _map.EffectiveType(x, y2) & 0xE0;
                    SetT(x, y2, hi | (R(0, 1) != 0 ? 0x18 : 0));
                }
                int y3 = pole != 0 ? 3 : _h - 4;
                if (R(0, 1) != 0 && !Water(x, y3)) SetT(x, y3, _map.EffectiveType(x, y3) & 0xE0);
            }
    }

    // ---- Shared tail ----

    private GeneratedWorld Finish(bool america, int human)
    {
        Outline(0, 0, _w - 1, _h - 1, 0x1A);
        Outline(1, 0, _w - 2, _h - 1, 0x1A);
        FillRect(0, 0, _w, 1, 0x18);
        FillRect(0, _h - 1, _w, 1, 0x18);

        // Hills lose their forest; the second forest tier joins the first.
        for (int x = 0; x < _w; x++)
            for (int y = 0; y < _h; y++)
            {
                int b = T(x, y);
                int t = b & 0x1F;
                if (t >= 0x18) continue;
                if ((b & 0x20) != 0) SetT(x, y, (b & 0xE0) | (t & 7));
                else if (t >= 16) SetT(x, y, b - 8);
            }

        var counts = new short[16];
        int overflow = AreaLabeler.Label(_map, counts);
        Array.Clear(_f);
        Array.Clear(_v);

        int limit = america ? _w - 16 : _w >> 1;
        for (int y = 1; y < _h - 1; y++)
            for (int x = 1; x < limit && Water(x, y); x++)
                _f[Idx(x, y)] |= TerrainCodes.FlagPacific;

        // Fish with no land within the 20-tile radius are marked as unusable.
        for (int y = 0; y < _h; y++)
            for (int x = 0; x < _w; x++)
            {
                if (!Water(x, y) || _map.ResourceAt(x, y) == MapResource.None) continue;
                bool land = false;
                for (int i = 0; i < 20 && !land; i++)
                {
                    int nx = x + Directions.Dx20(i), ny = y + Directions.Dy20(i);
                    land = _map.InBounds(nx, ny) && !Water(nx, ny);
                }
                if (!land) _f[Idx(x, y)] |= TerrainCodes.FlagResourceGone;
            }

        if (america)
        {
            SetT(21, 1, T(21, 1) | 0xA0);
            SetT(43, 68, T(43, 68) | 0xA0);
        }

        // Entry rows: shuffle the four nations over four latitude slots.
        var slot = new int[] { -1, -1, -1, -1 };
        for (int n = 0; n < 4; n++)
        {
            int v = (human + n) % 4;
            int k;
            do k = n != 0 || america ? R(0, 3) : R(1, 2);
            while (k > 3 || slot[k] >= 0); // k == 4 (rand() == 0x7FFF) reads a non-negative stack byte: retry
            slot[k] = v;
        }
        var starts = new (int, int)[4];
        for (int k = 0; k < 4; k++)
        {
            int y = _h / 5 * (k + 1);
            int x = _w - 2;
            while (x > 2 && _map.EffectiveType(x, y) == TerrainCodes.SeaLane) x--;
            starts[slot[k]] = (x + 1, y);
        }
        return new GeneratedWorld { Map = _map, Starts = starts, AreaCounts = counts, LabelOverflow = overflow };
    }

    /// <summary>FUN_00014eae: fill a w×h rectangle.</summary>
    private void FillRect(int x0, int y0, int w, int h, int v)
    {
        for (int y = y0; y < y0 + h; y++)
            for (int x = x0; x < x0 + w; x++)
                if (x >= 0 && y >= 0 && x < _w && y < _h) SetT(x, y, v);
    }

    /// <summary>FUN_000148ec: rectangle outline (the far corner (x1,y1) is not drawn).</summary>
    private void Outline(int x0, int y0, int x1, int y1, int v)
    {
        for (int x = x0; x < x1; x++) { SetT(x, y0, v); SetT(x, y1, v); }
        for (int y = y0; y < y1; y++) { SetT(x0, y, v); SetT(x1, y, v); }
    }
}
