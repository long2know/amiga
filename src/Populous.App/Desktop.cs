using System.Numerics;
using System.Text.Json;
using Colonization.App.Rendering;
using Populous.Game;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Populous.App;

internal sealed class Desktop(GameData data, Sounds sounds)
{
    private enum Screen { Title, Select, Play, Result }
    private static readonly string[] Orders = ["settle", "gather", "join", "fight"];
    private static readonly string SavePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Populous", "save.json");
    private readonly Renderer renderer = new(data);
    private readonly Sprite title = Graphics.Title(data.Read("load.pic"));
    private readonly Sprite portrait = Graphics.Portrait(data.Read("lord.pic"));
    private readonly Victory victory = new(data);
    private readonly Queue<int> phrase = new();
    private string word = "";
    private readonly uint[] pixels = new uint[320 * 200 * Renderer.SpriteScale * Renderer.SpriteScale];
    private Board board = new();
    private Screen screen;
    private int world;
    private string input = "", message = "";
    private double messageUntil, elapsed;
    private bool paused;
    private Vector2 mouse;
    private bool click;

    private static Texture2D CreateScreen(int scale)
    {
        var image = GenImageColor(320 * scale, 200 * scale, Color.Black);
        var texture = LoadTextureFromImage(image);
        UnloadImage(image);
        return texture;
    }

    public void Run(FilterSetting setting, bool enhanced)
    {
        var original = CreateScreen(1);
        var enlarged = CreateScreen(Renderer.SpriteScale);
        FilterPipeline? filter = null;
        void ChangeFilter(FilterSetting next)
        {
            filter?.Dispose();
            filter = null;
            setting = next;
            SetTextureFilter(original, TextureFilter.Point);
            if (next.IsNone) return;
            try { filter = FilterPipeline.Create(next); }
            catch (Exception e) when (e is InvalidOperationException or IOException)
            {
                Console.Error.WriteLine($"Filter {next} unavailable: {e.Message}");
                message = $"Filter {next} unavailable; using original pixels";
                messageUntil = GetTime() + 3;
            }
        }
        ChangeFilter(setting);
        sounds.Play("intro0");
        try
        {
            while (!WindowShouldClose())
            {
                float zoom = Math.Min(GetScreenWidth() / 960f, GetScreenHeight() / 744f);
                var offset = new Vector2((GetScreenWidth() - 960 * zoom) / 2, (GetScreenHeight() - 744 * zoom) / 2);
                mouse = (GetMousePosition() - offset) / zoom;
                click = IsMouseButtonPressed(MouseButton.Left);
                if (IsKeyPressed(KeyboardKey.Escape))
                {
                    if (screen == Screen.Title) break;
                    if (screen == Screen.Play) paused = !paused;
                    else screen = screen == Screen.Select ? Screen.Title : Screen.Select;
                    input = "";
                }
                if (IsKeyPressed(KeyboardKey.F9)) SaveOrLoad(load: true);
                if (IsKeyPressed(KeyboardKey.F10))
                {
                    enhanced = !enhanced;
                    ChangeFilter(FilterSetting.None);
                }
                if (IsKeyPressed(KeyboardKey.F11))
                {
                    enhanced = false;
                    ChangeFilter(FilterPresets.Next(setting));
                }
                sounds.Update(screen is Screen.Title or Screen.Select);
                bool large = enhanced && screen == Screen.Play;
                var texture = large ? enlarged : original;
                switch (screen)
                {
                    case Screen.Title: title.Pixels.CopyTo(pixels, 0); break;
                    case Screen.Select: portrait.Pixels.CopyTo(pixels, 0); break;
                    case Screen.Play: renderer.Draw(board, pixels, large); break;
                    case Screen.Result:
                        if (!sounds.Playing(word) && phrase.TryDequeue(out int clip))
                        {
                            word = $"word{clip}";
                            sounds.Play(word);
                        }
                        victory.Draw(pixels, sounds.Playing(word) ? (int)(GetTime() / .08) : 0,
                            board.Game.World == 494 && phrase.Count == 0 && board.Game.Winner == 0);
                        break;
                }
                UpdateTexture<uint>(texture, pixels.AsSpan(0, texture.Width * texture.Height));
                var dest = new Rectangle(offset.X, offset.Y, 960 * zoom, 600 * zoom);
                var dpi = new Vector2((float)GetRenderWidth() / GetScreenWidth(), (float)GetRenderHeight() / GetScreenHeight());
                var physical = new Rectangle(dest.X * dpi.X, dest.Y * dpi.Y, dest.Width * dpi.X, dest.Height * dpi.Y);
                filter?.Prepare(texture, physical);
                BeginDrawing();
                ClearBackground(Color.Black);
                if (filter != null) filter.Draw(texture, physical, dpi);
                else DrawTexturePro(texture, new Rectangle(0, 0, texture.Width, texture.Height), dest, Vector2.Zero, 0, Color.White);
                BeginMode2D(new Camera2D { Offset = offset, Zoom = zoom });
                DrawRectangle(0, 600, 960, 144, new Color(22, 26, 36, 255));
                switch (screen)
                {
                    case Screen.Title:
                        Center("POPULOUS   /   CONQUEST", 628);
                        if (Button(320, 670, 320, "Enter   Choose world") || Continue())
                            screen = Screen.Select;
                        break;
                    case Screen.Select:
                        SelectWorld();
                        break;
                    case Screen.Play:
                        Play();
                        break;
                    case Screen.Result:
                        var game = board.Game;
                        Center($"{(game.Winner == 0 ? "VICTORY" : "DEFEAT")}    {data.Worlds[game.World]}    Score {game.Score}", 622);
                        if (Button(250, 664, 460, $"Enter   {(game.Winner == 0 ? "Next" : "Retry")}   {data.Worlds[world]}") || Continue())
                            Start();
                        break;
                }
                string escape = screen == Screen.Title ? "Quit" : screen == Screen.Play ? "Pause menu" : "Back";
                string mode = enhanced ? "Enhanced" : filter?.Setting.ToString() ?? "Original";
                string hint = $"F2 Sound {(sounds.Muted ? "off" : "on")}    F9 Load    F10 Enhanced    F11 Filters: {mode}    Esc {escape}";
                if (screen == Screen.Play && !paused && mouse is { X: >= 0 and < 960, Y: >= 644 and < 674 })
                {
                    string tool = Board.Tools[(int)mouse.X / 96];
                    hint = $"{tool}   Mana threshold: {board.Game.Cost(tool)}";
                    if (!board.Game.Available(tool)) hint += "   Unavailable";
                }
                Center(GetTime() < messageUntil ? message : hint, 720);
                EndMode2D();
                EndDrawing();
            }
        }
        finally
        {
            filter?.Dispose();
            UnloadTexture(enlarged);
            UnloadTexture(original);
        }
    }

