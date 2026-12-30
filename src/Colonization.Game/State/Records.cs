namespace Colonization.Game.State;

/// <summary>
/// Unit record: 0x1C bytes at 0x7CEDE + i*0x1C (DAT_0007a478 = count, max 300).
/// Field init evidence: unit constructor FUN_00024036 (hunk27). Only +0x18/+0x1A are swapped.
/// </summary>
public sealed class Unit
{
    public const int Size = 0x1C;

    /// <summary>Special <see cref="X"/> values (PC cross-reference): off-map positions for Europe transit.</summary>
    public const byte PositionUnplaced = 0xFF;

    /// <summary>+0x00 map column (0xFF while unplaced; FUN_00024036).</summary>
    public byte X { get; set; } = PositionUnplaced;
    /// <summary>+0x01 map row.</summary>
    public byte Y { get; set; } = PositionUnplaced;
    /// <summary>+0x02 unit type.</summary>
    public UnitType Type { get; set; }
    /// <summary>+0x03 raw byte: low nibble = owner <see cref="Nation"/>, high nibble preserved (set to 0 at creation).</summary>
    public byte NationByte { get; set; }
    /// <summary>+0x04 cleared at creation.</summary>
    public byte Byte04 { get; set; }
    /// <summary>+0x05 cleared at creation.</summary>
    public byte Byte05 { get; set; }
    /// <summary>+0x06 home index from FUN_0004dbe0 (native units: home dwelling; FUN_00056156 renumbers it when a dwelling is destroyed). 0xFF = none.</summary>
    public byte Home { get; set; } = 0xFF;
    /// <summary>+0x07 initialised to 0x58 by FUN_00024036.</summary>
    public byte Byte07 { get; set; } = 0x58;
    /// <summary>+0x08 orders.</summary>
    public UnitOrders Orders { get; set; }
    /// <summary>+0x09 go-to destination column.</summary>
    public byte DestX { get; set; }
    /// <summary>+0x0A go-to destination row.</summary>
    public byte DestY { get; set; }
    /// <summary>+0x0B.</summary>
    public byte Byte0B { get; set; }
    /// <summary>+0x0C number of occupied holds.</summary>
    public byte HoldCount { get; set; }
    /// <summary>+0x0D..+0x0F: six 4-bit cargo goods indices, two per byte (PC: slot n = byte n/2, low nibble first).</summary>
    public byte[] CargoTypes { get; set; } = new byte[3];
    /// <summary>
    /// +0x10..+0x15 per-hold amounts. The same bytes are reused by non-carriers:
    /// +0x12/0x13 = turn created (big-endian word) for native units, +0x14 = wagon state, +0x15 = pioneer tools (100 at creation).
    /// </summary>
    public byte[] CargoAmounts { get; set; } = [0, 0, 0xFF, 0, 0, 0];
    /// <summary>+0x16 cleared at creation.</summary>
    public byte Byte16 { get; set; }
    /// <summary>+0x17 specialty (<see cref="Job"/>).</summary>
    public Job Specialty { get; set; }
    /// <summary>+0x18 linked-list index (0xFFFF = none; swapped word).</summary>
    public short Link18 { get; set; } = -1;
    /// <summary>+0x1A linked-list index (0xFFFF = none; swapped word).</summary>
    public short Link1A { get; set; } = -1;

    public Nation Owner
    {
        get => (Nation)(NationByte & 0x0F);
        set => NationByte = (byte)((NationByte & 0xF0) | ((byte)value & 0x0F));
    }

    public byte Tools
    {
        get => CargoAmounts[5];
        set => CargoAmounts[5] = value;
    }

    public Goods GetCargoType(int slot) =>
        (Goods)((CargoTypes[slot / 2] >> (slot % 2 * 4)) & 0x0F);

    public void SetCargoType(int slot, Goods goods)
    {
        var shift = slot % 2 * 4;
        CargoTypes[slot / 2] = (byte)((CargoTypes[slot / 2] & ~(0x0F << shift)) | (((byte)goods & 0x0F) << shift));
    }

