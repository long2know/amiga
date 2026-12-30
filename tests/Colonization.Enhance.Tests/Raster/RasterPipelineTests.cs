using System.Diagnostics;
using System.Text.Json.Nodes;
using Colonization.Enhance.Raster;
using Colonization.Enhance.Tests.Vector;
using PngImage = Colonization.Enhance.Tests.Vector.PngImage;
using Colonization.Formats;
using Colonization.Formats.Graphics;

namespace Colonization.Enhance.Tests.Raster;

/// <summary>Runs only when the original archive and a Python with torch + spandrel (the raster requirements) exist.</summary>
public sealed class RasterFactAttribute : FactAttribute
{
    public RasterFactAttribute()
    {
        if (RasterPackFixture.SkipReason != null) Skip = RasterPackFixture.SkipReason;
    }
}

public sealed class RasterTheoryAttribute : TheoryAttribute
{
    public RasterTheoryAttribute()
    {
        if (RasterPackFixture.SkipReason != null) Skip = RasterPackFixture.SkipReason;
    }
}

/// <summary>Builds a small raster pack once: all of Terrain.ss (seam check + test map), a few Phys0/Icons frames,
/// a portrait, Cloud.ss and one picture with remappable pixels.</summary>
public sealed class RasterPackFixture
{
    public const int Scale = 4;

    private static readonly string? Lha = Locate("Colonization_v1.1_AGA_0452.lha", Environment.GetEnvironmentVariable("COLONIZATION_LHA"));
    private static readonly string? Tools = Locate("tools/enhance", null);
    private static readonly string CacheDir = Environment.GetEnvironmentVariable("COLONIZATION_ENHANCE_CACHE")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "colonization-enhance");
    private static readonly string? Python = FindPython();

    public static string? SkipReason =>
        Lha == null ? "Colonization_v1.1_AGA_0452.lha not found (set COLONIZATION_LHA)."
        : Tools == null ? "tools/enhance not found."
        : Python == null ? "No Python with torch and spandrel (set COLONIZATION_ENHANCE_PYTHON or build a pack once)." : null;

    public string PackDir { get; } = Path.Combine(AppContext.BaseDirectory, "raster-test-pack");
    public GameDataSource Data { get; } = null!;
    public PaletteResolver Palettes { get; } = null!;
    public IReadOnlyList<AssetRef> Assets { get; } = [];
    public string SecondRunLog { get; } = "";

    public RasterPackFixture() : this(build: true) { }

    internal RasterPackFixture(bool build)
    {
        if (SkipReason != null) return;
        Data = GameDataSource.Open(Lha!);
        Palettes = new PaletteResolver(Data);
        if (!build) return;
        AcquireTestLock();
        if (Directory.Exists(PackDir)) Directory.Delete(PackDir, true);
        Directory.CreateDirectory(PackDir);
        Assets = [.. AssetCatalog.Enumerate(Data).Where(a =>
            a.Key.StartsWith("sheet:Terrain.ss/", StringComparison.OrdinalIgnoreCase)
            || a.Key.StartsWith("sheet:Cloud.ss/", StringComparison.OrdinalIgnoreCase)
            || a.Key is "pik:Win" or "sheet:CC-00.ss/0" or "sheet:Icons.ss/0" or "sheet:Icons.ss/7" or "sheet:Icons.ss/75" or "sheet:Icons.ss/113" or "sheet:Building.ss/42"
            || a.Key.StartsWith("sheet:Phys0.ss/", StringComparison.OrdinalIgnoreCase) && a.Frame is 0 or 5 or 32 or 64 or 80 or 148)];
        // the diffusion pass is slow and GPU-heavy; DiffusionTests cover it separately
        var options = new Dictionary<string, string> { ["diffusion"] = "0" };
        Run(PackDir, Scale, Assets, options);
        var log = new StringWriter();
        Run(PackDir, Scale, Assets, options, log);
        SecondRunLog = log.ToString();
    }

    internal void Run(string packDir, int scale, IReadOnlyList<AssetRef> assets, IReadOnlyDictionary<string, string> options, TextWriter? log = null)
    {
        lock (typeof(PythonEnv))
        {
            string? old = Environment.GetEnvironmentVariable("COLONIZATION_ENHANCE_PYTHON");
            Environment.SetEnvironmentVariable("COLONIZATION_ENHANCE_PYTHON", Python);
            try
            {
                new RasterPipeline().Build(new EnhanceContext
                {
                    Data = Data, Palettes = Palettes, PackDir = packDir, Scale = scale, Manifest = PackManifest.Open(packDir, scale),
                    CacheDir = CacheDir, ToolsDir = Tools!, Log = log ?? TextWriter.Null, Options = options,
                }, assets);
            }
            finally { Environment.SetEnvironmentVariable("COLONIZATION_ENHANCE_PYTHON", old); }
        }
    }

    private static FileStream? testLock;

    /// <summary>Serializes fixture builds and the tests that read them across concurrent <c>dotnet test</c> processes
    /// (they share the bin-dir packs, the work dir and the GPU). Held until the test process exits.</summary>
    internal static void AcquireTestLock()
    {
        lock (typeof(RasterPackFixture))
        {
            if (testLock != null) return;
            Directory.CreateDirectory(CacheDir);
            string path = Path.Combine(CacheDir, "enhance-tests.lock");
            var deadline = DateTime.UtcNow.AddMinutes(60);
            while (true)
            {
                try { testLock = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); return; }
                catch (IOException) when (DateTime.UtcNow < deadline) { Thread.Sleep(2000); }
            }
        }
    }

    public PackManifest Manifest => PackManifest.Open(PackDir, Scale);

    public IndexedImage Original(AssetRef a) => a.Kind == AssetKind.Picture
        ? PikImage.Parse(a.FileName, Data.Read(a.SourceFile)).Image
        : SpriteSheet.Parse(a.FileName, Data.Read(a.SourceFile)).Frames[a.Frame].Image;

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

    private static string? FindPython()
    {
        string bin = OperatingSystem.IsWindows() ? Path.Combine("Scripts", "python.exe") : Path.Combine("bin", "python");
        foreach (var c in new[] { Environment.GetEnvironmentVariable("COLONIZATION_ENHANCE_PYTHON"), Path.Combine(CacheDir, "venv", bin) })
        {
            if (string.IsNullOrEmpty(c) || !File.Exists(c)) continue;
            try
            {
                using var p = Process.Start(new ProcessStartInfo(c, ["-c", "import torch, spandrel, numpy, PIL"])
                    { RedirectStandardError = true, RedirectStandardOutput = true })!;
                p.WaitForExit(120000);
                if (p.HasExited && p.ExitCode == 0) return c;
            }
            catch (Exception) { }
        }
        return null;
    }
}

