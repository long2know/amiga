using System.Buffers.Binary;

namespace Colonization.Formats.IO;

/// <summary>Big-endian (Motorola 68000) read/write helpers.</summary>
public static class BigEndian
{
    public static ushort U16(ReadOnlySpan<byte> d, int o) => BinaryPrimitives.ReadUInt16BigEndian(d[o..]);
    public static short I16(ReadOnlySpan<byte> d, int o) => BinaryPrimitives.ReadInt16BigEndian(d[o..]);
    public static uint U32(ReadOnlySpan<byte> d, int o) => BinaryPrimitives.ReadUInt32BigEndian(d[o..]);
    public static int I32(ReadOnlySpan<byte> d, int o) => BinaryPrimitives.ReadInt32BigEndian(d[o..]);

    public static void Write16(Stream s, int v)
    {
        s.WriteByte((byte)(v >> 8));
        s.WriteByte((byte)v);
    }

    public static void Write32(Stream s, uint v)
    {
        Write16(s, (int)(v >> 16));
        Write16(s, (int)(v & 0xFFFF));
    }
}

/// <summary>CRC-16 (polynomial 0xA001, reflected) as used by both LHA and RNC ProPack.</summary>
public static class Crc16
{
    private static readonly ushort[] Table = BuildTable();

    private static ushort[] BuildTable()
    {
        var t = new ushort[256];
        for (int i = 0; i < 256; i++)
        {
            int c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? (c >> 1) ^ 0xA001 : c >> 1;
            t[i] = (ushort)c;
        }
        return t;
    }

    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        int c = 0;
        foreach (byte b in data) c = (c >> 8) ^ Table[(c ^ b) & 0xFF];
        return (ushort)c;
    }
}
