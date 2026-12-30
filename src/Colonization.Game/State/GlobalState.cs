namespace Colonization.Game.State;

/// <summary>
/// Game globals block 0x7A45C..0x7A4E9 (0x8E bytes, file offset 0x10). Swapped: 19 words 0x7A45C..0x7A481
/// and 36 words 0x7A49E..0x7A4E5; the rest are bytes. New-game values from FUN_00034768 (hunk54).
/// </summary>
public sealed class GameHeader
{
    public const int Size = 0x8E;

    /// <summary>0x7A45C one-shot hint flags (bits 1, 2 set once by the advisor code while turn &lt; 20).</summary>
    public ushort HintFlags { get; set; }
    /// <summary>0x7A45E game flags (0xC280 at new game; bit 0x20 = reveal whole map; byte 0x7A45F bit 0 picks FUN_0003a532/FUN_0003a544 after load).</summary>
    public ushort GameFlags { get; set; } = 0xC280;
    /// <summary>0x7A460 flag word (masked with 0xFC00 and bits 1/2/0x80 set by hunk options).</summary>
    public ushort Flags460 { get; set; }
    /// <summary>0x7A462 option flags (0xE at new game; bits 2/4/8 copied to DAT_00077dc6/77dc4/77dc8 = sound/music options on load).</summary>
    public ushort OptionFlags { get; set; } = 0x0E;
    /// <summary>0x7A464 new-game parameter of FUN_00034768.</summary>
    public short StartParameter { get; set; }
    /// <summary>0x7A466 year (1492 at new game).</summary>
    public short Year { get; set; } = 1492;
    /// <summary>0x7A468 season.</summary>
    public Season Season { get; set; }
    /// <summary>0x7A46A turn number.</summary>
    public short Turn { get; set; }
    /// <summary>0x7A46C boolean word.</summary>
    public short Word46C { get; set; }
    /// <summary>0x7A46E index of the selected/active unit (-1 = none).</summary>
    public short ActiveUnit { get; set; } = -1;
    /// <summary>0x7A470 player whose turn it is (indexes player and nation records).</summary>
    public short CurrentPlayer { get; set; }
    /// <summary>0x7A472 nation whose view is shown (compared with map visibility bits 0x10&lt;&lt;n).</summary>
    public short ViewNation { get; set; }
    /// <summary>0x7A474 human player's nation.</summary>
    public short HumanNation { get; set; }
    /// <summary>0x7A476 dwelling count (rewritten from the state on save).</summary>
    public short DwellingCount { get; set; }
    /// <summary>0x7A478 unit count.</summary>
    public short UnitCount { get; set; }
    /// <summary>0x7A47A colony count.</summary>
    public short ColonyCount { get; set; }
    /// <summary>0x7A47C trade-route count (hunk39 trade-route code).</summary>
    public short TradeRouteCount { get; set; }
    /// <summary>0x7A47E (0 at new game; tested with 0x7A480 by end-of-turn code).</summary>
    public short Word47E { get; set; }
    /// <summary>0x7A480 (-1 at new game).</summary>
    public short Word480 { get; set; } = -1;

    /// <summary>0x7A482 difficulty.</summary>
    public Difficulty Difficulty { get; set; }
    /// <summary>0x7A483 (0 at new game; also year/100 in some code).</summary>
    public byte Byte483 { get; set; }
    /// <summary>0x7A484 (random 0..8 at new game; also year%100 in some code).</summary>
    public byte Byte484 { get; set; }
    /// <summary>0x7A485..0x7A49D per-founding-father byte (0xFF at new game = not yet joined).</summary>
    public byte[] FatherOwners { get; set; } = Enumerable.Repeat((byte)0xFF, 25).ToArray();

    /// <summary>0x7A49E..0x7A4A2.</summary>
    public short[] Words49E { get; set; } = new short[3];
    /// <summary>0x7A4A4..0x7A4AA (-1 at new game).</summary>
    public short[] Words4A4 { get; set; } = [-1, -1, -1, -1];
    /// <summary>0x7A4AC (0 at new game).</summary>
    public short Word4AC { get; set; }
    /// <summary>0x7A4AE..0x7A4B2 (-1 at new game).</summary>
    public short[] Words4AE { get; set; } = [-1, -1, -1];
    /// <summary>0x7A4B4 (0 at new game).</summary>
    public short Word4B4 { get; set; }
    /// <summary>
    /// 0x7A4B6..0x7A4C4 royal force counts, set from difficulty d at new game:
    /// [0]=8d+15, [1]=5d+5, [2]=3d+2, [3]=6d+2, [4..7]=0 (inferred: regulars, dragoons, artillery, men-o-war).
    /// </summary>
    public short[] RoyalForce { get; set; } = new short[8];
    /// <summary>0x7A4C6..0x7A4E5 16 words, random 600..1000 at new game (per goods).</summary>
    public short[] GoodsSeeds { get; set; } = new short[16];
    /// <summary>0x7A4E6..0x7A4E9 bitset of 32 event flags (flag n at byte (n-1)&gt;&gt;3, bit (n-1)&amp;7; cleared at new game).</summary>
    public byte[] EventFlags { get; set; } = new byte[4];

