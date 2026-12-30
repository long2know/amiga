namespace Colonization.Game.Rules;

// Typed rows of the Names<LANG>.txt rule tables loaded by FUN_00033dbc (hunk54, 0x33dbc).
// Field comments give the original global (address + offset) that receives each column, and
// where the value is consumed. See docs/GLOBALS.md for the full list of globals.

/// <summary>Number of terrain rows in the original table at 0x7a5d2 (stride 16).</summary>
public static class TerrainIds
{
    /// <summary>0..7 @UNFORESTED, 8..15 @FORESTED, 16..23 copy of the forested rows, 24..28 @OTHER.</summary>
    public const int Count = 29;
    public const int FirstForested = 8;
    public const int FirstForestedCopy = 16;
    public const int Arctic = 24;
    public const int Ocean = 25;
    public const int SeaLane = 26;
    public const int Mountains = 27;
    public const int Hills = 28;
}

/// <summary>Yield columns (9 bytes at terrain +7). Index c also matches cargo index c for c = 0..7.</summary>
public enum TerrainYield
{
    Food = 0, Sugar = 1, Tobacco = 2, Cotton = 3, Furs = 4, Lumber = 5, Ore = 6, Silver = 7,
    /// <summary>Ocean food (fish).</summary>
    Fish = 8,
}

/// <summary>
/// One row of the terrain table at 0x7a5d2 + i*16, parsed by FUN_00033954.
/// </summary>
/// <param name="Name">+0 name (string id).</param>
/// <param name="MoveCost">+2, column 1: movement points to enter; movement code (hunk47) multiplies by 3 (thirds).</param>
/// <param name="DefenseBonus">+3, column 2: defence bonus in 25% steps (combat FUN_00055dda, Pedia shows x*25%).</param>
/// <param name="WorkTurns">+4, column 3: pioneer turns for a road; clearing/plowing takes WorkTurns+2
/// (halved for Hardy Pioneers, job 0x14) (hunk62 FUN_00037058/FUN_0003743e).</param>
/// <param name="SiteValue">+5, column 4: AI colony-site value (hunk48_start site evaluation; ocean is
/// handled specially, mountains score 0, hills are halved).</param>
/// <param name="BestCashYield">+6, computed by the loader: max over c = 1..8 of
/// (sbyte)cargo[c].InitialBidMax * yield[c] (truncated to a byte); used by FUN_0004fa4c.</param>
/// <param name="Yields">+7..+15, columns 5..13: base production, indexed by <see cref="TerrainYield"/>.</param>
public sealed record TerrainType(
    int Index, string Name, sbyte MoveCost, sbyte DefenseBonus, sbyte WorkTurns, sbyte SiteValue,
    sbyte BestCashYield, IReadOnlyList<sbyte> Yields)
{
    public int Yield(TerrainYield y) => Yields[(int)y];
    /// <summary>Movement cost in thirds of a move point, as used by the movement code.</summary>
    public int MoveCostThirds => MoveCost * 3;
    public bool IsForested => Index >= TerrainIds.FirstForested && Index < TerrainIds.Arctic;
}

/// <summary>@RESOURCE row: name → 0x805ac[i] (word), value → 0x80526[i] (byte, AI colony-site value used by
/// hunk48_start and FUN_0005c9a8).</summary>
public sealed record ResourceType(int Index, string Name, sbyte SiteValue);

/// <summary>
/// The four European powers (England, France, Spain, Netherlands), assembled from several sections.
/// </summary>
/// <param name="Country">@COUNTRY col 0 → 0x8055c[i].</param>
/// <param name="ColorIndex">@COUNTRY col 1 → 0x76cda[i]: palette index of the nation's colour (flags,
/// map markers; hunk31 FUN_0002601c etc.). Built-in defaults are 12, 9, 14, 13.</param>
/// <param name="Nationality">@NATIONALITY → 0x80564[i].</param>
/// <param name="Abbreviation">@NATIONABBREV → 0x8056c[i].</param>
/// <param name="HomePort">@HOMEPORT → 0x80574[i].</param>
/// <param name="ColonyName">@COLONYNAME (e.g. "New England") → nation struct 0x7a4ea + i*0x34 + 0x18.</param>
/// <param name="IndependentName">@INDEPENDENT line i, read on demand by FUN_000105d4 (hunk77, hunk79)
/// when the nation declares independence.</param>
/// <param name="LeaderName">@LEADERNAME col 0 → nation struct 0x7a4ea + i*0x34 + 0.</param>
/// <param name="Leader">@LEADERNAME cols 1..3 → 0x7a8f2 + i*3.</param>
/// <param name="MissionPrefix">@MISSION → 0x8057c[i] ("Church of", ...).</param>
public sealed record NationInfo(
    int Index, string Country, byte ColorIndex, string Nationality, string Abbreviation, string HomePort,
    string ColonyName, string IndependentName, string LeaderName, LeaderTraits Leader, string MissionPrefix);