    internal static Unit Read(SaveReader r)
    {
        var u = new Unit
        {
            X = r.U8(), Y = r.U8(), Type = (UnitType)r.U8(), NationByte = r.U8(),
            Byte04 = r.U8(), Byte05 = r.U8(), Home = r.U8(), Byte07 = r.U8(),
            Orders = (UnitOrders)r.U8(), DestX = r.U8(), DestY = r.U8(), Byte0B = r.U8(),
            HoldCount = r.U8(), CargoTypes = r.Bytes(3), CargoAmounts = r.Bytes(6),
            Byte16 = r.U8(), Specialty = (Job)r.U8(),
        };
        u.Link18 = r.SWord();
        u.Link1A = r.SWord();
        return u;
    }

    internal void Write(SaveWriter w)
    {
        w.U8(X); w.U8(Y); w.U8((byte)Type); w.U8(NationByte);
        w.U8(Byte04); w.U8(Byte05); w.U8(Home); w.U8(Byte07);
        w.U8((byte)Orders); w.U8(DestX); w.U8(DestY); w.U8(Byte0B);
        w.U8(HoldCount);
        w.Bytes(CargoTypes, 3, "Unit.CargoTypes");
        w.Bytes(CargoAmounts, 6, "Unit.CargoAmounts");
        w.U8(Byte16); w.U8((byte)Specialty);
        w.SWord(Link18);
        w.SWord(Link1A);
    }
}

/// <summary>
/// Colony record: 0xCA bytes at 0x7A8FE + i*0xCA (DAT_0007a47a = count, max 48).
/// Creation: FUN_00060f62 (hunk93, "TOOMANYCOLONIES"); removal FUN_000612ae.
/// Swapped: words +0x90,+0x92, 17 words +0x98..+0xB9, longs +0xC2,+0xC6.
/// </summary>
public sealed class Colony
{
    public const int Size = 0xCA;
    public const int MaxColonists = 32;

    /// <summary>+0x00 column.</summary>
    public byte X { get; set; }
    /// <summary>+0x01 row.</summary>
    public byte Y { get; set; }
    /// <summary>+0x02..+0x19 name buffer (24 bytes, NUL-terminated; trailing bytes preserved).</summary>
    public byte[] NameBuffer { get; set; } = new byte[24];
    /// <summary>+0x1A owner nation (FUN_000612ae decrements 0x806A8[owner]).</summary>
    public Nation Owner { get; set; }
    /// <summary>+0x1B cleared at founding.</summary>
    public byte Byte1B { get; set; }
    /// <summary>+0x1C flags (bit 0x40 set at founding when FUN_00020fba reports the site, and selects initial production 6 = Docks).</summary>
    public byte Flags { get; set; }
    /// <summary>+0x1D cleared at founding.</summary>
    public byte Byte1D { get; set; }
    /// <summary>+0x1E.</summary>
    public byte Byte1E { get; set; }
    /// <summary>+0x1F number of colonists working inside.</summary>
    public byte Population { get; set; }
    /// <summary>+0x20..+0x3F colonist occupation (<see cref="Job"/>).</summary>
    public byte[] Occupations { get; set; } = new byte[MaxColonists];
    /// <summary>+0x40..+0x5F colonist specialty (<see cref="Job"/>).</summary>
    public byte[] Specialties { get; set; } = new byte[MaxColonists];
    /// <summary>+0x60..+0x6F per-colonist 4-bit counters (two per byte; PC: experience time).</summary>
    public byte[] ColonistTimers { get; set; } = new byte[16];
    /// <summary>+0x70..+0x83 tile assignment (colonist index per surrounding tile, 0xFF = free; all 20 set to 0xFF at founding).</summary>
    public byte[] TileWorkers { get; set; } = Enumerable.Repeat((byte)0xFF, 20).ToArray();
    /// <summary>+0x84..+0x89 building bitset (bit <see cref="Building"/>: byte n/8, bit n%8).</summary>
    public byte[] Buildings { get; set; } = new byte[6];
    /// <summary>+0x8A..+0x8B custom-house export bitset (bit = <see cref="Goods"/>).</summary>
    public byte[] CustomHouseExports { get; set; } = new byte[2];
    /// <summary>+0x8C cleared at founding.</summary>
    public byte Byte8C { get; set; }
    /// <summary>+0x8D set to 0xFF at founding.</summary>
    public byte Byte8D { get; set; } = 0xFF;
    /// <summary>+0x8E cleared at founding.</summary>
    public byte Byte8E { get; set; }
    /// <summary>+0x8F cleared at founding.</summary>
    public byte Byte8F { get; set; }
    /// <summary>+0x90 swapped word, cleared at founding.</summary>
    public short Word90 { get; set; }
    /// <summary>+0x92 hammers accumulated toward current production.</summary>
    public short Hammers { get; set; }
    /// <summary>+0x94 current production (building index; 0xF = Warehouse or 6 = Docks at founding).</summary>
    public byte Production { get; set; } = 0x0F;
    /// <summary>+0x95..+0x97 cleared at founding.</summary>
    public byte[] Bytes95 { get; set; } = new byte[3];
    /// <summary>+0x98 swapped word, cleared at founding.</summary>
    public short Word98 { get; set; }
    /// <summary>+0x9A..+0xB9 stock per <see cref="Goods"/> (16 swapped words).</summary>
    public short[] Stock { get; set; } = new short[16];
    /// <summary>+0xBA..+0xBD per-European-nation byte (set to 1 at founding).</summary>
    public byte[] NationFlags { get; set; } = [1, 1, 1, 1];
    /// <summary>+0xBE..+0xC1 per-European-nation byte (0 at founding; filled from FUN_0004d50a).</summary>
    public byte[] NationValues { get; set; } = new byte[4];
    /// <summary>+0xC2 swapped long, 0 at founding (PC: liberty bells).</summary>
    public int Bells { get; set; }
    /// <summary>+0xC6 swapped long, 100 at founding.</summary>
    public int LongC6 { get; set; } = 100;

