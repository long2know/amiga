using Colonization.Game.Logic;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Colonies;

/// <summary>Result of <see cref="ColonyActions.Validate"/> (FUN_0006513c); the value is the original code.</summary>
public enum JobCheck
{
    Ok = 0,
    Abandon = 3,
    Full = 4,
    UniversityFull = 7,
    CollegeFull = 8,
    SchoolFull = 9,
    NoDocks = 0x0D,
    NoTeacher = 0x10,
    NeedCollege = 0x11,
    NeedUniversity = 0x12,
    Siege = 0x14,
    KeepStockade = 0x15,
    MoreThanThree = 0x16,
}

/// <summary>Availability of a job in the profession popup (FUN_00050684).</summary>
public enum JobAvailability
{
    /// <summary>Not offered.</summary>
    Hidden = 0,
    /// <summary>Listed but disabled (-1): missing equipment.</summary>
    Disabled = -1,
    /// <summary>Offered (-2).</summary>
    Available = -2,
}

/// <summary>
/// Game-state side of the colony screen (hunk95): tile flags, siege test, job validation and changes, cargo transfers,
/// purchase of the current production, renaming. UI-free so tests and the scene share it.
/// </summary>
public sealed class ColonyActions
{
    public const int SfxFortify = 0x58, SfxBless = 0x8024, SfxCompleted = 0x54;

    public ColonyActions(GameState state, GameRules rules, GameRandom random, int colonyIndex, WorldMap? map = null,
        IColonyHooks? hooks = null)
    {
        State = state;
        Rules = rules;
        ColonyIndex = colonyIndex;
        Context = new ColonyContext(state, rules, random, map ?? WorldMap.FromGame(state), hooks);
        Jobs = new ColonyJobs(Context);
        Build = new ColonyBuild(Context);
        Market = new EuropeMarket(state, rules, random);
        Refresh();
    }

    public GameState State { get; }
    public GameRules Rules { get; }
    public int ColonyIndex { get; }
    public ColonyContext Context { get; }
    public ColonyJobs Jobs { get; }
    public ColonyBuild Build { get; }
    public EuropeMarket Market { get; }
    public Colony Colony => State.Colonies[ColonyIndex];
    public int Owner => (int)Colony.Owner;
    public WorldMap Map => Context.Map;
    public UnitStacks Stacks => Context.Stacks;

    /// <summary>Production of the colony as last computed (FUN_0005d9ae is rerun after each change, as FUN_0006827e).</summary>
    public ColonyProduction Production { get; private set; } = null!;

    /// <summary>0x82680: building on each lot.</summary>
    public int[] Lots { get; private set; } = [];

    /// <summary>0x825e6: flags of the 5×5 cells, index a*5 + b.</summary>
    public int[] TileFlags { get; } = new int[25];

    /// <summary>FUN_0006827e: recomputes production, the building lots (FUN_00065472) and the tile flags (FUN_0004f59e).</summary>
    public void Refresh()
    {
        Production = ColonyProduction.Compute(Context, Colony);
        Lots = ColonyLots.Lots(Rules, Colony, State.Tail.Long826C2);
        for (int a = 0; a < 5; a++)
            for (int b = 0; b < 5; b++)
                TileFlags[a * 5 + b] = ComputeTileFlags(a, b);
    }

    public int Flags(int a, int b) => a is >= 0 and < 5 && b is >= 0 and < 5 ? TileFlags[a * 5 + b] : 0x10;

    // ------------------------------------------------------------------ units

    public Unit Unit(int i) => State.Units[i];
    public static bool IsShip(Unit u) => EuropeTiles.IsShip(u.Type);

    /// <summary>Colonists that can work: residents then units on the tile (FUN_0004da8c).</summary>
    public List<int> TileUnits() => Context.TileUnits(Colony);

    /// <summary>FUN_0006713c: units on the colony square without holds (0x7a7a9 = 0), in stack order ("Units Present").</summary>
    public List<int> UnitsPresent() =>
        Stacks.UnitsAt(Colony.X, Colony.Y).Where(u => (byte)Rules.Units[(int)Unit(u).Type].Holds == 0).ToList();

    /// <summary>Ships and wagon trains in the colony (units with holds).</summary>
    public List<int> Carriers() =>
        Stacks.UnitsAt(Colony.X, Colony.Y).Where(u => (byte)Rules.Units[(int)Unit(u).Type].Holds > 0).ToList();

    public string UnitName(int u)
    {
        var unit = Unit(u);
        return Rules.Units[(int)unit.Type].Name;
    }

    public string GoodsName(int g) => g >= 0 && g < Rules.Cargo.Count ? Rules.Cargo[g].Name : "";

    // ------------------------------------------------------------------ tile flags

