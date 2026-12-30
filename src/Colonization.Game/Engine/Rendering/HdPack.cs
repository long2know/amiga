using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine.Rendering;

/// <summary>One manifest entry of an HD pack (docs/ENHANCED.md); unknown properties stay in <see cref="Json"/>.</summary>
public sealed record HdPackEntry(string Key, string? File, string? Remap, string? Kind, string? Method, JsonObject Json);

/// <summary>An HD image: straight RGBA at <c>scale ×</c> the original box, with the optional remap layer (255 = not remapped).</summary>
public sealed class HdImage(int width, int height, byte[] rgba, byte[]? remap)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public byte[] Rgba { get; } = rgba;
    public byte[]? Remap { get; } = remap;
}

/// <summary>A pack font: a TrueType font (<c>kind: ttf</c>) or an HD glyph atlas (<c>kind: atlas</c>, png + json).</summary>
public sealed class HdFont
{
    public TrueTypeFont? Vector { get; init; }
    public HdImage? Atlas { get; init; }
    /// <summary>Atlas glyph rectangles (HD pixels) by character code; the rectangle's origin is the glyph's top-left
    /// at the Amiga pen position before kerning (the same origin as a vector glyph).</summary>
    public Dictionary<int, Rect>? Glyphs { get; init; }
}

/// <summary>
/// A loaded HD asset pack: the manifest plus lazily decoded entries (thread-safe). The pack lives in a directory
/// (default <c>enhanced-pack/</c> next to the game data, or <c>COLONIZATION_HDPACK</c>).
/// </summary>
public sealed class HdPack
{
    public const string EnvironmentVariable = "COLONIZATION_HDPACK";

    private readonly ConcurrentDictionary<string, HdImage?> _images = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, HdFont?> _fonts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SvgRaster?> _vectors = new(StringComparer.OrdinalIgnoreCase);

    public string Directory { get; }
    public int Scale { get; }
    public string? Generator { get; }
    public IReadOnlyDictionary<string, HdPackEntry> Entries { get; }

    private HdPack(string dir, int scale, string? generator, Dictionary<string, HdPackEntry> entries)
    {
        Directory = dir;
        Scale = scale;
        Generator = generator;
        Entries = entries;
    }

    /// <summary>The pack directory to use for game data at <paramref name="dataPath"/>: <c>COLONIZATION_HDPACK</c>,
    /// else <c>enhanced-pack/</c> next to the archive / inside the install folder; null when none has a manifest.</summary>
    public static string? Locate(string? dataPath)
    {
        var candidates = new List<string>();
        string? env = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(env)) candidates.Add(env);
        if (!string.IsNullOrEmpty(dataPath))
        {
            string full = Path.GetFullPath(dataPath);
            if (System.IO.Directory.Exists(full)) candidates.Add(Path.Combine(full, "enhanced-pack"));
            string? parent = Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar));
            if (parent != null) candidates.Add(Path.Combine(parent, "enhanced-pack"));
        }
        return candidates.FirstOrDefault(d => File.Exists(Path.Combine(d, "manifest.json")));
    }

    public static HdPack Load(string dir)
    {
        var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "manifest.json")))!.AsObject();
        int scale = (int?)doc["scale"] ?? throw new InvalidDataException("manifest.json has no scale.");
        if (scale < 1 || scale > 16) throw new InvalidDataException($"Unsupported pack scale {scale}.");
        var entries = new Dictionary<string, HdPackEntry>(StringComparer.OrdinalIgnoreCase);
        if (doc["entries"] is JsonObject es)
            foreach (var (key, v) in es)
                if (v is JsonObject o)
                    entries[key] = new HdPackEntry(key, (string?)o["file"], (string?)o["remap"], (string?)o["kind"], (string?)o["method"], o);
        return new HdPack(dir, scale, (string?)doc["generator"], entries);
    }

    public bool Has(string key) => Entries.ContainsKey(key);

    private string FilePath(string rel) => Path.Combine(Directory, rel.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>The decoded image of <paramref name="key"/>, or null when missing/unreadable.</summary>
    public HdImage? Image(string key) => _images.GetOrAdd(key, k =>
    {
        if (!Entries.TryGetValue(k, out var e) || e.File == null || e.Kind is "ttf" or "otf" or "atlas") return null;
        try
        {
            var png = PngReader.Read(FilePath(e.File));
            byte[]? remap = null;
            if (e.Remap != null)
            {
                var r = PngReader.Read(FilePath(e.Remap));
                if (r.Width == png.Width && r.Height == png.Height)
                    remap = r.Channels == 1 ? r.Data : [.. Enumerable.Range(0, r.Width * r.Height).Select(i => r.Data[i * 4])];
            }
            return new HdImage(png.Width, png.Height, png.ToRgba(), remap);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    });

    /// <summary>
    /// The vector source (<c>"svg"</c>) of image entry <paramref name="key"/>, or null (none, unreadable or unsupported):
    /// renderers rasterize it at the output scale instead of resampling the PNG (whose remap layer still applies).
    /// </summary>
    public SvgRaster? Vector(string key) => _vectors.GetOrAdd(key, k =>
    {
        if (!Entries.TryGetValue(k, out var e) || e.Kind is "ttf" or "otf" or "atlas") return null;
        try
        {
            if ((e.Json["svg"] as System.Text.Json.Nodes.JsonValue)?.TryGetValue(out string? svg) != true || svg == null) return null;
            return SvgRaster.Parse(File.ReadAllText(FilePath(svg)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    });

    /// <summary>The font of <paramref name="key"/> (<c>font:fonttiny/8</c>), or null.</summary>
    public HdFont? Font(string key) => _fonts.GetOrAdd(key, k =>
    {
        if (!Entries.TryGetValue(k, out var e) || e.File == null) return null;
        try
        {
            string path = FilePath(e.File);
            if (e.Kind is "ttf" or "otf" || path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase))
                return new HdFont { Vector = new TrueTypeFont(File.ReadAllBytes(path)) };
            string? glyphs = (string?)e.Json["glyphs"];
            if (glyphs == null) return null;
            var png = PngReader.Read(path);
            var map = new Dictionary<int, Rect>();
            var g = JsonNode.Parse(File.ReadAllText(FilePath(glyphs)))!["glyphs"]!.AsObject();
            foreach (var (code, v) in g)
                if (int.TryParse(code, out int c) && v is JsonArray a && a.Count >= 4)
                    map[c] = new Rect((int)a[0]!, (int)a[1]!, (int)a[2]!, (int)a[3]!);
            return new HdFont { Atlas = new HdImage(png.Width, png.Height, png.ToRgba(), null), Glyphs = map };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException
                                       or IndexOutOfRangeException or ArgumentException or NullReferenceException)
        {
            return null;
        }
    });
}