    public bool GetEventFlag(int number) =>
        (EventFlags[(number - 1) >> 3] & (1 << ((number - 1) & 7))) != 0;

    public void SetEventFlag(int number, bool value)
    {
        var bit = (byte)(1 << ((number - 1) & 7));
        if (value) EventFlags[(number - 1) >> 3] |= bit;
        else EventFlags[(number - 1) >> 3] &= (byte)~bit;
    }

    internal static GameHeader Read(SaveReader r)
    {
        var h = new GameHeader
        {
            HintFlags = r.Word(), GameFlags = r.Word(), Flags460 = r.Word(), OptionFlags = r.Word(),
            StartParameter = r.SWord(), Year = r.SWord(), Season = (Season)r.Word(), Turn = r.SWord(),
            Word46C = r.SWord(), ActiveUnit = r.SWord(), CurrentPlayer = r.SWord(), ViewNation = r.SWord(),
            HumanNation = r.SWord(), DwellingCount = r.SWord(), UnitCount = r.SWord(), ColonyCount = r.SWord(),
            TradeRouteCount = r.SWord(), Word47E = r.SWord(), Word480 = r.SWord(),
            Difficulty = (Difficulty)r.U8(), Byte483 = r.U8(), Byte484 = r.U8(), FatherOwners = r.Bytes(25),
        };
        h.Words49E = r.SWords(3);
        h.Words4A4 = r.SWords(4);
        h.Word4AC = r.SWord();
        h.Words4AE = r.SWords(3);
        h.Word4B4 = r.SWord();
        h.RoyalForce = r.SWords(8);
        h.GoodsSeeds = r.SWords(16);
        h.EventFlags = r.Bytes(4);
        return h;
    }

    internal void Write(SaveWriter w)
    {
        w.Word(HintFlags); w.Word(GameFlags); w.Word(Flags460); w.Word(OptionFlags);
        w.SWord(StartParameter); w.SWord(Year); w.Word((ushort)Season); w.SWord(Turn);
        w.SWord(Word46C); w.SWord(ActiveUnit); w.SWord(CurrentPlayer); w.SWord(ViewNation);
        w.SWord(HumanNation); w.SWord(DwellingCount); w.SWord(UnitCount); w.SWord(ColonyCount);
        w.SWord(TradeRouteCount); w.SWord(Word47E); w.SWord(Word480);
        w.U8((byte)Difficulty); w.U8(Byte483); w.U8(Byte484);
        w.Bytes(FatherOwners, 25, "GameHeader.FatherOwners");
        w.SWords(Words49E, 3, "GameHeader.Words49E");
        w.SWords(Words4A4, 4, "GameHeader.Words4A4");
        w.SWord(Word4AC);
        w.SWords(Words4AE, 3, "GameHeader.Words4AE");
        w.SWord(Word4B4);
        w.SWords(RoyalForce, 8, "GameHeader.RoyalForce");
        w.SWords(GoodsSeeds, 16, "GameHeader.GoodsSeeds");
        w.Bytes(EventFlags, 4, "GameHeader.EventFlags");
    }
}

/// <summary>
/// The 727-byte block written after the tribes (PC docs: "reports"). Fields are separate globals,
/// written in this order by FUN_00031d30 and read back by FUN_00032b02.
/// </summary>
public sealed class ReportState
{
    public const int Size = 727;

