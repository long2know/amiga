namespace Populous.Game;

public partial class Simulation
{
    // $6a3ba reads the first 34 big-endian words of LAND0..LAND3.
    private static readonly int[] TravelCost = [1, 8, 8, 4];
    private static readonly int[][] Growth =
    [
        [0, 1, 1, 2, 2, 3, 3, 3, 4, 4, 5],
        [0, 1, 1, 2, 2, 3, 3, 3, 4, 4, 10],
        [0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 9],
        [0, 4, 4, 4, 4, 4, 4, 4, 4, 4, 10]
    ];
    private static readonly int[][] Income =
    [
        [0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 20],
        [0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 6],
        [0, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3],
        [0, 1, 1, 1, 1, 1, 1, 1, 1, 2, 30]
    ];
    private static readonly int[][] Weapons =
    [
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 20],
        [0, 2, 2, 2, 2, 2, 2, 2, 20, 20, 20],
        [0, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3],
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 20]
    ];

    public int[] Visits { get; set; } = new int[4096];
    public bool ComputerEnabled { get; set; } = true;
    [System.Text.Json.Serialization.JsonPropertyOrder(-1)]
    public int ComputerSide
    {
        get;
        set
        {
            int previous = Player;
            field = value;
            // The board selects a side immediately after Start. Opening
            // points are ten per party, not ten per head ($64052).
            if (Ticks == 0 && Winner < 0 && previous != Player)
                Score += (Population[Player] - Population[previous]) / 45 * 10;
        }
    } = 1;
    public int BattleSequence { get; set; }
    private int Player => ComputerEnabled && ComputerSide == 0 ? 1 : 0;
    private bool Automated(int side) => ComputerEnabled && (ComputerSide == side || ComputerSide == 2);

    public void Tick()
    {
        if (Winner != -1) return;
        Ticks++;
        Effects.RemoveAll(e => --e.Life <= 0);
        if (Ticks % Math.Max(1, Reaction) == 0)
            for (int side = 0; side < 2; side++)
                if (!Armageddon && Automated(side)) Computer(side);
        ResolveBattles();
        bool step = Ticks % 8 == 0;
        foreach (var town in Towns.ToArray())
        {
            if (town.Population <= 0 || town.BattleId != 0) continue;
            int capacity = Capacity(town.X, town.Y, town.Side);
            if (capacity == 0 || Armageddon)
            {
                Mobilize(town);
                continue;
            }
            town.Size = Math.Min(10, capacity * 10 / 305);
            if (step) Grow(town, capacity);
        }
        foreach (var unit in Units.ToArray())
        {
            if (unit.Population <= 0 || unit.BattleId != 0) continue;
            int pos = Index(unit.X, unit.Y);
            if (Objects[pos] == 53)
            {
                unit.Population = 0;
                if ((Rules & 2) == 0) Objects[pos] = 0;
                Flash(unit.X, unit.Y, "swamp");
                continue;
            }
            if (!Armageddon && Tile(unit.X, unit.Y) == 0)
            {
                unit.Population -= (Rules & 1) != 0 ? unit.Population : 2 * TravelCost[Theme];
                continue;
            }
            if (step) Walk(unit);
        }
        if (!Armageddon)
            foreach (var u in Units.Concat(Towns))
                if (u.Leader && u.Population <= 0)
                {
                    MagnetX[u.Side] = u.X;
                    MagnetY[u.Side] = u.Y;
                }
        Units.RemoveAll(u => u.Population <= 0);
        Towns.RemoveAll(t => t.Population <= 0);
        if (step) RefreshFarms();
        for (int side = 0; side < 2; side++)
            Mana[side] = Math.Min(160000, Mana[side] + (Ticks & 1));
        Recount();
    }

    private void Recount()
    {
        Array.Clear(Population);
        foreach (var u in Units) Population[u.Side] += u.Population;
        foreach (var t in Towns) Population[t.Side] += t.Population;
        if (Population[0] > 0 && Population[1] > 0) return;
        Surrender(Population[0] > 0 ? 1 : 0);
    }

    public void Surrender(int side)
    {
        if ((uint)side >= 2 || Winner != -1) return;
        Winner = 1 - side;
        // End-of-world bonuses ($68ee6), then $691f8 rounds up to the
        // next internal multiple of five and wraps after world 2470.
        int player = Player;
        if (Battles[player] > Battles[1 - player]) Score += 5000;
        for (int bit = 1; bit <= 32; bit <<= 1)
        {
            if ((Powers[player] & bit) == 0) Score += 1000;
            if ((Powers[1 - player] & bit) != 0) Score += 1000;
        }
        if (ComputerEnabled) Score += (10 - Rating) * 15;
        if (Winner == player) Score *= 10;
        Score = Score > 0x87a23 ? 0x7dc12 : Math.Max(500, Score);
        if (Winner == player) NextWorld = World == 494 ? 0 : Math.Min(494, World + 1 + Score / 25000);
    }

    private static int Distance(Follower u, int x, int y) => Math.Max(Math.Abs(x - u.X), Math.Abs(y - u.Y));
    private bool Rock(int pos) => Objects[pos] == 47;
    private bool BareFlat(int x, int y)
    {
        int pos = Index(x, y);
        return Tile(x, y) == 15 && Objects[pos] is not (>= 47 and <= 49 or 53 or 66);
    }

    private int Capacity(int x, int y, int side)
    {
        // $6dcce counts the center and sixteen surrounding plots.
        int center = Index(x, y);
        if (!BareFlat(x, y)) return 0;
        if (Farms[center] != 0 && Farms[center] != 31 + side) return 0;
        foreach (var t in Towns)
        {
            int dx = Math.Abs(x - t.X), dy = Math.Abs(y - t.Y);
            if (t.Population <= 0 || dx + dy == 0) continue;
            if (Math.Max(dx, dy) <= 2 && (dx == 0 || dy == 0 || dx == dy)) return 0;
            if (t.Size == 10 && Math.Max(dx, dy) <= 3) return 0;
        }
        int value = 65;
        for (int r = 1; r <= 2; r++)
        for (int d = 0; d < 8; d++)
        {
            int px = x + Dx[d] * r, py = y + Dy[d] * r;
            if (!Inside(px, py)) continue;
            int i = Index(px, py);
            if (Objects[i] == 47) value -= 15;
            else if (BareFlat(px, py) &&
                     (Farms[i] == 0 || Farms[i] == side + 31)) value += 15;
        }
        return value < 35 ? 0 : value == 305 ? 3050 : value;
    }

    private void RefreshFarms()
    {
        Array.Clear(Farms);
        foreach (var town in Towns) Farm(town);
    }

    private void Farm(Follower town)
    {
        int side = town.Side;
        // $62a64: ordinary settlements farm 17 plots; castles add the
        // remaining eight plots of the outer ring.
        for (int y = town.Y - 2; y <= town.Y + 2; y++)
        for (int x = town.X - 2; x <= town.X + 2; x++)
        {
            if (!Inside(x, y) || !BareFlat(x, y)) continue;
            if (town.Size < 10 && Math.Abs(x - town.X) + Math.Abs(y - town.Y) == 3) continue;
            int pos = Index(x, y);
            if (Farms[pos] != 0) continue;
            Farms[pos] = (byte)(31 + side);
            Objects[pos] = 0;
        }
    }

    private void Grow(Follower town, int capacity)
    {
        // $61296..$6152c: every eighth turn, table-driven growth, arms
        // and mana; on overflow retain half the local carrying capacity.
        int side = town.Side;
        Mana[side] += Income[Theme][town.Size];
        town.Weapon = Weapons[Theme][town.Size];
        if (town.Population <= capacity || Units.Count + Towns.Count >= 208)
        {
            town.Population += Growth[Theme][town.Size];
            return;
        }
        var child = new Follower
        {
            X = town.X, Y = town.Y, Side = side, Weapon = town.Weapon, Leader = town.Leader,
            Population = town.Population - capacity / 2, Sight = town.Sight
        };
        town.Sight = Math.Min(4, town.Sight + 1);
        town.Population = capacity / 2 + Growth[Theme][town.Size];
        town.Leader = false;
        Units.Add(child);
    }

    private void Mobilize(Follower town)
    {
        if (!Towns.Remove(town)) return;
        town.Size = 0;
        Units.Add(town);
    }

    private void Walk(Follower u)
    {
        int side = u.Side;
        int x = u.X, y = u.Y;
        int dir = u.Knight || Armageddon || Orders[side] == "gather" ? Directed(u) : Explore(u);
        if (dir == Settle)
        {
            Units.Remove(u);
            u.Size = Math.Min(10, Capacity(x, y, side) * 10 / 305);
            u.Founded = Ticks;
            Towns.Add(u);
            Farm(u);
            return;
        }
        if (dir < 0) return;
        int destX = x + Dx[dir], destY = y + Dy[dir];
        Follower? other = At(destX, destY);
        if (other != null && other.BattleId != 0 && other.Side != side)
        {
            int ally = -other.BattleId;
            other = Units.Concat(Towns).FirstOrDefault(t => t.BattleId == ally);
        }
        if (other != null)
        {
            if (other.Side != side)
            {
                u.BattleId = ++BattleSequence;
                other.BattleId = -u.BattleId;
                u.X = destX;
                u.Y = destY;
                Flash(destX, destY, "battle");
                return;
            }
            other.Population = Math.Min(32000, u.Population + other.Population);
            other.Leader |= u.Leader;
            u.Leader = false;
            other.Knight |= u.Knight;
            other.Weapon = Math.Max(other.Weapon, u.Weapon);
            if (other.Knight) Mobilize(other);
            u.Population = 0;
            return;
        }
        Visits[Index(x, y)]++;
        u.PreviousDirection = u.Direction = dir;
        u.X = destX;
        u.Y = destY;
        if (!Armageddon) u.Population -= TravelCost[Theme];
    }

    private void ResolveBattles()
    {
        // $632e2 links opponents. Only the attacking record (flag 8)
        // runs $62cb2, once per tick rather than once per walking cycle.
        foreach (var attacker in Units.Where(u => u.BattleId > 0).ToArray())
        {
            var defender = Units.Concat(Towns).FirstOrDefault(u => u.BattleId == -attacker.BattleId);
            if (defender == null)
            {
                attacker.BattleId = 0;
                continue;
            }
            Battle(attacker, defender);
            if (attacker.Population > 0 && defender.Population > 0) continue;
            attacker.BattleId = defender.BattleId = 0;
            if (attacker.Population <= 0 || attacker.Knight || Armageddon || !Towns.Remove(defender)) continue;
            if (defender.Leader)
            {
                MagnetX[defender.Side] = defender.X;
                MagnetY[defender.Side] = defender.Y;
            }
            Units.Remove(attacker);
            attacker.Founded = Ticks;
            attacker.Size = defender.Size;
            Towns.Add(attacker);
            RefreshFarms();
        }
    }

    private void Battle(Follower attacker, Follower defender)
    {
        // $62cb2: both casualties scale with the smaller population roll.
        int roll = Math.Min((Random(3) + 1) * defender.Population, (Random(3) + 1) * attacker.Population);
        attacker.Population -= 10 + defender.Weapon * (roll / 100);
        defender.Population -= 10 + attacker.Weapon * (roll / 100);
        if (Ticks % 8 == 0) Flash(defender.X, defender.Y, "battle");
        if ((attacker.Population > 0) == (defender.Population > 0)) return;
        Follower loser = attacker.Population > 0 ? defender : attacker;
        int reward = loser.Size switch
        {
            0 => loser.Leader ? 3000 : loser.Knight ? 1000 : 100,
            10 => 2000,
            _ => loser.Size * 100
        };
        Battles[1 - loser.Side]++;
        Mana[1 - loser.Side] += reward;
        Mana[loser.Side] = Math.Max(-250, Mana[loser.Side] - reward);
        if (attacker.Knight && loser.Size > 0)
        {
            // $62e62: knights burn the settlement instead of taking it over.
            int radius = loser.Size == 10 ? 2 : 1;
            for (int y = loser.Y - radius; y <= loser.Y + radius; y++)
            for (int x = loser.X - radius; x <= loser.X + radius; x++)
            {
                if (!Inside(x, y)) continue;
                int pos = Index(x, y);
                if (Farms[pos] != loser.Side + 31) continue;
                Farms[pos] = 0;
                Objects[pos] = 66;
            }
            Flash(loser.X, loser.Y, "fire");
        }
    }

    private static readonly int[] WorkColumns = [-4, -3, 4, 3, -2, 2, -1, 1, 0];

    private void Computer(int side)
    {
        int opponent = 1 - side, mana = Mana[side];
        var leader = Leader(side);
        var enemy = Leader(opponent);
        var target = Towns.Where(t => t.Side == opponent).MaxBy(t => t.Size);
        var homes = Towns.Where(t => t.Side == side && t.BattleId == 0).ToArray();

        // $6578c: return to free movement periodically or with too few
        // towns. A developed side rallies at home before seeking the enemy.
        if (homes.Length < Rating * 2 + 15 || Ticks % 90 < Rating + 10)
        {
            if (Orders[side] == "gather")
            {
                Orders[side] = Random(3) switch { 0 => "settle", 1 => "join", _ => "fight" };
                return;
            }
        }
        else if (leader == null) Orders[side] = "gather";
        else
        {
            var destination = leader.Population < 6000 ? homes.MinBy(t => t.Founded) :
                enemy != null && leader.Population > enemy.Population + 500 ? enemy : target;
            if (destination != null && CanCast(side, "magnet") &&
                (MagnetX[side] != destination.X || MagnetY[side] != destination.Y))
            {
                Cast(side, destination.X, destination.Y, "magnet");
                return;
            }
            Orders[side] = "gather";
        }

        // $653da spell priorities and mana reserves.
        if (CanCast(side, "armageddon") && mana >= 81000 && Population[side] > Population[opponent])
            Cast(side, 32, 32, "armageddon");
        else if (CanCast(side, "flood") && mana >= 42000)
            Cast(side, 32, 32, "flood");
        else if (CanCast(side, "knight") && mana > 8000 && leader?.Population > 3000)
            Cast(side, leader.X, leader.Y, "knight");
        else if (target != null && CanCast(side, "volcano") && mana > 10500)
        {
            Cast(side, target.X, target.Y, "volcano");
            DisasterCount[side] = 0;
        }
        else if (target != null && enemy != null && CanCast(side, "swamp") && mana > 5500 &&
                 (leader?.Population ?? 0) < enemy.Population &&
                 (DisasterCount[side] >= QuakeLimit[side] || (Powers[side] & 1) == 0) &&
                 (DisasterCount[side] <= SwampLimit[side] || (Powers[side] & 8) == 0))
        {
            Cast(side, enemy.X, enemy.Y, "swamp");
            DisasterCount[side]++;
        }
        else if (target != null && CanCast(side, "quake") && mana > 3000 &&
                 (DisasterCount[side] < QuakeLimit[side] || (Powers[side] & 10) == 0))
        {
            Cast(side, target.X, target.Y, "quake");
            DisasterCount[side]++;
        }
        else if (CanCast(side, "raise"))
        {
            var focus = homes.Length != 0 ? homes[Random(homes.Length)] : Units.Find(u => u.Side == side);
            if (focus != null) Improve(side, focus);
        }
    }

    private void Improve(int side, Follower focus)
    {
        // $6504a traverses the signed coordinate table at $74262.
        int h = Math.Max(1, (int)Heights[focus.Y * 65 + focus.X]);
        foreach (int column in WorkColumns)
        for (int y = Math.Max(0, focus.Y - 4); y <= Math.Min(64, focus.Y + 4); y++)
        {
            int x = focus.X + column;
            if ((uint)x > 64) continue;
            if ((Rules & 16) != 0 && Distance(focus, x, y) > 3) continue;
            int delta = h - Heights[y * 65 + x];
            int obj = Inside(x, y) ? Objects[Index(x, y)] : 0;
            if ((Rules & 8) == 0 && (obj is 47 or 53 or 66 || delta < 0))
            {
                if (obj == 47) Objects[Index(x, y)] = 48;
                Cast(side, x, y, "lower");
                return;
            }
            if (delta <= 0) continue;
            Cast(side, x, y, "raise");
            return;
        }
    }
}
