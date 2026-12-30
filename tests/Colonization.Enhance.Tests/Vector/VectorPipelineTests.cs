using System.Diagnostics;
using System.Xml.Linq;
using Colonization.Formats;
using Colonization.Formats.Graphics;

namespace Colonization.Enhance.Tests.Vector;

/// <summary>Runs only when the original archive and a Python with the vector tool requirements are available.</summary>
public sealed class VectorFactAttribute : FactAttribute
{
    public VectorFactAttribute()
    {
        if (VectorPackFixture.SkipReason != null) Skip = VectorPackFixture.SkipReason;
    }
}

/// <summary>Runs the vector pipeline once (a few Icons.ss frames, tool icons set 1, all fonts) into a pack under the test output dir.</summary>
public sealed class VectorPackFixture
{
    public const int Scale = 8;
    public static readonly int[] IconFrames = [0, 18, 22, 30, 55, 67, 113, 123, 124];

    private static readonly string? Lha = Locate("Colonization_v1.1_AGA_0452.lha", Environment.GetEnvironmentVariable("COLONIZATION_LHA"));
    private static readonly string? Tools = Locate("tools/enhance", null);
    private static readonly string? Python = Tools == null ? null : FindPython(Tools);
    public static string? SkipReason =>
        Lha == null ? "Colonization_v1.1_AGA_0452.lha not found (set COLONIZATION_LHA)."
        : Python == null ? "No Python with resvg_py, fontTools and Pillow (set COLONIZATION_ENHANCE_PYTHON)." : null;
    public string PackDir { get; } = Path.Combine(AppContext.BaseDirectory, "vector-test-pack");
    public GameDataSource Data { get; } = null!;
    public PaletteResolver Palettes { get; } = null!;
    public PackManifest Manifest { get; } = null!;
    public IReadOnlyList<AssetRef> Assets { get; } = [];

    private static readonly object EnvLock = new();

    public VectorPackFixture()
    {
        if (SkipReason != null) return;
        Data = GameDataSource.Open(Lha!);
        Palettes = new PaletteResolver(Data);
        if (Directory.Exists(PackDir)) Directory.Delete(PackDir, true);
        Directory.CreateDirectory(PackDir);
        Manifest = PackManifest.Open(PackDir, Scale);
        Assets = [.. AssetCatalog.Enumerate(Data).Where(a =>
            a.Key.StartsWith("font:", StringComparison.Ordinal) ||
            a.Key.StartsWith("ui:toolicon/1/", StringComparison.Ordinal) ||
            a.Key.StartsWith("sheet:Icons.ss/", StringComparison.OrdinalIgnoreCase) && IconFrames.Contains(a.Frame))];
        var ctx = new EnhanceContext
        {
            Data = Data, Palettes = Palettes, PackDir = PackDir, Scale = Scale, Manifest = Manifest,
            CacheDir = Path.Combine(AppContext.BaseDirectory, "vector-test-cache"), ToolsDir = Tools!, Log = TextWriter.Null,
        };
        lock (EnvLock)
        {
            string? old = Environment.GetEnvironmentVariable("COLONIZATION_ENHANCE_PYTHON");
            Environment.SetEnvironmentVariable("COLONIZATION_ENHANCE_PYTHON", Python);
            try { new Colonization.Enhance.Vector.VectorPipeline().Build(ctx, Assets); }
            finally { Environment.SetEnvironmentVariable("COLONIZATION_ENHANCE_PYTHON", old); }
        }
    }

    private static string? Locate(string rel, string? env)
    {
        if (env != null && File.Exists(env)) return env;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, rel);
            if (File.Exists(p) || Directory.Exists(p)) return p;
        }
        return null;
    }

    private static string? FindPython(string tools)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string bin = OperatingSystem.IsWindows() ? Path.Combine("Scripts", "python.exe") : Path.Combine("bin", "python");
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("COLONIZATION_ENHANCE_PYTHON"),
            Path.Combine(tools, "vector", ".venv", bin),
            Path.Combine(Environment.GetEnvironmentVariable("COLONIZATION_ENHANCE_CACHE") ?? Path.Combine(home, ".cache", "colonization-enhance"), "venv", bin),
        };
        foreach (var c in candidates)
            if (!string.IsNullOrEmpty(c) && File.Exists(c) && CanImport(c)) return c;
        return null;
    }

    private static bool CanImport(string python)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(python, ["-c", "import resvg_py, fontTools, PIL"])
                { RedirectStandardError = true, RedirectStandardOutput = true })!;
            p.WaitForExit(30000);
            return p.HasExited && p.ExitCode == 0;
        }
        catch (Exception) { return false; }
    }
}

