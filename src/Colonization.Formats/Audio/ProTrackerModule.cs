using System.Text;
using Colonization.Formats.IO;

namespace Colonization.Formats.Audio;

public sealed record ModSample(string Name, sbyte[] Data, int FineTune, int Volume, int LoopStart, int LoopLength);

public readonly record struct ModNote(int Sample, int Period, int Effect, int Param);

/// <summary>4-channel ProTracker "M.K." module.</summary>
public sealed class ProTrackerModule
{
    public string Title { get; init; } = "";
    public ModSample[] Samples { get; init; } = [];
    public byte[] Orders { get; init; } = [];
    public ModNote[][] Patterns { get; init; } = []; // [pattern][row*4+channel]

    public static ProTrackerModule Parse(ReadOnlySpan<byte> d)
    {
        if (!d.Slice(1080, 4).SequenceEqual("M.K."u8)) throw new InvalidDataException("Only M.K. modules are supported.");
        var samples = new ModSample[31];
        int len = d[950];
        var orders = d.Slice(952, len).ToArray();
        int patterns = d.Slice(952, 128).ToArray().Max() + 1;
        var pats = new ModNote[patterns][];
        int p = 1084;
        for (int i = 0; i < patterns; i++)
        {
            pats[i] = new ModNote[256];
            for (int n = 0; n < 256; n++, p += 4)
                pats[i][n] = new ModNote((d[p] & 0xF0) | (d[p + 2] >> 4), ((d[p] & 0x0F) << 8) | d[p + 1], d[p + 2] & 0x0F, d[p + 3]);
        }
        for (int i = 0; i < 31; i++)
        {
            int h = 20 + i * 30;
            int length = BigEndian.U16(d, h + 22) * 2;
            int n = Math.Clamp(d.Length - p, 0, length);
            var data = new sbyte[length];
            for (int k = 0; k < n; k++) data[k] = (sbyte)d[p + k];
            p += length;
            int fine = d[h + 24] & 0x0F;
            samples[i] = new ModSample(
                Encoding.Latin1.GetString(d.Slice(h, 22)).TrimEnd('\0'),
                data,
                fine > 7 ? fine - 16 : fine,
                Math.Min((int)d[h + 25], 64),
                BigEndian.U16(d, h + 26) * 2,
                BigEndian.U16(d, h + 28) * 2);
        }
        return new ProTrackerModule
        {
            Title = Encoding.Latin1.GetString(d[..20]).TrimEnd('\0'),
            Samples = samples,
            Orders = orders,
            Patterns = pats,
        };
    }
}
