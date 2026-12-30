using System.Buffers.Binary;
using System.IO.Compression;
using Colonization.Formats.Graphics;
using Colonization.Game.Engine;

namespace Colonization.Web.Protocol;

/// <summary>
/// Encodes the indexed screen (320×200, or wider in a widescreen layout) for one client as a FRAME message: only the rectangles that changed
/// since the previous frame sent to that client (a keyframe after connect / on request), the 32-colour
/// palette only when it changed, and the rectangle pixels compressed (zlib, RLE fallback, raw if smaller).
/// Layout (little-endian): u8 0x01 · u8 flags (1 keyframe, 2 palette) · u32 seq · [32 × RGB] · u8 encoding ·
/// u16 rect count · count × (u16 x, y, w, h) · u32 payload length · payload (rect pixels row by row, rects in order).
/// A keyframe is always one rectangle covering the whole screen, so it also carries the screen size; a change of
/// width (widescreen resize) forces one.
/// </summary>
public sealed class FrameEncoder
{
    /// <summary>Classic screen size (the default frame width).</summary>
    public const int Width = Surface.ScreenWidth, Height = Surface.ScreenHeight;
    /// <summary>Unchanged rows tolerated inside one rectangle before it is split.</summary>
    public const int MaxRowGap = 3;
    /// <summary>When the dirty area exceeds this fraction of the screen, the whole screen is sent as one rectangle.</summary>
    public const double FullFrameFraction = 0.55;

    private byte[] _last = new byte[Width * Height];
    private int _width = Width;
    private readonly Rgb[] _lastPalette = new Rgb[Palette.Size];
    private bool _hasLast;
    private uint _seq;

    public FrameEncoder(FrameEncoding encoding) => Encoding = encoding;

    public FrameEncoding Encoding { get; }

    /// <summary>Sequence number of the last frame produced.</summary>
    public uint Sequence => _seq;

    /// <summary>Forces the next frame to be a full keyframe with palette.</summary>
    public void Reset() => _hasLast = false;

    /// <summary>Returns the FRAME message for a 320×200 frame, or null when neither pixels nor palette changed.</summary>
    public byte[]? Encode(ReadOnlySpan<byte> pixels, ReadOnlySpan<Rgb> palette) => Encode(pixels, Width, palette);

    /// <summary>Returns the FRAME message for a <paramref name="width"/>×200 frame, or null when nothing changed.</summary>
    public byte[]? Encode(ReadOnlySpan<byte> pixels, int width, ReadOnlySpan<Rgb> palette)
    {
        if (width < Width || pixels.Length < width * Height) throw new ArgumentException($"Expected a {width}×{Height} frame.", nameof(pixels));
        pixels = pixels[..(width * Height)];
        if (width != _width)
        {
            _width = width;
            _last = new byte[width * Height];
            _hasLast = false;
        }
        bool keyframe = !_hasLast;
        bool paletteChanged = keyframe || !palette.SequenceEqual(_lastPalette);
        var rects = keyframe ? [new Rect(0, 0, width, Height)] : DirtyRects(_last, pixels, width);
        if (rects.Count == 0 && !paletteChanged) return null;

        var raw = new byte[rects.Sum(r => r.W * r.H)];
        int o = 0;
        foreach (var r in rects)
            for (int y = r.Y; y < r.Bottom; y++)
            {
                pixels.Slice(y * width + r.X, r.W).CopyTo(raw.AsSpan(o));
                o += r.W;
            }
        var (encoding, payload) = Compress(raw);

        int size = 1 + 1 + 4 + (paletteChanged ? Palette.Size * 3 : 0) + 1 + 2 + rects.Count * 8 + 4 + payload.Length;
        var msg = new byte[size];
        int p = 0;
        msg[p++] = WireProtocol.Frame;
        msg[p++] = (byte)((keyframe ? WireProtocol.FrameKeyframe : 0) | (paletteChanged ? WireProtocol.FramePalette : 0));
        BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(p), ++_seq);
        p += 4;
        if (paletteChanged)
            foreach (var c in palette[..Palette.Size])
            {
                msg[p++] = c.R;
                msg[p++] = c.G;
                msg[p++] = c.B;
            }
        msg[p++] = (byte)encoding;
        BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(p), (ushort)rects.Count);
        p += 2;
        foreach (var r in rects)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(p), (ushort)r.X);
            BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(p + 2), (ushort)r.Y);
            BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(p + 4), (ushort)r.W);
            BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(p + 6), (ushort)r.H);
            p += 8;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(p), (uint)payload.Length);
        p += 4;
        payload.CopyTo(msg, p);

        pixels.CopyTo(_last);
        palette[..Palette.Size].CopyTo(_lastPalette);
        _hasLast = true;
        return msg;
    }

    private (FrameEncoding, byte[]) Compress(byte[] raw)
    {
        if (raw.Length < 32 || Encoding == FrameEncoding.Raw) return (FrameEncoding.Raw, raw);
        using var ms = new MemoryStream(raw.Length / 4 + 16);
        if (Encoding == FrameEncoding.Deflate)
            using (var z = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true)) z.Write(raw);
        else Rle.Encode(raw, ms);
        return ms.Length < raw.Length ? (Encoding, ms.ToArray()) : (FrameEncoding.Raw, raw);
    }

    /// <summary>
    /// Rectangles covering every changed pixel: consecutive changed rows (allowing small gaps) are merged
    /// and take the union of their changed column ranges. Falls back to one full-screen rectangle when most
    /// of the screen changed.
    /// </summary>
    public static List<Rect> DirtyRects(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after, int width = Width)
    {
        var rects = new List<Rect>();
        int top = -1, bottom = -1, left = 0, right = 0, area = 0;
        for (int y = 0; y < Height; y++)
        {
            var a = before.Slice(y * width, width);
            var b = after.Slice(y * width, width);
            if (a.SequenceEqual(b))
            {
                if (top >= 0 && y - bottom > MaxRowGap) Flush();
                continue;
            }
            int x0 = a.CommonPrefixLength(b);
            int x1 = width - 1;
            while (a[x1] == b[x1]) x1--;
            if (top < 0)
            {
                top = y;
                left = x0;
                right = x1;
            }
            else
            {
                left = Math.Min(left, x0);
                right = Math.Max(right, x1);
            }
            bottom = y;
        }
        if (top >= 0) Flush();
        if (area > width * Height * FullFrameFraction) return [new Rect(0, 0, width, Height)];
        return rects;

        void Flush()
        {
            var r = new Rect(left, top, right - left + 1, bottom - top + 1);
            rects.Add(r);
            area += r.W * r.H;
            top = -1;
        }
    }
}
