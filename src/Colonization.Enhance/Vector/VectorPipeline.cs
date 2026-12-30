using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Colonization.Formats.Graphics;

namespace Colonization.Enhance.Vector;

/// <summary>
/// "vector" pipeline (docs/ENHANCED.md, section C): small flat art (sprite frames routed here, tool icons) is
/// vectorized with a pixel-art-aware tracer (Kopf–Lischinski depixelizing, <c>tools/enhance/vector/depixelize.py</c>)
/// into palette-coloured SVGs whose viewBox is the original frame box, then rasterized at the pack scale with resvg.
/// Remappable pixels (UI pens 0–3, pointer pens 17–19) get a remap layer. The Amiga bitmap fonts become TrueType
/// fonts traced the same way, with the original advance widths, kerning offsets and baseline.
/// </summary>
public sealed class VectorPipeline : IEnhancePipeline
{
    public const string MethodImage = "vector-depixelize";
    public const string MethodFont = "vector-stroke-ttf";
    public const string MethodFontTraced = "vector-depixelize-ttf";

    /// <summary>Palette indices decided at run time (contract "Remap layer"): Intuition pens 0–3, pointer pens 17–19.</summary>
    public static readonly int[] RemappableIndices = [0, 1, 2, 3, 17, 18, 19];

    public string Name => AssetRouting.Vector;

    /// <summary>The vector pipeline introduces no keys beyond the catalog (window frames and system gadgets are drawn
    /// procedurally by the HD renderer; see docs/ENHANCED.md).</summary>
    public IEnumerable<AssetRef> ExtraAssets(EnhanceContext ctx) => [];

    public void Build(EnhanceContext ctx, IReadOnlyList<AssetRef> assets)
    {
        string toolDir = Path.Combine(ctx.ToolsDir, "vector");
        var options = PythonOptions(ctx);
        string version = ScriptVersion(toolDir, options, ctx.Scale);

        var images = new List<(VectorImage Image, string Hash)>();
        var fonts = new List<(VectorFont Font, string Hash)>();
        var sheets = new Dictionary<string, SpriteSheet>(StringComparer.OrdinalIgnoreCase);
        var toolIcons = new Dictionary<string, IReadOnlyList<IndexedImage>>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0;
        foreach (var a in assets)
        {
            switch (a.Kind)
            {
                case AssetKind.SheetFrame:
                {
                    if (!sheets.TryGetValue(a.SourceFile, out var sheet))
                        sheets[a.SourceFile] = sheet = SpriteSheet.Parse(a.FileName, ctx.Data.Read(a.SourceFile));
                    var img = sheet.Frames[a.Frame].Image;
                    string sheetName = Path.GetFileNameWithoutExtension(a.FileName);
                    var v = VectorImage.Create(a.Key, img, ctx.Palettes.ForAsset(a.FileName),
                        $"sheets/{sheetName}/{a.Frame}", $"svg/sheets/{sheetName}/{a.Frame}.svg");
                    if (v != null) images.Add((v, v.Hash(version)));
                    break;
                }
                case AssetKind.Ui when a.Key.StartsWith("ui:toolicon/", StringComparison.OrdinalIgnoreCase):
                {
                    if (!toolIcons.TryGetValue(a.SourceFile, out var icons))
                        toolIcons[a.SourceFile] = icons = ToolIcons.Parse(ctx.Data.Read(a.SourceFile));
                    string id = a.Key["ui:".Length..];
                    var v = VectorImage.Create(a.Key, icons[a.Frame], ctx.Palettes.Viceroy, $"ui/{id}", $"svg/ui/{id}.svg");
                    if (v != null) images.Add((v, v.Hash(version)));
                    break;
                }
                case AssetKind.Font:
                {
                    var font = AmigaFont.Parse(ctx.Data.Read(a.SourceFile));
                    string name = Path.GetFileName(Path.GetDirectoryName(a.SourceFile)!);
                    var f = new VectorFont(a.Key, name, a.Frame, font);
                    fonts.Add((f, f.Hash(version)));
                    break;
                }
                default:
                    ctx.Log.WriteLine($"[vector] {a.Key}: not supported by the vector pipeline, skipped");
                    skipped++;
                    break;
            }
        }

        var todoImages = images.Where(x => !ctx.IsUpToDate(x.Image.Key, x.Hash)).ToList();
        var todoFonts = fonts.Where(x => !ctx.IsUpToDate(x.Font.Key, x.Hash)).ToList();
        int upToDate = images.Count + fonts.Count - todoImages.Count - todoFonts.Count;
        ctx.Log.WriteLine($"[vector] {todoImages.Count} images, {todoFonts.Count} fonts to build ({upToDate} up to date, {skipped} skipped)");
        if (todoImages.Count + todoFonts.Count == 0) return;

        string python = PythonEnv.Ensure(ctx, Path.Combine(toolDir, "requirements.txt"));
        string work = Path.Combine(ctx.CacheDir, "vector-work", $"{Environment.ProcessId}-{Guid.NewGuid():N}"[..20]);
        Directory.CreateDirectory(work);
        try
        {
            // fonts are one job; images are split so all cores are used
            int parts = Math.Clamp(todoImages.Count / 24, 1, Environment.ProcessorCount);
            var jobs = new List<JsonObject>();
            for (int p = 0; p < parts; p++)
                jobs.Add(Job(ctx, work, jobs.Count, options, todoImages.Where((_, i) => i % parts == p).Select(x => x.Image.ToJson()), []));
            if (todoFonts.Count > 0)
                jobs.Add(Job(ctx, work, jobs.Count, options, [], todoFonts.Select(x => x.Font.ToJson())));
            Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, job =>
                PythonEnv.Run(python, [Path.Combine(toolDir, "vectorize.py"), (string)job["jobFile"]!], ctx.Log));

            var results = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var job in jobs)
                foreach (var line in File.ReadAllLines((string)job["results"]!))
                    if (JsonNode.Parse(line) is JsonObject r) results[(string)r["key"]!] = r;

