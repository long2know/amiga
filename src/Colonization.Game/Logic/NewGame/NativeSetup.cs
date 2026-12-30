using Colonization.Game.Logic.Natives;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.NewGame;

/// <summary>
/// hunk91_start (0x5bd38): the native tribes of a new game. Initialises the eight tribe records, places the
/// dwellings (random world: one capital per tribe then extra dwellings spread over a 15×18 grid of 5×5 regions;
/// America: the @TRIBE sites of Tribe.txt jittered by up to ±2 tiles), then a brave next to every dwelling and the
/// mountain count per tribe.
/// </summary>
public sealed class NativeSetup
{
    /// <summary>Region grid 0x823EC: 15 columns (x / 5) × 18 rows (y / 5), index (x / 5) * 18 + y / 5.</summary>
    public const int GridColumns = 15, GridRows = 18;

    private readonly GameState _g;
    private readonly WorldMap _map;
    private readonly GameRules _rules;
    private readonly NativeContext _ctx;
    private readonly TribeSites? _sites;
    private readonly byte[] _grid = new byte[GridColumns * GridRows];

    /// <param name="sites">The @TRIBE sites of Tribe.txt; required when <see cref="GameHeader.StartParameter"/> is set.</param>
    public NativeSetup(GameState g, WorldMap map, GameRules rules, GameRandom random, Func<long>? ticks = null,
        TribeSites? sites = null)
    {
        _g = g;
        _map = map;
        _rules = rules;
        _sites = sites;
        _ctx = NativeContext.FromRules(g, map, rules, random, ticks);
    }

    /// <summary>FUN_00026f5e progress (0x1A..0x1D).</summary>
    public Action<int>? Progress { get; init; }

    public void Run()
    {
        var reports = _g.Reports;
        _ctx.Randomize();                                              // FUN_00040402 (0x5bd6e)
        Array.Clear(_grid);
        Array.Clear(reports.Data80922);
        int count = 0;                                                 // local_12: regions used
        InitTribes();
        Progress?.Invoke(0x1A);

        bool america = _g.Header.StartParameter != 0;
        for (int t = 0; t < GameRules.TribeCount; t++)
        {
            if (!america) count += PlaceCapital(t) ? 1 : 0;
            else PlaceAmericaSites(t);
        }
        Progress?.Invoke(0x1B);

        if (!america) PlaceExtraDwellings(count);
        Progress?.Invoke(0x1C);

        PlaceBraves();
        Progress?.Invoke(0x1D);

        CountMountains();
    }

    /// <summary>0x5bd9a..0x5beae: tribe record defaults and the starting tension (0..14, +2·difficulty for humans).</summary>
    private void InitTribes()
    {
        int difficulty = (int)_g.Header.Difficulty;
        for (int t = 0; t < GameRules.TribeCount; t++)
        {
            var tribe = _g.Tribes[t];
            tribe.Bytes00[0] = 1;
            tribe.Bytes00[1] = 1;
            tribe.Bytes00[2] = (byte)_rules.Tribes[t].Level;            // @TRIBES column 4
            for (int i = 4; i <= 8; i++) tribe.Bytes00[i] = 0;
            tribe.Words0A[0] = 0;
            tribe.Words0A[1] = 0;
            for (int n = 0; n < 4; n++)
            {
                int v = _ctx.Random.Next(0, 14);
                if (_g.Players[n].Control == PlayerControl.Human) v += difficulty * 2;
                tribe.Tension[n] = (short)v;
                tribe.Bytes36[n] = 0;
            }
            for (int i = 4; i < 16; i++) tribe.Bytes36[i] = 0;
            for (int i = 2; i < 18; i++) tribe.Words0A[i] = 0;
        }
    }

    /// <summary>0x5beba..0x5bfd8: random world, the capital of tribe <paramref name="t"/> (up to 12000 tries).</summary>
    private bool PlaceCapital(int t)
    {
        int tries = 0, x, y;
        bool found = false;
        do
        {
            tries++;
            x = _ctx.Random.Next(8, _map.Width - 8);
            y = _ctx.Random.Next(12, _map.Height - 12);
            if (_map.IsWater(x, y) || (_map.Raw(x, y) & 0x20) != 0) continue;
            _ctx.NearestSettlement(x, y, -1, -1, out int d);
            if (d != 0 && d >= 0x5A - (tries >> 2) && (d > 7 || tries >= (8 - d) * 1000)
                && (t > 1 || tries >= x * 8) && (_grid[GridIndex(x / 5, y / 5)] == 0 || tries > 9999))
                found = true;
        } while (!found && tries < 12000);
        if (!found) return false;

        var tribe = _g.Tribes[t];
        tribe.Bytes00[0] = (byte)x;
        tribe.Bytes00[1] = (byte)y;
        int s = _ctx.CreateSettlement(t + 4, x, y);                     // FUN_0005609e
        if (s >= 0) _g.Settlements[s].IsCapital = true;
        _g.Reports.Data80922[t]++;
        _grid[GridIndex(x / 5, y / 5)] = 1;
        return true;
    }

