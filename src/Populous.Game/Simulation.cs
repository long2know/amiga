namespace Populous.Game;

public sealed class Follower
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Side { get; set; }
    public int Population { get; set; }
    public int Size { get; set; }
    public int Direction { get; set; }
    public int Weapon { get; set; } = 1;
    public int Sight { get; set; } = 1;
    public int AvoidDirection { get; set; } = -1;
    public int PreviousDirection { get; set; } = -1;
    public int BattleId { get; set; }
    public int Founded { get; set; }
    public bool Knight { get; set; }
    public bool Leader { get; set; }
}

public sealed class Effect
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Life { get; set; }
    public string Kind { get; set; } = "";
}

public partial class Simulation
{
    public byte[] Heights { get; set; } = new byte[65 * 65];
    public byte[] Objects { get; set; } = new byte[64 * 64];
    public int World { get; set; }
    public int Theme { get; set; }
    public int[] Mana { get; set; } = new int[2];
    public int[] Population { get; set; } = new int[2];
    public int Winner { get; set; } = -1;
    public int NextWorld { get; set; }
    public int Ticks { get; set; }
    public bool Armageddon { get; set; }
    public int[] MagnetX { get; set; } = new int[2];
    public int[] MagnetY { get; set; } = new int[2];
    public string[] Orders { get; set; } = ["settle", "settle"];
    public List<Follower> Units { get; set; } = [];
    public List<Follower> Towns { get; set; } = [];
    public List<Effect> Effects { get; set; } = [];
    public int Seed { get; set; }
    public int Rules { get; set; }
    public int Rating { get; set; }
    public int Reaction { get; set; }
    public int[] Powers { get; set; } = new int[2];
    public int[] QuakeLimit { get; set; } = new int[2];
    public int[] SwampLimit { get; set; } = new int[2];
    public int[] DisasterCount { get; set; } = new int[2];
    public int Score { get; set; }
    public int[] Battles { get; set; } = new int[2];
    public byte[] Farms { get; set; } = new byte[64 * 64];

    // $72f7a and $72f8a: eight travel directions; a settlement also works
    // the same eight rays at distance two (not the entire 5x5 square).
    private static readonly int[] Dx = [0, 1, 1, 1, 0, -1, -1, -1];
    private static readonly int[] Dy = [-1, -1, 0, 1, 1, 1, 0, -1];
    private static bool Inside(int x, int y) => (uint)x < 64 && (uint)y < 64;
    private static int Index(int x, int y) => y * 64 + x;
    private int Random(int limit)
    {
        Seed = (Seed * 0x24a1 + 0x24df) & 0x7fff; // $6c25e
        return Seed % limit;
    }

    public void Start(int world, byte[] levelData)
    {
        if ((uint)world >= 495) throw new ArgumentOutOfRangeException(nameof(world));
        if (levelData.Length != 990) throw new InvalidDataException("Expected 99 conquest records.");
        // $67838, $5ebba: the internal world number counts in fives.
        var level = levelData.AsSpan(world / 5 * 10, 10);
        if (level[5] > 3 || level[6] == 0 || level[7] == 0 || level[6] + level[7] > 208)
            throw new InvalidDataException("Invalid landscape or starting population.");
        World = NextWorld = world;
        Rating = level[0];
        Reaction = level[1];
        Powers = [level[3], level[2]];
        Rules = level[4];
        Theme = level[5];
        Seed = (level[8] << 8) + level[9] + ((world * 5) & 7);
        Armageddon = false;
        Winner = -1;
        Ticks = 0;
        Battles = [0, 0];
        Score = level[6 + Player] * 10;
        BattleSequence = 0;
        Mana = [399, world > 247 ? 2700 : 399];
        Orders = ["settle", "settle"];
        MagnetX = [32, 32];
        MagnetY = [32, 32];
        Units.Clear();
        Towns.Clear();
        Effects.Clear();
        Array.Clear(Heights);
        Array.Clear(Objects);
        Array.Clear(Farms);
        Array.Clear(Visits);
        for (int i = 0; i < 2; i++)
        {
            // $5f2fc / $5f32c: quotas for the computer's disaster sequence.
            QuakeLimit[i] = Random(3);
            SwampLimit[i] = Random(5) + QuakeLimit[i] + 1;
            DisasterCount[i] = 0;
        }
        Ridge(2, 4);
        Ridge(4, 2);
        Ridge(3, 3);
        Scatter();
        Spawn(0, level[6]);
        Spawn(1, level[7]);
        Seed++; // $5ebb6 advances once more after placing the two sides.
        Recount();
    }

