using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Rendering;
using Colonization.Game.Tests.Ui;
using Xunit;

namespace Colonization.Game.Tests.Engine;

/// <summary>The reference HD renderer (docs/ENHANCED.md B): pack lookup, colour model, fallbacks and fonts.</summary>
public class HdRendererTests
{
    private static readonly Lazy<HdPack> TestPack = new(() =>
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "hd-test-pack");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        TestPackGenerator.Generate(UiData.Assets, dir, 4, ["sheet:Terrain.ss/", "sheet:Icons.ss/", "ui:toolicon/", "pik:Title", "font:"]);
        return HdPack.Load(dir);
    });

    private static HdRenderer Renderer(HdPack? pack) => new(pack, f => UiData.Assets.Palette(f));

    private static uint Rgba(byte[] hd, int w, int x, int y) => BitConverter.ToUInt32(hd, (y * w + x) * 4);

    private static uint Pixel(Rgb c) => c.R | (uint)c.G << 8 | (uint)c.B << 16 | 0xFF000000;

    private static DrawList Record(Palette palette, Action<Surface> draw)
    {
        var s = new Surface(Surface.ScreenWidth, Surface.ScreenHeight);
        s.EnableRecording();
        using (Surface.BeginRecordingScope()) draw(s);
        var list = s.CaptureDrawList(repair: false)!;
        DrawListVerifier.Check(list, s);
        list.Palette = palette;
        return list;
    }

    /// <summary>The unit outline idiom (four ±1 silhouettes, then the sprite) becomes one smooth HD outline.</summary>
    [UiDataFact]
    public void SpriteOutlinesAreDrawnAsSmoothDilations()
    {
        var a = UiData.Assets;
        var pal = a.Palette("Icons.ss");
        var f = a.Sheet("Icons").Frames[101];
        var list = Record(pal, s =>
        {
            s.FillRect(0, 0, 320, 200, 3);
            foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) }) s.BlitSolid(f.Image, 50 + f.X + dx, 50 + f.Y + dy, 0);
            s.DrawFrame(f, 50, 50);
        });
        Assert.True(HdRenderer.OutlineAt(list.Commands, 1, list.Commands.Count));
        int Partial(byte[] hd)
        {
            int n = 0;
            uint bg = Pixel(pal[3]), black = Pixel(pal[0]);
            for (int y = 180; y < 320; y++)
                for (int x = 180; x < 320; x++)
                {
                    // Outside the sprite box only the outline (black over the background) can be drawn.
                    if (x >= (50 + f.X) * 4 && x < (50 + f.X + f.Image.Width) * 4 && y >= (50 + f.Y) * 4 && y < (50 + f.Y + f.Image.Height) * 4) continue;
                    uint c = Rgba(hd, 1280, x, y);
                    if (c != bg && c != black) n++;
                }
            return n;
        }
        Assert.Equal(0, Partial(Renderer(null).Render(list)));
        Assert.True(Partial(Renderer(TestPack.Value).Render(list)) > 10, "anti-aliased outline edge expected");
    }

    /// <summary>With nearest-neighbour pack entries and the baked palette, HD output = nearest upscale of the 1× frame.</summary>
    [UiDataFact]
    public void NearestPackReproducesTheUpscaledFrame()
    {
        var a = UiData.Assets;
        var pal = a.Palette("Terrain.ss");
        var terrain = a.Sheet("Terrain");
        var list = Record(pal, s =>
        {
            s.FillRect(0, 0, 320, 200, 3);
            for (int i = 2; i < 12; i++) s.DrawFrame(terrain.Frames[i], i * 17, 10);
            s.DrawFrame(terrain.Frames[20], 40, 40);
            s.BlitReduced(terrain.Frames[3].Image, 100, 100, 2, 8, 8);
            s.SetPixel(5, 199, 9);
            a.Font("fonttiny", 8).Draw(s, "Hello", 60, 80, 1);
        });
        var r = Renderer(null);
        var expect = r.Render(list);
        var image = DrawListReplayer.Replay(list);
        for (int y = 0; y < 800; y += 3)
            for (int x = 0; x < 1280; x += 3)
                Assert.Equal(Pixel(pal[image[x / 4, y / 4]]), Rgba(expect, 1280, x, y));

        var hd = Renderer(TestPack.Value);
        var withPack = hd.Render(new DrawList(list.Width, list.Height, [.. list.Commands.Where(c => c.Op != DrawOp.Text && c.Div == 1)]) { Palette = pal });
        // (Reductions are box-filtered at HD, deliberately unlike the 1× point sampling, so they are left out here.)
        Assert.True(hd.PackHits >= 11, $"{hd.PackHits} pack hits");
        var noText = DrawListReplayer.Replay(new DrawList(list.Width, list.Height, [.. list.Commands.Where(c => c.Op != DrawOp.Text && c.Div == 1)]));
        for (int y = 0; y < 800; y += 2)
            for (int x = 0; x < 1280; x += 2)
                Assert.Equal(Pixel(pal[noText[x / 4, y / 4]]), Rgba(withPack, 1280, x, y));
    }

    [UiDataFact]
    public void MarkedEntriesShowHdDetail()
    {
        var a = UiData.Assets;
        var pal = a.Palette("Terrain.ss");
        var list = Record(pal, s => s.DrawFrame(a.Sheet("Terrain").Frames[0], 0, 0));
        var hd = Renderer(TestPack.Value).Render(list);
        var colours = new HashSet<uint>();
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++) colours.Add(Rgba(hd, 1280, x, y));
        Assert.True(colours.Count > 1, "a marked entry has sub-pixel detail");
    }

    /// <summary>Remap layers recolour with the current remap table; palette changes shift baked colours.</summary>
    [UiDataFact]
    public void RemapAndPaletteChangesRecolourHdEntries()
    {
        var a = UiData.Assets;
        var icon = a.ToolIcons(1)[3];
        var basePal = a.Palette("ToolIcons.dat");
        var remap = Enumerable.Range(0, 32).Select(i => (byte)((i + 5) % 32)).ToArray();
        var list = Record(basePal, s => s.Blit(icon, 10, 10, remap));
        var hd = Renderer(TestPack.Value).Render(list);
        var img = DrawListReplayer.Replay(list);
        for (int y = 0; y < icon.Height; y++)
            for (int x = 0; x < icon.Width; x++)
                AssertClose(basePal[img[10 + x, 10 + y]], Rgba(hd, 1280, (10 + x) * 4 + 1, (10 + y) * 4 + 1), 12);

        // A palette that differs from the baked one: each baked colour moves to its index's current colour.
        var shifted = new Palette("shifted", [.. Enumerable.Range(0, 32).Select(i => new Rgb((byte)(255 - basePal[i].R), basePal[i].B, basePal[i].G))]);
        var terrain = a.Sheet("Terrain").Frames[5];
        var tl = Record(a.Palette("Terrain.ss"), s => s.DrawFrame(terrain, 0, 0));
        tl.Palette = shifted;
        var out2 = Renderer(TestPack.Value).Render(tl);
        var ti = DrawListReplayer.Replay(tl);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                AssertClose(shifted[ti[x, y]], Rgba(out2, 1280, x * 4 + 2, y * 4 + 2), 6);
    }

    private static void AssertClose(Rgb e, uint got, int tol)
    {
        int r = (int)(got & 0xFF), g = (int)(got >> 8 & 0xFF), b = (int)(got >> 16 & 0xFF);
        Assert.True(Math.Abs(r - e.R) <= tol && Math.Abs(g - e.G) <= tol && Math.Abs(b - e.B) <= tol, $"expected {e}, got #{r:X2}{g:X2}{b:X2}");
    }

    /// <summary>Glyph atlases and vector fonts are positioned like the bitmap glyphs (same coverage, roughly).</summary>
    [UiDataFact]
    public void HdTextCoversTheBitmapGlyphs()
    {
        var a = UiData.Assets;
        var font = a.Font("fonttiny", 8);
        var pal = a.Palette("Terrain.ss");
        const string text = "Colonization 1492";
        var list = Record(pal, s => { s.FillRect(0, 0, 320, 200, 0); font.Draw(s, text, 20, 30, 1); });
        var bitmap = DrawListReplayer.Replay(list);
        double Overlap(byte[] hd)
        {
            int both = 0, any = 0;
            for (int y = 25 * 4; y < 45 * 4; y++)
                for (int x = 15 * 4; x < 140 * 4; x++)
                {
                    bool on1 = bitmap[x / 4, y / 4] == 1;
                    uint c = Rgba(hd, 1280, x, y);
                    bool on2 = (c & 0xFFFFFF) != (Pixel(pal[0]) & 0xFFFFFF);
                    if (on1 && on2) both++;
                    if (on1 || on2) any++;
                }
            return (double)both / any;
        }
        Assert.True(Overlap(Renderer(TestPack.Value).Render(list)) > 0.8);

        string? ttfDir = FindVectorFonts();
        if (ttfDir == null) return;
        string dir = Path.Combine(AppContext.BaseDirectory, "hd-ttf-pack");
        Directory.CreateDirectory(Path.Combine(dir, "fonts"));
        File.Copy(Path.Combine(ttfDir, "fonttiny-8.ttf"), Path.Combine(dir, "fonts", "fonttiny-8.ttf"), true);
        File.WriteAllText(Path.Combine(dir, "manifest.json"),
            """{"format":1,"scale":4,"entries":{"font:fonttiny/8":{"file":"fonts/fonttiny-8.ttf","kind":"ttf","em":8}}}""");
        var r = Renderer(HdPack.Load(dir));
        Assert.True(Overlap(r.Render(list)) > 0.6);
    }

    private static string? FindVectorFonts()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "tests", "Colonization.Enhance.Tests", "bin", "Debug", "net11.0", "vector-test-pack", "fonts");
            if (File.Exists(Path.Combine(p, "fonttiny-8.ttf"))) return p;
        }
        return null;
    }

    private static readonly Lazy<HdPack> TestPack8 = new(() =>
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "hd-test-pack-8");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        TestPackGenerator.Generate(UiData.Assets, dir, 8, ["sheet:Terrain.ss/"]);
        return HdPack.Load(dir);
    });

    private static DrawList TerrainScene(GameAssets a, Palette pal) => Record(pal, s =>
    {
        s.FillRect(0, 0, 320, 200, 3);
        var terrain = a.Sheet("Terrain");
        // Tiles at odd positions: their edges fall between output pixels at fractional scales.
        for (int i = 0; i < 12; i++) s.DrawFrame(terrain.Frames[2 + i % 6], 3 + i * 16, 7);
        for (int i = 0; i < 12; i++) s.DrawFrame(terrain.Frames[2 + i % 6], 3 + i * 16, 23);
    });

    /// <summary>Any output scale: fractional sizes, no gaps between adjacent tiles, interiors keep their colours.</summary>
    [UiDataFact]
    public void FractionalScalesTileWithoutGaps()
    {
        var a = UiData.Assets;
        var pal = a.Palette("Terrain.ss");
        var list = TerrainScene(a, pal);
        var image = DrawListReplayer.Replay(list);
        uint bg = Pixel(pal[3]);
        foreach (var pack in new HdPack?[] { null, TestPack.Value })
            foreach (double scale in new[] { 4.8, 6.5, 2.3, 10.8 })
            {
                var r = new HdRenderer(pack, f => a.Palette(f), scale);
                var (w, h) = r.OutputSize(list);
                Assert.Equal(((int)Math.Round(320 * scale), (int)Math.Round(200 * scale)), (w, h));
                var hd = r.Render(list);
                // The tile band (original rows 7..38, columns 3..194) is fully covered by tiles.
                int y0 = (int)Math.Ceiling(7 * scale), y1 = (int)Math.Floor(39 * scale), x0 = (int)Math.Ceiling(3 * scale), x1 = (int)Math.Floor(195 * scale);
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                        if (image[(int)((x + 0.5) / scale), (int)((y + 0.5) / scale)] != 3)
                            Assert.True(Rgba(hd, w, x, y) != bg || pal[3] == pal[image[(int)((x + 0.5) / scale), (int)((y + 0.5) / scale)]],
                                $"gap at {x},{y} (scale {scale}, pack {pack != null})");
                // Centres of original pixels inside uniform 3×3 neighbourhoods keep the exact colour.
                for (int oy = 8; oy < 38; oy += 3)
                    for (int ox = 4; ox < 194; ox += 3)
                    {
                        byte p = image[ox, oy];
                        bool uniform = true;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++) uniform &= image[ox + dx, oy + dy] == p;
                        if (!uniform) continue;
                        AssertClose(pal[p], Rgba(hd, w, (int)((ox + 0.5) * scale), (int)((oy + 0.5) * scale)), pack == null ? 0 : 3);
                    }
            }
    }

    /// <summary>A generated image marked smooth (the widescreen backdrop) is drawn de-dithered, not as sharp dither dots.</summary>
    [UiDataFact]
    public void SmoothImagesAreDeDithered()
    {
        var pal = UiData.Assets.Palette("Terrain.ss");
        var img = new IndexedImage(40, 40);
        for (int y = 0; y < 40; y++)
            for (int x = 0; x < 40; x++) img.Pixels[y * 40 + x] = (byte)(((x ^ y) & 1) == 0 ? 1 : 2);
        AssetTags.MarkSmooth(img);
        var list = Record(pal, s => s.Blit(img, 100, 50));
        var r = new HdRenderer(null, f => UiData.Assets.Palette(f), 4.8);
        var (w, _) = r.OutputSize(list);
        var hd = r.Render(list);
        var mid = new Rgb((byte)((pal[1].R + pal[2].R) / 2), (byte)((pal[1].G + pal[2].G) / 2), (byte)((pal[1].B + pal[2].B) / 2));
        for (int y = (int)(55 * 4.8); y < (int)(85 * 4.8); y += 3)
            for (int x = (int)(105 * 4.8); x < (int)(135 * 4.8); x += 3)
                AssertClose(mid, Rgba(hd, w, x, y), 2);
        Assert.Equal(CoverageKind.Generated, new PackCoverage().Add(list, null).Entries.Single().Kind);
    }

    /// <summary>A pack of another scale (8×) is area-filtered down: with nearest entries it reproduces the 4× frame.</summary>
    [UiDataFact]
    public void PacksOfAnyScaleAreResampled()
    {
        var a = UiData.Assets;
        var pal = a.Palette("Terrain.ss");
        var list = TerrainScene(a, pal);
        Assert.Equal(8, TestPack8.Value.Scale);
        var r = new HdRenderer(TestPack8.Value, f => a.Palette(f), 4);
        var hd = r.Render(list);
        Assert.True(r.PackHits >= 24, $"{r.PackHits} pack hits");
        var image = DrawListReplayer.Replay(list);
        for (int y = 0; y < 200; y++)
            for (int x = 0; x < 1280; x += 3)
                Assert.Equal(Pixel(pal[image[x / 4, y / 4]]), Rgba(hd, 1280, x, y));
    }

    /// <summary>Vector entries: the SVG subset (clip path, evenodd fills, thin same-colour strokes) rasterizes anti-aliased.</summary>
    [Fact]
    public void SvgEntriesRasterizeAtAnySize()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 4 2" width="4" height="2">
            <clipPath id="s"><path clip-rule="evenodd" d="M0 0L3 0L3 2L0 2Z"/></clipPath>
            <g clip-path="url(#s)" stroke-width="0.25" stroke-linejoin="round" fill-rule="evenodd">
            <path fill="#CC1100" stroke="#CC1100" d="M0 0L4 0L4 2L0 2Z M1 0.5Q1.5 0.5 2 0.5L2 1.5L1 1.5Z"/>
            </g></svg>
            """;
        var v = SvgRaster.Parse(svg)!;
        Assert.Equal((4f, 2f), (v.Width, v.Height));
        foreach (int k in new[] { 4, 7, 16 })
        {
            var px = v.Render(4 * k, 2 * k);
            uint At(double x, double y) => BitConverter.ToUInt32(px, ((int)(y * k) * 4 * k + (int)(x * k)) * 4);
            Assert.Equal(0xFF0011CCu, At(0.4, 0.2));       // filled
            Assert.Equal(0u, At(1.5, 1.0) >> 24);          // evenodd hole
            Assert.Equal(0u, At(3.6, 1.0) >> 24);          // clipped away
            var edge = At(2.99, 1.0) >> 24;                 // anti-aliased clip edge (or fully inside at small sizes)
            Assert.True(edge > 0);
        }
        Assert.Null(SvgRaster.Parse("<svg viewBox='0 0 1 1'><path d='M0 0 A1 1 0 0 1 1 1Z' fill='#fff'/></svg>"));
    }

    [UiDataFact]
    public void PackLookupIsCaseInsensitiveAndMissingFilesFallBack()
    {
        var pack = TestPack.Value;
        Assert.NotNull(pack.Image("SHEET:terrain.SS/2"));
        Assert.Null(pack.Image("sheet:Nope.ss/0"));
        Assert.NotNull(pack.Font("font:fonttiny/8")?.Atlas);
    }
}
