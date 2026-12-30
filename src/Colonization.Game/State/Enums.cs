namespace Colonization.Game.State;

// Every enum value is the index the original code stores in the save file / game globals.
// Orders follow the "@..." sections of assets/text/NamesENG.txt, which the game indexes directly.

/// <summary>Owner index used by units (+3 low nibble), colonies (+0x1A), map visitor nibbles, etc.</summary>
public enum Nation : byte
{
    England = 0,
    France = 1,
    Spain = 2,
    Netherlands = 3,
    Inca = 4,
    Aztec = 5,
    Arawak = 6,
    Iroquois = 7,
    Cherokee = 8,
    Apache = 9,
    Sioux = 10,
    Tupi = 11,
}

/// <summary>Native tribe index (= <see cref="Nation"/> - 4), order of @TRIBES.</summary>
public enum Tribe : byte
{
    Inca = 0,
    Aztec = 1,
    Arawak = 2,
    Iroquois = 3,
    Cherokee = 4,
    Apache = 5,
    Sioux = 6,
    Tupi = 7,
}

/// <summary>@UNIT order; unit record byte +2.</summary>
public enum UnitType : byte
{
    Colonist = 0,
    Soldier = 1,
    Pioneer = 2,
    Missionary = 3,
    Dragoon = 4,
    Scout = 5,
    Regular = 6,
    ContinentalCavalry = 7,
    Cavalry = 8,
    ContinentalArmy = 9,
    Treasure = 10,
    Artillery = 11,
    WagonTrain = 12,
    Caravel = 13,
    Merchantman = 14,
    Galleon = 15,
    Privateer = 16,
    Frigate = 17,
    ManOWar = 18,
    Braves = 19,
    ArmedBraves = 20,
    MountedBraves = 21,
    MountedWarriors = 22,
}

/// <summary>@CARGO order (first 16 are storable goods; colony stock index).</summary>
public enum Goods : byte
{
    Food = 0,
    Sugar = 1,
    Tobacco = 2,
    Cotton = 3,
    Furs = 4,
    Lumber = 5,
    Ore = 6,
    Silver = 7,
    Horses = 8,
    Rum = 9,
    Cigars = 10,
    Cloth = 11,
    Coats = 12,
    TradeGoods = 13,
    Tools = 14,
    Muskets = 15,
    Hammers = 16,
    Crosses = 17,
    LibertyBells = 18,
    Flags = 19,
}

/// <summary>@BUILDING order; bit index into the colony building bitset (+0x84).</summary>
public enum Building : byte
{
    Stockade = 0,
    Fort = 1,
    Fortress = 2,
    Armory = 3,
    Magazine = 4,
    Arsenal = 5,
    Docks = 6,
    Drydock = 7,
    Shipyard = 8,
    TownHall1 = 9,
    TownHall2 = 10,
    TownHall3 = 11,
    Schoolhouse = 12,
    College = 13,
    University = 14,
    Warehouse = 15,
    WarehouseExpansion = 16,
    Stable = 17,
    CustomHouse = 18,
    PrintingPress = 19,
    Newspaper = 20,
    WeaversHouse = 21,
    WeaversShop = 22,
    TextileMill = 23,
    TobacconistsHouse = 24,
    TobacconistsShop = 25,
    CigarFactory = 26,
    RumDistillersHouse = 27,
    RumDistillery = 28,
    RumFactory = 29,
    Capitol = 30,
    CapitolExpansion = 31,
    FurTradersHouse = 32,
    FurTradingPost = 33,
    FurFactory = 34,
    CarpentersShop = 35,
    LumberMill = 36,
    Church = 37,
    Cathedral = 38,
    BlacksmithsHouse = 39,
    BlacksmithsShop = 40,
    IronWorks = 41,
}

/// <summary>@ORDERS order; unit record byte +8.</summary>
public enum UnitOrders : byte
{
    None = 0,
    Sentry = 1,
    TradeRoute = 2,
    GoTo = 3,
    LiveInVillage = 4,
    Fortify = 5,
    Fortified = 6,
    BuildColony = 7,
    Plow = 8,
    BuildRoad = 9,
    AiReserved = 10,
    Unused11 = 11,
    Unused12 = 12,
}

/// <summary>
/// @JOB order. Used as a colonist occupation (colony +0x20, values 0..0x12) and as unit/colonist
/// specialty (unit +0x17, colony +0x40). 0x1C is written by the unit constructor FUN_00024036 for
/// unit types that are not people.
/// </summary>
public enum Job : byte
{
    Farmer = 0,
    SugarPlanter = 1,
    TobaccoPlanter = 2,
    CottonPlanter = 3,
    FurTrapper = 4,
    Lumberjack = 5,
    OreMiner = 6,
    SilverMiner = 7,
    Fisherman = 8,
    Distiller = 9,
    Tobacconist = 10,
    Weaver = 11,
    FurTrader = 12,
    Carpenter = 13,
    Blacksmith = 14,
    Gunsmith = 15,
    Preacher = 16,
    Statesman = 17,
    Teacher = 18,
    Colonist = 19,
    Pioneer = 20,
    Soldier = 21,
    Scout = 22,
    Dragoon = 23,
    Missionary = 24,
    IndenturedServant = 25,
    Criminal = 26,
    Convert = 27,
    NotApplicable = 28,
}

/// <summary>@FATHERS order; bit index in the nation founding-father bitset (+0x07).</summary>
public enum FoundingFather : byte
{
    AdamSmith = 0,
    JakobFugger = 1,
    PeterMinuit = 2,
    PeterStuyvesant = 3,
    JanDeWitt = 4,
    FerdinandMagellan = 5,
    FranciscoCoronado = 6,
    HernandoDeSoto = 7,
    HenryHudson = 8,
    SieurDeLaSalle = 9,
    HernanCortes = 10,
    GeorgeWashington = 11,
    PaulRevere = 12,
    FrancisDrake = 13,
    JohnPaulJones = 14,
    ThomasJefferson = 15,
    Pocahontas = 16,
    ThomasPaine = 17,
    SimonBolivar = 18,
    BenjaminFranklin = 19,
    WilliamBrewster = 20,
    WilliamPenn = 21,
    JeanDeBrebeuf = 22,
    JuanDeSepulveda = 23,
    BartolomeDeLasCasas = 24,
}

/// <summary>@DIFFICULTY order; header byte 0x7A482.</summary>
public enum Difficulty : byte
{
    Discoverer = 0,
    Explorer = 1,
    Conquistador = 2,
    Governor = 3,
    Viceroy = 4,
}

/// <summary>@SEASONS order; header word 0x7A468.</summary>
public enum Season : ushort
{
    Spring = 0,
    Autumn = 1,
}

/// <summary>Player record byte +0x31 (0x7A51B + n*0x34).</summary>
public enum PlayerControl : byte
{
    /// <summary>Tested as "human" by the unit constructor and the slot list (FUN_00026fd6).</summary>
    Human = 0,
    Computer = 1,
    /// <summary>New-game init FUN_00034768 creates no starting units for this value.</summary>
    Withdrawn = 2,
}
