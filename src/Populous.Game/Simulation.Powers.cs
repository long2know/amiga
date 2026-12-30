namespace Populous.Game;

public partial class Simulation
{
    // Thresholds at A4-$7bb2. Land actions charge for the actual number
    // of vertices moved after meeting the threshold ($63928/$63a26).
    public int Cost(string action) => action switch
    {
        "raise" or "lower" or "level" => 10,
        "magnet" => 200,
        "quake" => 2500,
        "swamp" => 5000,
        "knight" => 7500,
        "volcano" => 10000,
        "flood" => 40000,
        "armageddon" => 80000,
        _ => 0
    };

    public bool Available(string action) => CanCast(0, action);

    private Follower? Leader(int side) => Units.Find(u => u.Leader && u.Side == side)
        ?? Towns.Find(u => u.Leader && u.Side == side);

    public bool CanCast(int side, string action)
    {
        if ((uint)side >= 2 || Winner != -1 || Armageddon) return false;
        if (action is "settle" or "fight" or "join" or "gather") return true;
        if (Mana[side] < Cost(action)) return false;
        int bit = action switch
        {
            "quake" => 1, "swamp" => 2, "knight" => 4,
            "volcano" => 8, "flood" => 16, "armageddon" => 32,
            _ => 0
        };
        if (bit != 0 && (Powers[side] & bit) == 0) return false;
        return action switch
        {
            "magnet" or "knight" => Leader(side) != null,
            "raise" or "level" => (Rules & 4) == 0,
            "lower" => (Rules & 12) == 0,
            _ => bit != 0
        };
    }

    public void Act(int x, int y, string action) => Cast(0, x, y, action);

    public void Cast(int side, int x, int y, string action)
    {
        if (!CanCast(side, action)) return;
        if (action is "settle" or "fight" or "join" or "gather")
        {
            Orders[side] = action;
            return;
        }
        if (action is "raise" or "lower" or "level")
        {
            if ((uint)x > 64 || (uint)y > 64) return;
            int h = Heights[y * 65 + x];
            if ((Rules & 16) != 0 && h > 0 && !Units.Concat(Towns)
                .Any(u => u.Side == side && Distance(u, x, y) <= 3)) return;
            int delta = action == "lower" ? -1 : action == "raise" ? 1 : Math.Sign(1 - h);
            if (delta == 0 || (delta < 0 && (Rules & 8) != 0)) return;
            int moved = Sculpt(x, y, delta);
            if (moved == 0) return;
            Mana[side] = Math.Max(-250, Mana[side] - 10 - 4 * moved);
            CleanTerrain();
            return;
        }
        if (!Inside(x, y) && action is not ("knight" or "flood" or "armageddon")) return;
        Mana[side] -= Cost(action);
        if (side == Player)
            Score += action switch
            {
                "quake" => 25, "swamp" => 50, "volcano" => 100,
                "knight" => 150, "flood" => 250, "armageddon" => 5000, _ => 0
            };
        switch (action)
        {
            case "magnet":
                MagnetX[side] = x;
                MagnetY[side] = y;
                Orders[side] = "gather";
                break;
            case "knight":
                var leader = Leader(side)!;
                x = MagnetX[side] = leader.X;
                y = MagnetY[side] = leader.Y;
                leader.Leader = false;
                leader.Knight = true;
                Mobilize(leader);
                break;
            case "quake": // $64308
            case "volcano": // $644f4
                Disaster(Math.Clamp(x - 4, 0, 56), Math.Clamp(y - 4, 0, 56), action == "volcano");
                CleanTerrain();
                break;
            case "swamp": // $647c0
                for (int i = 0; i < 30; i++)
                {
                    int sx = x + Random(7) - 3, sy = y + Random(7) - 3;
                    if (!Inside(sx, sy) || Tile(sx, sy) != 15) continue;
                    int pos = Index(sx, sy);
                    if (!Rock(pos) && !Towns.Exists(t => t.X == sx && t.Y == sy)) Objects[pos] = 53;
                }
                break;
            case "flood": // $63f7a
                for (int i = 0; i < Heights.Length; i++)
                    if (Heights[i] > 0) Heights[i]--;
                CleanTerrain();
                break;
            case "armageddon": // $649e6 / $60d66
                Armageddon = true;
                MagnetX = [32, 32];
                MagnetY = [32, 32];
                Orders = ["gather", "gather"];
                foreach (var town in Towns.ToArray()) Mobilize(town);
                foreach (var unit in Units) unit.Knight = false;
                x = y = 32;
                break;
        }
        Flash(x, y, action);
    }

    private void Flash(int x, int y, string kind) =>
        Effects.Add(new Effect { X = x, Y = y, Kind = kind, Life = 12 });

    private void Disaster(int left, int top, bool volcano)
    {
        for (int pass = 0; pass < (volcano ? 5 : 2); pass++)
        {
            int margin = volcano ? pass : 0;
            for (int x = left + margin; x < left + 9 - margin; x++)
            for (int y = top + margin; y < top + 9 - margin; y++)
            {
                if (!volcano && Heights[y * 65 + x] == 0) continue;
                int roll = Random(5);
                if (volcano ? roll is 1 or 2 or 4 : roll == 1) Sculpt(x, y, 1);
                else if (!volcano && roll > 1) Sculpt(x, y, -1);
            }
        }
        if (!volcano) return;
        for (int x = left; x < left + 8; x++)
        for (int y = top; y < top + 8; y++)
        {
            if (Random(5) != 0 || Units.Concat(Towns).Any(u => u.Leader && u.X == x && u.Y == y)) continue;
            if ((MagnetX[0] == x && MagnetY[0] == y) || (MagnetX[1] == x && MagnetY[1] == y)) continue;
            Objects[Index(x, y)] = 47;
        }
    }

    private void CleanTerrain()
    {
        for (int i = 0; i < Objects.Length; i++)
        {
            if (Objects[i] == 0 && Farms[i] == 0) continue;
            int tile = Tile(i % 64, i / 64);
            if (tile == 0 || Objects[i] is 48 or 49 or 53 or 66 && tile != 15) Objects[i] = 0;
            if (tile != 15) Farms[i] = 0;
        }
    }
}