    // $5f450: random walks terminate when a raised point reaches six.
    private void Ridge(int dx, int dy)
    {
        int x = Random(64), y = Random(64);
        for (int attempt = 0; attempt < 65 * 65 * 8; attempt++)
        {
            Sculpt(x, y, 1);
            if (Heights[y * 65 + x] == 6) return;
            x = Math.Clamp(x + Random(dx * 2 + 1) - dx, 0, 64);
            y = Math.Clamp(y + Random(dy * 2 + 1) - dy, 0, 64);
        }
    }

    // $5f4e0, $603f2. Neighbouring corners, including diagonals, must
    // never differ by more than one. Return the number changed for mana.
    private int Sculpt(int x, int y, int delta)
    {
        int pos = y * 65 + x;
        int height = Heights[pos] + delta;
        if ((uint)height > 8) return 0;
        Heights[pos] = (byte)height;
        int count = 1;
        for (int d = 0; d < 8; d++)
        {
            int nx = x + Dx[d], ny = y + Dy[d];
            if ((uint)nx <= 64 && (uint)ny <= 64 && (height - Heights[ny * 65 + nx]) * delta > 1)
                count += Sculpt(nx, ny, delta);
        }
        return count;
    }

    // $5f640. The low nibble is the raised-corner mask; shore tiles
    // use the second bank and flat land is 15, one level above its base.
    public int Tile(int x, int y)
    {
        int p = y * 65 + x;
        int a = Heights[p], b = Heights[p + 1], c = Heights[p + 66], d = Heights[p + 65];
        int h = (a + b + c + d) / 4;
        int mask = (a > h ? 1 : 0) | (b > h ? 2 : 0) | (c > h ? 4 : 0) | (d > h ? 8 : 0);
        return mask == 0 ? (h == 0 ? 0 : 15) : (h == 0 ? mask + 16 : mask);
    }

    private void Scatter()
    {
        for (int cluster = 0; cluster < 22; cluster++) // $64a18
        {
            int left = Random(59), top = Random(59);
            for (int attempt = 0; attempt < 30; attempt++)
            {
                int x = left + Random(9), y = top + Random(9);
                if (Inside(x, y) && Tile(x, y) != 0 && Objects[Index(x, y)] != 47)
                    Objects[Index(x, y)] = (byte)((cluster < 7 ? 47 : 50) + Random(3));
            }
        }
    }

    private void Spawn(int side, int count)
    {
        // $6400e / $6378c: scan from opposite edges for flats, then any land.
        for (int pass = 0; pass < 2 && count > 0; pass++)
        {
            int first = pass == 0 ? 128 : 0;
            for (int n = first; n < 4096 && count > 0; n++)
            {
                int pos = side == 0 ? n : (pass == 0 ? 4096 - n : 4095 - n);
                int x = pos % 64, y = pos / 64;
                if (Tile(x, y) == 0 || Units.Any(u => u.X == x && u.Y == y)) continue;
                if (pass == 0 && (Tile(x, y) != 15 || Objects[pos] is >= 47 and <= 49)) continue;
                Objects[pos] = 0;
                Units.Add(new Follower { X = x, Y = y, Side = side, Leader = --count == 0, Population = 45 });
            }
        }
    }
}
