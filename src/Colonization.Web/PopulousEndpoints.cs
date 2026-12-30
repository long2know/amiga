using System.Net.WebSockets;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
using Colonization.Web.Sessions;
using Populous.Game;

namespace Colonization.Web;

internal static class PopulousEndpoints
{
    private record Command(string Action, int X = 0, int Y = 0, BattleOptions? Options = null, string? Text = null);
    private sealed class Match
    {
        public Board? Host;
        public bool Paused;
        public int Speed = 1;
        public string? Code;
        public bool Joined, Closed;
        public string[] Messages = ["", ""];
    }
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Map(WebApplication app, WebHostSettings settings)
    {
        var group = app.MapGroup("/populous");
        GameData? data = null;
        try
        {
            var root = settings.AssetDirectory;
            if (app.Configuration["POPULOUS_ADF"] is { Length: > 0 } adf)
                data = GameData.FromAdf(File.ReadAllBytes(adf));
            else if (!string.IsNullOrWhiteSpace(root))
            {
                var folder = AssetArchives.Resolve(Path.GetFullPath(root), "populous", "level.dat",
                    "populous-amiga.zip", dir => data = GameData.FromDirectory(dir));
                if (folder != null) data ??= GameData.FromDirectory(folder);
                else if (File.Exists(Path.Combine(root, "populous.adf")))
                    data = GameData.FromAdf(File.ReadAllBytes(Path.Combine(root, "populous.adf")));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            app.Logger.LogWarning("Populous unavailable: {Reason}", e.Message);
            data = null;
        }
        if (data == null)
        {
            group.MapGet("/worlds", () => Results.Text("Add populous-amiga.zip to /app/data and restart the container.",
                statusCode: 503));
            return;
        }
        var renderer = new Renderer(data);
        var title = Graphics.Title(data.Read("load.pic"));
        var victory = new Victory(data);
        group.MapGet("/title", () => Results.Bytes(MemoryMarshal.AsBytes(title.Pixels.AsSpan()).ToArray()));
        group.MapGet("/portrait", () =>
        {
            var pixels = new uint[320 * 200];
            var frames = new byte[6 * pixels.Length * 4];
            for (int i = 0; i < 6; i++)
            {
                victory.Draw(pixels, i == 5 ? 0 : i, i == 5);
                MemoryMarshal.AsBytes(pixels.AsSpan()).CopyTo(frames.AsSpan(i * pixels.Length * 4));
            }
            return Results.Bytes(frames);
        });
        var sounds = new Lazy<Dictionary<string, byte[]>>(() => Audio.Decode(data.Read));
        var slots = new SemaphoreSlim(settings.MaxSessions);
        var rooms = new ConcurrentDictionary<string, Match>();
        group.MapGet("/worlds", () => data.Worlds.Select((name, i) =>
        {
            int offset = i / 5 * 10;
            return new
            {
                name,
                theme = data.Levels[offset + 5],
                powers = data.Levels[offset + 3],
                rules = data.Levels[offset + 4],
                good = data.Levels[offset + 6],
                evil = data.Levels[offset + 7]
            };
        }));
        group.MapGet("/sound/{name}", (string name) => sounds.Value.TryGetValue(name, out var audio)
            ? Results.File(audio, "audio/wav") : Results.NotFound());
        group.Map("/ws", async (HttpContext ctx, SaveStore saves) =>
        {
            string client = ctx.Request.Query["client"].ToString();
            if (!ctx.WebSockets.IsWebSocketRequest || !SaveStore.IsValidClientId(client))
            {
                ctx.Response.StatusCode = 400;
                return;
            }
            if (settings.AllowedOrigins.Length > 0 &&
                !settings.AllowedOrigins.Contains(ctx.Request.Headers.Origin.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                ctx.Response.StatusCode = 403;
                return;
            }
            if (!slots.Wait(0)) { ctx.Response.StatusCode = 503; return; }
            try
            {
                using var socket = await ctx.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
                { DangerousEnableCompression = true, DisableServerContextTakeover = true });
                var room = new Match();
                string join = ctx.Request.Query["join"].ToString();
                bool guest = join != "";
                if (guest)
                {
                    if (!rooms.TryGetValue(join, out room)) return;
                    lock (room)
                    {
                        if (room.Joined || room.Closed || room.Host == null) return;
                        room.Joined = true;
                        room.Paused = false;
                    }
                }
                else if (ctx.Request.Query["host"] == "1")
                {
                    room.Code = Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
                    if (!rooms.TryAdd(room.Code, room)) return;
                }
                try
                {
                    await Play(socket, data, renderer, saves.ClientDirectory(client), room, guest,
                        settings.InactivityTimeout, ctx.RequestAborted);
                }
                finally
                {
                    lock (room)
                    {
                        if (guest) { room.Joined = false; room.Paused = true; }
                        else room.Closed = true;
                    }
                    if (!guest && room.Code != null) rooms.TryRemove(room.Code, out _);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or JsonException)
            {
                app.Logger.LogDebug("Populous session ended: {Reason}", ex.Message);
            }
            finally { slots.Release(); }
        });
    }

    private static async Task Play(WebSocket socket, GameData data, Renderer renderer, string folder,
        Match room, bool guest, TimeSpan timeout, CancellationToken aborted)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        idle.CancelAfter(timeout);
        var ct = idle.Token;
        var input = new byte[1024];
        var screen = new uint[320 * 200];
        var frame = new byte[screen.Length * 4];
        Board? board = null;
        if (guest)
        {
            lock (room)
            {
                board = new Board { Game = room.Host!.Game, Side = 1 - room.Host.Side };
                board.Locate(board.Side);
            }
        }
        string notice = "";
        string save = Path.Combine(folder, "populous.json");
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(125));
        var pending = socket.ReceiveAsync(input.AsMemory(), ct).AsTask();
        while (await timer.WaitForNextTickAsync(ct))
        {
            bool changed = room.Code != null;
            for (int n = 0; n < 16 && pending.IsCompleted; n++)
            {
                var message = await pending;
                if (message.MessageType != WebSocketMessageType.Text || !message.EndOfMessage) return;
                var cmd = JsonSerializer.Deserialize<Command>(input.AsSpan(0, message.Count), Json);
                pending = socket.ReceiveAsync(input.AsMemory(), ct).AsTask();
                if (cmd == null) continue;
                idle.CancelAfter(timeout);
                changed = true;
                if (cmd.Action == "start" && !guest && board == null && (uint)cmd.X < 495)
                {
                    board = new Board();
                    board.Begin(cmd.X, data, cmd.Options);
                    lock (room)
                    {
                        room.Host = board;
                        room.Paused = room.Code != null;
                        board.Game.ComputerEnabled = room.Code == null;
                    }
                }
                else if (cmd.Action == "load" && !guest && room.Code == null)
                {
                    if (File.Exists(save))
                    {
                        board = JsonSerializer.Deserialize<Board>(await File.ReadAllBytesAsync(save, ct))!;
                        board.Game.ComputerEnabled = true;
                        room.Paused = true;
                        notice = "Loaded";
                    }
                    else if (board == null)
                    {
                        await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { error = "No game saved yet" }),
                            WebSocketMessageType.Text, true, ct);
                        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
                        return;
                    }
                    else notice = "No game saved yet";
                }
                else if (board != null && cmd.Action == "save")
                {
                    byte[] bytes;
                    lock (room) bytes = JsonSerializer.SerializeToUtf8Bytes(board);
                    string temp = save + "." + Guid.NewGuid().ToString("N");
                    try
                    {
                        await File.WriteAllBytesAsync(temp, bytes, ct);
                        File.Move(temp, save, true);
                        notice = "Saved";
                    }
                    finally { File.Delete(temp); }
                }
                else if (board != null)
                {
                    lock (room)
                    {
                        if (board.Game.Winner >= 0) continue;
                        switch (cmd.Action)
                        {
                            case "say" when cmd.Text is { Length: > 0 and <= 128 }:
                                room.Messages[1 - board.Side] = cmd.Text;
                                break;
                            case "surrender": board.Game.Surrender(board.Side); break;
                            case "paint" when board.Options != null && room.Code == null:
                                board.Painting = !board.Painting;
                                board.Tool = "raise";
                                break;
                            case "pause": room.Paused = !room.Paused; break;
                            case "speed": room.Speed = room.Speed == 1 ? 3 : 1; break;
                            case "pan":
                                board.Center(board.Left + 4 + Math.Clamp(cmd.X, -8, 8),
                                    board.Top + 4 + Math.Clamp(cmd.Y, -8, 8)); break;
                            case "home": board.Locate(board.Side); break;
                            case "enemy": board.Locate(1 - board.Side); break;
                            case "click": case "right": board.Click(cmd.X, cmd.Y, cmd.Action == "right"); break;
                            default: board.Select(cmd.Action); break;
                        }
                    }
                }
            }
            if (board == null) continue;
            var game = board.Game;
            byte[] state;
            lock (room)
            {
                if (room.Closed) return;
                bool waiting = room.Code != null && !room.Joined;
                bool paused = room.Paused || board.Painting || waiting;
                if (!changed && (paused || game.Winner >= 0)) continue;
                if (!guest && !paused && game.Winner < 0)
                    for (int i = 0; i < room.Speed; i++) game.Tick();
                renderer.Draw(board, screen);
                state = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    game.World,
                    game.Winner,
                    game.NextWorld,
                    game.Score,
                    game.Population,
                    game.Mana,
                    game.Ticks,
                    game.Battles,
                    game.Armageddon,
                    order = game.Orders[board.Side],
                    board.Tool,
                    board.Left,
                    board.Top,
                    board.Side,
                    board.Painting,
                    custom = board.Options != null,
                    room.Code,
                    waiting,
                    chat = room.Messages[board.Side],
                    speech = game.Winner == board.Side ? Victory.Speech(game.World, game.NextWorld) : null,
                    effects = game.Effects.Where(e => e.Life >= 12 - room.Speed).Select(e => e.Kind).Distinct(),
                    available = Board.Tools.Where(t => game.CanCast(board.Side, t)),
                    room.Speed,
                    paused,
                    notice
                }, Json);
                room.Messages[board.Side] = "";
            }
            MemoryMarshal.AsBytes(screen.AsSpan()).CopyTo(frame);
            await socket.SendAsync(state, WebSocketMessageType.Text, true, ct);
            await socket.SendAsync(frame, WebSocketMessageType.Binary, true, ct);
            notice = "";
        }
    }
}
