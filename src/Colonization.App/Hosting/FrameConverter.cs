using Colonization.Formats.Graphics;
using Colonization.Game.Engine;

namespace Colonization.App.Hosting;

/// <summary>Converts the indexed screen surface to opaque RGBA with the active palette.</summary>
public static class FrameConverter
{
    public static void ToRgba(Surface screen, Palette palette, Span<byte> rgba)
    {
        var px = screen.Image.Pixels;
        if (rgba.Length < px.Length * 4) throw new ArgumentException("RGBA buffer too small.", nameof(rgba));
        Span<uint> lut = stackalloc uint[Palette.Size];
        for (int i = 0; i < Palette.Size; i++)
        {
            var c = palette[i];
            lut[i] = c.R | (uint)c.G << 8 | (uint)c.B << 16 | 0xFF000000u;
        }
        var dst = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(rgba);
        // Little-endian packing yields R,G,B,A byte order. Index 32 (transparent) never reaches the
        // screen; any out-of-range index wraps like the 5-bitplane display would.
        for (int i = 0; i < px.Length; i++) dst[i] = lut[px[i] & (Palette.Size - 1)];
    }

    public static byte[] ToRgba(Surface screen, Palette palette)
    {
        var rgba = new byte[screen.Width * screen.Height * 4];
        ToRgba(screen, palette, rgba);
        return rgba;
    }
}
