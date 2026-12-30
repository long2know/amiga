using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Colonization.Formats;
using Colonization.Formats.Graphics;

namespace Colonization.Enhance.Raster;

/// <summary>
/// Raster pipeline (docs/ENHANCED.md, "C — raster pipeline"): classifies assets with
/// <c>tools/enhance/raster/settings.json</c>, exports the original frames as indexed PNGs plus a job list, runs
/// <c>enhance_raster.py</c> (palette-aware de-dither → ESRGAN 4x on the GPU → colour fix / crisp blend / alpha / remap
/// layer) and records the results in the manifest. Incremental: a job runs only when one of its entries' input hash
/// (frame pixels, palette, class settings, script versions, scale) changed or a file is missing.
/// </summary>
public sealed class RasterPipeline : IEnhancePipeline
{
    public string Name => AssetRouting.Raster;

    public IEnumerable<AssetRef> ExtraAssets(EnhanceContext ctx) => [];

    internal sealed record Item(AssetRef Asset, IndexedImage Image, int X, int Y, Palette Palette, string Out, string? RemapOut);

    internal sealed record Job(string Id, string Class, JsonObject Settings, List<Item> Items);

    public void Build(EnhanceContext ctx, IReadOnlyList<AssetRef> assets)
    {
        string dir = Path.Combine(ctx.ToolsDir, "raster");
        var settings = RasterSettings.Load(Path.Combine(dir, "settings.json"),
            Path.Combine(ctx.PackDir, "raster-settings.json"), ctx.Options.GetValueOrDefault("raster.settings"));
        // sprites use the depixelizer of the vector pipeline (tools/enhance/vector) for their base shapes
        string vectorDir = Path.Combine(ctx.ToolsDir, "vector");
        string scriptHash = HashFiles(Directory.GetFiles(dir, "*.py")
            .Concat(new[] { "depixelize.py", "vectorize.py" }.Select(f => Path.Combine(vectorDir, f)).Where(File.Exists))
            .Order(StringComparer.Ordinal).Append(Path.Combine(dir, "models.json")));
        bool review = ctx.Options.GetValueOrDefault("review", "1") != "0";
        // --set diffusion=0: skip the (slow, GPU) diffusion detail pass; the entries' hashes and methods then reflect
        // the plain ESRGAN result, so turning it back on rebuilds them.
        bool diffusion = ctx.Options.GetValueOrDefault("diffusion", "1") != "0";

        var sheets = new Dictionary<string, SpriteSheet>(StringComparer.OrdinalIgnoreCase);
        SpriteSheet Sheet(string file) => sheets.TryGetValue(file, out var s) ? s
            : sheets[file] = SpriteSheet.Parse(Path.GetFileName(file), ctx.Data.Read(file));

        var jobs = new Dictionary<string, Job>();
        foreach (var a in assets)
        {
            string cls = settings.Classify(a.Key);
            if (cls == RasterSettings.Skip) continue;
            Item item;
            if (a.Kind == AssetKind.Picture)
            {
                var pik = PikImage.Parse(a.FileName, ctx.Data.Read(a.SourceFile));
                string name = Path.GetFileNameWithoutExtension(a.FileName);
                item = new Item(a, pik.Image, 0, 0, ctx.Palettes.ForAsset(a.FileName), $"pictures/{name}.png", $"pictures/{name}.remap.png");
            }
            else if (a.Kind == AssetKind.SheetFrame)
            {
                var f = Sheet(a.SourceFile).Frames[a.Frame];
                string sheet = Path.GetFileNameWithoutExtension(a.FileName);
                item = new Item(a, f.Image, f.X, f.Y, ctx.Palettes.ForAsset(a.FileName), $"sheets/{sheet}/{a.Frame}.png", $"sheets/{sheet}/{a.Frame}.remap.png");
            }
            else
            {
                ctx.Log.WriteLine($"raster: skipping {a.Key} ({a.Kind} assets are not raster)");
                continue;
            }
            string id = $"{a.FileName}#{cls}";
            if (!jobs.TryGetValue(id, out var job))
            {
                var cs = settings.Class(cls);
                if (!diffusion) cs.Remove("diffusion");
                jobs[id] = job = new Job(id, cls, cs, []);
            }
            job.Items.Add(item);
        }

        // Terrain overlays are upscaled on top of the base tile they were cut from (Terrain.ss frames 0..11).
        var contextTiles = ctx.Data.Contains("Exe/Terrain.ss") ? Sheet("Exe/Terrain.ss").Frames.Take(12).ToList() : [];
        string contextHash = HashBytes(contextTiles.SelectMany(f => f.Image.Pixels).ToArray());

        var todo = new List<(Job Job, Dictionary<string, string> Hashes)>();
        int upToDate = 0;
        foreach (var job in jobs.Values.OrderBy(j => j.Id, StringComparer.Ordinal))
        {
            string settingsJson = job.Settings.ToJsonString();
            string extra = job.Settings["context"]?.GetValue<string>() == "terrain" ? contextHash : "";
            var hashes = job.Items.ToDictionary(it => it.Asset.Key,
                it => InputHash(it, settingsJson, scriptHash, ctx.Scale, settings.RemappableKey, extra));
            if (job.Items.All(it => ctx.IsUpToDate(it.Asset.Key, hashes[it.Asset.Key]))) { upToDate += job.Items.Count; continue; }
            todo.Add((job, hashes));
        }
        ctx.Log.WriteLine($"raster: {upToDate} up to date, {todo.Sum(t => t.Job.Items.Count)} to build in {todo.Count} job(s)");
        if (todo.Count == 0) return;

        string work = Path.Combine(ctx.CacheDir, "work", "raster-" + HashBytes(Encoding.UTF8.GetBytes(ctx.PackDir))[..8]);
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);

