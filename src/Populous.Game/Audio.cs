using System.Buffers.Binary;

namespace Populous.Game;

public static class Audio
{
    private const int Rate = 22050;
    private const int PalClock = 3546895;
    private const int FramesPerRow = Rate * 10 / 50; // DAD $6c8a2: ten vertical blanks

    public static Dictionary<string, byte[]> Decode(Func<string, byte[]> read)
    {
        var game = new Bank(read("gmusic1"));
        var speech = new Bank(read("gwords"));
        var waves = new Dictionary<string, byte[]> { ["music"] = game.Music() };
        for (int id = 66; id <= 80; id++)
            waves[$"fx{id}"] = game.Notes[id].Wave();
        for (int id = 0; id < 10; id++)
            waves[$"word{id}"] = speech.Notes[id].Wave();
        DecodeIntro(read("popsam"), waves);
        return waves;
    }

    // The separate "populous" intro loader at file offset $2fd6 uses
    // length/rate/PCM records and a different constant for period conversion.
    private static void DecodeIntro(byte[] data, Dictionary<string, byte[]> waves)
    {
        int at = 0;
        for (int id = 0; id < 8; id++)
        {
            if (data.Length - at < 6) throw new InvalidDataException("Missing Populous intro sample.");
            int length = Long(data, at), rate = Word(data, at + 4);
            at += 6;
            if (length <= 0 || length > data.Length - at || rate is < 1000 or > 28000)
                throw new InvalidDataException("Invalid Populous intro sample.");
            waves[$"intro{id}"] = new Note(data.AsMemory(at, length), 3579545 / rate, 64, 0, 0).Wave();
            at += length;
        }
        if (at != data.Length) throw new InvalidDataException("Unexpected Populous intro data.");
    }

    private static int Word(byte[] bytes, int at) => BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(at));
    private static int Long(byte[] bytes, int at) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at));

    // DAD $6d9f2. Sample records contain obsolete editor pointers: the loader
    // instead walks the packed PCM block using each sample's byte length.
    private sealed class Bank
    {
        private readonly byte[] data;
        private readonly int patterns;
        public readonly Note[] Notes = new Note[104];

        public Bank(byte[] data)
        {
            this.data = data;
            if (data.Length < 134 || Word(data, 128) > 128)
                throw new InvalidDataException("Invalid Populous audio header.");
            patterns = 134 + Word(data, 128) * 4;
            int notes = patterns + 16384 + 2;
            int samples = notes + Notes.Length * 8 + 2;
            if (data.Length < samples || Long(data, patterns - 4) != 16384 || Word(data, notes - 2) != Notes.Length)
                throw new InvalidDataException("Invalid Populous pattern or note table.");

            int count = Word(data, samples - 2);
            int pcm = samples + 8 * count + 4;
            if (count is < 1 or > 40 || data.Length < pcm + 2 || Long(data, pcm - 4) != data.Length - pcm - 2)
                throw new InvalidDataException("Invalid Populous sample bank.");
            var offsets = new int[count];
            for (int i = 0; i < count; i++)
            {
                offsets[i] = pcm;
                pcm += Word(data, samples + 8 * i);
            }
            if (pcm != data.Length - 2)
                throw new InvalidDataException("Invalid Populous sample lengths.");

            for (int i = 0; i < Notes.Length; i++)
            {
                int at = notes + 8 * i;
                int period = Word(data, at), length = Word(data, at + 2);
                int volume = data[at + 4], index = data[at + 5], repeats = Word(data, at + 6);
                if (length == 0) continue;
                if (index >= count || period is < 124 or > 4096 || volume > 64 || repeats > 16 ||
                    length > Word(data, samples + 8 * index))
                    throw new InvalidDataException("Invalid Populous note.");
                int loop = Word(data, samples + 8 * index + 2);
                if (loop > length || (loop == length && repeats != 0))
                    throw new InvalidDataException("Invalid Populous sample loop.");
                Notes[i] = new(data.AsMemory(offsets[index], length), period, volume, loop, repeats);
            }
        }

        public byte[] Music()
        {
            // $6d6ca: each pattern has four separate 64-row tracks, not interleaved rows.
            var rows = new List<int>();
            for (int order = 130; order < patterns - 4; order += 4)
            {
                int pattern = Word(data, order), copies = Word(data, order + 2);
                if (pattern >= 16 || copies == 0)
                    throw new InvalidDataException("Invalid Populous pattern order.");
                int length = Word(data, pattern * 2);
                if (length is < 1 or > 64 || rows.Count + length * copies > 1024)
                    throw new InvalidDataException("Invalid Populous music duration.");
                for (int copy = 0; copy < copies; copy++)
                    for (int row = 0; row < length; row++)
                        rows.Add(patterns + pattern * 256 + row);
            }
            if (rows.Count == 0) throw new InvalidDataException("Missing Populous music sequence.");

            var wave = Header(rows.Count * FramesPerRow, 2);
            var channels = new Voice[4];
            int pos = 44;
            foreach (int row in rows)
            {
                for (int channel = 0; channel < 4; channel++)
                {
                    int id = data[row + channel * 64] - 'A';
                    if ((uint)id < Notes.Length) channels[channel].Trigger(Notes[id]);
                }
                for (int frame = 0; frame < FramesPerRow; frame++)
                {
                    int left = channels[0].Next() + channels[3].Next();
                    int right = channels[1].Next() + channels[2].Next();
                    BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(pos), (short)(left / 2));
                    BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(pos + 2), (short)(right / 2));
                    pos += 4;
                }
            }
            return wave;
        }
    }

    private readonly record struct Note(ReadOnlyMemory<byte> Sample, int Period, int Volume, int Loop, int Repeats)
    {
        public int Length => Sample.Length + (Sample.Length - Loop) * Repeats;

        public byte[] Wave()
        {
            int frames = (int)(((long)Length * Period * Rate + PalClock - 1) / PalClock);
            if (frames is <= 0 or > Rate * 10) throw new InvalidDataException("Invalid Populous effect length.");
            var wave = Header(frames, 1);
            var voice = new Voice();
            voice.Trigger(this);
            for (int frame = 0; frame < frames; frame++)
                BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(44 + frame * 2), (short)voice.Next());
            return wave;
        }
    }

    private struct Voice
    {
        private Note note;
        private int index, phase;

        // $6d570: a quieter command cannot interrupt a busy channel.
        public void Trigger(Note next)
        {
            if (next.Length == 0 || (index < note.Length && next.Volume < note.Volume)) return;
            note = next;
            index = phase = 0;
        }

        public int Next()
        {
            if (index >= note.Length) return 0;
            int offset = index;
            if (offset >= note.Sample.Length)
                offset = note.Loop + (offset - note.Sample.Length) % (note.Sample.Length - note.Loop);
            phase += PalClock;
            while (phase >= note.Period * Rate)
            {
                phase -= note.Period * Rate;
                index++;
            }
            return unchecked((sbyte)note.Sample.Span[offset]) * note.Volume * 4;
        }
    }

    private static byte[] Header(int frames, short channels)
    {
        int size = frames * channels * 2;
        var wave = new byte[44 + size];
        using var writer = new BinaryWriter(new MemoryStream(wave));
        writer.Write("RIFF"u8);
        writer.Write(size + 36);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(Rate);
        writer.Write(Rate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(size);
        return wave;
    }
}
