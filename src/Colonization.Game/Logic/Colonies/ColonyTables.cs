namespace Colonization.Game.Logic.Colonies;

/// <summary>Constant tables of the colony code (hunk81/84 data segment) and the numeric limits it hard-codes.</summary>
public static class ColonyTables
{
    /// <summary>
    /// 0x78349 (25 bytes), indexed by job: the base building of an indoor job (9..18) or, for the unit-like jobs
    /// 19..24, the unit type a colonist taking that job becomes (FUN_0004dc50 only reads entries &lt; 19).
    /// </summary>
    public static ReadOnlySpan<sbyte> JobBuilding =>
    [
        -1, -1, -1, -1, -1, -1, -1, -1, -1,
        27, 24, 21, 32, 35, 39, 3, 37, 9, 12,
        0, 2, 1, 5, 4, 3,
    ];

    /// <summary>0x78362 (23 bytes), indexed by unit type: the job a unit of this type has inside a colony, or -1.</summary>
    public static ReadOnlySpan<sbyte> UnitJob =>
    [
        19, 21, 20, 24, 23, 22, -1, 23, -1, 21,
        -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
    ];

    /// <summary>0x7837B: number of <see cref="World.Directions.Dx20"/> offsets searched for each colony radius.</summary>
    public static ReadOnlySpan<sbyte> RadiusTiles => [1, 4, 8, 12, 20, 0];

    /// <summary>0x782F8 (20 bytes), indexed by goods: the raw material a manufactured good is made from, or -1.</summary>
    public static ReadOnlySpan<sbyte> InputGoods =>
    [
        -1, -1, -1, -1, -1, -1, -1, -1, 8, 1, 2, 3, 4, -1, 6, 14, 5, -1, -1, -1,
    ];

    /// <summary>FUN_0004e75e: food needed for a new colonist.</summary>
    public const int FoodForColonist = 200;

    /// <summary>LongC6 added/removed per colonist joining/leaving (FUN_0004e1b6 / FUN_0004de8c).</summary>
    public const int RebelWeightPerColonist = 100;

    /// <summary>Production array size (0x825BE etc.: 20 words).</summary>
    public const int GoodsSlots = 20;

    /// <summary>FUN_0004dc50: base building of an indoor job (-1 for jobs ≥ 19 or outdoor jobs).</summary>
    public static int BaseBuilding(int job) => job >= 0 && job < 19 ? JobBuilding[job] : -1;

    /// <summary>0x78362 lookup with a range guard.</summary>
    public static int JobOfUnitType(int type) => type >= 0 && type < UnitJob.Length ? UnitJob[type] : -1;

    /// <summary>0x782F8 lookup with a range guard.</summary>
    public static int InputOf(int goods) => goods >= 0 && goods < InputGoods.Length ? InputGoods[goods] : -1;

    /// <summary>
    /// hunk84_start: true when the specialty is a real expert (not free colonist 0x13, servant 0x19, criminal
    /// 0x1A, convert 0x1B or "n/a" 0x1C).
    /// </summary>
    public static bool IsExpert(int specialty) => specialty is not (28 or 19 or 25 or 26 or 27);

    /// <summary>hunk30_start(v, lo, hi): min(max(v, lo), hi).</summary>
    public static int Clamp(int v, int lo, int hi) => Math.Min(Math.Max(v, lo), hi);
}
