using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine.Rendering;

/// <summary>
/// Reference HD renderer (CPU): draws a <see cref="DrawList"/> at any (fractional) <see cref="Scale"/> using HD pack
/// entries resampled to the output resolution (area filter when shrinking, Catmull-Rom when enlarging; vector entries
/// are rasterized from their SVG at the exact size), falling back to the original assets scaled sharply (nearest
/// neighbour with area-weighted edge pixels). Implements the colour model of docs/ENHANCED.md:
/// remap layers recolour with the current palette/remap (modulated by HD luminance), and a palette that differs from
/// the one an entry was baked with is applied as a colour transform. Text uses the pack's vector font or glyph
/// atlas when present, fills/lines are drawn crisp at HD resolution. The browser renderer (js/enhanced) mirrors this.
/// </summary>
public sealed class HdRenderer
{
    private readonly Func<string, Palette?> _bakedPalette;
    private readonly ConditionalWeakTable<IndexedImage, bool[]> _used = new();
    private uint[] _buffer = [];
    private uint[] _pal = new uint[32];

    /// <param name="pack">HD pack, or null for the pure fallback (original assets upscaled).</param>
    /// <param name="bakedPalette">Default palette of an asset file (<see cref="GameAssets.Palette"/>).</param>
    /// <param name="scale">Output pixels per original pixel (any value &gt; 0, e.g. the window width / 320); 0 = the
    /// pack's scale (4 without a pack).</param>
    public HdRenderer(HdPack? pack, Func<string, Palette?> bakedPalette, double scale = 0)
    {
        Pack = pack;
        _bakedPalette = bakedPalette;
        Scale = scale > 0 ? Math.Clamp(scale, 0.25, 64) : pack?.Scale ?? 4;
        _inv = 1 / Scale;
    }

    public HdPack? Pack { get; }
    public double Scale { get; }
    private readonly double _inv;

    /// <summary>Output size for <paramref name="list"/>: round(Width·Scale)×round(Height·Scale).</summary>
    public (int Width, int Height) OutputSize(DrawList list) => (Px(list.Width), Px(list.Height));
    /// <summary>Pack entries used by the last <see cref="Render(DrawList)"/> / fallbacks drawn instead.</summary>
    public int PackHits { get; private set; }
    public int Fallbacks { get; private set; }

    /// <summary>Renders the list; returns straight RGBA8 of <see cref="OutputSize"/>.</summary>
    public byte[] Render(DrawList list)
    {
        var (w, h) = OutputSize(list);
        if (_buffer.Length != w * h) _buffer = new uint[w * h];
        Render(list, _buffer);
        return MemoryMarshal.AsBytes(_buffer.AsSpan()).ToArray();
    }

    /// <summary>Renders into <paramref name="target"/> (packed R | G≪8 | B≪16 | A≪24, <see cref="OutputSize"/>).</summary>
    public void Render(DrawList list, uint[] target)
    {
        PackHits = Fallbacks = 0;
        var palette = list.Palette;
        for (int i = 0; i < 32; i++) _pal[i] = palette == null ? Grey(i) : ToPixel(palette[i]);
        var (w, h) = OutputSize(list);
        if (target.Length < w * h) throw new ArgumentException($"target holds {target.Length} pixels, {w}×{h} needed", nameof(target));
        if (_scaled.Count > 4096) _scaled.Clear();
        var t = new Target(target, w, h);
        DrawCommands(t, list.Commands, list.Commands.Count, new Rect(0, 0, t.W, t.H), null);
    }

    private static uint Grey(int i) => ToPixel(new Rgb((byte)(i * 8), (byte)(i * 8), (byte)(i * 8)));
    private static uint ToPixel(Rgb c) => c.R | (uint)c.G << 8 | (uint)c.B << 16 | 0xFF000000;

    private readonly record struct Target(uint[] Px, int W, int H);

    /// <summary>Output pixel edge of original coordinate <paramref name="v"/> (edges round, so boxes tile without gaps).</summary>
    private int Px(double v) => (int)Math.Floor(v * Scale + 0.5);

    private Rect Hd(Rect r)
    {
        int x0 = Px(r.X), y0 = Px(r.Y);
        return new Rect(x0, y0, Px(r.X + r.W) - x0, Px(r.Y + r.H) - y0);
    }

    private uint Col(int index, byte[]? post) => _pal[post == null ? index & 31 : post[index & 31] & 31];

