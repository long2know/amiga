using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine.Rendering;

/// <summary>
/// Records the draw list of one <see cref="Surface"/>: the commands that, replayed in order, reproduce its current
/// content. The list persists across frames (the screen is not cleared between frames) and is compacted by dropping
/// commands whose every written pixel is overwritten by later opaque commands.
/// </summary>
internal sealed class SurfaceRecorder
{
    private const int MinCompact = 256;

    private readonly Surface _s;
    private readonly List<DrawCommand> _cmds = [];
    private readonly List<int> _px = [];
    private int _compactAt = MinCompact;

    public SurfaceRecorder(Surface s)
    {
        _s = s;
        _cmds.Add(BaseOf(s));
    }

    private SurfaceRecorder(Surface s, IEnumerable<DrawCommand> cmds)
    {
        _s = s;
        _cmds.AddRange(cmds);
    }

    private Rect Bounds => new(0, 0, _s.Width, _s.Height);

    /// <summary>A uniform surface becomes one fill, anything else a raw copy of its pixels.</summary>
    private static DrawCommand BaseOf(Surface s)
    {
        var px = s.Image.Pixels;
        byte first = px.Length > 0 ? px[0] : (byte)0;
        if (Array.TrueForAll(px, p => p == first) && first != IndexedImage.Transparent)
            return new DrawCommand { Op = DrawOp.Fill, Clip = new Rect(0, 0, s.Width, s.Height), W = s.Width, H = s.Height, Color = first };
        var full = new Rect(0, 0, s.Width, s.Height);
        return RawCopy(s.Image, full, full);
    }

    public static DrawList RawList(Surface s) => new(s.Width, s.Height, [BaseOf(s)]);

    public static SurfaceRecorder FromCrop(Surface target, DrawList source, int x, int y)
    {
        var clip = new Rect(0, 0, target.Width, target.Height);
        var r = new SurfaceRecorder(target, source.Commands.Select(c => c.Translate(-x, -y, clip)).Where(c => !c.Bounds.IsEmpty));
        if (r._cmds.Count == 0) r._cmds.Add(BaseOf(target));
        return r;
    }

    /// <summary>Tagged (immutable asset) images are referenced; anything else is copied (keeping a smooth mark), since it may change later.</summary>
    public static IndexedImage Stable(IndexedImage img)
    {
        if (AssetTags.Get(img) != null) return img;
        var copy = new IndexedImage(img.Width, img.Height, (byte[])img.Pixels.Clone());
        if (AssetTags.IsSmooth(img)) AssetTags.MarkSmooth(copy);
        return copy;
    }

    public static byte[]? CopyRemap(ReadOnlySpan<byte> remap)
    {
        if (remap.IsEmpty) return null;
        var r = new byte[32];
        for (int i = 0; i < 32; i++) r[i] = i < remap.Length ? remap[i] : (byte)i;
        return r;
    }

    /// <summary>Opaque copy of <paramref name="src"/>'s rectangle <paramref name="s"/> to <paramref name="d"/> (same size).</summary>
    public static DrawCommand RawCopy(IndexedImage src, Rect s, Rect d)
    {
        if (AssetTags.Get(src) != null)
            return new DrawCommand { Op = DrawOp.Copy, Clip = d, Image = src, X = d.X, Y = d.Y, W = d.W, H = d.H, X2 = s.X, Y2 = s.Y };
        var img = new IndexedImage(s.W, s.H);
        for (int y = 0; y < s.H; y++) Array.Copy(src.Pixels, (s.Y + y) * src.Width + s.X, img.Pixels, y * s.W, s.W);
        if (AssetTags.IsSmooth(src)) AssetTags.MarkSmooth(img);
        return new DrawCommand { Op = DrawOp.Copy, Clip = d, Image = img, X = d.X, Y = d.Y, W = d.W, H = d.H };
    }

    public void Reset(DrawCommand c)
    {
        _px.Clear();
        _cmds.Clear();
        _cmds.Add(c);
        _compactAt = MinCompact;
    }

