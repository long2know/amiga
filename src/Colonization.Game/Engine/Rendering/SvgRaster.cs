using System.Globalization;
using System.Xml.Linq;

namespace Colonization.Game.Engine.Rendering;

/// <summary>
/// Rasterizer for the SVG subset the HD pack's vector entries use (docs/ENHANCED.md "svg"): a viewBox in original
/// pixels, an optional clip path, and filled (and same-coloured, thin round-joined stroked) paths made of absolute
/// M/L/Q/C/H/V/Z commands with nonzero or evenodd fill rules. Renders anti-aliased straight RGBA at any size, so
/// vector entries stay sharp at every output scale. Unsupported content makes <see cref="Parse"/> return null.
/// </summary>
public sealed class SvgRaster
{
    private sealed record Shape(List<List<(float X, float Y)>> Contours, bool EvenOdd, uint Fill, uint? Stroke, float StrokeWidth,
        List<(List<List<(float X, float Y)>> Contours, bool EvenOdd)>? Clip);

    private readonly List<Shape> _shapes;

    private SvgRaster(float w, float h, List<Shape> shapes)
    {
        Width = w;
        Height = h;
        _shapes = shapes;
    }

    /// <summary>ViewBox size (original pixels).</summary>
    public float Width { get; }
    public float Height { get; }

