using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Logic.Europe;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Natives;

/// <summary>
/// Shared state for the native (Indian) logic of hunks 45 and 89–91: the saved game, the map layers, the game RNG,
/// the @UNIT attack/holds columns (0x7A7A2 + type*14, +6 attack / +7 holds) and the unsaved LCR counters.
/// </summary>
public sealed class NativeContext
{
    public NativeContext(GameState state, WorldMap map, GameRandom random, IReadOnlyList<int> unitAttack,
        IReadOnlyList<int> unitHolds, Func<long>? ticks = null, IReadOnlyList<int>? unitMovesThirds = null,
        IReadOnlyList<int>? unitDefense = null, IReadOnlyList<int>? terrainDefense = null)
    {
        UnitMovesThirds = unitMovesThirds ?? Array.Empty<int>();
        UnitDefense = unitDefense ?? Array.Empty<int>();
        TerrainDefense = terrainDefense ?? Array.Empty<int>();
        State = state;
        Map = map;
        Random = random;
        UnitAttack = unitAttack;
        UnitHolds = unitHolds;
        Ticks = ticks ?? (() => Environment.TickCount64);
        Stacks = new UnitStacks(state, map);
    }

    public static NativeContext FromRules(GameState state, WorldMap map, GameRules rules, GameRandom random,
        Func<long>? ticks = null) =>
        new(state, map, random, rules.Units.Select(u => (int)u.Attack).ToArray(),
            rules.Units.Select(u => (int)u.Holds).ToArray(), ticks, rules.Units.Select(u => (int)u.MovesThirds).ToArray(),
            rules.Units.Select(u => (int)u.Defense).ToArray(), rules.Terrain.Select(t => (int)t.DefenseBonus).ToArray());

    public GameState State { get; }
    /// <summary>Tile unit stacks (shared FUN_00023908 / FUN_00023b9c / FUN_000241ba implementation).</summary>
    public UnitStacks Stacks { get; }
    public WorldMap Map { get; }
    public GameRandom Random { get; }
    /// <summary>@UNIT +6 attack per unit type.</summary>
    public IReadOnlyList<int> UnitAttack { get; }
    /// <summary>@UNIT +7 holds per unit type.</summary>
    public IReadOnlyList<int> UnitHolds { get; }
    /// <summary>Movement points in thirds per unit type (+4 of the 0x7A7A2 table).</summary>
    public IReadOnlyList<int> UnitMovesThirds { get; }
    /// <summary>@UNIT +5 defence per unit type.</summary>
    public IReadOnlyList<int> UnitDefense { get; }
    /// <summary>@TERRAIN +3 defence bonus (25% steps) per effective terrain type (0x7A5D2 + type*16 + 3).</summary>
    public IReadOnlyList<int> TerrainDefense { get; }
    /// <summary>Tick source for FUN_00040402 (re-seeding the RNG from the system timer).</summary>
    public Func<long> Ticks { get; }

    /// <summary>0x777F4: rumours explored this session (not saved).</summary>
    public byte RumourCounter { get; set; }

    /// <summary>0x777F5: Cities of Cibola found this session (not saved).</summary>
    public byte CibolaCounter { get; set; }

    /// <summary>0x810C0: the foreign nation found by FUN_000243bc / FUN_000245d0, read by FUN_00064962 (−1 = none).</summary>
    public int ContactNation { get; set; } = -1;

    /// <summary>0x76D41 bit 1 (debug, not saved): native moves are shown, i.e. the moving brave is marked seen by the human.</summary>
    public bool ShowNativeMoves { get; set; }

    /// <summary>0x82770: per-nation score ranking used by the missionary AI (computed by the report code).</summary>
    public byte[] Ranking { get; } = new byte[GameState.PlayerCount];

    /// <summary>Side-effect messages (GameENG.txt keys) raised by the native logic, in order.</summary>
    public List<NativeMessage> Messages { get; } = new();

    /// <summary>Called after each <see cref="Messages"/> entry is posted (the session shows it at once).</summary>
    public Action? Posted { get; set; }

    internal void Post(string key, int nation = -1, int tribe = -1, int value = 0)
    {
        Messages.Add(new NativeMessage(key, nation, tribe, value));
        Posted?.Invoke();
    }

    public GameHeader Header => State.Header;
    public int Difficulty => (int)State.Header.Difficulty;

    /// <summary>FUN_00040402.</summary>
    public void Randomize() => Random.Randomize(Ticks());

