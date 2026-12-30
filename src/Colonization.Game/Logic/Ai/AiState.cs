namespace Colonization.Game.Logic.Ai;

/// <summary>
/// The hunk83/hunk92 working memory of the computer players. In the original these are BSS globals that are not
/// part of the save file (the planner rebuilds them every turn from the map, the report counters and the
/// persistent goal tables), so an <see cref="AiState"/> lives with the running game, not with <c>GameState</c>; the
/// port saves it in the save file's extension block (<c>SessionRuntime</c>) so reloaded games replay identically.
/// </summary>
public sealed class AiState
{
    public const int GoalSlots = 64;
    public const int PersistentSlots = 16;
    public const int NeedSlots = 16;

    /// <summary>One 4-byte goal entry: tile, kind (-1 = free) and priority.</summary>
    public struct Goal
    {
        public sbyte X, Y, Kind, Priority;
        public readonly bool Free => Kind < 0;
    }

    /// <summary>One 6-byte need entry (0x8251E): a colony (or -1 = free), its priority and two parameter bytes.</summary>
    public struct Need
    {
        public short Colony, Priority;
        public byte A, B;
    }

    /// <summary>0x81EAC + n*0x100: 64 goals per nation, rebuilt each turn by FUN_00045f38 and the planner.</summary>
    public Goal[][] Goals { get; } = NewGoals(4, GoalSlots);

    /// <summary>0x822AC + n*0x40: 16 persistent goals per nation (FUN_00045e36; kept across turns).</summary>
    public Goal[][] Persistent { get; } = NewGoals(4, PersistentSlots);

    /// <summary>0x8251E: 16 colony needs of the current nation (FUN_00045ed2, cleared by FUN_00045f1e).</summary>
    public Need[] Needs { get; } = NewNeeds();

    /// <summary>0x8250E: per goods, how many own colonies want it (Byte8D), minus what ships already carry.</summary>
    public sbyte[] WantedGoods { get; } = new sbyte[16];

    /// <summary>0x824FE: copy of <see cref="WantedGoods"/> taken before the ships are subtracted.</summary>
    public sbyte[] WantedGoodsTotal { get; } = new sbyte[16];

    /// <summary>0x8251C = <see cref="WantedGoods"/>[14]: colonies without tools (minus pioneers on the way).</summary>
    public sbyte ColoniesWithoutTools { get => WantedGoods[14]; set => WantedGoods[14] = value; }

    /// <summary>0x8251D = <see cref="WantedGoods"/>[15]: colonies without muskets or wanting them.</summary>
    public sbyte ColoniesWithoutMuskets { get => WantedGoods[15]; set => WantedGoods[15] = value; }

    /// <summary>
    /// 0x82704: musket lots (amount + 49) / 50 of the last musket cargo unloaded in Europe by FUN_0004ba2e. The
    /// same global is then credited as horses for a horse cargo and used as the purchase amount when pricing.
    /// </summary>
    public short Amount82704 { get; set; }

    /// <summary>0x781D8: set by the REF/withdrawal code (hunk94) during the turn; no landings while set. Cleared by FUN_0004cc12.</summary>
    public bool Withdrawn { get; set; }

    /// <summary>0x82724: tribe of the settlement nearest the last colony run by FUN_0005c9a8 (kept when none is found).</summary>
    public short NearestTribe { get; set; }

    /// <summary>0x82726: <see cref="NearestTribe"/> + 4 (its nation index).</summary>
    public short NearestTribeNation { get; set; } = 4;

    /// <summary>0x8259E: land areas with report bit 8 (0x80902), counted at the start of the turn (FUN_0004cc12).</summary>
    public byte ArmedAreas { get; set; }

    /// <summary>0x824FA[n]: number of own colonies with Byte1B bit 0x10 (room to grow).</summary>
    public byte[] GrowingColonies { get; } = new byte[4];

    /// <summary>0x823AC + n*16: the planner's stance per land area (0..5).</summary>
    public byte[] AreaStance { get; } = new byte[64];

    /// <summary>
    /// 0x823EC: the planner's coarse map, one byte per 4×4 tile block (index (y &gt;&gt; 2) + (x &gt;&gt; 2) × 18, 270
    /// bytes): bit 1 = own unit able to work, bit 4 = own colonist-type unit, bit 2 = own colony.
    /// </summary>
    public byte[] Coarse { get; } = new byte[CoarseSize];
    public const int CoarseSize = 0x10E;
    public static int CoarseIndex(int x, int y) => (y >> 2) + (x >> 2) * 18;

    /// <summary>0x781D4 / 0x781D6: land-area bitsets the planner already chose an invasion (kind 7) or landing (kind 1) beach for.</summary>
    public ushort InvasionAreas { get; set; }
    public ushort LandingAreas { get; set; }

    /// <summary>0x8257E: per land area counter used by the planner.</summary>
    public byte[] AreaCounter { get; } = new byte[16];

    /// <summary>0x8258E: per land area site-search widening (×8 into the unit's search counter).</summary>
    public byte[] AreaSearch { get; } = new byte[16];

    /// <summary>0x8259F / 0x825A2: colonies threatened by armed ships (bit 2) and their total population.</summary>
    public byte ThreatenedColonies { get; set; }
    public short ThreatenedPopulation { get; set; }