/// <summary>
/// The three signed personality values of a European leader (0x7a8f2 + nation*3). Original names unknown;
/// meanings are inferred from their uses.
/// </summary>
/// <param name="Trait0">+0: subtracted from native tension in relations (hunk94 FUN_00062738) and scales a
/// colony threshold in FUN_0005c9a8 ((t0+2)*… vs colony +0xb8).</param>
/// <param name="Trait1">+1: AI aggressiveness term (hunk83 FUN_00045fc8: 4 - t1, 7 - 3*t1).</param>
/// <param name="Trait2">+2: AI colony growth term (FUN_0005c9a8: pop*3/2 - t2 - …).</param>
public sealed record LeaderTraits(sbyte Trait0, sbyte Trait1, sbyte Trait2);

/// <summary>@CLASS row at 0x7f4ba + i*4: word name, word value. No readers besides the loader were found.</summary>
public sealed record ColonistClass(int Index, string Name, short Value);

/// <summary>
/// One row of the building table at 0x800f8 + i*12 (42 rows). Columns from @BUILDING; the upgrade chain
/// (+2,+3,+4,+6) is filled in code by FUN_00033a3a → FUN_000339b6.
/// </summary>
/// <param name="Hammers">+10 (word), column 1: hammers to build (FUN_000505de).</param>
/// <param name="ToolsTens">+7, column 2: tools / 10 (FUN_000505de multiplies by 10).</param>
/// <param name="LayoutSize">+5, column 3: colony-screen size class 0..4 (indexes the slot tables
/// 0x78284 count / 0x78289 first slot; hunk95).</param>
/// <param name="MinPopulation">+8, column 4: colony population required (compared with colony +0x1f in
/// FUN_00050892).</param>
/// <param name="Column5">+9, column 5: stored but no readers found.</param>
/// <param name="Previous">+3: building this one upgrades (-1 none).</param>
/// <param name="Next">+4: next upgrade level (-1 none).</param>
/// <param name="Group">+6: building group/slot 0..14 shared by all levels of a chain.</param>
public sealed record BuildingType(
    int Index, string Name, short Hammers, sbyte ToolsTens, sbyte LayoutSize, sbyte MinPopulation, sbyte Column5,
    sbyte Previous, sbyte Next, sbyte Group)
{
    /// <summary>+2: always written as -1 by FUN_000339b6.</summary>
    public sbyte Unused2 => -1;
    /// <summary>Tools needed (FUN_000505de).</summary>
    public int Tools => ToolsTens * 10;
}

/// <summary>
/// Code-defined Europe purchase table at 0x80502 + i*6, written by FUN_000339fc from FUN_00033a3a.
/// </summary>
/// <param name="UnitType">+1: unit type (index into <see cref="GameRules.Units"/>).</param>
/// <param name="Byte2">+2: per-offer constant (2, 2, 4, 6, 3, 8); FUN_0005104a compares it with the
/// European player record +1 byte and subtracts the smaller value from that byte (meaning unverified).</param>
/// <param name="Price">+4 (word): base price in gold. The Europe purchase screen (FUN_00071838) adds
/// 100 × (market record +0x1e) to the Artillery price.</param>
/// <param name="Byte0">+0: always 0.</param>
/// <param name="Byte3">+3: always -1.</param>
public sealed record EuropeOffer(int Index, sbyte Byte0, sbyte UnitType, sbyte Byte2, sbyte Byte3, short Price)
{
    internal static readonly EuropeOffer[] Defaults =
    [
        new(0, 0, 11, 2, -1, 500),   // Artillery
        new(1, 0, 13, 2, -1, 1000),  // Caravel
        new(2, 0, 14, 4, -1, 2000),  // Merchantman
        new(3, 0, 15, 6, -1, 3000),  // Galleon
        new(4, 0, 16, 3, -1, 2000),  // Privateer
        new(5, 0, 17, 8, -1, 5000),  // Frigate
    ];
}

/// <summary>
/// @SCENARIO: only the first line is read. Its name is skipped and four (x, y) pairs are written to the
/// European player records 0x7efca + p*0x13c + 0x32/0x33 (start positions). Later lines are ignored.
/// </summary>
public sealed record ScenarioStart(string Name, IReadOnlyList<(sbyte X, sbyte Y)> NationStarts);