    /// <summary>
    /// FUN_0004f59e(a, b): 0x10 = off map, outside the radius or unexplored; 0x80 = a foreign fortified military unit;
    /// 2 = Lost City Rumour; 4 = native settlement; 0x20 = another colony; 0x40 = worked by another colony; 8 = centre.
    /// </summary>
    public int ComputeTileFlags(int a, int b)
    {
        var c = Colony;
        int x = c.X + a - 2, y = c.Y + b - 2;
        if (!Map.InBounds(x, y)) return 0x10;
        if (!MapRenderer.WithinRadius(Math.Abs(a - 2), Math.Abs(b - 2), Context.RadiusClass(c))) return 0x10;
        int owner = Owner;
        int flags = 0;
        if (owner < 4 && (Map.VisibilityAt(x, y) & TerrainCodes.VisibleBit(owner)) == 0) return 0x10;
        int tileOwner = Map.Owner(x, y);
        if (tileOwner >= 0 && tileOwner != owner && tileOwner < 4 && Context.ColonyAt(x, y) < 0)
        {
            foreach (int u in Stacks.UnitsAt(x, y))
            {
                var unit = Unit(u);
                if ((sbyte)Rules.Units[(int)unit.Type].Attack > 1 && unit.Orders is UnitOrders.Fortify or UnitOrders.Fortified)
                    flags = 0x80;
            }
        }
        if (Map.HasRumour(x, y)) flags |= 2;
        foreach (var s in State.Settlements)
            if (s.X == x && s.Y == y) flags |= 4;
        for (int i = 0; i < State.Colonies.Count; i++)
        {
            if (i == ColonyIndex) continue;
            var o = State.Colonies[i];
            if (o.X == x && o.Y == y) flags |= 0x20;
            if (Math.Abs(o.X - x) < 3 && Math.Abs(o.Y - y) < 3)
            {
                int slot = ColonyContext.TileSlot(x - o.X + 2, y - o.Y + 2);
                if (slot >= 0 && (sbyte)o.TileWorkers[slot] >= 0) flags |= 0x40;
            }
        }
        if (a == 2 && b == 2) flags |= 8;
        return flags;
    }

    // ------------------------------------------------------------------ siege

    /// <summary>
    /// hunk95_start: sums the strength (FUN_00024790 mode 10: military units other than ships) of the units on the 3×3
    /// squares around the colony; friendly = the colony's own (plus the garrison), hostile = units of nations at war
    /// (relation bit 0x40 clear). Under siege when hostile − friendly &gt; 0 (returned as the excess).
    /// </summary>
    public int SiegeExcess(out int enemy, out int friendly, out int hostileTotal)
    {
        var c = Colony;
        friendly = MilitaryCount(c.X, c.Y);
        enemy = -1;
        hostileTotal = 0;
        int best = 0;
        for (int d = 0; d < 8; d++)
        {
            int x = c.X + Directions.Dx20(d), y = c.Y + Directions.Dy20(d);
            int top = Stacks.Top(x, y);
            if (top < 0) continue;
            int nation = Unit(top).NationByte & 0x0F;
            if (nation >= 4) continue;
            int n = MilitaryCount(x, y);
            if (nation == Owner) friendly += n;
            else if ((State.Nations[Owner].Relations[nation] & 0x40) == 0)
            {
                hostileTotal += n;
                if (best <= n)
                {
                    best = n;
                    enemy = nation;
                }
            }
        }
        return Math.Max(0, hostileTotal - friendly);
    }

    public bool UnderSiege() => SiegeExcess(out _, out _, out _) != 0;

    private int MilitaryCount(int x, int y)
    {
        int n = 0;
        foreach (int u in Stacks.UnitsAt(x, y))
        {
            int t = (int)Unit(u).Type;
            if ((t < 0x0D || t > 0x12) && (sbyte)Rules.Units[t].Attack > 1) n++;
        }
        return n;
    }

    // ------------------------------------------------------------------ jobs

    /// <summary>FUN_0004e6c0: colonists in building <paramref name="b"/>; the stockade family counts the tile units (negative).</summary>
    public int BuildingCount(int b)
    {
        if (ColonyLots.Root(Rules, b) == 0) return -TileUnits().Count;
        int job = ColonyLots.JobOf(b);
        return job < 0 ? 0 : Residents(job).Count;
    }

    /// <summary>FUN_0004e4b8 / FUN_0004e564: residents with occupation <paramref name="job"/>.</summary>
    public List<int> Residents(int job)
    {
        var list = new List<int>();
        for (int w = 0; w < Colony.Population; w++)
            if (Colony.Occupations[w] == job) list.Add(w);
        return list;
    }

    /// <summary>
    /// FUN_0006513c(w, job): whether colonist <paramref name="w"/> may take <paramref name="job"/>. Codes select the
    /// popup shown by FUN_000683a2's jump table.
    /// </summary>
    public JobCheck Validate(int w, int job)
    {
        var c = Colony;
        int occ = Context.Occupation(c, w), spec = Context.Specialty(c, w);
        if (occ == job) return JobCheck.Ok;
        int mode = ColonyJobs.Mode(c, w, job);
        if (mode == 2)
        {
            if (c.HasBuilding(Building.Stockade) && c.Population < 4) return JobCheck.KeepStockade;
            if (job != 0x15 && job != 0x17 && UnderSiege()) return JobCheck.Siege;
            if (c.Population == 1) return JobCheck.Abandon;
        }
        if (mode == 3 && c.Population > 31) return JobCheck.Full;
        if (job == 8 && !c.HasBuilding(Building.Docks)) return JobCheck.NoDocks;
        if (job == 0x12)
        {
            int teachers = Residents(0x12).Count;
            if (!c.HasBuilding(Building.University))
            {
                if (!c.HasBuilding(Building.College))
                {
                    if (c.HasBuilding(Building.Schoolhouse) && teachers > 0) return JobCheck.SchoolFull;
                }
                else if (teachers > 1) return JobCheck.CollegeFull;
            }
            else if (teachers > 2) return JobCheck.UniversityFull;
            int s = spec == 0x1C ? 0x19 : spec;
            int skill = s >= 0 && s < Rules.Jobs.Count ? (short)Rules.Jobs[s].SkillLevel : 4;
            if (skill > 3) return JobCheck.NoTeacher;
            if (skill == 3 && !c.HasBuilding(Building.University)) return JobCheck.NeedUniversity;
            if (skill == 2 && !c.HasBuilding(Building.College)) return JobCheck.NeedCollege;
        }
        var count = new int[50];
        for (int i = 0; i < c.Population; i++)
            if (i != w && c.Occupations[i] < count.Length) count[c.Occupations[i]]++;
        if (job >= 0 && job < count.Length && count[job] > 2 && job > 9) return JobCheck.MoreThanThree;
        return JobCheck.Ok;
    }