public sealed class RasterPipelineTests(RasterPackFixture pack) : IClassFixture<RasterPackFixture>
{
    private const int Scale = RasterPackFixture.Scale;

    [RasterFact]
    public void EveryAssetHasAnHdImageOfExactlyScaleTimesTheOriginalSize()
    {
        var m = pack.Manifest;
        foreach (var a in pack.Assets)
        {
            var e = m.Get(a.Key);
            Assert.True(e != null, a.Key);
            Assert.StartsWith("esrgan-4x:", e!.Method);
            Assert.NotNull(e.InputHash);
            var img = PngImage.Load(Path.Combine(pack.PackDir, e.File!));
            var o = pack.Original(a);
            Assert.Equal((o.Width * Scale, o.Height * Scale), (img.Width, img.Height));
        }
        Assert.Equal("sheets/Terrain/12.png", m.Get("sheet:Terrain.ss/12")!.File);
        Assert.Equal("pictures/Win.png", m.Get("pik:Win")!.File);
    }

    [RasterFact]
    public void AlphaKeepsTheOriginalRegistration()
    {
        var m = pack.Manifest;
        foreach (var a in pack.Assets)
        {
            var o = pack.Original(a);
            var img = PngImage.Load(Path.Combine(pack.PackDir, m.Get(a.Key)!.File!));
            int agree = 0, total = 0;
            for (int y = 0; y < img.Height; y++)
                for (int x = 0; x < img.Width; x++)
                {
                    int sx = x / Scale, sy = y / Scale;
                    bool opaque = o[sx, sy] != IndexedImage.Transparent;
                    byte alpha = img[x, y].A;
                    if (!o.HasTransparency) Assert.Equal(255, alpha);
                    // nothing may appear where the original has no opaque pixel within 2 pixels
                    if (!AnyOpaque(o, sx, sy, 2)) Assert.True(alpha == 0, $"{a.Key} ({x},{y}) alpha {alpha}");
                    // interior of opaque areas stays fully opaque
                    if (AllOpaque(o, sx, sy, 1) && !a.Key.StartsWith("sheet:Terrain.ss/", StringComparison.Ordinal))
                        Assert.True(alpha == 255, $"{a.Key} ({x},{y}) alpha {alpha}");
                    total++;
                    if (opaque == alpha >= 128) agree++;
                }
            // terrain edge overlays are stippled masks that become soft blends on purpose
            double min = a.Key.StartsWith("sheet:Terrain.ss/", StringComparison.Ordinal) && a.Frame >= 12 ? 0.6 : 0.9;
            Assert.True(agree >= min * total, $"{a.Key}: only {agree * 100.0 / total:F1}% of HD alpha matches the original mask");
        }
    }

