using System.Buffers.Binary;

namespace Colonization.Game.Engine.Rendering;

/// <summary>
/// Minimal TrueType reader and anti-aliased rasterizer for the HD pack's vector fonts (glyf outlines; cmap formats
/// 0/4/6/12; simple and composite glyphs). No hinting.
/// </summary>
public sealed class TrueTypeFont
{
    private readonly byte[] _d;
    private readonly int _glyf, _loca, _hmtx, _numHMetrics, _numGlyphs, _cmap;
    private readonly bool _longLoca;
    private readonly Dictionary<int, List<List<(float X, float Y, bool On)>>> _outlines = [];

    public int UnitsPerEm { get; }
    public int Ascender { get; }
    public int Descender { get; }

    public TrueTypeFont(byte[] data)
    {
        _d = data;
        var tables = new Dictionary<string, int>();
        int n = U16(4);
        for (int i = 0; i < n; i++)
        {
            int o = 12 + 16 * i;
            tables[System.Text.Encoding.ASCII.GetString(data, o, 4)] = (int)U32(o + 8);
        }
        int Table(string t) => tables.TryGetValue(t, out int o) ? o : throw new InvalidDataException($"TrueType table {t} missing.");
        int head = Table("head");
        UnitsPerEm = U16(head + 18);
        _longLoca = S16(head + 50) != 0;
        _numGlyphs = U16(Table("maxp") + 4);
        int hhea = Table("hhea");
        Ascender = S16(hhea + 4);
        Descender = S16(hhea + 6);
        _numHMetrics = U16(hhea + 34);
        _hmtx = Table("hmtx");
        _loca = Table("loca");
        _glyf = Table("glyf");
        _cmap = FindCmap(Table("cmap"));
    }

    private int U16(int o) => BinaryPrimitives.ReadUInt16BigEndian(_d.AsSpan(o));
    private short S16(int o) => BinaryPrimitives.ReadInt16BigEndian(_d.AsSpan(o));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32BigEndian(_d.AsSpan(o));

    private int FindCmap(int cmap)
    {
        int best = -1, bestRank = -1;
        for (int i = 0, n = U16(cmap + 2); i < n; i++)
        {
            int pid = U16(cmap + 4 + i * 8), eid = U16(cmap + 6 + i * 8), o = cmap + (int)U32(cmap + 8 + i * 8);
            int fmt = U16(o);
            if (fmt is not (0 or 4 or 6 or 12)) continue;
            int rank = (pid, eid) switch { (3, 10) => 5, (0, 4) or (0, 6) => 4, (3, 1) => 3, (0, _) => 2, (1, 0) => 1, _ => 0 };
            if (rank > bestRank) { best = o; bestRank = rank; }
        }
        return best;
    }

    /// <summary>Glyph index for a Unicode code point (0 = .notdef).</summary>
    public int GlyphIndex(int cp)
    {
        int o = _cmap;
        if (o < 0) return 0;
        switch (U16(o))
        {
            case 0: return cp < 256 ? _d[o + 6 + cp] : 0;
            case 6:
            {
                int first = U16(o + 6), count = U16(o + 8);
                return cp >= first && cp < first + count ? U16(o + 10 + (cp - first) * 2) : 0;
            }
            case 4:
            {
                int segs = U16(o + 6) / 2, ends = o + 14, starts = ends + segs * 2 + 2, deltas = starts + segs * 2, offs = deltas + segs * 2;
                for (int i = 0; i < segs; i++)
                {
                    if (cp > U16(ends + i * 2)) continue;
                    int start = U16(starts + i * 2);
                    if (cp < start) return 0;
                    int ro = U16(offs + i * 2);
                    if (ro == 0) return (cp + S16(deltas + i * 2)) & 0xFFFF;
                    int g = U16(offs + i * 2 + ro + (cp - start) * 2);
                    return g == 0 ? 0 : (g + S16(deltas + i * 2)) & 0xFFFF;
                }
                return 0;
            }
            case 12:
            {
                uint groups = U32(o + 12);
                for (int i = 0; i < groups; i++)
                {
                    int g = o + 16 + i * 12;
                    uint s = U32(g), e = U32(g + 4);
                    if (cp >= s && cp <= e) return (int)(U32(g + 8) + (cp - s));
                }
                return 0;
            }
        }
        return 0;
    }

    public int AdvanceWidth(int glyph) => U16(_hmtx + 4 * Math.Min(glyph, _numHMetrics - 1));

    private (int Start, int End) GlyphRange(int g)
    {
        if (g < 0 || g >= _numGlyphs) return (0, 0);
        return _longLoca
            ? ((int)U32(_loca + g * 4), (int)U32(_loca + g * 4 + 4))
            : (U16(_loca + g * 2) * 2, U16(_loca + g * 2 + 2) * 2);
    }