    public string Name
    {
        get => SaveText.Decode(NameBuffer);
        set => SaveText.Encode(value, NameBuffer);
    }

    public bool HasBuilding(Building b) => (Buildings[(int)b >> 3] & (1 << ((int)b & 7))) != 0;

    public void SetBuilding(Building b, bool present)
    {
        if (present) Buildings[(int)b >> 3] |= (byte)(1 << ((int)b & 7));
        else Buildings[(int)b >> 3] &= (byte)~(1 << ((int)b & 7));
    }

    public short GetStock(Goods g) => Stock[(int)g];

    public void SetStock(Goods g, short amount) => Stock[(int)g] = amount;

    internal static Colony Read(SaveReader r)
    {
        var c = new Colony { X = r.U8(), Y = r.U8() };
        r.Bytes(c.NameBuffer);
        c.Owner = (Nation)r.U8();
        c.Byte1B = r.U8(); c.Flags = r.U8(); c.Byte1D = r.U8(); c.Byte1E = r.U8();
        c.Population = r.U8();
        c.Occupations = r.Bytes(MaxColonists);
        c.Specialties = r.Bytes(MaxColonists);
        c.ColonistTimers = r.Bytes(16);
        c.TileWorkers = r.Bytes(20);
        c.Buildings = r.Bytes(6);
        c.CustomHouseExports = r.Bytes(2);
        c.Byte8C = r.U8(); c.Byte8D = r.U8(); c.Byte8E = r.U8(); c.Byte8F = r.U8();
        c.Word90 = r.SWord();
        c.Hammers = r.SWord();
        c.Production = r.U8();
        c.Bytes95 = r.Bytes(3);
        c.Word98 = r.SWord();
        c.Stock = r.SWords(16);
        c.NationFlags = r.Bytes(4);
        c.NationValues = r.Bytes(4);
        c.Bells = r.SLong();
        c.LongC6 = r.SLong();
        return c;
    }

    internal void Write(SaveWriter w)
    {
        w.U8(X); w.U8(Y);
        w.Bytes(NameBuffer, 24, "Colony.NameBuffer");
        w.U8((byte)Owner);
        w.U8(Byte1B); w.U8(Flags); w.U8(Byte1D); w.U8(Byte1E);
        w.U8(Population);
        w.Bytes(Occupations, MaxColonists, "Colony.Occupations");
        w.Bytes(Specialties, MaxColonists, "Colony.Specialties");
        w.Bytes(ColonistTimers, 16, "Colony.ColonistTimers");
        w.Bytes(TileWorkers, 20, "Colony.TileWorkers");
        w.Bytes(Buildings, 6, "Colony.Buildings");
        w.Bytes(CustomHouseExports, 2, "Colony.CustomHouseExports");
        w.U8(Byte8C); w.U8(Byte8D); w.U8(Byte8E); w.U8(Byte8F);
        w.SWord(Word90);
        w.SWord(Hammers);
        w.U8(Production);
        w.Bytes(Bytes95, 3, "Colony.Bytes95");
        w.SWord(Word98);
        w.SWords(Stock, 16, "Colony.Stock");
        w.Bytes(NationFlags, 4, "Colony.NationFlags");
        w.Bytes(NationValues, 4, "Colony.NationValues");
        w.SLong(Bells);
        w.SLong(LongC6);
    }
}

