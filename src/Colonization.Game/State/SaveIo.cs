using System.Text;

namespace Colonization.Game.State;

/// <summary>
/// Sequential reader over a save-file image. The original code byte-swaps
/// only the fields it lists (FUN_000138f6 = swap words, FUN_00013930 = swap longs);
/// every other multi-byte quantity stays in 68000 (big-endian) memory order.
/// <see cref="LittleEndian"/> selects how the listed "swapped" fields are decoded.
/// </summary>
internal sealed class SaveReader
{
    private readonly byte[] _data;

    public SaveReader(byte[] data, bool littleEndian = true)
    {
        _data = data;
        LittleEndian = littleEndian;
    }

    public bool LittleEndian { get; set; }

    public int Position { get; private set; }

    public int Remaining => _data.Length - Position;

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || Position + count > _data.Length)
            throw new InvalidDataException($"Save file truncated at offset 0x{Position:X} (need {count} bytes).");
        var span = new ReadOnlySpan<byte>(_data, Position, count);
        Position += count;
        return span;
    }

    public byte U8() => Take(1)[0];

    public sbyte S8() => unchecked((sbyte)Take(1)[0]);

    /// <summary>A word that the original swaps (listed in the save's swap table).</summary>
    public ushort Word()
    {
        var s = Take(2);
        return LittleEndian ? (ushort)(s[0] | (s[1] << 8)) : (ushort)((s[0] << 8) | s[1]);
    }

    public short SWord() => unchecked((short)Word());

    /// <summary>A long that the original swaps.</summary>
    public uint Long()
    {
        var s = Take(4);
        return LittleEndian
            ? (uint)(s[0] | (s[1] << 8) | (s[2] << 16) | (s[3] << 24))
            : (uint)((s[0] << 24) | (s[1] << 16) | (s[2] << 8) | s[3]);
    }

    public int SLong() => unchecked((int)Long());

    public byte[] Bytes(int count) => Take(count).ToArray();

    public void Bytes(byte[] target) => Take(target.Length).CopyTo(target);

    public ushort[] Words(int count)
    {
        var result = new ushort[count];
        for (var i = 0; i < count; i++) result[i] = Word();
        return result;
    }

    public short[] SWords(int count)
    {
        var result = new short[count];
        for (var i = 0; i < count; i++) result[i] = SWord();
        return result;
    }

    public int[] SLongs(int count)
    {
        var result = new int[count];
        for (var i = 0; i < count; i++) result[i] = SLong();
        return result;
    }
}

/// <summary>Sequential writer mirroring <see cref="SaveReader"/>.</summary>
internal sealed class SaveWriter
{
    private readonly MemoryStream _stream = new();

    public SaveWriter(bool littleEndian = true) => LittleEndian = littleEndian;

    public bool LittleEndian { get; }

    public int Position => (int)_stream.Position;

    public void U8(byte value) => _stream.WriteByte(value);

    public void S8(sbyte value) => _stream.WriteByte(unchecked((byte)value));

    public void Word(ushort value)
    {
        if (LittleEndian)
        {
            _stream.WriteByte((byte)value);
            _stream.WriteByte((byte)(value >> 8));
        }
        else
        {
            _stream.WriteByte((byte)(value >> 8));
            _stream.WriteByte((byte)value);
        }
    }

    public void SWord(short value) => Word(unchecked((ushort)value));

    public void Long(uint value)
    {
        if (LittleEndian)
        {
            for (var i = 0; i < 4; i++) _stream.WriteByte((byte)(value >> (8 * i)));
        }
        else
        {
            for (var i = 3; i >= 0; i--) _stream.WriteByte((byte)(value >> (8 * i)));
        }
    }

    public void SLong(int value) => Long(unchecked((uint)value));

    public void Bytes(byte[] data, int expectedLength, string what)
    {
        if (data.Length != expectedLength)
            throw new InvalidOperationException($"{what} must be {expectedLength} bytes (got {data.Length}).");
        _stream.Write(data);
    }

    public void Words(ushort[] values, int expectedLength, string what)
    {
        Check(values.Length, expectedLength, what);
        foreach (var v in values) Word(v);
    }

    public void SWords(short[] values, int expectedLength, string what)
    {
        Check(values.Length, expectedLength, what);
        foreach (var v in values) SWord(v);
    }

    public void SLongs(int[] values, int expectedLength, string what)
    {
        Check(values.Length, expectedLength, what);
        foreach (var v in values) SLong(v);
    }

    private static void Check(int actual, int expected, string what)
    {
        if (actual != expected)
            throw new InvalidOperationException($"{what} must have {expected} elements (got {actual}).");
    }

    public byte[] ToArray() => _stream.ToArray();
}

/// <summary>Fixed-size NUL-terminated string fields as stored in the save.</summary>
public static class SaveText
{
    /// <summary>Decodes a fixed buffer up to its first NUL (Latin-1, as the Amiga font tables index raw bytes).</summary>
    public static string Decode(ReadOnlySpan<byte> buffer)
    {
        var end = buffer.IndexOf((byte)0);
        if (end < 0) end = buffer.Length;
        return Encoding.Latin1.GetString(buffer[..end]);
    }

    /// <summary>
    /// Stores <paramref name="text"/> into <paramref name="buffer"/> NUL-terminated, preserving any bytes
    /// after the terminator (the original never clears them, so round-trips must keep them).
    /// </summary>
    public static void Encode(string text, byte[] buffer)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        if (bytes.Length >= buffer.Length)
            throw new ArgumentException($"Text '{text}' does not fit in {buffer.Length - 1} characters.", nameof(text));
        bytes.CopyTo(buffer, 0);
        buffer[bytes.Length] = 0;
    }
}