    /// <summary>0x7A8F2 (12 bytes).</summary>
    public byte[] Data7A8F2 { get; set; } = new byte[12];
    /// <summary>0x806A4 per-nation unit counter (unit constructor FUN_00024036 refuses at &gt;= 0xC9).</summary>
    public byte[] UnitsPerNation { get; set; } = new byte[4];
    /// <summary>0x806A8 per-nation colony count (FUN_00060f62 ++, FUN_000612ae --).</summary>
    public byte[] ColoniesPerNation { get; set; } = new byte[4];
    /// <summary>0x806AC, 0x806B0, 0x806B4, 0x806B8, 0x806BC, 0x806C0: six more 4-byte per-nation arrays.</summary>
    public byte[][] PerNation806AC { get; set; } = [new byte[4], new byte[4], new byte[4], new byte[4], new byte[4], new byte[4]];
    /// <summary>0x806C4 4 swapped words.</summary>
    public short[] Words806C4 { get; set; } = new short[4];
    /// <summary>0x806CC (4 bytes).</summary>
    public byte[] Data806CC { get; set; } = new byte[4];
    /// <summary>0x806D0 (4 bytes).</summary>
    public byte[] Data806D0 { get; set; } = new byte[4];
    /// <summary>0x806D4 (4 bytes).</summary>
    public byte[] Data806D4 { get; set; } = new byte[4];
    /// <summary>0x806D8 (0x4C bytes).</summary>
    public byte[] Data806D8 { get; set; } = new byte[0x4C];
    /// <summary>0x80772 (0x10 bytes).</summary>
    public byte[] Data80772 { get; set; } = new byte[0x10];
    /// <summary>0x80902 (0x10 bytes).</summary>
    public byte[] Data80902 { get; set; } = new byte[0x10];
    /// <summary>0x80782 (0x40 bytes).</summary>
    public byte[] Data80782 { get; set; } = new byte[0x40];
    /// <summary>0x807C2 (0x40 bytes).</summary>
    public byte[] Data807C2 { get; set; } = new byte[0x40];
    /// <summary>0x808C2 (0x40 bytes).</summary>
    public byte[] Data808C2 { get; set; } = new byte[0x40];
    /// <summary>0x80802 (0x40 bytes).</summary>
    public byte[] Data80802 { get; set; } = new byte[0x40];
    /// <summary>0x80842 (0x40 bytes).</summary>
    public byte[] Data80842 { get; set; } = new byte[0x40];
    /// <summary>0x80882 (0x40 bytes).</summary>
    public byte[] Data80882 { get; set; } = new byte[0x40];
    /// <summary>0x80742 4 swapped words.</summary>
    public short[] Words80742 { get; set; } = new short[4];
    /// <summary>0x78388 (1 byte).</summary>
    public byte Byte78388 { get; set; }
    /// <summary>0x80912 (8 bytes).</summary>
    public byte[] Data80912 { get; set; } = new byte[8];
    /// <summary>0x8091A (8 bytes).</summary>
    public byte[] Data8091A { get; set; } = new byte[8];
    /// <summary>0x80922 (8 bytes).</summary>
    public byte[] Data80922 { get; set; } = new byte[8];
    /// <summary>0x8092A (0x80 bytes).</summary>
    public byte[] Data8092A { get; set; } = new byte[0x80];
    /// <summary>0x80B7A swapped word (Europe entry column of the current player; set by FUN_00034768).</summary>
    public short Word80B7A { get; set; }
    /// <summary>0x80B7C swapped word (Europe entry row of the current player).</summary>
    public short Word80B7C { get; set; }
    /// <summary>0x7705E swapped word (current view mode; see <see cref="PlayerView.Mode"/>).</summary>
    public short ViewMode { get; set; }
    /// <summary>0x77056 swapped word (current view column).</summary>
    public short ViewX { get; set; }
    /// <summary>0x77058 swapped word (current view row).</summary>
    public short ViewY { get; set; }

    internal static ReportState Read(SaveReader r)
    {
        var s = new ReportState { Data7A8F2 = r.Bytes(12), UnitsPerNation = r.Bytes(4), ColoniesPerNation = r.Bytes(4) };
        for (var i = 0; i < 6; i++) s.PerNation806AC[i] = r.Bytes(4);
        s.Words806C4 = r.SWords(4);
        s.Data806CC = r.Bytes(4);
        s.Data806D0 = r.Bytes(4);
        s.Data806D4 = r.Bytes(4);
        s.Data806D8 = r.Bytes(0x4C);
        s.Data80772 = r.Bytes(0x10);
        s.Data80902 = r.Bytes(0x10);
        s.Data80782 = r.Bytes(0x40);
        s.Data807C2 = r.Bytes(0x40);
        s.Data808C2 = r.Bytes(0x40);
        s.Data80802 = r.Bytes(0x40);
        s.Data80842 = r.Bytes(0x40);
        s.Data80882 = r.Bytes(0x40);
        s.Words80742 = r.SWords(4);
        s.Byte78388 = r.U8();
        s.Data80912 = r.Bytes(8);
        s.Data8091A = r.Bytes(8);
        s.Data80922 = r.Bytes(8);
        s.Data8092A = r.Bytes(0x80);
        s.Word80B7A = r.SWord();
        s.Word80B7C = r.SWord();
        s.ViewMode = r.SWord();
        s.ViewX = r.SWord();
        s.ViewY = r.SWord();
        return s;
    }