    /// <summary>Popup section shown for a refused job change (jump table at 0x68400).</summary>
    public static string? SectionOf(JobCheck code) => code switch
    {
        JobCheck.Abandon => "ABANDON",
        JobCheck.Full => "FULL",
        JobCheck.UniversityFull => "UNIV3",
        JobCheck.CollegeFull => "COLLEGE2",
        JobCheck.SchoolFull => "SCHOOL1",
        JobCheck.NoDocks => "NODOCKS",
        JobCheck.NoTeacher => "NOTEACHER",
        JobCheck.NeedCollege => "NEEDCOLLEGE",
        JobCheck.NeedUniversity => "NEEDUNIVERSITY",
        JobCheck.Siege => "SIEGE",
        JobCheck.KeepStockade => "KEEPSTOCKADE",
        JobCheck.MoreThanThree => "MORETHANTHREE",
        _ => null,
    };

    /// <summary>
    /// FUN_000683a2 after a successful FUN_0006513c: a resident moving into a building leaves its tile (FUN_0004e7e0),
    /// the job is set (FUN_0004e1b6). Returns the colonist's new index and the sound to play (0x8024 when a
    /// preacher/missionary takes its own specialty, hunk66_start), or -1 when refused.
    /// </summary>
    public int ApplyJob(int w, int job, out int sfx)
    {
        sfx = 0;
        var c = Colony;
        int spec = Context.Specialty(c, w);
        if (job > 8 && w < c.Population) ColonyJobs.ReleaseTile(c, w);
        int index = Jobs.SetJob(c, w, job);
        if ((job == 0x18 || job == 0x10) && job == spec) sfx = SfxBless;
        Refresh();
        return index;
    }

    /// <summary>
    /// FUN_000693fa (click) / FUN_00069c76 (drop) on an empty workable cell: tile jobs 1..7 are kept, otherwise the
    /// colonist farms land or fishes water (FUN_00025176); FUN_000683a2 applies the job (after the land-claim offer,
    /// see <see cref="ClaimOffer"/>), then FUN_0004e7e0 releases its old cell and FUN_0004d824 takes the new one.
    /// Returns the new colonist index or -1 (with the refusal code).
    /// </summary>
    public int PlaceOnTile(int w, int a, int b, out JobCheck check, out int sfx)
    {
        sfx = 0;
        check = JobCheck.Ok;
        if (TileJob(w, a, b) is not int job) return -1;
        check = Validate(w, job);
        if (check != JobCheck.Ok) return -1;
        return FinishPlaceOnTile(w, a, b, job, out sfx);
    }

    /// <summary>The job FUN_000693fa gives colonist <paramref name="w"/> on cell (a, b), or null when the cell is taken.</summary>
    public int? TileJob(int w, int a, int b)
    {
        var c = Colony;
        if (Flags(a, b) != 0 || ColonyContext.TileWorker(c, a, b) >= 0) return null;
        int occ = Context.Occupation(c, w);
        return occ is > 0 and < 8 ? occ : Map.IsWater(c.X + a - 2, c.Y + b - 2) ? 8 : 0;
    }

    /// <summary>The part of FUN_000693fa after FUN_000683a2 returned 0 (the job was validated).</summary>
    public int FinishPlaceOnTile(int w, int a, int b, int job, out int sfx)
    {
        int index = ApplyJob(w, job, out sfx);
        if (index < 0) return -1;
        ColonyJobs.ReleaseTile(Colony, index);
        SetTileWorker(a, b, index);
        Refresh();
        return index;
    }

    // ------------------------------------------------------------------ land claims

    /// <summary>0x826DF (copy 0x826C6): the nation (4..11) claiming each 5×5 cell, index a*5 + b, or -1.</summary>
    public sbyte[] Claims { get; } = new sbyte[25];

    /// <summary>
    /// 0x783B0: set only while the computer's colony code (0x5DEAA..0x5F0AA) runs FUN_0004fa4c; always 0 for the
    /// colony screen. Exposed so the AI can share <see cref="BestTile"/>.
    /// </summary>
    public bool AiPlacement { get; set; }

    /// <summary>0x7839F: suppresses the side effects of FUN_0004d824 while FUN_0004fa4c tries cells.</summary>
    private bool _trialPlacement;

    private NativeContext? _natives;

    /// <summary>Tribe data used by the land claims (tension, settlements, claim radius, 0x82770 ranking).</summary>
    public NativeContext Natives => _natives ??= NativeContext.FromRules(State, Map, Rules, Context.Random);

    /// <summary>FUN_00021106: nation of the units on a tile (map flag 1), -1 if none.</summary>
    private int UnitOwnerAt(int x, int y) =>
        Map.InBounds(x, y) && (Map.FlagsAt(x, y) & TerrainCodes.FlagUnit) != 0 ? Map.Owner(x, y) : -1;

