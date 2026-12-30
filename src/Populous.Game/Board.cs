namespace Populous.Game;

public sealed class Board
{
    public int Left { get; set; }
    public int Top { get; set; }
    public string Tool { get; set; } = "raise";
    public Simulation Game { get; set; } = new();
    public int Side { get; set; }
    public bool Painting { get; set; }
    public BattleOptions? Options { get; set; }

    public static readonly string[] Tools =
        ["raise", "lower", "level", "magnet", "quake", "swamp", "knight", "volcano", "flood", "armageddon"];

    public void Begin(int world, GameData data, BattleOptions? options = null)
    {
        Options = options;
        Side = 0;
        Painting = false;
        Tool = "raise";
        byte[] levels = data.Levels;
        if (options != null)
        {
            levels = levels.ToArray();
            Span<byte> record = levels.AsSpan(world / 5 * 10, 10);
            record[0] = (byte)Math.Clamp(options.Rating, 1, 10);
            record[1] = (byte)Math.Clamp(options.Reaction, 1, 10);
            record[2] = (byte)(options.EvilPowers & 63);
            record[3] = (byte)(options.GoodPowers & 63);
            record[4] = (byte)(options.Rules & 31);
            record[5] = (byte)(options.Theme & 3);
            record[6] = (byte)Math.Clamp(options.Good, 1, 20);
            record[7] = (byte)Math.Clamp(options.Evil, 1, 20);
            Side = options.Side & 1;
            Painting = options.Paint;
        }
        Game.ComputerSide = options?.Demo == true ? 2 : 1 - Side;
        Game.Start(world, levels);
        Locate(Side);
    }

    public void Center(int x, int y)
    {
        Left = Math.Clamp(x - 4, 0, 56);
        Top = Math.Clamp(y - 4, 0, 56);
    }

    public void Locate(int side)
    {
        var people = Game.Units.Concat(Game.Towns).Where(u => u.Side == side);
        var target = people.FirstOrDefault(u => u.Leader) ?? people.FirstOrDefault();
        if (target != null) Center(target.X, target.Y);
    }

    public void Select(string action)
    {
        if (action is "settle" or "gather" or "join" or "fight" or "flood" or "armageddon" or "knight")
            Game.Cast(Side, Left + 4, Top + 4, action);
        else if (Tools.Contains(action) || (Painting && action is "tree" or "rock" or "erase" or "good" or "evil"))
            Tool = action;
    }

    public void Click(int px, int py, bool lower)
    {
        if ((uint)px >= 320 || (uint)py >= 200) return;
        int mx = py + (px - 64) / 2, my = py - (px - 64) / 2;
        if ((uint)mx < 64 && (uint)my < 64)
        {
            Center(mx, my);
            return;
        }
        // Project the corners with their elevation, picking the nearest visible one.
        int best = int.MaxValue, bx = 0, by = 0;
        for (int y = 0; y <= 8; y++)
            for (int x = 0; x <= 8; x++)
            {
                int dx = px - (192 + 16 * (x - y));
                int dy = py - (72 + 8 * (x + y) - 8 * Game.Heights[(Top + y) * 65 + Left + x]);
                int distance = dx * dx + 4 * dy * dy;
                if (distance > best) continue;
                (best, bx, by) = (distance, Left + x, Top + y);
            }
        if (best > 256) return;
        string tool = lower ? "lower" : Tool;
        if (!Painting) Game.Cast(Side, bx, by, tool);
        else if (tool is "raise" or "lower" or "level")
        {
            int rules = Game.Rules, mana = Game.Mana[Side];
            Game.Rules = 0;
            Game.Mana[Side] = 10000;
            Game.Cast(Side, bx, by, tool);
            Game.Rules = rules;
            Game.Mana[Side] = mana;
        }
        else if (bx < 64 && by < 64)
        {
            int index = by * 64 + bx;
            if (tool is "good" or "evil")
            {
                if (Game.Tile(bx, by) == 0 || Game.Units.Count + Game.Towns.Count >= 208 ||
                    Game.Units.Concat(Game.Towns).Any(u => u.X == bx && u.Y == by)) return;
                Game.Units.Add(new Follower { X = bx, Y = by, Side = tool == "good" ? 0 : 1, Population = 45 });
            }
            if (tool == "erase")
            {
                Game.Units.RemoveAll(u => u.X == bx && u.Y == by);
                Game.Towns.RemoveAll(t => t.X == bx && t.Y == by);
            }
            Game.Objects[index] = tool switch { "tree" => 50, "rock" => 47, "swamp" => 53, _ => 0 };
        }
    }
}

public sealed record BattleOptions(int Rating, int Reaction, int GoodPowers, int EvilPowers, int Rules, int Theme,
    int Good, int Evil, int Side, bool Paint, bool Demo);

public sealed class Renderer(GameData data)
{
    public const int SpriteScale = 3;

    private sealed class Theme(Graphics original)
    {
        private readonly Lazy<Graphics> enlarged = new(() => new Graphics(original));
        public Graphics Get(bool enhanced) => enhanced ? enlarged.Value : original;
    }

    private readonly Theme[] themes = Enumerable.Range(0, 4).Select(i =>
        new Theme(new Graphics(data.Read($"land{i}"), data.Read("sprites0.dat"), data.Read("spr_320.dat"),
            data.Read("font.dat"), data.Read("qaz.pic")))).ToArray();

