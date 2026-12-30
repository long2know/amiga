using System.Buffers.Binary;
using System.IO.Compression;

namespace Colonization.Enhance.Tests.Vector;

/// <summary>Minimal PNG decoder for the test assertions (8-bit greyscale, grey+alpha, RGB, RGBA; non-interlaced).</summary>
internal sealed class PngImage
{
    public int Width { get; private init; }
    public int Height { get; private init; }
    /// <summary>RGBA, 4 bytes per pixel.</summary>
    public byte[] Rgba { get; private init; } = [];

    public (byte R, byte G, byte B, byte A) this[int x, int y]
    {
        get { int i = (y * Width + x) * 4; return (Rgba[i], Rgba[i + 1], Rgba[i + 2], Rgba[i + 3]); }
    }

    public static PngImage Load(string path)
    {
        byte[] d = File.ReadAllBytes(path);
        int pos = 8, w = 0, h = 0, depth = 0, type = 0;
        byte[]? plte = null;
        var idat = new MemoryStream();
        while (pos < d.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(pos));
            string t = System.Text.Encoding.ASCII.GetString(d, pos + 4, 4);
            var body = d.AsSpan(pos + 8, len);
            if (t == "IHDR")
            {
                w = BinaryPrimitives.ReadInt32BigEndian(body);
                h = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                depth = body[8];
                type = body[9];
                if (body[12] != 0) throw new NotSupportedException("interlaced PNG");
            }
            else if (t == "PLTE") plte = body.ToArray();
            else if (t == "IDAT") idat.Write(body);
            else if (t == "IEND") break;
            pos += len + 12;
        }
        if (depth != 8) throw new NotSupportedException($"bit depth {depth}");
        int ch = type switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new NotSupportedException($"colour type {type}") };
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        var raw = new MemoryStream();
        z.CopyTo(raw);
        byte[] r = raw.ToArray();
        int stride = w * ch;
        var cur = new byte[stride];
        var prev = new byte[stride];
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int f = r[y * (stride + 1)];
            Array.Copy(r, y * (stride + 1) + 1, cur, 0, stride);
            for (int i = 0; i < stride; i++)
            {
                int a = i >= ch ? cur[i - ch] : 0, b = prev[i], c = i >= ch ? prev[i - ch] : 0;
                cur[i] = (byte)(cur[i] + f switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => throw new InvalidDataException("bad filter"),
                });
            }
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4, s = x * ch;
                switch (type)
                {
                    case 0: rgba[o] = rgba[o + 1] = rgba[o + 2] = cur[s]; rgba[o + 3] = 255; break;
                    case 4: rgba[o] = rgba[o + 1] = rgba[o + 2] = cur[s]; rgba[o + 3] = cur[s + 1]; break;
                    case 2: rgba[o] = cur[s]; rgba[o + 1] = cur[s + 1]; rgba[o + 2] = cur[s + 2]; rgba[o + 3] = 255; break;
                    case 3:
                        rgba[o] = plte![cur[s] * 3]; rgba[o + 1] = plte[cur[s] * 3 + 1]; rgba[o + 2] = plte[cur[s] * 3 + 2]; rgba[o + 3] = 255;
                        break;
                    default: Array.Copy(cur, s, rgba, o, 4); break;
                }
            }
            (prev, cur) = (cur, prev);
        }
        return new PngImage { Width = w, Height = h, Rgba = rgba };
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}

/// <summary>Minimal TrueType reader: head, hhea, maxp, hmtx, cmap (format 4) and glyf bounds.</summary>
internal sealed class TrueTypeInfo
{
    public int UnitsPerEm, Ascender, Descender, NumGlyphs;
    public int[] Advance = [];
    public Dictionary<int, int> Cmap = [];
    /// <summary>Per glyph: number of contours and bounds (xMin, yMin, xMax, yMax); 0 contours for empty glyphs.</summary>
    public (int Contours, int XMin, int YMin, int XMax, int YMax)[] Glyphs = [];

    public static TrueTypeInfo Load(string path)
    {
        byte[] d = File.ReadAllBytes(path);
        var tables = new Dictionary<string, int>();
        int n = U16(d, 4);
        for (int i = 0; i < n; i++)
            tables[System.Text.Encoding.ASCII.GetString(d, 12 + i * 16, 4)] = (int)U32(d, 12 + i * 16 + 8);
        var t = new TrueTypeInfo();
        int head = tables["head"], hhea = tables["hhea"], maxp = tables["maxp"], hmtx = tables["hmtx"];
        t.UnitsPerEm = U16(d, head + 18);
        int locFormat = I16(d, head + 50);
        t.Ascender = I16(d, hhea + 4);
        t.Descender = I16(d, hhea + 6);
        int nh = U16(d, hhea + 34);
        t.NumGlyphs = U16(d, maxp + 4);
        t.Advance = new int[t.NumGlyphs];
        for (int g = 0; g < t.NumGlyphs; g++) t.Advance[g] = U16(d, hmtx + Math.Min(g, nh - 1) * 4);

        int cmap = tables["cmap"];
        for (int i = 0; i < U16(d, cmap + 2); i++)
        {
            int pid = U16(d, cmap + 4 + i * 8), eid = U16(d, cmap + 6 + i * 8);
            int off = cmap + (int)U32(d, cmap + 8 + i * 8);
            if (U16(d, off) != 4 || !(pid == 3 && eid == 1 || pid == 0)) continue;
            int segX2 = U16(d, off + 6);
            int ends = off + 14, starts = ends + segX2 + 2, deltas = starts + segX2, ranges = deltas + segX2;
            for (int s = 0; s < segX2 / 2; s++)
            {
                int end = U16(d, ends + s * 2), start = U16(d, starts + s * 2), delta = I16(d, deltas + s * 2), ro = U16(d, ranges + s * 2);
                for (int c = start; c <= end && c != 0xFFFF; c++)
                {
                    int g = ro == 0 ? (c + delta) & 0xFFFF : U16(d, ranges + s * 2 + ro + (c - start) * 2);
                    if (ro != 0 && g != 0) g = (g + delta) & 0xFFFF;
                    if (g != 0) t.Cmap[c] = g;
                }
            }
            break;
        }

        int loca = tables["loca"], glyf = tables["glyf"];
        t.Glyphs = new (int, int, int, int, int)[t.NumGlyphs];
        for (int g = 0; g < t.NumGlyphs; g++)
        {
            int a = locFormat == 0 ? U16(d, loca + g * 2) * 2 : (int)U32(d, loca + g * 4);
            int b = locFormat == 0 ? U16(d, loca + g * 2 + 2) * 2 : (int)U32(d, loca + g * 4 + 4);
            if (b <= a) continue;
            int o = glyf + a;
            t.Glyphs[g] = (I16(d, o), I16(d, o + 2), I16(d, o + 4), I16(d, o + 6), I16(d, o + 8));
        }
        return t;
    }

    private static int U16(byte[] d, int o) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(o));
    private static int I16(byte[] d, int o) => BinaryPrimitives.ReadInt16BigEndian(d.AsSpan(o));
    private static uint U32(byte[] d, int o) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(o));
}