/// <summary>
/// Player record: 0x34 bytes at 0x7A4EA + n*0x34 (4 entries). Read by the slot list FUN_00026fd6 via FUN_00032966.
/// Only +0x32 is swapped.
/// </summary>
public sealed class Player
{
    public const int Size = 0x34;

    /// <summary>+0x00 leader name (24 bytes; shown in the save-slot list).</summary>
    public byte[] LeaderNameBuffer { get; set; } = new byte[24];
    /// <summary>+0x18 country name (24 bytes).</summary>
    public byte[] CountryNameBuffer { get; set; } = new byte[24];
    /// <summary>+0x30.</summary>
    public byte Byte30 { get; set; }
    /// <summary>+0x31 control (0x7A51B + n*0x34).</summary>
    public PlayerControl Control { get; set; } = PlayerControl.Computer;
    /// <summary>+0x32 swapped word, cleared by new-game init FUN_00034768.</summary>
    public short Word32 { get; set; }

    public string LeaderName
    {
        get => SaveText.Decode(LeaderNameBuffer);
        set => SaveText.Encode(value, LeaderNameBuffer);
    }

    public string CountryName
    {
        get => SaveText.Decode(CountryNameBuffer);
        set => SaveText.Encode(value, CountryNameBuffer);
    }

    internal static Player Read(SaveReader r)
    {
        var p = new Player();
        r.Bytes(p.LeaderNameBuffer);
        r.Bytes(p.CountryNameBuffer);
        p.Byte30 = r.U8();
        p.Control = (PlayerControl)r.U8();
        p.Word32 = r.SWord();
        return p;
    }

    internal void Write(SaveWriter w)
    {
        w.Bytes(LeaderNameBuffer, 24, "Player.LeaderNameBuffer");
        w.Bytes(CountryNameBuffer, 24, "Player.CountryNameBuffer");
        w.U8(Byte30);
        w.U8((byte)Control);
        w.SWord(Word32);
    }
}

/// <summary>
/// Per-player saved map view: 6 bytes at 0x7A5BA + n*6 (3 swapped words). FUN_00023844 stores and
/// FUN_0002386a restores DAT_00077056 / DAT_00077058 / DAT_0007705e from it when the player changes.
/// </summary>
public sealed class PlayerView
{
    public const int Size = 6;

    /// <summary>+0 ↔ DAT_00077056 (view column).</summary>
    public short X { get; set; }
    /// <summary>+2 ↔ DAT_00077058 (view row).</summary>
    public short Y { get; set; }
    /// <summary>+4 ↔ DAT_0007705e.</summary>
    public short Mode { get; set; }

    internal static PlayerView Read(SaveReader r) => new() { X = r.SWord(), Y = r.SWord(), Mode = r.SWord() };

    internal void Write(SaveWriter w)
    {
        w.SWord(X); w.SWord(Y); w.SWord(Mode);
    }
}

/// <summary>
/// European nation record: 0x13C bytes at 0x7EFCA + n*0x13C (England, France, Spain, Netherlands).
/// Swapped: 4 words +0x0C, word +0x16, 2 words +0x1E, 3 longs +0x22, 2 words +0x2E, word +0x46,
/// word +0x4A, 16 words +0x5C, 48 longs +0x7C.
/// </summary>
public sealed class NationState
{
    public const int Size = 0x13C;