    private void DrawCommands(Target t, IReadOnlyList<DrawCommand> cmds, int count, Rect clip, byte[]? post)
    {
        for (int i = 0; i < count; i++)
        {
            var c = cmds[i];
            var cl = Hd(c.Clip).Intersect(clip);
            if (cl.IsEmpty) continue;
            switch (c.Op)
            {
                case DrawOp.Fill: FillHd(t, Hd(new Rect(c.X, c.Y, c.W, c.H)).Intersect(cl), Col(c.Color, post)); break;
                case DrawOp.Pixels:
                    foreach (int p in c.Points!)
                        FillHd(t, Hd(new Rect(c.X + (p & 0xFFF), c.Y + (p >> 12 & 0xFFF), 1, 1)).Intersect(cl), Col(p >>> 24, post));
                    break;
                case DrawOp.Line: Line(t, c, cl, Col(c.Color, post)); break;
                case DrawOp.Image: Image(t, c.Image!, c.X, c.Y, c.Remap, c.Div, c.W, c.H, cl, post); break;
                case DrawOp.Solid:
                    if (OutlineAt(cmds, i, count) && Outline(t, cmds[i + 4], cl, Col(c.Color, post))) { i += 3; break; }
                    Solid(t, c, cl, Col(c.Color, post));
                    break;
                case DrawOp.Tiled: Tiled(t, c, cl, post); break;
                case DrawOp.Text: Text(t, c, cl, Col(c.Color, post)); break;
                case DrawOp.Copy: Copy(t, c, cl, post); break;
                case DrawOp.Xor:
                {
                    // Complement: the content below the rectangle again, with every final index XOR mask.
                    var xr = Hd(new Rect(c.X, c.Y, c.W, c.H)).Intersect(cl);
                    if (xr.IsEmpty) break;
                    var map = new byte[32];
                    for (int k = 0; k < 32; k++) map[k] = (byte)((post == null ? k : post[k]) ^ c.Color);
                    DrawCommands(t, cmds, i, xr, map);
                    break;
                }
                case DrawOp.Magnify: Magnify(t, c, cl, post); break;
            }
        }
    }

    private static void FillHd(Target t, Rect r, uint col)
    {
        for (int y = r.Y; y < r.Bottom; y++) t.Px.AsSpan(y * t.W + r.X, r.W).Fill(col);
    }

