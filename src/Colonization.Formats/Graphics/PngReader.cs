using System.Buffers.Binary;
using System.IO.Compression;

namespace Colonization.Formats.Graphics;

/// <summary>Decoded PNG as straight (non-premultiplied) RGBA8, or 8-bit grey for single-channel images.</summary>
public sealed record PngImage(int Width, int Height, int Channels, byte[] Data)
{
    /// <summary>RGBA8 regardless of the stored format.</summary>
    public byte[] ToRgba()
    {
        if (Channels == 4) return Data;
        var o = new byte[Width * Height * 4];
        for (int i = 0; i < Width * Height; i++)
        {
            byte v = Data[i];
            o[i * 4] = o[i * 4 + 1] = o[i * 4 + 2] = v;
            o[i * 4 + 3] = 255;
        }
        return o;
    }
}

/// <summary>
/// Minimal PNG decoder (non-interlaced; bit depths 1–8 for grey/indexed, 8 for RGB(A)/grey-alpha; tRNS on indexed and
/// RGB/grey). Greyscale without alpha decodes to one channel (HD pack remap layers), everything else to RGBA.
/// </summary>
public static class PngReader
{
    public static PngImage Read(string path) => Read(File.ReadAllBytes(path));

    public static PngImage Read(ReadOnlySpan<byte> png)
    {
        if (png.Length < 8 || png[0] != 0x89 || png[1] != 'P' || png[2] != 'N' || png[3] != 'G') throw new InvalidDataException("Not a PNG file.");
        int w = 0, h = 0, depth = 0, type = 0, interlace = 0;
        byte[]? plte = null, trns = null;
        using var idat = new MemoryStream();
        int p = 8;
        while (p + 8 <= png.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(png[p..]);
            var tag = png.Slice(p + 4, 4);
            var data = png.Slice(p + 8, len);
            if (tag.SequenceEqual("IHDR"u8))
            {
                w = BinaryPrimitives.ReadInt32BigEndian(data);
                h = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                depth = data[8];
                type = data[9];
                interlace = data[12];
            }
            else if (tag.SequenceEqual("PLTE"u8)) plte = data.ToArray();
            else if (tag.SequenceEqual("tRNS"u8)) trns = data.ToArray();
            else if (tag.SequenceEqual("IDAT"u8)) idat.Write(data);
            else if (tag.SequenceEqual("IEND"u8)) break;
            p += 12 + len;
        }
        if (w <= 0 || h <= 0) throw new InvalidDataException("PNG without IHDR.");
        if (interlace != 0) throw new NotSupportedException("Interlaced PNG is not supported.");
        int channels = type switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new InvalidDataException($"PNG colour type {type}.") };
        if (depth != 8 && (type is 2 or 4 or 6 || depth > 8)) throw new NotSupportedException($"PNG bit depth {depth} for colour type {type}.");
        int bpp = Math.Max(1, channels * depth / 8), stride = (w * channels * depth + 7) / 8;
        var raw = new byte[h * stride];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            var prev = new byte[stride];
            var line = new byte[stride];
            for (int y = 0; y < h; y++)
            {
                int filter = z.ReadByte();
                z.ReadExactly(line);
                Unfilter(filter, line, prev, bpp);
                line.CopyTo(raw, y * stride);
                (prev, line) = (line, prev);
            }
        }

        int Sample(int y, int x, int c)
        {
            if (depth == 8) return raw[y * stride + x * channels + c];
            int bit = x * depth, b = raw[y * stride + bit / 8];
            int v = b >> (8 - depth - bit % 8) & ((1 << depth) - 1);
            return type == 3 ? v : v * 255 / ((1 << depth) - 1);
        }

        if (type == 0 && trns == null)
        {
            var g = new byte[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) g[y * w + x] = (byte)Sample(y, x, 0);
            return new PngImage(w, h, 1, g);
        }
        var o = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                switch (type)
                {
                    case 0:
                    {
                        int v = Sample(y, x, 0);
                        o[i] = o[i + 1] = o[i + 2] = (byte)v;
                        o[i + 3] = (byte)(trns != null && trns.Length >= 2 && BinaryPrimitives.ReadUInt16BigEndian(trns) == v ? 0 : 255);
                        break;
                    }
                    case 2:
                        o[i] = (byte)Sample(y, x, 0); o[i + 1] = (byte)Sample(y, x, 1); o[i + 2] = (byte)Sample(y, x, 2);
                        o[i + 3] = (byte)(trns != null && trns.Length >= 6 && trns[1] == o[i] && trns[3] == o[i + 1] && trns[5] == o[i + 2] ? 0 : 255);
                        break;
                    case 3:
                    {
                        int v = Sample(y, x, 0);
                        if (plte != null && v * 3 + 2 < plte.Length) { o[i] = plte[v * 3]; o[i + 1] = plte[v * 3 + 1]; o[i + 2] = plte[v * 3 + 2]; }
                        o[i + 3] = trns != null && v < trns.Length ? trns[v] : (byte)255;
                        break;
                    }
                    case 4:
                        o[i] = o[i + 1] = o[i + 2] = (byte)Sample(y, x, 0);
                        o[i + 3] = (byte)Sample(y, x, 1);
                        break;
                    default:
                        Buffer.BlockCopy(raw, y * stride + x * 4, o, i, 4);
                        break;
                }
            }
        return new PngImage(w, h, 4, o);
    }

    private static void Unfilter(int filter, byte[] line, byte[] prev, int bpp)
    {
        for (int i = 0; i < line.Length; i++)
        {
            int a = i >= bpp ? line[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
            line[i] = filter switch
            {
                0 => line[i],
                1 => (byte)(line[i] + a),
                2 => (byte)(line[i] + b),
                3 => (byte)(line[i] + (a + b) / 2),
                4 => (byte)(line[i] + Paeth(a, b, c)),
                _ => throw new InvalidDataException($"PNG filter {filter}."),
            };
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