    [RasterFact]
    public void RemapLayerHoldsOriginalIndicesOfRemappablePixels()
    {
        var e = pack.Manifest.Get("pik:Win")!;
        Assert.Equal("pictures/Win.remap.png", e.Remap);
        var o = pack.Original(pack.Assets.Single(a => a.Key == "pik:Win"));
        var remap = PngImage.Load(Path.Combine(pack.PackDir, e.Remap!));
        Assert.Equal((o.Width * Scale, o.Height * Scale), (remap.Width, remap.Height));
        int hits = 0;
        for (int y = 0; y < o.Height; y++)
            for (int x = 0; x < o.Width; x++)
            {
                byte v = remap[x * Scale + Scale / 2, y * Scale + Scale / 2].R;
                byte i = o[x, y];
                if (Palette.ReservedSlots.Contains((int)i)) { Assert.Equal(i, v); hits++; }
                else Assert.Equal(255, v);
            }
        Assert.True(hits > 0);
        foreach (var a in pack.Assets.Where(a => a.Key.StartsWith("sheet:Terrain.ss/", StringComparison.Ordinal)))
            Assert.Null(pack.Manifest.Get(a.Key)!.Remap);   // no remappable pixels → no layer
    }

    [RasterFact]
    public void TerrainBaseTilesTileSeamlessly()
    {
        // The pipeline measures each wrap tile against its neighbours in the upscaled 5x5 mosaic.
        var seams = JsonNode.Parse(File.ReadAllText(Path.Combine(pack.PackDir, "review", "terrain", "seams.json")))!.AsObject();
        for (int f = 0; f < 12; f++)
        {
            var s = seams[$"sheet:Terrain.ss/{f}"]!;
            Assert.True((bool)s["ok"]!, $"Terrain.ss/{f}: wrap error {s["wrapError"]}");
        }
        Assert.True((bool)seams["sheet:Phys0.ss/148"]!["ok"]!);

        // Independent check on the written PNGs: the colour step across the wrap edge is no larger than the
        // largest step between neighbouring interior columns/rows (+25%: busy tiles like hills are noisy everywhere).
        for (int f = 0; f < 12; f++)
        {
            var img = PngImage.Load(Path.Combine(pack.PackDir, $"sheets/Terrain/{f}.png"));
            double maxInteriorX = 0, maxInteriorY = 0;
            for (int x = 0; x < img.Width - 1; x++) maxInteriorX = Math.Max(maxInteriorX, ColumnStep(img, x, x + 1));
            for (int y = 0; y < img.Height - 1; y++) maxInteriorY = Math.Max(maxInteriorY, RowStep(img, y, y + 1));
            Assert.True(ColumnStep(img, img.Width - 1, 0) <= Math.Max(1.25 * maxInteriorX, 2), $"Terrain.ss/{f}: horizontal seam");
            Assert.True(RowStep(img, img.Height - 1, 0) <= Math.Max(1.25 * maxInteriorY, 2), $"Terrain.ss/{f}: vertical seam");
        }
        Assert.True(File.Exists(Path.Combine(pack.PackDir, "review", "terrain", "testmap-hd.png")));
    }

    // A mask upscaled per pixel (nearest, or bicubic + threshold) puts nearly every alpha transition on a
    // source-pixel boundary (x or y multiple of the scale): ~0.7 of them on these frames. The depixelized
    // silhouette runs diagonals through the blocks (Icons/75 0.48, Phys0/64 forest 0.40; 0.25 = fully random).
    [RasterTheory]
    [InlineData("sheet:Icons.ss/75")]
    [InlineData("sheet:Phys0.ss/64")]
    public void SpriteEdgesFollowDiagonalsNotStairSteps(string key)
    {
        var img = PngImage.Load(Path.Combine(pack.PackDir, pack.Manifest.Get(key)!.File!));
        int aligned = 0, total = 0;
        for (int y = 0; y < img.Height; y++)
            for (int x = 0; x + 1 < img.Width; x++)
                if (img[x, y].A >= 128 != img[x + 1, y].A >= 128) { total++; if ((x + 1) % Scale == 0) aligned++; }
        for (int x = 0; x < img.Width; x++)
            for (int y = 0; y + 1 < img.Height; y++)
                if (img[x, y].A >= 128 != img[x, y + 1].A >= 128) { total++; if ((y + 1) % Scale == 0) aligned++; }
        Assert.True(total > 0);
        Assert.True(aligned < 0.6 * total, $"{aligned} of {total} alpha edges lie on the source pixel grid (stair-steps)");
        Assert.Contains("depixelize", pack.Manifest.Get(key)!.Method);
    }

