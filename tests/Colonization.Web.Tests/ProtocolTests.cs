using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Web.Protocol;

namespace Colonization.Web.Tests;

public class ProtocolTests
{
    /// <summary>Applies a FRAME message to a framebuffer exactly as wwwroot/js/protocol.js + renderer.js do.</summary>
    internal static (uint Seq, bool Keyframe, Rgb[]? Palette) ApplyFrame(byte[] msg, byte[] screen, int width = 320)
    {
        int p = 1;
        byte flags = msg[p++];
        uint seq = BinaryPrimitives.ReadUInt32LittleEndian(msg.AsSpan(p));
        p += 4;
        Rgb[]? pal = null;
        if ((flags & 2) != 0)
        {
            pal = new Rgb[32];
            for (int i = 0; i < 32; i++) pal[i] = new Rgb(msg[p + i * 3], msg[p + i * 3 + 1], msg[p + i * 3 + 2]);
            p += 96;
        }
        var enc = (FrameEncoding)msg[p++];
        int count = BinaryPrimitives.ReadUInt16LittleEndian(msg.AsSpan(p));
        p += 2;
        var rects = new List<(int X, int Y, int W, int H)>();
        for (int i = 0; i < count; i++, p += 8)
            rects.Add((BinaryPrimitives.ReadUInt16LittleEndian(msg.AsSpan(p)), BinaryPrimitives.ReadUInt16LittleEndian(msg.AsSpan(p + 2)),
                BinaryPrimitives.ReadUInt16LittleEndian(msg.AsSpan(p + 4)), BinaryPrimitives.ReadUInt16LittleEndian(msg.AsSpan(p + 6))));
        int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(msg.AsSpan(p));
        p += 4;
        Assert.Equal(msg.Length, p + len);
        int area = rects.Sum(r => r.W * r.H);
        byte[] pixels = enc switch
        {
            FrameEncoding.Raw => msg.AsSpan(p, len).ToArray(),
            FrameEncoding.Rle => Rle.Decode(msg.AsSpan(p, len), area),
            FrameEncoding.Deflate => Inflate(msg.AsSpan(p, len).ToArray()),
            _ => throw new InvalidDataException(),
        };
        Assert.Equal(area, pixels.Length);
        int o = 0;
        foreach (var r in rects)
            for (int y = r.Y; y < r.Y + r.H; y++, o += r.W)
                pixels.AsSpan(o, r.W).CopyTo(screen.AsSpan(y * width + r.X));
        return (seq, (flags & 1) != 0, pal);
    }