    private bool Continue() => IsKeyPressed(KeyboardKey.Enter) || IsKeyPressed(KeyboardKey.Space)
        || click && mouse is { X: >= 0 and < 960, Y: >= 0 and < 600 };

    private static void Center(string text, int y) =>
        DrawText(text, (960 - MeasureText(text, 18)) / 2, y, 18, Color.White);

    private bool Button(int x, int y, int width, string text, bool selected = false, bool enabled = true)
    {
        bool hover = enabled && CheckCollisionPointRec(mouse, new Rectangle(x, y, width - 4, 30));
        DrawRectangle(x, y, width - 4, 30, selected ? Color.DarkBlue : hover ? Color.Gray : Color.DarkGray);
        DrawText(text, x + (width - 4 - MeasureText(text, 16)) / 2, y + 7, 16,
            enabled ? selected ? Color.Gold : Color.White : Color.Gray);
        return hover && click;
    }

    private void SelectWorld()
    {
        Center("Type a world name or number, or browse with the arrow keys", 615);
        for (int c; (c = GetCharPressed()) != 0;)
            if (c < 128 && char.IsAsciiLetterOrDigit((char)c) && input.Length < 24)
                input += char.ToUpperInvariant((char)c);
        if (Pressed(KeyboardKey.Backspace) && input.Length > 0) input = input[..^1];
        bool prev = Button(140, 655, 90, "<") || Pressed(KeyboardKey.Left);
        bool next = Button(730, 655, 90, ">") || Pressed(KeyboardKey.Right);
        if (prev || next)
        {
            world = (world + (prev ? -1 : 1) + data.Worlds.Length) % data.Worlds.Length;
            input = "";
        }
        int match = input == "" ? world : int.TryParse(input, out int n) ? n : Array.IndexOf(data.Worlds, input);
        bool valid = (uint)match < data.Worlds.Length;
        string label = valid ? $"Enter   Play   {match}   {data.Worlds[match]}" : $"{input} _";
        if ((Button(236, 655, 490, label) || Continue()) && valid)
        {
            world = match;
            Start();
        }
    }

    private void Start()
    {
        board = new Board();
        board.Begin(world, data);
        input = "";
        paused = false;
        elapsed = 0;
        screen = Screen.Play;
    }

    private static bool Pressed(KeyboardKey key) => IsKeyPressed(key) || IsKeyPressedRepeat(key);