        string Export(string rel, IndexedImage img, Palette pal)
        {
            string p = Path.Combine(work, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            PngWriter.WriteIndexed(p, img, pal.Colors);
            return p;
        }

        var terrainPal = ctx.Palettes.ForAsset("Terrain.ss");
        var ctxPaths = contextTiles.Select(f => Export($"context/{f.Index}.png", f.Image, terrainPal)).ToList();
        var jobsJson = new JsonArray();
        foreach (var (job, _) in todo)
        {
            var frames = new JsonArray();
            foreach (var it in job.Items)
            {
                string input = Export($"{it.Asset.FileName}/{Math.Max(it.Asset.Frame, 0)}.png", it.Image, it.Palette);
                frames.Add(new JsonObject
                {
                    ["key"] = it.Asset.Key, ["input"] = input, ["x"] = it.X, ["y"] = it.Y,
                    ["out"] = it.Out, ["remapOut"] = it.RemapOut,
                });
            }
            jobsJson.Add(new JsonObject { ["id"] = job.Id, ["class"] = job.Class, ["settings"] = job.Settings.DeepClone(), ["frames"] = frames });
        }

        JsonNode? testMap = null;
        bool terrainBuilt = todo.Any(t => t.Job.Items.Any(i => i.Asset.FileName.Equals("Terrain.ss", StringComparison.OrdinalIgnoreCase)));
        if (review && terrainBuilt && ctx.Data.Contains("Exe/Amer2.mp"))
        {
            string mp = Path.Combine(work, "Amer2.mp");
            File.WriteAllBytes(mp, ctx.Data.Read("Exe/Amer2.mp"));
            var all = new JsonArray();
            foreach (var f in Sheet("Exe/Terrain.ss").Frames)
                all.Add(new JsonObject
                {
                    ["index"] = f.Index, ["x"] = f.X, ["y"] = f.Y,
                    ["input"] = Export($"testmap/{f.Index}.png", f.Image, terrainPal),
                });
            string framesJson = Path.Combine(work, "testmap", "frames.json");
            File.WriteAllText(framesJson, all.ToJsonString());
            testMap = new JsonObject { ["mp"] = mp, ["frames"] = framesJson, ["sheetDir"] = "sheets/Terrain" };
        }

        string results = Path.Combine(work, "results.jsonl");
        var cfg = new JsonObject
        {
            ["scale"] = ctx.Scale,
            ["packDir"] = ctx.PackDir,
            ["reviewDir"] = review ? Path.Combine(ctx.PackDir, "review") : null,
            ["cacheDir"] = ctx.CacheDir,
            ["results"] = results,
            ["remappable"] = new JsonArray(settings.Remappable.Select(i => (JsonNode)i).ToArray()),
            ["contextTiles"] = new JsonArray(ctxPaths.Select(p => (JsonNode)p).ToArray()),
            ["testMap"] = testMap,
            ["jobs"] = jobsJson,
        };
        string jobsFile = Path.Combine(work, "jobs.json");
        File.WriteAllText(jobsFile, cfg.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        string py = PythonEnv.Ensure(ctx, [Path.Combine(dir, "requirements.txt"), .. File.Exists(Path.Combine(vectorDir, "requirements.txt")) ? [Path.Combine(vectorDir, "requirements.txt")] : Array.Empty<string>()]);
        Exception? failure = null;
        try { PythonEnv.Run(py, [Path.Combine(dir, "enhance_raster.py"), jobsFile], ctx.Log); }
        catch (Exception e) { failure = e; }

        // Record whatever finished (also after a failure, so a rerun resumes with the remaining jobs).
        var hashOf = todo.SelectMany(t => t.Hashes).ToDictionary(k => k.Key, k => k.Value);
        var expected = todo.SelectMany(t => t.Job.Items).ToDictionary(i => i.Asset.Key);
        int recorded = 0;
        if (File.Exists(results))
            foreach (var line in File.ReadLines(results))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var r = JsonNode.Parse(line)!.AsObject();
                string key = r["key"]!.GetValue<string>();
                if (!expected.TryGetValue(key, out var it)) continue;
                string file = r["file"]!.GetValue<string>();
                var (w, h) = PngSize(Path.Combine(ctx.PackDir, file));
                if (w != it.Image.Width * ctx.Scale || h != it.Image.Height * ctx.Scale)
                    throw new InvalidDataException($"{key}: {file} is {w}x{h}, expected {it.Image.Width * ctx.Scale}x{it.Image.Height * ctx.Scale}");
                var extra = new JsonObject();
                if (r["dither"] is JsonNode d && d.GetValue<double>() > 0) extra["dithered"] = d.GetValue<double>();
                ctx.Manifest.Set(key, new ManifestEntry
                {
                    File = file,
                    Remap = r["remap"]?.GetValue<string>(),
                    Method = r["method"]?.GetValue<string>(),
                    InputHash = hashOf[key],
                    Extra = extra.Count > 0 ? extra : null,
                });
                recorded++;
            }
        ctx.Manifest.Save();
        ctx.Log.WriteLine($"raster: recorded {recorded} entries");
        if (failure != null) throw new InvalidOperationException($"raster pipeline failed after {recorded} entries (rerun to resume)", failure);
    }

