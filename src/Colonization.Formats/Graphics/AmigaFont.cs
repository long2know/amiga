using System.Text;
using Colonization.Formats.Amiga;
using Colonization.Formats.IO;

namespace Colonization.Formats.Graphics;

public sealed record AmigaGlyph(int Code, int BitOffset, int BitWidth, int Spacing, int Kerning);

/// <summary>
/// AmigaOS diskfont (e.g. Fonts/fonttiny/8). A hunk file whose single hunk holds
/// <c>moveq #-1,d0; rts</c>, a DiskFontHeader and a TextFont structure. Pointers are relocated
/// relative to the hunk start. The glyph strike is one 1-bit bitmap of <c>Modulo × YSize</c>.
/// </summary>
public sealed class AmigaFont
{
    public const ushort DiskFontFileId = 0x0F80;

    public string Name { get; private init; } = "";
    public int YSize { get; private init; }
    public int XSize { get; private init; }
    public int Baseline { get; private init; }
    public byte Style { get; private init; }
    public byte Flags { get; private init; }
    public int LoChar { get; private init; }
    public int HiChar { get; private init; }
    public int Modulo { get; private init; }
    public bool Proportional => (Flags & 0x20) != 0;
    public IReadOnlyList<AmigaGlyph> Glyphs { get; private init; } = [];

    /// <summary>The strike bitmap: value 1 = ink, 0 = background.</summary>
    public IndexedImage Strike { get; private init; } = new(1, 1);

    public static AmigaFont Parse(ReadOnlySpan<byte> file)
    {
        var hunk = HunkExecutable.Parse(file);
        byte[] d = hunk.Flatten(0);
        const int dfh = 4;                    // after moveq/rts
        if (BigEndian.U16(d, dfh + 14) != DiskFontFileId) throw new InvalidDataException("Not a diskfont.");
        string name = ReadCString(d, dfh + 22, 32);
        int tf = dfh + 54 + 20;              // DiskFontHeader (54) + tf_Message (20)
        int ySize = BigEndian.U16(d, tf);
        byte style = d[tf + 2], flags = d[tf + 3];
        int xSize = BigEndian.U16(d, tf + 4), baseline = BigEndian.U16(d, tf + 6);
        int lo = d[tf + 12], hi = d[tf + 13];
        int charData = (int)BigEndian.U32(d, tf + 14);
        int modulo = BigEndian.U16(d, tf + 18);
        int charLoc = (int)BigEndian.U32(d, tf + 20);
        int charSpace = (int)BigEndian.U32(d, tf + 24);
        int charKern = (int)BigEndian.U32(d, tf + 28);

        var glyphs = new List<AmigaGlyph>();
        for (int i = 0; i <= hi - lo + 1; i++) // last entry is the "not defined" glyph
        {
            int off = BigEndian.U16(d, charLoc + i * 4), width = BigEndian.U16(d, charLoc + i * 4 + 2);
            int space = charSpace != 0 ? BigEndian.I16(d, charSpace + i * 2) : xSize;
            int kern = charKern != 0 ? BigEndian.I16(d, charKern + i * 2) : 0;
            glyphs.Add(new AmigaGlyph(i <= hi - lo ? lo + i : -1, off, width, space, kern));
        }

        var strike = new IndexedImage(modulo * 8, ySize);
        for (int y = 0; y < ySize; y++)
            for (int x = 0; x < modulo * 8; x++)
                strike[x, y] = (byte)((d[charData + y * modulo + (x >> 3)] >> (7 - (x & 7))) & 1);

        return new AmigaFont
        {
            Name = name, YSize = ySize, XSize = xSize, Baseline = baseline, Style = style, Flags = flags,
            LoChar = lo, HiChar = hi, Modulo = modulo, Glyphs = glyphs, Strike = strike,
        };
    }

    private static string ReadCString(byte[] d, int o, int max)
    {
        int end = Array.IndexOf(d, (byte)0, o, max);
        return Encoding.Latin1.GetString(d, o, (end < 0 ? o + max : end) - o);
    }
}
