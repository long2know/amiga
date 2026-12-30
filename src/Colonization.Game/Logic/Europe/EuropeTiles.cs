using Colonization.Game.State;

namespace Colonization.Game.Logic.Europe;

/// <summary>
/// Off-map pseudo tiles used for Europe and the high-seas voyage (hunk63). A unit of nation n "on" one of these
/// has X = Y = base + n. Outbound ships move 0x70 → 0x74 → 0x78 (docks); inbound ships 0x7C → 0x80 → 0x84 and
/// are then placed on the map (FUN_00038b1c).
/// </summary>
public static class EuropeTiles
{
    /// <summary>First leg of a voyage to Europe (FUN_00038470 moves the ship stack here).</summary>
    public const int ToEurope = 0x70;
    /// <summary>Second leg of a voyage to Europe.</summary>
    public const int ToEuropeHalf = 0x74;
    /// <summary>The docks in Europe (FUN_0006cf48/FUN_00071838 create units here).</summary>
    public const int Docks = 0x78;
    /// <summary>First leg of a voyage to the New World (FUN_0003873c).</summary>
    public const int ToAmerica = 0x7C;
    /// <summary>Second leg of a voyage to the New World.</summary>
    public const int ToAmericaHalf = 0x80;
    /// <summary>Arrived in the New World, waiting to be placed on a sea-lane tile.</summary>
    public const int Arrived = 0x84;
    /// <summary>Position written by the stack unlink FUN_00023b06.</summary>
    public const byte Unlinked = 0x65;
    /// <summary>Staging tile used while choosing the units that board a ship (FUN_00024be0).</summary>
    public const byte Boarding = 0x66;
    /// <summary>Staging tile used by the stack reorder FUN_00023e10.</summary>
    public const byte Reorder = 0x67;

    public static byte Tile(int baseTile, int nation) => (byte)(baseTile + nation);

    /// <summary>True when the unit is at its nation's docks (X == 0x78 + nation).</summary>
    public static bool IsInEurope(Unit u) => u.X == Docks + (int)u.Owner;

    /// <summary>Ship unit types (Caravel..Man-o'-War, 13..18) as tested throughout hunk27/hunk63.</summary>
    public static bool IsShip(UnitType t) => (byte)t >= 0x0D && (byte)t <= 0x12;
}
