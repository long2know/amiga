namespace Colonization.Game.Engine.Rendering;

/// <summary>How an image or text command of a draw list is served by an HD pack.</summary>
public enum CoverageKind
{
    /// <summary>Tagged asset with a usable pack entry.</summary>
    Hit,
    /// <summary>Tagged asset without a (usable) pack entry: drawn from the original, upscaled.</summary>
    Miss,
    /// <summary>Untagged bitmap (composited buffer, generated image): never in a pack.</summary>
    Raw,
    /// <summary>Untagged generated image marked smooth (<see cref="AssetTags.MarkSmooth"/>): drawn de-dithered and
    /// interpolated; no pack entry expected.</summary>
    Generated,
}

/// <summary>Per-key counters of one <see cref="PackCoverage"/> analysis.</summary>
public sealed record CoverageEntry(string Key, CoverageKind Kind, string? Reason)
{
    public int Count { get; set; }
    public int Pixels { get; set; }
}

/// <summary>
/// Pack hit/miss statistics of draw lists (docs/ENHANCED.md B): every image, silhouette, tile, copy and text run is
/// classified as served by a pack entry, a tagged asset missing from the pack, an untagged raw bitmap (keyed
/// <c>raw:W×H</c>) or a smooth generated image (<c>smooth:W×H</c>). Used by the desktop log, the web debug endpoint and the coverage tests.
/// </summary>
public sealed class PackCoverage
{
    private readonly Dictionary<string, CoverageEntry> _entries = new();

    public IEnumerable<CoverageEntry> Entries => _entries.Values;
    public int Hits => Sum(CoverageKind.Hit);
    public int Misses => Sum(CoverageKind.Miss);
    public int Raw => Sum(CoverageKind.Raw);
    public int RawPixels => _entries.Values.Where(e => e.Kind == CoverageKind.Raw).Sum(e => e.Pixels);

    private int Sum(CoverageKind k) => _entries.Values.Where(e => e.Kind == k).Sum(e => e.Count);

    /// <summary>Adds the commands of <paramref name="list"/> (recursively for magnified sub-lists).</summary>
    public PackCoverage Add(DrawList list, HdPack? pack)
    {
        foreach (var c in list.Commands)
        {
            switch (c.Op)
            {
                case DrawOp.Image or DrawOp.Solid or DrawOp.Tiled or DrawOp.Copy:
                {
                    var img = c.Image!;
                    int area = Math.Max(0, c.Bounds.W) * Math.Max(0, c.Bounds.H);
                    if (area == 0) break;
                    var tag = c.Tag;
                    if (tag == null)
                    {
                        bool smooth = AssetTags.IsSmooth(img);
                        Count($"{(smooth ? "smooth" : "raw")}:{img.Width}x{img.Height}", smooth ? CoverageKind.Generated : CoverageKind.Raw, null, area);
                        break;
                    }
                    string? reason = ImageMiss(pack, tag.Key, img);
                    Count(tag.Key, reason == null ? CoverageKind.Hit : CoverageKind.Miss, reason, area);
                    break;
                }
                case DrawOp.Text when !string.IsNullOrEmpty(c.Text):
                {
                    string key = c.Font!.Key;
                    var f = pack?.Has(key) == true ? pack.Font(key) : null;
                    string? reason = pack == null ? "no pack" : f == null ? "no entry" : f.Vector == null && f.Atlas == null ? "unreadable" : null;
                    Count(key, reason == null ? CoverageKind.Hit : CoverageKind.Miss, reason, c.Text.Length);
                    break;
                }
                case DrawOp.Magnify: Add(c.Sub!, pack); break;
            }
        }
        return this;
    }

    /// <summary>Why <paramref name="key"/> is not served by <paramref name="pack"/> (null = it is).</summary>
    public static string? ImageMiss(HdPack? pack, string key, Formats.Graphics.IndexedImage img)
    {
        if (pack == null) return "no pack";
        if (!pack.Has(key)) return "no entry";
        var hd = pack.Image(key);
        if (hd == null) return "unreadable";
        if (hd.Width * img.Height != hd.Height * img.Width) return $"aspect {hd.Width}x{hd.Height} vs {img.Width}x{img.Height}";
        return null;
    }

    private void Count(string key, CoverageKind kind, string? reason, int pixels)
    {
        if (!_entries.TryGetValue(key, out var e)) _entries[key] = e = new CoverageEntry(key, kind, reason);
        e.Count++;
        e.Pixels += pixels;
    }

    /// <summary>One-line summary plus the misses and largest raw bitmaps.</summary>
    public string Describe(int top = 8)
    {
        var misses = _entries.Values.Where(e => e.Kind == CoverageKind.Miss).OrderByDescending(e => e.Pixels).Take(top)
            .Select(e => $"{e.Key} ({e.Reason})");
        var raws = _entries.Values.Where(e => e.Kind == CoverageKind.Raw).OrderByDescending(e => e.Pixels).Take(top)
            .Select(e => $"{e.Key}×{e.Count}");
        return $"pack hits {Hits}, misses {Misses} [{string.Join(", ", misses)}], raw {Raw} / {RawPixels} px [{string.Join(", ", raws)}]";
    }

    /// <summary>Text dump of a list (one command per line, nested lists indented) for diagnostics.</summary>
    public static string Dump(DrawList list, HdPack? pack)
    {
        var sb = new System.Text.StringBuilder();
        void Walk(DrawList l, string indent)
        {
            for (int i = 0; i < l.Commands.Count; i++)
            {
                var c = l.Commands[i];
                sb.Append(indent).Append(i).Append(' ').Append(c.Op).Append(' ').Append(c.X).Append(',').Append(c.Y);
                if (c.Image != null)
                {
                    var tag = c.Tag;
                    sb.Append(' ').Append(c.Image.Width).Append('x').Append(c.Image.Height).Append(' ')
                        .Append(tag?.Key ?? "raw");
                    if (tag != null && ImageMiss(pack, tag.Key, c.Image) is { } why) sb.Append(" MISS(").Append(why).Append(')');
                    if (c.Remap != null) sb.Append(" remap");
                }
                if (c.Op is DrawOp.Fill or DrawOp.Xor or DrawOp.Tiled or DrawOp.Copy or DrawOp.Magnify) sb.Append(' ').Append(c.W).Append('x').Append(c.H);
                if (c.Op is DrawOp.Fill or DrawOp.Solid or DrawOp.Text or DrawOp.Line) sb.Append(" c").Append(c.Color);
                if (c.Text != null) sb.Append(' ').Append(c.Font!.Key).Append(" \"").Append(c.Text).Append('"');
                sb.Append(" clip ").Append(c.Clip.X).Append(',').Append(c.Clip.Y).Append(' ').Append(c.Clip.W).Append('x').Append(c.Clip.H).AppendLine();
                if (c.Sub != null) Walk(c.Sub, indent + "  ");
            }
        }
        Walk(list, "");
        return sb.ToString();
    }
}