    private static byte[] Inflate(byte[] data)
    {
        using var z = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        using var o = new MemoryStream();
        z.CopyTo(o);
        return o.ToArray();
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 5 })]
    [InlineData(new byte[] { 1, 1 })]
    [InlineData(new byte[] { 1, 1, 1 })]
    [InlineData(new byte[] { 1, 2, 3, 3, 3, 3, 4, 4, 5 })]
    public void RleRoundTrips(byte[] data)
    {
        using var ms = new MemoryStream();
        Rle.Encode(data, ms);
        Assert.Equal(data, Rle.Decode(ms.ToArray(), data.Length));
    }

    [Fact]
    public void RleRoundTripsLongAndRandomRuns()
    {
        var rng = new Random(1);
        var data = new byte[64000];
        for (int i = 0; i < data.Length;)
        {
            int run = rng.Next(1, rng.Next(2) == 0 ? 4 : 400);
            byte v = (byte)rng.Next(32);
            for (int j = 0; j < run && i < data.Length; j++) data[i++] = rng.Next(3) == 0 ? (byte)rng.Next(32) : v;
        }
        using var ms = new MemoryStream();
        Rle.Encode(data, ms);
        Assert.Equal(data, Rle.Decode(ms.ToArray(), data.Length));
        Assert.True(ms.Length < data.Length);
    }

    [Fact]
    public void AdpcmTracksSignalAndPacketsDecodeIndependently()
    {
        var enc = new ImaAdpcm(2);
        var all = new List<short>();
        var decoded = new List<short>();
        for (int packet = 0; packet < 4; packet++)
        {
            var pcm = new short[882 * 2];
            for (int i = 0; i < 882; i++)
            {
                int t = packet * 882 + i;
                pcm[i * 2] = (short)(Math.Sin(t * 0.03) * 12000);
                pcm[i * 2 + 1] = (short)(Math.Sin(t * 0.011) * 6000);
            }
            var buf = new byte[enc.EncodedSize(882)];
            Assert.Equal(buf.Length, enc.Encode(pcm, buf));
            all.AddRange(pcm);
            decoded.AddRange(ImaAdpcm.Decode(buf, 2, 882));
        }
        double err = all.Zip(decoded, (a, b) => Math.Abs(a - b)).Average();
        Assert.True(err < 300, $"mean error {err}");
    }

    [Theory]
    [InlineData(FrameEncoding.Raw)]
    [InlineData(FrameEncoding.Rle)]
    [InlineData(FrameEncoding.Deflate)]
    public void FrameDiffsReproduceTheScreen(FrameEncoding encoding)
    {
        var enc = new FrameEncoder(encoding);
        var pal = Enumerable.Range(0, 32).Select(i => new Rgb((byte)i, 0, 0)).ToArray();
        var src = new byte[64000];
        var client = new byte[64000];
        var rng = new Random(2);

        var first = enc.Encode(src, pal)!;
        var (seq, key, p) = ApplyFrame(first, client);
        Assert.True(key);
        Assert.NotNull(p);
        Assert.Equal(1u, seq);
        Assert.Null(enc.Encode(src, pal));

        for (int step = 0; step < 30; step++)
        {
            int x = rng.Next(300), y = rng.Next(180);
            for (int i = 0; i < rng.Next(1, 200); i++) src[(y + i / 20) * 320 + x + i % 20] = (byte)rng.Next(32);
            if (step % 10 == 9) src.AsSpan(0, 40000).Fill((byte)step); // big change → full frame
            var msg = enc.Encode(src, pal);
            if (msg == null) continue;
            var r = ApplyFrame(msg, client);
            Assert.False(r.Keyframe);
            Assert.Null(r.Palette);
            Assert.Equal(src, client);
        }

        pal[3] = new Rgb(9, 9, 9);
        var palOnly = ApplyFrame(enc.Encode(src, pal)!, client);
        Assert.Equal(new Rgb(9, 9, 9), palOnly.Palette![3]);

        enc.Reset();
        Assert.True(ApplyFrame(enc.Encode(src, pal)!, client).Keyframe);
    }

    [Fact]
    public void WidescreenFramesKeyframeOnResizeAndDiffAtTheNewWidth()
    {
        var enc = new FrameEncoder(FrameEncoding.Deflate);
        var pal = Enumerable.Range(0, 32).Select(i => new Rgb((byte)i, 0, 0)).ToArray();
        Assert.True(ApplyFrame(enc.Encode(new byte[64000], pal)!, new byte[64000]).Keyframe);

        const int w = 400;
        var src = new byte[w * 200];
        var client = new byte[w * 200];
        src[199 * w + 399] = 7;
        var key = enc.Encode(src, w, pal)!;
        Assert.True(ApplyFrame(key, client, w).Keyframe);
        Assert.Equal(src, client);
        // A keyframe is one full-screen rectangle: it carries the new size.
        Assert.Equal(w, BinaryPrimitives.ReadUInt16LittleEndian(key.AsSpan(1 + 1 + 4 + 96 + 1 + 2 + 4)));

        src[100 * w + 350] = 3;
        var diff = enc.Encode(src, w, pal)!;
        Assert.False(ApplyFrame(diff, client, w).Keyframe);
        Assert.Equal(src, client);
    }

    [Fact]
    public void DirtyRectsCoverChangesTightly()
    {
        var a = new byte[64000];
        var b = (byte[])a.Clone();
        b[10 * 320 + 5] = 1;
        b[12 * 320 + 9] = 1;
        b[150 * 320 + 300] = 1;
        var rects = FrameEncoder.DirtyRects(a, b);
        Assert.Equal(2, rects.Count);
        Assert.Equal((5, 10, 5, 3), (rects[0].X, rects[0].Y, rects[0].W, rects[0].H));
        Assert.Equal((300, 150, 1, 1), (rects[1].X, rects[1].Y, rects[1].W, rects[1].H));
    }

    [Fact]
    public void ParsesClientMessages()
    {
        Assert.Equal(new PointerInput(PointerAction.Down, PointerKind.Touch, MouseButtons.Right, 319, 5),
            ClientMessageParser.Parse([0x10, 1, 1, 1, 0x3F, 0x01, 5, 0]));
        var key = Encoding.UTF8.GetBytes("KeyAa");
        Assert.Equal(new KeyInput(true, false, InputModifiers.Shift, "KeyA", "a", true),
            ClientMessageParser.Parse([0x11, 1, 2, 1, 4, .. key]));
        Assert.Equal(new TextInput("Été"), ClientMessageParser.Parse([0x12, .. Encoding.UTF8.GetBytes("Été")]));
        Assert.Equal(new ZoomInput(-2), ClientMessageParser.Parse([0x13, 0xFE]));
        Assert.Equal(new ScreenInput(400), ClientMessageParser.Parse([0x1A, 0x90, 0x01]));
        Assert.Equal(new ScreenInput(WideScreen.MaxWidth), ClientMessageParser.Parse([0x1A, 0xFF, 0x7F]));
        Assert.Equal(new ScreenInput(320), ClientMessageParser.Parse([0x1A, 0, 0]));
        Assert.Equal(new PointerInput(PointerAction.Move, PointerKind.Mouse, MouseButtons.Left, 420, 5),
            ClientMessageParser.Parse([0x10, 0, 0, 0, 0xA4, 0x01, 5, 0]));
        Assert.Equal(new ActionInput(GameKeys.Menu), ClientMessageParser.Parse([0x17, 0x00, 0x02]));
        Assert.Equal(new AckInput(258), ClientMessageParser.Parse([0x14, 2, 1, 0, 0]));
        Assert.Null(ClientMessageParser.Parse([0x10, 1]));
        Assert.Null(ClientMessageParser.Parse([0x99]));
        Assert.Null(ClientMessageParser.Parse([0x17, 0, 0]));
        Assert.Equal(new ChoiceInput(7, 0x01020304), ClientMessageParser.Parse([0x18, 7, 4, 3, 2, 1]));
        // Choice keys only come with the list they refer to.
        Assert.Null(ClientMessageParser.Parse([0x17, 0x05, 0x03]));
    }

    [Theory]
    [InlineData("Numpad8", "ArrowUp", '8')]
    [InlineData("Numpad8", "8", '8')]
    [InlineData("KeyA", "a", 'a')]
    [InlineData("KeyA", "A", 'A')]
    [InlineData("Enter", "Enter", GameKeys.Enter)]
    [InlineData("ArrowUp", "ArrowUp", GameKeys.Up)]
    [InlineData("F1", "F1", GameKeys.F1)]
    [InlineData("F10", "F10", GameKeys.F10)]
    [InlineData("Space", " ", ' ')]
    [InlineData("ShiftLeft", "Shift", 0)]
    [InlineData("Backspace", "Unidentified", GameKeys.Backspace)]
    public void MapsDomKeys(string code, string key, int expected) => Assert.Equal(expected, KeyMap.ToGameKey(code, key));
}