public sealed class VectorPipelineTests(VectorPackFixture pack) : IClassFixture<VectorPackFixture>
{
    private static readonly HashSet<int> RemapValues = [0, 1, 2, 3, 17, 18, 19, 255];

    private IEnumerable<(AssetRef Asset, IndexedImage Image, Palette Palette)> Images()
    {
        var icons = SpriteSheet.Parse("Icons.ss", pack.Data.Read(pack.Assets.First(a => a.Kind == AssetKind.SheetFrame).SourceFile));
        var tools = ToolIcons.Parse(pack.Data.Read(pack.Assets.First(a => a.Kind == AssetKind.Ui).SourceFile));
        foreach (var a in pack.Assets)
        {
            if (a.Kind == AssetKind.SheetFrame) yield return (a, icons.Frames[a.Frame].Image, pack.Palettes.ForAsset(a.FileName));
            else if (a.Kind == AssetKind.Ui) yield return (a, tools[a.Frame], pack.Palettes.Viceroy);
        }
    }

    [VectorFact]
    public void Every_requested_asset_has_a_manifest_entry_with_existing_files()
    {
        foreach (var a in pack.Assets)
        {
            var e = pack.Manifest.Get(a.Key);
            Assert.True(e != null, $"{a.Key} missing from manifest");
            Assert.StartsWith("vector-", e!.Method);
            Assert.NotNull(e.InputHash);
            foreach (var rel in new[] { e.File, e.Svg, e.Remap })
                if (rel != null) Assert.True(File.Exists(Path.Combine(pack.PackDir, rel)), $"{a.Key}: {rel} missing");
            Assert.NotNull(e.Svg);
        }
    }

    [VectorFact]
    public void Svg_is_valid_and_registered_to_the_original_frame_box()
    {
        foreach (var (a, img, _) in Images())
        {
            var e = pack.Manifest.Get(a.Key)!;
            var svg = XDocument.Load(Path.Combine(pack.PackDir, e.Svg!)).Root!;
            Assert.Equal("svg", svg.Name.LocalName);
            Assert.Equal($"0 0 {img.Width} {img.Height}", (string?)svg.Attribute("viewBox"));
            var png = PngImage.Load(Path.Combine(pack.PackDir, e.File!));
            Assert.Equal((img.Width * VectorPackFixture.Scale, img.Height * VectorPackFixture.Scale), (png.Width, png.Height));
        }
    }

    [VectorFact]
    public void Rasterized_pixels_match_the_original_inside_uniform_areas()
    {
        const int s = VectorPackFixture.Scale;
        foreach (var (a, img, pal) in Images())
        {
            var png = PngImage.Load(Path.Combine(pack.PackDir, pack.Manifest.Get(a.Key)!.File!));
            for (int y = 1; y < img.Height - 1; y++)
            for (int x = 1; x < img.Width - 1; x++)
            {
                byte v = img[x, y];
                bool uniform = true;
                for (int dy = -1; dy <= 1 && uniform; dy++)
                for (int dx = -1; dx <= 1 && uniform; dx++)
                    uniform = img[x + dx, y + dy] == v;
                if (!uniform) continue;
                var p = png[x * s + s / 2, y * s + s / 2];
                if (v == IndexedImage.Transparent)
                    Assert.True(p.A == 0, $"{a.Key} ({x},{y}) should be transparent");
                else
                {
                    var c = pal[v];
                    Assert.True(p.A == 255 && Math.Abs(p.R - c.R) <= 2 && Math.Abs(p.G - c.G) <= 2 && Math.Abs(p.B - c.B) <= 2,
                        $"{a.Key} ({x},{y}) is {p} but index {v} is {c}");
                }
            }
            // nothing is drawn far outside the original silhouette (border pixels may be antialiased into neighbours)
            for (int y = 0; y < png.Height; y++)
            for (int x = 0; x < png.Width; x++)
            {
                if (png[x, y].A == 0) continue;
                bool near = false;
                for (int oy = Math.Max(0, y / s - 1); oy <= Math.Min(img.Height - 1, y / s + 1) && !near; oy++)
                for (int ox = Math.Max(0, x / s - 1); ox <= Math.Min(img.Width - 1, x / s + 1) && !near; ox++)
                    near = img[ox, oy] != IndexedImage.Transparent;
                Assert.True(near, $"{a.Key}: HD pixel ({x},{y}) is opaque far from any original pixel");
            }
        }
    }

