namespace Colonization.Web.Protocol;

/// <summary>Simple byte RLE used for frames when the browser lacks DecompressionStream (see <see cref="FrameEncoding.Rle"/>).</summary>
public static class Rle
{
    public static void Encode(ReadOnlySpan<byte> src, Stream dst)
    {
        int i = 0;
        while (i < src.Length)
        {
            int run = RunLength(src, i);
            if (run >= 3)
            {
                dst.WriteByte((byte)(0x80 + run - 3));
                dst.WriteByte(src[i]);
                i += run;
                continue;
            }
            int start = i;
            while (i < src.Length && i - start < 128 && RunLength(src, i) < 3) i++;
            dst.WriteByte((byte)(i - start - 1));
            dst.Write(src[start..i]);
        }
    }

    private static int RunLength(ReadOnlySpan<byte> s, int i)
    {
        int n = 1;
        while (i + n < s.Length && n < 130 && s[i + n] == s[i]) n++;
        return n;
    }

    public static byte[] Decode(ReadOnlySpan<byte> src, int expectedLength)
    {
        var dst = new byte[expectedLength];
        int o = 0, i = 0;
        while (i < src.Length)
        {
            int c = src[i++];
            if (c < 0x80)
            {
                src.Slice(i, c + 1).CopyTo(dst.AsSpan(o));
                i += c + 1;
                o += c + 1;
            }
            else
            {
                dst.AsSpan(o, c - 0x80 + 3).Fill(src[i++]);
                o += c - 0x80 + 3;
            }
        }
        if (o != expectedLength) throw new InvalidDataException($"RLE decoded {o} bytes, expected {expectedLength}.");
        return dst;
    }
}