    internal void Write(SaveWriter w)
    {
        w.Bytes(Data7A8F2, 12, "Data7A8F2");
        w.Bytes(UnitsPerNation, 4, "UnitsPerNation");
        w.Bytes(ColoniesPerNation, 4, "ColoniesPerNation");
        if (PerNation806AC.Length != 6) throw new InvalidOperationException("PerNation806AC must have 6 arrays.");
        foreach (var a in PerNation806AC) w.Bytes(a, 4, "PerNation806AC");
        w.SWords(Words806C4, 4, "Words806C4");
        w.Bytes(Data806CC, 4, "Data806CC");
        w.Bytes(Data806D0, 4, "Data806D0");
        w.Bytes(Data806D4, 4, "Data806D4");
        w.Bytes(Data806D8, 0x4C, "Data806D8");
        w.Bytes(Data80772, 0x10, "Data80772");
        w.Bytes(Data80902, 0x10, "Data80902");
        w.Bytes(Data80782, 0x40, "Data80782");
        w.Bytes(Data807C2, 0x40, "Data807C2");
        w.Bytes(Data808C2, 0x40, "Data808C2");
        w.Bytes(Data80802, 0x40, "Data80802");
        w.Bytes(Data80842, 0x40, "Data80842");
        w.Bytes(Data80882, 0x40, "Data80882");
        w.SWords(Words80742, 4, "Words80742");
        w.U8(Byte78388);
        w.Bytes(Data80912, 8, "Data80912");
        w.Bytes(Data8091A, 8, "Data8091A");
        w.Bytes(Data80922, 8, "Data80922");
        w.Bytes(Data8092A, 0x80, "Data8092A");
        w.SWord(Word80B7A);
        w.SWord(Word80B7C);
        w.SWord(ViewMode);
        w.SWord(ViewX);
        w.SWord(ViewY);
    }
}

/// <summary>
/// Map state: dimensions at 0x80D4C/0x80D4E (58x72 incl. 1-tile border), four byte layers of width*height
/// (pointers at 0x77036/0x7703A/0x7703E/0x77042, size DAT_0007705a), and two 0x10E-byte route maps.
/// Layer bit meanings follow the PC documentation (cross-reference) and are owned by World/.
/// </summary>
public sealed class MapState
{
    public const int StandardWidth = 58;
    public const int StandardHeight = 72;
    public const int RouteMapSize = 0x10E;

    public MapState() : this(StandardWidth, StandardHeight) { }

    public MapState(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        Width = width;
        Height = height;
        Terrain = new byte[width * height];
        Mask = new byte[width * height];
        Path = new byte[width * height];
        Visibility = new byte[width * height];
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Layer 0 (0x77036): terrain byte (base type bits 0-2, forest 3, special 4, hills 5, river 6, prominent 7).</summary>
    public byte[] Terrain { get; set; }
    /// <summary>Layer 1 (0x7703A): flags (unit 0x01, colony/dwelling 0x02 — set by FUN_00060f62/FUN_0005609e via FUN_00020f38, road, plowed…).</summary>
    public byte[] Mask { get; set; }
    /// <summary>Layer 2 (0x7703E): low nibble path region, high nibble last visitor nation (0xF = unvisited).</summary>
    public byte[] Path { get; set; }
    /// <summary>Layer 3 (0x77042): low nibble colony-site score, bits 4-7 = visible to nation 0-3 (0x10&lt;&lt;n).</summary>
    public byte[] Visibility { get; set; }
    /// <summary>0x80EB0 (written first): sea-route chunk connectivity (4x4 chunks, transposed).</summary>
    public byte[] SeaRoutes { get; set; } = new byte[RouteMapSize];
    /// <summary>0x80DA2: land-route chunk connectivity.</summary>
    public byte[] LandRoutes { get; set; } = new byte[RouteMapSize];

    public int Index(int x, int y) => y * Width + x;
}

/// <summary>Trailing block between the route maps and the trade routes (PC docs: "Unknown F", 74 bytes).</summary>
public sealed class TailState
{
    /// <summary>0x80752 16 swapped words.</summary>
    public short[] Words80752 { get; set; } = new short[16];
    /// <summary>0x80D82 16 swapped words.</summary>
    public short[] Words80D82 { get; set; } = new short[16];
    /// <summary>
    /// 4 bytes from an uninitialised stack local in FUN_00031d30 (swapped as a long); FUN_00032b02 reads and
    /// discards them. Kept so files round-trip byte-identically.
    /// </summary>
    public uint Padding { get; set; }
    /// <summary>0x826C2 swapped long.</summary>
    public int Long826C2 { get; set; }
    /// <summary>0x7706A swapped word.</summary>
    public short Word7706A { get; set; }
}
