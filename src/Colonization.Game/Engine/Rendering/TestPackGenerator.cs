using System.Text.Json;
using System.Text.Json.Nodes;
using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine.Rendering;

/// <summary>
/// Builds a small HD pack for testing the enhanced renderer before a real pack exists: nearest-neighbour upscales of
/// every sprite sheet frame, picture and tool icon (baked with the asset's default palette, as the contract requires),
/// identity remap layers for the tool icons, HD glyph atlases for the fonts, and a few visibly <em>marked</em> entries
/// (a fine diagonal hatch only expressible at HD) so screenshots prove that pack entries are being used.
/// </summary>
public static class TestPackGenerator
{
    /// <summary>Keys that get the visible HD hatch.</summary>
    public static readonly string[] MarkedKeys = ["sheet:Terrain.ss/0", "sheet:Terrain.ss/1", "pik:Title", "ui:toolicon/1/0"];

    /// <summary>Writes the pack to <paramref name="dir"/>; returns the number of entries.</summary>
    public static int Generate(GameAssets assets, string dir, int scale = 4, IEnumerable<string>? onlyPrefixes = null)
    {
        Directory.CreateDirectory(dir);
        var prefixes = onlyPrefixes?.ToArray();
        var entries = new JsonObject();
        bool Want(string key) => prefixes == null || prefixes.Any(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        var marked = new HashSet<string>(MarkedKeys, StringComparer.OrdinalIgnoreCase);

        void Write(string key, IndexedImage img, Palette pal, bool remap)
        {
            if (!Want(key)) return;
            string rel = "img/" + SafeName(key) + ".png";
            int w = img.Width * scale, h = img.Height * scale;
            var rgba = new byte[w * h * 4];
            var gray = remap ? new byte[w * h] : null;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte p = img[x / scale, y / scale];
                    int o = y * w + x;
                    if (gray != null) gray[o] = p < 32 ? p : (byte)255;
                    if (p == IndexedImage.Transparent) continue;
                    var c = pal[p];
                    if (marked.Contains(key) && (x + y) % (scale * 2) == 0) c = new Rgb((byte)(255 - c.R), (byte)(c.G / 2), (byte)(255 - c.B));
                    rgba[o * 4] = c.R; rgba[o * 4 + 1] = c.G; rgba[o * 4 + 2] = c.B; rgba[o * 4 + 3] = 255;
                }
            Directory.CreateDirectory(Path.Combine(dir, "img"));
            PngWriter.WriteRgba(Path.Combine(dir, rel), w, h, rgba);
            var e = new JsonObject { ["file"] = rel, ["method"] = marked.Contains(key) ? "test-nearest-marked" : "test-nearest" };
            if (gray != null)
            {
                string rr = "remap/" + SafeName(key) + ".png";
                Directory.CreateDirectory(Path.Combine(dir, "remap"));
                PngWriter.WriteGray(Path.Combine(dir, rr), w, h, gray);
                e["remap"] = rr;
            }
            entries[key] = e;
        }

        foreach (string f in assets.Data.Files)
        {
            if (!f.StartsWith("Exe/", StringComparison.OrdinalIgnoreCase)) continue;
            string file = f[4..];
            try
            {
                if (file.EndsWith(".ss", StringComparison.OrdinalIgnoreCase))
                {
                    var sheet = assets.Sheet(file);
                    var pal = assets.Palette(file);
                    for (int i = 0; i < sheet.Frames.Count; i++)
                        if (sheet.Frames[i].Width > 0 && sheet.Frames[i].Height > 0) Write($"sheet:{file}/{i}", sheet.Frames[i].Image, pal, false);
                }
                else if (file.EndsWith(".pik", StringComparison.OrdinalIgnoreCase))
                    Write("pik:" + Path.GetFileNameWithoutExtension(file), assets.Picture(file).Image, assets.Palette(file), false);
            }
            catch (Exception ex) when (ex is InvalidDataException or IndexOutOfRangeException or ArgumentException or FileNotFoundException)
            {
                // Not a parsable asset (e.g. a differently formatted file with the same extension): no entry.
            }
        }
        foreach (int set in new[] { 1, 2 })
        {
            var icons = assets.ToolIcons(set);
            var pal = assets.Palette(set == 2 ? "ToolIcons2.dat" : "ToolIcons.dat");
            for (int i = 0; i < icons.Count; i++) Write($"ui:toolicon/{set}/{i}", icons[i], pal, true);
        }
        foreach (var (name, size) in new[] { ("fonttiny", 6), ("fonttiny", 8), ("fontintr", 9) })
        {
            string key = $"font:{name}/{size}";
            if (Want(key)) entries[key] = FontAtlas(assets.Font(name, size), dir, scale);
        }

        var manifest = new JsonObject
        {
            ["format"] = 1,
            ["scale"] = scale,
            ["generator"] = "colonization-test-pack",
            ["entries"] = entries,
        };
        File.WriteAllText(Path.Combine(dir, "manifest.json"), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return entries.Count;
    }

    /// <summary>A white-on-transparent HD glyph atlas with slightly rounded (2×2-subsampled) glyph edges.</summary>
    private static JsonObject FontAtlas(BitmapFont font, string dir, int scale)
    {
        int lo = font.Source.LoChar, hi = font.Source.HiChar;
        int cell = 0;
        for (int c = lo; c <= hi; c++) cell = Math.Max(cell, Math.Max(font.Extent(((char)c).ToString()).Max, 1));
        cell = Math.Max(cell, font.Height) + 2;
        int cols = 16, rows = (hi - lo + 2 + cols - 1) / cols;
        int aw = cols * cell * scale, ah = rows * font.Height * scale;
        var rgba = new byte[aw * ah * 4];
        var glyphs = new JsonObject();
        for (int k = 0; k <= hi - lo + 1; k++)
        {
            int code = k <= hi - lo ? lo + k : -1;
            int gx = k % cols * cell * scale, gy = k / cols * font.Height * scale;
            var on = new HashSet<(int, int)>();
            string s = code < 0 ? "\u0001" : ((char)code).ToString();
            font.Rasterize(s, 0, 0, (x, y) => on.Add((x, y)));
            foreach (var (x, y) in on)
                for (int v = 0; v < scale; v++)
                    for (int u = 0; u < scale; u++)
                    {
                        // Cut the outer HD corner of an isolated pixel corner: a cheap "smoothed" look.
                        bool left = u == 0, right = u == scale - 1, top = v == 0, bottom = v == scale - 1;
                        bool cut = (left && top && !on.Contains((x - 1, y)) && !on.Contains((x, y - 1))) ||
                                   (right && top && !on.Contains((x + 1, y)) && !on.Contains((x, y - 1))) ||
                                   (left && bottom && !on.Contains((x - 1, y)) && !on.Contains((x, y + 1))) ||
                                   (right && bottom && !on.Contains((x + 1, y)) && !on.Contains((x, y + 1)));
                        int px = gx + x * scale + u, py = gy + y * scale + v;
                        if (px < 0 || py < 0 || px >= aw || py >= ah) continue;
                        int o = (py * aw + px) * 4;
                        rgba[o] = rgba[o + 1] = rgba[o + 2] = 255;
                        rgba[o + 3] = cut ? (byte)96 : (byte)255;
                    }
            glyphs[code.ToString()] = new JsonArray(gx, gy, cell * scale, font.Height * scale);
        }
        string name = SafeName(font.Key);
        Directory.CreateDirectory(Path.Combine(dir, "fonts"));
        PngWriter.WriteRgba(Path.Combine(dir, "fonts", name + ".png"), aw, ah, rgba);
        File.WriteAllText(Path.Combine(dir, "fonts", name + ".json"), new JsonObject { ["glyphs"] = glyphs }.ToJsonString());
        return new JsonObject
        {
            ["file"] = $"fonts/{name}.png", ["kind"] = "atlas", ["glyphs"] = $"fonts/{name}.json",
            ["em"] = font.Height, ["baseline"] = font.Baseline, ["method"] = "test-atlas",
        };
    }

    public static string SafeName(string key) =>
        string.Concat(key.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' ? c : '_'));
}
