using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Populous.Game;

public sealed class GameData
{
    private readonly Dictionary<string, byte[]> files = new();
    public byte[] Read(string name) => files[name];
    public byte[] Levels => Read("level.dat");
    public string[] Worlds { get; }

    private static readonly Dictionary<string, int> Sizes = new()
    {
        ["level.dat"] = 990, ["font.dat"] = 4400, ["sprites0.dat"] = 23520, ["spr_320.dat"] = 8320,
        ["land0"] = 33714, ["land1"] = 33714, ["land2"] = 33714, ["land3"] = 33714,
        ["popsam"] = 114718, ["gmusic1"] = 90534, ["gwords"] = 79076,
        ["load.pic"] = 40064, ["lord.pic"] = 32032, ["demo.pic"] = 32000, ["qaz.pic"] = 32000,
        ["mouths.pic"] = 5040
    };

    private GameData(Func<string, byte[]> read)
    {
        foreach (var (name, size) in Sizes)
        {
            var bytes = read(name);
            if (bytes.Length != size) throw new InvalidDataException($"Invalid Populous resource: {name}");
            files.Add(name, bytes);
        }
        var words = read("syllables.txt");
        string[] syllables = Encoding.ASCII.GetString(words).Split('\n');
        if (syllables.Length != 96 || syllables.Any(s => s.Length is < 1 or > 8 || !s.All(char.IsAsciiLetterUpper)))
            throw new InvalidDataException("Invalid conquest syllables.");
        files.Add("syllables.txt", words);
        Worlds = new string[495];
        Worlds[0] = "GENESIS";
        for (int n = 1; n < Worlds.Length; n++)
        {
            int seed = (n * 5 * 0x24a1 + 0x24df) & 32767;
            Worlds[n] = syllables[seed & 31] + syllables[32 + ((seed >> 5) & 31)] + syllables[64 + (seed >> 10)];
        }
    }

    public static GameData FromDirectory(string path) => new(name => File.ReadAllBytes(Path.Combine(path, name)));

    public static GameData FromZip(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return new(name =>
        {
            var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"Missing {name}");
            if (entry.Length > 131072) throw new InvalidDataException($"Unexpected length for {name}");
            using var input = entry.Open();
            var bytes = new byte[entry.Length];
            input.ReadExactly(bytes);
            return bytes;
        });
    }

    public void WritePack(string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, data) in files)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(data);
        }
    }

    public void WriteDirectory(string path)
    {
        Directory.CreateDirectory(path);
        foreach (var (name, data) in files)
            File.WriteAllBytes(Path.Combine(path, name), data);
    }

    public static GameData FromAdf(byte[] disk)
    {
        static void Check(bool valid)
        {
            if (!valid) throw new InvalidDataException("Expected the Populous 880 KiB OFS disk.");
        }
        int Word(int pos) => BinaryPrimitives.ReadInt32BigEndian(disk.AsSpan(pos));
        int Block(int index)
        {
            Check(index is >= 2 and < 1760);
            int pos = index * 512, sum = 0;
            for (int i = 0; i < 512; i += 4) sum = unchecked(sum + Word(pos + i));
            Check(sum == 0);
            return pos;
        }
        string Name(int pos) => Encoding.ASCII.GetString(disk, pos + 433, disk[pos + 432]).ToLowerInvariant();
        Check(disk.Length == 901120 && Word(0) == 0x444f5300 && Name(Block(880)) == "populous");
        Dictionary<string, int> headers = new();
        for (int i = 2; i < 1760; i++)
        {
            int pos = i * 512;
            if (Word(pos) == 2 && Word(pos + 4) == i && Word(pos + 508) == -3 && Word(pos + 500) == 880)
                headers.Add(Name(Block(i)), pos);
        }
        byte[] Extract(string name)
        {
            Check(headers.TryGetValue(name, out int header));
            int size = Word(header + 324), next = Word(header + 16);
            Check(size is > 0 and <= 131072);
            var bytes = new byte[size];
            for (int pos = 0, sequence = 1; pos < size; sequence++)
            {
                int block = Block(next), count = Word(block + 12);
                Check(Word(block) == 8 && Word(block + 4) == header / 512 && Word(block + 8) == sequence &&
                      count is > 0 and <= 488 && count <= size - pos);
                disk.AsSpan(block + 24, count).CopyTo(bytes.AsSpan(pos));
                pos += count;
                next = Word(block + 16);
            }
            Check(next == 0);
            return bytes;
        }

        // Only the string table is needed at runtime, not the DAD executable or its boot chain.
        byte[] program = Extract("dad");
        const int origin = 0x5e7c8 - 4;
        Check(program.Length == 131072 && BinaryPrimitives.ReadInt32BigEndian(program.AsSpan(6)) == 0x70f38);
        List<string> words = [];
        foreach (int table in new[] { 0x740e2, 0x741e2, 0x74162 })
            for (int i = 0; i < 32; i++)
            {
                int start = BinaryPrimitives.ReadInt32BigEndian(program.AsSpan(table - origin + i * 4)) - origin;
                Check(start >= 0 && start <= program.Length - 8);
                words.Add(Encoding.ASCII.GetString(program, start, 8).Split('\0')[0]);
            }
        return new(name => name == "syllables.txt" ? Encoding.ASCII.GetBytes(string.Join('\n', words)) : Extract(name));
    }
}