    /// <summary>FUN_000211d6: nation of the colony or settlement on a tile (map flag 2), -1 if none.</summary>
    private int TownOwnerAt(int x, int y) =>
        Map.InBounds(x, y) && (Map.FlagsAt(x, y) & TerrainCodes.FlagSettlement) != 0 ? Map.Owner(x, y) : -1;

    /// <summary>
    /// FUN_0004f87c (run when the screen opens, 0x6C4A4): for each cell the nation of the nearest settlement in the
    /// colony's land area whose claim radius (FUN_00050c72) reaches it; cleared for worked cells, ocean / sea lane
    /// (raw type 0x19 / 0x1A), bought land (map flag 0x10), tribes without contact (relation bit 0x20) and under Peter
    /// Minuit. Unoccupied claimed land is marked as the tribe's (FUN_00021016).
    /// </summary>
    public void ComputeClaims()
    {
        var c = Colony;
        int owner = Owner;
        int area = Map.LandArea(c.X, c.Y);
        var nat = Natives;
        for (int a = 0; a < 5; a++)
            for (int b = 0; b < 5; b++)
            {
                int x = c.X + a - 2, y = c.Y + b - 2;
                int claim = -1;
                if (Map.InBounds(x, y))
                {
                    int s = nat.NearestSettlement(x, y, -1, area, out int dist);
                    if (s >= 0)
                    {
                        var st = State.Settlements[s];
                        if (dist <= nat.ClaimRadius(nat.TribeOf(st))) claim = (int)st.Owner;
                    }
                }
                if (ColonyContext.TileWorker(c, a, b) >= 0) claim = -1;
                if ((Map.Raw(x, y) & 0x1F) is 0x19 or 0x1A) claim = -1;
                if ((Map.FlagsAt(x, y) & TerrainCodes.FlagWorked) != 0) claim = -1;
                if (claim >= 0 && (nat.Relation(owner, claim) & 0x20) == 0) claim = -1;
                if (Context.HasFather(owner, (int)FoundingFather.PeterMinuit)) claim = -1;
                Claims[a * 5 + b] = (sbyte)claim;
                if (claim >= 0 && TileFlags[a * 5 + b] == 0 && UnitOwnerAt(x, y) < 0 && TownOwnerAt(x, y) < 0)
                    Map.SetOwner(x, y, claim);
            }
    }

    /// <summary>
    /// FUN_000683a2 with 0x78CBE set (a colonist sent to cell (a, b)): when a tribe at peace (relation bit 0x40)
    /// claims the cell, INDIANLAND offers to leave, to buy it for FUN_0005bbe4's price (disabled when the treasury
    /// is short) or to take it. Returns the settlement and price, or null when no offer is made.
    /// </summary>
    public (int Settlement, int Tribe, int Price)? ClaimOffer(int a, int b)
    {
        if (a is < 0 or > 4 || b is < 0 or > 4) return null;
        int claim = Claims[a * 5 + b];
        if (claim < 0) return null;
        var nat = Natives;
        if ((nat.Relation(claim, Owner) & 0x40) == 0) return null;
        int x = Colony.X + a - 2, y = Colony.Y + b - 2;
        int s = nat.NearestSettlement(x, y, -1, -1, out _);
        if (s < 0) return null;
        return (s, claim - 4, LandClaims.LandPrice(nat, s, Owner, x, y));
    }

    /// <summary>
    /// FUN_000683a2 choice 2 ("We offer you …"): FUN_0004d6de pays, the tribe's sales count (+5) grows, the claim is
    /// dropped, the land is marked bought (FUN_0004d7b0 → map flag 0x10); INDIANBRIBE follows.
    /// </summary>
    public void BuyClaim(int a, int b, int tribe, int price)
    {
        Context.AddGold(Owner, -price);
        State.Tribes[tribe].Bytes00[5]++;
        Claims[a * 5 + b] = -1;
        int x = Colony.X + a - 2, y = Colony.Y + b - 2;
        Map.SetFlags(x, y, (byte)(Map.FlagsAt(x, y) | TerrainCodes.FlagWorked));
    }

    /// <summary>
    /// FUN_0004d824(a, b, w): records colonist <paramref name="w"/> (or -1) on the cell. Unless 0x7839F is set, a
    /// colonist takes the cell for the colony's nation; land still claimed is bought by a computer player who keeps
    /// half the price (FUN_0005bbe4), otherwise the tribe's tension grows by 5 (+difficulty when the current player is
    /// human), again within 2 and within 1 of the settlement, doubled on a resource (FUN_0005b4ae); the cell is then
    /// marked worked (FUN_0004d7b0).
    /// </summary>
    public void SetTileWorker(int a, int b, int w)
    {
        var c = Colony;
        int area = Map.LandArea(c.X, c.Y);
        int slot = ColonyContext.TileSlot(a, b);
        if (slot < 0) return;
        c.TileWorkers[slot] = (byte)w;
        if (w < 0 || _trialPlacement) return;
        int x = c.X + a - 2, y = c.Y + b - 2;
        int owner = Owner;
        if (UnitOwnerAt(x, y) < 0 && TownOwnerAt(x, y) < 0) Map.SetOwner(x, y, owner);
        int claim = Claims[a * 5 + b];
        if (claim >= 0)
        {
            var nat = Natives;
            int s = nat.NearestSettlement(x, y, -1, area, out int dist);
            bool paid = false;
            if (s >= 0 && !Context.IsHuman(owner))
            {
                int price = LandClaims.LandPrice(nat, s, owner, x, y);
                int gold = owner < GameState.PlayerCount ? State.Nations[owner].Gold : 0;
                if (price != 0 && gold - price >= price >> 1)
                {
                    State.Tribes[nat.TribeOf(State.Settlements[s])].Bytes00[5]++;
                    Context.AddGold(owner, -price);
                    paid = true;
                }
            }
            if (!paid)
            {
                int basis = (Context.IsHuman(State.Header.CurrentPlayer) ? Context.Difficulty : 0) + 5;
                int delta = basis;
                if (dist <= 2) delta += basis;
                if (dist <= 1) delta += basis;
                if (Map.ResourceAt(x, y) != MapResource.None) delta *= 2;
                NativeAlarm.AddTension(nat, claim - 4, owner, delta);
            }
            Claims[a * 5 + b] = -1;
        }
        Map.SetFlags(x, y, (byte)(Map.FlagsAt(x, y) | TerrainCodes.FlagWorked));
    }