    public int AttackOf(UnitType t) => (int)t < UnitAttack.Count ? UnitAttack[(int)t] : 0;
    public int HoldsOf(UnitType t) => (int)t < UnitHolds.Count ? UnitHolds[(int)t] : 0;
    public int DefenseOf(UnitType t) => (int)t < UnitDefense.Count ? UnitDefense[(int)t] : 0;
    public int TerrainDefenseOf(int type) => type >= 0 && type < TerrainDefense.Count ? TerrainDefense[type] : 0;

    /// <summary>FUN_00023fca: movement allowance in thirds (+3 for ships of a nation with Magellan).</summary>
    public int MovesOf(Unit u)
    {
        int m = (int)u.Type < UnitMovesThirds.Count ? UnitMovesThirds[(int)u.Type] : 0;
        if (HasFather(u.NationByte & 0x0F, FoundingFather.FerdinandMagellan) && IsShip(u.Type)) m += 3;
        return m;
    }

    public static bool IsShip(UnitType t) => (byte)t >= 13 && (byte)t <= 18;

    /// <summary>The "human player" test repeated everywhere: nation &lt; 4 and Players[n] +0x31 == 0.</summary>
    public bool IsHuman(int nation) =>
        nation >= 0 && nation < GameState.PlayerCount && State.Players[nation].Control == PlayerControl.Human;

    /// <summary>hunk75_start(nation, father): father &lt; 0 is always true; only nations 0..3 own fathers.</summary>
    public bool HasFather(int nation, FoundingFather father) =>
        nation >= 0 && nation < GameState.PlayerCount && State.Nations[nation].HasFather(father);

    /// <summary>FUN_00050cec(tribe, nation): tribe tension toward a European nation.</summary>
    public int Tension(int tribe, int nation) => State.Tribes[tribe].Tension[nation];

    /// <summary>FUN_00050cc0: attitude band 0..3 (content, displeased, angry, hostile).</summary>
    public static int Attitude(int tension) => tension < 25 ? 0 : tension < 50 ? 1 : tension < 75 ? 2 : 3;

    /// <summary>hunk74_start(n1, n2): relation byte (0x20 contact, 0x40 peace / met).</summary>
    public int Relation(int n1, int n2)
    {
        if (n1 < 0 || n2 < 0 || n2 >= 12) return 0;
        if (n1 < GameState.PlayerCount) return State.Nations[n1].Relations[n2];
        if (n1 < 12) return State.Tribes[n1 - 4].Bytes36[4 + n2];
        return 0;
    }

    /// <summary>FUN_0003d846.</summary>
    public void SetRelation(int n1, int n2, int value)
    {
        if (n1 < 0 || n2 < 0 || n2 >= 12) return;
        if (n1 < GameState.PlayerCount) State.Nations[n1].Relations[n2] = (byte)value;
        else if (n1 < 12) State.Tribes[n1 - 4].Bytes36[4 + n2] = (byte)value;
    }

    /// <summary>FUN_0003d910: clear relation bits in both directions.</summary>
    public void ClearRelationBits(int n1, int n2, int bits)
    {
        SetRelation(n1, n2, Relation(n1, n2) & ~bits);
        SetRelation(n2, n1, Relation(n2, n1) & ~bits);
    }

    /// <summary>FUN_00025702: max(|dx|,|dy|) + min(|dx|,|dy|)/2.</summary>
    public static int Distance(int dx, int dy)
    {
        dx = Math.Abs(dx);
        dy = Math.Abs(dy);
        return Math.Max(dx, dy) + Math.Min(dx, dy) / 2;
    }

    /// <summary>FUN_00025742.</summary>
    public static int Distance(int x0, int y0, int x1, int y1) => Distance(x0 - x1, y0 - y1);

    public int TribeOf(Settlement s) => (int)s.Owner - 4;

    /// <summary>hunk89_start population cap: (L+1)*2+1, plus L+1 for a capital.</summary>
    public int PopulationMax(Settlement s)
    {
        int l = State.Tribes[TribeOf(s)].Level + 1;
        return l * 2 + 1 + (s.IsCapital ? l : 0);
    }

    /// <summary>FUN_00050c72: land claim radius by tribe level (nomadic 1, agrarian 2, cities 3).</summary>
    public int ClaimRadius(int tribe)
    {
        int l = State.Tribes[tribe].Level;
        return l <= 1 ? 1 : l;
    }