    /// <summary>Contours of glyph <paramref name="g"/> in font units (y up).</summary>
    public List<List<(float X, float Y, bool On)>> Outline(int g)
    {
        if (_outlines.TryGetValue(g, out var cached)) return cached;
        var result = new List<List<(float, float, bool)>>();
        _outlines[g] = result;
        var (start, end) = GlyphRange(g);
        if (end <= start) return result;
        int o = _glyf + start;
        int contours = S16(o);
        if (contours >= 0) ReadSimple(o, contours, result);
        else ReadComposite(o + 10, result);
        return result;
    }

    private void ReadSimple(int o, int contours, List<List<(float, float, bool)>> result)
    {
        var ends = new int[contours];
        for (int i = 0; i < contours; i++) ends[i] = U16(o + 10 + i * 2);
        int points = contours == 0 ? 0 : ends[^1] + 1;
        int p = o + 10 + contours * 2;
        p += 2 + U16(p);
        var flags = new byte[points];
        for (int i = 0; i < points;)
        {
            byte f = _d[p++];
            flags[i++] = f;
            if ((f & 8) != 0)
                for (int r = _d[p++]; r > 0 && i < points; r--) flags[i++] = f;
        }
        var xs = new int[points];
        var ys = new int[points];
        int v = 0;
        for (int i = 0; i < points; i++)
        {
            byte f = flags[i];
            if ((f & 2) != 0) { v += (f & 16) != 0 ? _d[p] : -_d[p]; p++; }
            else if ((f & 16) == 0) { v += S16(p); p += 2; }
            xs[i] = v;
        }
        v = 0;
        for (int i = 0; i < points; i++)
        {
            byte f = flags[i];
            if ((f & 4) != 0) { v += (f & 32) != 0 ? _d[p] : -_d[p]; p++; }
            else if ((f & 32) == 0) { v += S16(p); p += 2; }
            ys[i] = v;
        }
        int s = 0;
        foreach (int e in ends)
        {
            var c = new List<(float, float, bool)>();
            for (int i = s; i <= e; i++) c.Add((xs[i], ys[i], (flags[i] & 1) != 0));
            if (c.Count > 0) result.Add(c);
            s = e + 1;
        }
    }

    private void ReadComposite(int p, List<List<(float, float, bool)>> result)
    {
        while (true)
        {
            int flags = U16(p), glyph = U16(p + 2);
            p += 4;
            float dx, dy;
            if ((flags & 1) != 0) { dx = S16(p); dy = S16(p + 2); p += 4; }
            else { dx = (sbyte)_d[p]; dy = (sbyte)_d[p + 1]; p += 2; }
            float a = 1, b = 0, c = 0, d = 1;
            if ((flags & 8) != 0) { a = d = S16(p) / 16384f; p += 2; }
            else if ((flags & 0x40) != 0) { a = S16(p) / 16384f; d = S16(p + 2) / 16384f; p += 4; }
            else if ((flags & 0x80) != 0) { a = S16(p) / 16384f; b = S16(p + 2) / 16384f; c = S16(p + 4) / 16384f; d = S16(p + 6) / 16384f; p += 8; }
            if ((flags & 2) == 0) dx = dy = 0; // point matching is not supported
            foreach (var contour in Outline(glyph))
                result.Add(contour.Select(pt => (pt.X * a + pt.Y * c + dx, pt.X * b + pt.Y * d + dy, pt.On)).ToList());
            if ((flags & 0x20) == 0) break;
        }
    }

