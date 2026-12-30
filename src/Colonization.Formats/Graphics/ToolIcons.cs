namespace Colonization.Formats.Graphics;

/// <summary>
/// ToolIcons.dat / ToolIcons2.dat: raw ImageData for 18 Intuition Image structures
/// (table at 0x73FA2 in the executable): 17×15 pixels, depth 2, 2 words (32 px) per row,
/// plane-sequential, 120 bytes each. ToolIcons2 is the alternate set picked by the screen-mode check.
/// Colours are UI pens 0-3.
/// </summary>
public static class ToolIcons
{
    public const int Count = 18, Width = 17, Height = 15, Depth = 2, BytesPerRow = 4;
    public const int BytesPerIcon = BytesPerRow * Height * Depth;

    public static IReadOnlyList<IndexedImage> Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length < Count * BytesPerIcon) throw new InvalidDataException("Tool icon data is truncated.");
        var list = new List<IndexedImage>(Count);
        for (int i = 0; i < Count; i++)
            list.Add(Planar.DecodeSequential(d.Slice(i * BytesPerIcon, BytesPerIcon), Width, Height, Depth, BytesPerRow));
        return list;
    }
}
