using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Colonization.Web.Protocol;
using Colonization.Web.Sessions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Colonization.Web.Tests;

public sealed class EndpointTests : IClassFixture<EndpointTests.Host>
{
    public sealed class Host : WebApplicationFactory<Program>
    {
        public FakeGameFactory Games { get; } = new();
        public string SaveRoot { get; } = Path.Combine(AppContext.BaseDirectory, "test-saves", Guid.NewGuid().ToString("N"));

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (Directory.Exists(SaveRoot)) Directory.Delete(SaveRoot, recursive: true);
        }
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) =>
            builder.ConfigureTestServices(s =>
            {
                s.AddSingleton<IGameFactory>(Games);
                s.AddSingleton(new WebHostSettings { MaxSessions = 4, EnableDebugEndpoints = true, SaveDirectory = SaveRoot, MaxSaveFileBytes = 1000 });
            });
    }

    private readonly Host _host;
    public EndpointTests(Host host) => _host = host;

    private sealed class Client(WebSocket ws) : IAsyncDisposable
    {
        public WebSocket Socket => ws;
        public readonly byte[] Screen = new byte[64000];
        public int Frames, AudioPackets;
        public uint LastSeq;

        /// <summary>Reads until <paramref name="until"/> returns true; returns the JSON control messages seen.</summary>
        public async Task<List<JsonElement>> Pump(Func<List<JsonElement>, bool> until, bool ack = true, int timeoutMs = 5000)
        {
            var json = new List<JsonElement>();
            using var cts = new CancellationTokenSource(timeoutMs);
            var buf = new byte[256 * 1024];
            while (!until(json))
            {
                int n = 0;
                ValueWebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buf.AsMemory(n), cts.Token);
                    n += r.Count;
                } while (!r.EndOfMessage);
                if (r.MessageType == WebSocketMessageType.Close) { json.Add(JsonDocument.Parse($"{{\"type\":\"closed\",\"reason\":\"{ws.CloseStatusDescription}\"}}").RootElement); break; }
                if (r.MessageType == WebSocketMessageType.Text) { json.Add(JsonDocument.Parse(buf.AsMemory(0, n)).RootElement.Clone()); continue; }
                var msg = buf.AsSpan(0, n).ToArray();
                if (msg[0] == WireProtocol.Frame)
                {
                    LastSeq = ProtocolTests.ApplyFrame(msg, Screen).Seq;
                    Frames++;
                    if (ack) await ws.SendAsync(new byte[] { WireProtocol.Ack, (byte)LastSeq, (byte)(LastSeq >> 8), (byte)(LastSeq >> 16), (byte)(LastSeq >> 24) }, WebSocketMessageType.Binary, true, default);
                }
                else if (msg[0] == WireProtocol.Audio) AudioPackets++;
            }
            return json;
        }

        public ValueTask DisposeAsync() { ws.Dispose(); return ValueTask.CompletedTask; }
    }

    private async Task<Client> Connect(string query)
    {
        var wsc = _host.Server.CreateWebSocketClient();
        return new Client(await wsc.ConnectAsync(new Uri(_host.Server.BaseAddress, "ws" + query), default));
    }

    [Fact]
    public async Task StreamsFramesAndAudioAndResumesByToken()
    {
        string token, session;
        await using (var c = await Connect("?enc=rle&audio=adpcm"))
        {
            var json = await c.Pump(j => c.Frames >= 5 && c.AudioPackets >= 5 && j.Any(m => m.GetProperty("type").GetString() == "welcome"));
            var welcome = json.First(m => m.GetProperty("type").GetString() == "welcome");
            Assert.False(welcome.GetProperty("resumed").GetBoolean());
            Assert.Equal("ima-adpcm", welcome.GetProperty("audio").GetProperty("codec").GetString());
            token = welcome.GetProperty("token").GetString()!;
            session = welcome.GetProperty("session").GetString()!;
            await c.Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", default);
        }

        await using (var c = await Connect($"?token={token}&enc=deflate&audio=off"))
        {
            var json = await c.Pump(j => c.Frames >= 2 && j.Count > 0);
            var welcome = json[0];
            Assert.True(welcome.GetProperty("resumed").GetBoolean());
            Assert.Equal(session, welcome.GetProperty("session").GetString());
            Assert.Equal(JsonValueKind.Null, welcome.GetProperty("audio").ValueKind);
            Assert.Equal(0, c.AudioPackets);

            // The client's reconstruction matches the server's frame.
            var manager = _host.Services.GetRequiredService<SessionManager>();
            var s = manager.Find(token)!;
            var pixels = new byte[64000];
            await c.Pump(_ => { s.CopyFrame(pixels, new Colonization.Formats.Graphics.Rgb[32]); return pixels.AsSpan().SequenceEqual(c.Screen); }, timeoutMs: 3000);
        }
    }

    [Fact]
    public async Task UnackedFramesAreThrottled()
    {
        await using var c = await Connect("?enc=raw&audio=off");
        await c.Pump(_ => c.Frames >= 3, ack: false);
        int before = c.Frames;
        try { await c.Pump(_ => false, ack: false, timeoutMs: 600); } catch (OperationCanceledException) { }
        Assert.True(c.Frames - before <= 1, $"{c.Frames - before} frames sent without acks");
    }

    [Fact]
    public async Task SecondConnectionReplacesTheFirst()
    {
        await using var a = await Connect("?audio=off");
        var w = (await a.Pump(j => j.Count > 0))[0];
        await using var b = await Connect($"?token={w.GetProperty("token").GetString()}&audio=off");
        await b.Pump(j => j.Count > 0);
        var closed = await a.Pump(j => j.Any(m => m.GetProperty("type").GetString() == "closed"));
        Assert.Equal("replaced", closed.Last().GetProperty("reason").GetString());
    }

    [Fact]
    public async Task ForwardsInputToTheGame()
    {
        await using var c = await Connect("?touch=1&audio=off");
        await c.Pump(j => j.Count > 0);
        int games = _host.Games.Created.Count;
        var game = _host.Games.Created[^1];
        await c.Socket.SendAsync(new byte[] { 0x10, 1, 1, 0, 7, 0, 9, 0 }, WebSocketMessageType.Binary, true, default);
        await c.Socket.SendAsync(new byte[] { 0x10, 2, 1, 0, 7, 0, 9, 0 }, WebSocketMessageType.Binary, true, default);
        await c.Pump(_ => game.Ticks.ToArray().Any(t => t.Contains("press Left Touch 7,9")) && game.Ticks.ToArray().Any(t => t.Contains("release Left")), timeoutMs: 3000);
    }

    [Fact]
    public async Task ClientIdSelectsThePersistentSaveFolder()
    {
        const string id = "browser-id-0123456789abcdef";
        await using (var c = await Connect($"?client={id}&audio=off"))
        {
            var w = (await c.Pump(j => j.Count > 0))[0];
            Assert.Equal("persistent", w.GetProperty("saves").GetString());
        }
        Assert.Equal(_host.Services.GetRequiredService<SaveStore>().ClientDirectory(id), _host.Games.SaveDirectories[^1]);
        await using (var c = await Connect("?client=short&audio=off"))
            Assert.Equal("temporary", (await c.Pump(j => j.Count > 0))[0].GetProperty("saves").GetString());
    }

    [Fact]
    public async Task SaveApiUploadsListsDownloadsAndDeletes()
    {
        var http = _host.CreateClient();
        Task<HttpResponseMessage> req(HttpMethod m, string path, byte[]? body = null, string id = "api-client-0123456789")
        {
            var r = new HttpRequestMessage(m, "/api/saves" + path);
            r.Headers.Add(SaveEndpoints.ClientHeader, id);
            if (body != null) r.Content = new ByteArrayContent(body);
            return http.SendAsync(r);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/saves")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await req(HttpMethod.Put, "/evil.txt", [1])).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await req(HttpMethod.Put, "/COLONY01.SAV", new byte[1001])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await req(HttpMethod.Put, "/COLONY01.SAV", [1, 2, 3])).StatusCode);

        var list = JsonDocument.Parse(await (await req(HttpMethod.Get, "")).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Colony01.sav", Assert.Single(list.EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal([1, 2, 3], await (await req(HttpMethod.Get, "/colony01.sav")).Content.ReadAsByteArrayAsync());
        // Another browser does not see it.
        Assert.Equal(HttpStatusCode.NotFound, (await req(HttpMethod.Get, "/Colony01.sav", id: "other-client-0123456789")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await req(HttpMethod.Delete, "/Colony01.sav")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await req(HttpMethod.Get, "/Colony01.sav")).StatusCode);
    }

    [Fact]
    public async Task LibraryRoutesBothGamesAndPreservesQueryStrings()
    {
        using var library = _host.WithWebHostBuilder(builder => builder.UseSetting("BASE_URL", "/amiga"));
        using var http = library.CreateClient();
        Assert.Contains("populous/", await http.GetStringAsync("/amiga/"));
        Assert.Contains("Begin conquest", await http.GetStringAsync("/amiga/populous"));
        Assert.Contains("WebSocket", await http.GetStringAsync("/amiga/populous/play.js"));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/amiga/populous/runtime/loader.js")).StatusCode);
        var response = await http.GetAsync("/amiga/colonization?display=enhanced");
        Assert.Equal("/amiga/colonization/?display=enhanced", response.RequestMessage!.RequestUri!.PathAndQuery);
        Assert.Contains("id=\"screen\"", await response.Content.ReadAsStringAsync());
        Assert.Contains("status", await http.GetStringAsync("/amiga/colonization/healthz"));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/amiga/populous/populous.adf")).StatusCode);
    }

    [Theory]
    [InlineData("/amiga", "/amiga")]
    [InlineData("/games/amiga", "/games/amiga")]
    [InlineData("/amiga", "")]
    [InlineData("/colonization", "/colonization")]
    public async Task EmulatorWorksWithAndWithoutProxyPrefix(string setting, string prefix)
    {
        using var site = _host.WithWebHostBuilder(builder => builder.UseSetting("BASE_URL", setting));
        using var http = site.CreateClient();
        if (setting != "/colonization")
            Assert.Contains("href=\"emulator/\"", await http.GetStringAsync(prefix + "/"));
        using var response = await http.GetAsync(prefix + "/emulator?test=1");
        Assert.Equal(prefix + "/emulator/?test=1", response.RequestMessage!.RequestUri!.PathAndQuery);
        Assert.Equal("same-origin", response.Headers.GetValues("Cross-Origin-Opener-Policy").Single());
        Assert.Equal("require-corp", response.Headers.GetValues("Cross-Origin-Embedder-Policy").Single());
        Assert.Contains("Amiga emulator", await response.Content.ReadAsStringAsync());
        Assert.False((await http.GetAsync(prefix + "/populous/")).Headers.Contains("Cross-Origin-Embedder-Policy"));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(prefix + "/emulator/play.js")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(prefix + "/emulator/game.adf")).StatusCode);
    }

    [Fact]
    public async Task MediaScannerIsOptInAndServesOnlyIndexedImages()
    {
        const string route = "/games/amiga/emulator/library";
        using var unmounted = _host.WithWebHostBuilder(builder => builder
            .UseSetting("BASE_URL", "/games/amiga").UseSetting("AMIGA_ROM_DIRECTORY", ""));
        using var disabled = unmounted.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await disabled.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await disabled.GetAsync(route + "/file.chd")).StatusCode);

        var root = Directory.CreateTempSubdirectory();
        try
        {
            var amiga = root.CreateSubdirectory("amiga/A1200");
            var cd32 = root.CreateSubdirectory("cd32");
            string path = Path.Combine(amiga.FullName, "Game.HDZ");
            File.WriteAllText(path, "compressed hardfile");
            File.WriteAllText(Path.Combine(amiga.FullName, "Disk.adz"), "floppy");
            File.WriteAllText(Path.Combine(cd32.FullName, "Music.ChD"), "cd");
            File.WriteAllText(Path.Combine(root.FullName, "kick.rom"), "firmware");
            File.WriteAllText(Path.Combine(root.FullName, "populous-amiga.zip"), "native");
            if (!OperatingSystem.IsWindows())
                File.CreateSymbolicLink(Path.Combine(cd32.FullName, "Link.chd"), path);

            using var site = _host.WithWebHostBuilder(builder => builder
                .UseSetting("BASE_URL", "/games/amiga").UseSetting("AMIGA_ROM_DIRECTORY", root.FullName));
            using var http = site.CreateClient();
            string listing = await http.GetStringAsync(route);
            Assert.DoesNotContain(root.FullName, listing);
            using var catalog = JsonDocument.Parse(listing);
            var images = catalog.RootElement.EnumerateArray().ToDictionary(
                game => game.GetProperty("name").GetString()!, game => game.GetProperty("id").GetString()!);
            Assert.Equal(["amiga/A1200/Disk.adz", "amiga/A1200/Game.HDZ", "cd32/Music.ChD"], images.Keys.Order());
            var url = route + "/" + images["amiga/A1200/Game.HDZ"];
            Assert.Equal("compressed hardfile", await http.GetStringAsync(url));
            using var range = new HttpRequestMessage(HttpMethod.Get, url);
            range.Headers.Range = new(0, 9);
            using var part = await http.SendAsync(range);
            Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
            Assert.True(part.Headers.CacheControl?.NoStore);
            Assert.Equal("compressed", await part.Content.ReadAsStringAsync());
            Assert.Equal("compressed hardfile", File.ReadAllText(path));
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(route + "/kick.rom")).StatusCode);
            File.WriteAllText(path, "replacement");
            Assert.Equal(HttpStatusCode.Conflict, (await http.GetAsync(url)).StatusCode);
            await http.GetStringAsync(route);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(url)).StatusCode);
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("/", HttpStatusCode.OK)]
    [InlineData("/manifest.webmanifest", HttpStatusCode.OK)]
    [InlineData("/js/main.js", HttpStatusCode.OK)]
    [InlineData("/healthz", HttpStatusCode.OK)]
    [InlineData("/Colonization_v1.1_AGA_0452.lha", HttpStatusCode.NotFound)]
    [InlineData("/../Colonization_v1.1_AGA_0452.lha", HttpStatusCode.NotFound)]
    public async Task ServesOnlyTheClient(string path, HttpStatusCode expected)
    {
        var r = await _host.CreateClient().GetAsync(path);
        Assert.Equal(expected, r.StatusCode);
    }
}
