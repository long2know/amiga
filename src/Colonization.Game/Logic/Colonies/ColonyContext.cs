using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using EuropeStacks = Colonization.Game.Logic.Europe.UnitStacks;

namespace Colonization.Game.Logic.Colonies;

/// <summary>
/// Everything the colony code reads and writes: the saved game (colonies 0x7A8FE, units 0x7CEDE, nations 0x7EFCA,
/// players 0x7A4EA), the map, the rule tables, the game RNG and the hooks into other subsystems. Also holds the
/// small per-colony queries of hunk81 that the original evaluates against the "current colony" pointer 0x825B8.
/// </summary>
public sealed class ColonyContext
{
    public ColonyContext(GameState state, GameRules rules, GameRandom random, WorldMap? map = null,
        IColonyHooks? hooks = null)
    {
        State = state;
        Rules = rules;
        Random = random;
        Map = map ?? WorldMap.FromGame(state);
        Hooks = hooks ?? ColonyHooks.Default;
        Stacks = new EuropeStacks(state, Map);
    }

    public GameState State { get; }
    public GameRules Rules { get; }
    public GameRandom Random { get; }
    public WorldMap Map { get; }
    public IColonyHooks Hooks { get; }
    public EuropeStacks Stacks { get; }

    /// <summary>Messages raised by the colony code, in order.</summary>
    public List<ColonyEvent> Events { get; } = [];

    /// <summary>
    /// 0x80724 (29 bytes): per-specialty counts of the nation being processed, refreshed by FUN_000283f6. On-the-job
    /// training only happens for a job nobody of the nation is expert at yet. Not saved; see
    /// <see cref="RefreshSpecialistCounts"/>.
    /// </summary>
    public int[] SpecialistCounts { get; } = new int[29];

    public Colony Colony(int index) => State.Colonies[index];

    /// <summary>Called after each <see cref="Events"/> entry is raised (the session shows it at once).</summary>
    public Action? Raised { get; set; }

    internal void Raise(ColonyEventKind kind, int colony, int? goods = null, int value = 0, int colonist = -1,
        int extra = 0)
    {
        Events.Add(new ColonyEvent(kind, colony, goods is { } g ? (Goods)g : null, value, colonist,
            colony >= 0 && colony < State.Colonies.Count ? (int)State.Colonies[colony].Owner : -1,
            colony >= 0 && colony < State.Colonies.Count ? State.Colonies[colony].Name : null, extra));
        Raised?.Invoke();
    }

    public int Difficulty => (int)State.Header.Difficulty;

    /// <summary>Players[n].Control == Human for nations 0..3 (0x7A4EA + n*0x34 + 0x31 == 0).</summary>
    public bool IsHuman(int nation) =>
        nation >= 0 && nation < GameState.PlayerCount && State.Players[nation].Control == PlayerControl.Human;

    /// <summary>hunk75_start(nation, father).</summary>
    public bool HasFather(int nation, int father)
    {
        if (father < 0) return true;
        if (nation < 0 || nation >= GameState.PlayerCount) return false;
        return State.Nations[nation].HasFather((FoundingFather)father);
    }

    public bool HasFather(Colony c, FoundingFather f) => HasFather((int)c.Owner, (int)f);

    /// <summary>FUN_0004dbe0: index of the colony on an in-bounds tile, else -1.</summary>
    public int ColonyAt(int x, int y) => Stacks.ColonyAt(x, y);

    public int IndexOf(Colony c) => State.Colonies.IndexOf(c);

    // ---- buildings ----------------------------------------------------------------------------------------------

    /// <summary>FUN_0004d4c6: the colony owns the building (negative = no).</summary>
    public static bool Has(Colony c, int building) => building >= 0 && c.HasBuilding((Building)building);

    /// <summary>FUN_0004d4d4: owned levels of the building chain starting at <paramref name="building"/>.</summary>
    public int LevelCount(Colony c, int building)
    {
        int n = 0;
        for (int b = building, guard = 0; b >= 0 && b < GameRules.BuildingCount && guard < 8; guard++)
        {
            if (Has(c, b)) n++;
            b = Rules.Buildings[b].Next;
        }
        return n;
    }

    /// <summary>FUN_0004d578: highest owned level of the chain (walking up while owned), -1 when none.</summary>
    public int HighestLevel(Colony c, int building)
    {
        int found = -1;
        for (int b = building; b >= 0 && b < GameRules.BuildingCount && Has(c, b); b = Rules.Buildings[b].Next)
            found = b;
        return found;
    }

    /// <summary>FUN_0004dbb6: warehouse capacity, 100 per warehouse level (+0x95) plus the base 100.</summary>
    public static int Capacity(Colony c) => 100 * (c.Bytes95[0] + 1);

    /// <summary>FUN_0004d5b4: radius class (index into 0x7837B) = min(town hall levels from TownHall2, 2) + 2.</summary>
    public int RadiusClass(Colony c) => Math.Min(LevelCount(c, (int)Building.TownHall2), 2) + 2;

    // ---- liberty ------------------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_0004d3ae: Sons of Liberty percentage = Bells*100/LongC6 (0 if LongC6 ≤ 0), +20 with Bolivar for a human
    /// owner, capped at 100.
    /// </summary>
    public int SonsOfLiberty(Colony c)
    {
        int v = c.LongC6 > 0 ? (int)((long)c.Bells * 100 / c.LongC6) : 0;
        v = (short)v;
        if (HasFather(c, FoundingFather.SimonBolivar) && IsHuman((int)c.Owner)) v += 20;
        return Math.Min(v, 100);
    }

