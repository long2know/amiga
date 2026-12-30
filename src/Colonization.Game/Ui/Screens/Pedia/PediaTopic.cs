namespace Colonization.Game.Ui.Screens.Pedia;

/// <summary>
/// Colonizopedia categories (hunk81). The numbers are the category byte of a list item (0x78110[i]) and
/// the index of the line in the PEDIA section of Pedia{LANG}.txt; <see cref="All"/> (7) is the
/// "Complete" menu entry, which lists every category (FUN_00042a60 at 0x42a86).
/// </summary>
public enum PediaCategory
{
    /// <summary>Cargo types 0..15, page FUN_00040a74.</summary>
    Cargo = 0,
    /// <summary>Unit types 0..22, page FUN_00040cd0.</summary>
    Unit = 1,
    /// <summary>Terrain types 0..15 and 24..28, page FUN_00041404.</summary>
    Terrain = 2,
    /// <summary>Colonist skills (jobs) 0..27 except 18, page FUN_00041d4e.</summary>
    Skill = 3,
    /// <summary>Colony buildings 0..41 except 10, 11, 30, 31, page FUN_00042112.</summary>
    Building = 4,
    /// <summary>Founding fathers 0..24, page FUN_000424b8.</summary>
    FoundingFather = 5,
    /// <summary>Game concepts (MISCELLANEOUS), page FUN_000425f6.</summary>
    Concept = 6,
    /// <summary>Every category in one list.</summary>
    All = 7,
}

/// <summary>One Colonizopedia entry: a category and the index of the entry within it.</summary>
public readonly record struct PediaTopic(PediaCategory Category, int Id)
{
    public static PediaTopic Cargo(int cargo) => new(PediaCategory.Cargo, cargo);
    public static PediaTopic Unit(int unitType) => new(PediaCategory.Unit, unitType);
    public static PediaTopic Terrain(int terrainType) => new(PediaCategory.Terrain, terrainType);
    public static PediaTopic Skill(int job) => new(PediaCategory.Skill, job);
    public static PediaTopic Building(int building) => new(PediaCategory.Building, building);
    public static PediaTopic Father(int father) => new(PediaCategory.FoundingFather, father);
    public static PediaTopic Concept(int concept) => new(PediaCategory.Concept, concept);
}
