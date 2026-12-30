using Colonization.Formats.IO;

namespace Colonization.Formats.Amiga;

public enum HunkKind { Code, Data, Bss }

public sealed record Hunk(int Index, HunkKind Kind, int AllocSize, byte[] Content, IReadOnlyList<(int Offset, int TargetHunk)> Relocs32);

/// <summary>
/// AmigaOS LoadSeg() hunk file (HUNK_HEADER 0x3F3). Used for the game executable and for diskfont files.
/// </summary>
public sealed class HunkExecutable
{
    private const uint HunkHeader = 0x3F3, HunkCode = 0x3E9, HunkData = 0x3EA, HunkBss = 0x3EB,
        HunkReloc32 = 0x3EC, HunkSymbol = 0x3F0, HunkDebug = 0x3F1, HunkEnd = 0x3F2;

    public IReadOnlyList<Hunk> Hunks { get; }

    private HunkExecutable(List<Hunk> hunks) => Hunks = hunks;

    public static bool IsHunkFile(ReadOnlySpan<byte> d) => d.Length >= 4 && BigEndian.U32(d, 0) == HunkHeader;

    public static HunkExecutable Parse(ReadOnlySpan<byte> span)
    {
        byte[] d = span.ToArray();
        int p = 0;
        uint L() { uint v = BigEndian.U32(d, p); p += 4; return v; }
        if (L() != HunkHeader) throw new InvalidDataException("Not an AmigaOS hunk file.");
        while (L() != 0) { } // resident library names (always empty in practice)
        L();
        int first = (int)L(), last = (int)L();
        var alloc = new int[last - first + 1];
        for (int i = 0; i < alloc.Length; i++) alloc[i] = (int)(L() & 0x3FFFFFFF) * 4;

        var hunks = new List<Hunk>();
        HunkKind kind = HunkKind.Code;
        byte[] content = [];
        var relocs = new List<(int, int)>();
        while (p < d.Length && hunks.Count < alloc.Length)
        {
            uint type = L() & 0x3FFFFFFF;
            switch (type)
            {
                case HunkCode or HunkData:
                    kind = type == HunkCode ? HunkKind.Code : HunkKind.Data;
                    int size = (int)L() * 4;
                    content = d.AsSpan(p, size).ToArray();
                    p += size;
                    break;
                case HunkBss:
                    kind = HunkKind.Bss;
                    L();
                    break;
                case HunkReloc32:
                    for (uint n = L(); n != 0; n = L())
                    {
                        int target = (int)L();
                        for (int i = 0; i < n; i++) relocs.Add(((int)L(), target));
                    }
                    break;
                case HunkSymbol:
                    for (uint n = L(); n != 0; n = L()) p += (int)n * 4 + 4;
                    break;
                case HunkDebug:
                    p += (int)L() * 4;
                    break;
                case HunkEnd:
                    hunks.Add(new Hunk(hunks.Count, kind, Math.Max(alloc[hunks.Count], content.Length), content, relocs));
                    content = [];
                    relocs = [];
                    break;
                default:
                    throw new InvalidDataException($"Unsupported hunk type 0x{type:X}.");
            }
        }
        return new HunkExecutable(hunks);
    }

    /// <summary>Returns hunk addresses when all hunks are laid out consecutively (8-byte aligned) from <paramref name="baseAddress"/>.</summary>
    public uint[] Layout(uint baseAddress)
    {
        var addr = new uint[Hunks.Count];
        uint a = baseAddress;
        for (int i = 0; i < Hunks.Count; i++) { addr[i] = a; a += (uint)((Hunks[i].AllocSize + 7) & ~7); }
        return addr;
    }

    /// <summary>Relocates every hunk into one flat big-endian memory image starting at <paramref name="baseAddress"/>.</summary>
    public byte[] Flatten(uint baseAddress)
    {
        var addr = Layout(baseAddress);
        var last = Hunks[^1];
        var image = new byte[addr[^1] - baseAddress + (uint)((last.AllocSize + 7) & ~7)];
        foreach (var h in Hunks) h.Content.CopyTo(image, (int)(addr[h.Index] - baseAddress));
        foreach (var h in Hunks)
        {
            foreach (var (offset, target) in h.Relocs32)
            {
                int o = (int)(addr[h.Index] - baseAddress) + offset;
                uint v = BigEndian.U32(image, o) + addr[target];
                image[o] = (byte)(v >> 24); image[o + 1] = (byte)(v >> 16); image[o + 2] = (byte)(v >> 8); image[o + 3] = (byte)v;
            }
        }
        return image;
    }
}
