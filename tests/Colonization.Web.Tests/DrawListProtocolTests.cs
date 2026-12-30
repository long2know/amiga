using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Text;
using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Hosting;
using Colonization.Game.Engine.Rendering;
using Colonization.Web.Protocol;
using Colonization.Web.Sessions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colonization.Web.Tests;

/// <summary>
/// Reference decoder of DRAWLIST messages (docs/WEB.md) — the browser's js/enhanced/protocol.js mirrors it.
/// Decodes into <see cref="DrawCommand"/>s with the client's view of each asset (indexed pixels), so a decoded list
/// replays at 1× to the server's frame.
/// </summary>
public sealed class DrawListDecoder(Func<string, BitmapFont> fonts)
{
    private readonly Dictionary<int, IndexedImage> _images = [];
    private readonly Dictionary<int, BitmapFont> _fonts = [];
    private readonly Dictionary<int, byte[]> _palettes = [];
    private List<DrawCommand> _previous = [];
    public byte[] Palette { get; } = new byte[96];
    public Dictionary<int, string> Keys { get; } = [];

    public DrawList Decode(byte[] msg)
    {
        Assert.Equal(WireProtocol.DrawList, msg[0]);
        byte flags = msg[1];
        if ((flags & DrawListEncoder.FlagReset) != 0) { _images.Clear(); _fonts.Clear(); _palettes.Clear(); _previous = []; Keys.Clear(); }
        using var z = new ZLibStream(new MemoryStream(msg, 6, msg.Length - 6), CompressionMode.Decompress);
        var body = new MemoryStream();
        z.CopyTo(body);
        var r = new BinaryReader(new MemoryStream(body.ToArray()));
        if ((flags & DrawListEncoder.FlagPalette) != 0) r.Read(Palette, 0, 96);
        int width = r.ReadUInt16(), height = r.ReadUInt16();
        int defs = r.ReadUInt16();
        for (int i = 0; i < defs; i++)
        {
            switch (r.ReadByte())
            {
                case DrawListEncoder.DefImage:
                {
                    int id = r.ReadUInt16();
                    string key = Str(r);
                    r.ReadByte();
                    int w = r.ReadUInt16(), h = r.ReadUInt16();
                    _images[id] = new IndexedImage(w, h, r.ReadBytes(w * h));
                    Keys[id] = key;
                    break;
                }
                case DrawListEncoder.DefPalette: _palettes[r.ReadByte()] = r.ReadBytes(96); break;
                case DrawListEncoder.DefFont:
                {
                    int id = r.ReadUInt16();
                    string key = Str(r);
                    int h = r.ReadByte();
                    r.ReadByte();
                    int lo = r.ReadByte(), hi = r.ReadByte();
                    for (int c = lo; c <= hi + 1; c++)
                    {
                        r.ReadSByte(); r.ReadSByte();
                        r.ReadBytes(r.ReadByte() * h);
                    }
                    _fonts[id] = fonts(key);
                    break;
                }
                default: throw new InvalidDataException("bad def");
            }
        }
        int free = r.ReadUInt16();
        for (int i = 0; i < free; i++) Assert.True(_images.Remove(r.ReadUInt16()));
        int n = r.ReadUInt16();
        var cmds = new List<DrawCommand>();
        for (int i = 0; i < n; i++)
        {
            byte op = r.ReadByte();
            if (op == DrawListEncoder.RecordReuse)
            {
                int start = r.ReadUInt16(), count = r.ReadUInt16();
                cmds.AddRange(_previous.Skip(start).Take(count));
            }
            else cmds.Add(Command(r, op));
        }
        _previous = cmds;
        var colors = Enumerable.Range(0, 32).Select(i => new Rgb(Palette[i * 3], Palette[i * 3 + 1], Palette[i * 3 + 2])).ToArray();
        return new DrawList(width, height, [.. cmds]) { Palette = new Palette("wire", colors) };
    }