    public static SvgRaster? Parse(string text)
    {
        try
        {
            var doc = XDocument.Parse(text);
            var root = doc.Root!;
            if (root.Name.LocalName != "svg") return null;
            var vb = ((string?)root.Attribute("viewBox") ?? "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
            float w, h;
            if (vb.Length == 4) { w = F(vb[2]); h = F(vb[3]); }
            else { w = F((string?)root.Attribute("width") ?? "0"); h = F((string?)root.Attribute("height") ?? "0"); }
            if (!(w > 0 && h > 0)) return null;
            var clipDefs = new Dictionary<string, List<(List<List<(float, float)>>, bool)>>();
            foreach (var cp in root.Descendants().Where(e => e.Name.LocalName == "clipPath"))
                clipDefs[(string?)cp.Attribute("id") ?? ""] = [.. cp.Elements().Where(e => e.Name.LocalName == "path")
                    .Select(p => (Path((string?)p.Attribute("d") ?? ""), Inherit(p, "clip-rule") == "evenodd"))];
            var shapes = new List<Shape>();
            foreach (var p in root.Descendants().Where(e => e.Name.LocalName == "path"))
            {
                if (p.Ancestors().Any(a => a.Name.LocalName is "clipPath" or "defs")) continue;
                if (p.Attribute("transform") != null) return null;
                string? fill = Inherit(p, "fill");
                if (fill == null) return null; // glyph sheets (no explicit paint) are not images
                string? clipRef = Inherit(p, "clip-path");
                List<(List<List<(float, float)>>, bool)>? clip = null;
                if (clipRef is not (null or "none") && !clipDefs.TryGetValue(clipRef.Replace("url(#", "").TrimEnd(')'), out clip)) return null;
                string? stroke = Inherit(p, "stroke");
                shapes.Add(new Shape(Path((string?)p.Attribute("d") ?? ""), (Inherit(p, "fill-rule") ?? "nonzero") == "evenodd",
                    Colour(fill), stroke is null or "none" ? null : Colour(stroke), F(Inherit(p, "stroke-width") ?? "1"), clip));
            }
            return new SvgRaster(w, h, shapes);
        }
        catch (Exception e) when (e is FormatException or System.Xml.XmlException or InvalidDataException or NullReferenceException or OverflowException)
        {
            return null;
        }
    }

    private static string? Inherit(XElement e, string name)
    {
        for (var x = e; x != null; x = x.Parent)
            if ((string?)x.Attribute(name) is { } v) return v;
        return null;
    }

    private static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static uint Colour(string s)
    {
        if (s == "none") return 0;
        if (s.Length == 7 && s[0] == '#')
        {
            uint v = uint.Parse(s.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return (v >> 16 & 0xFF) | (v & 0xFF00) | (v & 0xFF) << 16 | 0xFF000000;
        }
        if (s.Length == 4 && s[0] == '#')
        {
            uint r = Hex(s[1]), g = Hex(s[2]), b = Hex(s[3]);
            return r * 17 | g * 17 << 8 | b * 17 << 16 | 0xFF000000;
        }
        throw new InvalidDataException($"colour {s}");
        static uint Hex(char c) => uint.Parse(c.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    /// <summary>Path data → flattened contours (in viewBox units).</summary>
    private static List<List<(float X, float Y)>> Path(string d)
    {
        var res = new List<List<(float X, float Y)>>();
        List<(float X, float Y)>? cur = null;
        int i = 0;
        char cmd = ' ';
        (float X, float Y) p = (0, 0), start = (0, 0);
        while (true)
        {
            while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
            if (i >= d.Length) break;
            if (char.IsLetter(d[i])) cmd = d[i++];
            else if (cmd == 'M') cmd = 'L';
            switch (cmd)
            {
                case 'M':
                    p = start = (Num(d, ref i), Num(d, ref i));
                    cur = [p];
                    res.Add(cur);
                    break;
                case 'L': p = (Num(d, ref i), Num(d, ref i)); Add(p); break;
                case 'H': p = (Num(d, ref i), p.Y); Add(p); break;
                case 'V': p = (p.X, Num(d, ref i)); Add(p); break;
                case 'Q':
                {
                    var q = (X: Num(d, ref i), Y: Num(d, ref i));
                    var b = (X: Num(d, ref i), Y: Num(d, ref i));
                    for (int k = 1; k <= 8; k++)
                    {
                        float t = k / 8f, u = 1 - t;
                        Add((u * u * p.X + 2 * u * t * q.X + t * t * b.X, u * u * p.Y + 2 * u * t * q.Y + t * t * b.Y));
                    }
                    p = b;
                    break;
                }
                case 'C':
                {
                    var c1 = (X: Num(d, ref i), Y: Num(d, ref i));
                    var c2 = (X: Num(d, ref i), Y: Num(d, ref i));
                    var b = (X: Num(d, ref i), Y: Num(d, ref i));
                    for (int k = 1; k <= 12; k++)
                    {
                        float t = k / 12f, u = 1 - t;
                        Add((u * u * u * p.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * b.X,
                             u * u * u * p.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * b.Y));
                    }
                    p = b;
                    break;
                }
                case 'Z' or 'z':
                    p = start;
                    cur = null;
                    break;
                default: throw new InvalidDataException($"path command {cmd}");
            }
        }
        return res;

        void Add((float X, float Y) pt)
        {
            if (cur == null) { cur = [p]; res.Add(cur); }
            cur.Add(pt);
        }
    }

    private static float Num(string d, ref int i)
    {
        while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
        int s = i;
        if (i < d.Length && d[i] is '-' or '+') i++;
        while (i < d.Length && (char.IsDigit(d[i]) || d[i] == '.')) i++;
        if (i < d.Length && d[i] is 'e' or 'E')
        {
            i++;
            if (i < d.Length && d[i] is '-' or '+') i++;
            while (i < d.Length && char.IsDigit(d[i])) i++;
        }
        return F(d[s..i]);
    }

    /// <summary>Renders the drawing scaled to <paramref name="w"/>×<paramref name="h"/>: straight RGBA8.</summary>
    public byte[] Render(int w, int h)
    {
        float sx = w / Width, sy = h / Height;
        var r = new float[w * h * 4]; // premultiplied
        var clips = new Dictionary<object, float[]>(ReferenceEqualityComparer.Instance);
        foreach (var s in _shapes)
        {
            float[]? clip = null;
            if (s.Clip != null && !clips.TryGetValue(s.Clip, out clip))
            {
                foreach (var (contours, evenOdd) in s.Clip)
                {
                    var c = Coverage(contours, evenOdd, sx, sy, w, h);
                    if (clip == null) clip = c;
                    else for (int i = 0; i < c.Length; i++) clip[i] = Math.Max(clip[i], c[i]);
                }
                clips[s.Clip] = clip ??= new float[w * h];
            }
            var cov = Coverage(s.Contours, s.EvenOdd, sx, sy, w, h);
            if (s.Stroke is { } st && st == s.Fill) Stroke(cov, s.Contours, s.StrokeWidth * (sx + sy) / 2, sx, sy, w, h);
            uint col = s.Fill;
            if (col >> 24 == 0) continue;
            float cr = (col & 0xFF) / 255f, cg = (col >> 8 & 0xFF) / 255f, cb = (col >> 16 & 0xFF) / 255f;
            for (int i = 0; i < cov.Length; i++)
            {
                float a = cov[i];
                if (clip != null) a *= clip[i];
                if (a <= 0) continue;
                int o = i * 4;
                float k = 1 - a;
                r[o] = cr * a + r[o] * k; r[o + 1] = cg * a + r[o + 1] * k; r[o + 2] = cb * a + r[o + 2] * k; r[o + 3] = a + r[o + 3] * k;
            }
        }
        var res = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            int o = i * 4;
            float a = r[o + 3];
            if (a <= 0.002f) continue;
            res[o] = (byte)Math.Clamp(r[o] / a * 255 + 0.5f, 0, 255);
            res[o + 1] = (byte)Math.Clamp(r[o + 1] / a * 255 + 0.5f, 0, 255);
            res[o + 2] = (byte)Math.Clamp(r[o + 2] / a * 255 + 0.5f, 0, 255);
            res[o + 3] = (byte)Math.Clamp(a * 255 + 0.5f, 0, 255);
        }
        return res;
    }

    /// <summary>Anti-aliased fill coverage (16 sub-scanlines, exact horizontal span coverage).</summary>
    private static float[] Coverage(List<List<(float X, float Y)>> contours, bool evenOdd, float sx, float sy, int w, int h)
    {
        var acc = new float[w * h];
        var edges = new List<(float X0, float Y0, float X1, float Y1)>();
        foreach (var c in contours)
            for (int i = 0; i < c.Count; i++)
            {
                var a = c[i];
                var b = c[(i + 1) % c.Count];
                edges.Add((a.X * sx, a.Y * sy, b.X * sx, b.Y * sy));
            }
        if (edges.Count == 0) return acc;
        const int Sub = 16;
        var row = new float[w + 2];
        var xs = new List<(float X, int Dir)>();
        for (int y = 0; y < h; y++)
        {
            Array.Clear(row);
            bool any = false;
            for (int s = 0; s < Sub; s++)
            {
                float yy = y + (s + 0.5f) / Sub;
                xs.Clear();
                foreach (var e in edges)
                {
                    if (e.Y0 == e.Y1) continue;
                    bool down = e.Y1 > e.Y0;
                    float ya = down ? e.Y0 : e.Y1, yb = down ? e.Y1 : e.Y0;
                    if (yy < ya || yy >= yb) continue;
                    float t = (yy - e.Y0) / (e.Y1 - e.Y0);
                    xs.Add((e.X0 + t * (e.X1 - e.X0), down ? 1 : -1));
                }
                if (xs.Count < 2) continue;
                xs.Sort((a, b) => a.X.CompareTo(b.X));
                int wind = 0;
                for (int i = 0; i < xs.Count - 1; i++)
                {
                    wind += xs[i].Dir;
                    bool inside = evenOdd ? (i & 1) == 0 : wind != 0;
                    if (inside) { Span(row, xs[i].X, xs[i + 1].X, 1f / Sub); any = true; }
                }
            }
            if (any)
                for (int x = 0; x < w; x++) acc[y * w + x] = Math.Min(1f, row[x]);
        }
        return acc;
    }

    private static void Span(float[] acc, float a, float b, float wgt)
    {
        a = Math.Max(0, a);
        b = Math.Min(acc.Length - 2, b);
        if (b <= a) return;
        int ia = (int)a, ib = (int)b;
        if (ia == ib) { acc[ia] += (b - a) * wgt; return; }
        acc[ia] += (ia + 1 - a) * wgt;
        for (int i = ia + 1; i < ib; i++) acc[i] += wgt;
        acc[ib] += (b - ib) * wgt;
    }

    /// <summary>Adds a round-joined stroke of width <paramref name="width"/> px along the contours (coverage max).</summary>
    private static void Stroke(float[] cov, List<List<(float X, float Y)>> contours, float width, float sx, float sy, int w, int h)
    {
        float half = width / 2;
        foreach (var c in contours)
            for (int i = 0; i < c.Count; i++)
            {
                float ax = c[i].X * sx, ay = c[i].Y * sy, bx = c[(i + 1) % c.Count].X * sx, by = c[(i + 1) % c.Count].Y * sy;
                int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ax, bx) - half - 1)), x1 = Math.Min(w, (int)MathF.Ceiling(MathF.Max(ax, bx) + half + 1));
                int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ay, by) - half - 1)), y1 = Math.Min(h, (int)MathF.Ceiling(MathF.Max(ay, by) + half + 1));
                float dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        float px = x + 0.5f - ax, py = y + 0.5f - ay;
                        float u = len2 > 0 ? Math.Clamp((px * dx + py * dy) / len2, 0, 1) : 0;
                        float ex = px - u * dx, ey = py - u * dy;
                        float d = MathF.Sqrt(ex * ex + ey * ey);
                        // Strokes thinner than a pixel cover proportionally less.
                        float a = half >= 0.5f ? Math.Clamp(half + 0.5f - d, 0, 1) : Math.Clamp(1 - d, 0, 1) * half * 2;
                        ref float v = ref cov[y * w + x];
                        if (a > v) v = a;
                    }
            }
    }
}