    private void Play()
    {
        var game = board.Game;
        if (Pressed(KeyboardKey.Left)) board.Left = Math.Max(0, board.Left - 1);
        if (Pressed(KeyboardKey.Right)) board.Left = Math.Min(56, board.Left + 1);
        if (Pressed(KeyboardKey.Up)) board.Top = Math.Max(0, board.Top - 1);
        if (Pressed(KeyboardKey.Down)) board.Top = Math.Min(56, board.Top + 1);
        if (Button(480, 680, 120, "Home  You") || IsKeyPressed(KeyboardKey.Home)) board.Locate(0);
        if (Button(600, 680, 120, "End  Enemy") || IsKeyPressed(KeyboardKey.End)) board.Locate(1);
        if (Button(720, 680, 120, paused ? "Space  Go" : "Space  Pause") || IsKeyPressed(KeyboardKey.Space))
            paused = !paused;
        if (Button(840, 680, 120, "F5  Save") || IsKeyPressed(KeyboardKey.F5)) SaveOrLoad(load: false);
        if (paused)
        {
            Center("PAUSED", 612);
            if (Button(120, 644, 240, "Resume")) paused = false;
            if (Button(360, 644, 240, "Choose another world")) screen = Screen.Select;
            if (Button(600, 644, 240, "Surrender"))
            {
                game.Surrender(0);
                Finish();
            }
            return;
        }
        int mana = game.Mana[0];
        for (int i = 0; i < Board.Tools.Length; i++)
        {
            string tool = Board.Tools[i];
            char key = "1234567890"[i];
            bool available = game.Available(tool);
            if (Button(i * 96, 644, 96, $"{key} {(i == 9 ? "Armaged." : tool)}", board.Tool == tool, available)
                || available && IsKeyPressed((KeyboardKey)key))
                board.Select(tool);
        }
        for (int i = 0; i < Orders.Length; i++)
        {
            string order = Orders[i];
            if (Button(i * 120, 680, 120, $"{(char)('A' + i)}  {order}", game.Orders[0] == order, game.Available(order))
                || IsKeyPressed((KeyboardKey)('A' + i)))
                board.Select(order);
        }
        bool lower = IsMouseButtonPressed(MouseButton.Right);
        if ((click || lower) && mouse is { X: >= 0 and < 960, Y: >= 0 and < 600 })
            board.Click((int)mouse.X / 3, (int)mouse.Y / 3, lower);
        if (mana != game.Mana[0]) sounds.Play(lower ? "fx67" : "fx66");
        Center($"{data.Worlds[world]}    You {game.Population[0]}    Enemy {game.Population[1]}    Mana {game.Mana[0]}    {board.Tool} / {game.Orders[0]}    Score {game.Score}", 612);
        elapsed += GetFrameTime();
        while (elapsed >= 0.125)
        {
            elapsed -= 0.125;
            int battles = game.Battles.Sum();
            game.Tick();
            if (game.Battles.Sum() != battles) sounds.Play("fx70");
            if (game.Winner < 0) continue;
            Finish();
            break;
        }
    }

    private void Finish()
    {
        phrase.Clear();
        if (board.Game.Winner == 0)
            foreach (int sample in Victory.Speech(board.Game.World, board.Game.NextWorld)) phrase.Enqueue(sample);
        world = board.Game.NextWorld;
        screen = Screen.Result;
    }

    private void SaveOrLoad(bool load)
    {
        try
        {
            if (load)
            {
                var saved = JsonSerializer.Deserialize<Board>(File.ReadAllText(SavePath));
                if (saved?.Game is not { } game || (uint)game.World >= data.Worlds.Length ||
                    (uint)saved.Left > 56 || (uint)saved.Top > 56 || (uint)game.Theme > 3 ||
                    saved.Side != 0 || !Board.Tools.Contains(saved.Tool) ||
                    game.Heights?.Length != 65 * 65 || game.Objects?.Length != 4096 ||
                    game.Farms?.Length != 4096 || game.Visits?.Length != 4096 ||
                    game.Population?.Length != 2 || game.Mana?.Length != 2 || game.Orders?.Length != 2 ||
                    game.Powers?.Length != 2 || game.Battles?.Length != 2 || game.MagnetX?.Length != 2 ||
                    game.MagnetY?.Length != 2 || game.Units == null || game.Towns == null ||
                    game.Effects == null || game.Units.Concat(game.Towns).Any(u =>
                        u == null || (uint)u.X > 63 || (uint)u.Y > 63 || (uint)u.Side > 1))
                    throw new InvalidDataException("Invalid save");
                board = saved;
                world = board.Game.World;
                input = "";
                paused = false;
                elapsed = 0;
                screen = Screen.Play;
                message = "Game loaded";
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SavePath)!);
                File.WriteAllText(SavePath + ".new", JsonSerializer.Serialize(board));
                File.Move(SavePath + ".new", SavePath, true);
                message = "Game saved";
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Console.Error.WriteLine(e.Message);
            message = load ? "Cannot load save" : "Cannot write save";
        }
        messageUntil = GetTime() + 2;
    }
}