    /// <summary>+0x00 flags (bit 0x04 tested by diplomacy/independence code, hunk47_start, FUN_0003b68a).</summary>
    public byte Flags { get; set; }
    /// <summary>+0x01 tax rate in percent (FUN_00039932 trade, FUN_00038b1c).</summary>
    public byte TaxRate { get; set; }
    /// <summary>+0x02..+0x06.</summary>
    public byte[] Bytes02 { get; set; } = new byte[5];
    /// <summary>+0x07..+0x0A founding-father bitset (bit n = byte n&gt;&gt;3; hunk49_start sets, hunk75_start tests).</summary>
    public byte[] FatherBits { get; set; } = new byte[4];
    /// <summary>+0x0B.</summary>
    public byte Byte0B { get; set; }
    /// <summary>+0x0C..+0x13 four swapped words.</summary>
    public short[] Words0C { get; set; } = new short[4];
    /// <summary>+0x14 number of founding fathers in congress (&lt; 25; FUN_0002f028).</summary>
    public byte FatherCount { get; set; }
    /// <summary>+0x15.</summary>
    public byte Byte15 { get; set; }
    /// <summary>+0x16 swapped word (reset by declaration of independence FUN_0003b68a).</summary>
    public short Word16 { get; set; }
    /// <summary>+0x18.</summary>
    public byte Byte18 { get; set; }
    /// <summary>+0x19 rebel percentage (FUN_0003c178 "REBELUP"/"REBELDOWN").</summary>
    public byte RebelPercent { get; set; }
    /// <summary>+0x1A..+0x1D.</summary>
    public byte[] Bytes1A { get; set; } = new byte[4];
    /// <summary>+0x1E, +0x20 swapped words.</summary>
    public short[] Words1E { get; set; } = new short[2];
    /// <summary>+0x22 swapped long (accumulated by treasure/loot code FUN_00038b1c, FUN_000528de).</summary>
    public int Long22 { get; set; }
    /// <summary>+0x26 swapped long (accumulated by treasure/loot code).</summary>
    public int Long26 { get; set; }
    /// <summary>+0x2A treasury gold (swapped long).</summary>
    public int Gold { get; set; }
    /// <summary>+0x2E swapped word (colony production totals, FUN_0005f834).</summary>
    public short Word2E { get; set; }
    /// <summary>+0x30 swapped word.</summary>
    public short Word30 { get; set; }
    /// <summary>+0x32 column where ships arriving from Europe appear (copied to new units' destination).</summary>
    public byte EntryX { get; set; }
    /// <summary>+0x33 row where ships arriving from Europe appear.</summary>
    public byte EntryY { get; set; }
    /// <summary>+0x34..+0x3F relation to each of the 12 nations (cleared at new game; diplomacy hunk47_start, FUN_0001e5ac).</summary>
    public byte[] Relations { get; set; } = new byte[12];
    /// <summary>+0x40..+0x45 per-nation counters (decremented in FUN_00062a6e treaty code).</summary>
    public byte[] Bytes40 { get; set; } = new byte[6];
    /// <summary>+0x46 swapped word: turn stamp (FUN_000376a2 stores DAT_0007a46a).</summary>
    public short Word46 { get; set; }
    /// <summary>+0x48 counter incremented when a wagon train is built (FUN_0005f1b8).</summary>
    public byte Byte48 { get; set; }
    /// <summary>+0x49 counter (FUN_0005f834).</summary>
    public byte Byte49 { get; set; }
    /// <summary>+0x4A swapped word accumulator (FUN_0005f834).</summary>
    public short Word4A { get; set; }
    /// <summary>+0x4C..+0x5B per-goods Europe market byte (PC: price trend).</summary>
    public byte[] MarketBytes { get; set; } = new byte[16];
    /// <summary>+0x5C..+0x7B per-goods swapped words (FUN_0006e79e).</summary>
    public short[] MarketWords { get; set; } = new short[16];
    /// <summary>+0x7C..+0x13B 48 swapped longs: three per-goods tables of 16 (trade statistics).</summary>
    public int[] TradeTotals { get; set; } = new int[48];

    public bool HasFather(FoundingFather f) => (FatherBits[(int)f >> 3] & (1 << ((int)f & 7))) != 0;

    public void SetFather(FoundingFather f, bool present)
    {
        if (present) FatherBits[(int)f >> 3] |= (byte)(1 << ((int)f & 7));
        else FatherBits[(int)f >> 3] &= (byte)~(1 << ((int)f & 7));
    }