    /// <summary>
    /// 0x5bfde..0x5c15a: America, every "x, y" line of the tribe's @TRIBE section moved by two Random(-1, 1) on
    /// each axis, retried up to 100 times; the required distance to the nearest dwelling drops from 4 to 2.
    /// The first dwelling placed becomes the capital.
    /// </summary>
    private void PlaceAmericaSites(int t)
    {
        if (_sites == null) throw new InvalidOperationException("The America start needs Tribe.txt sites.");
        if (t >= _sites.Sites.Count) return;
        bool first = true;
        foreach (var (sx, sy) in _sites.Sites[t])
        {
            if (sx < 1) break;
            int tries = 0, x, y;
            bool ok;
            do
            {
                tries++;
                int r1 = _ctx.Random.Next(-1, 1), r2 = _ctx.Random.Next(-1, 1);
                int r3 = _ctx.Random.Next(-1, 1), r4 = _ctx.Random.Next(-1, 1);
                x = sx + r2 + r1;
                y = sy + r4 + r3;
                ok = false;
                if (_map.InBounds(x, y) && (_map.FlagsAt(x, y) & 3) == 0 && IsDwellingTerrain(x, y))
                {
                    _ctx.NearestSettlement(x, y, -1, -1, out int d);
                    int need = tries < 0x21 ? 3 : tries < 0x42 ? 2 : 1;
                    ok = need < d;
                }
            } while (!ok && tries < 100);
            if (!ok) continue;
            int s = _ctx.CreateSettlement(t + 4, x, y);
            if (first && s >= 0)
            {
                _g.Settlements[s].IsCapital = true;
                first = false;
            }
        }
    }

    /// <summary>
    /// 0x5c172..0x5c33e: random world, extra dwellings. A random walk over the region grid from a random tribe's
    /// capital finds an unused 5×5 region; a free tile of its inner 3×3 with no unit or dwelling around it gets a
    /// dwelling of the tribe owning the nearest one.
    /// </summary>
    private void PlaceExtraDwellings(int count)
    {
        var random = _ctx.Random;
        int iterations = 0;
        Span<(int X, int Y)> candidates = stackalloc (int, int)[9];
        while (count < GridColumns * GridRows && iterations < 0x870 && _g.Header.DwellingCount < GameState.MaxSettlements)
        {
            int t;
            do t = random.Next(0, 7); while (_g.Reports.Data80922[t] == 0);
            int gx = _g.Tribes[t].Bytes00[0] / 5, gy = _g.Tribes[t].Bytes00[1] / 5;
            iterations++;
            bool found = false;
            do
            {
                int d = random.Next(0, 7);
                int nx = gx + Directions.Dx8(d), ny = gy + Directions.Dy8(d);
                if (nx < 0 || nx >= GridColumns || ny < 0 || ny >= GridRows) break;
                gx = nx;
                gy = ny;
                if (_grid[GridIndex(gx, gy)] == 0) found = true;
            } while (!found);
            if (!found) continue;

            int n = 0;
            for (int y = gy * 5 + 1; y < gy * 5 + 4; y++)
                for (int x = gx * 5 + 1; x < gx * 5 + 4; x++)
                {
                    if (!_map.InBounds(x, y) || (_map.FlagsAt(x, y) & 3) != 0 || !IsDwellingTerrain(x, y)) continue;
                    bool crowded = false;
                    for (int k = 0; k < 9 && !crowded; k++)
                        crowded = (_map.FlagsAt(x + Directions.Dx8(k), y + Directions.Dy8(k)) & 3) != 0;
                    if (!crowded) candidates[n++] = (x, y);
                }
            if (n != 0)
            {
                var (cx, cy) = candidates[random.Next(0, n - 1)];
                int near = _ctx.NearestSettlement(cx, cy, -1, -1, out _);
                // FUN_0005b730 selects the nearest dwelling's tribe; 0x82726 = tribe + 4.
                int owner = near >= 0 ? (int)_g.Settlements[near].Owner : 4;
                _ctx.CreateSettlement(owner, cx, cy);
            }
            _grid[GridIndex(gx, gy)] = 1;
            count++;
        }
    }

    /// <summary>0x5c344..0x5c40a: one brave (unit 0x13) within ±2 tiles of each dwelling, on its land area.</summary>
    private void PlaceBraves()
    {
        var random = _ctx.Random;
        for (int i = 0; i < _g.Header.DwellingCount; i++)
        {
            var s = _g.Settlements[i];
            int area = _map.Area(s.X, s.Y);
            int tries = 0, x, y;
            bool ok;
            do
            {
                x = random.Next(-2, 2) + s.X;
                y = random.Next(-2, 2) + s.Y;
                ok = _map.InBounds(x, y) && _map.Area(x, y) == area && !_map.IsWater(x, y)
                     && (_map.FlagsAt(x, y) & 3) == 0;
                tries++;
            } while (!ok && tries < 100);
            if (!ok) continue;
            int u = _ctx.CreateUnit(UnitType.Braves, (int)s.Owner, x, y); // FUN_00024036
            if (u >= 0) _g.Units[u].Home = (byte)i;
        }
    }

    /// <summary>0x5c41c..0x5c4a8: tribe word +0x0C += level for every mountain tile within 2 of each dwelling.</summary>
    private void CountMountains()
    {
        for (int i = 0; i < _g.Header.DwellingCount; i++)
        {
            var s = _g.Settlements[i];
            int t = Math.Clamp((int)s.Owner - 4, 0, 7);
            var tribe = _g.Tribes[t];
            for (int y = s.Y - 2; y <= s.Y + 2; y++)
                for (int x = s.X - 2; x <= s.X + 2; x++)
                    if (_map.InBounds(x, y) && _map.EffectiveType(x, y) == TerrainCodes.Mountains)
                        tribe.Words0A[1] = (short)(tribe.Words0A[1] + tribe.Bytes00[2]);
        }
    }

    /// <summary>Effective type below arctic whose base type (bits 0-2) is not 1 or 7.</summary>
    private bool IsDwellingTerrain(int x, int y)
    {
        int type = _map.EffectiveType(x, y);
        int b = type & 7;
        return type < TerrainCodes.Arctic && (b == 0 || (b > 1 && b < 7));
    }

    private static int GridIndex(int gx, int gy) => gx * GridRows + gy;
}