/// <summary>
/// @JOB row at 0x802f0 + i*8 (28 rows).
/// </summary>
/// <param name="Name">+0: job name.</param>
/// <param name="ExpertName">+2: plural expert name.</param>
/// <param name="SkillLevel">+4 (word, zero-extended byte), column 3: teaching level 1..4 (school tier;
/// FUN_00050684, FUN_0005f834, FUN_0006513c).</param>
/// <param name="EuropePrice">+6 (word), column 4: training price in Europe, -1 = not available
/// (FUN_00070e48, hunk96).</param>
public sealed record JobType(int Index, string Name, string ExpertName, ushort SkillLevel, short EuropePrice)
{
    public bool TrainableInEurope => EuropePrice >= 0;
}

/// <summary>
/// Europe market parameters, 9 signed bytes at 0x80472 + i*9 (first 16 cargo types only).
/// Market state per player: bid bytes at 0x7efca + p*0x13c + 0x4c, volumes at *(0x82778) + 0x5c.
/// </summary>
/// <param name="InitialBidMin">+0: initial bid = InitialBidMin + Random(0, InitialBidMax - InitialBidMin) (hunk96 init).</param>
/// <param name="InitialBidMax">+1: upper bound of the initial bid; also used by the loader for terrain +6.</param>
/// <param name="MinBid">+2: lowest bid price.</param>
/// <param name="MaxBid">+3: highest bid price.</param>
/// <param name="Spread">+4: ask = max(0, bid + Spread) (FUN_0006c87e).</param>
/// <param name="RiseVolume">+5: volume threshold ×100 for a price rise; (Rise+Fall)/2 seeds the volume.</param>
/// <param name="FallVolume">+6: volume threshold ×100 for a price fall.</param>
/// <param name="Drift">+7: per-turn volume drift (doubled for nation 3 on odd turns).</param>
/// <param name="VolumeShift">+8: trade volume weight: amount &lt;&lt; VolumeShift (FUN_0006e706/FUN_0006e79e).</param>
public sealed record CargoMarket(
    sbyte InitialBidMin, sbyte InitialBidMax, sbyte MinBid, sbyte MaxBid, sbyte Spread,
    sbyte RiseVolume, sbyte FallVolume, sbyte Drift, sbyte VolumeShift);

/// <summary>@CARGO row: name → 0x80534[i] (20 names); market data for the first 16 (else null).</summary>
public sealed record CargoType(int Index, string Name, CargoMarket? Market);

/// <summary>
/// @UNIT flag byte (unit +13, parsed as a bit string by FUN_000105a2). Used only as AI role masks
/// (hunk83..hunk84: FUN_0004627c, FUN_00046700, FUN_00047ece, FUN_0004b86a). Names are inferred from the
/// units that carry each bit and from those checks.
/// </summary>
[Flags]
public enum UnitFlags : byte
{
    None = 0,
    /// <summary>Privateer, Frigate, Man-O-War: naval attacker (FUN_0004b86a, FUN_00047ece).</summary>
    Warship = 0x01,
    /// <summary>Caravel, Merchantman, Galleon.</summary>
    CargoShip = 0x02,
    /// <summary>Soldiers, Dragoons, Scouts and the continental/regular/cavalry units.</summary>
    ColonialTroop = 0x04,
    /// <summary>Military land units incl. Artillery and Braves.</summary>
    Defender = 0x08,
    /// <summary>Military land units incl. Artillery and Braves (FUN_00047ece attack checks).</summary>
    Attacker = 0x10,
    /// <summary>Missionaries, Dragoons, Scouts, Braves.</summary>
    Mobile = 0x20,
    /// <summary>Colonists, Pioneers, Scouts: civilian/settler role (FUN_0004627c).</summary>
    Settler = 0x40,
    /// <summary>Caravel, Merchantman, Galleon, Frigate, Man-O-War: ocean transport.</summary>
    Transport = 0x80,
}

