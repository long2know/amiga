using Colonization.Formats.IO;

namespace Colonization.Formats.Compression;

/// <summary>
/// Rob Northen Computing ProPack method 1 ("RNC\x01") decompressor. Almost every Colonization
/// data file is packed this way. Header (big-endian): magic[4], unpacked size, packed size,
/// unpacked CRC-16, packed CRC-16, leeway, chunk count. The bit stream is LSB-first over
/// little-endian 16-bit words; literal runs are copied byte-aligned from the input.
/// </summary>
public static class RncDecompressor
{
    public const int HeaderSize = 18;

    public static bool IsRnc(ReadOnlySpan<byte> data) =>
        data.Length >= HeaderSize && data[0] == 'R' && data[1] == 'N' && data[2] == 'C';

    /// <summary>Returns the data unpacked if it carries an RNC header, otherwise the input unchanged.</summary>
    public static byte[] UnpackIfPacked(byte[] data) => IsRnc(data) ? Unpack(data) : data;

    public static byte[] Unpack(ReadOnlySpan<byte> data)
    {
        if (!IsRnc(data)) throw new InvalidDataException("Not an RNC ProPack stream.");
        if (data[3] != 1) throw new NotSupportedException($"RNC method {data[3]} is not supported.");
        int unpackedSize = (int)BigEndian.U32(data, 4);
        int packedSize = (int)BigEndian.U32(data, 8);
        ushort unpackedCrc = BigEndian.U16(data, 12);
        ushort packedCrc = BigEndian.U16(data, 14);
        if (HeaderSize + packedSize > data.Length) throw new InvalidDataException("RNC stream is truncated.");
        if (Crc16.Compute(data.Slice(HeaderSize, packedSize)) != packedCrc)
            throw new InvalidDataException("RNC packed CRC mismatch.");

        var output = new byte[unpackedSize];
        var r = new BitReader(data[..(HeaderSize + packedSize)].ToArray(), HeaderSize);
        int o = 0;
        r.Advance(2); // lock + key flags
        var raw = new HuffTable();
        var dist = new HuffTable();
        var len = new HuffTable();
        while (o < unpackedSize)
        {
            raw.Read(r);
            dist.Read(r);
            len.Read(r);
            int subChunks = (int)r.Read(16);
            while (true)
            {
                int literal = raw.Decode(r);
                if (literal > 0)
                {
                    r.CopyLiteral(output.AsSpan(o, literal));
                    o += literal;
                }
                if (--subChunks <= 0) break;
                int offset = dist.Decode(r) + 1;
                int count = len.Decode(r) + 2;
                for (int i = 0; i < count; i++, o++) output[o] = output[o - offset];
            }
        }
        if (Crc16.Compute(output) != unpackedCrc) throw new InvalidDataException("RNC unpacked CRC mismatch.");
        return output;
    }

    private sealed class BitReader(byte[] src, int start)
    {
        private int _p = start;
        private uint _buf = Word(src, start);
        private int _count = 16;

        private static uint Word(byte[] s, int i) =>
            (uint)((i < s.Length ? s[i] : 0) | ((i + 1 < s.Length ? s[i + 1] : 0) << 8));

        public uint Peek(int n) => _buf & ((1u << n) - 1);

        public void Advance(int n)
        {
            _buf >>= n;
            _count -= n;
            if (_count < 16)
            {
                _p += 2;
                _buf |= Word(src, _p) << _count;
                _count += 16;
            }
        }

        public uint Read(int n)
        {
            uint v = Peek(n);
            Advance(n);
            return v;
        }

        /// <summary>Copies raw bytes starting at the (still unconsumed) word at the stream pointer.</summary>
        public void CopyLiteral(Span<byte> dst)
        {
            src.AsSpan(_p, dst.Length).CopyTo(dst);
            _p += dst.Length;
            _count -= 16;
            _buf &= (1u << _count) - 1;
            _buf |= Word(src, _p) << _count;
            _count += 16;
        }
    }

    private sealed class HuffTable
    {
        private readonly List<(uint Code, int Length, int Value)> _entries = [];

        public void Read(BitReader r)
        {
            _entries.Clear();
            int num = (int)r.Read(5);
            if (num == 0) return;
            var lengths = new int[num];
            int max = 1;
            for (int i = 0; i < num; i++) max = Math.Max(max, lengths[i] = (int)r.Read(4));
            uint code = 0;
            for (int l = 1; l <= max; l++)
            {
                for (int v = 0; v < num; v++)
                {
                    if (lengths[v] != l) continue;
                    _entries.Add((Mirror(code, l), l, v));
                    code++;
                }
                code <<= 1;
            }
        }

        public int Decode(BitReader r)
        {
            foreach (var (code, length, value) in _entries)
            {
                if (r.Peek(length) != code) continue;
                r.Advance(length);
                if (value < 2) return value;
                return (int)((1u << (value - 1)) | r.Read(value - 1));
            }
            throw new InvalidDataException("RNC Huffman decode error.");
        }

        private static uint Mirror(uint x, int n)
        {
            uint m = 0;
            for (int i = 0; i < n; i++) m = (m << 1) | ((x >> i) & 1);
            return m;
        }
    }
}