    /// <summary>0x825A0 / 0x825A4: colonies threatened by privateers (bit 1) and their total population.</summary>
    public byte PrivateerThreatened { get; set; }
    public short PrivateerPopulation { get; set; }

    /// <summary>0x809AA: land areas with more than 7 (0x80752) and no own colony.</summary>
    public short EmptyAreas { get; set; }

    /// <summary>0x8074A[n]: ships standing in the Europe entry columns ('p'/'t' + n); lowered when one leaves (FUN_0004b86a).</summary>
    public byte[] ShipsAtEntry { get; } = new byte[4];

    /// <summary>0x8074E[n]: land units in the nation's Europe column ('x' + n).</summary>
    public byte[] UnitsInEurope { get; } = new byte[4];

    /// <summary>0x825A6: nation of the last neighbouring settlement found by FUN_0004658c (-1 = none).</summary>
    public short NeighbourNation { get; set; } = -1;

    /// <summary>0x826F8: distance result of the last nearest-colony / nearest-settlement search.</summary>
    public int LastDistance { get; set; }

    /// <summary>0x81EA8: unit processed by the last step (stall detection) and 0x81EAA: its repeat count.</summary>
    public short StallUnit { get; set; } = -1;
    public short StallCount { get; set; }

    /// <summary>0x781CC: per nation, the number of colony needs the planner has filed (never reset).</summary>
    public short[] NeedCounter { get; } = new short[4];

    /// <summary>Serialises every field (port extension of the save, see <c>SessionRuntime</c>).</summary>
    public void Write(BinaryWriter w)
    {
        foreach (var table in Goals.Concat(Persistent))
            foreach (var g in table) { w.Write(g.X); w.Write(g.Y); w.Write(g.Kind); w.Write(g.Priority); }
        foreach (var n in Needs) { w.Write(n.Colony); w.Write(n.Priority); w.Write(n.A); w.Write(n.B); }
        foreach (var b in WantedGoods) w.Write(b);
        foreach (var b in WantedGoodsTotal) w.Write(b);
        w.Write(Amount82704); w.Write(Withdrawn); w.Write(NearestTribe); w.Write(NearestTribeNation);
        w.Write(ArmedAreas); w.Write(GrowingColonies); w.Write(AreaStance); w.Write(Coarse);
        w.Write(InvasionAreas); w.Write(LandingAreas); w.Write(AreaCounter); w.Write(AreaSearch);
        w.Write(ThreatenedColonies); w.Write(ThreatenedPopulation); w.Write(PrivateerThreatened);
        w.Write(PrivateerPopulation); w.Write(EmptyAreas); w.Write(ShipsAtEntry); w.Write(UnitsInEurope);
        w.Write(NeighbourNation); w.Write(LastDistance); w.Write(StallUnit); w.Write(StallCount);
        foreach (var c in NeedCounter) w.Write(c);
    }

    /// <summary>Reads what <see cref="Write"/> wrote.</summary>
    public void Read(BinaryReader r)
    {
        foreach (var table in Goals.Concat(Persistent))
            for (int i = 0; i < table.Length; i++)
                table[i] = new Goal { X = r.ReadSByte(), Y = r.ReadSByte(), Kind = r.ReadSByte(), Priority = r.ReadSByte() };
        for (int i = 0; i < Needs.Length; i++)
            Needs[i] = new Need { Colony = r.ReadInt16(), Priority = r.ReadInt16(), A = r.ReadByte(), B = r.ReadByte() };
        for (int i = 0; i < WantedGoods.Length; i++) WantedGoods[i] = r.ReadSByte();
        for (int i = 0; i < WantedGoodsTotal.Length; i++) WantedGoodsTotal[i] = r.ReadSByte();
        Amount82704 = r.ReadInt16(); Withdrawn = r.ReadBoolean(); NearestTribe = r.ReadInt16(); NearestTribeNation = r.ReadInt16();
        ArmedAreas = r.ReadByte(); Fill(r, GrowingColonies); Fill(r, AreaStance); Fill(r, Coarse);
        InvasionAreas = r.ReadUInt16(); LandingAreas = r.ReadUInt16(); Fill(r, AreaCounter); Fill(r, AreaSearch);
        ThreatenedColonies = r.ReadByte(); ThreatenedPopulation = r.ReadInt16(); PrivateerThreatened = r.ReadByte();
        PrivateerPopulation = r.ReadInt16(); EmptyAreas = r.ReadInt16(); Fill(r, ShipsAtEntry); Fill(r, UnitsInEurope);
        NeighbourNation = r.ReadInt16(); LastDistance = r.ReadInt32(); StallUnit = r.ReadInt16(); StallCount = r.ReadInt16();
        for (int i = 0; i < NeedCounter.Length; i++) NeedCounter[i] = r.ReadInt16();
    }

    private static void Fill(BinaryReader r, byte[] target)
    {
        var b = r.ReadBytes(target.Length);
        if (b.Length != target.Length) throw new EndOfStreamException();
        b.CopyTo(target, 0);
    }

    private static Goal[][] NewGoals(int n, int slots)
    {
        var a = new Goal[n][];
        for (int i = 0; i < n; i++)
        {
            a[i] = new Goal[slots];
            for (int j = 0; j < slots; j++) a[i][j].Kind = -1;
        }
        return a;
    }

    private static Need[] NewNeeds()
    {
        var a = new Need[NeedSlots];
        for (int i = 0; i < a.Length; i++) a[i].Colony = -1;
        return a;
    }
}