/// <summary>
/// @UNIT row at 0x7a7a2 + i*14 (23 rows). Bytes +1 and +3 are not written by the loader.
/// </summary>
/// <param name="Icon">+2, column 1: sprite index.</param>
/// <param name="MovesThirds">+4: column 2 × 3 (movement points in thirds).</param>
/// <param name="Attack">+6, column 3: attack strength.</param>
/// <param name="Defense">+5, column 4: defence strength.</param>
/// <param name="Holds">+7, column 5: cargo holds.</param>
/// <param name="Size">+8, column 6: holds taken when carried aboard (99 = cannot board; hunk27).</param>
/// <param name="HammersRaw">+9, column 7: hammers / 32 (see <see cref="HammerCost"/>).</param>
/// <param name="ToolsTens">+10, column 8: tools / 10.</param>
/// <param name="Pursuit">+11, column 9: naval pursuit value (hunk86).</param>
/// <param name="Evade">+12, column 10: naval evade value. If attacker Pursuit != 0 the defender evades when
/// Random(1, Pursuit + Evade) &lt;= Evade (hunk86).</param>
/// <param name="Flags">+13, column 11: AI role bits.</param>
public sealed record UnitTypeInfo(
    int Index, string Name, sbyte Icon, sbyte MovesThirds, sbyte Attack, sbyte Defense, sbyte Holds, sbyte Size,
    sbyte HammersRaw, sbyte ToolsTens, sbyte Pursuit, sbyte Evade, UnitFlags Flags)
{
    public int Moves => MovesThirds / 3;
    public bool CanBoard => Size != 99;

    /// <summary>FUN_000505de: (byte)HammersRaw * 32, raised to 40 if below 40, else to 52 if below 52.</summary>
    public int HammerCost
    {
        get
        {
            int h = (byte)HammersRaw * 32;
            if (h < 0x28) return 0x28;
            if (h < 0x34) return 0x34;
            return h;
        }
    }

    /// <summary>FUN_000505de: (byte)ToolsTens * 10.</summary>
    public int ToolsCost => (byte)ToolsTens * 10;
}

/// <summary>@ORDERS row: name → 0x80588[i], key character → 0x8063e[i] ('\0' if missing).</summary>
public sealed record OrderType(int Index, string Name, char Key);

/// <summary>@LEVELS row at 0x7f852 + i*6: level name, settlement name, plural.</summary>
public sealed record TribeLevel(int Index, string Name, string Settlement, string Settlements);

/// <summary>
/// @TRIBES row (8 rows) at 0x800c8 + i*6.
/// </summary>
/// <param name="Name">+0: plural name.</param>
/// <param name="Adjective">+2: adjective.</param>
/// <param name="Treasure">+4: treasure name.</param>
/// <param name="Level">Column 4: tech level (index into <see cref="GameRules.Levels"/>). Ignored by
/// FUN_00033dbc but read by the map populator (hunk91_start: 4th atoi of each @TRIBES line → tribe
/// record +2).</param>
/// <param name="ColorIndex">Column 5 → 0x76cde[i]: palette index of the tribe colour (FUN_0002601c, FUN_00057ae8).</param>
public sealed record TribeInfo(int Index, string Name, string Adjective, string Treasure, int Level, byte ColorIndex);

/// <summary>Additional "name, adjective" lines after the 8 tribes in @TRIBES; not read by the original code.</summary>
public sealed record ExtraTribeName(string Name, string Adjective);

/// <summary>
/// @FATHERS row at 0x803d0 + i*6 (25 rows).
/// </summary>
/// <param name="Type">+2, column 1: category, index into <see cref="GameRules.FoundingTypes"/>.</param>
/// <param name="Weights">+3..+5, columns 2..4: selection weight by era (FUN_0002ef46: 0 before 1600,
/// 1 for 1600..1699, 2 from 1700). The next father of each type is chosen with Random(1, sum of weights)
/// over the not-yet-owned fathers (hunk49).</param>
public sealed record FoundingFatherInfo(int Index, string Name, sbyte Type, IReadOnlyList<sbyte> Weights)
{
    /// <summary>FUN_0002ef46: era index for a year.</summary>
    public static int Era(int year) => (year > 0x63f ? 1 : 0) + (year > 0x6a3 ? 1 : 0);
    public int WeightForYear(int year) => (byte)Weights[Era(year)];
}

/// <summary>
/// @COLORS: palette indices for report/UI text (0x76cb4..0x76cbd; 0x76cba is not loaded).
/// Built-in defaults (used when @COLORS is missing) are the commented-out line of the shipped files.
/// </summary>
public sealed record UiColors(byte C0, byte C1, byte C2, byte C3, byte C4, byte C5, byte C6Unloaded, byte C7, byte C8, byte C9)
{
    /// <summary>Initial values of 0x76cb4..0x76cbd in the data hunk.</summary>
    public static readonly UiColors Defaults = new(68, 149, 8, 128, 47, 138, 149, 134, 128, 138);

    /// <summary>The ten bytes 0x76cb4..0x76cbd in address order.</summary>
    public IReadOnlyList<byte> Bytes => [C0, C1, C2, C3, C4, C5, C6Unloaded, C7, C8, C9];
}