            int ok = 0, failed = 0;
            foreach (var (img, hash) in todoImages)
            {
                if (!results.TryGetValue(img.Key, out var r) || r["error"] != null)
                {
                    ctx.Log.WriteLine($"[vector] {img.Key}: {r?["error"] ?? "no result"}");
                    failed++;
                    continue;
                }
                string? remap = (string?)r["remap"];
                if (remap == null && File.Exists(Path.Combine(ctx.PackDir, img.RemapFile))) File.Delete(Path.Combine(ctx.PackDir, img.RemapFile));
                ctx.Manifest.Set(img.Key, new ManifestEntry
                {
                    File = (string)r["png"]!, Remap = remap, Svg = (string)r["svg"]!, Method = MethodImage, InputHash = hash,
                });
                ok++;
            }
            foreach (var (font, hash) in todoFonts)
            {
                if (!results.TryGetValue(font.Key, out var r) || r["error"] != null)
                {
                    ctx.Log.WriteLine($"[vector] {font.Key}: {r?["error"] ?? "no result"}");
                    failed++;
                    continue;
                }
                ctx.Manifest.Set(font.Key, new ManifestEntry
                {
                    File = (string)r["ttf"]!, Kind = "ttf", Svg = (string?)r["svg"], Method = FontMethod(options), InputHash = hash,
                    Extra = new JsonObject { ["em"] = font.Font.YSize, ["baseline"] = font.Font.Baseline },
                });
                ok++;
            }
            ctx.Log.WriteLine($"[vector] built {ok}, failed {failed}");
            if (failed > 0 && ok == 0) throw new InvalidOperationException("vector pipeline: every item failed.");
        }
        finally
        {
            if (!ctx.Options.ContainsKey("vector.keep-work")) Directory.Delete(work, recursive: true);
        }
    }

    private static JsonObject Job(EnhanceContext ctx, string work, int n, JsonObject options, IEnumerable<JsonObject> images, IEnumerable<JsonObject> fonts)
    {
        string jobFile = Path.Combine(work, $"job{n}.json"), results = Path.Combine(work, $"results{n}.jsonl");
        var job = new JsonObject
        {
            ["scale"] = ctx.Scale,
            ["packDir"] = ctx.PackDir,
            ["results"] = results,
            ["options"] = options.DeepClone(),
            ["images"] = new JsonArray([.. images]),
            ["fonts"] = new JsonArray([.. fonts]),
        };
        File.WriteAllText(jobFile, job.ToJsonString());
        File.WriteAllText(results, "");
        return new JsonObject { ["jobFile"] = jobFile, ["results"] = results };
    }

    /// <summary><c>--set vector.&lt;option&gt;=value</c> → depixelize.Options (e.g. <c>vector.smooth_all=1</c>).</summary>
    /// <summary>Fonts are stroked along the pixel skeleton unless <c>--set vector.font_outline=depixelize</c>.</summary>
    private static string FontMethod(JsonObject options) =>
        string.Equals((string?)options["font_outline"], "depixelize", StringComparison.OrdinalIgnoreCase) ? MethodFontTraced : MethodFont;

    private static JsonObject PythonOptions(EnhanceContext ctx)
    {
        var o = new JsonObject();
        foreach (var (k, v) in ctx.Options.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (k.StartsWith("vector.", StringComparison.OrdinalIgnoreCase) && k != "vector.keep-work") o[k["vector.".Length..]] = v;
        return o;
    }

    /// <summary>Changes to the helper scripts, options or scale invalidate every vector entry.</summary>
    private static string ScriptVersion(string toolDir, JsonObject options, int scale)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var f in new[] { "depixelize.py", "strokefont.py", "vectorize.py" })
        {
            string p = Path.Combine(toolDir, f);
            if (!File.Exists(p)) throw new FileNotFoundException($"Vector helper {f} not found in {toolDir}.", p);
            sha.AppendData(File.ReadAllBytes(p));
        }
        sha.AppendData(Encoding.UTF8.GetBytes(options.ToJsonString() + "|" + scale));
        return Convert.ToHexStringLower(sha.GetHashAndReset())[..16];
    }

    internal static string Hash(string version, params byte[][] parts)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes(version));
        foreach (var p in parts) { sha.AppendData(BitConverter.GetBytes(p.Length)); sha.AppendData(p); }
        return Convert.ToHexStringLower(sha.GetHashAndReset())[..24];
    }
}

