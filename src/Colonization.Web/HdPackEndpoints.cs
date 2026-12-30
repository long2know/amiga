using System.Text.Json.Nodes;
using Colonization.Game.Engine.Rendering;
using Microsoft.AspNetCore.StaticFiles;

namespace Colonization.Web;

/// <summary>
/// Serves the HD pack of the Enhanced display mode (docs/ENHANCED.md, docs/WEB.md) at <c>/hdpack/</c>:
/// <c>manifest.json</c> plus exactly the files its entries reference (PNG images/remap layers, SVG vectors, fonts, glyph tables),
/// immutable-cached and ETagged. Nothing else in the pack directory — and never the original game data — is served.
/// Without a pack <c>/hdpack/manifest.json</c> is 404 and clients upscale the original assets themselves.
/// </summary>
public static class HdPackEndpoints
{
    private static readonly FileExtensionContentTypeProvider Types = new();

    /// <summary>The pack directory: <c>Colonization:HdPackPath</c>, <c>$COLONIZATION_HDPACK</c> or <c>enhanced-pack/</c> next to the data.</summary>
    public static string? Locate(WebHostSettings settings, string? dataPath) =>
        !string.IsNullOrWhiteSpace(settings.HdPackPath)
            ? File.Exists(Path.Combine(settings.HdPackPath, "manifest.json")) ? Path.GetFullPath(settings.HdPackPath) : null
            : HdPack.Locate(dataPath) is { } d ? Path.GetFullPath(d) : null;

    /// <summary>Relative paths a client may fetch: the manifest and every file referenced by an entry.</summary>
    public static HashSet<string> AllowedFiles(string dir)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "manifest.json" };
        var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "manifest.json")))?["entries"] as JsonObject;
        foreach (var (_, e) in doc ?? [])
            foreach (string prop in new[] { "file", "remap", "glyphs", "svg" })
                if (e?[prop] is JsonValue v && v.TryGetValue(out string? rel) && IsSafe(rel))
                    allowed.Add(rel);
        return allowed;
    }

    private static bool IsSafe(string rel) =>
        rel.Length is > 0 and < 256 && !rel.Contains("..") && !rel.Contains('\\') && !rel.StartsWith('/') && !rel.Contains(':') &&
        Path.GetExtension(rel).ToLowerInvariant() is ".png" or ".json" or ".ttf" or ".otf" or ".webp" or ".svg";

    /// <summary>The served pack (lazily loaded; used by the pack-coverage diagnostics of /debug/sessions).</summary>
    public static HdPack? Pack => _pack?.Value;
    private static Lazy<HdPack?>? _pack;

    public static void Map(WebApplication app, string? dir, ILogger log)
    {
        _pack = dir == null ? null : new Lazy<HdPack?>(() =>
        {
            try { return HdPack.Load(dir); }
            catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException) { return null; }
        });
        if (dir == null)
        {
            app.MapGet("/hdpack/{**path}", () => Results.NotFound());
            return;
        }
        var allowed = AllowedFiles(dir);
        log.LogInformation("HD pack: {Dir} ({Count} files)", dir, allowed.Count);
        app.MapGet("/hdpack/{**path}", (HttpContext ctx, string path) =>
        {
            if (!allowed.Contains(path)) return Results.NotFound();
            string full = Path.GetFullPath(Path.Combine(dir, path));
            if (!full.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(full)) return Results.NotFound();
            var info = new FileInfo(full);
            // The manifest may change with a rebuilt pack (revalidate); entry files are content-addressed by its inputHash.
            ctx.Response.Headers.CacheControl = path == "manifest.json" ? "no-cache" : "public, max-age=86400";
            // SVGs are only rendered as images; forbid scripts/external loads if one is ever opened directly.
            if (path.EndsWith(".svg", StringComparison.Ordinal))
                ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
            if (!Types.TryGetContentType(full, out string? type)) type = path.EndsWith(".ttf") ? "font/ttf" : "application/octet-stream";
            return Results.File(full, type, lastModified: info.LastWriteTimeUtc,
                entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}\""));
        });
    }
}
