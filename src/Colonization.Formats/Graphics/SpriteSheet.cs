using Colonization.Formats.IO;

namespace Colonization.Formats.Graphics;

/// <summary>How an output bitplane is produced (frame header plane map).</summary>
public enum PlaneSource : byte
{
    Stored = 1,  // copy stored plane N
    AllOnes = 2,
    AllZeros = 3,
}

public sealed record SpriteFrame(
    int Index,
    int X,
    int Y,
    int Width,
    int Height,
    int BytesPerRow,
    ushort Flags,
    int StoredPlanes,
    int Depth,
    IReadOnlyList<(int Plane, PlaneSource Source)> PlaneMap,
    IndexedImage Image)
{
    public bool HasMask => (Flags & SpriteSheet.FlagMasked) != 0;
}

/// <summary>
/// ".ss" sprite sheet (RNC-packed on disk).
/// <code>
/// u16 frameCount
/// frameCount × { u32 offset; i16 x; i16 y; u16 width; u16 height }   // directory (12 bytes each)
/// frame @offset:
///   u16 width, height, bytesPerRow; i16 x, y; u16 flags (0x20 = mask plane follows)
///   u8 storedPlanes, u8 depth (5)
///   5 × { u8 plane, u8 mode }   mode 1 = stored plane N, 2 = all ones, 3 = all zeros
///   storedPlanes × (bytesPerRow*height) plane-sequential bitplanes, then optional mask plane
/// </code>
/// Mask bit 1 = opaque. Planes that are constant across the frame are not stored, which is why
/// e.g. woodcuts carry 4 planes but render with colours 16-31.
/// </summary>
public sealed class SpriteSheet
{
    public const ushort FlagMasked = 0x20;
    public const int FrameHeaderSize = 24;

    public string Name { get; }
    public IReadOnlyList<SpriteFrame> Frames { get; }

    private SpriteSheet(string name, List<SpriteFrame> frames)
    {
        Name = name;
        Frames = frames;
    }

    public static SpriteSheet Parse(string name, ReadOnlySpan<byte> d)
    {
        int count = BigEndian.U16(d, 0);
        var frames = new List<SpriteFrame>(count);
        for (int i = 0; i < count; i++)
        {
            int dir = 2 + i * 12;
            int o = (int)BigEndian.U32(d, dir);
            int w = BigEndian.U16(d, o), h = BigEndian.U16(d, o + 2), bpr = BigEndian.U16(d, o + 4);
            int x = BigEndian.I16(d, o + 6), y = BigEndian.I16(d, o + 8);
            ushort flags = BigEndian.U16(d, o + 10);
            int stored = d[o + 12], depth = d[o + 13];
            var map = new (int, PlaneSource)[depth];
            for (int k = 0; k < depth; k++) map[k] = (d[o + 14 + 2 * k], (PlaneSource)d[o + 15 + 2 * k]);
            var data = d[(o + FrameHeaderSize)..];
            int planeSize = bpr * h;
            int needed = (stored + ((flags & FlagMasked) != 0 ? 1 : 0)) * planeSize;
            if (data.Length < needed) throw new InvalidDataException($"{name} frame {i} is truncated.");

            var img = new IndexedImage(w, h);
            for (int k = 0; k < depth; k++)
            {
                var (plane, src) = map[k];
                byte bit = (byte)(1 << k);
                switch (src)
                {
                    case PlaneSource.AllOnes:
                        for (int p = 0; p < img.Pixels.Length; p++) img.Pixels[p] |= bit;
                        break;
                    case PlaneSource.AllZeros:
                        break;
                    case PlaneSource.Stored:
                        ApplyPlane(img, data.Slice(plane * planeSize, planeSize), bpr, bit);
                        break;
                    default:
                        throw new InvalidDataException($"{name} frame {i}: unknown plane mode {(int)src}.");
                }
            }
            if ((flags & FlagMasked) != 0)
            {
                var mask = data.Slice(stored * planeSize, planeSize);
                for (int yy = 0; yy < h; yy++)
                    for (int xx = 0; xx < w; xx++)
                        if ((mask[yy * bpr + (xx >> 3)] & (0x80 >> (xx & 7))) == 0)
                            img[xx, yy] = IndexedImage.Transparent;
            }
            frames.Add(new SpriteFrame(i, x, y, w, h, bpr, flags, stored, depth, map, img));
        }
        return new SpriteSheet(name, frames);
    }

    private static void ApplyPlane(IndexedImage img, ReadOnlySpan<byte> plane, int bpr, byte bit)
    {
        for (int y = 0; y < img.Height; y++)
            for (int x = 0; x < img.Width; x++)
                if ((plane[y * bpr + (x >> 3)] & (0x80 >> (x & 7))) != 0) img.Pixels[y * img.Width + x] |= bit;
    }

    /// <summary>Packs all frames into one atlas (simple shelf packing) and returns frame rectangles.</summary>
    public (IndexedImage Atlas, (int X, int Y)[] Positions) BuildAtlas(int maxWidth = 1024, int padding = 1)
    {
        var pos = new (int, int)[Frames.Count];
        int x = 0, y = 0, rowH = 0, width = 0;
        foreach (var f in Frames)
        {
            if (x > 0 && x + f.Width > maxWidth) { x = 0; y += rowH + padding; rowH = 0; }
            pos[f.Index] = (x, y);
            x += f.Width + padding;
            rowH = Math.Max(rowH, f.Height);
            width = Math.Max(width, x);
        }
        var atlas = new IndexedImage(Math.Max(1, width), Math.Max(1, y + rowH));
        Array.Fill(atlas.Pixels, IndexedImage.Transparent);
        foreach (var f in Frames) atlas.Blit(f.Image, pos[f.Index].Item1, pos[f.Index].Item2);
        return (atlas, pos);
    }
}