/// <summary>One indexed image to vectorize (a sprite frame or a tool icon).</summary>
internal sealed record VectorImage(string Key, IndexedImage Image, Palette Palette, string BaseFile, string SvgFile)
{
    public string PngFile => BaseFile + ".png";
    public string RemapFile => BaseFile + ".remap.png";

    public static VectorImage? Create(string key, IndexedImage img, Palette palette, string baseFile, string svgFile) =>
        img.Width <= 0 || img.Height <= 0 ? null : new VectorImage(key, img, palette, baseFile, svgFile);

    public string Hash(string version) => VectorPipeline.Hash(version,
        Encoding.UTF8.GetBytes($"{Key}|{Image.Width}x{Image.Height}|{BaseFile}|{SvgFile}"), Image.Pixels,
        Encoding.UTF8.GetBytes(string.Join(",", Palette.Colors.Select(c => c.ToString()))));

    public JsonObject ToJson() => new()
    {
        ["key"] = Key,
        ["width"] = Image.Width,
        ["height"] = Image.Height,
        ["pixels"] = new JsonArray([.. Image.Pixels.Select(p => (JsonNode)(int)p)]),
        ["palette"] = new JsonArray([.. Palette.Colors.Select(c => (JsonNode)c.ToString())]),
        ["remappable"] = new JsonArray([.. VectorPipeline.RemappableIndices.Select(i => (JsonNode)i)]),
        ["svg"] = SvgFile,
        ["png"] = PngFile,
        ["remap"] = RemapFile,
    };
}

/// <summary>An Amiga diskfont to convert to TrueType (<c>fonts/&lt;name&gt;-&lt;size&gt;.ttf</c>).</summary>
internal sealed record VectorFont(string Key, string Name, int Size, AmigaFont Font)
{
    public string TtfFile => $"fonts/{Name}-{Size}.ttf";
    public string SvgFile => $"svg/fonts/{Name}-{Size}.svg";

    public string Hash(string version) => VectorPipeline.Hash(version, Encoding.UTF8.GetBytes(ToJson().ToJsonString()));

    public JsonObject ToJson()
    {
        var rows = new JsonArray();
        for (int y = 0; y < Font.Strike.Height; y++)
        {
            var sb = new StringBuilder(Font.Strike.Width);
            for (int x = 0; x < Font.Strike.Width; x++) sb.Append(Font.Strike[x, y] != 0 ? '1' : '0');
            rows.Add(sb.ToString());
        }
        return new JsonObject
        {
            ["key"] = Key,
            ["name"] = Name,
            ["ySize"] = Font.YSize,
            ["xSize"] = Font.XSize,
            ["baseline"] = Font.Baseline,
            ["proportional"] = Font.Proportional,
            ["strikeWidth"] = Font.Strike.Width,
            ["strike"] = rows,
            ["glyphs"] = new JsonArray([.. Font.Glyphs.Select(g => (JsonNode)new JsonObject
            {
                ["code"] = g.Code, ["bitOffset"] = g.BitOffset, ["bitWidth"] = g.BitWidth,
                ["spacing"] = g.Spacing, ["kerning"] = g.Kerning,
            })]),
            ["ttf"] = TtfFile,
            ["svg"] = SvgFile,
        };
    }
}
