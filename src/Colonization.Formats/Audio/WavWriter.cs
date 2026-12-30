namespace Colonization.Formats.Audio;

public static class WavWriter
{
    /// <summary>Writes 8-bit mono PCM; input is Amiga signed 8-bit, converted to WAV's unsigned bytes.</summary>
    public static void WriteSigned8Mono(string path, ReadOnlySpan<byte> signedPcm, int sampleRate)
    {
        var data = new byte[signedPcm.Length];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(signedPcm[i] ^ 0x80);
        Write(path, data, sampleRate, channels: 1, bits: 8);
    }

    public static void WriteStereo16(string path, ReadOnlySpan<short> interleaved, int sampleRate)
    {
        var data = new byte[interleaved.Length * 2];
        for (int i = 0; i < interleaved.Length; i++)
        {
            data[i * 2] = (byte)interleaved[i];
            data[i * 2 + 1] = (byte)(interleaved[i] >> 8);
        }
        Write(path, data, sampleRate, channels: 2, bits: 16);
    }

    private static void Write(string path, byte[] data, int rate, int channels, int bits)
    {
        using var w = new BinaryWriter(File.Create(path));
        int block = channels * bits / 8;
        w.Write("RIFF"u8); w.Write(36 + data.Length); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels);
        w.Write(rate); w.Write(rate * block); w.Write((short)block); w.Write((short)bits);
        w.Write("data"u8); w.Write(data.Length); w.Write(data);
    }
}