    internal static NationState Read(SaveReader r)
    {
        var n = new NationState { Flags = r.U8(), TaxRate = r.U8(), Bytes02 = r.Bytes(5), FatherBits = r.Bytes(4), Byte0B = r.U8() };
        n.Words0C = r.SWords(4);
        n.FatherCount = r.U8(); n.Byte15 = r.U8();
        n.Word16 = r.SWord();
        n.Byte18 = r.U8(); n.RebelPercent = r.U8();
        n.Bytes1A = r.Bytes(4);
        n.Words1E = r.SWords(2);
        n.Long22 = r.SLong(); n.Long26 = r.SLong(); n.Gold = r.SLong();
        n.Word2E = r.SWord(); n.Word30 = r.SWord();
        n.EntryX = r.U8(); n.EntryY = r.U8();
        n.Relations = r.Bytes(12);
        n.Bytes40 = r.Bytes(6);
        n.Word46 = r.SWord();
        n.Byte48 = r.U8(); n.Byte49 = r.U8();
        n.Word4A = r.SWord();
        n.MarketBytes = r.Bytes(16);
        n.MarketWords = r.SWords(16);
        n.TradeTotals = r.SLongs(48);
        return n;
    }

    internal void Write(SaveWriter w)
    {
        w.U8(Flags); w.U8(TaxRate);
        w.Bytes(Bytes02, 5, "NationState.Bytes02");
        w.Bytes(FatherBits, 4, "NationState.FatherBits");
        w.U8(Byte0B);
        w.SWords(Words0C, 4, "NationState.Words0C");
        w.U8(FatherCount); w.U8(Byte15);
        w.SWord(Word16);
        w.U8(Byte18); w.U8(RebelPercent);
        w.Bytes(Bytes1A, 4, "NationState.Bytes1A");
        w.SWords(Words1E, 2, "NationState.Words1E");
        w.SLong(Long22); w.SLong(Long26); w.SLong(Gold);
        w.SWord(Word2E); w.SWord(Word30);
        w.U8(EntryX); w.U8(EntryY);
        w.Bytes(Relations, 12, "NationState.Relations");
        w.Bytes(Bytes40, 6, "NationState.Bytes40");
        w.SWord(Word46);
        w.U8(Byte48); w.U8(Byte49);
        w.SWord(Word4A);
        w.Bytes(MarketBytes, 16, "NationState.MarketBytes");
        w.SWords(MarketWords, 16, "NationState.MarketWords");
        w.SLongs(TradeTotals, 48, "NationState.TradeTotals");
    }
}

/// <summary>
/// Native dwelling: 0x12 bytes at 0x7F870 + i*0x12 (DAT_0007a476 = count, max 84).
/// Creation FUN_0005609e (hunk89), destruction FUN_00056156 ("EXTINCT"). Swapped: 4 words at +0x0A.
/// </summary>
public sealed class Settlement
{
    public const int Size = 0x12;

    /// <summary>+0x00 column.</summary>
    public byte X { get; set; }
    /// <summary>+0x01 row.</summary>
    public byte Y { get; set; }
    /// <summary>+0x02 owning nation (4..11 = tribe + 4).</summary>
    public Nation Owner { get; set; } = Nation.Inca;
    /// <summary>+0x03 flags (bit 0x04 = tribal capital, hunk89_start; cleared at creation).</summary>
    public byte Flags { get; set; }
    /// <summary>+0x04 population (initialised from tribe level by hunk89_start).</summary>
    public byte Population { get; set; }
    /// <summary>+0x05 set to 0xFF at creation; low nibble compared with a nation index (hunk90_start).</summary>
    public byte Mission { get; set; } = 0xFF;
    /// <summary>+0x06 cleared at creation.</summary>
    public byte Byte06 { get; set; }
    /// <summary>+0x07 0xFF at creation.</summary>
    public byte Byte07 { get; set; } = 0xFF;
    /// <summary>+0x08 0xFF at creation (PC: last goods bought).</summary>
    public byte LastBought { get; set; } = 0xFF;
    /// <summary>+0x09 0xFF at creation (PC: last goods sold).</summary>
    public byte LastSold { get; set; } = 0xFF;
    /// <summary>+0x0A..+0x11 one swapped word per European nation (PC: alarm).</summary>
    public short[] Alarm { get; set; } = new short[4];

    public bool IsCapital
    {
        get => (Flags & 0x04) != 0;
        set => Flags = (byte)(value ? Flags | 0x04 : Flags & ~0x04);
    }

    internal static Settlement Read(SaveReader r)
    {
        var s = new Settlement
        {
            X = r.U8(), Y = r.U8(), Owner = (Nation)r.U8(), Flags = r.U8(), Population = r.U8(),
            Mission = r.U8(), Byte06 = r.U8(), Byte07 = r.U8(), LastBought = r.U8(), LastSold = r.U8(),
        };
        s.Alarm = r.SWords(4);
        return s;
    }