    private static string Str(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()));

    private DrawCommand Command(BinaryReader r, byte? opByte = null)
    {
        var op = (DrawOp)(opByte ?? r.ReadByte());
        var clip = new Rect(r.ReadInt16(), r.ReadInt16(), r.ReadInt16(), r.ReadInt16());
        int S() => r.ReadInt16();
        switch (op)
        {
            case DrawOp.Fill: return new DrawCommand { Op = op, Clip = clip, X = S(), Y = S(), W = S(), H = S(), Color = r.ReadByte() };
            case DrawOp.Image:
            {
                var img = _images[r.ReadUInt16()];
                int x = S(), y = S(), div = r.ReadByte(), w = 0, h = 0;
                if (div > 1) { w = S(); h = S(); }
                byte[]? remap = r.ReadBoolean() ? r.ReadBytes(32) : null;
                return new DrawCommand { Op = op, Clip = clip, Image = img, X = x, Y = y, Div = div, W = w, H = h, Remap = remap };
            }
            case DrawOp.Solid: return new DrawCommand { Op = op, Clip = clip, Image = _images[r.ReadUInt16()], X = S(), Y = S(), Color = r.ReadByte() };
            case DrawOp.Text:
            {
                var f = _fonts[r.ReadUInt16()];
                int x = S(), y = S();
                byte c = r.ReadByte();
                string t = Encoding.Latin1.GetString(r.ReadBytes(r.ReadUInt16()));
                return new DrawCommand { Op = op, Clip = clip, Font = f, X = x, Y = y, Color = c, Text = t };
            }
            case DrawOp.Line: return new DrawCommand { Op = op, Clip = clip, X = S(), Y = S(), X2 = S(), Y2 = S(), Color = r.ReadByte() };
            case DrawOp.Pixels:
            {
                int x = S(), y = S(), n = r.ReadUInt16();
                return new DrawCommand { Op = op, Clip = clip, X = x, Y = y, Points = [.. Enumerable.Range(0, n).Select(_ => r.ReadInt32())] };
            }
            case DrawOp.Tiled: return new DrawCommand { Op = op, Clip = clip, Image = _images[r.ReadUInt16()], X = S(), Y = S(), W = S(), H = S(), X2 = S(), Y2 = S() };
            case DrawOp.Xor: return new DrawCommand { Op = op, Clip = clip, X = S(), Y = S(), W = S(), H = S(), Color = r.ReadByte() };
            case DrawOp.Copy: return new DrawCommand { Op = op, Clip = clip, Image = _images[r.ReadUInt16()], X = S(), Y = S(), W = S(), H = S(), X2 = S(), Y2 = S() };
            case DrawOp.Magnify:
            {
                int x = S(), y = S(), w = S(), h = S(), sw = r.ReadUInt16(), sh = r.ReadUInt16(), n = r.ReadUInt16();
                var sub = Enumerable.Range(0, n).Select(_ => Command(r)).ToArray();
                return new DrawCommand { Op = op, Clip = clip, X = x, Y = y, W = w, H = h, Sub = new DrawList(sw, sh, sub) };
            }
            default: throw new InvalidDataException($"bad op {op}");
        }
    }
}

public class DrawListProtocolTests
{
    [Fact]
    public void DisplayMessageIsParsed()
    {
        Assert.Equal(new DisplayInput(true), ClientMessageParser.Parse([WireProtocol.Display, 1]));
        Assert.Equal(new DisplayInput(false), ClientMessageParser.Parse([WireProtocol.Display, 0]));
        Assert.Null(ClientMessageParser.Parse([WireProtocol.Display, 7]));
    }

    /// <summary>Enhanced selected on a static screen: the first list is recorded draws, not a raw snapshot of the screen.</summary>
    [RealGameFact]
    public async Task DrawListsSelectedMidSceneAreRecordedNotRaw()
    {
        var factory = new OriginalDataGameFactory(new WebHostSettings(), NullLogger<OriginalDataGameFactory>.Instance);
        await using var s = new GameSession(factory.Create(22050), new WebHostSettings(), NullLogger.Instance, TimeProvider.System);
        s.StepForTest(20);
        s.Enqueue(new DisplayInput(true));
        s.StepForTest(1);
        var list = s.LatestDrawList().List;
        Assert.NotNull(list);
        Assert.True(new PackCoverage().Add(list!, null).RawPixels == 0, PackCoverage.Dump(list!, null));
    }

    /// <summary>Widescreen: a SCREEN request resizes the game before the next tick; frames and draw lists follow.</summary>
    [RealGameFact]
    public async Task ScreenRequestResizesTheSessionScreen()
    {
        var factory = new OriginalDataGameFactory(new WebHostSettings(), NullLogger<OriginalDataGameFactory>.Instance);
        var game = factory.Create(22050);
        await using var s = new GameSession(game, new WebHostSettings(), NullLogger.Instance, TimeProvider.System);
        s.Enqueue(new DisplayInput(true));
        s.StepForTest(4);
        Assert.Equal(320, s.FrameWidth);
        s.Enqueue(new ScreenInput(400));
        s.StepForTest(2);
        Assert.Equal(400, game.Screen.Width);
        Assert.Equal(400, s.FrameWidth);
        var pixels = Array.Empty<byte>();
        s.CopyFrame(ref pixels, new Rgb[32], out int width);
        Assert.Equal(400, width);
        Assert.Equal(game.Screen.Image.Pixels, pixels);
        var list = s.LatestDrawList().List!;
        Assert.Equal(400, list.Width);
        Assert.Equal(game.Screen.Image.Pixels, DrawListReplayer.Replay(list).Pixels);
        s.Enqueue(new ScreenInput(320));
        s.StepForTest(1);
        Assert.Equal(320, s.FrameWidth);
    }