    public void Add(DrawCommand c)
    {
        Flush();
        if (c.Bounds.IsEmpty) return;
        _cmds.Add(c);
        if (_cmds.Count >= _compactAt)
        {
            Compact();
            _compactAt = Math.Max(MinCompact, _cmds.Count * 2);
        }
    }

    public void AddPixel(int x, int y, byte color) => _px.Add(x | y << 12 | color << 24);

    private void Flush()
    {
        if (_px.Count == 0) return;
        var pts = _px.ToArray();
        _px.Clear();
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (int p in pts)
        {
            int x = p & 0xFFF, y = p >> 12 & 0xFFF;
            x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
        }
        _cmds.Add(new DrawCommand { Op = DrawOp.Pixels, Clip = new Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1), Points = pts });
    }

    /// <summary>Copy from another surface: its list is flattened into this one (translated and clipped to the target).</summary>
    public void AddSurfaceCopy(Surface src, Rect s, Rect d)
    {
        if (src.Recorder == null || ReferenceEquals(src, _s))
        {
            Add(RawCopy(src.Image, s, d));
            return;
        }
        var list = src.Recorder.Capture(repair: true);
        foreach (var c in list.Commands) Add(c.Translate(d.X - s.X, d.Y - s.Y, d));
    }

    public void AddRawRegion(Surface s, Rect r) => Add(RawCopy(s.Image, r, r));

    /// <summary>The current list (compacted). With <paramref name="repair"/>, pixels it does not reproduce are patched.</summary>
    public DrawList Capture(bool repair)
    {
        Flush();
        Compact();
        var list = new DrawList(_s.Width, _s.Height, [.. _cmds]);
        if (!repair) return list;
        var replay = DrawListReplayer.Replay(list).Pixels;
        var actual = _s.Image.Pixels;
        int w = _s.Width, n = 0, x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int i = 0; i < actual.Length; i++)
        {
            if (replay[i] == actual[i]) continue;
            n++;
            int x = i % w, y = i / w;
            x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
        }
        if (n == 0) return list;
        var r = new Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        _cmds.Add(RawCopy(_s.Image, r, r));
        return new DrawList(_s.Width, _s.Height, [.. _cmds]) { RepairedPixels = n };
    }

    /// <summary>Drops every command all of whose written pixels are overwritten by later opaque commands.</summary>
    private void Compact()
    {
        int w = _s.Width, h = _s.Height, total = w * h, covered = 0;
        if (_cmds.Count <= 1 || total == 0) return;
        var mask = new bool[total];
        var scratch = new Surface(w, h);
        Array.Fill(scratch.Image.Pixels, (byte)0xFF);
        var px = scratch.Image.Pixels;
        var keep = new List<DrawCommand>(_cmds.Count);
        for (int i = _cmds.Count - 1; i >= 0 && covered < total; i--)
        {
            var c = _cmds[i];
            var b = c.Bounds;
            if (b.IsEmpty || AllCovered(mask, w, b)) continue;
            DrawListReplayer.Apply(scratch, c);
            bool live = false;
            for (int y = b.Y; y < b.Bottom; y++)
                for (int x = b.X, o = y * w + b.X; x < b.Right; x++, o++)
                {
                    if (px[o] == 0xFF) continue;
                    if (!mask[o])
                    {
                        live = true;
                        if (c.Op != DrawOp.Xor) { mask[o] = true; covered++; }
                    }
                    px[o] = 0xFF;
                }
            if (live) keep.Add(c);
        }
        keep.Reverse();
        _cmds.Clear();
        _cmds.AddRange(keep);
    }

    private static bool AllCovered(bool[] mask, int w, Rect b)
    {
        for (int y = b.Y; y < b.Bottom; y++)
            for (int o = y * w + b.X, e = o + b.W; o < e; o++)
                if (!mask[o]) return false;
        return true;
    }
}
