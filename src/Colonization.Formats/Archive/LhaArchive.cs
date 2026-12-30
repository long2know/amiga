using System.Buffers.Binary;
using System.Text;
using Colonization.Formats.IO;

namespace Colonization.Formats.Archive;

public sealed record LhaEntry(string Path, string Method, long PackedSize, long OriginalSize, ushort Crc, DateTime Timestamp, long DataOffset);

/// <summary>
/// Minimal LHA/LZH reader: header levels 0, 1 and 2; methods -lh0-, -lh5-, -lh6-, -lh7- and directories (-lhd-).
/// Amiga archives store names in ISO-8859-1.
/// </summary>
public sealed class LhaArchive
{
    private static readonly Encoding Latin1 = Encoding.Latin1;
    private readonly byte[] _data;

    public IReadOnlyList<LhaEntry> Entries { get; }

    public LhaArchive(byte[] data)
    {
        _data = data;
        Entries = ParseHeaders(data);
    }

    public static LhaArchive Open(string path) => new(File.ReadAllBytes(path));

    public byte[] Extract(LhaEntry e)
    {
        var packed = _data.AsSpan((int)e.DataOffset, (int)e.PackedSize);
        byte[] result = e.Method switch
        {
            "-lh0-" or "-lz4-" => packed.ToArray(),
            "-lh5-" => LhDecoder.Decode(packed, (int)e.OriginalSize, dictBits: 13),
            "-lh6-" => LhDecoder.Decode(packed, (int)e.OriginalSize, dictBits: 15),
            "-lh7-" => LhDecoder.Decode(packed, (int)e.OriginalSize, dictBits: 16),
            "-lhd-" => [],
            _ => throw new NotSupportedException($"LHA method {e.Method} is not supported ({e.Path})."),
        };
        if (e.Method != "-lhd-" && Crc16.Compute(result) != e.Crc)
            throw new InvalidDataException($"CRC mismatch extracting {e.Path}.");
        return result;
    }

    private static List<LhaEntry> ParseHeaders(byte[] d)
    {
        var list = new List<LhaEntry>();
        int p = 0;
        while (p + 21 < d.Length && d[p] != 0)
        {
            int level = d[p + 20];
            string method = Encoding.ASCII.GetString(d, p + 2, 5);
            long packed = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p + 7));
            long original = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p + 11));
            uint stamp = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p + 15));
            string name = "";
            string dir = "";
            ushort crc;
            long dataOffset;
            DateTime time;

            if (level is 0 or 1)
            {
                int headerSize = d[p];
                int nameLen = d[p + 21];
                name = Latin1.GetString(d, p + 22, nameLen);
                crc = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(p + 22 + nameLen));
                time = DosTime(stamp);
                int q = p + headerSize + 2;
                if (level == 1)
                {
                    // Extended headers follow the base header; their total size is included in "packed".
                    int next = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(q - 2));
                    while (next != 0)
                    {
                        ReadExtension(d, q, next, ref name, ref dir);
                        packed -= next;
                        int size = next;
                        next = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(q + size - 2));
                        q += size;
                    }
                }
                dataOffset = q;
            }
            else if (level == 2)
            {
                int total = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(p));
                crc = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(p + 21));
                time = DateTimeOffset.FromUnixTimeSeconds(stamp).UtcDateTime;
                int q = p + 26;
                int next = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(p + 24));
                while (next != 0)
                {
                    ReadExtension(d, q, next, ref name, ref dir);
                    int size = next;
                    next = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(q + size - 2));
                    q += size;
                }
                dataOffset = p + total;
            }
            else
            {
                throw new NotSupportedException($"LHA header level {level} is not supported.");
            }

            string path = (dir + name).Replace('\\', '/');
            list.Add(new LhaEntry(path, method, packed, original, crc, time, dataOffset));
            p = (int)(dataOffset + packed);
        }
        return list;
    }

    private static void ReadExtension(byte[] d, int q, int size, ref string name, ref string dir)
    {
        byte type = d[q];
        int len = size - 3;
        if (type == 0x01) name = Latin1.GetString(d, q + 1, len);
        else if (type == 0x02)
        {
            var parts = Latin1.GetString(d, q + 1, len).Split('\xFF', StringSplitOptions.RemoveEmptyEntries);
            dir = string.Concat(parts.Select(s => s + "/"));
        }
    }

    private static DateTime DosTime(uint v)
    {
        try
        {
            return new DateTime((int)(v >> 25) + 1980, (int)((v >> 21) & 15), (int)((v >> 16) & 31),
                (int)((v >> 11) & 31), (int)((v >> 5) & 63), (int)(v & 31) * 2);
        }
        catch (ArgumentOutOfRangeException)
        {
            return DateTime.MinValue;
        }
    }
}