    /// <summary>
    /// Production modifier shared by FUN_0004ea36 and FUN_0004ee5a: minus one per (10 - difficulty) Tories (human
    /// owners only; Tories = round(pop * (100 - SoL) / 100)), +1 for 50% SoL (Flags 4), +1 for 100% (Flags 2).
    /// </summary>
    public int ProductionModifier(Colony c)
    {
        int sol = SonsOfLiberty(c);
        int tories = ((sbyte)c.Population * (100 - sol) + 50) / 100;
        bool human = IsHuman((int)c.Owner);
        int div = human ? 10 - Difficulty : 10;
        if (!human) tories = 0;
        int mod = -(tories / div);
        if ((c.Flags & 4) != 0) mod++;
        if ((c.Flags & 2) != 0) mod++;
        return mod;
    }

    // ---- colonists ----------------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_0004da8c over FUN_0004da28: units standing on the colony tile that can work in a colony (0x78362 ≥ 0), in
    /// stack order. Colonist index pop + k refers to the k-th of these.
    /// </summary>
    public List<int> TileUnits(Colony c)
    {
        var list = new List<int>();
        foreach (int u in Stacks.UnitsAt(c.X, c.Y))
            if (ColonyTables.JobOfUnitType((int)State.Units[u].Type) >= 0) list.Add(u);
        return list;
    }

    /// <summary>FUN_0004da8c: the unit index of colonist <paramref name="w"/> ≥ pop, or -1.</summary>
    public int TileUnit(Colony c, int w)
    {
        int k = w - c.Population;
        if (k < 0) return -1;
        var list = TileUnits(c);
        return k < list.Count ? list[k] : -1;
    }

    /// <summary>FUN_0004df74: occupation of colonist w (colony array, or the job of the k-th unit on the tile).</summary>
    public int Occupation(Colony c, int w)
    {
        if (w < c.Population) return c.Occupations[w];
        int u = TileUnit(c, w);
        return u < 0 ? -1 : ColonyTables.JobOfUnitType((int)State.Units[u].Type);
    }

    /// <summary>FUN_0004dfb2: specialty of colonist w (colony array, or the tile unit's +0x17).</summary>
    public int Specialty(Colony c, int w)
    {
        if (w < c.Population) return c.Specialties[w];
        int u = TileUnit(c, w);
        return u < 0 ? -1 : (int)State.Units[u].Specialty;
    }

    /// <summary>FUN_0004dffc: sets a specialty; dragoon (23) is stored as soldier (21).</summary>
    public void SetSpecialty(Colony c, int w, int specialty)
    {
        if (specialty == (int)Job.Dragoon) specialty = (int)Job.Soldier;
        if (w < c.Population)
        {
            c.Specialties[w] = (byte)specialty;
            return;
        }
        int u = TileUnit(c, w);
        if (u >= 0) State.Units[u].Specialty = (Job)specialty;
    }

    /// <summary>FUN_0004ddfe: 4-bit training timer of colonist w (odd colonists use the high nibble).</summary>
    public static int Timer(Colony c, int w)
    {
        if (w < 0 || w >= 32) return 0;
        int b = c.ColonistTimers[w >> 1];
        return (w & 1) != 0 ? b >> 4 : b & 0x0F;
    }

    /// <summary>FUN_0004de38: stores min(v, 15) as the timer of colonist w (only for w &lt; pop).</summary>
    public static void SetTimer(Colony c, int w, int v)
    {
        if (w >= c.Population || w < 0) return;
        v = Math.Min(v, 15) & 0x0F;
        int i = w >> 1;
        c.ColonistTimers[i] = (w & 1) != 0
            ? (byte)((c.ColonistTimers[i] & 0x0F) | (v << 4))
            : (byte)((c.ColonistTimers[i] & 0xF0) | v);
    }

    // ---- tiles --------------------------------------------------------------------------------------------------

    /// <summary>FUN_0004d720: index into the 20 tile-worker slots of the 5×5 cell (a, b), centre (2, 2) = colony; -1.</summary>
    public static int TileSlot(int a, int b)
    {
        for (int i = 0; i < 20; i++)
            if (Directions.Dx20(i) == a - 2 && Directions.Dy20(i) == b - 2) return i;
        return -1;
    }

    /// <summary>FUN_0004d7fe: colonist working cell (a, b), -1 when none.</summary>
    public static int TileWorker(Colony c, int a, int b)
    {
        int i = TileSlot(a, b);
        return i < 0 ? -1 : (sbyte)c.TileWorkers[i];
    }

    /// <summary>
    /// 0x80724 refresh (FUN_000283f6): counts the specialties of the nation's units that can work in colonies and of
    /// the colonists inside its colonies.
    /// </summary>
    public void RefreshSpecialistCounts(int nation)
    {
        Array.Clear(SpecialistCounts);
        foreach (var u in State.Units)
        {
            if ((u.NationByte & 0x0F) != nation || ColonyTables.JobOfUnitType((int)u.Type) < 0) continue;
            int s = (int)u.Specialty;
            if (s >= 0 && s < SpecialistCounts.Length) SpecialistCounts[s]++;
        }
        foreach (var c in State.Colonies)
        {
            if ((int)c.Owner != nation) continue;
            for (int w = 0; w < c.Population; w++)
                if (c.Specialties[w] < SpecialistCounts.Length) SpecialistCounts[c.Specialties[w]]++;
        }
    }

    /// <summary>FUN_0004d69c: adds gold, clamped to 0..999999.</summary>
    public void AddGold(int nation, int amount)
    {
        if (nation < 0 || nation >= GameState.PlayerCount) return;
        var n = State.Nations[nation];
        n.Gold = (int)Math.Clamp((long)n.Gold + amount, 0, 999999);
    }
}