    // ------------------------------------------------------------------ best cell

    /// <summary>0x826FE: yield of the cell <see cref="BestTile"/> chose.</summary>
    public int BestYield { get; private set; }

    /// <summary>0x82700: score of that cell.</summary>
    public int BestScore { get; private set; }

    private static readonly sbyte[] TileJobBuilding = [-1, 9, 10, 11, 12, -1, 14, -1, -1]; // 0x7830C

    /// <summary>FUN_0004e722(job): 0 without a building for the job, 2 when it can still be upgraded, else 1.</summary>
    private int UpgradeRoom(int job)
    {
        if (job < 0) return 0;
        int b = ColonyTables.BaseBuilding(job);
        if (b < 0) return 0;
        return Rules.Buildings[b].Next >= 0 ? 2 : 1;
    }

    /// <summary>
    /// FUN_0004fa4c(w, job): puts resident <paramref name="w"/> on the best free cell, as <paramref name="job"/> (0..8)
    /// or, for <paramref name="job"/> &lt; 0, as the best tile job. Scores are yield×8 plus closeness; a hungry colony
    /// favours food, otherwise goods are weighted by their sale price, shortages, upgradeable buildings and (computer
    /// players) the tension of the tribe claiming the cell. -2 only scores. Returns 0 when a cell was chosen
    /// (<see cref="BestYield"/>, <see cref="BestScore"/>), 1 otherwise (the old job is restored).
    /// </summary>
    public int BestTile(int w, int job)
    {
        var c = Colony;
        int owner = Owner;
        bool human = Context.IsHuman(owner);
        int cap = ColonyContext.Capacity(c);
        int mil = 0, area = 0;
        if (!human)
        {
            foreach (int u in Stacks.UnitsAt(c.X, c.Y))
                if ((byte)Rules.Units[(int)Unit(u).Type].Defense > 1) mil++;
            area = Map.LandArea(c.X, c.Y);
        }
        int bestYield = 0, best = 0, bestGoods = -1, bestA = -1, bestB = -1, lastT = -1;
        int oldOcc = Context.Occupation(c, w);
        Jobs.SetJob(c, w, 0x12);
        var p = ColonyProduction.Compute(Context, c);
        bool wantFood = p.Production[0] < p.Consumption[0];
        if (AiPlacement) wantFood = false;
        if (!human)
        {
            if (c.Stock[0] > cap) wantFood = false;
            if ((short)(p.Deficit[0] << 4) < c.Stock[0]) wantFood = false;
        }
        if (!wantFood && job < 0 && human && Residents(0x0D).Count == 0 && c.Population >= 3 && (sbyte)c.Production >= 0)
        {
            Jobs.SetJob(c, w, 0x0D);
            Refresh();
            return 0;
        }
        _trialPlacement = true;
        int n = ColonyTables.RadiusTiles[Context.RadiusClass(c)];
        var sale = new int[16];
        for (int g = 0; g < 16; g++) sale[g] = Context.Hooks.SalePrice(Context, (Nation)owner, g);
        for (int i = 0; i < n; i++)
        {
            int a = Directions.Dx20(i) + 2, b = Directions.Dy20(i) + 2;
            int claim = Claims[a * 5 + b];
            if (TileFlags[a * 5 + b] != 0 || human && claim >= 0 || (sbyte)c.TileWorkers[i] >= 0) continue;
            SetTileWorker(a, b, w);
            for (int j = job < 0 ? 0 : job; j <= (job < 0 ? 8 : job); j++)
            {
                Jobs.SetJob(c, w, j);
                int y = ColonyProduction.TileYield(Context, c, a, b, out int goods, false);
                int s = job < 0 ? Math.Min(y, Math.Max(cap - c.Stock[goods], 1)) : y;
                s <<= 3;
                if (s != 0) s += 7 - Math.Abs(a - 2) - Math.Abs(b - 2);
                if (job < 0 && j == oldOcc && human) s *= 2;
                int sc = s;
                if (job < 0)
                {
                    if (wantFood)
                    {
                        if (j is 0 or 8)
                        {
                            if (j == 8 && s != 0) s += 8;
                            s = (short)(s << 5);
                            if (s != 0)
                            {
                                int t = Map.EffectiveType(c.X + a - 2, c.Y + b - 2);
                                lastT = t;
                                int d = (byte)Rules.Terrain[t].BestCashYield;
                                if (t is >= 8 and < 0x18 && c.Stock[5] <= 10 && p.Production[5] == 0) d += 0x18;
                                s = Math.Max(s - d, 1);
                            }
                        }
                        if (claim >= 0) s >>= 1;
                    }
                    else
                    {
                        int bonus;
                        if (j is 0 or 8)
                        {
                            bonus = c.Population < 2 * n && AiPlacement ? 4 : 0;
                            if (human || job >= 0) bonus = Math.Max(bonus, 1);
                        }
                        else
                        {
                            bonus = sale[goods];
                            if (!human && goods == 6 && c.Population >= 8 && State.Header.Turn >= 0x50)
                            {
                                bonus += 2;
                                var rank = Natives.Ranking;
                                if (rank[owner] >= rank[State.Header.HumanNation])
                                    bonus += Context.LevelCount(c, 0x28) + 2 * Context.LevelCount(c, 3);
                            }
                        }
                        int k = bonus + 1;
                        if (p.Deficit[goods] != 0 || p.Shortage[goods] != 0)
                        {
                            k++;
                            if (p.Shortage[goods] != 0) sc *= 2;
                        }
                        else if (j == 5 && (ushort)(c.Stock[5] + p.Production[5]) >= 2) k--;
                        k += UpgradeRoom(TileJobBuilding[j]);
                        if (claim >= 0) k -= Math.Max(ClaimPressure(claim, owner, area) - mil, 0);
                        s = (short)(sc * (Math.Max(k, 0) + bonus));
                        // lastT ($32) is only written on the hungry path; uninitialized here, so no penalty is applied.
                        if (goods != 5 && lastT is >= 8 and < 0x18 && c.Stock[5] <= 10 && p.Production[5] == 0) s -= 10;
                    }
                }
                if (s > best)
                {
                    best = s;
                    bestGoods = j;
                    bestYield = y;
                    bestA = a;
                    bestB = b;
                }
            }
            SetTileWorker(a, b, -1);
        }
        _trialPlacement = false;
        BestScore = best;
        int result = 1;
        if (bestGoods >= 0)
        {
            result = 0;
            if (job > -2)
            {
                SetTileWorker(bestA, bestB, w);
                Jobs.SetJob(c, w, bestGoods);
            }
        }
        if (bestGoods < 0 || job == -2)
        {
            Jobs.SetJob(c, w, oldOcc);
            bestYield = 0;
        }
        BestYield = bestYield;
        Refresh();
        return result;
    }