    internal void Write(SaveWriter w)
    {
        w.U8(X); w.U8(Y); w.U8((byte)Owner); w.U8(Flags); w.U8(Population);
        w.U8(Mission); w.U8(Byte06); w.U8(Byte07); w.U8(LastBought); w.U8(LastSold);
        w.SWords(Alarm, 4, "Settlement.Alarm");
    }
}

/// <summary>
/// Tribe record: 0x4E bytes at 0x7FE58 + t*0x4E (8 tribes). Swapped: 22 words at +0x0A, 4 words at +0x46.
/// </summary>
public sealed class TribeState
{
    public const int Size = 0x4E;

    /// <summary>+0x00..+0x09 bytes; +0x02 = tribe level used for dwelling population (hunk89_start reads 0x7FE5A).</summary>
    public byte[] Bytes00 { get; set; } = new byte[10];
    /// <summary>+0x0A..+0x35 22 swapped words (PC: per-goods stock etc.).</summary>
    public short[] Words0A { get; set; } = new short[22];
    /// <summary>+0x36..+0x45 bytes.</summary>
    public byte[] Bytes36 { get; set; } = new byte[16];
    /// <summary>+0x46..+0x4D one swapped word per European nation (accumulated by FUN_0005b4ae; PC: tension).</summary>
    public short[] Tension { get; set; } = new short[4];

    public byte Level
    {
        get => Bytes00[2];
        set => Bytes00[2] = value;
    }

    internal static TribeState Read(SaveReader r)
    {
        var t = new TribeState { Bytes00 = r.Bytes(10) };
        t.Words0A = r.SWords(22);
        t.Bytes36 = r.Bytes(16);
        t.Tension = r.SWords(4);
        return t;
    }

    internal void Write(SaveWriter w)
    {
        w.Bytes(Bytes00, 10, "TribeState.Bytes00");
        w.SWords(Words0A, 22, "TribeState.Words0A");
        w.Bytes(Bytes36, 16, "TribeState.Bytes36");
        w.SWords(Tension, 4, "TribeState.Tension");
    }
}

/// <summary>One trade-route stop: 10 bytes; only the first word is swapped.</summary>
public sealed class TradeRouteStop
{
    public const int Size = 10;

    /// <summary>+0 swapped word (PC: colony index).</summary>
    public short Colony { get; set; }
    /// <summary>+2..+9 raw (PC: load/unload counts in nibbles at +2, goods nibbles after).</summary>
    public byte[] Data { get; set; } = new byte[8];

    internal static TradeRouteStop Read(SaveReader r) => new() { Colony = r.SWord(), Data = r.Bytes(8) };

    internal void Write(SaveWriter w)
    {
        w.SWord(Colony);
        w.Bytes(Data, 8, "TradeRouteStop.Data");
    }
}

/// <summary>Trade route: 0x4A bytes at 0x7F4DA + i*0x4A (12 routes, count DAT_0007a47c).</summary>
public sealed class TradeRoute
{
    public const int Size = 0x4A;
    public const int StopCount = 4;

    /// <summary>+0x00 name (32 bytes).</summary>
    public byte[] NameBuffer { get; set; } = new byte[32];
    /// <summary>+0x20 (PC: land/sea flag).</summary>
    public byte Kind { get; set; }
    /// <summary>+0x21 number of stops in use.</summary>
    public byte StopsUsed { get; set; }
    /// <summary>+0x22 + n*10.</summary>
    public TradeRouteStop[] Stops { get; set; } = [new(), new(), new(), new()];

    public string Name
    {
        get => SaveText.Decode(NameBuffer);
        set => SaveText.Encode(value, NameBuffer);
    }

    internal static TradeRoute Read(SaveReader r)
    {
        var t = new TradeRoute { NameBuffer = r.Bytes(32), Kind = r.U8(), StopsUsed = r.U8() };
        for (var i = 0; i < StopCount; i++) t.Stops[i] = TradeRouteStop.Read(r);
        return t;
    }

    internal void Write(SaveWriter w)
    {
        w.Bytes(NameBuffer, 32, "TradeRoute.NameBuffer");
        w.U8(Kind); w.U8(StopsUsed);
        if (Stops.Length != StopCount) throw new InvalidOperationException("TradeRoute.Stops must have 4 entries.");
        foreach (var s in Stops) s.Write(w);
    }
}
