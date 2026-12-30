namespace Colonization.Game.World;

/// <summary>
/// Bit layout of the map layers (see docs/FORMATS.md "Map tile encoding"). Type numbers match the rows of
/// the terrain rule table (<see cref="Rules.TerrainIds"/>).
/// </summary>
public static class TerrainCodes
{
    // ---- Layer 0 (terrain, 0x77036) ----
    /// <summary>Low 5 bits: terrain type 0..26.</summary>
    public const byte TypeMask = 0x1F;
    /// <summary>Hills; with <see cref="Major"/> also set: mountains.</summary>
    public const byte Hills = 0x20;
    /// <summary>River; with <see cref="Major"/> also set: major river.</summary>
    public const byte River = 0x40;
    /// <summary>Qualifies 0x20 (mountains instead of hills) and 0x40 (major instead of minor river).</summary>
    public const byte Major = 0x80;
    /// <summary>Hills/mountains bits (and-mask 0xA0 used by the renderer and generator).</summary>
    public const byte Relief = Hills | Major;

    public const int Tundra = 0, Desert = 1, Plains = 2, Prairie = 3, Grassland = 4, Savannah = 5, Marsh = 6, Swamp = 7;
    /// <summary>Forested variant = base + 8 (boreal forest, scrub forest, mixed, broadleaf, conifer, tropical, wetland, rain).</summary>
    public const int Forested = 8;
    /// <summary>16..23: second forest tier, only present while the generator runs (turned into 8..15 at the end).</summary>
    public const int ForestedCopy = 16;
    public const int Arctic = 0x18, Ocean = 0x19, SeaLane = 0x1A, Mountains = 0x1B, HillsType = 0x1C;

    // ---- Layer 1 (flags, 0x7703A) ----
    public const byte FlagUnit = 0x01;
    public const byte FlagSettlement = 0x02;
    /// <summary>Resource suppressed/depleted (silver → depleted mine, others removed). Set on fish with no land within 2 tiles.</summary>
    public const byte FlagResourceGone = 0x04;
    public const byte FlagRoad = 0x08;
    /// <summary>Tested (must be clear) by the forest-clearing code in hunk15/hunk62 before a nearby colony is credited;
    /// exact meaning not yet confirmed.</summary>
    public const byte FlagWorked = 0x10;
    /// <summary>Ocean reachable westward from the left edge (Pacific), set by the generator (hunk34 tests it to trigger the Pacific report).</summary>
    public const byte FlagPacific = 0x20;
    public const byte FlagPlowed = 0x40;
    /// <summary>Roads are tested as flags &amp; 0x0A (a colony counts as a road).</summary>
    public const byte RoadMask = FlagRoad | FlagSettlement;

    // ---- Layer 2 (area/owner, 0x7703E) ----
    public const byte AreaMask = 0x0F;
    public const int OwnerShift = 4;
    public const int NoOwner = 0x0F;

    // ---- Layer 3 (visibility, 0x77042) ----
    /// <summary>Bit (0x10 &lt;&lt; player) set when the European player has explored the tile.</summary>
    public static byte VisibleBit(int player) => (byte)(0x10 << player);

    /// <summary>hunk28_start: 0x1B for mountains, 0x1C for hills, otherwise the low 5 bits.</summary>
    public static int EffectiveType(byte raw) =>
        (raw & Hills) != 0 ? ((raw & Major) != 0 ? Mountains : HillsType) : raw & TypeMask;

    public static bool IsWaterType(int type) => type == Ocean || type == SeaLane;

    /// <summary>True for types 8..23 (both forest tiers).</summary>
    public static bool IsForestType(int type) => type >= Forested && type < Arctic;

    /// <summary>
    /// FUN_00020d76: Terrain.ss frame (0-based) of a terrain type: 0..7 open land, 8 scrub forest (types 9 and 0x11,
    /// drawn as its own base tile), 9 arctic, 10 ocean, 11 sea lane.
    /// </summary>
    public static int BaseFrame(int type) => type is 9 or 0x11 ? 8 : type >= 8 ? type - 15 : type;
}

/// <summary>
/// The direction offset tables at 0x77244..0x77289. They are contiguous in memory and some loops read one past the
/// end (e.g. the generator's 9-way scatter reads dx8[8] = 0 and dy8[8] = 0, and dx8[9] would read dy8[0]);
/// <see cref="Raw"/> keeps that layout so out-of-range reads behave like the original.
/// </summary>
public static class Directions
{
    /// <summary>Bytes 0x77244..0x77289.</summary>
    public static ReadOnlySpan<sbyte> Raw =>
    [
        0, 1, 0, -1, 0,                                  // 0x77244 dx4 (N E S W) + pad
        -1, 0, 1, 0, 0,                                  // 0x77249 dy4 + pad
        0, 1, 1, 1, 0, -1, -1, -1, 0,                    // 0x7724e dx8 (N NE E SE S SW W NW, centre)
        -1, -1, 0, 1, 1, 1, 0, -1, 0,                    // 0x77257 dy8
        0, 1, 0, -1, -1, 1, 1, -1, 0, 2, 0, -2, -1, 1, -1, 1, -2, -2, 2, 2, 0, // 0x77260 dx20 + pad
        -1, 0, 1, 0, -1, -1, 1, 1, -2, 0, 2, 0, -2, -2, 2, 2, -1, 1, -1, 1, 0, // 0x77275 dy20 + pad
    ];

    private const int Dx4Off = 0, Dy4Off = 5, Dx8Off = 10, Dy8Off = 19, Dx20Off = 28, Dy20Off = 49;

    public static int Dx4(int i) => Raw[Dx4Off + i];
    public static int Dy4(int i) => Raw[Dy4Off + i];
    public static int Dx8(int i) => Raw[Dx8Off + i];
    public static int Dy8(int i) => Raw[Dy8Off + i];
    /// <summary>The 20 tiles of a "fat cross" radius-2 area (8 neighbours, 4 straight 2-steps, 8 knight moves).</summary>
    public static int Dx20(int i) => Raw[Dx20Off + i];
    public static int Dy20(int i) => Raw[Dy20Off + i];
}