    internal static string InputHash(Item it, string settingsJson, string scriptHash, int scale, string remappable, string extra)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(Encoding.UTF8.GetBytes($"{it.Image.Width}x{it.Image.Height}@{it.X},{it.Y}|{scale}|{settingsJson}|{scriptHash}|{remappable}|{extra}|"));
        h.AppendData(it.Image.Pixels);
        foreach (var c in it.Palette.Colors) h.AppendData([c.R, c.G, c.B]);
        return Convert.ToHexStringLower(h.GetHashAndReset())[..32];
    }

    private static string HashBytes(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b))[..16];

    private static string HashFiles(IEnumerable<string> files)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var f in files) h.AppendData(File.ReadAllBytes(f));
        return Convert.ToHexStringLower(h.GetHashAndReset())[..16];
    }

    /// <summary>Width/height from a PNG's IHDR chunk.</summary>
    internal static (int W, int H) PngSize(string path)
    {
        Span<byte> b = stackalloc byte[24];
        using var f = File.OpenRead(path);
        f.ReadExactly(b);
        return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b[16..]), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b[20..]));
    }
}

/// <summary><c>tools/enhance/raster/settings.json</c> plus optional overrides (<c>&lt;pack&gt;/raster-settings.json</c>,
/// <c>--set raster.settings=f.json</c>): class settings are merged per key; an override's classify rules are evaluated
/// before the earlier ones; first match wins.</summary>
internal sealed class RasterSettings
{
    public const string Skip = "skip";
    private readonly List<(RoutingRule Rule, string Class)> _classify = [];
    private readonly JsonObject _classes = [];
    public int[] Remappable { get; private set; } = Palette.ReservedSlots;
    public string RemappableKey => string.Join(',', Remappable);

    private static readonly JsonDocumentOptions DocOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static RasterSettings Load(params string?[] files)
    {
        var s = new RasterSettings();
        foreach (var f in files)
        {
            if (string.IsNullOrEmpty(f) || !File.Exists(f)) continue;
            s.Merge(JsonNode.Parse(File.ReadAllText(f), documentOptions: DocOptions)!.AsObject());
        }
        return s;
    }

    public void Merge(JsonObject o)
    {
        if (o["remappable"] is JsonArray r) Remappable = r.Select(x => x!.GetValue<int>()).ToArray();
        if (o["classify"] is JsonArray c)
            _classify.InsertRange(0, c.Select(x => (new RoutingRule(x!["match"]!.GetValue<string>(), AssetRouting.Raster), x["class"]!.GetValue<string>())));
        if (o["classes"] is JsonObject cls)
            foreach (var (name, val) in cls)
            {
                if (_classes[name] is JsonObject existing && val is JsonObject patch)
                    foreach (var (k, v) in patch) existing[k] = v?.DeepClone();
                else _classes[name] = val?.DeepClone();
            }
    }

    public string Classify(string key)
    {
        foreach (var (rule, cls) in _classify)
            if (rule.IsMatch(key)) return cls;
        return key.StartsWith("pik:", StringComparison.OrdinalIgnoreCase) ? "picture" : "sprite";
    }

    public JsonObject Class(string name) =>
        _classes[name] is JsonObject o ? (JsonObject)o.DeepClone() : throw new InvalidDataException($"raster settings: unknown class '{name}'");
}