/// <summary>Static-Huffman LZSS decoder used by -lh5-/-lh6-/-lh7- (after Okumura's ar002).</summary>
internal sealed class LhDecoder
{
    private const int NC = 510, NT = 19, TBIT = 5, CBIT = 9;
    private readonly byte[] _src;
    private int _pos;
    private uint _bitBuf;
    private int _bitCount;
    private readonly int _np, _pbit;
    private readonly byte[] _cLen = new byte[NC], _ptLen = new byte[32];
    private readonly ushort[] _cTable = new ushort[4096], _ptTable = new ushort[256];
    private readonly ushort[] _left = new ushort[2 * NC - 1], _right = new ushort[2 * NC - 1];
    private int _blockSize;

    private LhDecoder(byte[] src, int dictBits)
    {
        _src = src;
        _np = dictBits + 1;
        _pbit = dictBits >= 15 ? 5 : 4;
        FillBuf(16);
    }

    public static byte[] Decode(ReadOnlySpan<byte> packed, int size, int dictBits)
    {
        var dec = new LhDecoder(packed.ToArray(), dictBits);
        var output = new byte[size];
        int o = 0;
        while (o < size)
        {
            int c = dec.DecodeC();
            if (c < 256) { output[o++] = (byte)c; continue; }
            int len = c - 256 + 3;
            int dist = dec.DecodeP() + 1;
            for (int i = 0; i < len && o < size; i++, o++) output[o] = o - dist >= 0 ? output[o - dist] : (byte)0x20;
        }
        return output;
    }

    // _bitBuf holds the next 16 bits in its low 16 bits.
    private void FillBuf(int n)
    {
        while (n > 0)
        {
            if (_bitCount == 0)
            {
                _subBuf = _pos < _src.Length ? _src[_pos++] : 0;
                _bitCount = 8;
            }
            int take = Math.Min(n, _bitCount);
            _bitBuf = ((_bitBuf << take) | (uint)((_subBuf >> (8 - take)) & ((1 << take) - 1))) & 0xFFFF;
            _subBuf = (_subBuf << take) & 0xFF;
            _bitCount -= take;
            n -= take;
        }
    }

    private int _subBuf;

    private int GetBits(int n)
    {
        if (n == 0) return 0;
        int v = (int)(_bitBuf >> (16 - n));
        FillBuf(n);
        return v;
    }

    private void ReadPtLen(int nn, int nbit, int special)
    {
        int n = GetBits(nbit);
        if (n == 0)
        {
            int c = GetBits(nbit);
            Array.Clear(_ptLen, 0, nn);
            Array.Fill(_ptTable, (ushort)c);
            return;
        }
        int i = 0;
        while (i < n)
        {
            int c = (int)(_bitBuf >> 13);
            if (c == 7)
            {
                uint mask = 1u << 12;
                while ((mask & _bitBuf) != 0) { mask >>= 1; c++; }
            }
            FillBuf(c < 7 ? 3 : c - 3);
            _ptLen[i++] = (byte)c;
            if (i == special)
            {
                int z = GetBits(2);
                while (--z >= 0) _ptLen[i++] = 0;
            }
        }
        while (i < nn) _ptLen[i++] = 0;
        MakeTable(nn, _ptLen, 8, _ptTable);
    }