    private readonly ref struct Canvas(Span<uint> destination, int scale, uint[] palette)
    {
        private readonly Span<uint> pixels = destination;

        public void Plot(int x, int y, uint color)
        {
            if ((uint)x >= 320 || (uint)y >= 200) return;
            if (scale == 1) pixels[y * 320 + x] = color;
            else
                for (int i = 0; i < scale; i++)
                    pixels.Slice(((y * scale + i) * 320 + x) * scale, scale).Fill(color);
        }

        public void Mini(int x, int y, int ink) => Plot(64 + x - y, (x + y) / 2, palette[ink]);

        public void Blit(Sprite sprite, int x, int y)
        {
            x *= scale;
            y *= scale;
            int endX = Math.Min(sprite.Width, 320 * scale - x), endY = Math.Min(sprite.Height, 200 * scale - y);
            for (int j = Math.Max(0, -y); j < endY; j++)
                for (int i = Math.Max(0, -x); i < endX; i++)
                {
                    uint c = sprite.Pixels[j * sprite.Width + i];
                    if (c != 0) pixels[(y + j) * 320 * scale + x + i] = c;
                }
        }
    }

    public void Draw(Board board, Span<uint> pixels, bool enhanced = false)
    {
        var s = board.Game;
        var g = themes[s.Theme].Get(enhanced);
        var land = data.Read($"land{s.Theme}");
        g.Background.Pixels.CopyTo(pixels);
        var canvas = new Canvas(pixels, enhanced ? SpriteScale : 1, g.Palette);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                canvas.Mini(x, y, land[96 + (s.Tile(x, y) & 15)] & 15);
        foreach (var person in s.Towns.Concat(s.Units))
            canvas.Mini(person.X, person.Y, person.Side == 0 ? 15 : 8);
        for (int i = 0; i < 8; i++)
        {
            canvas.Mini(board.Left + i, board.Top, 5);
            canvas.Mini(board.Left, board.Top + i, 5);
            canvas.Mini(board.Left + i, board.Top + 7, 5);
            canvas.Mini(board.Left + 7, board.Top + i, 5);
        }

        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                int tx = board.Left + x, ty = board.Top + y, at = ty * 64 + tx;
                int p = ty * 65 + tx;
                var h = s.Heights;
                int height = (h[p] + h[p + 1] + h[p + 65] + h[p + 66]) / 4;
                int tile = s.Tile(tx, ty);
                int sx = 176 + 16 * (x - y), sy = 64 + 8 * (x + y);
                if (x == 7 || y == 7)
                    for (int z = 0; z < height; z++)
                    {
                        if (x == 7) canvas.Blit(g.Sprites[77], sx + 16, sy + 8 - z * 8);
                        if (y == 7) canvas.Blit(g.Sprites[76], sx, sy + 8 - z * 8);
                    }
                sy -= height * 8;
                if (tile == 0 && ((x + y + s.Ticks / 4) & 3) == 0) tile = 16;
                if (tile == 15 && s.Farms[at] != 0) tile = s.Farms[at];
                canvas.Blit(g.Land[tile], sx, sy);
                if (s.Objects[at] is > 0 and < 70)
                    canvas.Blit(g.Land[s.Objects[at]], sx, s.Objects[at] is 53 or 66 ? sy : sy - 8);
                foreach (var t in s.Towns)
                    if (t.X == tx && t.Y == ty)
                    {
                        canvas.Blit(g.Land[33 + Math.Clamp(t.Size - 2, 0, 8)], sx, sy - 8);
                        canvas.Blit(g.Sprites[64 + t.Side * 2 + (s.Ticks / 3 & 1)], sx + 9, sy - 14);
                    }
                for (int side = 0; side < 2; side++)
                    if (s.MagnetX[side] == tx && s.MagnetY[side] == ty)
                        canvas.Blit(g.Land[45 + side], sx, sy - 8);
                foreach (var u in s.Units)
                    if (u.X == tx && u.Y == ty)
                    {
                        int frame = u.BattleId != 0 ? 130 + (s.Ticks % 14) :
                            (u.Knight ? 32 : 0) + u.Side * 16 + (u.Direction & 7) * 2 + (s.Ticks & 1);
                        canvas.Blit(g.Sprites[frame], sx + 8, sy - 2);
                        if (u.Leader) canvas.Blit(g.Sprites[74 + u.Side], sx + 8, sy - 16);
                    }
                foreach (var e in s.Effects)
                    if (e.X == tx && e.Y == ty)
                    {
                        if (e.Kind == "swamp") canvas.Blit(g.Small[5 + (s.Ticks & 3)], sx, sy - 12);
                        else if (e.Kind is "fire" or "volcano") canvas.Blit(g.Sprites[105 + (s.Ticks & 3)], sx + 8, sy);
                        else if (e.Kind == "magnet") canvas.Blit(g.Small[s.Ticks % 5], sx, sy - 12);
                    }
            }
        for (int side = 0; side < 2; side++)
        {
            int size = Math.Clamp((int)(Math.Log2(1 + s.Population[side]) * 2.5), 0, 36);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < 4; x++)
                    canvas.Plot(258 + 56 * side + x, 36 - y, g.Palette[side == 0 ? 15 : 8]);
        }
        int mana = Array.FindLastIndex(Board.Tools, t => s.Cost(t) <= s.Mana[board.Side]);
        canvas.Blit(g.Sprites[68], 180 + Math.Max(0, mana - 2) * 16, 9 + Math.Max(0, mana - 2) * 8);
    }
}
