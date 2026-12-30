namespace Colonization.Formats.Graphics;

/// <summary>
/// Full-screen ".pik" picture (RNC-packed on disk). Plane-sequential 5-bitplane image:
/// <list type="bullet">
/// <item>40000 bytes: 320×200, no palette (uses the active screen palette, normally Viceroy.pal).</item>
/// <item>40384 bytes: 320×200 + 256-byte colour remap table + 32-entry 0x00RRGGBB palette.</item>
/// <item>51200 bytes: 320×256 (Background.pik, shown with AGA.pal in the AGA backdrop window).</item>
/// </list>
/// </summary>
public sealed class PikImage
{
    public const int Depth = 5;

    public IndexedImage Image { get; }
    public Palette? EmbeddedPalette { get; }
    public byte[]? RemapTable { get; }

    private PikImage(IndexedImage image, Palette? palette, byte[]? remap)
    {
        Image = image;
        EmbeddedPalette = palette;
        RemapTable = remap;
    }

    public static PikImage Parse(string name, ReadOnlySpan<byte> d)
    {
        int width = 320;
        int height = d.Length switch
        {
            40000 or 40384 => 200,
            51200 => 256,
            _ => throw new InvalidDataException($"Unrecognised .pik size {d.Length} for {name}."),
        };
        int planes = width / 8 * height * Depth;
        var img = Planar.DecodeSequential(d, width, height, Depth, width / 8);
        if (d.Length == planes + 384)
        {
            var remap = d.Slice(planes, 256).ToArray();
            var pal = Palette.Parse(name, d.Slice(planes + 256, 128));
            return new PikImage(img, pal, remap);
        }
        return new PikImage(img, null, null);
    }
}