    /// <summary>
    /// FUN_0004fa4c's claim penalty: 4 − tension, doubled when the claiming side is stronger in the land area
    /// (0x80842 vs 0x8092A), half again when 0x806B8 is below 0x80912. The original indexes the tribe tables with the
    /// nation number (4..11) of the claim; out-of-range reads use the intended tribe instead.
    /// </summary>
    private int ClaimPressure(int claim, int owner, int area)
    {
        var g = State.Reports;
        int tribe = claim < GameState.TribeCount ? claim : claim - 4;
        int p = 4 - Natives.Tension(tribe, owner);
        int ai = area & 0x0F;
        int theirs = claim * 16 + ai < g.Data8092A.Length ? g.Data8092A[claim * 16 + ai] : g.Data8092A[tribe * 16 + ai];
        if (g.Data80842[owner * 16 + ai] < theirs) p *= 2;
        if (g.PerNation806AC[3][owner] < g.Data80912[tribe]) p = (short)(p * 3) >> 1;
        return p;
    }
    /// <summary>
    /// FUN_00050684(job) for colonist <paramref name="w"/>: jobs of missing buildings are hidden; teachers need a
    /// school of their skill level (skill 4 = cannot teach); converts (0x1B) cannot take unit jobs other than
    /// colonist; a native convert specialist (0x18) cannot become a free colonist; missionaries need a church;
    /// equipment missing from the warehouse (tools 20, muskets / horses 50) lists the job disabled. The original
    /// reads the warehouse while FUN_000689b4 has returned the colonist's own equipment to it (tools carried,
    /// 50 of the others), which is added here.
    /// </summary>
    public JobAvailability Availability(int w, int job)
    {
        var c = Colony;
        int spec = Context.Specialty(c, w), occ = Context.Occupation(c, w);
        var extra = new int[16];
        foreach (int g in ColonyJobs.Equipment(occ))
        {
            int u = Context.TileUnit(c, w);
            extra[g] += g == 14 ? (u >= 0 ? Unit(u).Tools : 0) : g == 0 ? 0 : 50;
        }
        return Availability(w, job, extra);
    }

    /// <summary>FUN_00050684 against the warehouse plus <paramref name="extraStock"/>.</summary>
    public JobAvailability Availability(int w, int job, int[] extraStock)
    {
        var c = Colony;
        int spec = Context.Specialty(c, w);
        if (job < 0x13)
        {
            var r = JobAvailability.Available;
            int b = ColonyTables.BaseBuilding(job);
            if (b >= 0 && !c.HasBuilding((Building)b)) r = JobAvailability.Hidden;
            if (job == 0x12)
            {
                int s = spec == 0x1C ? 0x19 : spec;
                int skill = s >= 0 && s < Rules.Jobs.Count ? (short)Rules.Jobs[s].SkillLevel : 0;
                if (skill == 4) r = JobAvailability.Hidden;
                if (skill == 3 && !c.HasBuilding(Building.University)) r = JobAvailability.Hidden;
                if (skill == 2 && !c.HasBuilding(Building.College)) r = JobAvailability.Hidden;
            }
            return r;
        }
        if (job > 0x13 && spec == 0x1B) return JobAvailability.Hidden;
        // 0x825BC is the colony index, which the original tests as if it were a nation.
        if (job == 0x13 && spec == 0x18 && Context.IsHuman(ColonyIndex)) return JobAvailability.Hidden;
        if (job == 0x18 && !c.HasBuilding(Building.Church) && spec != 0x18) return JobAvailability.Hidden;
        var result = JobAvailability.Available;
        foreach (int g in ColonyJobs.Equipment(job))
        {
            int need = g switch { 0 => 0, 14 => 20, _ => 50 };
            if (c.Stock[g] + extraStock[g] < need) result = JobAvailability.Disabled;
        }
        return result;
    }