    private void ReadCLen()
    {
        int n = GetBits(CBIT);
        if (n == 0)
        {
            int c = GetBits(CBIT);
            Array.Clear(_cLen);
            Array.Fill(_cTable, (ushort)c);
            return;
        }
        int i = 0;
        while (i < n)
        {
            int c = _ptTable[_bitBuf >> 8];
            if (c >= NT)
            {
                uint mask = 1u << 7;
                do { c = (_bitBuf & mask) != 0 ? _right[c] : _left[c]; mask >>= 1; } while (c >= NT);
            }
            FillBuf(_ptLen[c]);
            if (c <= 2)
            {
                c = c == 0 ? 1 : c == 1 ? GetBits(4) + 3 : GetBits(CBIT) + 20;
                while (--c >= 0) _cLen[i++] = 0;
            }
            else _cLen[i++] = (byte)(c - 2);
        }
        while (i < NC) _cLen[i++] = 0;
        MakeTable(NC, _cLen, 12, _cTable);
    }

    private int DecodeC()
    {
        if (_blockSize == 0)
        {
            _blockSize = GetBits(16);
            ReadPtLen(NT, TBIT, 3);
            ReadCLen();
            ReadPtLen(_np, _pbit, -1);
        }
        _blockSize--;
        int j = _cTable[_bitBuf >> 4];
        if (j >= NC)
        {
            uint mask = 1u << 3;
            do { j = (_bitBuf & mask) != 0 ? _right[j] : _left[j]; mask >>= 1; } while (j >= NC);
        }
        FillBuf(_cLen[j]);
        return j;
    }

    private int DecodeP()
    {
        int j = _ptTable[_bitBuf >> 8];
        if (j >= _np)
        {
            uint mask = 1u << 7;
            do { j = (_bitBuf & mask) != 0 ? _right[j] : _left[j]; mask >>= 1; } while (j >= _np);
        }
        FillBuf(_ptLen[j]);
        if (j != 0) j = (1 << (j - 1)) + GetBits(j - 1);
        return j;
    }

    private void MakeTable(int nchar, byte[] bitLen, int tableBits, ushort[] table)
    {
        Span<int> count = stackalloc int[17], weight = stackalloc int[17], start = stackalloc int[18];
        for (int i = 0; i < nchar; i++) count[bitLen[i]]++;
        for (int i = 1; i <= 16; i++) start[i + 1] = start[i] + (count[i] << (16 - i));
        if (start[17] != 1 << 16) throw new InvalidDataException("Bad LHA Huffman table.");
        int jut = 16 - tableBits;
        int k;
        for (int i = 1; i <= tableBits; i++) { start[i] >>= jut; weight[i] = 1 << (tableBits - i); }
        for (int i = tableBits + 1; i <= 16; i++) weight[i] = 1 << (16 - i);
        k = start[tableBits + 1] >> jut;
        for (int i = k; i < 1 << tableBits; i++) table[i] = 0;
        int avail = nchar;
        uint mask = 1u << (15 - tableBits);
        for (int ch = 0; ch < nchar; ch++)
        {
            int len = bitLen[ch];
            if (len == 0) continue;
            int next = start[len] + weight[len];
            if (len <= tableBits)
            {
                for (int i = start[len]; i < next; i++) table[i] = (ushort)ch;
            }
            else
            {
                uint code = (uint)start[len];
                ref ushort p = ref table[code >> jut];
                for (int i = len - tableBits; i != 0; i--)
                {
                    if (p == 0)
                    {
                        _right[avail] = _left[avail] = 0;
                        p = (ushort)avail++;
                    }
                    p = ref (code & mask) != 0 ? ref _right[p] : ref _left[p];
                    code <<= 1;
                }
                p = (ushort)ch;
            }
            start[len] = next;
        }
    }
}