    /// <summary>
    /// FUN_0005b730(x, y, owner, area): nearest settlement (ties keep the later index) optionally restricted to an owner
    /// nation and a land area; <paramref name="distance"/> = 9999 when none (0x826F8).
    /// </summary>
    public int NearestSettlement(int x, int y, int owner, int area, out int distance)
    {
        distance = 9999;
        int best = -1;
        for (int i = 0; i < State.Settlements.Count; i++)
        {
            var s = State.Settlements[i];
            if (owner >= 0 && (int)s.Owner != owner) continue;
            if (area >= 0 && Map.LandArea(s.X, s.Y) != area) continue;
            int d = Distance(x - s.X, y - s.Y);
            if (d <= distance)
            {
                distance = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>FUN_0004d25c(pos, nation, area): nearest colony of a nation (−1 = any) in an area (−1 = any).</summary>
    public int NearestColony(int x, int y, int nation, int area, out int distance)
    {
        distance = 9999;
        int best = -1;
        for (int i = 0; i < State.Colonies.Count; i++)
        {
            var c = State.Colonies[i];
            if (nation >= 0 && (int)c.Owner != nation) continue;
            if (area >= 0 && Map.LandArea(c.X, c.Y) != area) continue;
            int d = Distance(x - c.X, y - c.Y);
            if (d <= distance)
            {
                distance = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>FUN_00023908 + FUN_000238ec: the units stacked on a tile, top first.</summary>
    public List<int> UnitsAt(int x, int y) => Stacks.UnitsAt(x, y);

    /// <summary>
    /// FUN_00024036: create a unit at a tile. Returns −1 when the table is full (300), when a computer player is at
    /// 292 units, or when a European nation already has 201 units.
    /// </summary>
    public int CreateUnit(UnitType type, int nation, int x, int y)
    {
        int count = State.Units.Count;
        bool human = IsHuman(nation);
        if (!human && count >= 0x124) return -1;
        if (count >= GameState.MaxUnits) return -1;
        if (nation < 4 && State.Reports.UnitsPerNation[nation] >= 0xC9) return -1;

        var u = new Unit { Type = type, NationByte = (byte)nation, Byte07 = 0x58 };
        u.CargoAmounts[2] = 0xFF;
        if (nation > 3)
        {
            u.CargoAmounts[2] = (byte)(State.Header.Turn >> 8);
            u.CargoAmounts[3] = (byte)State.Header.Turn;
        }
        int colony = Stacks.ColonyAt(x, y);
        u.Home = colony >= 0 ? (byte)colony : (byte)0xFF;
        if (HoldsOf(type) == 0)
            u.Specialty = type is UnitType.ContinentalCavalry or UnitType.ContinentalArmy ? (Job)0x15 : Job.NotApplicable;
        else
        {
            u.Specialty = 0;
            if (type == UnitType.WagonTrain) u.CargoAmounts[4] = 0;
        }
        if (type == UnitType.Pioneer) u.CargoAmounts[5] = 100;

        u.Link18 = -1;
        u.Link1A = -1;
        State.Units.Add(u);
        State.Header.UnitCount = (short)State.Units.Count;
        Stacks.Push(count, x, y);
        return count;
    }

    /// <summary>FUN_000241ba: delete a unit (flags its native home for a replacement brave).</summary>
    public void DeleteUnit(int index)
    {
        if (index < 0 || index >= State.Units.Count) return;
        Stacks.Delete(index);
    }

    /// <summary>
    /// FUN_0005609e: create a dwelling. Returns −1 when 84 exist. The population cap is computed before the flags are
    /// cleared, so a reused record never gets the capital bonus.
    /// </summary>
    public int CreateSettlement(int nation, int x, int y)
    {
        if (State.Settlements.Count >= GameState.MaxSettlements) return -1;
        var s = new Settlement { X = (byte)x, Y = (byte)y, Owner = (Nation)nation, Flags = 0 };
        s.Population = (byte)PopulationMax(s);
        s.Mission = 0xFF;
        s.Byte06 = 0;
        s.Byte07 = s.LastBought = s.LastSold = 0xFF;
        // DEVIATION: the original leaves the alarm words of the reused record untouched; a new record starts at zero.
        State.Settlements.Add(s);
        State.Header.DwellingCount = (short)State.Settlements.Count;
        Map.SetFlags(x, y, (byte)(Map.FlagsAt(x, y) | TerrainCodes.FlagSettlement));
        Map.SetOwner(x, y, nation);
        return State.Settlements.Count - 1;
    }

    /// <summary>FUN_00056156: destroy a dwelling; returns true when its tribe became extinct ("EXTINCT").</summary>
    public bool DestroySettlement(int index)
    {
        var s = State.Settlements[index];
        int tribe = TribeOf(s);
        Map.SetFlags(s.X, s.Y, (byte)(Map.FlagsAt(s.X, s.Y) & ~TerrainCodes.FlagSettlement));
        for (int u = State.Units.Count - 1; u >= 0; u--)
        {
            var unit = State.Units[u];
            if ((int)unit.Owner <= 3) continue;
            if (unit.Home == index) DeleteUnit(u);
            else if ((sbyte)unit.Home > index) unit.Home--;
        }
        State.Settlements.RemoveAt(index);
        State.Header.DwellingCount = (short)State.Settlements.Count;

        var reports = State.Reports;
        var t = State.Tribes[tribe];
        reports.Data80922[tribe]--;
        if (reports.Data80922[tribe] == 0)
        {
            t.Bytes00[3] |= 0x80;
            return true;
        }
        int div = reports.Data80922[tribe] + 1;
        t.Bytes00[8] = (byte)((sbyte)t.Bytes00[8] - (sbyte)t.Bytes00[8] / div);
        t.Words0A[0] = (short)(t.Words0A[0] - t.Words0A[0] / div);
        return false;
    }

    /// <summary>FUN_00055cb4(unit, attack mode): combat strength ×8 used by the tribe statistics.</summary>
    public int AttackStrength(Unit u) => Strength(u, true);

    /// <summary>FUN_00055cb4(unit, 0): defence strength ×8.</summary>
    public int DefenseStrength(Unit u) => Strength(u, false);

    /// <summary>
    /// FUN_00055cb4(unit, mode): attack (mode ≠ 0) or defence value, −2 for damaged artillery, ×8, ×1.5 for veteran
    /// soldiers/dragoons and for privateers of a nation with Drake, minus the cargo count of ships.
    /// </summary>
    public int Strength(Unit u, bool attack)
    {
        int a = attack ? AttackOf(u.Type) : DefenseOf(u.Type);
        if (u.Type == UnitType.Artillery && (u.Byte04 & 0x80) != 0) a -= 2;
        int v = a * 8;
        if (u.Type is UnitType.Soldier or UnitType.Dragoon && (byte)u.Specialty == 0x15) v += v >> 1;
        if (u.Type == UnitType.Privateer && HasFather((int)u.Owner, FoundingFather.FrancisDrake)) v += v >> 1;
        if (IsShip(u.Type)) v -= u.HoldCount;
        return v;
    }

    /// <summary>FUN_0002849e(tribe): recount dwellings, population and strength per land area.</summary>
    public void UpdateTribeStatistics(int tribe)
    {
        var r = State.Reports;
        r.Data80912[tribe] = 0;
        r.Data8091A[tribe] = 0;
        r.Data80922[tribe] = 0;
        Array.Clear(r.Data8092A, tribe * 16, 16);
        Array.Clear(r.Data80772);
        foreach (var s in State.Settlements)
        {
            if ((int)s.Owner != tribe + 4) continue;
            r.Data80922[tribe]++;
            r.Data8091A[tribe] = (byte)(r.Data8091A[tribe] + s.Population);
            int area = Map.LandArea(s.X, s.Y);
            if (area >= 0) r.Data80772[area]++;
        }
        foreach (var u in State.Units)
        {
            if ((int)u.Owner != tribe + 4) continue;
            int str = AttackStrength(u);
            r.Data80912[tribe] = (byte)Math.Min(255, r.Data80912[tribe] + str);
            int area = Map.LandArea(u.X, u.Y);
            // DEVIATION: the original indexes the table with area −1 for units off land.
            if (area < 0) continue;
            r.Data8092A[tribe * 16 + area] = (byte)Math.Min(255, r.Data8092A[tribe * 16 + area] + str);
        }
    }

    /// <summary>68000 ASR.W with a register count: counts are modulo 64 and anything ≥ 16 fills with the sign.</summary>
    internal static int Asr16(int value, int count)
    {
        count &= 63;
        short v = (short)value;
        return count >= 16 ? (v < 0 ? -1 : 0) : v >> count;
    }

    /// <summary>68000 ASL.W with a register count.</summary>
    internal static int Asl16(int value, int count)
    {
        count &= 63;
        return count >= 16 ? 0 : (short)(value << count);
    }
}
