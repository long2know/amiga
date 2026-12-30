using System.Buffers.Binary;
using System.Text;

namespace Colonization.Game.Logic.NewGame;

/// <summary>One HallFame.dat record (0x2a bytes, big-endian words as the Amiga writes them).</summary>
public sealed record HallOfFameEntry
{
    public const int Size = 0x2a;
    public const int NameLength = 0x18;

    /// <summary>+0x00: leader name.</summary>
    public string Name { get; init; } = "";
    /// <summary>+0x18: nation, −1 = empty record.</summary>
    public short Nation { get; init; } = -1;
    /// <summary>+0x1a: the nation won its independence ("Free", "General, Continental Army").</summary>
    public short Free { get; init; }
    /// <summary>+0x1c: shown as "President, " + the @INDEPENDENT name.</summary>
    public short President { get; init; }
    /// <summary>+0x1e: year.</summary>
    public short Year { get; init; }
    /// <summary>+0x20: not read by FUN_0003edea.</summary>
    public short Word20 { get; init; }
    /// <summary>+0x22: difficulty (index into 0x805c8, @DIFFICULTY).</summary>
    public short Difficulty { get; init; }
    /// <summary>+0x24: score.</summary>
    public short Score { get; init; } = -1;
    /// <summary>+0x26: colonization rating in percent; the table is sorted on it.</summary>
    public short Rating { get; init; } = -1;
    /// <summary>+0x28: not read by FUN_0003edea.</summary>
    public short Word28 { get; init; }

    public bool IsEmpty => Nation < 0;

    /// <summary>The record FUN_0003edea writes into unread slots (0x3ee42..0x3ee86).</summary>
    public static HallOfFameEntry Empty { get; } = new();

    public static HallOfFameEntry Read(byte[] data, int offset)
    {
        var name0 = data.AsSpan(offset, NameLength);
        int end = name0.IndexOf((byte)0);
        string name = Encoding.Latin1.GetString(name0[..(end < 0 ? NameLength : end)]);
        short W(int o) => BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(offset + o));
        return new HallOfFameEntry
        {
            Name = name, Nation = W(0x18), Free = W(0x1a), President = W(0x1c), Year = W(0x1e), Word20 = W(0x20),
            Difficulty = W(0x22), Score = W(0x24), Rating = W(0x26), Word28 = W(0x28),
        };
    }

    public void Write(byte[] data, int offset)
    {
        data.AsSpan(offset, Size).Clear();
        var name = Encoding.Latin1.GetBytes(Name);
        name.AsSpan(0, Math.Min(name.Length, NameLength - 1)).CopyTo(data.AsSpan(offset));
        void W(int o, short v) => BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(offset + o), v);
        W(0x18, Nation); W(0x1a, Free); W(0x1c, President); W(0x1e, Year); W(0x20, Word20);
        W(0x22, Difficulty); W(0x24, Score); W(0x26, Rating); W(0x28, Word28);
    }
}

/// <summary>
/// hunk77 FUN_0003edea: the five-entry Hall of Fame kept in HallFame.dat ("COLONIZATIONSAVES:HallFame.dat",
/// or "HallFame.dat" without the assign), 0xd2 bytes. An optional new entry is inserted before the first
/// record with a lower or equal rating; the table is written back every time.
/// </summary>
public sealed class HallOfFame
{
    public const string FileName = "HallFame.dat";
    public const int Count = 5;
    public const int FileSize = Count * HallOfFameEntry.Size;

    /// <summary>Six records: the five kept ones and the 6th (always empty) that receives the one pushed out.</summary>
    public HallOfFameEntry[] Entries { get; } = Enumerable.Repeat(HallOfFameEntry.Empty, Count + 1).ToArray();

    /// <summary>Record index of the entry just inserted (local_4), or −1.</summary>
    public int Inserted { get; private set; } = -1;

    public static string HostPath(string saveDirectory) => Path.Combine(saveDirectory, FileName);

    /// <summary>0x3ee08..0x3ee8e: a short or missing file leaves every record empty.</summary>
    public static HallOfFame Parse(byte[]? data)
    {
        var h = new HallOfFame();
        if (data == null || data.Length < FileSize) return h;
        for (int i = 0; i < Count; i++) h.Entries[i] = HallOfFameEntry.Read(data, i * HallOfFameEntry.Size);
        return h;
    }

    public static HallOfFame Load(string saveDirectory)
    {
        try
        {
            return Parse(File.ReadAllBytes(HostPath(saveDirectory)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Parse(null);
        }
    }

    /// <summary>
    /// 0x3ee94..0x3eef8: the entry goes before the first record whose rating it beats, or into slot 5
    /// (the sentinel, displayed in place of the 5th) when it beats none.
    /// </summary>
    public void Insert(HallOfFameEntry entry)
    {
        for (int i = 0; i <= Count; i++)
        {
            if (entry.Rating <= Entries[i].Rating && i != Count) continue;
            for (int j = Count; j > i; j--) Entries[j] = Entries[j - 1];
            Entries[i] = entry;
            Inserted = i;
            return;
        }
    }

    public byte[] ToBytes()
    {
        var data = new byte[FileSize];
        for (int i = 0; i < Count; i++) Entries[i].Write(data, i * HallOfFameEntry.Size);
        return data;
    }

    /// <summary>0x3f38c..0x3f3ce: writes the table back; false when the file cannot be written.</summary>
    public bool Save(string saveDirectory)
    {
        try
        {
            Directory.CreateDirectory(saveDirectory);
            File.WriteAllBytes(HostPath(saveDirectory), ToBytes());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
