namespace Colonization.Web.Protocol;

/// <summary>
/// IMA ADPCM (4 bits/sample) used to stream the mixer output: 4:1 smaller than 16-bit PCM and trivial to
/// decode in JavaScript. Each packet starts with the encoder state per channel so packets decode
/// independently (a dropped packet only loses its own audio).
/// </summary>
public sealed class ImaAdpcm
{
    internal static readonly int[] StepTable =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97,
        107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
        876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428,
        4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350,
        22385, 24623, 27086, 29794, 32767,
    ];

    internal static readonly int[] IndexTable = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8];

    private readonly int[] _predictor;
    private readonly int[] _index;

    public ImaAdpcm(int channels)
    {
        if (channels is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(channels));
        Channels = channels;
        _predictor = new int[channels];
        _index = new int[channels];
    }

    public int Channels { get; }

    /// <summary>Encoded size: 4 header bytes per channel + one nibble per sample.</summary>
    public int EncodedSize(int frames) => 4 * Channels + (frames * Channels + 1) / 2;

    /// <summary>
    /// Encodes interleaved samples. Layout: per channel {i16 predictor, u8 step index, u8 0}, then nibbles in
    /// sample order (interleaved), low nibble first — for stereo one byte per frame (low = left, high = right).
    /// </summary>
    public int Encode(ReadOnlySpan<short> interleaved, Span<byte> output)
    {
        int frames = interleaved.Length / Channels;
        int o = 0;
        for (int c = 0; c < Channels; c++)
        {
            BitConverter.TryWriteBytes(output.Slice(o, 2), (short)_predictor[c]);
            output[o + 2] = (byte)_index[c];
            output[o + 3] = 0;
            o += 4;
        }
        int total = frames * Channels;
        for (int i = 0; i < total; i++)
        {
            int nibble = EncodeSample(i % Channels, interleaved[i]);
            if ((i & 1) == 0) output[o] = (byte)nibble;
            else output[o++] |= (byte)(nibble << 4);
        }
        if ((total & 1) != 0) o++;
        return o;
    }

    private int EncodeSample(int c, int sample)
    {
        int step = StepTable[_index[c]];
        int diff = sample - _predictor[c];
        int nibble = 0;
        if (diff < 0)
        {
            nibble = 8;
            diff = -diff;
        }
        int delta = step >> 3;
        if (diff >= step) { nibble |= 4; diff -= step; delta += step; }
        step >>= 1;
        if (diff >= step) { nibble |= 2; diff -= step; delta += step; }
        step >>= 1;
        if (diff >= step) { nibble |= 1; delta += step; }
        _predictor[c] = Math.Clamp(_predictor[c] + ((nibble & 8) != 0 ? -delta : delta), short.MinValue, short.MaxValue);
        _index[c] = Math.Clamp(_index[c] + IndexTable[nibble], 0, StepTable.Length - 1);
        return nibble;
    }

    /// <summary>Reference decoder (the browser client has the same in JavaScript).</summary>
    public static short[] Decode(ReadOnlySpan<byte> data, int channels, int frames)
    {
        var pred = new int[channels];
        var index = new int[channels];
        int o = 0;
        for (int c = 0; c < channels; c++)
        {
            pred[c] = BitConverter.ToInt16(data.Slice(o, 2));
            index[c] = Math.Clamp((int)data[o + 2], 0, StepTable.Length - 1);
            o += 4;
        }
        var result = new short[frames * channels];
        for (int i = 0; i < result.Length; i++)
        {
            int b = data[o + (i >> 1)];
            int nibble = (i & 1) == 0 ? b & 15 : b >> 4;
            int c = i % channels;
            int step = StepTable[index[c]];
            int delta = step >> 3;
            if ((nibble & 4) != 0) delta += step;
            if ((nibble & 2) != 0) delta += step >> 1;
            if ((nibble & 1) != 0) delta += step >> 2;
            pred[c] = Math.Clamp(pred[c] + ((nibble & 8) != 0 ? -delta : delta), short.MinValue, short.MaxValue);
            index[c] = Math.Clamp(index[c] + IndexTable[nibble], 0, StepTable.Length - 1);
            result[i] = (short)pred[c];
        }
        return result;
    }
}