    // ------------------------------------------------------------------ cargo

    /// <summary>Space for goods <paramref name="g"/> in <paramref name="carrier"/> (FUN_0005043c).</summary>
    public int Room(int carrier, int g)
    {
        UnitCargo.FreeSpace(Rules, Unit(carrier), (Goods)g, out int amount);
        return Math.Max(0, amount);
    }

    /// <summary>Most of goods <paramref name="g"/> that one drag moves from the warehouse into <paramref name="carrier"/>.</summary>
    public int MaxLoad(int carrier, int g) => Math.Min(Math.Min((int)Colony.Stock[g], 100), Room(carrier, g));

    /// <summary>FUN_000507f4: loads up to <paramref name="amount"/> of goods <paramref name="g"/> from the warehouse.</summary>
    public int Load(int carrier, int g, int amount)
    {
        amount = Math.Min(amount, MaxLoad(carrier, g));
        if (amount <= 0) return 0;
        int moved = UnitCargo.LoadFromColony(Rules, Unit(carrier), Colony, (Goods)g, amount);
        Refresh();
        return moved;
    }

    /// <summary>Whether unloading <paramref name="amount"/> of <paramref name="g"/> overfills the warehouse (WAREHOUSEFULL).</summary>
    public bool Overfills(int g, int amount) =>
        g != 0 && g < 16 && Colony.Stock[g] + amount > ColonyContext.Capacity(Colony);

    /// <summary>FUN_000503b4 / FUN_00050262: unloads <paramref name="amount"/> from hold <paramref name="slot"/>.</summary>
    public int Unload(int carrier, int slot, int amount)
    {
        var u = Unit(carrier);
        if (slot < 0 || slot >= u.HoldCount) return 0;
        int g = (int)u.GetCargoType(slot);
        int have = u.CargoAmounts[slot];
        amount = Math.Clamp(amount, 0, have);
        if (amount == 0) return 0;
        if (amount == have) UnitCargo.Unload(u, slot, out _);
        else u.CargoAmounts[slot] = (byte)(have - amount);
        Colony.Stock[g] = (short)Math.Min(Colony.Stock[g] + amount, short.MaxValue);
        if (u.Orders != UnitOrders.TradeRoute) u.Orders = UnitOrders.None;
        Refresh();
        return amount;
    }

    /// <summary>Moves up to <paramref name="amount"/> from hold <paramref name="slot"/> of one carrier into another.</summary>
    public int Transfer(int from, int slot, int to, int amount)
    {
        var src = Unit(from);
        if (slot < 0 || slot >= src.HoldCount || from == to) return 0;
        var g = src.GetCargoType(slot);
        int have = src.CargoAmounts[slot];
        amount = Math.Min(Math.Min(amount, have), Room(to, (int)g));
        if (amount <= 0) return 0;
        if (amount == have) UnitCargo.Unload(src, slot, out _);
        else src.CargoAmounts[slot] = (byte)(have - amount);
        UnitCargo.Load(Rules, Unit(to), g, amount);
        Refresh();
        return amount;
    }

    /// <summary>SHIPOPTIONS 5: unloads every hold into the warehouse.</summary>
    public void UnloadAll(int carrier)
    {
        var u = Unit(carrier);
        while (u.HoldCount > 0)
        {
            int amount = UnitCargo.Unload(u, 0, out var g);
            Colony.Stock[(int)g] = (short)Math.Min(Colony.Stock[(int)g] + amount, short.MaxValue);
        }
        Refresh();
    }

    // ------------------------------------------------------------------ unit orders

    /// <summary>
    /// The enable tests of FUN_0006ad20 (0x6AE54) / FUN_0006a76c (0x6A89A): 1 unless the unit tops its stack,
    /// 2 unless without orders, 3 unless sentried, 4 unless fortifying / fortified (or a wagon train, carriers only),
    /// 5 (carriers) when something is aboard; the last choice ("No changes") always.
    /// </summary>
    public bool UnitOptionEnabled(int unit, int choice, bool carrier)
    {
        var u = Unit(unit);
        return choice switch
        {
            1 => Stacks.Top(u.X, u.Y) != unit,
            2 => u.Orders != UnitOrders.None,
            3 => u.Orders != UnitOrders.Sentry,
            4 => u.Orders is not (UnitOrders.Fortify or UnitOrders.Fortified) && !(carrier && u.Type == UnitType.WagonTrain),
            5 when carrier => u.HoldCount != 0,
            _ => true,
        };
    }

