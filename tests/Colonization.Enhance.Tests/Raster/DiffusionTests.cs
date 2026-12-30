using System.Text.Json.Nodes;
using Colonization.Enhance.Raster;
using Colonization.Enhance.Tests.Vector;
using PngImage = Colonization.Enhance.Tests.Vector.PngImage;
using Colonization.Formats;
using Colonization.Formats.Graphics;

namespace Colonization.Enhance.Tests.Raster;

/// <summary>Runs only when the raster requirements are met and the diffusion models are already cached (the test does
/// not download 4 GB of weights).</summary>
public sealed class DiffusionFactAttribute : FactAttribute
{
    public DiffusionFactAttribute()
    {
        if (RasterPackFixture.SkipReason != null) Skip = RasterPackFixture.SkipReason;
        else if (!DiffusionPackFixture.ModelsCached) Skip = "Diffusion models not cached (build a pack with diffusion once).";
    }
}

/// <summary>Builds one terrain tile and one portrait at scale 8 with the diffusion pass.</summary>
public sealed class DiffusionPackFixture
{
    public const int Scale = 8;
    public static readonly string CacheDir = Environment.GetEnvironmentVariable("COLONIZATION_ENHANCE_CACHE")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "colonization-enhance");

    public static bool ModelsCached => Directory.Exists(Path.Combine(
        Environment.GetEnvironmentVariable("HF_HOME") ?? Path.Combine(CacheDir, "models", "hf"), "hub", "models--Lykon--dreamshaper-8"));

    public string PackDir { get; } = Path.Combine(AppContext.BaseDirectory, "diffusion-test-pack");
    public RasterPackFixture Base { get; }
    public IReadOnlyList<AssetRef> Assets { get; } = [];

    public DiffusionPackFixture()
    {
        Base = new RasterPackFixture(build: false);
        if (RasterPackFixture.SkipReason != null || !ModelsCached) return;
        RasterPackFixture.AcquireTestLock();
        if (Directory.Exists(PackDir)) Directory.Delete(PackDir, true);
        Directory.CreateDirectory(PackDir);
        Assets = [.. AssetCatalog.Enumerate(Base.Data).Where(a => a.Key is "sheet:Terrain.ss/4" or "sheet:CC-00.ss/0")];
        Base.Run(PackDir, Scale, Assets, new Dictionary<string, string>());
    }
}

public sealed class DiffusionTests(DiffusionPackFixture pack) : IClassFixture<DiffusionPackFixture>
{
    private const int Scale = DiffusionPackFixture.Scale;

    [DiffusionFact]
    public void DiffusedEntriesRecordTheMethodAndKeepTheComposition()
    {
        var m = PackManifest.Open(pack.PackDir, Scale);
        foreach (var a in pack.Assets)
        {
            var e = m.Get(a.Key)!;
            Assert.Contains("sd:dreamshaper8+cn-tile@", e.Method);
            var o = pack.Base.Original(a);
            var pal = pack.Base.Palettes.ForAsset(a.FileName);
            var img = PngImage.Load(Path.Combine(pack.PackDir, e.File!));
            Assert.Equal((o.Width * Scale, o.Height * Scale), (img.Width, img.Height));
            // the HD image box-downscaled to the original size still matches the original (SSIM on luminance)
            var lo = new double[o.Width * o.Height];
            var orig = new double[o.Width * o.Height];
            for (int sy = 0; sy < o.Height; sy++)
                for (int sx = 0; sx < o.Width; sx++)
                {
                    double s = 0;
                    for (int y = 0; y < Scale; y++)
                        for (int x = 0; x < Scale; x++)
                        {
                            var p = img[sx * Scale + x, sy * Scale + y];
                            s += (0.3 * p.R + 0.59 * p.G + 0.11 * p.B) / 255 * p.A / 255;
                        }
                    lo[sy * o.Width + sx] = s / (Scale * Scale);
                    // premultiplied luminance: transparent pixels count as black on both sides
                    if (o[sx, sy] == IndexedImage.Transparent) continue;
                    var c = pal[o[sx, sy]];
                    orig[sy * o.Width + sx] = (0.3 * c.R + 0.59 * c.G + 0.11 * c.B) / 255;
                }
            double ssim = Ssim(lo, orig, o.Width, o.Height);
            // a 16-px grass tile is all fine texture, which the pass repaints on purpose; portraits keep their structure
            double min = a.Key.StartsWith("sheet:Terrain", StringComparison.Ordinal) ? 0.6 : 0.9;
            Assert.True(ssim >= min, $"{a.Key}: SSIM {ssim:F3}");
            Assert.True(Math.Abs(lo.Average() - orig.Average()) < 0.03, $"{a.Key}: mean luminance {lo.Average():F3} vs {orig.Average():F3}");
        }
    }

    [DiffusionFact]
    public void DiffusedTerrainTileStaysSeamless()
    {
        var seams = JsonNode.Parse(File.ReadAllText(Path.Combine(pack.PackDir, "review", "terrain", "seams.json")))!;
        var t = seams["sheet:Terrain.ss/4"]!;
        Assert.Equal(0.0, t["wrapError"]!.GetValue<double>(), 3);
        Assert.True(t["ok"]!.GetValue<bool>());
    }

    private static double Ssim(double[] a, double[] b, int w, int h, int win = 8)
    {
        const double c1 = 0.0001, c2 = 0.0009;
        double sum = 0;
        int n = 0;
        for (int y0 = 0; y0 + win <= h; y0 += win / 2)
            for (int x0 = 0; x0 + win <= w; x0 += win / 2)
            {
                double ma = 0, mb = 0, va = 0, vb = 0, cov = 0;
                for (int y = y0; y < y0 + win; y++)
                    for (int x = x0; x < x0 + win; x++) { ma += a[y * w + x]; mb += b[y * w + x]; }
                ma /= win * win; mb /= win * win;
                for (int y = y0; y < y0 + win; y++)
                    for (int x = x0; x < x0 + win; x++)
                    {
                        double da = a[y * w + x] - ma, db = b[y * w + x] - mb;
                        va += da * da; vb += db * db; cov += da * db;
                    }
                va /= win * win; vb /= win * win; cov /= win * win;
                sum += (2 * ma * mb + c1) * (2 * cov + c2) / ((ma * ma + mb * mb + c1) * (va + vb + c2));
                n++;
            }
        return sum / n;
    }
}
