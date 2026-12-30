using System.IO.Compression;
using System.Text;

namespace Colonization.Formats.Graphics;

/// <summary>Dependency-free PNG encoder (indexed colour type 3, greyscale type 0 and RGBA colour type 6).</summary>
public static class PngWriter
{
    /// <summary>
    /// Writes an 8-bit palette PNG preserving the original colour indices. Index 32
    /// (<see cref="IndexedImage.Transparent"/>) is emitted as a fully transparent palette entry.
    /// </summary>
    public static void WriteIndexed(Stream s, IndexedImage img, IReadOnlyList<Rgb> palette)
    {
        bool transparent = img.HasTransparency;
        int entries = transparent ? Math.Max(palette.Count, IndexedImage.Transparent + 1) : palette.Count;
        var plte = new byte[entries * 3];
        for (int i = 0; i < Math.Min(entries, palette.Count); i++)
        {
            plte[i * 3] = palette[i].R; plte[i * 3 + 1] = palette[i].G; plte[i * 3 + 2] = palette[i].B;
        }
        byte[]? trns = null;
        if (transparent)
        {
            trns = new byte[IndexedImage.Transparent + 1];
            Array.Fill(trns, (byte)255);
            trns[IndexedImage.Transparent] = 0;
        }
        Write(s, img.Width, img.Height, 3, img.Pixels, 1, plte, trns);
    }

    public static void WriteIndexed(string path, IndexedImage img, IReadOnlyList<Rgb> palette)
    {
        using var f = File.Create(path);
        WriteIndexed(f, img, palette);
    }

    public static void WriteRgba(string path, int width, int height, byte[] rgba)
    {
        using var f = File.Create(path);
        Write(f, width, height, 6, rgba, 4, null, null);
    }

    /// <summary>8-bit greyscale (colour type 0), e.g. HD pack remap layers.</summary>
    public static void WriteGray(string path, int width, int height, byte[] gray)
    {
        using var f = File.Create(path);
        Write(f, width, height, 0, gray, 1, null, null);
    }

    public static void WriteRgba(Stream s, int width, int height, byte[] rgba) => Write(s, width, height, 6, rgba, 4, null, null);

    private static void Write(Stream s, int w, int h, byte colorType, byte[] pixels, int bpp, byte[]? plte, byte[]? trns)
    {
        s.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        Put32(ihdr, 0, (uint)w); Put32(ihdr, 4, (uint)h);
        ihdr[8] = 8; ihdr[9] = colorType;
        Chunk(s, "IHDR", ihdr);
        if (plte != null) Chunk(s, "PLTE", plte);
        if (trns != null) Chunk(s, "tRNS", trns);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            int stride = w * bpp;
            for (int y = 0; y < h; y++)
            {
                z.WriteByte(0);
                z.Write(pixels, y * stride, stride);
            }
        }
        Chunk(s, "IDAT", raw.ToArray());
        Chunk(s, "IEND", []);
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        Put32(len, 0, (uint)data.Length);
        s.Write(len);
        var t = Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        uint crc = Crc32(t, 0xFFFFFFFF);
        crc = Crc32(data, crc) ^ 0xFFFFFFFF;
        var c = new byte[4];
        Put32(c, 0, crc);
        s.Write(c);
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(byte[] data, uint crc)
    {
        foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static void Put32(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }
}
