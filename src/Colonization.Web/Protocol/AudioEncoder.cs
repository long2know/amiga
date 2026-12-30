using System.Buffers.Binary;

namespace Colonization.Web.Protocol;

/// <summary>
/// Builds AUDIO messages from interleaved 16-bit PCM chunks of the mixer. Layout (little-endian):
/// u8 0x02 · u8 codec (0 PCM16, 1 IMA ADPCM, 2 silence) · u8 channels · u8 0 · u32 sample rate · u32 seq ·
/// u16 frames · payload. All-zero chunks are sent as "silence" without payload.
/// </summary>
public sealed class AudioEncoder
{
    public const int HeaderSize = 16;

    private readonly ImaAdpcm _adpcm;
    private uint _seq;

    public AudioEncoder(AudioCodec codec, int sampleRate, int channels = 2)
    {
        if (codec == AudioCodec.Silence) throw new ArgumentException("Silence is not a stream codec.", nameof(codec));
        Codec = codec;
        SampleRate = sampleRate;
        Channels = channels;
        _adpcm = new ImaAdpcm(channels);
    }

    public AudioCodec Codec { get; }
    public int SampleRate { get; }
    public int Channels { get; }

    public byte[] Encode(ReadOnlySpan<short> interleaved)
    {
        int frames = interleaved.Length / Channels;
        bool silent = !interleaved.ContainsAnyExcept((short)0);
        var codec = silent ? AudioCodec.Silence : Codec;
        // Keep the ADPCM predictor in step even across silence so the next packet starts cleanly.
        int payload = codec switch
        {
            AudioCodec.Pcm16 => frames * Channels * 2,
            AudioCodec.ImaAdpcm => _adpcm.EncodedSize(frames),
            _ => 0,
        };
        var msg = new byte[HeaderSize + payload];
        msg[0] = WireProtocol.Audio;
        msg[1] = (byte)codec;
        msg[2] = (byte)Channels;
        BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(4), (uint)SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(8), _seq++);
        BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(12), (ushort)frames);
        var body = msg.AsSpan(HeaderSize);
        switch (codec)
        {
            case AudioCodec.Pcm16:
                for (int i = 0; i < frames * Channels; i++) BinaryPrimitives.WriteInt16LittleEndian(body[(i * 2)..], interleaved[i]);
                break;
            case AudioCodec.ImaAdpcm:
                _adpcm.Encode(interleaved[..(frames * Channels)], body);
                break;
            default:
                if (Codec == AudioCodec.ImaAdpcm) _adpcm.Encode(interleaved[..(frames * Channels)], new byte[_adpcm.EncodedSize(frames)]);
                break;
        }
        return msg;
    }
}