    /// <summary>
    /// UNITOPTIONS (0x6AF0A) / SHIPOPTIONS (0x6A982): 1 FUN_00023c68 moves the unit to the top of its stack,
    /// 2 clears its orders, 3 sentries it, 4 fortifies it (sound 0x58 for land units only), 5 unloads every hold
    /// (FUN_0006a2ac until empty).
    /// </summary>
    public int ApplyUnitOption(int unit, int choice)
    {
        var u = Unit(unit);
        bool carrier = (byte)Rules.Units[(int)u.Type].Holds > 0;
        switch (choice)
        {
            case 1:
                Stacks.Move(unit, u.X, u.Y);
                break;
            case 2:
                u.Orders = UnitOrders.None;
                break;
            case 3:
                u.Orders = UnitOrders.Sentry;
                break;
            case 4:
                u.Orders = UnitOrders.Fortify;
                Refresh();
                return carrier ? 0 : SfxFortify;
            case 5 when carrier:
                UnloadAll(unit);
                break;
        }
        Refresh();
        return 0;
    }

    /// <summary>Unit <paramref name="unit"/> on the colony square joins the colony as <paramref name="job"/> (FUN_0004e1b6 mode 3).</summary>
    public int ColonistIndexOf(int unit)
    {
        int k = TileUnits().IndexOf(unit);
        return k < 0 ? -1 : Colony.Population + k;
    }

    // ------------------------------------------------------------------ production

    /// <summary>FUN_000505de for the current production: hammers and tools needed (0 when nothing).</summary>
    public (int Hammers, int Tools) CurrentCost() => Build.Cost((sbyte)Colony.Production);

    /// <summary>FUN_0005057a: name of a production code, null for none.</summary>
    public string? ProductionName(int code) => ColonyBuild.Decode(code, out int item) switch
    {
        BuildKind.Building => Rules.Buildings[item].Name,
        BuildKind.Unit => Rules.Units[item].Name,
        _ => null,
    };

    /// <summary>Turns until <paramref name="code"/> would be finished at the current hammer rate, or 0 when never.</summary>
    public int TurnsFor(int code)
    {
        var (h, _) = Build.Cost(code);
        int rate = Production.Production[16] - Production.Shortage[16];
        int left = Math.Max(0, h - Colony.Hammers);
        if (left == 0) return 1;
        return rate <= 0 ? 0 : (left + rate - 1) / rate;
    }

    /// <summary>FUN_00050892 over -1..48: the production codes offered by the CHANGE popup (FUN_0006b1e8).</summary>
    public List<int> ProductionChoices()
    {
        var list = new List<int> { -1 };
        list.AddRange(Build.Options(Colony));
        return list;
    }

    /// <summary>FUN_0006b1e8: selects production code <paramref name="code"/> (+0x94) and clears flag 0x80 of +0x1C.</summary>
    public void SetProduction(int code)
    {
        Colony.Production = (byte)(sbyte)code;
        Colony.Flags &= 0x7F;
        Refresh();
    }

    /// <summary>
    /// FUN_0006b420: price to finish the current production: 13 per missing hammer plus (tools bid + 4) per missing
    /// tool, doubled when no hammer has been made yet. 0 when nothing is missing or nothing is built.
    /// </summary>
    public int BuyPrice(out int hammersShort, out int toolsShort)
    {
        var c = Colony;
        var (h, t) = CurrentCost();
        toolsShort = Math.Max(0, t - c.Stock[14]);
        hammersShort = Math.Max(0, h - c.Hammers);
        if (ColonyBuild.Decode((sbyte)c.Production, out _) == BuildKind.Nothing) return 0;
        if (hammersShort <= 0 && toolsShort == 0) return 0;
        int price = hammersShort * 13;
        if (toolsShort != 0) price += toolsShort * (Market.Bid(Owner, 14) + 4);
        if (c.Hammers == 0) price *= 2;
        return price;
    }

    public int Gold => Owner < GameState.PlayerCount ? State.Nations[Owner].Gold : 0;

    /// <summary>FUN_0006b420 after "Complete it.": pays, fills the hammers (counting the bought ones in +0x98) and the tools.</summary>
    public bool Buy()
    {
        int price = BuyPrice(out _, out int toolsShort);
        if (price <= 0 || Gold < price) return false;
        var c = Colony;
        var (h, t) = CurrentCost();
        int bought = h - c.Hammers;
        if (bought > 0) c.Word98 += (short)bought;
        c.Hammers = (short)h;
        Context.AddGold(Owner, -price);
        if (t != 0) c.Stock[14] += (short)toolsShort;
        Refresh();
        return true;
    }

    // ------------------------------------------------------------------ misc

    /// <summary>RENAMECOLONY.</summary>
    public void Rename(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        Colony.Name = name.Length > 23 ? name[..23] : name;
    }

    /// <summary>Custom house export bit of goods <paramref name="g"/>.</summary>
    public bool Exports(int g) => (Colony.CustomHouseExports[g >> 3] & (1 << (g & 7))) != 0;

    /// <summary>FUN_0004d44c: sets the custom house export bit.</summary>
    public void SetExport(int g, bool on)
    {
        if (on) Colony.CustomHouseExports[g >> 3] |= (byte)(1 << (g & 7));
        else Colony.CustomHouseExports[g >> 3] &= (byte)~(1 << (g & 7));
    }

    /// <summary>Total Tory penalty threshold (0x82601 colour): 10 − difficulty for humans, 50 for computer players.</summary>
    public int ToryThreshold() => Context.IsHuman(Owner) ? 10 - Context.Difficulty : 50;
}