    /// <summary>Encoded, decoded and replayed at 1×, every draw list reproduces the session's frame exactly.</summary>
    [RealGameFact]
    public async Task DrawListsRoundTripToTheExactFrame()
    {
        var factory = new OriginalDataGameFactory(new WebHostSettings(), NullLogger<OriginalDataGameFactory>.Instance);
        var game = factory.Create(22050);
        await using var s = new GameSession(game, new WebHostSettings(), NullLogger.Instance, TimeProvider.System);
        var assets = GameAssets.Open(GameDataLocator.Locate(null)!);
        var decoder = new DrawListDecoder(key =>
        {
            var parts = key["font:".Length..].Split('/');
            return assets.Font(parts[0], int.Parse(parts[1]));
        });
        var encoder = new DrawListEncoder(s.BakedPalette);
        s.Enqueue(new DisplayInput(true));
        long lastVersion = -1;
        int checkedFrames = 0, reuseBytes = 0, firstBytes = 0;
        int[] keys = [GameKeys.Enter, '2', GameKeys.Enter, GameKeys.Enter, GameKeys.Enter, GameKeys.Down, GameKeys.Up, GameKeys.Escape];
        for (int step = 0; step < 60; step++)
        {
            if (step % 6 == 5 && step / 6 < keys.Length) s.Enqueue(new ActionInput(keys[step / 6]));
            s.StepForTest(2);
            var (list, version) = s.LatestDrawList();
            Assert.NotNull(list);
            if (version == lastVersion) continue;
            lastVersion = version;
            var msg = encoder.Encode(list!);
            if (checkedFrames == 0) firstBytes = msg.Length;
            else reuseBytes = Math.Max(reuseBytes, msg.Length);
            var decoded = decoder.Decode(msg);
            var replay = DrawListReplayer.Replay(decoded);
            Assert.Equal(game.Screen.Image.Pixels, replay.Pixels);
            Assert.Equal(game.Palette.Colors, decoded.Palette!.Colors);
            checkedFrames++;
        }
        Assert.True(checkedFrames >= 5, $"{checkedFrames} frames");
        Assert.Contains(decoder.Keys.Values, k => k.StartsWith("pik:", StringComparison.OrdinalIgnoreCase));
        // After the reset, a reset re-sends every definition.
        encoder.Reset();
        var again = new DrawListDecoder(key => assets.Font(key[5..].Split('/')[0], int.Parse(key.Split('/')[1])));
        Assert.Equal(game.Screen.Image.Pixels, DrawListReplayer.Replay(again.Decode(encoder.Encode(s.LatestDrawList().List!))).Pixels);
    }

    [Fact]
    public async Task ServesOnlyManifestFilesOfTheHdPack()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "hdpack-endpoint-test");
        Directory.CreateDirectory(Path.Combine(dir, "img"));
        File.WriteAllText(Path.Combine(dir, "manifest.json"),
            """{"format":1,"scale":4,"entries":{"pik:Title":{"file":"img/title.png","remap":null},"sheet:Icons/1":{"file":"img/i1.png","svg":"svg/i1.svg"},"bad":{"file":"../secret.png"}}}""");
        File.WriteAllBytes(Path.Combine(dir, "img", "title.png"), [0x89, 0x50, 0x4E, 0x47]);
        File.WriteAllBytes(Path.Combine(dir, "img", "other.png"), [1]);
        Directory.CreateDirectory(Path.Combine(dir, "svg"));
        File.WriteAllText(Path.Combine(dir, "svg", "i1.svg"), "<svg xmlns='http://www.w3.org/2000/svg'/>");
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureTestServices(sv =>
        {
            sv.AddSingleton<IGameFactory>(new FakeGameFactory());
            sv.AddSingleton(new WebHostSettings { HdPackPath = dir, SaveDirectory = Path.Combine(dir, "saves") });
        }));
        var http = host.CreateClient();
        var m = await http.GetAsync("/hdpack/manifest.json");
        Assert.Equal(HttpStatusCode.OK, m.StatusCode);
        var png = await http.GetAsync("/hdpack/img/title.png");
        Assert.Equal(HttpStatusCode.OK, png.StatusCode);
        Assert.Equal("image/png", png.Content.Headers.ContentType?.MediaType);
        Assert.Contains("max-age", png.Headers.CacheControl?.ToString());
        var svg = await http.GetAsync("/hdpack/svg/i1.svg");
        Assert.Equal(HttpStatusCode.OK, svg.StatusCode);
        Assert.Equal("image/svg+xml", svg.Content.Headers.ContentType?.MediaType);
        Assert.Contains("sandbox", svg.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/hdpack/img/other.png")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/hdpack/../secret.png")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/hdpack/manifest.lock")).StatusCode);
    }
}