    [RasterFact]
    public void ClippedFoliageAtTheFrameBorderGetsAnOrganicEdge()
    {
        // Building.ss/42 (trees) is clipped by its frame box in the original; the HD alpha scallops the canopy
        // instead of a straight vertical cut along x = 0.
        const string key = "sheet:Building.ss/42";
        var o = pack.Original(pack.Assets.Single(x => x.Key == key));
        var img = PngImage.Load(Path.Combine(pack.PackDir, pack.Manifest.Get(key)!.File!));
        var leftmost = new List<int>();
        for (int y = 0; y < img.Height; y++)
        {
            if (o[0, y / Scale] == IndexedImage.Transparent) continue;
            int x = 0;
            while (x < img.Width && img[x, y].A < 128) x++;
            leftmost.Add(x);
        }
        Assert.True(leftmost.Count >= 2 * Scale, "frame 42 no longer touches the left border");
        Assert.True(leftmost.Count(x => x == 0) < leftmost.Count / 2, $"straight cut: {string.Join(",", leftmost)}");
        Assert.True(leftmost.Distinct().Count() > 2, $"straight cut: {string.Join(",", leftmost)}");
    }

    [RasterFact]
    public void DarkOneSourcePixelOutlinesSurvive()
    {
        // Dark outline pixels (much darker than a neighbour or next to transparency) stay dark at their HD centre.
        foreach (var key in new[] { "sheet:Icons.ss/75", "sheet:Icons.ss/7" })
        {
            var a = pack.Assets.Single(x => x.Key == key);
            var o = pack.Original(a);
            var pal = pack.Palettes.ForAsset(a.FileName);
            var img = PngImage.Load(Path.Combine(pack.PackDir, pack.Manifest.Get(key)!.File!));
            int outline = 0, kept = 0;
            for (int sy = 0; sy < o.Height; sy++)
                for (int sx = 0; sx < o.Width; sx++)
                {
                    byte i = o[sx, sy];
                    if (i == IndexedImage.Transparent || Lum(pal[i]) >= 0.3) continue;
                    double maxN = 0;
                    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int px = sx + dx, py = sy + dy;
                        maxN = Math.Max(maxN, px < 0 || py < 0 || px >= o.Width || py >= o.Height || o[px, py] == IndexedImage.Transparent ? 1 : Lum(pal[o[px, py]]));
                    }
                    if (maxN - Lum(pal[i]) <= 0.25) continue;
                    outline++;
                    var p = img[sx * Scale + Scale / 2, sy * Scale + Scale / 2];
                    if (p.A >= 128 && (0.3 * p.R + 0.59 * p.G + 0.11 * p.B) / 255 <= Lum(pal[i]) + 0.12) kept++;
                }
            Assert.True(outline > 0, key);
            Assert.True(kept >= outline * 0.85, $"{key}: {kept} of {outline} dark outline pixels kept");
        }
    }

    private static double Lum(Rgb c) => (0.3 * c.R + 0.59 * c.G + 0.11 * c.B) / 255;

    [RasterFact]
    public void ContactSheetsAreWrittenPerClass()
    {
        foreach (var cls in new[] { "picture", "portrait", "sprite", "sprite-face", "sprite-soft", "terrain-tile", "terrain-overlay", "terrain-feature", "terrain-resource" })
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(pack.PackDir, "review", cls), "*.png"));
    }

    [RasterFact]
    public void SecondBuildIsIncremental()
    {
        Assert.Contains($"raster: {pack.Assets.Count} up to date, 0 to build", pack.SecondRunLog);
    }

    private static double ColumnStep(PngImage img, int a, int b)
    {
        double s = 0;
        for (int y = 0; y < img.Height; y++) s += Diff(img[a, y], img[b, y]);
        return s / img.Height;
    }

    private static double RowStep(PngImage img, int a, int b)
    {
        double s = 0;
        for (int x = 0; x < img.Width; x++) s += Diff(img[x, a], img[x, b]);
        return s / img.Width;
    }

    private static double Diff((byte R, byte G, byte B, byte A) p, (byte R, byte G, byte B, byte A) q) =>
        (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B)) / 3.0;

    private static bool AnyOpaque(IndexedImage o, int x, int y, int r)
    {
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                int px = x + dx, py = y + dy;
                if (px >= 0 && py >= 0 && px < o.Width && py < o.Height && o[px, py] != IndexedImage.Transparent) return true;
            }
        return false;
    }

    private static bool AllOpaque(IndexedImage o, int x, int y, int r)
    {
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                int px = x + dx, py = y + dy;
                if (px < 0 || py < 0 || px >= o.Width || py >= o.Height || o[px, py] == IndexedImage.Transparent) return false;
            }
        return true;
    }
}
