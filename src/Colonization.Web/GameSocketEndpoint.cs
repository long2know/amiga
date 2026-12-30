using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Colonization.Game.Engine;
using Colonization.Web.Protocol;
using Colonization.Web.Sessions;

namespace Colonization.Web;

/// <summary>
/// <c>GET /ws?token=…&amp;client=…&amp;enc=deflate|rle|raw&amp;audio=adpcm|pcm|off&amp;touch=1&amp;width=N</c> — attaches the socket to a new or
/// resumed session. First message is a JSON "welcome" (token to store for reconnects) or "error".
/// </summary>
public static class GameSocketEndpoint
{
    public static async Task HandleAsync(HttpContext ctx, SessionManager sessions, WebHostSettings settings, ILogger<SessionManager> log)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            await ctx.Response.WriteAsync("WebSocket required.");
            return;
        }
        if (settings.AllowedOrigins.Length > 0 &&
            !settings.AllowedOrigins.Contains(ctx.Request.Headers.Origin.ToString(), StringComparer.OrdinalIgnoreCase))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var q = ctx.Request.Query;
        var encoding = q["enc"].ToString() switch
        {
            "raw" => FrameEncoding.Raw,
            "rle" => FrameEncoding.Rle,
            _ => FrameEncoding.Deflate,
        };
        var codec = q["audio"].ToString() == "pcm" ? AudioCodec.Pcm16 : AudioCodec.ImaAdpcm;
        bool audioOff = q["audio"].ToString() == "off";
        bool touch = q["touch"].ToString() == "1";

        using var socket = await ctx.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        var result = sessions.Acquire(q["token"].ToString(), touch, clientId: q["client"].ToString());
        if (result.Session is not { } session)
        {
            await SendJson(socket, new { type = "error", code = result.Error, message = result.Message });
            await socket.CloseAsync(WebSocketCloseStatus.EndpointUnavailable, result.Error, CancellationToken.None);
            return;
        }

        // Widescreen: the logical width the client wants from the start (also sent later as SCREEN messages).
        if (int.TryParse(q["width"], out int width)) session.Enqueue(new ScreenInput(WideScreen.Clamp(width)));
        var conn = new SessionConnection(socket, settings, encoding, codec, !audioOff);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        conn.EnqueueControl(new
        {
            type = "welcome",
            protocol = WireProtocol.Version,
            token = session.Token,
            session = session.Id,
            resumed = result.Resumed,
            width = session.RequestedWidth,
            height = FrameEncoder.Height,
            tickRate = GameSession.TicksPerSecond,
            frameEncoding = encoding.ToString().ToLowerInvariant(),
            saves = session.SaveDirectory != null ? "persistent" : "temporary",
            audio = audioOff ? null : new { codec = codec == AudioCodec.Pcm16 ? "pcm16" : "ima-adpcm", sampleRate = settings.AudioSampleRate, channels = 2 },
        });
        session.Attach(conn);
        log.LogInformation("Session {Id} {Action} ({Remote}, {Encoding}, touch={Touch})", session.Id,
            result.Resumed ? "resumed" : "started", ctx.Connection.RemoteIpAddress, encoding, touch);

        var sender = Task.Run(async () =>
        {
            try { await conn.RunSenderAsync(session, cts.Token); }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or ObjectDisposedException) { }
            finally
            {
                // After a server-initiated close give the client a moment to answer, then stop receiving.
                if (conn.CloseRequested) cts.CancelAfter(TimeSpan.FromSeconds(3));
                else cts.Cancel();
            }
        });
        try
        {
            await ReceiveLoop(socket, session, conn, cts.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
        finally
        {
            session.Detach(conn);
            cts.Cancel();
            try { await sender; } catch { /* already handled */ }
            log.LogInformation("Session {Id} disconnected (frames {Frames}, deferred {Deferred}, audio {Audio}, dropped {Dropped}, {Bytes} bytes)",
                session.Id, conn.FramesSent, conn.FramesDeferred, conn.AudioPacketsSent, conn.AudioPacketsDropped, conn.BytesSent);
        }
    }

    private static async Task ReceiveLoop(WebSocket socket, GameSession session, SessionConnection conn, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(WireProtocol.MaxClientMessage);
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                int length = 0;
                ValueWebSocketReceiveResult r;
                bool tooLong = false;
                do
                {
                    r = await socket.ReceiveAsync(buffer.AsMemory(Math.Min(length, WireProtocol.MaxClientMessage - 1)), ct);
                    if (length + r.Count > WireProtocol.MaxClientMessage) tooLong = true;
                    length = Math.Min(length + r.Count, WireProtocol.MaxClientMessage);
                } while (!r.EndOfMessage && r.MessageType != WebSocketMessageType.Close);
                if (r.MessageType == WebSocketMessageType.Close)
                {
                    if (socket.State == WebSocketState.CloseReceived && !conn.CloseRequested)
                        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                    return;
                }
                if (tooLong) continue;
                if (r.MessageType == WebSocketMessageType.Binary)
                {
                    if (ClientMessageParser.Parse(buffer.AsSpan(0, length)) is { } input) session.Enqueue(input);
                }
                else HandleText(Encoding.UTF8.GetString(buffer, 0, length), conn);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void HandleText(string text, SessionConnection conn)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("type", out var t) && t.GetString() == "ping")
                conn.EnqueueControl(new { type = "pong", t = doc.RootElement.TryGetProperty("t", out var v) ? v.GetDouble() : 0 });
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
        }
    }

    private static Task SendJson(WebSocket socket, object message) =>
        socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, JsonSerializerOptions.Web), WebSocketMessageType.Text, true, CancellationToken.None);
}