    private void Line(Target t, DrawCommand c, Rect cl, uint col)
    {
        if (c.X == c.X2 || c.Y == c.Y2)
        {
            FillHd(t, Hd(new Rect(Math.Min(c.X, c.X2), Math.Min(c.Y, c.Y2), Math.Abs(c.X2 - c.X) + 1, Math.Abs(c.Y2 - c.Y) + 1)).Intersect(cl), col);
            return;
        }
        float s = (float)Scale, ax = (c.X + 0.5f) * s, ay = (c.Y + 0.5f) * s, bx = (c.X2 + 0.5f) * s, by = (c.Y2 + 0.5f) * s;
        float dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy, half = s / 2;
        var box = Hd(c.Bounds).Intersect(cl);
        for (int y = box.Y; y < box.Bottom; y++)
            for (int x = box.X; x < box.Right; x++)
            {
                float px = x + 0.5f - ax, py = y + 0.5f - ay;
                float u = Math.Clamp((px * dx + py * dy) / len2, 0, 1);
                float ex = px - u * dx, ey = py - u * dy, d = MathF.Sqrt(ex * ex + ey * ey);
                float a = Math.Clamp(half + 0.5f - d, 0, 1);
                if (a > 0) Blend(ref t.Px[y * t.W + x], col, a);
            }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Blend(ref uint dst, uint src, float a)
    {
        if (a >= 0.999f) { dst = src | 0xFF000000; return; }
        uint d = dst;
        float b = 1 - a;
        uint r = (uint)((src & 0xFF) * a + (d & 0xFF) * b + 0.5f);
        uint g = (uint)((src >> 8 & 0xFF) * a + (d >> 8 & 0xFF) * b + 0.5f);
        uint bl = (uint)((src >> 16 & 0xFF) * a + (d >> 16 & 0xFF) * b + 0.5f);
        dst = r | g << 8 | bl << 16 | 0xFF000000;
    }

    private bool[] Used(IndexedImage img) => _used.GetValue(img, i =>
    {
        var u = new bool[33];
        foreach (byte p in i.Pixels) u[Math.Min((int)p, 32)] = true;
        return u;
    });

    /// <summary>Per-draw colour model: T = current colour of each index (after remap and post map), S = baked colour.</summary>
    private sealed class Xform
    {
        public readonly uint[] T = new uint[32];
        public readonly uint[] S = new uint[32];
        public readonly int[] Active = new int[32];
        public int ActiveCount;
        public bool Identity;
        public int[] DiffIdx = [];
    }

    private Xform MakeXform(AssetTag tag, IndexedImage img, byte[]? remap, byte[]? post)
    {
        var x = new Xform();
        var baked = _bakedPalette(tag.SourceFile);
        var used = Used(img);
        var diff = new List<int>();
        for (int i = 0; i < 32; i++)
        {
            int m = remap == null ? i : remap[i];
            x.T[i] = Col(m, post);
            x.S[i] = baked == null ? x.T[i] : ToPixel(baked[i]);
            if (!used[i]) continue;
            x.Active[x.ActiveCount++] = i;
            if ((x.T[i] & 0xFFFFFF) != (x.S[i] & 0xFFFFFF)) diff.Add(i);
        }
        x.Identity = diff.Count == 0;
        x.DiffIdx = [.. diff];
        return x;
    }

    private static int Lum(uint c) => (int)((c & 0xFF) * 77 + (c >> 8 & 0xFF) * 150 + (c >> 16 & 0xFF) * 29) >> 8;

    /// <summary>Colour of an HD source pixel <paramref name="c"/> (alpha ignored) under the transform.</summary>
    private static uint Transform(uint c, byte remapValue, Xform x)
    {
        if (remapValue < 32)
        {
            uint tc = x.T[remapValue], sc = x.S[remapValue];
            int ls = Lum(sc), lc = Lum(c);
            int r, g, b;
            if (ls >= 16)
            {
                float f = (float)lc / ls;
                r = (int)((tc & 0xFF) * f); g = (int)((tc >> 8 & 0xFF) * f); b = (int)((tc >> 16 & 0xFF) * f);
            }
            else
            {
                r = (int)(tc & 0xFF) + (lc - ls); g = (int)(tc >> 8 & 0xFF) + (lc - ls); b = (int)(tc >> 16 & 0xFF) + (lc - ls);
            }
            return (uint)Math.Clamp(r, 0, 255) | (uint)Math.Clamp(g, 0, 255) << 8 | (uint)Math.Clamp(b, 0, 255) << 16;
        }
        if (x.Identity) return c;
        // Weighted shift: c + Σ w_i (T_i − S_i) / Σ w_i over the indices the asset uses, w_i = 1 / (d_i² + 1)².
        int cr = (int)(c & 0xFF), cg = (int)(c >> 8 & 0xFF), cb = (int)(c >> 16 & 0xFF);
        double sw = 0, sr = 0, sg = 0, sb = 0;
        for (int k = 0; k < x.ActiveCount; k++)
        {
            int i = x.Active[k];
            uint s = x.S[i], t = x.T[i];
            int dr = cr - (int)(s & 0xFF), dg = cg - (int)(s >> 8 & 0xFF), db = cb - (int)(s >> 16 & 0xFF);
            double d2 = dr * dr + dg * dg + db * db + 1, w = 1 / (d2 * d2);
            sw += w;
            sr += w * ((int)(t & 0xFF) - (int)(s & 0xFF));
            sg += w * ((int)(t >> 8 & 0xFF) - (int)(s >> 8 & 0xFF));
            sb += w * ((int)(t >> 16 & 0xFF) - (int)(s >> 16 & 0xFF));
        }
        if (sw <= 0) return c;
        return (uint)Math.Clamp(cr + (int)Math.Round(sr / sw), 0, 255) | (uint)Math.Clamp(cg + (int)Math.Round(sg / sw), 0, 255) << 8 |
               (uint)Math.Clamp(cb + (int)Math.Round(sb / sw), 0, 255) << 16;
    }

    private HdImage? Entry(IndexedImage img, out AssetTag? tag)
    {
        tag = AssetTags.Get(img);
        if (tag == null || Pack == null) return null;
        var hd = Pack.Image(tag.Key);
        if (hd == null) return null;
        // Registration: the HD image covers the original box at any scale (resampled to the output scale).
        if (hd.Width * img.Height != hd.Height * img.Width) return null;
        return hd;
    }

    /// <summary>A pack entry at output resolution: straight RGBA + nearest-sampled remap layer (+ cached outline mask).</summary>
    private sealed class Scaled(int w, int h, byte[] rgba, byte[]? remap)
    {
        public readonly int W = w, H = h;
        public readonly byte[] Rgba = rgba;
        public readonly byte[]? Remap = remap;
        public byte[]? Dilated;
        public int Pad;
    }

    private readonly Dictionary<(HdImage, int, int), Scaled> _scaled = new();

    /// <summary>
    /// Entry <paramref name="hd"/> of <paramref name="key"/> at <paramref name="w"/>×<paramref name="h"/>: as is at its
    /// own size, else rasterized from the entry's SVG when it has one, else resampled (area when shrinking, Catmull-Rom
    /// when enlarging; premultiplied).
    /// </summary>
    private Scaled ScaledEntry(string key, HdImage hd, int w, int h)
    {
        if (_scaled.TryGetValue((hd, w, h), out var sc)) return sc;
        if (w == hd.Width && h == hd.Height) sc = new Scaled(w, h, hd.Rgba, hd.Remap);
        else
        {
            var vec = Pack?.Vector(key);
            byte[] rgba = vec != null ? vec.Render(w, h) : Resample(hd.Rgba, hd.Width, hd.Height, w, h);
            byte[]? remap = null;
            if (hd.Remap != null)
            {
                remap = new byte[w * h];
                for (int y = 0; y < h; y++)
                {
                    int sy = Math.Min(hd.Height - 1, (int)((y + 0.5) * hd.Height / h));
                    for (int x = 0; x < w; x++) remap[y * w + x] = hd.Remap[sy * hd.Width + Math.Min(hd.Width - 1, (int)((x + 0.5) * hd.Width / w))];
                }
            }
            sc = new Scaled(w, h, rgba, remap);
        }
        _scaled[(hd, w, h)] = sc;
        return sc;
    }

    /// <summary>Resamples straight RGBA8 (separable, premultiplied): box/area filter when shrinking, Catmull-Rom when enlarging.</summary>
    public static byte[] Resample(byte[] src, int sw, int sh, int dw, int dh)
    {
        var p = new float[sw * sh * 4];
        for (int i = 0; i < sw * sh; i++)
        {
            float a = src[i * 4 + 3] / 255f;
            p[i * 4] = src[i * 4] * a; p[i * 4 + 1] = src[i * 4 + 1] * a; p[i * 4 + 2] = src[i * 4 + 2] * a; p[i * 4 + 3] = a * 255;
        }
        var hx = Axis(p, sw, sh, dw, true);
        var r = Axis(hx, dw, sh, dh, false);
        var res = new byte[dw * dh * 4];
        for (int i = 0; i < dw * dh; i++)
        {
            float a = Math.Clamp(r[i * 4 + 3], 0, 255);
            if (a < 0.5f) continue;
            float k = 255 / a;
            res[i * 4] = (byte)Math.Clamp(r[i * 4] * k + 0.5f, 0, 255);
            res[i * 4 + 1] = (byte)Math.Clamp(r[i * 4 + 1] * k + 0.5f, 0, 255);
            res[i * 4 + 2] = (byte)Math.Clamp(r[i * 4 + 2] * k + 0.5f, 0, 255);
            res[i * 4 + 3] = (byte)(a + 0.5f);
        }
        return res;
    }

    private static float[] Axis(float[] src, int w, int h, int n, bool horizontal)
    {
        int sn = horizontal ? w : h;
        var taps = new (int[] Idx, float[] Wt)[n];
        for (int i = 0; i < n; i++)
        {
            var idx = new List<int>();
            var wt = new List<float>();
            if (n <= sn)
            {
                double x0 = (double)i * sn / n, x1 = (double)(i + 1) * sn / n;
                for (int j = (int)x0; j < Math.Min(sn, (int)Math.Ceiling(x1)); j++)
                {
                    double o = Math.Min(x1, j + 1) - Math.Max(x0, j);
                    if (o > 1e-9) { idx.Add(j); wt.Add((float)(o / (x1 - x0))); }
                }
            }
            else
            {
                double c = (i + 0.5) * sn / n - 0.5;
                int j0 = (int)Math.Floor(c);
                double t = c - j0;
                for (int k = -1; k <= 2; k++)
                {
                    double d = Math.Abs(k - t);
                    double wk = d < 1 ? 1.5 * d * d * d - 2.5 * d * d + 1 : d < 2 ? -0.5 * d * d * d + 2.5 * d * d - 4 * d + 2 : 0;
                    idx.Add(Math.Clamp(j0 + k, 0, sn - 1));
                    wt.Add((float)wk);
                }
            }
            taps[i] = ([.. idx], [.. wt]);
        }
        int ow = horizontal ? n : w, oh = horizontal ? h : n;
        var dst = new float[ow * oh * 4];
        for (int y = 0; y < oh; y++)
            for (int x = 0; x < ow; x++)
            {
                var (idx, wt) = taps[horizontal ? x : y];
                float r = 0, g = 0, b = 0, a = 0;
                for (int k = 0; k < idx.Length; k++)
                {
                    int o = (horizontal ? y * w + idx[k] : idx[k] * w + x) * 4;
                    float q = wt[k];
                    r += src[o] * q; g += src[o + 1] * q; b += src[o + 2] * q; a += src[o + 3] * q;
                }
                int d = (y * ow + x) * 4;
                dst[d] = r; dst[d + 1] = g; dst[d + 2] = b; dst[d + 3] = a;
            }
        return dst;
    }

    /// <summary>Output size of image <paramref name="img"/> (reduced by <paramref name="div"/>).</summary>
    private (int W, int H) ScaledSize(IndexedImage img, int div) =>
        (Math.Max(1, (int)Math.Round(img.Width * Scale / div)), Math.Max(1, (int)Math.Round(img.Height * Scale / div)));

    /// <summary>Index into a scaled image of <paramref name="n"/> px for output pixel <paramref name="X"/>; o = origin (original px).</summary>
    private int Sample(int X, int o, int div, int s0, double k, int n) =>
        Math.Clamp((int)Math.Floor((((X + 0.5) * _inv - o) * div + s0) * k), 0, n - 1);

    /// <summary>
    /// Draws image <paramref name="img"/> at original (x,y); <paramref name="div"/> &gt; 1 is a w×h reduction.
    /// <paramref name="src"/> limits the drawn part (original pixels of the image) for opaque copies.
    /// </summary>
    private void Image(Target t, IndexedImage img, int x, int y, byte[]? remap, int div, int w, int h, Rect cl, byte[]? post,
        Rect? src = null, bool opaque = false)
    {
        var s = src ?? new Rect(0, 0, img.Width, img.Height);
        int ow = div > 1 ? w : s.W, oh = div > 1 ? h : s.H;
        var dest = Hd(new Rect(x, y, ow, oh)).Intersect(cl);
        if (dest.IsEmpty) return;
        var hd = Entry(img, out var tag);
        if (hd == null && tag == null && div == 1 && remap == null && AssetTags.IsSmooth(img))
        {
            SmoothImage(t, img, x, y, s, dest, post, opaque);
            return;
        }
        if (hd == null)
        {
            Fallbacks++;
            Sharp(t, dest, x, y, ow, oh, (u, v) =>
            {
                byte p = div > 1 ? img[u * div, v * div] : img[s.X + u, s.Y + v];
                if (p == IndexedImage.Transparent && !opaque) return 0;
                return Col(remap == null || p >= 32 ? p : remap[p], post);
            });
            return;
        }
        PackHits++;
        var xf = MakeXform(tag!, img, remap, post);
        var (sw, sh) = ScaledSize(img, div);
        var sc = ScaledEntry(tag!.Key, hd, sw, sh);
        double kx = (double)sw / img.Width, ky = (double)sh / img.Height;
        var cols = new int[dest.W];
        for (int X = dest.X; X < dest.Right; X++) cols[X - dest.X] = Sample(X, x, div, s.X, kx, sw);
        for (int Y = dest.Y; Y < dest.Bottom; Y++)
        {
            int row = Sample(Y, y, div, s.Y, ky, sh) * sw;
            for (int X = dest.X; X < dest.Right; X++)
            {
                int i = row + cols[X - dest.X];
                uint c = MemoryMarshal.Read<uint>(sc.Rgba.AsSpan(i * 4));
                byte rv = sc.Remap?[i] ?? 255;
                float a = opaque ? 1 : (c >> 24) / 255f;
                if (a <= 0) continue;
                Blend(ref t.Px[Y * t.W + X], Transform(c, rv, xf), a);
            }
        }
    }

    private readonly Dictionary<(long, int, int), byte[]> _smooth = new();

    /// <summary>
    /// A smooth generated image (<see cref="AssetTags.MarkSmooth"/>): the ordered dither is removed by a [1 2 2 2 1]/8
    /// filter (zero response at periods 2 and 4) in the current palette, then resampled to the output size.
    /// </summary>
    private void SmoothImage(Target t, IndexedImage img, int x, int y, Rect s, Rect dest, byte[]? post, bool opaque)
    {
        var (sw, sh) = ScaledSize(img, 1);
        // Keyed by content and palette: recorded frames carry fresh copies of the same generated image.
        long key = img.Width * 7919L + img.Height;
        for (int i = 0; i < 32; i++) key = key * 31 + Col(i, post);
        foreach (byte p in img.Pixels) key = key * 1099511628211L ^ p;
        if (_smooth.Count > 64) _smooth.Clear();
        if (!_smooth.TryGetValue((key, sw, sh), out var cached))
        {
            int w = img.Width, h = img.Height;
            var src = new float[w * h * 4];
            for (int i = 0; i < w * h; i++)
            {
                byte p = img.Pixels[i];
                if (p == IndexedImage.Transparent && !opaque) continue;
                uint c = Col(p, post);
                src[i * 4] = c & 0xFF; src[i * 4 + 1] = c >> 8 & 0xFF; src[i * 4 + 2] = c >> 16 & 0xFF; src[i * 4 + 3] = 255;
            }
            var f = Dedither(Dedither(src, w, h, true), w, h, false);
            var rgba = new byte[w * h * 4];
            for (int i = 0; i < rgba.Length; i++) rgba[i] = (byte)Math.Clamp(f[i] + 0.5f, 0, 255);
            cached = _smooth[(key, sw, sh)] = Resample(rgba, w, h, sw, sh);
        }
        double kx = (double)sw / img.Width, ky = (double)sh / img.Height;
        for (int Y = dest.Y; Y < dest.Bottom; Y++)
        {
            int row = Sample(Y, y, 1, s.Y, ky, sh) * sw;
            for (int X = dest.X; X < dest.Right; X++)
            {
                uint c = MemoryMarshal.Read<uint>(cached.AsSpan((row + Sample(X, x, 1, s.X, kx, sw)) * 4));
                float a = (c >> 24) / 255f;
                if (a > 0) Blend(ref t.Px[Y * t.W + X], c | 0xFF000000, a);
            }
        }
    }

    private static float[] Dedither(float[] src, int w, int h, bool horizontal)
    {
        ReadOnlySpan<float> k = [1 / 8f, 2 / 8f, 2 / 8f, 2 / 8f, 1 / 8f];
        var dst = new float[src.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float r = 0, g = 0, b = 0, a = 0;
                for (int j = 0; j < 5; j++)
                {
                    int u = horizontal ? Math.Clamp(x + j - 2, 0, w - 1) : x, v = horizontal ? y : Math.Clamp(y + j - 2, 0, h - 1);
                    int o = (v * w + u) * 4;
                    float q = k[j] * src[o + 3] / 255f;
                    r += src[o] * q; g += src[o + 1] * q; b += src[o + 2] * q; a += k[j] * src[o + 3];
                }
                int d = (y * w + x) * 4;
                float inv = a > 0 ? 255 / a : 0;
                (dst[d], dst[d + 1], dst[d + 2], dst[d + 3]) = (r * inv, g * inv, b * inv, a);
            }
        return dst;
    }

    /// <summary>
    /// Sharp scaling of an original-resolution ow×oh picture at (x,y): each output pixel is the area-weighted mix of the
    /// original pixels it covers (nearest neighbour at integer scales, no uneven pixel widths at fractional ones).
    /// <paramref name="pixel"/>(u,v) gives the colour (alpha 0 = transparent).
    /// </summary>
    private void Sharp(Target t, Rect dest, int x, int y, int ow, int oh, Func<int, int, uint> pixel)
    {
        for (int Y = dest.Y; Y < dest.Bottom; Y++)
        {
            double v0 = Math.Max(0, Y * _inv - y), v1 = Math.Min(oh, (Y + 1) * _inv - y);
            if (v1 <= v0) continue;
            for (int X = dest.X; X < dest.Right; X++)
            {
                double u0 = Math.Max(0, X * _inv - x), u1 = Math.Min(ow, (X + 1) * _inv - x);
                if (u1 <= u0) continue;
                double r = 0, g = 0, b = 0, a = 0, tot = 0;
                for (int v = (int)v0; v < v1; v++)
                {
                    double wy = Math.Min(v1, v + 1) - Math.Max(v0, v);
                    for (int u = (int)u0; u < u1; u++)
                    {
                        double wgt = (Math.Min(u1, u + 1) - Math.Max(u0, u)) * wy;
                        if (wgt <= 0) continue;
                        tot += wgt;
                        uint c = pixel(u, v);
                        if (c >> 24 == 0) continue;
                        a += wgt; r += (c & 0xFF) * wgt; g += (c >> 8 & 0xFF) * wgt; b += (c >> 16 & 0xFF) * wgt;
                    }
                }
                if (a <= 0) continue;
                uint col = (uint)(r / a + 0.5) | (uint)(g / a + 0.5) << 8 | (uint)(b / a + 0.5) << 16 | 0xFF000000;
                Blend(ref t.Px[Y * t.W + X], col, (float)(a / tot));
            }
        }
    }

    private void Solid(Target t, DrawCommand c, Rect cl, uint col)
    {
        var img = c.Image!;
        var hd = Entry(img, out var tag);
        var dest = Hd(new Rect(c.X, c.Y, img.Width, img.Height)).Intersect(cl);
        if (dest.IsEmpty) return;
        if (hd == null)
        {
            Sharp(t, dest, c.X, c.Y, img.Width, img.Height, (u, v) => img[u, v] != IndexedImage.Transparent ? col : 0);
            return;
        }
        var (sw, sh) = ScaledSize(img, 1);
        var sc = ScaledEntry(tag!.Key, hd, sw, sh);
        double kx = (double)sw / img.Width, ky = (double)sh / img.Height;
        for (int Y = dest.Y; Y < dest.Bottom; Y++)
        {
            int row = Sample(Y, c.Y, 1, 0, ky, sh) * sw;
            for (int X = dest.X; X < dest.Right; X++)
            {
                float a = sc.Rgba[(row + Sample(X, c.X, 1, 0, kx, sw)) * 4 + 3] / 255f;
                if (a > 0) Blend(ref t.Px[Y * t.W + X], col, a);
            }
        }
    }

    /// <summary>
    /// The sprite outline idiom: four silhouettes of one image at (±1,0),(0,±1) around the position where the image
    /// itself is drawn next (unit outlines). At HD it is drawn as one smooth dilation instead of four offset copies.
    /// </summary>
    public static bool OutlineAt(IReadOnlyList<DrawCommand> cmds, int i, int count)
    {
        if (i + 4 >= count) return false;
        var img = cmds[i + 4];
        if (img.Op != DrawOp.Image || img.Div > 1) return false;
        int mask = 0;
        for (int k = 0; k < 4; k++)
        {
            var c = cmds[i + k];
            if (c.Op != DrawOp.Solid || c.Image != img.Image || c.Color != cmds[i].Color || c.Clip != img.Clip) return false;
            int dx = c.X - img.X, dy = c.Y - img.Y;
            mask |= (dx, dy) switch { (-1, 0) => 1, (1, 0) => 2, (0, -1) => 4, (0, 1) => 8, _ => 16 };
        }
        return mask == 15;
    }

    /// <summary>Draws the outline around image command <paramref name="c"/>; false = no HD entry (draw the silhouettes).</summary>
    private bool Outline(Target t, DrawCommand c, Rect cl, uint col)
    {
        var img = c.Image!;
        var hd = Entry(img, out var tag);
        if (hd == null) return false;
        var (sw, sh) = ScaledSize(img, 1);
        var sc = ScaledEntry(tag!.Key, hd, sw, sh);
        var a = Dilate(sc, (float)Scale);
        int pad = sc.Pad, w = sw + 2 * pad, h = sh + 2 * pad;
        double kx = (double)sw / img.Width, ky = (double)sh / img.Height;
        var dest = Hd(new Rect(c.X - 1, c.Y - 1, img.Width + 2, img.Height + 2)).Intersect(cl);
        for (int y = dest.Y; y < dest.Bottom; y++)
        {
            int yy = (int)Math.Floor(((y + 0.5) * _inv - c.Y) * ky) + pad;
            if ((uint)yy >= (uint)h) continue;
            for (int x = dest.X; x < dest.Right; x++)
            {
                int xx = (int)Math.Floor(((x + 0.5) * _inv - c.X) * kx) + pad;
                if ((uint)xx >= (uint)w) continue;
                byte v = a[yy * w + xx];
                if (v > 0) Blend(ref t.Px[y * t.W + x], col, v / 255f);
            }
        }
        return true;
    }

    /// <summary>Alpha of <paramref name="sc"/> dilated by a disk of radius <paramref name="r"/> (anti-aliased edge), padded.</summary>
    private static byte[] Dilate(Scaled sc, float r)
    {
        if (sc.Dilated != null) return sc.Dilated;
        int pad = (int)Math.Ceiling(r) + 1, w = sc.W + 2 * pad, h = sc.H + 2 * pad, ri = pad;
        var offs = new List<(int Dx, int Dy, float K)>();
        for (int dy = -ri; dy <= ri; dy++)
            for (int dx = -ri; dx <= ri; dx++)
            {
                float k = Math.Clamp(r + 0.5f - MathF.Sqrt(dx * dx + dy * dy), 0, 1);
                if (k > 0) offs.Add((dx, dy, k));
            }
        var res = new byte[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float m = 0;
                foreach (var (dx, dy, k) in offs)
                {
                    int sx = x - pad + dx, sy = y - pad + dy;
                    if ((uint)sx >= (uint)sc.W || (uint)sy >= (uint)sc.H) continue;
                    m = Math.Max(m, sc.Rgba[(sy * sc.W + sx) * 4 + 3] * k);
                    if (m >= 255) break;
                }
                res[y * w + x] = (byte)Math.Round(m);
            }
        sc.Pad = pad;
        return sc.Dilated = res;
    }

    private void Tiled(Target t, DrawCommand c, Rect cl, byte[]? post)
    {
        var tile = c.Image!;
        var area = Hd(new Rect(c.X, c.Y, c.W, c.H)).Intersect(cl);
        if (area.IsEmpty) return;
        int tx0 = c.X2 + (int)Math.Floor((double)(c.X - c.X2) / tile.Width) * tile.Width;
        int ty0 = c.Y2 + (int)Math.Floor((double)(c.Y - c.Y2) / tile.Height) * tile.Height;
        for (int ty = ty0; ty < c.Y + c.H; ty += tile.Height)
            for (int tx = tx0; tx < c.X + c.W; tx += tile.Width)
                Image(t, tile, tx, ty, null, 1, 0, 0, area, post);
    }

    private void Copy(Target t, DrawCommand c, Rect cl, byte[]? post) =>
        Image(t, c.Image!, c.X, c.Y, null, 1, 0, 0, Hd(new Rect(c.X, c.Y, c.W, c.H)).Intersect(cl), post, new Rect(c.X2, c.Y2, c.W, c.H), opaque: true);

    private void Text(Target t, DrawCommand c, Rect cl, uint col)
    {
        var font = c.Font!;
        var hf = Pack?.Font(font.Key);
        if (hf?.Vector is { } tt)
        {
            float s = (float)Scale, k = font.Height * s / tt.UnitsPerEm;
            float baseline = (c.Y + font.Baseline + 1) * s;
            int pen = c.X;
            foreach (char ch in c.Text!)
            {
                tt.Rasterize(tt.GlyphIndex(ch), pen * s, baseline, k, cl, (x, y, a) => Blend(ref t.Px[y * t.W + x], col, a));
                pen += font.Advance(ch);
            }
            return;
        }
        if (hf?.Atlas is { } atlas && hf.Glyphs != null)
        {
            // Atlas glyphs are at the pack's scale: bilinear alpha at the output scale.
            double f = Scale / Pack!.Scale;
            int pen = c.X;
            foreach (char ch in c.Text!)
            {
                if (hf.Glyphs.TryGetValue(ch, out var g) || hf.Glyphs.TryGetValue(-1, out g))
                {
                    double gx = pen * Scale, gy = c.Y * Scale;
                    var dest = new Rect((int)Math.Floor(gx), (int)Math.Floor(gy), (int)Math.Ceiling(g.W * f) + 2, (int)Math.Ceiling(g.H * f) + 2).Intersect(cl);
                    for (int y = dest.Y; y < dest.Bottom; y++)
                        for (int x = dest.X; x < dest.Right; x++)
                        {
                            float a = Bilinear(atlas, g, (x + 0.5 - gx) / f - 0.5, (y + 0.5 - gy) / f - 0.5);
                            if (a > 0.002f) Blend(ref t.Px[y * t.W + x], col, a);
                        }
                }
                pen += font.Advance(ch);
            }
            return;
        }
        font.Rasterize(c.Text, c.X, c.Y, (x, y) => FillHd(t, Hd(new Rect(x, y, 1, 1)).Intersect(cl), col));
    }

    private void Magnify(Target t, DrawCommand c, Rect cl, byte[]? post)
    {
        var sub = c.Sub!;
        int sw = Px(sub.Width), sh = Px(sub.Height);
        var buf = new uint[sw * sh];
        Array.Fill(buf, Col(0, post)); // a fresh surface is index 0
        var st = new Target(buf, sw, sh);
        DrawCommands(st, sub.Commands, sub.Commands.Count, new Rect(0, 0, sw, sh), post);
        var dest = Hd(new Rect(c.X, c.Y, c.W, c.H));
        var r = dest.Intersect(cl);
        // Bilinear resample of the HD sub-surface into the destination box.
        for (int y = r.Y; y < r.Bottom; y++)
        {
            float fy = Math.Clamp((y - dest.Y + 0.5f) * sh / dest.H - 0.5f, 0, sh - 1);
            int y0 = (int)fy, y1 = Math.Min(sh - 1, y0 + 1);
            float wy = fy - y0;
            for (int x = r.X; x < r.Right; x++)
            {
                float fx = Math.Clamp((x - dest.X + 0.5f) * sw / dest.W - 0.5f, 0, sw - 1);
                int x0 = (int)fx, x1 = Math.Min(sw - 1, x0 + 1);
                float wx = fx - x0;
                t.Px[y * t.W + x] = Lerp(Lerp(buf[y0 * sw + x0], buf[y0 * sw + x1], wx), Lerp(buf[y1 * sw + x0], buf[y1 * sw + x1], wx), wy);
            }
        }
    }

    /// <summary>Alpha of glyph rect <paramref name="g"/> of <paramref name="atlas"/> at (x,y) relative to it (0 outside).</summary>
    private static float Bilinear(HdImage atlas, Rect g, double x, double y)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        float fx = (float)(x - x0), fy = (float)(y - y0);
        float A(int u, int v) => (uint)u < (uint)g.W && (uint)v < (uint)g.H ? atlas.Rgba[((g.Y + v) * atlas.Width + g.X + u) * 4 + 3] / 255f : 0;
        return (A(x0, y0) * (1 - fx) + A(x0 + 1, y0) * fx) * (1 - fy) + (A(x0, y0 + 1) * (1 - fx) + A(x0 + 1, y0 + 1) * fx) * fy;
    }

    private static uint Lerp(uint a, uint b, float w)
    {
        uint r = (uint)((a & 0xFF) * (1 - w) + (b & 0xFF) * w + 0.5f);
        uint g = (uint)((a >> 8 & 0xFF) * (1 - w) + (b >> 8 & 0xFF) * w + 0.5f);
        uint bl = (uint)((a >> 16 & 0xFF) * (1 - w) + (b >> 16 & 0xFF) * w + 0.5f);
        return r | g << 8 | bl << 16 | 0xFF000000;
    }
}
