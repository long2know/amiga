namespace Colonization.Formats.Graphics;

/// <summary>
/// Chunky 8-bit indexed image. Values 0-31 are palette indices; <see cref="Transparent"/> marks
/// pixels cleared by a sprite mask plane.
/// </summary>
public sealed class IndexedImage
{
    public const byte Transparent = 32;

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public IndexedImage(int width, int height, byte[]? pixels = null)
    {
        Width = width;
        Height = height;
        Pixels = pixels ?? new byte[width * height];
        if (Pixels.Length != width * height) throw new ArgumentException("Pixel buffer size mismatch.");
    }

    public byte this[int x, int y]
    {
        get => Pixels[y * Width + x];
        set => Pixels[y * Width + x] = value;
    }

    public bool HasTransparency => Array.IndexOf(Pixels, Transparent) >= 0;

    public void Blit(IndexedImage src, int dx, int dy)
    {
        for (int y = 0; y < src.Height; y++)
            Array.Copy(src.Pixels, y * src.Width, Pixels, (dy + y) * Width + dx, src.Width);
    }

    /// <summary>Converts to 32-bit RGBA (transparent pixels get alpha 0).</summary>
    public byte[] ToRgba(Palette palette)
    {
        var rgba = new byte[Pixels.Length * 4];
        for (int i = 0; i < Pixels.Length; i++)
        {
            byte p = Pixels[i];
            if (p == Transparent) continue;
            var c = palette[p & 31];
            rgba[i * 4] = c.R; rgba[i * 4 + 1] = c.G; rgba[i * 4 + 2] = c.B; rgba[i * 4 + 3] = 255;
        }
        return rgba;
    }
}

/// <summary>Amiga bitplane helpers.</summary>
public static class Planar
{
    /// <summary>
    /// Decodes plane-sequential bitplanes (all rows of plane 0, then plane 1, ...) into chunky pixels.
    /// </summary>
    public static IndexedImage DecodeSequential(ReadOnlySpan<byte> data, int width, int height, int depth, int bytesPerRow)
    {
        var img = new IndexedImage(width, height);
        int planeSize = bytesPerRow * height;
        for (int p = 0; p < depth; p++)
        {
            var plane = data.Slice(p * planeSize, planeSize);
            for (int y = 0; y < height; y++)
            {
                int row = y * bytesPerRow;
                int dst = y * width;
                for (int x = 0; x < width; x++)
                    if ((plane[row + (x >> 3)] & (0x80 >> (x & 7))) != 0) img.Pixels[dst + x] |= (byte)(1 << p);
            }
        }
        return img;
    }
}