    /// <summary>
    /// Rasterizes glyph <paramref name="g"/> with its origin at pixel position (<paramref name="ox"/>, <paramref name="oy"/>)
    /// (y down; the origin is on the baseline) at <paramref name="pxPerUnit"/>; <paramref name="plot"/> receives
    /// (x, y, coverage 0–1] for every touched pixel inside <paramref name="clip"/>.
    /// </summary>
    public void Rasterize(int g, float ox, float oy, float pxPerUnit, Rect clip, Action<int, int, float> plot)
    {
        var edges = new List<(float X0, float Y0, float X1, float Y1)>();
        foreach (var c in Outline(g)) Flatten(c, ox, oy, pxPerUnit, edges);
        if (edges.Count == 0) return;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var e in edges)
        {
            minX = Math.Min(minX, Math.Min(e.X0, e.X1)); maxX = Math.Max(maxX, Math.Max(e.X0, e.X1));
            minY = Math.Min(minY, Math.Min(e.Y0, e.Y1)); maxY = Math.Max(maxY, Math.Max(e.Y0, e.Y1));
        }
        int x0 = Math.Max(clip.X, (int)Math.Floor(minX)), x1 = Math.Min(clip.Right, (int)Math.Ceiling(maxX));
        int y0 = Math.Max(clip.Y, (int)Math.Floor(minY)), y1 = Math.Min(clip.Bottom, (int)Math.Ceiling(maxY));
        if (x1 <= x0 || y1 <= y0) return;
        const int Sub = 16;
        var acc = new float[x1 - x0 + 2];
        var xs = new List<(float X, int Dir)>();
        for (int y = y0; y < y1; y++)
        {
            Array.Clear(acc);
            for (int s = 0; s < Sub; s++)
            {
                float sy = y + (s + 0.5f) / Sub;
                xs.Clear();
                foreach (var e in edges)
                {
                    if (e.Y0 == e.Y1) continue;
                    bool down = e.Y1 > e.Y0;
                    float ya = down ? e.Y0 : e.Y1, yb = down ? e.Y1 : e.Y0;
                    if (sy < ya || sy >= yb) continue;
                    float t = (sy - e.Y0) / (e.Y1 - e.Y0);
                    xs.Add((e.X0 + t * (e.X1 - e.X0), down ? 1 : -1));
                }
                if (xs.Count < 2) continue;
                xs.Sort((a, b) => a.X.CompareTo(b.X));
                int wind = 0;
                for (int i = 0; i < xs.Count - 1; i++)
                {
                    wind += xs[i].Dir;
                    if (wind != 0) Span(acc, xs[i].X - x0, xs[i + 1].X - x0, 1f / Sub);
                }
            }
            for (int x = x0; x < x1; x++)
            {
                float a = Math.Min(1f, acc[x - x0]);
                if (a > 0.002f) plot(x, y, a);
            }
        }
    }

    private static void Span(float[] acc, float a, float b, float w)
    {
        a = Math.Max(0, a);
        b = Math.Min(acc.Length - 1, b);
        if (b <= a) return;
        int ia = (int)a, ib = (int)b;
        if (ia == ib) { acc[ia] += (b - a) * w; return; }
        acc[ia] += (ia + 1 - a) * w;
        for (int i = ia + 1; i < ib; i++) acc[i] += w;
        if (ib < acc.Length) acc[ib] += (b - ib) * w;
    }

    private static void Flatten(List<(float X, float Y, bool On)> c, float ox, float oy, float k, List<(float, float, float, float)> edges)
    {
        if (c.Count < 2) return;
        var pts = c.Select(p => (X: ox + p.X * k, Y: oy - p.Y * k, p.On)).ToList();
        int first = pts.FindIndex(p => p.On);
        if (first < 0)
        {
            var (l, f) = (pts[^1], pts[0]);
            pts.Insert(0, ((l.X + f.X) / 2, (l.Y + f.Y) / 2, true));
            first = 0;
        }
        pts = [.. pts.Skip(first), .. pts.Take(first)];
        int n = pts.Count;
        (float X, float Y) cur = (pts[0].X, pts[0].Y);
        (float X, float Y)? ctrl = null;
        for (int j = 1; j <= n; j++)
        {
            var p = pts[j % n];
            (float X, float Y) pt = (p.X, p.Y);
            if (p.On)
            {
                if (ctrl is { } q) Quad(cur, q, pt, edges);
                else edges.Add((cur.X, cur.Y, pt.X, pt.Y));
                cur = pt;
                ctrl = null;
            }
            else if (ctrl is { } q)
            {
                (float X, float Y) mid = ((q.X + pt.X) / 2, (q.Y + pt.Y) / 2);
                Quad(cur, q, mid, edges);
                cur = mid;
                ctrl = pt;
            }
            else ctrl = pt;
        }
    }

    private static void Quad((float X, float Y) a, (float X, float Y) q, (float X, float Y) b, List<(float, float, float, float)> edges)
    {
        float len = MathF.Abs(a.X - q.X) + MathF.Abs(a.Y - q.Y) + MathF.Abs(q.X - b.X) + MathF.Abs(q.Y - b.Y);
        int steps = Math.Clamp((int)(len / 2), 2, 32);
        var prev = a;
        for (int s = 1; s <= steps; s++)
        {
            float t = (float)s / steps, u = 1 - t;
            var p = (u * u * a.X + 2 * u * t * q.X + t * t * b.X, u * u * a.Y + 2 * u * t * q.Y + t * t * b.Y);
            edges.Add((prev.X, prev.Y, p.Item1, p.Item2));
            prev = p;
        }
    }
}
