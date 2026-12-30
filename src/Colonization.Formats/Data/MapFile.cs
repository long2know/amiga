using System.Buffers.Binary;

namespace Colonization.Formats.Data;

/// <summary>
/// "Amer2.mp" pre-made America map (little-endian; inherited from the PC version).
/// <code>u16 width (58), u16 height (72), u16 unknown (4); then width*height bytes per layer × 3</code>
/// Layer 0 is the terrain tile layer (low 5 bits = terrain type, upper bits = forest/hills/river flags as on PC);
/// layers 1-2 hold per-tile auxiliary data (on PC: visibility/region path layers). Raw values are preserved.
/// </summary>
public sealed class MapFile
{
    public int Width { get; private init; }
    public int Height { get; private init; }
    public int HeaderValue3 { get; private init; }
    public IReadOnlyList<byte[]> Layers { get; private init; } = [];

    public static MapFile Parse(ReadOnlySpan<byte> d)
    {
        int w = BinaryPrimitives.ReadUInt16LittleEndian(d);
        int h = BinaryPrimitives.ReadUInt16LittleEndian(d[2..]);
        int u = BinaryPrimitives.ReadUInt16LittleEndian(d[4..]);
        int size = w * h;
        int count = (d.Length - 6) / size;
        if (count < 1 || 6 + count * size != d.Length) throw new InvalidDataException("Unexpected .mp layout.");
        var layers = new List<byte[]>();
        for (int i = 0; i < count; i++) layers.Add(d.Slice(6 + i * size, size).ToArray());
        return new MapFile { Width = w, Height = h, HeaderValue3 = u, Layers = layers };
    }
}

/// <summary>
/// "America.mov": world-generation cache read/written by hunk35 (FUN_00027C0E / FUN_00027C98) as three
/// fread/fwrite records: 270 bytes (buffer 0x80DA2), 270 bytes (buffer 0x80EB0), 32 bytes (buffer 0x80752).
/// The record semantics are not yet identified; bytes are preserved verbatim.
/// </summary>
public sealed record AmericaMov(byte[] Record1, byte[] Record2, byte[] Record3)
{
    public static AmericaMov Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length != 572) throw new InvalidDataException("America.mov must be 572 bytes.");
        return new AmericaMov(d[..270].ToArray(), d.Slice(270, 270).ToArray(), d.Slice(540, 32).ToArray());
    }
}