    [VectorFact]
    public void Remap_layers_hold_remappable_indices_where_the_original_has_them()
    {
        const int s = VectorPackFixture.Scale;
        foreach (var (a, img, _) in Images())
        {
            var e = pack.Manifest.Get(a.Key)!;
            bool remappable = img.Pixels.Any(p => RemapValues.Contains(p) && p != 255);
            Assert.Equal(remappable, e.Remap != null);
            if (e.Remap == null) continue;
            var r = PngImage.Load(Path.Combine(pack.PackDir, e.Remap));
            Assert.Equal((img.Width * s, img.Height * s), (r.Width, r.Height));
            for (int i = 0; i < r.Rgba.Length; i += 4) Assert.Contains(r.Rgba[i], RemapValues);
            for (int y = 0; y < img.Height; y++)
            for (int x = 0; x < img.Width; x++)
            {
                int expected = RemapValues.Contains(img[x, y]) ? img[x, y] : 255;
                bool uniform = true;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = Math.Clamp(x + dx, 0, img.Width - 1), ny = Math.Clamp(y + dy, 0, img.Height - 1);
                    uniform &= img[nx, ny] == img[x, y];
                }
                if (uniform) Assert.Equal(expected, r[x * s + s / 2, y * s + s / 2].R);
            }
        }
        Assert.All(Enumerable.Range(0, ToolIcons.Count), i => Assert.NotNull(pack.Manifest.Get($"ui:toolicon/1/{i}")!.Remap));
    }

    [VectorFact]
    public void Fonts_keep_the_bitmap_font_metrics_and_every_glyph()
    {
        const int upp = 64;
        var fonts = pack.Assets.Where(a => a.Kind == AssetKind.Font).ToList();
        Assert.Equal(3, fonts.Count);
        foreach (var a in fonts)
        {
            var font = AmigaFont.Parse(pack.Data.Read(a.SourceFile));
            var e = pack.Manifest.Get(a.Key)!;
            Assert.Equal("ttf", e.Kind);
            Assert.Equal(font.YSize, (int)e.Extra!["em"]!);
            Assert.Equal(font.Baseline, (int)e.Extra!["baseline"]!);
            var ttf = TrueTypeInfo.Load(Path.Combine(pack.PackDir, e.File!));
            Assert.Equal(font.YSize * upp, ttf.UnitsPerEm);
            int asc = (font.Baseline + 1) * upp;
            Assert.Equal(asc, ttf.Ascender);
            Assert.Equal(asc - font.YSize * upp, ttf.Descender);
            Assert.Equal(font.Glyphs.Count, ttf.NumGlyphs);

            var missing = font.Glyphs[^1];
            foreach (var g in font.Glyphs.Where(g => g.Code >= 0).Append(missing))
            {
                int gid = g == missing ? 0 : Assert.Contains(g.Code, (IDictionary<int, int>)ttf.Cmap);
                int adv = font.Proportional ? g.Spacing + g.Kerning : font.XSize;
                Assert.True(adv * upp == ttf.Advance[gid], $"{a.Key} char {g.Code}: advance {ttf.Advance[gid]} != {adv * upp}");

                int ink = 0;
                for (int y = 0; y < font.YSize; y++)
                for (int x = g.BitOffset; x < g.BitOffset + g.BitWidth; x++)
                    if (font.Strike[x, y] != 0) ink++;
                var b = ttf.Glyphs[gid];
                Assert.True((ink > 0) == (b.Contours > 0), $"{a.Key} char {g.Code}: {ink} ink pixels but {b.Contours} contours");
                if (ink == 0) continue;
                int kern = font.Proportional ? g.Kerning : 0;
                const int tol = upp / 2;
                Assert.True(b.XMin >= kern * upp - tol && b.XMax <= (kern + g.BitWidth) * upp + tol, $"{a.Key} char {g.Code}: x {b.XMin}..{b.XMax}");
                Assert.True(b.YMax <= asc + tol && b.YMin >= asc - font.YSize * upp - tol, $"{a.Key} char {g.Code}: y {b.YMin}..{b.YMax}");
            }
        }
    }
}
