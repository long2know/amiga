namespace Populous.Game;

public partial class Simulation
{
    private const int Wait = -2, Settle = -1;
    private static readonly int[] Rays = [0, 2, 4, 6, 1, 3, 5, 7];
    private static readonly int[] Headings = [7, 6, 5, 0, 0, 4, 1, 2, 3];

    private Follower? At(int x, int y) =>
        Towns.Find(t => t.X == x && t.Y == y && t.Population > 0)
        ?? Units.Find(t => t.X == x && t.Y == y && t.Population > 0);

    // $61cc8: keep the nearest candidate per class. Begin with the
    // present site, then rotate the cardinal/diagonal scan by a random draw.
    private int Explore(Follower u)
    {
        Span<int> distance = stackalloc int[5];
        Span<int> directions = stackalloc int[5];
        distance.Fill(5);
        directions.Fill(Wait);
        int center = Index(u.X, u.Y);
        if (Farms[center] == 0 && !Towns.Exists(t => t.X == u.X && t.Y == u.Y) &&
            Capacity(u.X, u.Y, u.Side) > 0)
        {
            distance[0] = 0;
            directions[0] = Settle;
        }
        int first = Random(8), traffic = 9999;
        for (int ray = 0; ray < 8; ray++)
        {
            int d = Rays[(first + ray) & 7];
            int x = u.X, y = u.Y;
            for (int range = 0; range < u.Sight; range++)
            {
                x += Dx[d];
                y += Dy[d];
                if (!Inside(x, y) || Tile(x, y) == 0 || Rock(Index(x, y))) break;
                int pos = Index(x, y);
                var resident = At(x, y);
                int category;
                if (range < distance[0] && Farms[pos] == 0 && BareFlat(x, y) &&
                    !Towns.Exists(t => Distance(t, x, y) == 2 && (t.X == x || t.Y == y ||
                        Math.Abs(t.X - x) == Math.Abs(t.Y - y)))) category = 0;
                else if (resident != null && resident.BattleId != 0 && range < distance[1]) category = 1;
                else if (resident != null && resident.Side != u.Side && range < distance[2]) category = 2;
                else if (resident != null && resident.Size == 0 && range < distance[3]) category = 3;
                else
                {
                    if (d == u.PreviousDirection || Visits[pos] > traffic ||
                        (Visits[pos] == traffic && range >= distance[4])) continue;
                    traffic = Visits[pos];
                    category = 4;
                }
                distance[category] = range;
                directions[category] = d;
            }
        }
        if (Orders[u.Side] == "fight" && distance[2] < 5) return directions[2];
        if (Orders[u.Side] == "join" && distance[3] < 5) return directions[3];
        foreach (int d in directions)
            if (d != Wait) return d;
        u.PreviousDirection = -1;
        return Wait;
    }

    // $61ffc: a leader pursues the magnet, others follow the leader.
    // Knights use Manhattan distance ($62612) and refuse swamp squares.
    private int Directed(Follower u)
    {
        int side = u.Side, x = u.X, y = u.Y;
        var target = Armageddon || u.Leader ? null : Leader(side);
        if (u.Knight || (Armageddon && x == 32 && y == 32))
            target = Units.Concat(Towns).Where(t => t.Side != side && t.Population > 0)
                .MinBy(t => Math.Abs(t.X - x) + Math.Abs(t.Y - y));
        int tx = target?.X ?? MagnetX[side], ty = target?.Y ?? MagnetY[side];
        if (x == tx && y == ty)
        {
            if (!Armageddon && !u.Knight && target == null) u.Leader = true;
            return Wait;
        }
        int desired = Headings[(Math.Sign(tx - x) + 1) * 3 + Math.Sign(ty - y) + 1];
        int nx = x + Dx[desired], ny = y + Dy[desired];
        if (Tile(nx, ny) == 0 && (Armageddon || Automated(side)))
        {
            if (Armageddon) Sculpt(nx, ny, 1);
            else Cast(side, nx, ny, "raise");
        }
        bool Accessible(int px, int py) => Inside(px, py) && Tile(px, py) != 0 &&
            (!Rock(Index(px, py)) || Armageddon) && (!u.Knight || Objects[Index(px, py)] != 53);
        if (Accessible(nx, ny))
        {
            u.AvoidDirection = desired;
            return desired;
        }
        for (int offset = -1; offset < 7; offset++)
        {
            int d = (desired + offset) & 7;
            if (d == u.AvoidDirection || !Accessible(x + Dx[d], y + Dy[d])) continue;
            u.AvoidDirection = (d + 4) & 7;
            return d;
        }
        u.AvoidDirection = -1;
        return Wait;
    }
}
